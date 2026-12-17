import { isMock } from './mode'
import type { IncidentView, MetricPoint, SiteDetail, SiteSummary } from './types'

export class ApiError extends Error {
  status: number | null

  constructor(status: number | null, message: string) {
    super(message)
    this.status = status
  }
}

async function getJson<T>(url: string): Promise<T> {
  let res: Response
  try {
    res = await fetch(url, { headers: { Accept: 'application/json' } })
  } catch {
    throw new ApiError(null, 'Sunucuya ulaşılamıyor')
  }
  if (res.status === 404) throw new ApiError(404, 'Kayıt bulunamadı')
  if (res.status === 502 || res.status === 503 || res.status === 504) {
    throw new ApiError(res.status, `Sunucuya ulaşılamıyor (HTTP ${res.status})`)
  }
  if (!res.ok) throw new ApiError(res.status, `Sunucu hata döndürdü (HTTP ${res.status})`)
  return (await res.json()) as T
}

// Örnek veri modu ayrı parçada tutulur; üretim paketine yalnız ?mock=1 ile yüklenir
const mock = () => import('./mock')

export const api = {
  sites: (): Promise<SiteSummary[]> =>
    isMock ? mock().then((m) => m.sites()) : getJson('/api/sites'),

  site: (id: string): Promise<SiteDetail> =>
    isMock
      ? mock().then((m) => m.site(id) ?? Promise.reject(new ApiError(404, 'Kayıt bulunamadı')))
      : getJson(`/api/sites/${encodeURIComponent(id)}`),

  metrics: (id: string, minutes = 60): Promise<MetricPoint[]> =>
    isMock
      ? mock().then((m) => m.metrics(id, minutes))
      : getJson(`/api/sites/${encodeURIComponent(id)}/metrics?minutes=${minutes}`),

  incidents: (status: 'open' | 'all' = 'all', limit = 100): Promise<IncidentView[]> =>
    isMock
      ? mock().then((m) => m.incidents(status, limit))
      : getJson(`/api/incidents?status=${status}&limit=${limit}`),
}

export function errorMessage(e: unknown): string {
  return e instanceof ApiError ? e.message : 'Beklenmeyen hata'
}
