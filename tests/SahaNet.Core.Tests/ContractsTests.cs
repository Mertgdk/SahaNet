using SahaNet.Core.Contracts;
using SahaNet.Core.Diagnostics;

namespace SahaNet.Core.Tests;

public class ContractsTests
{
    [Theory]
    [InlineData(10, 10, 0.0)]
    [InlineData(10, 6, 40.0)]
    [InlineData(3, 2, 33.3)]
    [InlineData(10, 0, 100.0)]
    [InlineData(0, 0, 100.0)]
    public void PingResult_LossPct(int sent, int received, double expected) =>
        Assert.Equal(expected, new PingResult("x", sent, received, null, null, null, null).LossPct);

    [Theory]
    [InlineData(10, 1, true)]
    [InlineData(10, 0, false)]
    [InlineData(0, 0, false)]
    public void PingResult_Reachable(int sent, int received, bool expected) =>
        Assert.Equal(expected, new PingResult("x", sent, received, null, null, null, null).Reachable);

    [Fact]
    public void Diagnosis_Headline_NormalWhenNoFindings() =>
        Assert.Equal("Normal", new Diagnosis(SiteHealth.Ok, []).Headline);

    [Fact]
    public void Diagnosis_Headline_IsFirstFindingTitle()
    {
        var f1 = new Finding(FindingCode.WanDown, Severity.Critical, null, "birinci", "", [], "ag");
        var f2 = new Finding(FindingCode.DnsFailure, Severity.Warning, null, "ikinci", "", [], "sistem");
        Assert.Equal("birinci", new Diagnosis(SiteHealth.Critical, [f1, f2]).Headline);
    }

    [Theory]
    [InlineData(LinkType.Fiber, 100, 2, 30)]
    [InlineData(LinkType.Cellular, 300, 5, 80)]
    [InlineData(LinkType.Satellite, 1000, 5, 200)]
    public void LinkThresholds_For_MatchesSpecTable(LinkType type, double rtt, double loss, double jitter) =>
        Assert.Equal(new LinkThresholds(rtt, loss, jitter), LinkThresholds.For(type));

    [Fact]
    public void LinkThresholds_For_UndefinedLinkTypeThrows() =>
        Assert.Throws<ArgumentOutOfRangeException>(() => LinkThresholds.For((LinkType)99));
}
