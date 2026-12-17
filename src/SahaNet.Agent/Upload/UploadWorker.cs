using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace SahaNet.Agent.Upload;

public sealed class UploadWorker(
    SnapshotUploader uploader, UploadState state, IOptions<AgentOptions> options, TimeProvider time, ILogger<UploadWorker> log)
    : BackgroundService
{
    private static readonly TimeSpan IdleDelay = TimeSpan.FromSeconds(1);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var max = options.Value.Server.MaxBackoffSeconds;
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                var outcome = await uploader.TryUploadAsync(stoppingToken);
                if (outcome == UploadOutcome.Sent) continue; // birikim varsa beklemeden devam; yoksa sonraki tur Idle döner
                var delay = outcome == UploadOutcome.Failed
                    ? SnapshotUploader.Backoff(state.ConsecutiveFailures, max, Random.Shared.NextDouble())
                    : IdleDelay;
                await Task.Delay(delay, time, stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                log.LogError(ex, "Yükleyici beklenmeyen hata verdi; 5 sn sonra yeniden denenecek.");
                await Task.Delay(TimeSpan.FromSeconds(5), time, stoppingToken);
            }
        }
    }
}
