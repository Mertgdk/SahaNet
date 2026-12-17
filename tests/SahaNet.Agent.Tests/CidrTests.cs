using SahaNet.Agent.Discovery;

namespace SahaNet.Agent.Tests;

public class CidrTests
{
    [Fact]
    public void Slash24_expands_to_254_hosts_without_network_and_broadcast()
    {
        var hosts = Cidr.Expand("10.1.0.0/24");
        Assert.Equal(254, hosts.Count);
        Assert.Equal("10.1.0.1", hosts[0].ToString());
        Assert.Equal("10.1.0.254", hosts[^1].ToString());
    }

    [Fact]
    public void Slash30_has_two_hosts()
    {
        Assert.Equal(["192.168.5.1", "192.168.5.2"], Cidr.Expand("192.168.5.0/30").Select(h => h.ToString()));
    }

    [Fact]
    public void Slash32_is_the_single_address_and_slash31_has_two()
    {
        Assert.Equal(["10.0.0.7"], Cidr.Expand("10.0.0.7/32").Select(h => h.ToString()));
        Assert.Equal(2, Cidr.Expand("10.0.0.6/31").Count);
    }

    [Fact]
    public void Host_bits_in_the_address_are_masked_off()
    {
        var c = Cidr.Parse("10.1.0.77/24");
        Assert.True(c.Contains(System.Net.IPAddress.Parse("10.1.0.200")));
        Assert.False(c.Contains(System.Net.IPAddress.Parse("10.1.1.1")));
    }

    [Theory]
    [InlineData("")]
    [InlineData("abc")]
    [InlineData("10.0.0.0")]
    [InlineData("10.0.0.0/33")]
    [InlineData("10.0.0.0/-1")]
    [InlineData("10.0.0.0/8")]
    [InlineData("10.0.0/24")]
    [InlineData("300.0.0.0/24")]
    [InlineData("::1/64")]
    public void Invalid_cidr_is_rejected(string text)
    {
        Assert.False(Cidr.TryParse(text, out _));
        Assert.Throws<FormatException>(() => Cidr.Expand(text));
    }
}
