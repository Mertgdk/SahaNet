// Sunucudaki Playbook tablosunun (docs/TASARIM.md bölüm 5) aynası.
// SiteDetail.findings içinde ekip adı ve önerilen aksiyon bulunmadığı için panel bunları buradan alır.

export const TEAM_NAMES: Record<string, string> = {
  ag: 'Ağ ve Telekom Ekibi',
  saha: 'Saha Teknik Ekibi',
  sistem: 'Merkez Sistem Ekibi',
  uygulama: 'SCADA/Uygulama Ekibi',
}

export const ACTIONS: Record<string, string> = {
  LanGatewayDown:
    "Saha router'ının enerjisini ve bağlantısını kontrol edin; gerekirse yerinde müdahale planlayın.",
  WanDown:
    'Hat sağlayıcısına (ISS/uydu) arıza kaydı açın; saha LAN\'ı sağlam, yerinde müdahale gerekmeyebilir.',
  WanDegraded:
    'Kayıp ve gecikme değerlerini sağlayıcıyla paylaşın; traceroute çıktısında sorunun başladığı atlamaya bakın.',
  DnsFailure:
    'Merkez DNS sunucusunu ve sahanın DNS ayarlarını kontrol edin; IP erişimi çalışıyor.',
  CenterServiceDown:
    'Merkez SahaNet servisini ve güvenlik duvarı kurallarını kontrol edin; saha hattı sağlam.',
  DeviceDown: 'Cihazın enerjisini ve kablosunu yerinde kontrol edin.',
  InterfaceDown: 'Switch portunun yapılandırmasını (shutdown) ve kablosunu kontrol edin.',
  ServiceDown: 'Cihaz ayakta; uygulamayı/servisi yeniden başlatın ve günlüklerine bakın.',
  SnmpNoResponse: 'SNMP servisini, community ve erişim listesi ayarlarını kontrol edin.',
  SiteSilent:
    'Sahayla telefon/telsizle iletişime geçin; bağlantı dönünce kök neden otomatik doğrulanacak.',
  UnknownHost:
    'Tanımsız cihazın kime ait olduğunu doğrulayın; yetkisizse portu kapatın.',
}

export function teamName(team: string): string {
  return TEAM_NAMES[team] ?? team
}

export function actionFor(code: string): string | null {
  return ACTIONS[code] ?? null
}
