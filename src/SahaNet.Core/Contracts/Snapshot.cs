namespace SahaNet.Core.Contracts;

public sealed record AgentInfo(string Version, string Os, string Hostname, Guid BootId, DateTimeOffset StartedAt);

public sealed record SnapshotBatch(string SiteId, AgentInfo Agent, IReadOnlyList<Snapshot> Snapshots);

public sealed record Snapshot(
    string SiteId, Guid BootId, long Seq, DateTimeOffset MeasuredAt, int IntervalSeconds, LinkType LinkType,
    PingResult LanGateway,
    IReadOnlyList<PingResult> Wan,
    IReadOnlyList<DnsResult> Dns,
    IReadOnlyList<DeviceResult> Devices,
    UploadStatus Upload,
    DiscoveryResult? Discovery,      // yalnız keşif yapılan döngüde dolu
    TracerouteResult? Traceroute);   // yalnız traceroute yapılan döngüde dolu

public sealed record PingResult(string Target, int Sent, int Received,
    double? RttAvgMs, double? RttMinMs, double? RttMaxMs, double? JitterMs)
{
    public double LossPct => Sent == 0 ? 100 : Math.Round(100.0 * (Sent - Received) / Sent, 1);
    public bool Reachable => Received > 0;
}

public sealed record TcpResult(int Port, bool Open, double? ConnectMs, string? Error);

public sealed record DnsResult(string Name, bool Ok, double? DurationMs, IReadOnlyList<string> Addresses, string? Error);

public sealed record SnmpInterface(int Index, string Name, int Type, bool AdminUp, bool OperUp,
    long? InOctets, long? OutOctets, double? InBps, double? OutBps);

public sealed record SnmpResult(bool Ok, string? SysName, string? SysDescr, long? UptimeSeconds,
    IReadOnlyList<SnmpInterface> Interfaces, string? Error);

public sealed record DeviceResult(string DeviceId, string Name, DeviceKind Kind, string Ip, string? ParentId,
    PingResult Ping, IReadOnlyList<TcpResult> Tcp, SnmpResult? Snmp);

public sealed record UploadStatus(int ConsecutiveFailures, DateTimeOffset? LastSuccessAt, string? LastError);

// Source: "arp" | "snmp-arp" | "ping"
public sealed record DiscoveredHost(string Ip, string? Mac, string Source, string? KnownDeviceId);

public sealed record DiscoveryResult(DateTimeOffset At, IReadOnlyList<DiscoveredHost> Hosts);

public sealed record TracerouteHop(int Ttl, string? Address, double? RttMs);

public sealed record TracerouteResult(string Target, DateTimeOffset At, bool Reached, IReadOnlyList<TracerouteHop> Hops);
