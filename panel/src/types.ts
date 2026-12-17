// Sunucu API sözleşmesi (docs/TASARIM.md bölüm 9). Zamanlar ISO 8601 UTC metni.

export type SiteHealth = 'Ok' | 'Degraded' | 'Critical' | 'Silent' | 'Unknown'
export type LinkType = 'Fiber' | 'Cellular' | 'Satellite'
export type Severity = 'Info' | 'Warning' | 'Critical'
export type DeviceState = 'Up' | 'Down' | 'Affected' | 'Degraded' | 'Unknown'

export interface SiteSummary {
  id: string
  name: string
  lat: number | null
  lon: number | null
  linkType: LinkType
  health: SiteHealth
  headline: string // kök neden cümlesi
  lastSeenAt: string | null
  edgeIp: string | null
  agentOs: string | null
  agentVersion: string | null
  lanRttMs: number | null
  wan: { rttMs: number | null; lossPct: number | null; jitterMs: number | null } | null
  openIncidents: number
}

export interface DeviceView {
  id: string
  name: string
  kind: string
  ip: string
  parentId: string | null
  state: DeviceState // Affected: üst cihaz/port yüzünden erişilemiyor
  note: string | null
  pingRttMs: number | null
  tcp: { port: number; open: boolean }[]
  snmp: {
    ok: boolean
    sysName: string | null
    uptimeSeconds: number | null
    interfaces: {
      name: string
      adminUp: boolean
      operUp: boolean
      inBps: number | null
      outBps: number | null
    }[]
  } | null
}

export interface SiteDetail extends SiteSummary {
  lanGateway: { target: string; reachable: boolean; rttMs: number | null } | null
  wanTargets: {
    target: string
    reachable: boolean
    rttMs: number | null
    lossPct: number
    jitterMs: number | null
  }[]
  dns: { name: string; ok: boolean; durationMs: number | null; error: string | null }[]
  devices: DeviceView[]
  findings: {
    code: string
    severity: string
    title: string
    detail: string
    team: string
    targetId: string | null
    affectedIds: string[]
  }[]
  discovered: {
    ip: string
    mac: string | null
    source: string
    knownDeviceId: string | null
    firstSeen: string
    lastSeen: string
  }[]
  traceroute: {
    target: string
    at: string
    reached: boolean
    hops: { ttl: number; address: string | null; rttMs: number | null }[]
  } | null
}

export interface MetricPoint {
  t: string
  lanRttMs: number | null
  wanRttMs: number | null
  wanLossPct: number | null
  wanJitterMs: number | null
  late: boolean
}

export interface IncidentView {
  id: number
  siteId: string
  siteName: string
  code: string
  severity: Severity
  title: string
  detail: string
  team: string
  teamName: string
  action: string
  targetId: string | null
  affectedIds: string[]
  openedAt: string
  resolvedAt: string | null
  confirmedCause: string | null
  confirmedTitle: string | null
  confirmedExplanation: string | null
  coverage: number | null
}

// Türetilmiş yardımcı türler
export type Finding = SiteDetail['findings'][number]
export type Traceroute = NonNullable<SiteDetail['traceroute']>
