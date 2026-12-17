import { fmtMs, fmtPct } from '../format'
import type { SiteSummary } from '../types'
import { HealthBadge, LinkBadge } from './badges'
import { RelTime } from './Time'

export function SiteCard({ site }: { site: SiteSummary }) {
  const wan = site.wan
  return (
    <a className={`site-card health-${site.health.toLowerCase()}`} href={`#/saha/${encodeURIComponent(site.id)}`}>
      <div className="site-card-top">
        <h3>{site.name}</h3>
        <div className="row">
          <LinkBadge type={site.linkType} />
          <HealthBadge health={site.health} />
        </div>
      </div>
      <p className="headline">{site.headline}</p>
      <dl className="stats">
        <div>
          <dt>WAN gecikme</dt>
          <dd>{fmtMs(wan?.rttMs)}</dd>
        </div>
        <div>
          <dt>Paket kaybı</dt>
          <dd>{fmtPct(wan?.lossPct)}</dd>
        </div>
        <div>
          <dt>Jitter</dt>
          <dd>{fmtMs(wan?.jitterMs)}</dd>
        </div>
        <div>
          <dt>Son veri</dt>
          <dd>
            <RelTime iso={site.lastSeenAt} />
          </dd>
        </div>
        <div className="wide">
          <dt>Ajan</dt>
          <dd>{site.agentOs ?? '-'}</dd>
        </div>
      </dl>
    </a>
  )
}
