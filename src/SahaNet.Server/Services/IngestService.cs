using System.Net;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using SahaNet.Core;
using SahaNet.Core.Contracts;
using SahaNet.Core.Diagnostics;
using SahaNet.Server.Data;
using SahaNet.Server.Hubs;

namespace SahaNet.Server.Services;

public enum IngestStatus { Ok, Forbidden }

public sealed record IngestResult(IngestStatus Status, int Accepted, int Duplicates);

/// <summary>Ajan paketlerinin kabulü (TASARIM.md bölüm 8): doğrulama, tekilleştirme, teşhis, olay motoru, sessizlik doğrulaması.</summary>
public sealed class IngestService(
    SahaNetDb db, IOptions<ServerOptions> options, TimeProvider time, SiteLocks locks,
    IncidentEngine engine, IncidentService incidents, ILiveNotifier notifier)
{
    private sealed record Item(Snapshot Snapshot, Diagnosis Diagnosis, bool Fresh);

    public async Task<IngestResult> IngestAsync(string certSiteId, SnapshotBatch batch, IPAddress? remoteIp, CancellationToken ct = default)
    {
        // Sertifika CN'i saha kimliğidir; başka sahanın adına veri gönderilemez
        if (string.IsNullOrEmpty(certSiteId)
            || !string.Equals(batch.SiteId, certSiteId, StringComparison.Ordinal)
            || batch.Snapshots.Any(s => !string.Equals(s.SiteId, certSiteId, StringComparison.Ordinal)))
            return new IngestResult(IngestStatus.Forbidden, 0, 0);

        using var _ = await locks.AcquireAsync(certSiteId, ct);
        var opts = options.Value;
        var now = time.GetUtcNow().UtcDateTime;

        var site = await db.Sites.FindAsync([certSiteId], ct);
        if (site is null)
        {
            // Yapılandırmada olmayan ama geçerli sertifikayla bağlanan saha otomatik kaydedilir (konumsuz)
            site = new SiteEntity
            {
                Id = certSiteId,
                Name = certSiteId,
                LinkType = batch.Snapshots.FirstOrDefault()?.LinkType ?? LinkType.Fiber,
            };
            db.Sites.Add(site);
        }
        var previousBootId = site.BootId;

        // Tekilleştirme: (saha, bootId, seq)
        var seqs = batch.Snapshots.Select(s => s.Seq).Distinct().ToList();
        var known = (await db.Snapshots.Where(x => x.SiteId == certSiteId && seqs.Contains(x.Seq))
                .Select(x => new { x.BootId, x.Seq }).ToListAsync(ct))
            .Select(x => (x.BootId, x.Seq)).ToHashSet();

        var items = new List<Item>();
        var duplicates = 0;
        foreach (var s in batch.Snapshots.OrderBy(x => x.MeasuredAt).ThenBy(x => x.Seq))
        {
            if (!known.Add((s.BootId, s.Seq))) { duplicates++; continue; }
            var diagnosis = SiteDiagnoser.Diagnose(s, ThresholdsFor(certSiteId, s.LinkType));
            var age = now - s.MeasuredAt.UtcDateTime;
            var isLate = age > TimeSpan.FromSeconds(2.0 * s.IntervalSeconds);
            db.Snapshots.Add(ToEntity(s, diagnosis, now, isLate));
            // Tampondan gecikmeli gelen ölçüm geçmişi anlatır: saklanır ve kesinti doğrulamasında kullanılır,
            // ama canlı olay motoruna girmez (yoksa kesinti bittikten sonra "WAN kopuk" alarmı açılıp kapanırdı).
            items.Add(new Item(s, diagnosis, Fresh: !isLate && age <= TimeSpan.FromSeconds(opts.Incidents.FreshnessSeconds)));
        }

        UpdateSite(site, batch, items, remoteIp, now);
        await db.SaveChangesAsync(ct);

        var freshItems = items.Where(i => i.Fresh).ToList();
        if (freshItems.Count > 0 && await HasOpenSilenceAsync(site.Id, ct))
        {
            // Hat dönerken kesintinin son saniyelerinde ölçülüp hemen gönderilen ölçümler hâlâ kesintiyi anlatır.
            // Sessizlik, sahanın gerçekten düzeldiği ilk ölçümle kapanır; ondan öncekiler kesintinin parçası sayılır
            // ve canlı olay motoruna girmez (yoksa kapanmak üzere olan bir "WAN kopuk" olayı açılırdı).
            var recovered = freshItems.FindIndex(i => !i.Diagnosis.Findings.Any(f => OutageCodes.Contains(f.Code)));
            freshItems = recovered < 0 ? [] : freshItems[recovered..];
            if (freshItems.Count > 0)
                await ResolveSilenceAsync(site, freshItems[0].Snapshot, previousBootId, ct);
        }
        if (freshItems.Count > 0)
        {
            foreach (var item in freshItems)
                await engine.ProcessAsync(site, item.Diagnosis, ct);
            foreach (var item in freshItems.Where(i => i.Snapshot.Discovery is not null))
                await ProcessDiscoveryAsync(site, item.Snapshot, ct);
        }

        await notifier.SiteUpdatedAsync(await ViewBuilder.SummaryAsync(db, site, ct));
        return new IngestResult(IngestStatus.Ok, items.Count, duplicates);
    }

    /// <summary>Saha eşiği yapılandırmada varsa onu, yoksa hat türünün eşiğini döndürür.</summary>
    public LinkThresholds ThresholdsFor(string siteId, LinkType linkType)
    {
        var baseline = LinkThresholds.For(linkType);
        var cfg = options.Value.Sites.FirstOrDefault(s => string.Equals(s.Id, siteId, StringComparison.Ordinal));
        if (cfg is null) return baseline;
        return new LinkThresholds(cfg.RttWarnMs ?? baseline.RttWarnMs, cfg.LossWarnPct ?? baseline.LossWarnPct,
            cfg.JitterWarnMs ?? baseline.JitterWarnMs);
    }

    private static SnapshotEntity ToEntity(Snapshot s, Diagnosis d, DateTime now, bool isLate)
    {
        var wan = ViewBuilder.BestWan(s);
        return new SnapshotEntity
        {
            SiteId = s.SiteId,
            BootId = s.BootId,
            Seq = s.Seq,
            MeasuredAt = s.MeasuredAt.UtcDateTime,
            ReceivedAt = now,
            IsLate = isLate,
            LanRttMs = s.LanGateway.RttAvgMs,
            WanRttMs = wan?.RttAvgMs,
            WanLossPct = wan?.LossPct,
            WanJitterMs = wan?.JitterMs,
            FindingCodes = string.Join(',', d.Findings.Select(f => f.Code)),
            Payload = JsonSerializer.Serialize(s, SahaNetJson.Options),
        };
    }

    private void UpdateSite(SiteEntity site, SnapshotBatch batch, List<Item> items, IPAddress? remoteIp, DateTime now)
    {
        site.LastSeenAt = now;
        site.AgentVersion = batch.Agent.Version;
        site.AgentOs = batch.Agent.Os;

        // Uzak IP (NAT'lı router'ın WAN adresi) uç IP olur; yapılandırmadaki EdgeIp ezer
        var cfg = options.Value.Sites.FirstOrDefault(s => string.Equals(s.Id, site.Id, StringComparison.Ordinal));
        if (remoteIp is not null && string.IsNullOrWhiteSpace(cfg?.EdgeIp))
        {
            if (remoteIp.IsIPv4MappedToIPv6) remoteIp = remoteIp.MapToIPv4();
            site.EdgeIp = remoteIp.ToString();
        }

        var newest = items.Count == 0 ? null : items[^1];
        if (newest is null || (site.LastSnapshotAt is { } last && newest.Snapshot.MeasuredAt.UtcDateTime <= last)) return;

        site.LastSnapshotAt = newest.Snapshot.MeasuredAt.UtcDateTime;
        site.BootId = newest.Snapshot.BootId;
        // Traceroute yalnız bazı döngülerde gelir; panel son sonucu görsün diye önceki taşınır
        var stored = newest.Snapshot;
        if (stored.Traceroute is null && ViewBuilder.Deserialize<Snapshot>(site.LastSnapshotJson)?.Traceroute is { } previous)
            stored = stored with { Traceroute = previous };
        site.LastSnapshotJson = JsonSerializer.Serialize(stored, SahaNetJson.Options);
        site.LastDiagnosisJson = JsonSerializer.Serialize(newest.Diagnosis, SahaNetJson.Options);
    }

    // Açık SiteSilent olayı varken taze ölçüm gelirse boşluk doğrulanır ve olay kapanır
    private static readonly HashSet<FindingCode> OutageCodes =
        [FindingCode.WanDown, FindingCode.LanGatewayDown, FindingCode.CenterServiceDown];

    private Task<bool> HasOpenSilenceAsync(string siteId, CancellationToken ct) =>
        db.Incidents.AnyAsync(i => i.SiteId == siteId && i.ResolvedAt == null && i.Code == FindingCode.SiteSilent, ct);

    private async Task ResolveSilenceAsync(SiteEntity site, Snapshot firstFresh, Guid? previousBootId, CancellationToken ct)
    {
        var silent = await db.Incidents.FirstOrDefaultAsync(
            i => i.SiteId == site.Id && i.ResolvedAt == null && i.Code == FindingCode.SiteSilent, ct);
        if (silent is null) return;

        var gapStart = DateTime.SpecifyKind(silent.SilenceStartedAt ?? silent.OpenedAt, DateTimeKind.Utc);
        var gapEnd = firstFresh.MeasuredAt.UtcDateTime;
        var payloads = await db.Snapshots
            .Where(x => x.SiteId == site.Id && x.MeasuredAt > gapStart && x.MeasuredAt < gapEnd)
            .OrderBy(x => x.MeasuredAt).Select(x => x.Payload).ToListAsync(ct);
        var inGap = payloads.Select(p => ViewBuilder.Deserialize<Snapshot>(p)).OfType<Snapshot>().ToList();

        // Sessizlikten önceki son ölçümün BootId'si ile yeni ölçümünki farklıysa ajan yeniden başlamıştır
        var bootBefore = await db.Snapshots.Where(x => x.SiteId == site.Id && x.MeasuredAt <= gapStart)
            .OrderByDescending(x => x.MeasuredAt).Select(x => (Guid?)x.BootId).FirstOrDefaultAsync(ct) ?? previousBootId;
        var restarted = bootBefore is { } before && before != firstFresh.BootId;

        var verdict = OutageClassifier.Classify(new DateTimeOffset(gapStart), firstFresh.MeasuredAt, inGap,
            firstFresh.IntervalSeconds, restarted, t => ThresholdsFor(site.Id, t));
        incidents.Confirm(silent, site.Name, verdict);
        await incidents.CommitAsync(ct);
    }

    // Keşif: bilinmeyen cihaz için UnknownHost olayı açılır; sonraki keşifte görünmezse kapanır
    private async Task ProcessDiscoveryAsync(SiteEntity site, Snapshot snapshot, CancellationToken ct)
    {
        var discovery = snapshot.Discovery!;
        var at = discovery.At.UtcDateTime;
        var existing = await db.DiscoveredHosts.Where(h => h.SiteId == site.Id).ToListAsync(ct);

        foreach (var host in discovery.Hosts)
        {
            var row = existing.FirstOrDefault(h => string.Equals(h.Ip, host.Ip, StringComparison.Ordinal));
            if (row is null)
            {
                row = new DiscoveredHostEntity { SiteId = site.Id, Ip = host.Ip, FirstSeen = at };
                db.DiscoveredHosts.Add(row);
                existing.Add(row);
            }
            row.Mac = host.Mac ?? row.Mac;
            row.Source = host.Source;
            row.KnownDeviceId = host.KnownDeviceId;
            row.LastSeen = at;
        }

        var knownIps = snapshot.Devices.Select(d => d.Ip).Append(snapshot.LanGateway.Target).ToHashSet(StringComparer.Ordinal);
        var unknown = discovery.Hosts
            .Where(h => h.KnownDeviceId is null && !knownIps.Contains(h.Ip))
            .DistinctBy(h => h.Ip, StringComparer.Ordinal).ToList();

        var open = await db.Incidents.Where(i => i.SiteId == site.Id && i.ResolvedAt == null && i.Code == FindingCode.UnknownHost)
            .ToListAsync(ct);

        foreach (var host in unknown.Where(h => !open.Any(i => string.Equals(i.TargetId, h.Ip, StringComparison.Ordinal))))
        {
            var mac = string.IsNullOrEmpty(host.Mac) ? "MAC bilinmiyor" : $"MAC {host.Mac}";
            incidents.Open(site, FindingCode.UnknownHost, host.Ip, Severity.Info,
                $"Tanımsız cihaz tespit edildi: {host.Ip}",
                $"{host.Ip} adresi ({mac}) yapılandırmada tanımlı değil; keşifte '{host.Source}' ile görüldü.",
                Playbook.TeamFor(FindingCode.UnknownHost), [host.Ip]);
        }
        foreach (var incident in open.Where(i => !unknown.Any(h => string.Equals(h.Ip, i.TargetId, StringComparison.Ordinal))))
            incidents.Resolve(incident, site.Name);

        await incidents.CommitAsync(ct);
    }
}
