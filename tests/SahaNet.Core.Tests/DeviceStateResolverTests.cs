using SahaNet.Core.Contracts;
using SahaNet.Core.Diagnostics;

namespace SahaNet.Core.Tests;

public class DeviceStateResolverTests
{
    private static SnapshotBuilder Site() => SnapshotBuilder.Healthy().WithTopology();

    private static IReadOnlyDictionary<string, DeviceState> Resolve(Snapshot s) =>
        DeviceStateResolver.Resolve(s, SiteDiagnoser.Diagnose(s));

    [Fact]
    public void HealthySite_AllDevicesUp_NoNotes()
    {
        var states = Resolve(Site().Build());

        Assert.Equal(["r1", "sw1", "plc1", "cam1", "cam2"], states.Keys);
        Assert.All(states.Values, st => Assert.Equal(new DeviceState(DeviceHealth.Up, null), st));
    }

    [Fact]
    public void SwitchDown_SwitchIsDown_ChildrenAffected()
    {
        var states = Resolve(Site().Kill("sw1", "plc1", "cam1", "cam2").Build());

        Assert.Equal(DeviceHealth.Down, states["sw1"].State);
        Assert.Equal(DeviceHealth.Up, states["r1"].State);
        foreach (var id in new[] { "plc1", "cam1", "cam2" })
        {
            Assert.Equal(DeviceHealth.Affected, states[id].State);
            Assert.Equal("Ana Switch arızası nedeniyle erişilemiyor", states[id].Note);
        }
    }

    [Fact]
    public void DeviceDown_Leaf_IsDown_OthersUp()
    {
        var states = Resolve(Site().Kill("plc1").Build());

        Assert.Equal(DeviceHealth.Down, states["plc1"].State);
        Assert.Equal(DeviceHealth.Up, states["cam1"].State);
    }

    [Fact]
    public void InterfaceDown_ParentStaysUp_ChildAffectedWithPortNote()
    {
        var s = Site()
            .Modify("sw1", d => d.WithSnmp(Dev.Eth(1, "eth1", true), Dev.Eth(2, "eth2", false)))
            .Kill("cam1").Build();

        var states = Resolve(s);

        Assert.Equal(DeviceHealth.Up, states["sw1"].State);
        Assert.Equal(new DeviceState(DeviceHealth.Affected, "Ana Switch eth2 portu kapalı"), states["cam1"]);
        Assert.Equal(DeviceHealth.Up, states["cam2"].State);
    }

    [Fact]
    public void ServiceDown_And_SnmpNoResponse_AreDegraded()
    {
        var s = Site()
            .Modify("plc1", d => d.WithTcp(502, open: false))
            .Modify("cam1", d => d.WithFailingSnmp())
            .Build();

        var states = Resolve(s);

        Assert.Equal(new DeviceState(DeviceHealth.Degraded, "502 portu yanıt vermiyor"), states["plc1"]);
        Assert.Equal(new DeviceState(DeviceHealth.Degraded, "SNMP yanıt vermiyor"), states["cam1"]);
    }

    [Fact]
    public void DeviceWithServiceAndSnmpProblems_NotesAreCombined()
    {
        var s = Site().Modify("plc1", d => d.WithTcp(502, open: false).WithFailingSnmp()).Build();

        var st = Resolve(s)["plc1"];

        Assert.Equal(DeviceHealth.Degraded, st.State);
        Assert.Equal("502 portu yanıt vermiyor; SNMP yanıt vermiyor", st.Note);
    }

    [Fact]
    public void LanGatewayDown_RouterDeviceIsDown_ChildrenAffected()
    {
        var states = Resolve(Site().LanDown().Kill("r1", "sw1", "plc1", "cam1", "cam2").Build());

        Assert.Equal(DeviceHealth.Down, states["r1"].State);
        foreach (var id in new[] { "sw1", "plc1", "cam1", "cam2" })
        {
            Assert.Equal(DeviceHealth.Affected, states[id].State);
            Assert.Equal("Saha Router arızası nedeniyle erişilemiyor", states[id].Note);
        }
    }

    [Fact]
    public void FindingsForUnknownDeviceIds_AreIgnored()
    {
        var s = Site().Build();
        var diagnosis = new Diagnosis(SiteHealth.Critical,
        [
            new Finding(FindingCode.DeviceDown, Severity.Critical, "yok", "x", "x", ["da-yok"], "saha"),
        ]);

        var states = DeviceStateResolver.Resolve(s, diagnosis);

        Assert.Equal(5, states.Count);
        Assert.All(states.Values, st => Assert.Equal(DeviceHealth.Up, st.State));
    }
}
