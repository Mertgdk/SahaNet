using SahaNet.Agent.Discovery;
using SahaNet.Core.Contracts;

namespace SahaNet.Agent.Tests;

public class DiscoveryMergerTests
{
    private static readonly IReadOnlyList<Cidr> Net = [Cidr.Parse("10.1.0.0/24")];
    private static readonly List<DeviceOptions> Devices = [new() { Id = "router", Name = "R", Kind = DeviceKind.Router, Ip = "10.1.0.1" }];

    [Fact]
    public void Merges_sources_by_priority_and_marks_known_devices()
    {
        var hosts = DiscoveryMerger.Merge(Net,
            pingResponders: ["10.1.0.1", "10.1.0.2", "10.1.0.3"],
            arp: [new ArpEntry("10.1.0.1", "aa:aa:aa:aa:aa:01")],
            snmpArp: [new ArpEntry("10.1.0.2", "aa:aa:aa:aa:aa:02"), new ArpEntry("10.1.0.1", "bb:bb:bb:bb:bb:01"), new ArpEntry("10.1.0.4", "aa:aa:aa:aa:aa:04")],
            Devices, []);

        Assert.Equal(["10.1.0.1", "10.1.0.2", "10.1.0.3", "10.1.0.4"], hosts.Select(h => h.Ip));
        Assert.Equal(new DiscoveredHost("10.1.0.1", "aa:aa:aa:aa:aa:01", "arp", "router"), hosts[0]);
        Assert.Equal("snmp-arp", hosts[1].Source);
        Assert.Equal(new DiscoveredHost("10.1.0.3", null, "ping", null), hosts[2]);
    }

    [Fact]
    public void Skips_ignored_multicast_broadcast_incomplete_and_foreign_entries()
    {
        var hosts = DiscoveryMerger.Merge(Net, ["10.1.0.50"],
            arp:
            [
                new ArpEntry("10.1.0.254", "aa:aa:aa:aa:aa:fe"),   // yoksayılan
                new ArpEntry("10.1.0.255", "ff:ff:ff:ff:ff:ff"),   // yayın
                new ArpEntry("224.0.0.22", "01:00:5e:00:00:16"),   // çoklu yayın
                new ArpEntry("10.1.0.9", ArpParser.ZeroMac),       // tamamlanmamış
                new ArpEntry("192.168.9.9", "aa:aa:aa:aa:aa:99"),  // kapsam dışı
                new ArpEntry("10.1.0.20", "aa:aa:aa:aa:aa:20"),
            ],
            snmpArp: [], Devices, ["10.1.0.254"]);

        Assert.Equal(["10.1.0.20", "10.1.0.50"], hosts.Select(h => h.Ip));
    }

    [Fact]
    public void Marks_extra_device_ips_and_own_ips_as_known()
    {
        List<DeviceOptions> devices = [new() { Id = "switch", Name = "S", Kind = DeviceKind.Switch, Ip = "10.1.0.2", ExtraIps = ["10.1.0.3"] }];
        var hosts = DiscoveryMerger.Merge(Net, ["10.1.0.2", "10.1.0.3", "10.1.0.10"], [], [], devices, [], selfIps: ["10.1.0.10"]);

        Assert.Equal(["switch", "switch", DiscoveryMerger.SelfId], hosts.Select(h => h.KnownDeviceId));
    }
}
