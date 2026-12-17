namespace SahaNet.Core.Contracts;

public enum LinkType { Fiber, Cellular, Satellite }

public enum DeviceKind { Router, Switch, Plc, Camera, Server, Other }

public enum Severity { Info, Warning, Critical }

public enum SiteHealth { Ok, Degraded, Critical, Silent, Unknown }

public enum FindingCode
{
    LanGatewayDown, WanDown, WanDegraded, DnsFailure, CenterServiceDown,
    DeviceDown, InterfaceDown, ServiceDown, SnmpNoResponse, SiteSilent, UnknownHost
}

public enum OutageCause { WanOutage, SiteRouterOutage, PowerOrAgentOutage, CenterSideIssue, Undetermined }

public enum DeviceHealth { Up, Down, Affected, Degraded, Unknown }
