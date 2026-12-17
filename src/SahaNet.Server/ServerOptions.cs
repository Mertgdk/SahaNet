using SahaNet.Core.Contracts;

namespace SahaNet.Server;

/// <summary>appsettings "SahaNet" bölümü (TASARIM.md bölüm 16).</summary>
public sealed class ServerOptions
{
    public const string Section = "SahaNet";

    public int PanelPort { get; set; } = 8080;
    public int AgentPort { get; set; } = 8443;
    public string PublicPanelUrl { get; set; } = "http://localhost:8080";
    public TlsOptions Tls { get; set; } = new();
    public SilenceOptions Silence { get; set; } = new();
    public IncidentOptions Incidents { get; set; } = new();
    public RetentionOptions Retention { get; set; } = new();
    public List<SiteConfig> Sites { get; set; } = [];
    public AlertingOptions Alerting { get; set; } = new();
}

public sealed class TlsOptions
{
    public string ServerCertificate { get; set; } = "";
    public string? ServerCertificatePassword { get; set; }
    public string CaCertificate { get; set; } = "";
}

public sealed class SilenceOptions
{
    public int ThresholdSeconds { get; set; } = 120;
    public int CheckIntervalSeconds { get; set; } = 10;
}

public sealed class IncidentOptions
{
    public int OpenAfter { get; set; } = 2;
    public int ResolveAfter { get; set; } = 2;
    /// <summary>Bu süreden eski ölçümler olay motoruna verilmez.</summary>
    public int FreshnessSeconds { get; set; } = 90;
}

public sealed class RetentionOptions
{
    public int Days { get; set; } = 7;
}

public sealed class SiteConfig
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public double? Lat { get; set; }
    public double? Lon { get; set; }
    public LinkType LinkType { get; set; } = LinkType.Fiber;
    /// <summary>Doluysa ajanın bağlandığı uzak IP'yi ezer.</summary>
    public string? EdgeIp { get; set; }
    public double? RttWarnMs { get; set; }
    public double? LossWarnPct { get; set; }
    public double? JitterWarnMs { get; set; }
}

public sealed class AlertingOptions
{
    public SmtpOptions Smtp { get; set; } = new();
    public TelegramOptions Telegram { get; set; } = new();
    /// <summary>Ekip kodu (ag, saha, sistem, uygulama) -> e-posta listesi.</summary>
    public Dictionary<string, string[]> Teams { get; set; } = [];
}

public sealed class SmtpOptions
{
    public bool Enabled { get; set; }
    public string Host { get; set; } = "localhost";
    public int Port { get; set; } = 25;
    public bool UseSsl { get; set; }
    public string From { get; set; } = "sahanet@localhost";
    public string? User { get; set; }
    public string? Password { get; set; }
}

public sealed class TelegramOptions
{
    public string? BotToken { get; set; }
    /// <summary>Ekip kodu -> sohbet kimlikleri (virgülle ayrılmış).</summary>
    public Dictionary<string, string> ChatIds { get; set; } = [];
}
