using System.Globalization;
using SahaNet.Core.Contracts;

namespace SahaNet.Core.Diagnostics;

/// <summary>Bağlantı döndükten sonra kesintinin kök nedenini boşluktaki ölçümlerden doğrular (TASARIM.md bölüm 7).</summary>
public static class OutageClassifier
{
    private const double MinCoverage = 0.5;

    public static OutageVerdict Classify(
        DateTimeOffset gapStart,
        DateTimeOffset gapEnd,
        IReadOnlyList<Snapshot> snapshotsInGap,
        int intervalSeconds,
        bool agentRestarted,
        Func<LinkType, LinkThresholds>? thresholds = null)
    {
        if (intervalSeconds <= 0 || gapEnd <= gapStart)
            return new OutageVerdict(OutageCause.Undetermined, 0, agentRestarted,
                "Kök neden belirlenemedi", "Boşluk aralığı ya da ölçüm aralığı geçersiz olduğundan doğrulama yapılamadı.");

        // Yalnız (gapStart, gapEnd] içindeki ölçümler sayılır
        var inGap = snapshotsInGap.Where(x => x.MeasuredAt > gapStart && x.MeasuredAt <= gapEnd).ToList();
        var expected = (gapEnd - gapStart).TotalSeconds / intervalSeconds;
        var coverage = Math.Clamp(inGap.Count / expected, 0, 1);
        var percent = Math.Round(coverage * 100, MidpointRounding.AwayFromZero).ToString("0", CultureInfo.InvariantCulture);
        var coverageText = $"Ölçüm kapsaması %{percent}.";
        var restartNote = agentRestarted ? " Ajan yeniden başlamış (BootId değişti)." : "";

        if (coverage < MinCoverage)
            return new OutageVerdict(OutageCause.PowerOrAgentOutage, coverage, agentRestarted,
                "Saha enerji kesintisi ya da ajan kapalıydı",
                $"Kesinti boyunca ajan yeterince ölçüm yapamadı. {coverageText}{restartNote}");

        var diagnoses = inGap
            .Select(x => SiteDiagnoser.Diagnose(x, thresholds?.Invoke(x.LinkType)))
            .ToList();

        // Bulgu en az ölçümlerin yarısından fazlasında görülürse çoğunluktadır
        bool Majority(FindingCode code) => diagnoses.Count(x => x.Findings.Any(f => f.Code == code)) * 2 > diagnoses.Count;

        if (Majority(FindingCode.LanGatewayDown))
            return new OutageVerdict(OutageCause.SiteRouterOutage, coverage, agentRestarted, "Saha router arızası",
                $"Kesinti boyunca ajan ölçmeye devam etti ama yerel ağ geçidi (saha router'ı) yanıt vermedi. {coverageText}{restartNote}");

        if (Majority(FindingCode.WanDown))
            return new OutageVerdict(OutageCause.WanOutage, coverage, agentRestarted, "WAN hattı kesintisi (doğrulandı)",
                $"Kesinti boyunca ajan ölçmeye devam etti, yerel ağ sağlamdı, merkez hedeflerine ulaşılamadı. {coverageText}{restartNote}");

        if (Majority(FindingCode.CenterServiceDown))
            return new OutageVerdict(OutageCause.CenterSideIssue, coverage, agentRestarted, "Merkez taraflı sorun",
                $"Saha hattı sağlamdı ama ajan ölçümleri merkeze iletemedi. {coverageText}{restartNote}");

        return new OutageVerdict(OutageCause.Undetermined, coverage, agentRestarted, "Kök neden belirlenemedi",
            $"Boşluktaki ölçümler tek bir kök nedeni göstermedi. {coverageText}{restartNote}");
    }
}
