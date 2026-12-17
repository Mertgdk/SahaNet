using System.Net;
using System.Net.Http.Json;
using System.Net.Sockets;
using Microsoft.Extensions.Logging;
using SahaNet.Agent.Buffering;
using SahaNet.Core;
using SahaNet.Core.Contracts;

namespace SahaNet.Agent.Upload;

public enum UploadOutcome { Idle, Sent, Failed }

/// <summary>"Önce kaydet, sonra gönder": tamponun en eski kayıtlarını merkeze yollar, yalnız 2xx sonrası siler.</summary>
public sealed class SnapshotUploader(
    ISnapshotBuffer buffer, HttpClient http, UploadState state, AgentOptions options, AgentInfo info,
    TimeProvider time, ILogger<SnapshotUploader> log)
{
    private readonly Uri _endpoint = new(options.Server.Url.TrimEnd('/') + "/api/agent/v1/snapshots");

    public async Task<UploadOutcome> TryUploadAsync(CancellationToken ct)
    {
        var batch = buffer.PeekOldest(options.Server.BatchSize);
        if (batch.Count == 0) return UploadOutcome.Idle;

        var wasFailing = state.ConsecutiveFailures > 0;
        var payload = new SnapshotBatch(options.SiteId, info, batch.Select(b => b.Snapshot).ToList());
        try
        {
            using var response = await http.PostAsJsonAsync(_endpoint, payload, SahaNetJson.Options, ct);
            if (!response.IsSuccessStatusCode)
            {
                Fail($"HTTP {(int)response.StatusCode}", wasFailing, response.StatusCode == HttpStatusCode.Forbidden);
                return UploadOutcome.Failed;
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            Fail(Describe(ex), wasFailing, false);
            return UploadOutcome.Failed;
        }

        var backlog = buffer.Count();
        buffer.Delete(batch.Select(b => b.Id));
        state.RecordSuccess(time.GetUtcNow());
        if (wasFailing) log.LogInformation("Bağlantı geri geldi, {Backlog} ölçüm bekliyor.", backlog);
        return UploadOutcome.Sent;
    }

    private void Fail(string error, bool wasFailing, bool forbidden)
    {
        var previous = state.LastError;
        state.RecordFailure(error);
        if (!wasFailing) log.LogWarning("Merkezle bağlantı koptu: {Error}", error);
        if (forbidden && previous != error)
            log.LogError("Merkez isteği reddetti (HTTP 403): istemci sertifikası bu sahaya ait değil ya da saha kimliği uyuşmuyor. Sertifikayı ve SiteId'yi kontrol edin.");
    }

    internal static string Describe(Exception ex) => ex switch
    {
        TaskCanceledException or TimeoutException => "Zaman aşımı",
        HttpRequestException h when h.HttpRequestError == HttpRequestError.SecureConnectionError => "TLS hatası",
        HttpRequestException h when h.HttpRequestError == HttpRequestError.NameResolutionError => "Ad çözülemedi",
        HttpRequestException { InnerException: SocketException s } => s.SocketErrorCode switch
        {
            SocketError.ConnectionRefused => "Bağlantı reddedildi",
            SocketError.TimedOut => "Zaman aşımı",
            SocketError.HostUnreachable or SocketError.NetworkUnreachable => "Ağa ulaşılamıyor",
            _ => "Bağlantı kurulamadı",
        },
        System.Security.Authentication.AuthenticationException => "TLS hatası",
        HttpRequestException { InnerException: System.Security.Authentication.AuthenticationException } => "TLS hatası",
        HttpRequestException => "Bağlantı kurulamadı",
        _ => "Gönderim hatası",
    };

    /// <summary>Üstel geri çekilme: 1, 2, 4... sn, üst sınıra kadar; sonra ±%20 sapma. jitter01 [0,1).</summary>
    public static TimeSpan Backoff(int consecutiveFailures, int maxSeconds, double jitter01)
    {
        var exp = Math.Min(Math.Max(consecutiveFailures - 1, 0), 20);
        var seconds = Math.Min(maxSeconds, Math.Pow(2, exp));
        return TimeSpan.FromSeconds(seconds * (0.8 + 0.4 * jitter01));
    }
}
