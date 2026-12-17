using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SahaNet.Core;
using SahaNet.Core.Contracts;
using SahaNet.Core.Diagnostics;
using SahaNet.Server.Api;
using SahaNet.Server.Data;

namespace SahaNet.Server.Services;

/// <summary>Veritabanı kayıtlarından panel görünümlerini üretir.</summary>
public static class ViewBuilder
{
    public static DateTimeOffset Utc(DateTime value) => new(DateTime.SpecifyKind(value, DateTimeKind.Utc));
    public static DateTimeOffset? Utc(DateTime? value) => value is null ? null : Utc(value.Value);

    public static T? Deserialize<T>(string? json) where T : class
        => string.IsNullOrEmpty(json) ? null : JsonSerializer.Deserialize<T>(json, SahaNetJson.Options);

    public static List<string> ParseIds(string json)
        => JsonSerializer.Deserialize<List<string>>(json, SahaNetJson.Options) ?? [];

    /// <summary>En düşük kayıplı (eşitlikte en düşük gecikmeli) WAN hedefi.</summary>
    public static PingResult? BestWan(Snapshot s)
        => s.Wan.OrderBy(w => w.LossPct).ThenBy(w => w.RttAvgMs ?? double.MaxValue).FirstOrDefault();

    public static async Task<SiteSummary> SummaryAsync(SahaNetDb db, SiteEntity site, CancellationToken ct)
    {
        var open = await db.Incidents.AsNoTracking()
            .Where(i => i.SiteId == site.Id && i.ResolvedAt == null).ToListAsync(ct);
        return Summary(site, open);
    }

    public static async Task<List<SiteSummary>> SummariesAsync(SahaNetDb db, CancellationToken ct)
    {
        var sites = await db.Sites.AsNoTracking().OrderBy(s => s.Name).ToListAsync(ct);
        var open = await db.Incidents.AsNoTracking().Where(i => i.ResolvedAt == null).ToListAsync(ct);
        return sites.Select(s => Summary(s, open.Where(i => i.SiteId == s.Id).ToList())).ToList();
    }

    public static SiteSummary Summary(SiteEntity site, IReadOnlyList<IncidentEntity> openIncidents)
    {
        var silent = openIncidents.FirstOrDefault(i => i.Code == FindingCode.SiteSilent);
        var snapshot = Deserialize<Snapshot>(site.LastSnapshotJson);
        var diagnosis = Deserialize<Diagnosis>(site.LastDiagnosisJson);

        SiteHealth health;
        string headline;
        if (silent is not null) { health = SiteHealth.Silent; headline = silent.Title; }
        else if (diagnosis is null) { health = SiteHealth.Unknown; headline = "Henüz veri gelmedi"; }
        else { health = diagnosis.Health; headline = diagnosis.Headline; }

        var wan = snapshot is null ? null : BestWan(snapshot);
        return new SiteSummary
        {
            Id = site.Id,
            Name = site.Name,
            Lat = site.Lat,
            Lon = site.Lon,
            LinkType = site.LinkType,
            Health = health,
            Headline = headline,
            LastSeenAt = Utc(site.LastSeenAt),
            EdgeIp = site.EdgeIp,
            AgentOs = site.AgentOs,
            AgentVersion = site.AgentVersion,
            LanRttMs = snapshot?.LanGateway.RttAvgMs,
            Wan = wan is null ? null : new WanSummary(wan.RttAvgMs, wan.LossPct, wan.JitterMs),
            OpenIncidents = openIncidents.Count,
        };
    }

    public static async Task<SiteDetail> DetailAsync(SahaNetDb db, SiteEntity site, CancellationToken ct)
    {
        var summary = await SummaryAsync(db, site, ct);
        var snapshot = Deserialize<Snapshot>(site.LastSnapshotJson);
        var diagnosis = Deserialize<Diagnosis>(site.LastDiagnosisJson);
        var discovered = await db.DiscoveredHosts.AsNoTracking().Where(h => h.SiteId == site.Id)
            .OrderBy(h => h.Ip).ToListAsync(ct);
        var discoveredViews = discovered
            .Select(h => new DiscoveredView(h.Ip, h.Mac, h.Source, h.KnownDeviceId, Utc(h.FirstSeen), Utc(h.LastSeen))).ToList();

        if (snapshot is null || diagnosis is null)
            return new SiteDetail(summary) { Discovered = discoveredViews };

        var states = DeviceStateResolver.Resolve(snapshot, diagnosis);
        var silent = summary.Health == SiteHealth.Silent;
        var devices = snapshot.Devices.Select(d =>
        {
            var state = states.TryGetValue(d.DeviceId, out var st) ? st : new DeviceState(DeviceHealth.Unknown, null);
            // Saha sessizken son bilinen durum güncel sayılmaz
            if (silent) state = new DeviceState(DeviceHealth.Unknown, "Saha sessiz; son durum belirsiz");
            return new DeviceView(d.DeviceId, d.Name, d.Kind.ToString(), d.Ip, d.ParentId, state.State, state.Note,
                d.Ping.RttAvgMs,
                d.Tcp.Select(t => new TcpView(t.Port, t.Open)).ToList(),
                d.Snmp is null ? null : new SnmpView(d.Snmp.Ok, d.Snmp.SysName, d.Snmp.UptimeSeconds,
                    d.Snmp.Interfaces.Select(i => new InterfaceView(i.Name, i.AdminUp, i.OperUp, i.InBps, i.OutBps)).ToList()));
        }).ToList();

        return new SiteDetail(summary)
        {
            LanGateway = new LanGatewayView(snapshot.LanGateway.Target, snapshot.LanGateway.Reachable, snapshot.LanGateway.RttAvgMs),
            WanTargets = snapshot.Wan.Select(w => new WanTargetView(w.Target, w.Reachable, w.RttAvgMs, w.LossPct, w.JitterMs)).ToList(),
            Dns = snapshot.Dns.Select(d => new DnsView(d.Name, d.Ok, d.DurationMs, d.Error)).ToList(),
            Devices = devices,
            Findings = diagnosis.Findings
                .Select(f => new FindingView(f.Code.ToString(), f.Severity.ToString(), f.Title, f.Detail, f.Team, f.TargetId, f.AffectedIds)).ToList(),
            Discovered = discoveredViews,
            Traceroute = snapshot.Traceroute is null ? null : new TracerouteView(snapshot.Traceroute.Target, snapshot.Traceroute.At,
                snapshot.Traceroute.Reached, snapshot.Traceroute.Hops.Select(h => new HopView(h.Ttl, h.Address, h.RttMs)).ToList()),
        };
    }

    public static IncidentView Incident(IncidentEntity i, string siteName)
    {
        // Doğrulanmış kesintide aksiyon, doğrulanan nedene göre verilir
        var action = Enum.TryParse<OutageCause>(i.ConfirmedCause, out var cause) && Enum.IsDefined(cause)
            ? Playbook.ActionFor(cause)
            : Playbook.ActionFor(i.Code);
        return new IncidentView(i.Id, i.SiteId, siteName, i.Code.ToString(), i.Severity, i.Title, i.Detail,
            i.Team, Playbook.TeamName(i.Team), action, i.TargetId, ParseIds(i.AffectedIds),
            Utc(i.OpenedAt), Utc(i.ResolvedAt), i.ConfirmedCause, i.ConfirmedTitle, i.ConfirmedExplanation, i.Coverage);
    }
}
