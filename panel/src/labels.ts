import type { DeviceState, LinkType, Severity, SiteHealth } from './types'

export const HEALTH_LABEL: Record<SiteHealth, string> = {
  Ok: 'Normal',
  Degraded: 'Kalitesiz',
  Critical: 'Kritik',
  Silent: 'Sessiz',
  Unknown: 'Bilinmiyor',
}

export const LINK_LABEL: Record<LinkType, string> = {
  Fiber: 'Fiber',
  Cellular: '4G',
  Satellite: 'Uydu',
}

export const SEVERITY_LABEL: Record<Severity, string> = {
  Info: 'Bilgi',
  Warning: 'Uyarı',
  Critical: 'Kritik',
}

export const DEVICE_STATE_LABEL: Record<DeviceState, string> = {
  Up: 'Çalışıyor',
  Down: 'Yanıt vermiyor',
  Affected: 'Etkilenen',
  Degraded: 'Kalitesiz',
  Unknown: 'Bilinmiyor',
}

export const KIND_LABEL: Record<string, string> = {
  Router: 'Router',
  Switch: 'Switch',
  Plc: 'PLC',
  Camera: 'Kamera',
  Server: 'Sunucu',
  Other: 'Cihaz',
}

export const SOURCE_LABEL: Record<string, string> = {
  arp: 'ARP',
  'snmp-arp': 'SNMP ARP',
  ping: 'Ping taraması',
}

// Leaflet SVG özellikleri CSS değişkeni çözemediği için harita renkleri burada sabit tutulur
export const HEALTH_COLOR: Record<SiteHealth, string> = {
  Ok: '#2fbf71',
  Degraded: '#f5a623',
  Critical: '#ef4444',
  Silent: '#f87171',
  Unknown: '#6b7c8f',
}

// Kötüden iyiye: kart ve olay sıralaması için
export const HEALTH_RANK: Record<SiteHealth, number> = {
  Critical: 0,
  Silent: 1,
  Degraded: 2,
  Unknown: 3,
  Ok: 4,
}

export const SEVERITY_RANK: Record<Severity, number> = { Critical: 0, Warning: 1, Info: 2 }

export const LIVE_LABEL = {
  connecting: 'Bağlanıyor',
  connected: 'Canlı',
  reconnecting: 'Yeniden bağlanıyor',
  disconnected: 'Bağlantı yok',
} as const
