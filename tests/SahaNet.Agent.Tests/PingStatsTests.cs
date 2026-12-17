using SahaNet.Agent.Probes;

namespace SahaNet.Agent.Tests;

public class PingStatsTests
{
    [Fact]
    public void Computes_min_avg_max_and_jitter_from_consecutive_differences()
    {
        var r = PingStats.Compute("1.1.1.1", [10, 20, 15, 25]);
        Assert.Equal(4, r.Sent);
        Assert.Equal(4, r.Received);
        Assert.Equal(10, r.RttMinMs);
        Assert.Equal(25, r.RttMaxMs);
        Assert.Equal(17.5, r.RttAvgMs);
        Assert.Equal((10 + 5 + 10) / 3.0, r.JitterMs!.Value, 2); // |20-10|, |15-20|, |25-15|
        Assert.Equal(0, r.LossPct);
    }

    [Fact]
    public void Lost_replies_count_as_loss_and_jitter_uses_received_only()
    {
        var r = PingStats.Compute("x", [10, null, 14, null]);
        Assert.Equal(4, r.Sent);
        Assert.Equal(2, r.Received);
        Assert.Equal(50, r.LossPct);
        Assert.Equal(4, r.JitterMs);
    }

    [Fact]
    public void All_lost_has_no_rtt_values()
    {
        var r = PingStats.Compute("x", [null, null, null]);
        Assert.Equal(0, r.Received);
        Assert.Null(r.RttAvgMs);
        Assert.Null(r.JitterMs);
        Assert.False(r.Reachable);
        Assert.Equal(100, r.LossPct);
    }

    [Fact]
    public void Single_reply_has_no_jitter()
    {
        var r = PingStats.Compute("x", [12.5]);
        Assert.Equal(12.5, r.RttAvgMs);
        Assert.Null(r.JitterMs);
    }

    [Fact]
    public async Task Probe_sends_count_pings_and_aggregates()
    {
        var rtts = new Queue<double?>([10, null, 30]);
        var transport = new FakePing(() => rtts.Dequeue());
        var probe = new PingProbe(transport, TimeProvider.System);
        var r = await probe.RunAsync("8.8.8.8", new PingSettings { Count = 3, IntervalMs = 0, TimeoutMs = 100 }, CancellationToken.None);
        Assert.Equal(3, r.Sent);
        Assert.Equal(2, r.Received);
        Assert.Equal(20, r.RttAvgMs);
        Assert.Equal(20, r.JitterMs);
    }

    private sealed class FakePing(Func<double?> next) : IPingTransport
    {
        public Task<PingAttempt> SendAsync(string target, int timeoutMs, int? ttl, CancellationToken ct)
        {
            var v = next();
            return Task.FromResult(new PingAttempt(v.HasValue, v, null));
        }
    }
}
