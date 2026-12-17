import { actionFor, teamName } from '../playbook'
import type { Finding } from '../types'
import { SeverityBadge } from './badges'

export function FindingsPanel({ findings }: { findings: Finding[] }) {
  if (findings.length === 0) {
    return <p className="empty">Aktif bulgu yok. Saha normal çalışıyor.</p>
  }
  return (
    <ul className="findings">
      {findings.map((f) => {
        const action = actionFor(f.code)
        return (
          <li key={`${f.code}-${f.targetId ?? ''}`} className={`finding sev-${f.severity.toLowerCase()}`}>
            <div className="finding-top">
              <SeverityBadge severity={f.severity} />
              <strong>{f.title}</strong>
            </div>
            <p>{f.detail}</p>
            <dl>
              <dt>Sorumlu ekip</dt>
              <dd>{teamName(f.team)}</dd>
              {action && (
                <>
                  <dt>Önerilen aksiyon</dt>
                  <dd>{action}</dd>
                </>
              )}
            </dl>
          </li>
        )
      })}
    </ul>
  )
}
