namespace SahaNet.Core.Contracts;

public sealed record Finding(FindingCode Code, Severity Severity, string? TargetId,
    string Title, string Detail, IReadOnlyList<string> AffectedIds, string Team);

public sealed record Diagnosis(SiteHealth Health, IReadOnlyList<Finding> Findings)
{
    public string Headline => Findings.Count == 0 ? "Normal" : Findings[0].Title;
}

public sealed record OutageVerdict(OutageCause Cause, double Coverage, bool AgentRestarted, string Title, string Explanation);

public sealed record DeviceState(DeviceHealth State, string? Note);
