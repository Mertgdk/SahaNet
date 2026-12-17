using Microsoft.EntityFrameworkCore;
using SahaNet.Server.Data;
using SahaNet.Server.Services;

namespace SahaNet.Server.Api;

public static class PanelApi
{
    public static void Map(WebApplication app)
    {
        app.MapGet("/api/health", async (SahaNetDb db, CancellationToken ct) =>
        {
            var ok = await db.Database.CanConnectAsync(ct);
            return Results.Json(new HealthView(ok ? "ok" : "degraded", ok ? "ok" : "unreachable"),
                statusCode: ok ? StatusCodes.Status200OK : StatusCodes.Status503ServiceUnavailable);
        });

        app.MapGet("/api/sites", async (SahaNetDb db, CancellationToken ct)
            => Results.Ok(await ViewBuilder.SummariesAsync(db, ct)));

        app.MapGet("/api/sites/{id}", async (string id, SahaNetDb db, CancellationToken ct) =>
        {
            var site = await db.Sites.AsNoTracking().FirstOrDefaultAsync(s => s.Id == id, ct);
            return site is null ? Results.NotFound() : Results.Ok(await ViewBuilder.DetailAsync(db, site, ct));
        });

        app.MapGet("/api/sites/{id}/metrics", async (string id, int? minutes, SahaNetDb db, TimeProvider time, CancellationToken ct) =>
        {
            var span = Math.Clamp(minutes ?? 60, 1, 1440);
            var since = time.GetUtcNow().UtcDateTime - TimeSpan.FromMinutes(span);
            var rows = await db.Snapshots.AsNoTracking()
                .Where(s => s.SiteId == id && s.MeasuredAt >= since)
                .OrderBy(s => s.MeasuredAt)
                .Select(s => new { s.MeasuredAt, s.LanRttMs, s.WanRttMs, s.WanLossPct, s.WanJitterMs, s.IsLate })
                .ToListAsync(ct);
            return Results.Ok(rows.Select(r => new MetricPoint(ViewBuilder.Utc(r.MeasuredAt), r.LanRttMs, r.WanRttMs,
                r.WanLossPct, r.WanJitterMs, r.IsLate)));
        });

        app.MapGet("/api/incidents", async (string? status, string? siteId, int? limit, SahaNetDb db, CancellationToken ct) =>
        {
            var query = db.Incidents.AsNoTracking().AsQueryable();
            if (string.Equals(status, "open", StringComparison.OrdinalIgnoreCase)) query = query.Where(i => i.ResolvedAt == null);
            if (!string.IsNullOrEmpty(siteId)) query = query.Where(i => i.SiteId == siteId);
            var rows = await query.OrderByDescending(i => i.OpenedAt).ThenByDescending(i => i.Id)
                .Take(Math.Clamp(limit ?? 100, 1, 1000)).ToListAsync(ct);
            var names = await db.Sites.AsNoTracking().ToDictionaryAsync(s => s.Id, s => s.Name, ct);
            return Results.Ok(rows.Select(i => ViewBuilder.Incident(i, names.GetValueOrDefault(i.SiteId, i.SiteId))));
        });
    }
}
