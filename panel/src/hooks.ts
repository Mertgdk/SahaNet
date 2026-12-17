import { useEffect, useState, useSyncExternalStore } from 'react'
import { api, errorMessage } from './api'
import { startLive } from './live'
import type { LiveState } from './live'
import type { IncidentView, MetricPoint, SiteDetail, SiteSummary } from './types'

// ---- Ortak saniyelik saat: tüm "x sn önce" bileşenleri tek zamanlayıcıyı paylaşır ----
let nowValue = Date.now()
const listeners = new Set<() => void>()
let clockTimer: ReturnType<typeof setInterval> | undefined

function subscribeClock(cb: () => void) {
  listeners.add(cb)
  if (listeners.size === 1) {
    nowValue = Date.now()
    clockTimer = setInterval(() => {
      nowValue = Date.now()
      listeners.forEach((l) => l())
    }, 1000)
  }
  return () => {
    listeners.delete(cb)
    if (listeners.size === 0) clearInterval(clockTimer)
  }
}

export function useNow(): number {
  return useSyncExternalStore(subscribeClock, () => nowValue)
}

// ---- Hash yönlendirme: #/saha/<id> ----
export type Route = { name: 'overview' } | { name: 'site'; id: string }

function parseHash(hash: string): Route {
  const m = /^#\/saha\/(.+)$/.exec(hash)
  return m ? { name: 'site', id: decodeURIComponent(m[1]) } : { name: 'overview' }
}

function subscribeHash(cb: () => void) {
  window.addEventListener('hashchange', cb)
  return () => window.removeEventListener('hashchange', cb)
}

export function useHashRoute(): Route {
  const hash = useSyncExternalStore(subscribeHash, () => window.location.hash)
  return parseHash(hash)
}

// ---- Genel veri: saha listesi + olaylar + canlı bağlantı ----
const RETRY_AFTER_MS = 10_000

function upsertById<T extends { id: number | string }>(list: T[], item: T): T[] {
  const i = list.findIndex((x) => x.id === item.id)
  if (i < 0) return [item, ...list]
  const next = list.slice()
  next[i] = item
  return next
}

export interface Dashboard {
  sites: SiteSummary[] | null
  incidents: IncidentView[] | null
  error: string | null
  live: LiveState
  reload: () => void
}

export function useDashboard(): Dashboard {
  const [sites, setSites] = useState<SiteSummary[] | null>(null)
  const [incidents, setIncidents] = useState<IncidentView[] | null>(null)
  const [error, setError] = useState<string | null>(null)
  const [live, setLive] = useState<LiveState>('connecting')
  const [reloadKey, setReloadKey] = useState(0)

  // İlk yükleme ve yeniden yükleme; hata varsa 10 sn sonra kendiliğinden tekrar dener
  useEffect(() => {
    let cancelled = false
    let retry: ReturnType<typeof setTimeout> | undefined
    Promise.all([api.sites(), api.incidents('all', 100)])
      .then(([s, i]) => {
        if (cancelled) return
        setSites(s)
        setIncidents(i)
        setError(null)
      })
      .catch((e) => {
        if (cancelled) return
        setError(errorMessage(e))
        retry = setTimeout(() => setReloadKey((k) => k + 1), RETRY_AFTER_MS)
      })
    return () => {
      cancelled = true
      clearTimeout(retry)
    }
  }, [reloadKey])

  useEffect(
    () =>
      startLive({
        onState: setLive,
        onSite: (s) => setSites((prev) => (prev ? upsertById(prev, s) : prev)),
        onIncident: (i) => setIncidents((prev) => (prev ? upsertById(prev, i) : prev)),
        onResync: () => setReloadKey((k) => k + 1),
      }),
    [],
  )

  return { sites, incidents, error, live, reload: () => setReloadKey((k) => k + 1) }
}

// ---- Saha ayrıntısı: bulgular, cihazlar ve son 60 dakikanın ölçümleri ----
const DETAIL_REFRESH_MS = 10_000

function useTick(ms: number): number {
  const [n, setN] = useState(0)
  useEffect(() => {
    const h = setInterval(() => setN((x) => x + 1), ms)
    return () => clearInterval(h)
  }, [ms])
  return n
}

export interface SiteDetailState {
  detail: SiteDetail | null
  detailError: string | null
  metrics: MetricPoint[] | null
  metricsAt: number // ölçümlerin alındığı an; grafik penceresi buna göre kurulur
  metricsError: string | null
}

// stamp: SignalR'dan bu sahaya yeni özet gelince değişir; ayrıntı hemen yenilenir.
export function useSiteDetail(id: string, stamp: string): SiteDetailState {
  const [detail, setDetail] = useState<SiteDetail | null>(null)
  const [detailError, setDetailError] = useState<string | null>(null)
  const [metrics, setMetrics] = useState<MetricPoint[] | null>(null)
  const [metricsAt, setMetricsAt] = useState(0)
  const [metricsError, setMetricsError] = useState<string | null>(null)
  const tick = useTick(DETAIL_REFRESH_MS)

  useEffect(() => {
    let cancelled = false
    api
      .site(id)
      .then((d) => {
        if (cancelled) return
        setDetail(d)
        setDetailError(null)
      })
      .catch((e) => !cancelled && setDetailError(errorMessage(e)))
    return () => {
      cancelled = true
    }
  }, [id, stamp, tick])

  useEffect(() => {
    let cancelled = false
    api
      .metrics(id, 60)
      .then((m) => {
        if (cancelled) return
        setMetrics(m)
        setMetricsAt(Date.now())
        setMetricsError(null)
      })
      .catch((e) => !cancelled && setMetricsError(errorMessage(e)))
    return () => {
      cancelled = true
    }
  }, [id, tick])

  return { detail, detailError, metrics, metricsAt, metricsError }
}
