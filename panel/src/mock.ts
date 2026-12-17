// Örnek veri (?mock=1): yalnız arayüz geliştirme ve ekran görüntüsü için.
// Dört saha, TASARIM.md bölüm 12'deki demo sahalarla aynı kimlik ve konumlara sahiptir.
import { ACTIONS, TEAM_NAMES } from './playbook'
import type {
  DeviceView,
  IncidentView,
  MetricPoint,
  SiteDetail,
  SiteSummary,
} from './types'

const MIN = 60_000
// Tüm zamanlar bu ana göre verilir; sayfa açık kaldıkça süreler doğal olarak uzar
const T0 = Date.now()
const iso = (t: number) => new Date(t).toISOString()
const ago = (min: number) => iso(T0 - min * MIN)

// ---- Yardımcılar ----

function dev(
  p: Pick<DeviceView, 'id' | 'name' | 'kind' | 'ip' | 'parentId' | 'state'> & Partial<DeviceView>,
): DeviceView {
  return { note: null, pingRttMs: null, tcp: [], snmp: null, ...p }
}

function iface(name: string, operUp: boolean, inBps: number | null, outBps: number | null, adminUp = true) {
  return { name, adminUp, operUp, inBps, outBps }
}

function snmpOk(sysName: string, uptimeSeconds: number, interfaces: ReturnType<typeof iface>[]) {
  return { ok: true, sysName, uptimeSeconds, interfaces }
}

// Aynı (anahtar, sıra) her zaman aynı sayıyı verir; ölçümler yenilenince grafik oynamaz
function noise(key: string, n: number): number {
  let h = 2166136261 ^ n
  for (let i = 0; i < key.length; i++) h = Math.imul(h ^ key.charCodeAt(i), 16777619)
  h = Math.imul(h ^ (h >>> 15), 2246822507)
  h = Math.imul(h ^ (h >>> 13), 3266489909)
  return ((h ^ (h >>> 16)) >>> 0) / 4294967296
}

// ---- Olaylar ----

function incident(
  p: Pick<IncidentView, 'id' | 'siteId' | 'siteName' | 'code' | 'severity' | 'title' | 'detail' | 'team' | 'openedAt'> &
    Partial<IncidentView>,
): IncidentView {
  return {
    teamName: TEAM_NAMES[p.team] ?? p.team,
    action: ACTIONS[p.code] ?? '',
    targetId: null,
    affectedIds: [],
    resolvedAt: null,
    confirmedCause: null,
    confirmedTitle: null,
    confirmedExplanation: null,
    coverage: null,
    ...p,
  }
}

const BATMAN = { siteId: 'batman', siteName: 'Batman Kuyu Sahası' }
const ADIYAMAN = { siteId: 'adiyaman', siteName: 'Adıyaman Üretim Sahası' }
const KARADENIZ = { siteId: 'karadeniz', siteName: 'Karadeniz Doğalgaz Platformu' }
const ANKARA = { siteId: 'ankara-ofis', siteName: 'Ankara Merkez Ofis' }

const INCIDENTS: IncidentView[] = [
  incident({
    id: 108, ...BATMAN, code: 'DeviceDown', severity: 'Critical', team: 'saha',
    title: 'Switch arızası: Ana Switch',
    detail: '2 cihaz da erişilemiyor: PLC, Kamera. Switch ping, TCP ve SNMP isteklerine yanıt vermiyor.',
    targetId: 'batman-switch', affectedIds: ['batman-plc', 'batman-cam'], openedAt: ago(7),
  }),
  incident({
    id: 107, ...ANKARA, code: 'SiteSilent', severity: 'Critical', team: 'ag',
    title: 'Saha erişilemiyor',
    detail: 'WAN hattı kopuk ya da sahada enerji yok; bağlantı dönünce kök neden kesinleşecek.',
    openedAt: ago(4),
  }),
  incident({
    id: 106, ...KARADENIZ, code: 'WanDegraded', severity: 'Warning', team: 'ag',
    title: 'WAN hattı kalitesiz',
    detail: '%14 paket kaybı (eşik %5), 214 ms jitter (eşik 200 ms)',
    openedAt: ago(25),
  }),
  incident({
    id: 105, ...ADIYAMAN, code: 'UnknownHost', severity: 'Info', team: 'ag',
    title: 'Tanımsız cihaz: 10.2.0.77',
    detail: '10.2.0.77 (MAC 3c:52:82:1a:9e:40) yapılandırmada olmayan bir cihaz olarak görüldü.',
    targetId: '10.2.0.77', openedAt: ago(130),
  }),
  incident({
    id: 104, ...BATMAN, code: 'SiteSilent', severity: 'Critical', team: 'ag',
    title: 'Saha erişilemiyor',
    detail: 'WAN hattı kopuk ya da sahada enerji yok; bağlantı dönünce kök neden kesinleşecek.',
    openedAt: ago(40), resolvedAt: ago(33.5),
    confirmedCause: 'WanOutage', confirmedTitle: 'WAN hattı kesintisi (doğrulandı)',
    confirmedExplanation:
      'Kesinti boyunca 13 ölçümün tamamı ajanda kayıtlıydı ve yerel ağ sağlamdı; sorun hat sağlayıcıda.',
    coverage: 1,
  }),
  incident({
    id: 103, ...KARADENIZ, code: 'SiteSilent', severity: 'Critical', team: 'ag',
    title: 'Saha erişilemiyor',
    detail: 'WAN hattı kopuk ya da sahada enerji yok; bağlantı dönünce kök neden kesinleşecek.',
    openedAt: ago(215), resolvedAt: ago(196),
    confirmedCause: 'PowerOrAgentOutage', confirmedTitle: 'Enerji kesintisi ya da ajan kapalıydı (doğrulandı)',
    confirmedExplanation:
      'Kesinti süresince hiç ölçüm kaydedilmemiş ve ajan yeniden başlamış; sahada enerji gitmiş olabilir.',
    coverage: 0,
  }),
  incident({
    id: 102, ...BATMAN, code: 'ServiceDown', severity: 'Warning', team: 'uygulama',
    title: 'Servis yanıt vermiyor: PLC:502',
    detail: 'Cihaz ayakta (ping 2,1 ms) fakat 502 portu bağlantı kabul etmiyor',
    targetId: 'batman-plc', openedAt: ago(320), resolvedAt: ago(311),
  }),
  incident({
    id: 101, ...ADIYAMAN, code: 'DnsFailure', severity: 'Warning', team: 'sistem',
    title: 'DNS çözümleme hatası',
    detail: 'IP erişimi var, sorun DNS\'te',
    openedAt: ago(1500), resolvedAt: ago(1488),
  }),
]

export function incidents(status: 'open' | 'all', limit: number): IncidentView[] {
  const list = status === 'open' ? INCIDENTS.filter((i) => i.resolvedAt === null) : INCIDENTS
  return list.slice(0, limit)
}

const openCount = (siteId: string) =>
  INCIDENTS.filter((i) => i.siteId === siteId && i.resolvedAt === null).length

// ---- Sahalar ----

function buildSites(now: number): SiteDetail[] {
  const batman: SiteDetail = {
    id: 'batman', name: 'Batman Kuyu Sahası', lat: 37.88, lon: 41.13, linkType: 'Cellular',
    health: 'Critical', headline: 'Switch arızası: Ana Switch',
    lastSeenAt: iso(now - 6_000), edgeIp: '172.30.0.101', agentOs: 'Ubuntu 24.04 (Linux)', agentVersion: '1.0.0',
    lanRttMs: 0.8, wan: { rttMs: 62.4, lossPct: 0, jitterMs: 9.1 }, openIncidents: openCount('batman'),
    lanGateway: { target: '10.1.0.1', reachable: true, rttMs: 0.8 },
    wanTargets: [
      { target: '172.30.0.10', reachable: true, rttMs: 61.2, lossPct: 0, jitterMs: 8.4 },
      { target: '1.1.1.1', reachable: true, rttMs: 64.9, lossPct: 0, jitterMs: 9.8 },
    ],
    dns: [
      { name: 'merkez.sahanet.lab', ok: true, durationMs: 71, error: null },
      { name: 'example.com', ok: true, durationMs: 94, error: null },
    ],
    devices: [
      dev({
        id: 'batman-router', name: 'Saha Router', kind: 'Router', ip: '10.1.0.1', parentId: null, state: 'Up',
        pingRttMs: 0.8,
        snmp: snmpOk('batman-router', 12 * 86400 + 5 * 3600, [
          iface('eth0 (WAN)', true, 1_820_000, 640_000),
          iface('eth1 (LAN)', true, 940_000, 2_150_000),
        ]),
      }),
      dev({
        id: 'batman-switch', name: 'Ana Switch', kind: 'Switch', ip: '10.1.0.2', parentId: 'batman-router',
        state: 'Down', note: 'Ping, TCP ve SNMP yanıt vermiyor',
        tcp: [{ port: 22, open: false }],
        snmp: { ok: false, sysName: null, uptimeSeconds: null, interfaces: [] },
      }),
      dev({
        id: 'batman-plc', name: 'PLC', kind: 'Plc', ip: '10.1.1.11', parentId: 'batman-switch',
        state: 'Affected', note: 'Üst cihaz yanıt vermiyor: Ana Switch', tcp: [{ port: 502, open: false }],
      }),
      dev({
        id: 'batman-cam', name: 'Kamera', kind: 'Camera', ip: '10.1.1.12', parentId: 'batman-switch',
        state: 'Affected', note: 'Üst cihaz yanıt vermiyor: Ana Switch', tcp: [{ port: 554, open: false }],
      }),
    ],
    findings: [
      {
        code: 'DeviceDown', severity: 'Critical', title: 'Switch arızası: Ana Switch',
        detail: '2 cihaz da erişilemiyor: PLC, Kamera. Switch ping, TCP ve SNMP isteklerine yanıt vermiyor; router ve WAN hattı sağlam.',
        team: 'saha', targetId: 'batman-switch', affectedIds: ['batman-plc', 'batman-cam'],
      },
    ],
    discovered: [
      { ip: '10.1.0.1', mac: '02:42:0a:01:00:01', source: 'arp', knownDeviceId: 'batman-router', firstSeen: ago(4320), lastSeen: ago(1) },
      { ip: '10.1.0.2', mac: '02:42:0a:01:00:02', source: 'arp', knownDeviceId: 'batman-switch', firstSeen: ago(4320), lastSeen: ago(8) },
      { ip: '10.1.1.11', mac: '02:42:0a:01:01:0b', source: 'snmp-arp', knownDeviceId: 'batman-plc', firstSeen: ago(4320), lastSeen: ago(8) },
      { ip: '10.1.1.12', mac: '02:42:0a:01:01:0c', source: 'snmp-arp', knownDeviceId: 'batman-cam', firstSeen: ago(4320), lastSeen: ago(8) },
    ],
    traceroute: {
      target: '172.30.0.10', at: ago(3), reached: true,
      hops: [
        { ttl: 1, address: '10.1.0.1', rttMs: 0.9 },
        { ttl: 2, address: '100.64.12.1', rttMs: 48.3 },
        { ttl: 3, address: null, rttMs: null },
        { ttl: 4, address: '172.30.0.10', rttMs: 62.7 },
      ],
    },
  }

  const adiyaman: SiteDetail = {
    id: 'adiyaman', name: 'Adıyaman Üretim Sahası', lat: 37.76, lon: 38.28, linkType: 'Fiber',
    health: 'Ok', headline: 'Normal',
    lastSeenAt: iso(now - 3_000), edgeIp: '172.30.0.102', agentOs: 'Debian 12 (Linux)', agentVersion: '1.0.0',
    lanRttMs: 0.6, wan: { rttMs: 12.7, lossPct: 0, jitterMs: 1.6 }, openIncidents: openCount('adiyaman'),
    lanGateway: { target: '10.2.0.1', reachable: true, rttMs: 0.6 },
    wanTargets: [
      { target: '172.30.0.10', reachable: true, rttMs: 12.1, lossPct: 0, jitterMs: 1.4 },
      { target: '1.1.1.1', reachable: true, rttMs: 13.4, lossPct: 0, jitterMs: 1.9 },
    ],
    dns: [
      { name: 'merkez.sahanet.lab', ok: true, durationMs: 14, error: null },
      { name: 'example.com', ok: true, durationMs: 21, error: null },
    ],
    devices: [
      dev({
        id: 'adiyaman-router', name: 'Saha Router', kind: 'Router', ip: '10.2.0.1', parentId: null, state: 'Up',
        pingRttMs: 0.6,
        snmp: snmpOk('adiyaman-router', 31 * 86400 + 2 * 3600, [
          iface('eth0 (WAN)', true, 4_200_000, 1_300_000),
          iface('eth1 (LAN)', true, 1_900_000, 4_400_000),
        ]),
      }),
      dev({
        id: 'adiyaman-switch', name: 'Ana Switch', kind: 'Switch', ip: '10.2.0.2', parentId: 'adiyaman-router',
        state: 'Up', pingRttMs: 0.9, tcp: [{ port: 22, open: true }],
        snmp: snmpOk('adiyaman-sw1', 31 * 86400, [
          iface('ge-0/0/1 (yukarı hat)', true, 4_400_000, 1_900_000),
          iface('ge-0/0/2 (PLC)', true, 310_000, 120_000),
          iface('ge-0/0/3 (Kamera)', true, 90_000, 2_800_000),
          iface('ge-0/0/4', false, null, null, false),
        ]),
      }),
      dev({
        id: 'adiyaman-plc', name: 'PLC', kind: 'Plc', ip: '10.2.1.11', parentId: 'adiyaman-switch', state: 'Up',
        pingRttMs: 1.7, tcp: [{ port: 502, open: true }],
      }),
      dev({
        id: 'adiyaman-cam', name: 'Kamera', kind: 'Camera', ip: '10.2.1.12', parentId: 'adiyaman-switch',
        state: 'Up', pingRttMs: 2.4, tcp: [{ port: 554, open: true }],
      }),
    ],
    findings: [],
    discovered: [
      { ip: '10.2.0.1', mac: '02:42:0a:02:00:01', source: 'arp', knownDeviceId: 'adiyaman-router', firstSeen: ago(8000), lastSeen: ago(1) },
      { ip: '10.2.0.2', mac: '02:42:0a:02:00:02', source: 'arp', knownDeviceId: 'adiyaman-switch', firstSeen: ago(8000), lastSeen: ago(1) },
      { ip: '10.2.1.11', mac: '02:42:0a:02:01:0b', source: 'snmp-arp', knownDeviceId: 'adiyaman-plc', firstSeen: ago(8000), lastSeen: ago(1) },
      { ip: '10.2.1.12', mac: '02:42:0a:02:01:0c', source: 'snmp-arp', knownDeviceId: 'adiyaman-cam', firstSeen: ago(8000), lastSeen: ago(1) },
      { ip: '10.2.0.77', mac: '3c:52:82:1a:9e:40', source: 'arp', knownDeviceId: null, firstSeen: ago(130), lastSeen: ago(1) },
    ],
    traceroute: {
      target: '172.30.0.10', at: ago(2), reached: true,
      hops: [
        { ttl: 1, address: '10.2.0.1', rttMs: 0.7 },
        { ttl: 2, address: '85.110.4.1', rttMs: 6.2 },
        { ttl: 3, address: '172.30.0.10', rttMs: 12.4 },
      ],
    },
  }

  const karadeniz: SiteDetail = {
    id: 'karadeniz', name: 'Karadeniz Doğalgaz Platformu', lat: 41.95, lon: 31.4, linkType: 'Satellite',
    health: 'Degraded', headline: 'WAN hattı kalitesiz',
    lastSeenAt: iso(now - 12_000), edgeIp: '172.30.0.103', agentOs: 'Ubuntu 22.04 (Linux)', agentVersion: '1.0.0',
    lanRttMs: 0.9, wan: { rttMs: 812.5, lossPct: 14, jitterMs: 214.2 }, openIncidents: openCount('karadeniz'),
    lanGateway: { target: '10.3.0.1', reachable: true, rttMs: 0.9 },
    wanTargets: [
      { target: '172.30.0.10', reachable: true, rttMs: 790.4, lossPct: 14, jitterMs: 198.7 },
      { target: '1.1.1.1', reachable: true, rttMs: 834.6, lossPct: 22, jitterMs: 230.1 },
    ],
    dns: [
      { name: 'merkez.sahanet.lab', ok: true, durationMs: 1210, error: null },
      { name: 'example.com', ok: false, durationMs: null, error: 'Zaman aşımı' },
    ],
    devices: [
      dev({
        id: 'karadeniz-router', name: 'Platform Router', kind: 'Router', ip: '10.3.0.1', parentId: null,
        state: 'Up', pingRttMs: 0.9,
        snmp: snmpOk('karadeniz-router', 96 * 86400, [
          iface('eth0 (VSAT)', true, 980_000, 410_000),
          iface('eth1 (LAN)', true, 520_000, 1_100_000),
        ]),
      }),
      dev({
        id: 'karadeniz-switch', name: 'Ana Switch', kind: 'Switch', ip: '10.3.0.2', parentId: 'karadeniz-router',
        state: 'Up', pingRttMs: 1.1, tcp: [{ port: 22, open: true }],
        snmp: snmpOk('karadeniz-sw1', 96 * 86400, [
          iface('ge-0/0/1 (yukarı hat)', true, 1_100_000, 520_000),
          iface('ge-0/0/2 (PLC)', true, 220_000, 90_000),
          iface('ge-0/0/3 (Kamera)', true, 60_000, 880_000),
        ]),
      }),
      dev({
        id: 'karadeniz-plc', name: 'PLC', kind: 'Plc', ip: '10.3.1.11', parentId: 'karadeniz-switch',
        state: 'Up', pingRttMs: 2.0, tcp: [{ port: 502, open: true }],
      }),
      dev({
        id: 'karadeniz-cam', name: 'Kamera', kind: 'Camera', ip: '10.3.1.12', parentId: 'karadeniz-switch',
        state: 'Up', pingRttMs: 2.9, tcp: [{ port: 554, open: true }],
      }),
    ],
    findings: [
      {
        code: 'WanDegraded', severity: 'Warning', title: 'WAN hattı kalitesiz',
        detail: '%14 paket kaybı (eşik %5), 214 ms jitter (eşik 200 ms). Yerel ağ sağlam, router gecikmesi 0,9 ms.',
        team: 'ag', targetId: '172.30.0.10', affectedIds: [],
      },
      {
        code: 'DnsFailure', severity: 'Warning', title: 'DNS çözümleme hatası',
        detail: 'IP erişimi var, sorun DNS\'te: example.com çözülemedi (zaman aşımı).',
        team: 'sistem', targetId: 'example.com', affectedIds: [],
      },
    ],
    discovered: [
      { ip: '10.3.0.1', mac: '02:42:0a:03:00:01', source: 'arp', knownDeviceId: 'karadeniz-router', firstSeen: ago(20000), lastSeen: ago(2) },
      { ip: '10.3.0.2', mac: '02:42:0a:03:00:02', source: 'arp', knownDeviceId: 'karadeniz-switch', firstSeen: ago(20000), lastSeen: ago(2) },
      { ip: '10.3.1.11', mac: '02:42:0a:03:01:0b', source: 'snmp-arp', knownDeviceId: 'karadeniz-plc', firstSeen: ago(20000), lastSeen: ago(2) },
      { ip: '10.3.1.12', mac: '02:42:0a:03:01:0c', source: 'snmp-arp', knownDeviceId: 'karadeniz-cam', firstSeen: ago(20000), lastSeen: ago(2) },
    ],
    traceroute: {
      target: '172.30.0.10', at: ago(4), reached: true,
      hops: [
        { ttl: 1, address: '10.3.0.1', rttMs: 1.0 },
        { ttl: 2, address: '192.168.100.1', rttMs: 12.4 },
        { ttl: 3, address: '203.0.113.9', rttMs: 641.8 },
        { ttl: 4, address: '203.0.113.2', rttMs: 655.1 },
        { ttl: 5, address: '172.30.0.10', rttMs: 812.0 },
      ],
    },
  }

  const unknownState = { state: 'Unknown' as const, note: 'Ajan susuyor; son durum bilinmiyor' }
  const ankara: SiteDetail = {
    id: 'ankara-ofis', name: 'Ankara Merkez Ofis', lat: 39.92, lon: 32.85, linkType: 'Fiber',
    health: 'Silent', headline: 'Saha erişilemiyor',
    lastSeenAt: iso(T0 - 4.5 * MIN), edgeIp: '88.230.14.7', agentOs: 'Windows 11 Pro 10.0.26100', agentVersion: '1.0.0',
    lanRttMs: null, wan: null, openIncidents: openCount('ankara-ofis'),
    lanGateway: null, wanTargets: [], dns: [],
    devices: [
      dev({ id: 'ankara-router', name: 'Ofis Router', kind: 'Router', ip: '192.168.10.1', parentId: null, ...unknownState }),
      dev({ id: 'ankara-switch', name: 'Kat Switch', kind: 'Switch', ip: '192.168.10.2', parentId: 'ankara-router', ...unknownState }),
      dev({ id: 'ankara-srv', name: 'Dosya Sunucusu', kind: 'Server', ip: '192.168.10.20', parentId: 'ankara-switch', ...unknownState }),
    ],
    findings: [
      {
        code: 'SiteSilent', severity: 'Critical', title: 'Saha erişilemiyor',
        detail: 'Uç adres (88.230.14.7) ping\'e yanıt vermiyor. WAN hattı kopuk ya da sahada enerji yok; bağlantı dönünce kök neden kesinleşecek.',
        team: 'ag', targetId: null, affectedIds: [],
      },
    ],
    discovered: [
      { ip: '192.168.10.1', mac: '02:42:c0:a8:0a:01', source: 'arp', knownDeviceId: 'ankara-router', firstSeen: ago(30000), lastSeen: ago(5) },
      { ip: '192.168.10.2', mac: '02:42:c0:a8:0a:02', source: 'arp', knownDeviceId: 'ankara-switch', firstSeen: ago(30000), lastSeen: ago(5) },
      { ip: '192.168.10.20', mac: '02:42:c0:a8:0a:14', source: 'snmp-arp', knownDeviceId: 'ankara-srv', firstSeen: ago(30000), lastSeen: ago(5) },
    ],
    traceroute: {
      target: '172.30.0.10', at: ago(6), reached: true,
      hops: [
        { ttl: 1, address: '192.168.10.1', rttMs: 0.5 },
        { ttl: 2, address: '88.230.0.1', rttMs: 7.9 },
        { ttl: 3, address: '172.30.0.10', rttMs: 10.3 },
      ],
    },
  }

  return [batman, adiyaman, karadeniz, ankara]
}

function summaryOf(d: SiteDetail): SiteSummary {
  return {
    id: d.id, name: d.name, lat: d.lat, lon: d.lon, linkType: d.linkType,
    health: d.health, headline: d.headline, lastSeenAt: d.lastSeenAt, edgeIp: d.edgeIp,
    agentOs: d.agentOs, agentVersion: d.agentVersion, lanRttMs: d.lanRttMs, wan: d.wan,
    openIncidents: d.openIncidents,
  }
}

export function sites(): SiteSummary[] {
  return buildSites(Date.now()).map(summaryOf)
}

export function site(id: string): SiteDetail | undefined {
  return buildSites(Date.now()).find((s) => s.id === id)
}

// ---- Ölçümler: her sahanın kendi öyküsü var ----

type Sample = Omit<MetricPoint, 't'>

// m: yükleme anına göre dakika (negatif = geçmiş), r: 0-1 arası kararlı rastgele sayı üreteci
type Profile = (m: number, r: (k: number) => number) => Sample | null

const PROFILES: Record<string, Profile> = {
  // 40-33,5 dk önce WAN koptu: ajan ölçmeye devam etti, ölçümler sonradan geldi (late)
  batman: (m, r) => {
    const lan = 0.7 + r(1) * 0.4
    if (m > -40 && m < -33.5) {
      return { lanRttMs: lan, wanRttMs: null, wanLossPct: 100, wanJitterMs: null, late: true }
    }
    return { lanRttMs: lan, wanRttMs: 55 + r(2) * 20, wanLossPct: 0, wanJitterMs: 5 + r(3) * 7, late: false }
  },
  adiyaman: (_m, r) => ({
    lanRttMs: 0.5 + r(1) * 0.3,
    wanRttMs: 11 + r(2) * 3,
    wanLossPct: 0,
    wanJitterMs: 1 + r(3) * 1.5,
    late: false,
  }),
  // Son 25 dakikada kayıp ve gecikme yükseldi
  karadeniz: (m, r) => {
    const lan = 0.8 + r(1) * 0.3
    if (m < -25) {
      return { lanRttMs: lan, wanRttMs: 600 + r(2) * 60, wanLossPct: 0, wanJitterMs: 30 + r(3) * 30, late: false }
    }
    const lossy = r(4) > 0.35
    return {
      lanRttMs: lan,
      wanRttMs: 650 + r(2) * 300,
      wanLossPct: lossy ? Math.round(5 + r(5) * 25) : 0,
      wanJitterMs: 90 + r(3) * 130,
      late: false,
    }
  },
  // 4,5 dakika önce ajandan haber kesildi
  'ankara-ofis': (m, r) =>
    m > -4.5
      ? null
      : { lanRttMs: 0.4 + r(1) * 0.3, wanRttMs: 9 + r(2) * 3, wanLossPct: 0, wanJitterMs: 1 + r(3), late: false },
}

export function metrics(id: string, minutes: number): MetricPoint[] {
  const profile = PROFILES[id]
  if (!profile) return []
  const step = 30_000
  const end = Math.floor(Date.now() / step) * step
  const out: MetricPoint[] = []
  for (let t = end - minutes * MIN; t <= end; t += step) {
    const sample = profile((t - T0) / MIN, (k) => noise(id, (t / step) * 8 + k))
    if (sample) out.push({ t: iso(t), ...sample })
  }
  return out
}

// ---- Sahte canlı güncelleme (SignalR yerine) ----

export function liveTick(): SiteSummary[] {
  const now = Date.now()
  return buildSites(now)
    .filter((s) => s.health !== 'Silent')
    .map((s) => {
      const sum = summaryOf(s)
      if (sum.wan?.rttMs != null) {
        sum.wan = { ...sum.wan, rttMs: Math.round((sum.wan.rttMs + (Math.random() - 0.5) * 6) * 10) / 10 }
      }
      return sum
    })
}
