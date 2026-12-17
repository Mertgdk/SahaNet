import { useSiteDetail } from '../hooks'
import type { IncidentView, SiteSummary } from '../types'
import { HealthBadge, LinkBadge } from './badges'
import { DevicesTable } from './DevicesTable'
import { DiscoveredTable } from './DiscoveredTable'
import { FindingsPanel } from './FindingsPanel'
import { MetricsChart } from './MetricsChart'
import { TracerouteTable, WanDnsTables } from './NetworkTables'
import { ErrorState, Loading } from './State'
import { RelTime } from './Time'
import { Topology } from './Topology'

interface Props {
  id: string
  summary: SiteSummary | undefined
  incidents: IncidentView[]
}

export function SiteDetailPage({ id, summary, incidents }: Props) {
  // SignalR bu sahaya yeni özet getirince ayrıntı beklemeden yenilenir
  const stamp = summary ? `${summary.lastSeenAt}|${summary.health}|${summary.headline}` : ''
  const { detail, detailError, metrics, metricsAt, metricsError } = useSiteDetail(id, stamp)

  const back = (
    <a className="btn back" href="#/">
      <svg width="14" height="14" viewBox="0 0 14 14" aria-hidden="true">
        <path d="M9 2 4 7l5 5" fill="none" stroke="currentColor" strokeWidth="2" strokeLinecap="round" strokeLinejoin="round" />
      </svg>
      Tüm sahalar
    </a>
  )

  if (!detail) {
    return (
      <>
        {back}
        {detailError ? (
          <ErrorState message={detailError === 'Kayıt bulunamadı' ? 'Saha bulunamadı' : detailError} />
        ) : (
          <Loading text="Saha ayrıntısı yükleniyor..." />
        )}
      </>
    )
  }

  const siteIncidents = incidents.filter((i) => i.siteId === id)

  return (
    <>
      <div className="detail-top">
        {back}
        {detailError && <span className="banner error inline">Ayrıntı yenilenemedi: {detailError}</span>}
      </div>

      <section className={`card site-head health-${detail.health.toLowerCase()}`}>
        <div className="site-head-main">
          <h2 className="site-title">{detail.name}</h2>
          <div className="row">
            <LinkBadge type={detail.linkType} />
            <HealthBadge health={detail.health} />
          </div>
        </div>
        <p className="headline">{detail.headline}</p>
        <dl className="meta">
          <div><dt>Son veri</dt><dd><RelTime iso={detail.lastSeenAt} /></dd></div>
          <div><dt>Uç IP</dt><dd className="mono">{detail.edgeIp ?? '-'}</dd></div>
          <div><dt>Ajan</dt><dd>{detail.agentOs ?? '-'}{detail.agentVersion ? ` (v${detail.agentVersion})` : ''}</dd></div>
          <div><dt>Açık olay</dt><dd>{detail.openIncidents}</dd></div>
        </dl>
      </section>

      <section className="card">
        <h2>Topoloji</h2>
        <Topology detail={detail} />
      </section>

      <div className="two-col">
        <section className="card">
          <h2>Bulgular</h2>
          <FindingsPanel findings={detail.findings} />
        </section>
        <section className="card">
          <h2>Son 60 dakika</h2>
          {metricsError && !metrics && <ErrorState message={metricsError} />}
          {!metrics && !metricsError && <Loading />}
          {metrics && <MetricsChart points={metrics} at={metricsAt} incidents={siteIncidents} />}
          {metricsError && metrics && <p className="banner error">Grafik yenilenemedi: {metricsError}</p>}
        </section>
      </div>

      <section className="card">
        <h2>Cihazlar</h2>
        <DevicesTable devices={detail.devices} />
      </section>

      <div className="two-col even">
        <section className="card">
          <h2>WAN ve DNS</h2>
          <WanDnsTables detail={detail} />
        </section>
        <section className="card">
          <h2>Son traceroute</h2>
          <TracerouteTable trace={detail.traceroute} />
        </section>
      </div>

      <section className="card">
        <h2>Keşfedilen cihazlar</h2>
        <DiscoveredTable detail={detail} />
      </section>
    </>
  )
}
