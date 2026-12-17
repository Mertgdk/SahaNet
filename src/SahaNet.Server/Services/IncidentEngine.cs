using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using SahaNet.Core.Contracts;
using SahaNet.Server.Data;

namespace SahaNet.Server.Services;

/// <summary>Histerezis sayaçları (bellekte). Sunucu yeniden başlarsa sıfırlanır; açık olaylar veritabanından okunur.</summary>
public sealed class IncidentCounters
{
    private readonly Dictionary<string, SiteCounters> bySite = new(StringComparer.Ordinal);

    public SiteCounters For(string siteId)
    {
        lock (bySite)
        {
            if (!bySite.TryGetValue(siteId, out var c)) bySite[siteId] = c = new SiteCounters();
            return c;
        }
    }
}

public sealed class SiteCounters
{
    /// <summary>Henüz açılmamış bulgunun art arda görülme sayısı.</summary>
    public Dictionary<string, int> Seen { get; } = new(StringComparer.Ordinal);
    /// <summary>Açık olayın art arda görülmeme sayısı.</summary>
    public Dictionary<string, int> Missed { get; } = new(StringComparer.Ordinal);
}

/// <summary>
/// Olay motoru: anahtar (saha, kod, hedef); OpenAfter ardışık taze ölçümde olay açılır,
/// ResolveAfter ardışık ölçümde görülmezse kapanır; açılışta ve kapanışta birer bildirim.
/// SiteSilent ve UnknownHost bu motorun dışındadır (sessizlik izleyici ve keşif yönetir).
/// </summary>
public sealed class IncidentEngine(
    SahaNetDb db, IncidentService incidents, IncidentCounters counters, IOptions<ServerOptions> options)
{
    public static string Key(FindingCode code, string? targetId) => $"{code}|{targetId}";

    /// <summary>Tek bir taze ölçümün teşhisini işler.</summary>
    public async Task ProcessAsync(SiteEntity site, Diagnosis diagnosis, CancellationToken ct = default)
    {
        var opts = options.Value.Incidents;
        var open = await db.Incidents
            .Where(i => i.SiteId == site.Id && i.ResolvedAt == null
                        && i.Code != FindingCode.SiteSilent && i.Code != FindingCode.UnknownHost)
            .ToListAsync(ct);
        var state = counters.For(site.Id);

        var current = new Dictionary<string, Finding>(StringComparer.Ordinal);
        foreach (var f in diagnosis.Findings) current.TryAdd(Key(f.Code, f.TargetId), f);

        foreach (var (key, finding) in current)
        {
            state.Missed.Remove(key);
            var existing = open.FirstOrDefault(i => Key(i.Code, i.TargetId) == key);
            if (existing is not null)
            {
                state.Seen.Remove(key);
                incidents.Update(existing, site.Name, finding.Severity, finding.Title, finding.Detail, finding.AffectedIds);
                continue;
            }

            var seen = state.Seen.GetValueOrDefault(key) + 1;
            if (seen >= opts.OpenAfter)
            {
                state.Seen.Remove(key);
                incidents.Open(site, finding.Code, finding.TargetId, finding.Severity, finding.Title, finding.Detail,
                    finding.Team, finding.AffectedIds);
            }
            else state.Seen[key] = seen;
        }

        // Ardışık olmayan görülmeler sayılmaz
        foreach (var key in state.Seen.Keys.Where(k => !current.ContainsKey(k)).ToList()) state.Seen.Remove(key);

        foreach (var incident in open)
        {
            var key = Key(incident.Code, incident.TargetId);
            if (current.ContainsKey(key)) continue;
            var missed = state.Missed.GetValueOrDefault(key) + 1;
            if (missed >= opts.ResolveAfter)
            {
                state.Missed.Remove(key);
                incidents.Resolve(incident, site.Name);
            }
            else state.Missed[key] = missed;
        }

        await incidents.CommitAsync(ct);
    }
}
