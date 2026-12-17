using SahaNet.Core.Contracts;
using SahaNet.Core.Diagnostics;

namespace SahaNet.Core.Tests;

public class PlaybookTests
{
    [Theory]
    [InlineData(FindingCode.LanGatewayDown, "saha")]
    [InlineData(FindingCode.WanDown, "ag")]
    [InlineData(FindingCode.WanDegraded, "ag")]
    [InlineData(FindingCode.DnsFailure, "sistem")]
    [InlineData(FindingCode.CenterServiceDown, "sistem")]
    [InlineData(FindingCode.DeviceDown, "saha")]
    [InlineData(FindingCode.InterfaceDown, "saha")]
    [InlineData(FindingCode.ServiceDown, "uygulama")]
    [InlineData(FindingCode.SnmpNoResponse, "ag")]
    [InlineData(FindingCode.SiteSilent, "ag")]
    [InlineData(FindingCode.UnknownHost, "ag")]
    public void TeamFor_FindingCode_MatchesSpecTable(FindingCode code, string team) =>
        Assert.Equal(team, Playbook.TeamFor(code));

    [Fact]
    public void ActionFor_EveryFindingCodeHasText()
    {
        foreach (var code in Enum.GetValues<FindingCode>())
            Assert.False(string.IsNullOrWhiteSpace(Playbook.ActionFor(code)), code.ToString());
    }

    [Fact]
    public void ActionFor_ExactSpecTexts()
    {
        Assert.Equal("Saha router'ının enerjisini ve bağlantısını kontrol edin; gerekirse yerinde müdahale planlayın.",
            Playbook.ActionFor(FindingCode.LanGatewayDown));
        Assert.Equal("Hat sağlayıcısına (ISS/uydu) arıza kaydı açın; saha LAN'ı sağlam, yerinde müdahale gerekmeyebilir.",
            Playbook.ActionFor(FindingCode.WanDown));
        Assert.Equal("Cihaz ayakta; uygulamayı/servisi yeniden başlatın ve günlüklerine bakın.",
            Playbook.ActionFor(FindingCode.ServiceDown));
        Assert.Equal("Tanımsız cihazın kime ait olduğunu doğrulayın; yetkisizse portu kapatın.",
            Playbook.ActionFor(FindingCode.UnknownHost));
    }

    [Theory]
    [InlineData("ag", "Ağ ve Telekom Ekibi")]
    [InlineData("saha", "Saha Teknik Ekibi")]
    [InlineData("sistem", "Merkez Sistem Ekibi")]
    [InlineData("uygulama", "SCADA/Uygulama Ekibi")]
    [InlineData("bilinmeyen", "bilinmeyen")]
    public void TeamName(string team, string expected) => Assert.Equal(expected, Playbook.TeamName(team));

    [Theory]
    [InlineData(OutageCause.WanOutage, "ag")]
    [InlineData(OutageCause.SiteRouterOutage, "saha")]
    [InlineData(OutageCause.PowerOrAgentOutage, "saha")]
    [InlineData(OutageCause.CenterSideIssue, "sistem")]
    [InlineData(OutageCause.Undetermined, "ag")]
    public void TeamFor_OutageCause(OutageCause cause, string team) =>
        Assert.Equal(team, Playbook.TeamFor(cause));

    [Fact]
    public void ActionFor_OutageCause_HasTextAndReusesFindingActions()
    {
        foreach (var cause in Enum.GetValues<OutageCause>())
            Assert.False(string.IsNullOrWhiteSpace(Playbook.ActionFor(cause)), cause.ToString());
        Assert.Equal(Playbook.ActionFor(FindingCode.WanDown), Playbook.ActionFor(OutageCause.WanOutage));
        Assert.Equal(Playbook.ActionFor(FindingCode.LanGatewayDown), Playbook.ActionFor(OutageCause.SiteRouterOutage));
        Assert.Equal(Playbook.ActionFor(FindingCode.CenterServiceDown), Playbook.ActionFor(OutageCause.CenterSideIssue));
    }
}
