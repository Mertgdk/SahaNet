using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using SahaNet.Server.Data;

namespace SahaNet.Server.Services;

/// <summary>Saklama süresini aşan ham ölçümleri siler (Retention:Days).</summary>
public sealed class RetentionService(
    IServiceScopeFactory scopes, IOptions<ServerOptions> options, TimeProvider time, ILogger<RetentionService> log)
    : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromHours(1), time);
        try
        {
            do
            {
                try { await PurgeAsync(stoppingToken); }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    log.LogError(ex, "Eski ölçümler silinemedi");
                }
            }
            while (await timer.WaitForNextTickAsync(stoppingToken));
        }
        catch (OperationCanceledException) { }
    }

    public async Task<int> PurgeAsync(CancellationToken ct = default)
    {
        var cutoff = time.GetUtcNow().UtcDateTime - TimeSpan.FromDays(options.Value.Retention.Days);
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<SahaNetDb>();
        var deleted = await db.Snapshots.Where(s => s.MeasuredAt < cutoff).ExecuteDeleteAsync(ct);
        if (deleted > 0) log.LogInformation("{Count} eski ölçüm silindi", deleted);
        return deleted;
    }
}
