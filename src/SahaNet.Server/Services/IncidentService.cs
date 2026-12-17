using System.Text.Json;
using SahaNet.Core;
using SahaNet.Core.Contracts;
using SahaNet.Server.Data;
using SahaNet.Server.Hubs;

namespace SahaNet.Server.Services;

/// <summary>
/// Olay açma/kapatma/güncelleme işlemleri. Değişiklikler CommitAsync ile kaydedilir; kayıttan sonra
/// bildirim kuyruğa girer ve panele değişen olaylar itilir.
/// </summary>
public sealed class IncidentService(
    SahaNetDb db, AlertComposer composer, AlertQueue queue, ILiveNotifier notifier, TimeProvider time)
{
    private readonly List<(IncidentEntity Incident, string SiteName, AlertKind? Alert)> pending = [];

    public IncidentEntity Open(SiteEntity site, FindingCode code, string? targetId, Severity severity,
        string title, string detail, string team, IReadOnlyList<string> affectedIds, DateTime? silenceStartedAt = null)
    {
        var now = time.GetUtcNow().UtcDateTime;
        var incident = new IncidentEntity
        {
            SiteId = site.Id,
            Code = code,
            TargetId = targetId,
            Severity = severity,
            Title = title,
            Detail = detail,
            Team = team,
            AffectedIds = JsonSerializer.Serialize(affectedIds, SahaNetJson.Options),
            OpenedAt = now,
            LastSeenAt = now,
            SilenceStartedAt = silenceStartedAt,
        };
        db.Incidents.Add(incident);
        pending.Add((incident, site.Name, AlertKind.Opened));
        return incident;
    }

    public void Resolve(IncidentEntity incident, string siteName)
    {
        incident.ResolvedAt = time.GetUtcNow().UtcDateTime;
        pending.Add((incident, siteName, AlertKind.Resolved));
    }

    /// <summary>Kesinti doğrulaması: olayı kapatır ve doğrulanan kök nedeni yazar.</summary>
    public void Confirm(IncidentEntity incident, string siteName, OutageVerdict verdict)
    {
        incident.ResolvedAt = time.GetUtcNow().UtcDateTime;
        incident.ConfirmedCause = verdict.Cause.ToString();
        incident.ConfirmedTitle = verdict.Title;
        incident.ConfirmedExplanation = verdict.Explanation;
        incident.Coverage = verdict.Coverage;
        pending.Add((incident, siteName, AlertKind.Confirmed));
    }

    /// <summary>Açık olayın başlık/ayrıntısı değiştiyse günceller (bildirim gitmez, panele itilir).</summary>
    public void Update(IncidentEntity incident, string siteName, Severity severity, string title, string detail,
        IReadOnlyList<string> affectedIds)
    {
        incident.LastSeenAt = time.GetUtcNow().UtcDateTime;
        var affected = JsonSerializer.Serialize(affectedIds, SahaNetJson.Options);
        if (incident.Severity == severity && incident.Title == title && incident.Detail == detail && incident.AffectedIds == affected)
            return;
        incident.Severity = severity;
        incident.Title = title;
        incident.Detail = detail;
        incident.AffectedIds = affected;
        pending.Add((incident, siteName, null));
    }

    public async Task CommitAsync(CancellationToken ct = default)
    {
        await db.SaveChangesAsync(ct);
        var now = time.GetUtcNow().UtcDateTime;
        var items = pending.ToList();
        pending.Clear();
        foreach (var (incident, siteName, alert) in items)
        {
            if (alert is { } kind) queue.Enqueue(composer.Compose(kind, incident, siteName, now));
            await notifier.IncidentChangedAsync(ViewBuilder.Incident(incident, siteName));
        }
    }
}
