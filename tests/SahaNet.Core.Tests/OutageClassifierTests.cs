using System.Globalization;
using SahaNet.Core.Contracts;
using SahaNet.Core.Diagnostics;

namespace SahaNet.Core.Tests;

public class OutageClassifierTests
{
    private static readonly DateTimeOffset Start = SnapshotBuilder.T0;
    private static readonly DateTimeOffset End = Start.AddSeconds(300); // aralık 30 sn: beklenen 10 ölçüm
    private const int Interval = 30;

    // i. ölçüm: Start + 30*i sn; i = 1..count
    private static List<Snapshot> Series(int count, Func<SnapshotBuilder, SnapshotBuilder> shape) =>
        Enumerable.Range(1, count)
            .Select(i => shape(SnapshotBuilder.Healthy().At(Start.AddSeconds(Interval * i))).Build(i))
            .ToList();

    private static OutageVerdict Classify(IReadOnlyList<Snapshot> snaps, bool restarted = false,
        Func<LinkType, LinkThresholds>? thresholds = null) =>
        OutageClassifier.Classify(Start, End, snaps, Interval, restarted, thresholds);

    [Fact]
    public void WanOutage_WhenMajorityShowsWanDown()
    {
        var v = Classify(Series(10, b => b.WanDown()));

        Assert.Equal(OutageCause.WanOutage, v.Cause);
        Assert.Equal(1.0, v.Coverage);
        Assert.False(v.AgentRestarted);
        Assert.Equal("WAN hattı kesintisi (doğrulandı)", v.Title);
        Assert.StartsWith("Kesinti boyunca ajan ölçmeye devam etti, yerel ağ sağlamdı, merkez hedeflerine ulaşılamadı.", v.Explanation);
        Assert.Contains("%100", v.Explanation);
        Assert.DoesNotContain("yeniden", v.Explanation);
    }

    [Fact]
    public void SiteRouterOutage_WhenMajorityShowsLanGatewayDown()
    {
        var v = Classify(Series(10, b => b.LanDown()));

        Assert.Equal(OutageCause.SiteRouterOutage, v.Cause);
        Assert.Equal("Saha router arızası", v.Title);
    }

    [Fact]
    public void CenterSideIssue_WhenMajorityShowsCenterServiceDown()
    {
        var v = Classify(Series(10, b => b.UploadFailures(5)));

        Assert.Equal(OutageCause.CenterSideIssue, v.Cause);
        Assert.Equal("Merkez taraflı sorun", v.Title);
    }

    [Fact]
    public void Undetermined_WhenNoMajorityFinding()
    {
        var v = Classify(Series(10, b => b));

        Assert.Equal(OutageCause.Undetermined, v.Cause);
        Assert.Equal(1.0, v.Coverage);
    }

    [Fact]
    public void PowerOrAgentOutage_WhenCoverageBelowHalf()
    {
        // 10 ölçüm beklenirdi, 3 geldi: kapsama %30; ölçümler WAN kopuk olsa bile güç/ajan sayılır
        var v = Classify(Series(3, b => b.WanDown()));

        Assert.Equal(OutageCause.PowerOrAgentOutage, v.Cause);
        Assert.Equal(0.3, v.Coverage, 3);
        Assert.Equal("Saha enerji kesintisi ya da ajan kapalıydı", v.Title);
        Assert.Contains("%30", v.Explanation);
    }

    [Fact]
    public void CoverageExactlyHalf_IsNotPowerOutage()
    {
        var v = Classify(Series(5, b => b.WanDown()));

        Assert.Equal(0.5, v.Coverage);
        Assert.Equal(OutageCause.WanOutage, v.Cause);
        Assert.Contains("%50", v.Explanation);
    }

    [Fact]
    public void Coverage_IsClampedToOne()
    {
        var snaps = Enumerable.Range(1, 20)
            .Select(i => SnapshotBuilder.Healthy().WanDown().At(Start.AddSeconds(15 * i)).Build(i)).ToList();

        var v = Classify(snaps);

        Assert.Equal(1.0, v.Coverage);
        Assert.Equal(OutageCause.WanOutage, v.Cause);
    }

    [Fact]
    public void AgentRestarted_AddsNoteToExplanation_AndFlag()
    {
        var power = Classify(Series(2, b => b), restarted: true);
        Assert.Equal(OutageCause.PowerOrAgentOutage, power.Cause);
        Assert.True(power.AgentRestarted);
        Assert.Contains("Ajan yeniden başlamış", power.Explanation);

        var wan = Classify(Series(10, b => b.WanDown()), restarted: true);
        Assert.Equal(OutageCause.WanOutage, wan.Cause);
        Assert.True(wan.AgentRestarted);
        Assert.Contains("Ajan yeniden başlamış", wan.Explanation);
    }

    [Fact]
    public void EmptyInput_IsPowerOrAgentOutageWithZeroCoverage()
    {
        var v = Classify([]);

        Assert.Equal(OutageCause.PowerOrAgentOutage, v.Cause);
        Assert.Equal(0.0, v.Coverage);
        Assert.Contains("%0", v.Explanation);
    }

    [Fact]
    public void OnlySnapshotsInsideGapCount_StartExcluded_EndIncluded()
    {
        // 4 ölçüm içeride; gapStart'ta, gapEnd'den sonra ve öncesinde birer ölçüm dışarıda
        var inside = Series(4, b => b.WanDown());
        var outside = new List<Snapshot>
        {
            SnapshotBuilder.Healthy().At(Start).Build(100),
            SnapshotBuilder.Healthy().At(Start.AddSeconds(-30)).Build(101),
            SnapshotBuilder.Healthy().At(End.AddSeconds(1)).Build(102),
        };

        var v = Classify([.. outside, .. inside]);

        Assert.Equal(0.4, v.Coverage, 3);
        Assert.Equal(OutageCause.PowerOrAgentOutage, v.Cause);

        var atEnd = SnapshotBuilder.Healthy().WanDown().At(End).Build(103);
        Assert.Equal(0.5, Classify([.. inside, atEnd]).Coverage);
    }

    [Fact]
    public void Majority_NeedsMoreThanHalfOfSnapshots()
    {
        List<Snapshot> sixRouter = [.. Series(6, b => b.LanDown()), .. Series(4, b => b.WanDown())];
        Assert.Equal(OutageCause.SiteRouterOutage, Classify(Reindex(sixRouter)).Cause);

        List<Snapshot> half = [.. Series(5, b => b.LanDown()), .. Series(5, b => b.WanDown())];
        Assert.Equal(OutageCause.Undetermined, Classify(Reindex(half)).Cause);
    }

    // İki Series birleşince zamanlar çakışır; ölçümleri 1..n sıraya yeniden yerleştirir
    private static List<Snapshot> Reindex(List<Snapshot> snaps) =>
        snaps.Select((s, i) => s with { MeasuredAt = Start.AddSeconds(Interval * (i + 1)), Seq = i + 1 }).ToList();

    [Theory]
    [InlineData(0, 300)]
    [InlineData(-5, 300)]
    [InlineData(30, 0)]
    [InlineData(30, -10)]
    public void InvalidIntervalOrGap_ReturnsUndeterminedWithoutThrowing(int interval, int gapSeconds)
    {
        var v = OutageClassifier.Classify(Start, Start.AddSeconds(gapSeconds), Series(5, b => b.WanDown()), interval, false);

        Assert.Equal(OutageCause.Undetermined, v.Cause);
        Assert.Equal(0.0, v.Coverage);
    }

    [Fact]
    public void ThresholdsCallback_IsAskedForEachSnapshotLinkType()
    {
        var asked = new List<LinkType>();
        var snaps = Series(10, b => b.Link(LinkType.Satellite));

        Classify(snaps, thresholds: link =>
        {
            asked.Add(link);
            return LinkThresholds.For(link);
        });

        Assert.Equal(10, asked.Count);
        Assert.All(asked, l => Assert.Equal(LinkType.Satellite, l));
    }

    [Fact]
    public void Explanation_UsesInvariantCultureUnderTurkishLocale()
    {
        var original = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = new CultureInfo("tr-TR");
        try
        {
            var v = Classify(Series(7, b => b.WanDown()));

            Assert.Equal(OutageCause.WanOutage, v.Cause);
            Assert.Contains("%70", v.Explanation);
        }
        finally
        {
            CultureInfo.CurrentCulture = original;
        }
    }
}
