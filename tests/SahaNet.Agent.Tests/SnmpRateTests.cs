using SahaNet.Agent.Probes;

namespace SahaNet.Agent.Tests;

public class SnmpRateTests
{
    private static readonly DateTimeOffset T0 = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);

    [Fact]
    public void First_sample_has_no_rate_then_computes_bits_per_second()
    {
        var calc = new SnmpRateCalculator();
        Assert.Equal((null, null), calc.Update("sw", 1, 1000, 2000, T0));
        var (inBps, outBps) = calc.Update("sw", 1, 2000, 4000, T0.AddSeconds(5));
        Assert.Equal(1600, inBps);   // 1000 bayt * 8 / 5 sn
        Assert.Equal(3200, outBps);
    }

    [Fact]
    public void Counter_wrap_at_32_bits_is_handled()
    {
        var calc = new SnmpRateCalculator();
        calc.Update("sw", 1, 4_294_967_000, 0, T0);
        var (inBps, _) = calc.Update("sw", 1, 704, 0, T0.AddSeconds(1)); // 296 + 704 = 1000 bayt
        Assert.Equal(8000, inBps);
    }

    [Fact]
    public void Devices_and_interfaces_are_tracked_separately()
    {
        var calc = new SnmpRateCalculator();
        calc.Update("a", 1, 0, 0, T0);
        Assert.Equal((null, null), calc.Update("b", 1, 500, 500, T0.AddSeconds(1)));
        Assert.Equal((null, null), calc.Update("a", 2, 500, 500, T0.AddSeconds(1)));
        Assert.Equal(4000, calc.Update("a", 1, 500, 0, T0.AddSeconds(1)).InBps);
    }

    [Fact]
    public void Zero_elapsed_time_gives_no_rate()
    {
        var calc = new SnmpRateCalculator();
        calc.Update("a", 1, 0, 0, T0);
        Assert.Equal((null, null), calc.Update("a", 1, 100, 100, T0));
    }
}
