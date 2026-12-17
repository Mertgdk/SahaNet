using SahaNet.Core.Contracts;

namespace SahaNet.Core.Diagnostics;

/// <summary>Hat türüne göre WAN kalite uyarı eşikleri (bu değerlerin üstü "kalitesiz" sayılır).</summary>
public sealed record LinkThresholds(double RttWarnMs, double LossWarnPct, double JitterWarnMs)
{
    public static LinkThresholds For(LinkType linkType) => linkType switch
    {
        LinkType.Fiber => new(100, 2, 30),
        LinkType.Cellular => new(300, 5, 80),
        LinkType.Satellite => new(1000, 5, 200),
        _ => throw new ArgumentOutOfRangeException(nameof(linkType), linkType, "Tanımsız hat türü."),
    };
}
