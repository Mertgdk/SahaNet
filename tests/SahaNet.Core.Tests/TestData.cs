using SahaNet.Core.Contracts;

namespace SahaNet.Core.Tests;

internal static class Ping
{
    public static PingResult Ok(string target, double rtt = 5, double jitter = 1) =>
        new(target, 10, 10, rtt, rtt, rtt, jitter);

    public static PingResult Dead(string target) => new(target, 10, 0, null, null, null, null);

    // 1000 gönderimle kayıp yüzdesi 0.1 hassasiyetle ayarlanır
    public static PingResult Lossy(string target, double lossPct, double rtt = 5, double jitter = 1) =>
        new(target, 1000, 1000 - (int)Math.Round(lossPct * 10), rtt, rtt, rtt, jitter);
}

internal static class Dev
{
    public static DeviceResult Up(string id, string name, DeviceKind kind, string ip, string? parent = null) =>
        new(id, name, kind, ip, parent, Ping.Ok(ip, 2), [], null);

    public static DeviceResult Dead(string id, string name, DeviceKind kind, string ip, string? parent = null) =>
        Up(id, name, kind, ip, parent) with { Ping = Ping.Dead(ip) };

    public static DeviceResult WithTcp(this DeviceResult d, int port, bool open) =>
        d with { Tcp = [.. d.Tcp, new TcpResult(port, open, open ? 3 : null, open ? null : "connection refused")] };

    public static DeviceResult WithSnmp(this DeviceResult d, params SnmpInterface[] interfaces) =>
        d with { Snmp = new SnmpResult(true, d.Name, "test", 1000, interfaces, null) };

    public static DeviceResult WithFailingSnmp(this DeviceResult d) =>
        d with { Snmp = new SnmpResult(false, null, null, null, [], "timeout") };

    public static DeviceResult IcmpBlocked(this DeviceResult d) => d with { Ping = Ping.Dead(d.Ip) };

    public static SnmpInterface Eth(int index, string name, bool operUp, bool adminUp = true) =>
        new(index, name, 6, adminUp, operUp, null, null, null, null);

    public static SnmpInterface Iface(int index, string name, int type, bool operUp, bool adminUp = true) =>
        new(index, name, type, adminUp, operUp, null, null, null, null);
}

/// <summary>Testler için akıcı Snapshot kurucu. Varsayılan: sağlam fiber saha, cihazsız.</summary>
internal sealed class SnapshotBuilder
{
    public static readonly DateTimeOffset T0 = new(2026, 1, 1, 10, 0, 0, TimeSpan.Zero);
    public static readonly Guid BootId = Guid.Parse("11111111-1111-1111-1111-111111111111");

    private LinkType _link = LinkType.Fiber;
    private PingResult _lan = Ping.Ok("10.0.0.1", 1);
    private List<PingResult> _wan = [Ping.Ok("8.8.8.8", 20), Ping.Ok("1.1.1.1", 22)];
    private List<DnsResult> _dns = [new("merkez.example", true, 10, ["10.1.1.1"], null)];
    private readonly List<DeviceResult> _devices = [];
    private UploadStatus _upload = new(0, T0, null);
    private DateTimeOffset _at = T0;

    public static SnapshotBuilder Healthy() => new();

    public SnapshotBuilder Link(LinkType link) { _link = link; return this; }

    public SnapshotBuilder At(DateTimeOffset at) { _at = at; return this; }

    public SnapshotBuilder LanDown() { _lan = Ping.Dead("10.0.0.1"); return this; }

    public SnapshotBuilder Wan(params PingResult[] wan) { _wan = [.. wan]; return this; }

    public SnapshotBuilder WanDown() => Wan(Ping.Dead("8.8.8.8"), Ping.Dead("1.1.1.1"));

    public SnapshotBuilder DnsFails(params string[] names)
    {
        _dns = [.. names.Select(n => new DnsResult(n, false, null, [], "timeout"))];
        return this;
    }

    public SnapshotBuilder UploadFailures(int count, string? error = null)
    {
        _upload = new UploadStatus(count, T0, error);
        return this;
    }

    public SnapshotBuilder Devices(params DeviceResult[] devices) { _devices.AddRange(devices); return this; }

    /// <summary>Router(r1) -> Switch(sw1) -> PLC-1(plc1), Kamera-1(cam1), Kamera-2(cam2).</summary>
    public SnapshotBuilder WithTopology() => Devices(
        Dev.Up("r1", "Saha Router", DeviceKind.Router, "10.0.0.1"),
        Dev.Up("sw1", "Ana Switch", DeviceKind.Switch, "10.0.0.2", "r1"),
        Dev.Up("plc1", "PLC-1", DeviceKind.Plc, "10.0.0.10", "sw1"),
        Dev.Up("cam1", "Kamera-1", DeviceKind.Camera, "10.0.0.11", "sw1"),
        Dev.Up("cam2", "Kamera-2", DeviceKind.Camera, "10.0.0.12", "sw1"));

    public SnapshotBuilder Modify(string deviceId, Func<DeviceResult, DeviceResult> change)
    {
        var i = _devices.FindIndex(d => d.DeviceId == deviceId);
        _devices[i] = change(_devices[i]);
        return this;
    }

    // Ping'e yanıt vermez; SNMP/TCP tanımlı değilse cihaz yanıt vermiyor sayılır
    public SnapshotBuilder Kill(params string[] deviceIds)
    {
        foreach (var id in deviceIds) Modify(id, d => d.IcmpBlocked());
        return this;
    }

    public Snapshot Build(long seq = 1) =>
        new("saha-1", BootId, seq, _at, 30, _link, _lan, _wan.ToArray(), _dns.ToArray(), _devices.ToArray(),
            _upload, null, null);
}
