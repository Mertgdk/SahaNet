using SahaNet.Core.Contracts;

namespace SahaNet.Core.Diagnostics;

/// <summary>Bulgu koduna göre sorumlu ekip ve önerilen aksiyon.</summary>
public static class Playbook
{
    public const string TeamNetwork = "ag";
    public const string TeamField = "saha";
    public const string TeamSystem = "sistem";
    public const string TeamApplication = "uygulama";

    public static string TeamFor(FindingCode code) => code switch
    {
        FindingCode.LanGatewayDown => TeamField,
        FindingCode.WanDown => TeamNetwork,
        FindingCode.WanDegraded => TeamNetwork,
        FindingCode.DnsFailure => TeamSystem,
        FindingCode.CenterServiceDown => TeamSystem,
        FindingCode.DeviceDown => TeamField,
        FindingCode.InterfaceDown => TeamField,
        FindingCode.ServiceDown => TeamApplication,
        FindingCode.SnmpNoResponse => TeamNetwork,
        FindingCode.SiteSilent => TeamNetwork,
        FindingCode.UnknownHost => TeamNetwork,
        _ => throw new ArgumentOutOfRangeException(nameof(code), code, "Tanımsız bulgu kodu."),
    };

    public static string TeamName(string team) => team switch
    {
        TeamNetwork => "Ağ ve Telekom Ekibi",
        TeamField => "Saha Teknik Ekibi",
        TeamSystem => "Merkez Sistem Ekibi",
        TeamApplication => "SCADA/Uygulama Ekibi",
        _ => team,
    };

    public static string ActionFor(FindingCode code) => code switch
    {
        FindingCode.LanGatewayDown => "Saha router'ının enerjisini ve bağlantısını kontrol edin; gerekirse yerinde müdahale planlayın.",
        FindingCode.WanDown => "Hat sağlayıcısına (ISS/uydu) arıza kaydı açın; saha LAN'ı sağlam, yerinde müdahale gerekmeyebilir.",
        FindingCode.WanDegraded => "Kayıp ve gecikme değerlerini sağlayıcıyla paylaşın; traceroute çıktısında sorunun başladığı atlamaya bakın.",
        FindingCode.DnsFailure => "Merkez DNS sunucusunu ve sahanın DNS ayarlarını kontrol edin; IP erişimi çalışıyor.",
        FindingCode.CenterServiceDown => "Merkez SahaNet servisini ve güvenlik duvarı kurallarını kontrol edin; saha hattı sağlam.",
        FindingCode.DeviceDown => "Cihazın enerjisini ve kablosunu yerinde kontrol edin.",
        FindingCode.InterfaceDown => "Switch portunun yapılandırmasını (shutdown) ve kablosunu kontrol edin.",
        FindingCode.ServiceDown => "Cihaz ayakta; uygulamayı/servisi yeniden başlatın ve günlüklerine bakın.",
        FindingCode.SnmpNoResponse => "SNMP servisini, community ve erişim listesi ayarlarını kontrol edin.",
        FindingCode.SiteSilent => "Sahayla telefon/telsizle iletişime geçin; bağlantı dönünce kök neden otomatik doğrulanacak.",
        FindingCode.UnknownHost => "Tanımsız cihazın kime ait olduğunu doğrulayın; yetkisizse portu kapatın.",
        _ => throw new ArgumentOutOfRangeException(nameof(code), code, "Tanımsız bulgu kodu."),
    };

    // Kesinti doğrulaması için ekip ve aksiyon: doğrulanan nedenin bulgu karşılığına eşlenir.
    public static string TeamFor(OutageCause cause) => cause switch
    {
        OutageCause.WanOutage => TeamNetwork,
        OutageCause.SiteRouterOutage => TeamField,
        OutageCause.PowerOrAgentOutage => TeamField,
        OutageCause.CenterSideIssue => TeamSystem,
        OutageCause.Undetermined => TeamNetwork,
        _ => throw new ArgumentOutOfRangeException(nameof(cause), cause, "Tanımsız kesinti nedeni."),
    };

    public static string ActionFor(OutageCause cause) => cause switch
    {
        OutageCause.WanOutage => ActionFor(FindingCode.WanDown),
        OutageCause.SiteRouterOutage => ActionFor(FindingCode.LanGatewayDown),
        OutageCause.PowerOrAgentOutage => "Sahadaki enerji kesintisini ve UPS durumunu, ajan servisinin neden durduğunu (ajan günlüğü) kontrol edin.",
        OutageCause.CenterSideIssue => ActionFor(FindingCode.CenterServiceDown),
        OutageCause.Undetermined => "Boşluktaki ölçüm kayıtlarını inceleyin; sahayla iletişime geçip kesintinin nedenini doğrulayın.",
        _ => throw new ArgumentOutOfRangeException(nameof(cause), cause, "Tanımsız kesinti nedeni."),
    };
}
