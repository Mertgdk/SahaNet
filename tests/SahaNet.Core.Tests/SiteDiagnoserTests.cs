using System.Globalization;
using System.Text.RegularExpressions;
using SahaNet.Core.Contracts;
using SahaNet.Core.Diagnostics;

namespace SahaNet.Core.Tests;

public class SiteDiagnoserTests
{
    private static SnapshotBuilder Site() => SnapshotBuilder.Healthy().WithTopology();

    private static Finding Single(Diagnosis d)
    {
        Assert.Single(d.Findings);
        return d.Findings[0];
    }

    // ---- Sağlıklı saha ----

    [Fact]
    public void HealthySite_NoFindings()
    {
        var d = SiteDiagnoser.Diagnose(Site().Build());
        Assert.Equal(SiteHealth.Ok, d.Health);
        Assert.Empty(d.Findings);
        Assert.Equal("Normal", d.Headline);
    }

    // ---- Kural 1: yerel ağ geçidi ----

    [Fact]
    public void LanGatewayDown_IsCritical_AndSkipsWanDnsCenterRules()
    {
        var s = Site().LanDown().WanDown().DnsFails("merkez.example").UploadFailures(5).Build();

        var f = Single(SiteDiagnoser.Diagnose(s));

        Assert.Equal(FindingCode.LanGatewayDown, f.Code);
        Assert.Equal(Severity.Critical, f.Severity);
        Assert.Equal("saha", f.Team);
        Assert.Equal("Saha router'ı (yerel ağ geçidi) yanıt vermiyor", f.Title);
    }

    [Fact]
    public void LanGatewayDown_RouterDevice_NotDoubleReported_ChildrenListedAsAffected()
    {
        // Router cihazının IP'si LanGateway.Target ile aynı; çocuklar da erişilemiyor
        var s = Site().LanDown().Kill("r1", "sw1", "plc1", "cam1", "cam2").Build();

        var d = SiteDiagnoser.Diagnose(s);

        var f = Single(d);
        Assert.Equal(FindingCode.LanGatewayDown, f.Code);
        Assert.Equal(["sw1", "plc1", "cam1", "cam2"], f.AffectedIds);
        Assert.Equal(SiteHealth.Critical, d.Health);
    }

    [Fact]
    public void LanGatewayDown_DeviceRulesStillRun_ForUnrelatedDevices()
    {
        // Üst cihazı olmayan bağımsız bir PLC için cihaz kuralı yine çalışır
        var s = SnapshotBuilder.Healthy().LanDown()
            .Devices(Dev.Dead("plc9", "PLC-9", DeviceKind.Plc, "10.0.9.9")).Build();

        var d = SiteDiagnoser.Diagnose(s);

        Assert.Equal([FindingCode.LanGatewayDown, FindingCode.DeviceDown], d.Findings.Select(f => f.Code));
    }

    // ---- Kural 2: WAN kopuk ----

    [Fact]
    public void WanDown_IsCritical_MentionsHealthyLanAndRouterLatency_SkipsDnsAndCenter()
    {
        var s = Site().WanDown().DnsFails("merkez.example").UploadFailures(5).Build();

        var f = Single(SiteDiagnoser.Diagnose(s));

        Assert.Equal(FindingCode.WanDown, f.Code);
        Assert.Equal(Severity.Critical, f.Severity);
        Assert.Equal("ag", f.Team);
        Assert.Equal("WAN hattı kopuk", f.Title);
        Assert.Contains("Yerel ağ sağlam", f.Detail);
        Assert.Contains("router gecikmesi 1 ms", f.Detail);
    }

    [Fact]
    public void WanUp_WhenOnlyOneTargetResponds()
    {
        var s = Site().Wan(Ping.Dead("8.8.8.8"), Ping.Ok("1.1.1.1", 20)).Build();
        Assert.Empty(SiteDiagnoser.Diagnose(s).Findings);
    }

    // ---- Kural 3: WAN kalitesi ----

    [Fact]
    public void WanDegraded_DetailListsEveryExceededMetricWithThreshold()
    {
        var s = Site().Link(LinkType.Cellular).Wan(Ping.Lossy("8.8.8.8", 40, rtt: 820)).Build();

        var d = SiteDiagnoser.Diagnose(s);

        var f = Single(d);
        Assert.Equal(FindingCode.WanDegraded, f.Code);
        Assert.Equal(Severity.Warning, f.Severity);
        Assert.Equal("ag", f.Team);
        Assert.Equal("WAN hattı kalitesiz", f.Title);
        Assert.Equal("%40 paket kaybı (eşik %5), 820 ms gecikme (eşik 300 ms)", f.Detail);
        Assert.Equal(SiteHealth.Degraded, d.Health);
    }

    [Fact]
    public void WanDegraded_JitterOnly()
    {
        var s = Site().Link(LinkType.Satellite).Wan(Ping.Ok("8.8.8.8", 600, jitter: 250)).Build();
        Assert.Equal("250 ms jitter (eşik 200 ms)", Single(SiteDiagnoser.Diagnose(s)).Detail);
    }

    [Fact]
    public void WanDegraded_UsesLowestLossTarget()
    {
        // Biri kötü, biri sağlam: en düşük kayıplı hedef sağlam olduğundan bulgu yok
        var healthy = Site().Wan(Ping.Lossy("8.8.8.8", 50, rtt: 900), Ping.Ok("1.1.1.1", 20)).Build();
        Assert.Empty(SiteDiagnoser.Diagnose(healthy).Findings);

        // İkisi de kayıplı: düşük olan (%10) raporlanır
        var lossy = Site().Wan(Ping.Lossy("8.8.8.8", 30), Ping.Lossy("1.1.1.1", 10)).Build();
        Assert.Equal("%10 paket kaybı (eşik %2)", Single(SiteDiagnoser.Diagnose(lossy)).Detail);
    }

    [Fact]
    public void WanDegraded_ValuesEqualToThresholdAreNotExceeded()
    {
        var s = Site().Wan(Ping.Lossy("8.8.8.8", 2, rtt: 100, jitter: 30)).Build();
        Assert.Empty(SiteDiagnoser.Diagnose(s).Findings);
    }

    [Fact]
    public void WanDegraded_LossWithOneDecimal()
    {
        var s = Site().Wan(Ping.Lossy("8.8.8.8", 2.5)).Build();
        Assert.Equal("%2.5 paket kaybı (eşik %2)", Single(SiteDiagnoser.Diagnose(s)).Detail);
    }

    [Theory]
    [InlineData(LinkType.Satellite, 600, false)]
    [InlineData(LinkType.Satellite, 1200, true)]
    [InlineData(LinkType.Fiber, 600, true)]
    [InlineData(LinkType.Fiber, 90, false)]
    [InlineData(LinkType.Cellular, 600, true)]
    [InlineData(LinkType.Cellular, 250, false)]
    public void WanDegraded_ThresholdDependsOnLinkType(LinkType link, double rtt, bool degraded)
    {
        var s = Site().Link(link).Wan(Ping.Ok("8.8.8.8", rtt)).Build();
        var d = SiteDiagnoser.Diagnose(s);
        Assert.Equal(degraded, d.Findings.Any(f => f.Code == FindingCode.WanDegraded));
    }

    [Fact]
    public void ExplicitThresholds_OverrideLinkTypeDefaults()
    {
        var s = Site().Link(LinkType.Fiber).Wan(Ping.Ok("8.8.8.8", 600)).Build();
        var relaxed = new LinkThresholds(RttWarnMs: 1000, LossWarnPct: 50, JitterWarnMs: 500);
        Assert.Empty(SiteDiagnoser.Diagnose(s, relaxed).Findings);
    }

    // ---- Kural 4: DNS ----

    [Fact]
    public void DnsFailure_WhenWanUp_IsWarningForSystemTeam()
    {
        var d = SiteDiagnoser.Diagnose(Site().DnsFails("scada.example").Build());

        var f = Single(d);
        Assert.Equal(FindingCode.DnsFailure, f.Code);
        Assert.Equal(Severity.Warning, f.Severity);
        Assert.Equal("sistem", f.Team);
        Assert.Equal("DNS çözümleme hatası", f.Title);
        Assert.Contains("IP erişimi var, sorun DNS'te", f.Detail);
        Assert.Contains("scada.example", f.Detail);
        Assert.Equal(SiteHealth.Degraded, d.Health);
    }

    [Fact]
    public void DnsFailure_AlsoReportedWhenWanIsOnlyDegraded()
    {
        var s = Site().Wan(Ping.Lossy("8.8.8.8", 30)).DnsFails("scada.example").Build();
        var codes = SiteDiagnoser.Diagnose(s).Findings.Select(f => f.Code).ToList();
        Assert.Contains(FindingCode.WanDegraded, codes);
        Assert.Contains(FindingCode.DnsFailure, codes);
    }

    [Fact]
    public void DnsFailure_NotReportedWhenWanDown()
    {
        var codes = SiteDiagnoser.Diagnose(Site().WanDown().DnsFails("scada.example").Build())
            .Findings.Select(f => f.Code);
        Assert.DoesNotContain(FindingCode.DnsFailure, codes);
    }

    // ---- Kural 5: merkez ----

    [Fact]
    public void CenterServiceDown_AtThreeConsecutiveFailures()
    {
        var d = SiteDiagnoser.Diagnose(Site().UploadFailures(3, "connection refused").Build());

        var f = Single(d);
        Assert.Equal(FindingCode.CenterServiceDown, f.Code);
        Assert.Equal(Severity.Warning, f.Severity);
        Assert.Equal("sistem", f.Team);
        Assert.Contains("3", f.Detail);
        Assert.Contains("connection refused", f.Detail);
    }

    [Fact]
    public void CenterServiceDown_NotReportedBelowThree()
    {
        Assert.Empty(SiteDiagnoser.Diagnose(Site().UploadFailures(2).Build()).Findings);
    }

    [Fact]
    public void CenterServiceDown_NotReportedWhenWanDownOrLanDown()
    {
        var wanDown = SiteDiagnoser.Diagnose(Site().WanDown().UploadFailures(9).Build());
        Assert.DoesNotContain(wanDown.Findings, f => f.Code == FindingCode.CenterServiceDown);

        var lanDown = SiteDiagnoser.Diagnose(Site().LanDown().UploadFailures(9).Build());
        Assert.DoesNotContain(lanDown.Findings, f => f.Code == FindingCode.CenterServiceDown);
    }

    // ---- Kural 6: cihazlar ----

    [Fact]
    public void DeviceDown_Plc_IsWarning()
    {
        var f = Single(SiteDiagnoser.Diagnose(Site().Kill("plc1").Build()));

        Assert.Equal(FindingCode.DeviceDown, f.Code);
        Assert.Equal(Severity.Warning, f.Severity);
        Assert.Equal("saha", f.Team);
        Assert.Equal("plc1", f.TargetId);
        Assert.Equal("Cihaz yanıt vermiyor: PLC-1", f.Title);
        Assert.Empty(f.AffectedIds);
    }

    [Fact]
    public void DeviceDown_RouterAndSwitch_AreCritical()
    {
        // Gateway'den farklı IP'li iç router ve yaprak switch
        var s = SnapshotBuilder.Healthy().Devices(
            Dev.Dead("rtr2", "İç Router", DeviceKind.Router, "10.0.5.1"),
            Dev.Dead("sw9", "Yedek Switch", DeviceKind.Switch, "10.0.5.2")).Build();

        var d = SiteDiagnoser.Diagnose(s);

        Assert.All(d.Findings, f => Assert.Equal(Severity.Critical, f.Severity));
        Assert.Equal(SiteHealth.Critical, d.Health);
        Assert.Equal(2, d.Findings.Count);
    }

    [Fact]
    public void SwitchDown_SuppressesChildren_SingleFinding()
    {
        var d = SiteDiagnoser.Diagnose(Site().Kill("sw1", "plc1", "cam1", "cam2").Build());

        var f = Single(d);
        Assert.Equal(FindingCode.DeviceDown, f.Code);
        Assert.Equal(Severity.Critical, f.Severity);
        Assert.Equal("sw1", f.TargetId);
        Assert.Equal("Switch arızası: Ana Switch", f.Title);
        Assert.Equal("3 cihaz da erişilemiyor: PLC-1, Kamera-1, Kamera-2", f.Detail);
        Assert.Equal(["plc1", "cam1", "cam2"], f.AffectedIds);
        Assert.Equal("Switch arızası: Ana Switch", d.Headline);
    }

    [Fact]
    public void DeviceChain_OnlyTopMostUnresponsiveIsRootCause()
    {
        var s = SnapshotBuilder.Healthy().Devices(
            Dev.Up("sw1", "Ana Switch", DeviceKind.Switch, "10.0.0.2"),
            Dev.Dead("sw2", "Alt Switch", DeviceKind.Switch, "10.0.0.3", "sw1"),
            Dev.Dead("cam1", "Kamera-1", DeviceKind.Camera, "10.0.0.11", "sw2"),
            Dev.Dead("sw3", "Uç Switch", DeviceKind.Switch, "10.0.0.4", "sw2"),
            Dev.Dead("cam2", "Kamera-2", DeviceKind.Camera, "10.0.0.12", "sw3")).Build();

        var f = Single(SiteDiagnoser.Diagnose(s));

        Assert.Equal("sw2", f.TargetId);
        Assert.Equal(["cam1", "sw3", "cam2"], f.AffectedIds);
    }

    [Fact]
    public void ChildDown_WhileParentUp_IsReportedOnItsOwn()
    {
        var f = Single(SiteDiagnoser.Diagnose(Site().Kill("cam1").Build()));
        Assert.Equal("cam1", f.TargetId);
        Assert.Equal(FindingCode.DeviceDown, f.Code);
    }

    [Fact]
    public void SwitchDown_ItsOwnIcmpBlockedButSnmpOk_IsNotDown_ChildIsReportedAlone()
    {
        var s = Site()
            .Modify("sw1", d => d.IcmpBlocked().WithSnmp(Dev.Eth(1, "eth1", true)))
            .Kill("cam1").Build();

        var f = Single(SiteDiagnoser.Diagnose(s));

        Assert.Equal(FindingCode.DeviceDown, f.Code);
        Assert.Equal("cam1", f.TargetId);
    }

    // ---- Port kapalı ve cihaz arızası ayrımı ----

    [Fact]
    public void InterfaceDown_ParentUpWithEthernetPortDown_ReplacesDeviceDown()
    {
        var s = Site()
            .Modify("sw1", d => d.WithSnmp(Dev.Eth(1, "eth1", true), Dev.Eth(2, "eth2", false, adminUp: true)))
            .Kill("cam1").Build();

        var d = SiteDiagnoser.Diagnose(s);

        var f = Single(d);
        Assert.Equal(FindingCode.InterfaceDown, f.Code);
        Assert.Equal(Severity.Critical, f.Severity);
        Assert.Equal("saha", f.Team);
        Assert.Equal("sw1", f.TargetId);
        Assert.Equal("Port kapalı: Ana Switch eth2", f.Title);
        Assert.Equal(["cam1"], f.AffectedIds);
        Assert.Contains("bağlantı kaybı", f.Detail);
        Assert.Contains("kablo", f.Detail);
        Assert.DoesNotContain("shutdown", f.Detail);
        Assert.Contains("1 cihaz erişilemiyor: Kamera-1", f.Detail);
    }

    [Fact]
    public void InterfaceDown_AdminDown_SaysShutdown()
    {
        var s = Site()
            .Modify("sw1", d => d.WithSnmp(Dev.Eth(1, "eth1", true), Dev.Eth(2, "eth2", false, adminUp: false)))
            .Kill("cam1").Build();

        var f = Single(SiteDiagnoser.Diagnose(s));

        Assert.Equal(FindingCode.InterfaceDown, f.Code);
        Assert.Contains("yönetimsel olarak kapatılmış (shutdown)", f.Detail);
        Assert.DoesNotContain("kablo", f.Detail);
    }

    [Fact]
    public void InterfaceDown_OneFindingPerParent_CoversSubtreesBehindThePort()
    {
        var s = Site()
            .Modify("sw1", d => d.WithSnmp(Dev.Eth(1, "eth1", false)))
            .Devices(
                Dev.Dead("sw2", "Alt Switch", DeviceKind.Switch, "10.0.0.3", "sw1"),
                Dev.Dead("cam3", "Kamera-3", DeviceKind.Camera, "10.0.0.13", "sw2"))
            .Kill("cam1").Build();

        var f = Single(SiteDiagnoser.Diagnose(s));

        Assert.Equal(FindingCode.InterfaceDown, f.Code);
        Assert.Equal(["cam1", "sw2", "cam3"], f.AffectedIds);
        Assert.Contains("3 cihaz erişilemiyor", f.Detail);
    }

    [Fact]
    public void DeviceDown_WhenParentPortsAreUp_NotInterfaceDown()
    {
        var s = Site()
            .Modify("sw1", d => d.WithSnmp(Dev.Eth(1, "eth1", true), Dev.Eth(2, "eth2", true)))
            .Kill("cam1").Build();

        var f = Single(SiteDiagnoser.Diagnose(s));

        Assert.Equal(FindingCode.DeviceDown, f.Code);
        Assert.Equal("cam1", f.TargetId);
    }

    [Fact]
    public void UnusedDownPort_ProducesNoAlarm()
    {
        var s = Site()
            .Modify("sw1", d => d.WithSnmp(Dev.Eth(1, "eth1", true), Dev.Eth(8, "eth8", false, adminUp: false)))
            .Build();

        var d = SiteDiagnoser.Diagnose(s);

        Assert.Empty(d.Findings);
        Assert.Equal(SiteHealth.Ok, d.Health);
    }

    [Fact]
    public void NonEthernetInterfaces_AreIgnored()
    {
        // tunnel (131) ve loopback (24) kapalı: neden sayılmaz, cihaz kendi başına arızalıdır
        var s = Site()
            .Modify("sw1", d => d.WithSnmp(Dev.Eth(1, "eth1", true), Dev.Iface(2, "tun0", 131, false), Dev.Iface(3, "lo", 24, false)))
            .Kill("cam1").Build();

        var f = Single(SiteDiagnoser.Diagnose(s));

        Assert.Equal(FindingCode.DeviceDown, f.Code);
        Assert.Equal("cam1", f.TargetId);
    }

    // ---- Yanıt veriyor tanımı ----

    [Fact]
    public void Responsive_ViaSnmpWhenIcmpBlocked()
    {
        var s = Site().Modify("plc1", d => d.IcmpBlocked().WithSnmp(Dev.Eth(1, "eth1", true))).Build();
        Assert.Empty(SiteDiagnoser.Diagnose(s).Findings);
    }

    [Fact]
    public void Responsive_ViaOpenTcpPortWhenIcmpBlocked()
    {
        var s = Site().Modify("plc1", d => d.IcmpBlocked().WithTcp(502, open: true)).Build();
        Assert.Empty(SiteDiagnoser.Diagnose(s).Findings);
    }

    [Fact]
    public void NotResponsive_WhenOnlyClosedTcpPortsAndNoPing()
    {
        var s = Site().Modify("plc1", d => d.IcmpBlocked().WithTcp(502, open: false)).Build();

        var f = Single(SiteDiagnoser.Diagnose(s));

        Assert.Equal(FindingCode.DeviceDown, f.Code);
    }

    [Fact]
    public void DanglingParentAndParentCycle_DoNotHangOrThrow()
    {
        var s = SnapshotBuilder.Healthy().Devices(
            Dev.Dead("a", "A", DeviceKind.Plc, "10.0.0.20", "yok"),
            Dev.Dead("b", "B", DeviceKind.Plc, "10.0.0.21", "c"),
            Dev.Dead("c", "C", DeviceKind.Plc, "10.0.0.22", "b")).Build();

        var d = SiteDiagnoser.Diagnose(s);

        Assert.Contains(d.Findings, f => f.TargetId == "a");
        Assert.NotEmpty(d.Findings);
    }

    // ---- Kural 7: servis ----

    [Fact]
    public void ServiceDown_PingOkButTcpClosed()
    {
        var s = Site().Modify("plc1", d => d.WithTcp(502, open: false)).Build();

        var d = SiteDiagnoser.Diagnose(s);

        var f = Single(d);
        Assert.Equal(FindingCode.ServiceDown, f.Code);
        Assert.Equal(Severity.Warning, f.Severity);
        Assert.Equal("uygulama", f.Team);
        Assert.Equal("plc1:502", f.TargetId);
        Assert.Equal("Servis yanıt vermiyor: PLC-1:502", f.Title);
        Assert.Equal("Cihaz ayakta (ping 2 ms) fakat 502 portu bağlantı kabul etmiyor", f.Detail);
        Assert.Equal(SiteHealth.Degraded, d.Health);
    }

    [Fact]
    public void ServiceDown_OneFindingPerClosedPort_OpenPortsIgnored()
    {
        var s = Site().Modify("plc1", d => d.WithTcp(502, false).WithTcp(80, false).WithTcp(443, true)).Build();

        var d = SiteDiagnoser.Diagnose(s);

        Assert.Equal(["plc1:502", "plc1:80"], d.Findings.Select(f => f.TargetId));
    }

    [Fact]
    public void ServiceDown_NotReportedForUnresponsiveDevice()
    {
        var s = Site().Modify("plc1", d => d.WithTcp(502, false)).Kill("plc1").Build();

        var f = Single(SiteDiagnoser.Diagnose(s));

        Assert.Equal(FindingCode.DeviceDown, f.Code);
    }

    // ---- Kural 8: SNMP ----

    [Fact]
    public void SnmpNoResponse_PingOkButSnmpFailed_IsInfo_HealthStaysOk()
    {
        var s = Site().Modify("sw1", d => d.WithFailingSnmp()).Build();

        var d = SiteDiagnoser.Diagnose(s);

        var f = Single(d);
        Assert.Equal(FindingCode.SnmpNoResponse, f.Code);
        Assert.Equal(Severity.Info, f.Severity);
        Assert.Equal("ag", f.Team);
        Assert.Equal("sw1", f.TargetId);
        Assert.Equal(SiteHealth.Ok, d.Health);
        Assert.Equal(f.Title, d.Headline);
    }

    [Fact]
    public void SnmpNoResponse_NotReportedWhenDeviceDoesNotPing()
    {
        var s = Site().Modify("plc1", d => d.WithFailingSnmp()).Kill("plc1").Build();

        var codes = SiteDiagnoser.Diagnose(s).Findings.Select(f => f.Code);

        Assert.DoesNotContain(FindingCode.SnmpNoResponse, codes);
    }

    // ---- Sağlık, sıralama, ekip ----

    [Fact]
    public void Findings_AreOrderedBySeverity_StableWithinSameSeverity()
    {
        var s = Site()
            .Modify("sw1", d => d.WithFailingSnmp())            // Info
            .Modify("cam2", d => d.WithTcp(554, false))         // Warning (ServiceDown)
            .Kill("plc1")                                       // Warning (DeviceDown)
            .Devices(Dev.Dead("sw9", "Yedek Switch", DeviceKind.Switch, "10.0.5.2")) // Critical
            .Build();

        var d = SiteDiagnoser.Diagnose(s);

        Assert.Equal(
            [Severity.Critical, Severity.Warning, Severity.Warning, Severity.Info],
            d.Findings.Select(f => f.Severity));
        // Aynı önemde kural sırası korunur: DeviceDown (kural 6) ServiceDown'dan (kural 7) önce
        Assert.Equal([FindingCode.DeviceDown, FindingCode.DeviceDown, FindingCode.ServiceDown, FindingCode.SnmpNoResponse],
            d.Findings.Select(f => f.Code));
        Assert.Equal("sw9", d.Findings[0].TargetId);
        Assert.Equal("plc1", d.Findings[1].TargetId);
        Assert.Equal(d.Findings[0].Title, d.Headline);
        Assert.Equal(SiteHealth.Critical, d.Health);
    }

    [Fact]
    public void Health_CriticalWinsOverWarning()
    {
        var s = Site().Wan(Ping.Lossy("8.8.8.8", 30)).Kill("sw1", "plc1", "cam1", "cam2").Build();
        Assert.Equal(SiteHealth.Critical, SiteDiagnoser.Diagnose(s).Health);
    }

    [Fact]
    public void EveryFinding_CarriesTeamFromPlaybook()
    {
        var s = Site()
            .Wan(Ping.Lossy("8.8.8.8", 30)).DnsFails("a.example").UploadFailures(4)
            .Modify("sw1", d => d.WithFailingSnmp())
            .Modify("cam2", d => d.WithTcp(554, false))
            .Kill("plc1").Build();

        var d = SiteDiagnoser.Diagnose(s);

        Assert.Equal(6, d.Findings.Count);
        Assert.All(d.Findings, f => Assert.Equal(Playbook.TeamFor(f.Code), f.Team));
    }

    // ---- Kültür bağımsızlığı ----

    [Fact]
    public void Numbers_UseDotUnderTurkishCulture()
    {
        var s = Site().Link(LinkType.Cellular)
            .Wan(Ping.Lossy("8.8.8.8", 12.5, rtt: 820.4, jitter: 95.6)).Build();
        var original = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = new CultureInfo("tr-TR");
        try
        {
            var f = Single(SiteDiagnoser.Diagnose(s));

            Assert.Equal("%12.5 paket kaybı (eşik %5), 820 ms gecikme (eşik 300 ms), 96 ms jitter (eşik 80 ms)", f.Detail);
            Assert.DoesNotMatch(new Regex(@"\d,\d"), f.Detail);
        }
        finally
        {
            CultureInfo.CurrentCulture = original;
        }
    }
}
