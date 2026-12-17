using System.Text.Json;
using SahaNet.Core.Contracts;
using SahaNet.Core.Diagnostics;

namespace SahaNet.Core.Tests;

public class SahaNetJsonTests
{
    private static Snapshot FullSnapshot()
    {
        var at = SnapshotBuilder.T0;
        var sw = Dev.Up("sw1", "Ana Switch", DeviceKind.Switch, "10.0.0.2", "r1")
            .WithTcp(22, true).WithTcp(80, false)
            .WithSnmp(Dev.Eth(1, "eth1", true), new SnmpInterface(2, "eth2", 6, false, false, 100, 200, 1.5, 2.5));
        var cam = Dev.Up("cam1", "Kamera-1", DeviceKind.Camera, "10.0.0.11", "sw1").WithFailingSnmp();
        return new Snapshot(
            "saha-1", SnapshotBuilder.BootId, 42, at, 30, LinkType.Satellite,
            Ping.Ok("10.0.0.1", 1),
            [Ping.Lossy("8.8.8.8", 2.5, rtt: 640, jitter: 12)],
            [new DnsResult("merkez.example", true, 12.5, ["10.1.1.1", "10.1.1.2"], null),
             new DnsResult("yok.example", false, null, [], "NXDOMAIN")],
            [sw, cam],
            new UploadStatus(3, at.AddMinutes(-5), "timeout"),
            new DiscoveryResult(at, [new DiscoveredHost("10.0.0.99", "aa:bb:cc:dd:ee:ff", "arp", null),
                                     new DiscoveredHost("10.0.0.11", null, "ping", "cam1")]),
            new TracerouteResult("10.1.1.1", at, true, [new TracerouteHop(1, "10.0.0.1", 1.2), new TracerouteHop(2, null, null)]));
    }

    [Fact]
    public void Snapshot_RoundTrip_PreservesEverything()
    {
        var original = FullSnapshot();

        var json = JsonSerializer.Serialize(original, SahaNetJson.Options);
        var back = JsonSerializer.Deserialize<Snapshot>(json, SahaNetJson.Options)!;

        // Kayıtlardaki listeler referansla karşılaştırıldığından JSON'a tekrar yazıp metni kıyasla
        Assert.Equal(json, JsonSerializer.Serialize(back, SahaNetJson.Options));

        Assert.Equal("saha-1", back.SiteId);
        Assert.Equal(42, back.Seq);
        Assert.Equal(LinkType.Satellite, back.LinkType);
        Assert.Equal(original.MeasuredAt, back.MeasuredAt);
        Assert.Equal(2.5, back.Wan[0].LossPct);
        Assert.Equal(DeviceKind.Switch, back.Devices[0].Kind);
        Assert.Equal("r1", back.Devices[0].ParentId);
        Assert.Equal([22, 80], back.Devices[0].Tcp.Select(t => t.Port));
        Assert.False(back.Devices[0].Snmp!.Interfaces[1].AdminUp);
        Assert.Equal(2.5, back.Devices[0].Snmp!.Interfaces[1].OutBps);
        Assert.False(back.Devices[1].Snmp!.Ok);
        Assert.Equal(["10.1.1.1", "10.1.1.2"], back.Dns[0].Addresses);
        Assert.Equal("cam1", back.Discovery!.Hosts[1].KnownDeviceId);
        Assert.Null(back.Discovery.Hosts[1].Mac);
        Assert.True(back.Traceroute!.Reached);
        Assert.Null(back.Traceroute.Hops[1].Address);
        Assert.Equal(3, back.Upload.ConsecutiveFailures);
    }

    [Fact]
    public void Json_UsesCamelCaseNames_AndEnumsAsStrings()
    {
        var json = JsonSerializer.Serialize(FullSnapshot(), SahaNetJson.Options);

        Assert.Contains("\"siteId\":\"saha-1\"", json);
        Assert.Contains("\"linkType\":\"Satellite\"", json);
        Assert.Contains("\"kind\":\"Switch\"", json);
        Assert.Contains("\"lanGateway\":", json);
        Assert.DoesNotContain("\"SiteId\"", json);
    }

    [Fact]
    public void Json_OmitsNullValues()
    {
        var s = SnapshotBuilder.Healthy().WithTopology().Build();

        var json = JsonSerializer.Serialize(s, SahaNetJson.Options);
        using var doc = JsonDocument.Parse(json);

        Assert.False(doc.RootElement.TryGetProperty("discovery", out _));
        Assert.False(doc.RootElement.TryGetProperty("traceroute", out _));
        Assert.DoesNotContain("null", json);
        var back = JsonSerializer.Deserialize<Snapshot>(json, SahaNetJson.Options)!;
        Assert.Null(back.Discovery);
        Assert.Null(back.Traceroute);
        Assert.Null(back.Devices[0].ParentId);
    }

    [Fact]
    public void ComputedProperties_AreWritten_AndIgnoredOnRead()
    {
        var json = JsonSerializer.Serialize(Ping.Lossy("8.8.8.8", 40), SahaNetJson.Options);

        Assert.Contains("\"lossPct\":40", json);
        Assert.Contains("\"reachable\":true", json);
        var back = JsonSerializer.Deserialize<PingResult>(json, SahaNetJson.Options)!;
        Assert.Equal(40, back.LossPct);
        Assert.Equal(1000, back.Sent);
    }

    [Fact]
    public void SnapshotBatch_RoundTrip()
    {
        var batch = new SnapshotBatch("saha-1",
            new AgentInfo("1.0.0", "linux", "edge-01", SnapshotBuilder.BootId, SnapshotBuilder.T0),
            [FullSnapshot()]);

        var json = JsonSerializer.Serialize(batch, SahaNetJson.Options);
        var back = JsonSerializer.Deserialize<SnapshotBatch>(json, SahaNetJson.Options)!;

        Assert.Equal("edge-01", back.Agent.Hostname);
        Assert.Equal(SnapshotBuilder.BootId, back.Agent.BootId);
        Assert.Single(back.Snapshots);
        Assert.Equal(json, JsonSerializer.Serialize(back, SahaNetJson.Options));
    }

    [Fact]
    public void Diagnosis_RoundTrip_WritesHeadline()
    {
        var s = SnapshotBuilder.Healthy().WithTopology().Kill("sw1", "plc1", "cam1", "cam2").Build();
        var diagnosis = SiteDiagnoser.Diagnose(s);

        var json = JsonSerializer.Serialize(diagnosis, SahaNetJson.Options);
        var back = JsonSerializer.Deserialize<Diagnosis>(json, SahaNetJson.Options)!;

        Assert.Contains("\"health\":\"Critical\"", json);
        Assert.Contains("\"code\":\"DeviceDown\"", json);
        Assert.Contains("\"severity\":\"Critical\"", json);
        Assert.Contains("\"headline\":\"Switch arızası: Ana Switch\"", json);
        Assert.Equal(SiteHealth.Critical, back.Health);
        Assert.Equal(diagnosis.Findings[0].AffectedIds, back.Findings[0].AffectedIds);
        Assert.Equal(diagnosis.Headline, back.Headline);
    }

    [Fact]
    public void OutageVerdict_RoundTrip()
    {
        var v = new OutageVerdict(OutageCause.PowerOrAgentOutage, 0.25, true, "başlık", "açıklama");

        var json = JsonSerializer.Serialize(v, SahaNetJson.Options);

        Assert.Contains("\"cause\":\"PowerOrAgentOutage\"", json);
        Assert.Equal(v, JsonSerializer.Deserialize<OutageVerdict>(json, SahaNetJson.Options));
    }

    [Fact]
    public void Enums_AcceptTextOnly()
    {
        var json = JsonSerializer.Serialize(FullSnapshot(), SahaNetJson.Options)
            .Replace("\"linkType\":\"Satellite\"", "\"linkType\":2");

        Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<Snapshot>(json, SahaNetJson.Options));
    }
}
