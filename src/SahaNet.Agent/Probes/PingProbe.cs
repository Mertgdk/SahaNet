using System.Diagnostics;
using System.Net;
using System.Net.NetworkInformation;
using SahaNet.Core.Contracts;

namespace SahaNet.Agent.Probes;

/// <summary>Tek bir ICMP denemesinin sonucu. Address: yanıtı veren düğüm (traceroute için).</summary>
public sealed record PingAttempt(bool Success, double? RttMs, IPAddress? Address, bool TtlExpired = false);

public interface IPingTransport
{
    Task<PingAttempt> SendAsync(string target, int timeoutMs, int? ttl, CancellationToken ct);
}

public sealed class SystemPingTransport : IPingTransport
{
    public async Task<PingAttempt> SendAsync(string target, int timeoutMs, int? ttl, CancellationToken ct)
    {
        try
        {
            using var ping = new Ping();
            var options = ttl is { } t ? new PingOptions(t, true) : null;
            var sw = Stopwatch.StartNew();
            var reply = await ping.SendPingAsync(
                IPAddress.TryParse(target, out var ip) ? ip : (await Dns.GetHostAddressesAsync(target, ct)).First(a => a.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork),
                TimeSpan.FromMilliseconds(timeoutMs), null, options, ct);
            sw.Stop();
            return reply.Status switch
            {
                IPStatus.Success => new PingAttempt(true, sw.Elapsed.TotalMilliseconds, reply.Address),
                IPStatus.TtlExpired or IPStatus.TimeExceeded => new PingAttempt(false, sw.Elapsed.TotalMilliseconds, reply.Address, true),
                _ => new PingAttempt(false, null, null),
            };
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception) // çözümlenemeyen ad, ağ yok vb.: yanıt yok sayılır
        {
            return new PingAttempt(false, null, null);
        }
    }
}

public static class PingStats
{
    /// <summary>RTT listesi gönderim sırasındadır; null = yanıt yok. Jitter: ardışık alınan RTT'lerin farklarının ortalaması.</summary>
    public static PingResult Compute(string target, IReadOnlyList<double?> rtts)
    {
        var got = rtts.Where(r => r.HasValue).Select(r => r!.Value).ToList();
        if (got.Count == 0) return new PingResult(target, rtts.Count, 0, null, null, null, null);
        double? jitter = null;
        if (got.Count > 1)
        {
            double sum = 0;
            for (var i = 1; i < got.Count; i++) sum += Math.Abs(got[i] - got[i - 1]);
            jitter = Round(sum / (got.Count - 1));
        }
        return new PingResult(target, rtts.Count, got.Count, Round(got.Average()), Round(got.Min()), Round(got.Max()), jitter);
    }

    private static double Round(double v) => Math.Round(v, 2);
}

public sealed class PingProbe(IPingTransport transport, TimeProvider time)
{
    public async Task<PingResult> RunAsync(string target, PingSettings settings, CancellationToken ct)
    {
        // Paketler IntervalMs arayla gönderilir ama birbirinin yanıtını beklemez: hedef ölüyken süre
        // Count x TimeoutMs (4 x 1,5 = 6 sn) yerine (Count-1) x IntervalMs + TimeoutMs (~2 sn) olur ve ölçüm döngüsüne sığar.
        var attempts = Enumerable.Range(0, settings.Count).Select(async i =>
        {
            if (i > 0 && settings.IntervalMs > 0)
                await Task.Delay(TimeSpan.FromMilliseconds(settings.IntervalMs * i), time, ct);
            var a = await transport.SendAsync(target, settings.TimeoutMs, null, ct);
            return a.Success ? a.RttMs : null;
        });
        var rtts = await Task.WhenAll(attempts);
        return PingStats.Compute(target, rtts);
    }
}
