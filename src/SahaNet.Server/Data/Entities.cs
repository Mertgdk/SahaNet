using SahaNet.Core.Contracts;

namespace SahaNet.Server.Data;

// Zamanlar UTC DateTime olarak tutulur (SQLite DateTimeOffset karşılaştıramaz); okunurken Kind=Utc yapılır.

public sealed class SiteEntity
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public double? Lat { get; set; }
    public double? Lon { get; set; }
    public LinkType LinkType { get; set; }
    public string? EdgeIp { get; set; }
    public DateTime? LastSeenAt { get; set; }
    public DateTime? LastSnapshotAt { get; set; }
    public string? AgentVersion { get; set; }
    public string? AgentOs { get; set; }
    public Guid? BootId { get; set; }
    public string? LastSnapshotJson { get; set; }
    public string? LastDiagnosisJson { get; set; }
}

public sealed class SnapshotEntity
{
    public long Id { get; set; }
    public string SiteId { get; set; } = "";
    public Guid BootId { get; set; }
    public long Seq { get; set; }
    public DateTime MeasuredAt { get; set; }
    public DateTime ReceivedAt { get; set; }
    public bool IsLate { get; set; }
    public double? LanRttMs { get; set; }
    public double? WanRttMs { get; set; }
    public double? WanLossPct { get; set; }
    public double? WanJitterMs { get; set; }
    public string FindingCodes { get; set; } = "";
    public string Payload { get; set; } = "{}";
}

public sealed class IncidentEntity
{
    public int Id { get; set; }
    public string SiteId { get; set; } = "";
    public FindingCode Code { get; set; }
    public string? TargetId { get; set; }
    public Severity Severity { get; set; }
    public string Title { get; set; } = "";
    public string Detail { get; set; } = "";
    public string Team { get; set; } = "";
    /// <summary>Etkilenen kimliklerin JSON dizisi.</summary>
    public string AffectedIds { get; set; } = "[]";
    public DateTime OpenedAt { get; set; }
    public DateTime LastSeenAt { get; set; }
    public DateTime? ResolvedAt { get; set; }
    public DateTime? SilenceStartedAt { get; set; }
    public string? ConfirmedCause { get; set; }
    public string? ConfirmedTitle { get; set; }
    public string? ConfirmedExplanation { get; set; }
    public double? Coverage { get; set; }
}

public sealed class DiscoveredHostEntity
{
    public string SiteId { get; set; } = "";
    public string Ip { get; set; } = "";
    public string? Mac { get; set; }
    public string Source { get; set; } = "";
    public string? KnownDeviceId { get; set; }
    public DateTime FirstSeen { get; set; }
    public DateTime LastSeen { get; set; }
}

public sealed class AlertLogEntity
{
    public long Id { get; set; }
    public int IncidentId { get; set; }
    public string Kind { get; set; } = "";
    public string Channel { get; set; } = "";
    public string Recipient { get; set; } = "";
    public DateTime SentAt { get; set; }
    public bool Success { get; set; }
    public string? Error { get; set; }
}
