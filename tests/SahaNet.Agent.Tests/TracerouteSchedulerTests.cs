using SahaNet.Agent.Probes;

namespace SahaNet.Agent.Tests;

public class TracerouteSchedulerTests
{
    private static readonly DateTimeOffset T0 = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Due_immediately_then_after_interval()
    {
        var s = new TracerouteScheduler(TimeSpan.FromSeconds(300));
        Assert.True(s.IsDue(T0));
        s.MarkRun(T0);
        Assert.False(s.IsDue(T0.AddSeconds(299)));
        Assert.True(s.IsDue(T0.AddSeconds(300)));
    }

    [Fact]
    public void Wan_transition_fires_once_per_problem_episode()
    {
        var s = new TracerouteScheduler(TimeSpan.FromSeconds(300));
        Assert.False(s.ObserveWan(false));
        Assert.True(s.ObserveWan(true));   // sorunsuz -> sorunlu
        Assert.False(s.ObserveWan(true));  // sorun sürüyor
        Assert.False(s.ObserveWan(false)); // düzeldi
        Assert.True(s.ObserveWan(true));   // yeniden bozuldu
    }
}
