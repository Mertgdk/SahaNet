import { HEALTH_RANK, SEVERITY_RANK } from '../labels'
import type { IncidentView, SiteSummary } from '../types'
import { IncidentTable } from './IncidentTable'
import { SiteCard } from './SiteCard'
import { SiteMap } from './SiteMap'

const RESOLVED_SHOWN = 10

export function Overview({ sites, incidents }: { sites: SiteSummary[]; incidents: IncidentView[] }) {
  const ordered = sites.slice().sort((a, b) => HEALTH_RANK[a.health] - HEALTH_RANK[b.health])
  const active = incidents
    .filter((i) => i.resolvedAt === null)
    .sort((a, b) => SEVERITY_RANK[a.severity] - SEVERITY_RANK[b.severity] || Date.parse(b.openedAt) - Date.parse(a.openedAt))
  const resolved = incidents
    .filter((i) => i.resolvedAt !== null)
    .sort((a, b) => Date.parse(b.resolvedAt ?? '') - Date.parse(a.resolvedAt ?? ''))
    .slice(0, RESOLVED_SHOWN)

  return (
    <>
      <div className="overview-grid">
        <section className="card map-card" aria-label="Saha haritası">
          <SiteMap sites={sites} />
        </section>
        <section className="site-cards" aria-label="Sahalar">
          {ordered.map((s) => (
            <SiteCard key={s.id} site={s} />
          ))}
        </section>
      </div>
      <section className="card">
        <h2>
          Aktif olaylar <span className="count">{active.length}</span>
        </h2>
        <IncidentTable incidents={active} emptyText="Açık olay yok. Tüm sahalar sorunsuz çalışıyor." />
      </section>
      <section className="card">
        <h2>Son çözülenler</h2>
        <IncidentTable incidents={resolved} emptyText="Henüz çözülmüş olay yok." />
      </section>
    </>
  )
}
