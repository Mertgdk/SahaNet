using SahaNet.Core.Contracts;

namespace SahaNet.Server.Api;

// Panel TypeScript tipleriyle birebir (TASARIM.md bölüm 9); JSON camelCase, enum'lar metin.

public sealed record WanSummary(double? RttMs, double? LossPct, double? JitterMs);

public record SiteSummary
{
    public required string Id { get; init; }
    public required string Name { get; init; }
    public double? Lat { get; init; }
    public double? Lon { get; init; }
    public LinkType LinkType { get; init; }
    public SiteHealth Health { get; init; }
    public required string Headline { get; init; }
    public DateTimeOffset? LastSeenAt { get; init; }
    public string? EdgeIp { get; init; }
    public string? AgentOs { get; init; }
    public string? AgentVersion { get; init; }
    public double? LanRttMs { get; init; }
    public WanSummary? Wan { get; init; }
    public int OpenIncidents { get; init; }
}

public sealed record TcpView(int Port, bool Open);
public sealed record InterfaceView(string Name, bool AdminUp, bool OperUp, double? InBps, double? OutBps);
public sealed record SnmpView(bool Ok, string? SysName, long? UptimeSeconds, IReadOnlyList<InterfaceView> Interfaces);

public sealed record DeviceView(string Id, string Name, string Kind, string Ip, string? ParentId,
    DeviceHealth State, string? Note, double? PingRttMs, IReadOnlyList<TcpView> Tcp, SnmpView? Snmp);

public sealed record LanGatewayView(string Target, bool Reachable, double? RttMs);
public sealed record WanTargetView(string Target, bool Reachable, double? RttMs, double LossPct, double? JitterMs);
public sealed record DnsView(string Name, bool Ok, double? DurationMs, string? Error);
public sealed record FindingView(string Code, string Severity, string Title, string Detail, string Team, string? TargetId, IReadOnlyList<string> AffectedIds);
public sealed record DiscoveredView(string Ip, string? Mac, string Source, string? KnownDeviceId, DateTimeOffset FirstSeen, DateTimeOffset LastSeen);
public sealed record HopView(int Ttl, string? Address, double? RttMs);
public sealed record TracerouteView(string Target, DateTimeOffset At, bool Reached, IReadOnlyList<HopView> Hops);

public sealed record SiteDetail : SiteSummary
{
    [System.Diagnostics.CodeAnalysis.SetsRequiredMembers]
    public SiteDetail(SiteSummary summary) : base(summary) { }

    public LanGatewayView? LanGateway { get; init; }
    public IReadOnlyList<WanTargetView> WanTargets { get; init; } = [];
    public IReadOnlyList<DnsView> Dns { get; init; } = [];
    public IReadOnlyList<DeviceView> Devices { get; init; } = [];
    public IReadOnlyList<FindingView> Findings { get; init; } = [];
    public IReadOnlyList<DiscoveredView> Discovered { get; init; } = [];
    public TracerouteView? Traceroute { get; init; }
}

public sealed record MetricPoint(DateTimeOffset T, double? LanRttMs, double? WanRttMs, double? WanLossPct, double? WanJitterMs, bool Late);

public sealed record IncidentView(
    int Id, string SiteId, string SiteName, string Code, Severity Severity,
    string Title, string Detail, string Team, string TeamName, string Action,
    string? TargetId, IReadOnlyList<string> AffectedIds,
    DateTimeOffset OpenedAt, DateTimeOffset? ResolvedAt,
    string? ConfirmedCause, string? ConfirmedTitle, string? ConfirmedExplanation, double? Coverage);

public sealed record HealthView(string Status, string Database);
public sealed record IngestResponse(int Accepted, int Duplicates, DateTimeOffset ServerTime);
