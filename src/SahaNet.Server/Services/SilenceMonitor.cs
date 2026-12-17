using System.Net.NetworkInformation;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using SahaNet.Core.Contracts;
using SahaNet.Core.Diagnostics;
using SahaNet.Server.Data;
using SahaNet.Server.Hubs;

namespace SahaNet.Server.Services;

/// <summary>Sahanın dış ucuna (router WAN adresi) ping atar.</summary>
public interface IEdgeProber
{
    Task<bool> IsReachableAsync(string? ip, CancellationToken ct = default);
}

public sealed class PingEdgeProber(ILogger<PingEdgeProber> log) : IEdgeProber
{
    public async Task<bool> IsReachableAsync(string? ip, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(ip)) return false;
        try
        {
            using var ping = new Ping();
            for (var i = 0; i < 3; i++)
            {
                ct.ThrowIfCancellationRequested();
                var reply = await ping.SendPingAsync(ip, 1500);
                if (reply.Status == IPStatus.Success) return true;
            }
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex) when (ex is PingException or ArgumentException or InvalidOperationException)
        {
            log.LogWarning("Uç ping'i atılamadı ({Ip}): {Message}", ip, ex.Message);
        }
        return false;
    }
}

/// <summary>Veri gelmeyen sahalar için SiteSilent olayı açar ve uç durumunu izler (TASARIM.md bölüm 8).</summary>
public sealed class SilenceMonitor(
    IServiceScopeFactory scopes, IOptions<ServerOptions> options, TimeProvider time, ILogger<SilenceMonitor> log)
    : BackgroundService
{
    public const string TitleEdgeUp = "Ajandan veri gelmiyor (saha router'ı ayakta)";
    public const string TitleEdgeDown = "Saha erişilemiyor";

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var interval = TimeSpan.FromSeconds(Math.Max(1, options.Value.Silence.CheckIntervalSeconds));
        using var timer = new PeriodicTimer(interval, time);
        try
        {
            do
            {
                try { await CheckOnceAsync(stoppingToken); }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    log.LogError(ex, "Sessizlik denetimi başarısız");
                }
            }
            while (await timer.WaitForNextTickAsync(stoppingToken));
        }
        catch (OperationCanceledException) { }
    }

    /// <summary>Tüm sahaları bir kez denetler (testler doğrudan çağırır).</summary>
    public async Task CheckOnceAsync(CancellationToken ct = default)
    {
        List<string> ids;
        await using (var scope = scopes.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<SahaNetDb>();
            ids = await db.Sites.AsNoTracking().Where(s => s.LastSeenAt != null).Select(s => s.Id).ToListAsync(ct);
        }
        await Task.WhenAll(ids.Select(id => CheckSiteAsync(id, ct)));
    }

    private async Task CheckSiteAsync(string siteId, CancellationToken ct)
    {
        try
        {
            await using var scope = scopes.CreateAsyncScope();
            var sp = scope.ServiceProvider;
            var db = sp.GetRequiredService<SahaNetDb>();
            var incidents = sp.GetRequiredService<IncidentService>();
            var prober = sp.GetRequiredService<IEdgeProber>();
            var locks = sp.GetRequiredService<SiteLocks>();

            using var _ = await locks.AcquireAsync(siteId, ct);
            var site = await db.Sites.FindAsync([siteId], ct);
            if (site?.LastSeenAt is null) return; // hiç bağlanmamış saha Unknown kalır

            var now = time.GetUtcNow().UtcDateTime;
            var threshold = TimeSpan.FromSeconds(options.Value.Silence.ThresholdSeconds);
            var silent = await db.Incidents.FirstOrDefaultAsync(
                i => i.SiteId == siteId && i.ResolvedAt == null && i.Code == FindingCode.SiteSilent, ct);

            if (silent is null && now - site.LastSeenAt.Value <= threshold) return;

            var edgeUp = await prober.IsReachableAsync(site.EdgeIp, ct);
            var (title, detail) = Describe(site, edgeUp);

            if (silent is null)
            {
                var since = site.LastSnapshotAt ?? site.LastSeenAt;
                incidents.Open(site, FindingCode.SiteSilent, null, Severity.Critical, title, detail,
                    Playbook.TeamFor(FindingCode.SiteSilent), [], silenceStartedAt: since);
                await incidents.CommitAsync(ct);
                await sp.GetRequiredService<ILiveNotifier>().SiteUpdatedAsync(await ViewBuilder.SummaryAsync(db, site, ct));
            }
            else
            {
                // Başlık yalnız kötüleşince değişir ("erişilemiyor"); hat dönerken ajan verisi gelmeden önceki
                // kısa "uç ayakta" anı açılıştaki teşhisi ezmesin, güncel uç durumu ayrıntıda görünür.
                var keepTitle = title == TitleEdgeDown ? title : silent.Title;
                if (edgeUp && keepTitle == TitleEdgeDown)
                    detail = $"Sahanın dış ucu ({site.EdgeIp}) yeniden yanıt veriyor; hat dönüyor olabilir, ajandan veri bekleniyor.";
                incidents.Update(silent, site.Name, silent.Severity, keepTitle, detail, []);
                await incidents.CommitAsync(ct);
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            log.LogError(ex, "Saha sessizlik denetimi başarısız: {Site}", siteId);
        }
    }

    private static (string Title, string Detail) Describe(SiteEntity site, bool edgeUp)
    {
        var lastData = AlertComposer.FormatLocal(site.LastSeenAt!.Value);
        return edgeUp
            ? (TitleEdgeUp,
               $"Sahanın dış ucu ({site.EdgeIp}) ping'e yanıt veriyor ama ajandan veri gelmiyor (son veri {lastData}). Sorun sahanın içinde: ajan, ajanın sunucusu ya da yerel ağ.")
            : (TitleEdgeDown,
               $"Sahanın dış ucu ({site.EdgeIp ?? "bilinmiyor"}) yanıt vermiyor (son veri {lastData}). WAN hattı kopuk ya da sahada enerji yok; bağlantı dönünce kök neden kesinleşecek.");
    }
}
