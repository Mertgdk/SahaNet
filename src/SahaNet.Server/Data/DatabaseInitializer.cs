using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace SahaNet.Server.Data;

/// <summary>Açılışta veritabanını hazırlar: Postgres başlayana kadar yeniden dener, migration uygular, yapılandırmadaki sahaları yazar.</summary>
public sealed class DatabaseInitializer(
    IServiceScopeFactory scopes, IOptions<ServerOptions> options, ILogger<DatabaseInitializer> logger) : IHostedService
{
    private const int MaxAttempts = 60;

    public async Task StartAsync(CancellationToken ct)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                var db = scope.ServiceProvider.GetRequiredService<SahaNetDb>();
                if (db.Database.IsNpgsql()) await db.Database.MigrateAsync(ct);
                else await db.Database.EnsureCreatedAsync(ct);
                await SyncSitesAsync(db, ct);
                logger.LogInformation("Veritabanı hazır.");
                return;
            }
            catch (Exception ex) when (attempt < MaxAttempts && !ct.IsCancellationRequested)
            {
                logger.LogWarning("Veritabanı henüz hazır değil ({Attempt}/{Max}): {Message}", attempt, MaxAttempts, ex.Message);
                await Task.Delay(TimeSpan.FromSeconds(2), ct);
            }
        }
    }

    public Task StopAsync(CancellationToken ct) => Task.CompletedTask;

    private async Task SyncSitesAsync(SahaNetDb db, CancellationToken ct)
    {
        foreach (var cfg in options.Value.Sites)
        {
            if (string.IsNullOrWhiteSpace(cfg.Id)) continue;
            var site = await db.Sites.FindAsync([cfg.Id], ct);
            if (site is null)
            {
                site = new SiteEntity { Id = cfg.Id };
                db.Sites.Add(site);
            }
            site.Name = string.IsNullOrWhiteSpace(cfg.Name) ? cfg.Id : cfg.Name;
            site.Lat = cfg.Lat;
            site.Lon = cfg.Lon;
            site.LinkType = cfg.LinkType;
            if (!string.IsNullOrWhiteSpace(cfg.EdgeIp)) site.EdgeIp = cfg.EdgeIp;
        }
        await db.SaveChangesAsync(ct);
    }
}
