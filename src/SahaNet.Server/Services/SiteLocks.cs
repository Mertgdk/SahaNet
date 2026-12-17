using System.Collections.Concurrent;

namespace SahaNet.Server.Services;

/// <summary>Aynı sahaya ait kabul, sessizlik ve olay işlemlerini sıraya koyar.</summary>
public sealed class SiteLocks
{
    private readonly ConcurrentDictionary<string, SemaphoreSlim> locks = new(StringComparer.Ordinal);

    public async Task<IDisposable> AcquireAsync(string siteId, CancellationToken ct = default)
    {
        var gate = locks.GetOrAdd(siteId, _ => new SemaphoreSlim(1, 1));
        await gate.WaitAsync(ct);
        return new Releaser(gate);
    }

    private sealed class Releaser(SemaphoreSlim gate) : IDisposable
    {
        public void Dispose() => gate.Release();
    }
}
