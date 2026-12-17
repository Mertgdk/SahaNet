import { fmtDateTime, fmtDuration } from '../format'
import type { IncidentView } from '../types'
import { SeverityBadge } from './badges'
import { Elapsed } from './Time'

interface Props {
  incidents: IncidentView[]
  emptyText: string
  // Site ayrıntı sayfasında saha sütunu gereksizdir
  showSite?: boolean
}

function ConfirmedCause({ i }: { i: IncidentView }) {
  if (!i.confirmedTitle) return null
  return (
    <div className="confirmed">
      <span className="confirmed-label">Doğrulanan kök neden</span>
      <strong>{i.confirmedTitle}</strong>
      {i.confirmedExplanation && <span className="muted">{i.confirmedExplanation}</span>}
      {i.coverage != null && <span className="muted">Ölçüm kapsamı: %{Math.round(i.coverage * 100)}</span>}
    </div>
  )
}

export function IncidentTable({ incidents, emptyText, showSite = true }: Props) {
  if (incidents.length === 0) return <p className="empty">{emptyText}</p>
  return (
    <div className="table-wrap">
      <table className="table incidents">
        <thead>
          <tr>
            <th>Önem</th>
            {showSite && <th>Saha</th>}
            <th>Olay</th>
            <th>Sorumlu ekip ve önerilen aksiyon</th>
            <th>Zaman</th>
            <th>Süre</th>
          </tr>
        </thead>
        <tbody>
          {incidents.map((i) => (
            <tr key={i.id} className={i.confirmedTitle ? 'has-confirmed' : undefined}>
              <td>
                <SeverityBadge severity={i.severity} />
              </td>
              {showSite && (
                <td>
                  <a href={`#/saha/${encodeURIComponent(i.siteId)}`}>{i.siteName}</a>
                </td>
              )}
              <td>
                <strong>{i.title}</strong>
                <div className="muted">{i.detail}</div>
                <ConfirmedCause i={i} />
              </td>
              <td>
                <strong>{i.teamName}</strong>
                <div className="muted">{i.action}</div>
              </td>
              <td className="nowrap">
                <div>Açıldı: {fmtDateTime(i.openedAt)}</div>
                {i.resolvedAt && <div>Çözüldü: {fmtDateTime(i.resolvedAt)}</div>}
              </td>
              <td className="nowrap">
                {i.resolvedAt ? (
                  fmtDuration(Date.parse(i.resolvedAt) - Date.parse(i.openedAt))
                ) : (
                  <Elapsed from={i.openedAt} />
                )}
              </td>
            </tr>
          ))}
        </tbody>
      </table>
    </div>
  )
}
