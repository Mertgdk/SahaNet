using SahaNet.Core.Contracts;

namespace SahaNet.Agent.Probes;

/// <summary>TTL 1..MaxHops için ping gönderir. Atlamalar paralel ölçülür (toplam süre ≈ tek zaman aşımı); hedefe ulaşılan ilk TTL'de kesilir.</summary>
public sealed class TracerouteProbe(IPingTransport transport, TimeProvider time)
{
    private const int HopTimeoutMs = 1000;

    public async Task<TracerouteResult> RunAsync(string target, int maxHops, CancellationToken ct)
    {
        var attempts = await Task.WhenAll(Enumerable.Range(1, maxHops)
            .Select(ttl => transport.SendAsync(target, HopTimeoutMs, ttl, ct)));

        var hops = new List<TracerouteHop>();
        var reached = false;
        for (var i = 0; i < attempts.Length; i++)
        {
            var a = attempts[i];
            hops.Add(new TracerouteHop(i + 1, a.Address?.ToString(), a.RttMs is { } r ? Math.Round(r, 2) : null));
            if (a.Success) { reached = true; break; }
        }
        return new TracerouteResult(target, time.GetUtcNow(), reached, hops);
    }
}

/// <summary>Traceroute ne zaman çalışmalı: süre dolunca ya da WAN durumu "sorun yok"tan "sorun var"a geçince.</summary>
public sealed class TracerouteScheduler(TimeSpan interval)
{
    private DateTimeOffset? _lastRun;
    private bool _wanProblem;

    public bool IsDue(DateTimeOffset now) => _lastRun is null || now - _lastRun >= interval;

    public void MarkRun(DateTimeOffset now) => _lastRun = now;

    /// <summary>Yerel teşhisin WAN durumunu bildirir; sorunsuzdan sorunluya geçişte true döner.</summary>
    public bool ObserveWan(bool wanProblem)
    {
        var transitioned = wanProblem && !_wanProblem;
        _wanProblem = wanProblem;
        return transitioned;
    }
}
