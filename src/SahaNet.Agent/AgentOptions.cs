using SahaNet.Core.Contracts;

namespace SahaNet.Agent;

/// <summary>Ajan yapılandırması (TASARIM.md bölüm 16, "Agent" bölümü).</summary>
public sealed class AgentOptions
{
    public const string SectionName = "Agent";

    public string SiteId { get; set; } = "";
    public LinkType LinkType { get; set; } = LinkType.Fiber;
    public int IntervalSeconds { get; set; } = 5;
    public ServerOptions Server { get; set; } = new();
    public PingSettings Ping { get; set; } = new();
    /// <summary>"auto" ise işletim sisteminin varsayılan ağ geçidi kullanılır.</summary>
    public string LanGateway { get; set; } = "auto";
    public List<string> WanTargets { get; set; } = [];
    public List<string> DnsNames { get; set; } = [];
    public List<DeviceOptions> Devices { get; set; } = [];
    public DiscoveryOptions Discovery { get; set; } = new();
    public TracerouteOptions Traceroute { get; set; } = new();
    public BufferOptions Buffer { get; set; } = new();
}

public sealed class ServerOptions
{
    public string Url { get; set; } = "";
    public string ClientCertificate { get; set; } = "";
    public string ClientCertificatePassword { get; set; } = "";
    public string CaCertificate { get; set; } = "";
    public int TimeoutSeconds { get; set; } = 8;
    public int BatchSize { get; set; } = 100;
    public int MaxBackoffSeconds { get; set; } = 15;
}

public sealed class PingSettings
{
    public int Count { get; set; } = 4;
    public int IntervalMs { get; set; } = 200;
    public int TimeoutMs { get; set; } = 1500;
}

public sealed class DeviceOptions
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public DeviceKind Kind { get; set; } = DeviceKind.Other;
    public string Ip { get; set; } = "";
    /// <summary>Cihazın diğer IP adresleri (keşifte tanımsız sayılmaması için).</summary>
    public List<string> ExtraIps { get; set; } = [];
    public string? Parent { get; set; }
    public List<int> TcpPorts { get; set; } = [];
    public string SnmpCommunity { get; set; } = "";
}

public sealed class DiscoveryOptions
{
    public bool Enabled { get; set; }
    public int IntervalSeconds { get; set; } = 60;
    public List<string> Cidrs { get; set; } = [];
    public List<string> IgnoreIps { get; set; } = [];
}

public sealed class TracerouteOptions
{
    public bool Enabled { get; set; }
    public string Target { get; set; } = "";
    public int IntervalSeconds { get; set; } = 300;
    public int MaxHops { get; set; } = 12;
}

public sealed class BufferOptions
{
    public string Path { get; set; } = "";
    public int MaxRows { get; set; } = 100000;
}
