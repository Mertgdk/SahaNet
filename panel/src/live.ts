import { HubConnectionBuilder, HubConnectionState } from '@microsoft/signalr'
import type { HubConnection } from '@microsoft/signalr'
import { isMock } from './mode'
import type { IncidentView, SiteSummary } from './types'

export type LiveState = 'connecting' | 'connected' | 'reconnecting' | 'disconnected'

export interface LiveHandlers {
  onState: (state: LiveState) => void
  onSite: (site: SiteSummary) => void
  onIncident: (incident: IncidentView) => void
  // Bağlantı koptuktan sonra geri geldiğinde çağrılır; kaçan güncellemeler için her şey yeniden çekilir
  onResync: () => void
}

const RETRY_MAX_MS = 15_000

// Bağlantı koparsa vazgeçmeden artan aralıklarla yeniden dener
const retryPolicy = {
  nextRetryDelayInMilliseconds: (ctx: { previousRetryCount: number }) =>
    Math.min(RETRY_MAX_MS, 1000 * (ctx.previousRetryCount + 1)),
}

const sleep = (ms: number) => new Promise((r) => setTimeout(r, ms))

// Canlı bağlantıyı başlatır; döndürülen işlev bağlantıyı kapatır.
export function startLive(h: LiveHandlers): () => void {
  if (isMock) return startMock(h)

  let stopped = false
  const connection: HubConnection = new HubConnectionBuilder()
    .withUrl('/hubs/live')
    .withAutomaticReconnect(retryPolicy)
    .build()

  connection.on('siteUpdated', (s: SiteSummary) => h.onSite(s))
  connection.on('incidentChanged', (i: IncidentView) => h.onIncident(i))
  connection.onreconnecting(() => h.onState('reconnecting'))
  connection.onreconnected(() => {
    h.onState('connected')
    h.onResync()
  })
  // Otomatik yeniden bağlanma pes ederse (ör. sunucu uzun süre kapalı) elle devam edilir
  connection.onclose(() => {
    if (stopped) return
    h.onState('disconnected')
    void connectLoop(true)
  })

  async function connectLoop(isRetry: boolean) {
    let delay = 1000
    while (!stopped && connection.state === HubConnectionState.Disconnected) {
      try {
        await connection.start()
        if (stopped) return
        h.onState('connected')
        if (isRetry) h.onResync()
        return
      } catch {
        if (stopped) return
        h.onState('disconnected')
        isRetry = true
        await sleep(delay)
        delay = Math.min(RETRY_MAX_MS, delay * 2)
      }
    }
  }

  h.onState('connecting')
  void connectLoop(false)

  return () => {
    stopped = true
    void connection.stop()
  }
}

// Örnek veri modu: bağlantı hep "Canlı"; ara sıra saha güncellemesi üretilir
function startMock(h: LiveHandlers): () => void {
  let stopped = false
  let timer: ReturnType<typeof setInterval> | undefined
  h.onState('connected')
  void import('./mock').then((m) => {
    if (stopped) return
    timer = setInterval(() => m.liveTick().forEach(h.onSite), 4000)
  })
  return () => {
    stopped = true
    clearInterval(timer)
  }
}
