import { DEVICE_STATE_LABEL, HEALTH_LABEL, LINK_LABEL, SEVERITY_LABEL } from '../labels'
import type { DeviceState, LinkType, Severity, SiteHealth } from '../types'

// Durum yalnız renkle değil metinle de verilir
export function HealthBadge({ health }: { health: SiteHealth }) {
  return (
    <span className={`badge health-${health.toLowerCase()}`}>
      <span className="dot" aria-hidden="true" />
      {HEALTH_LABEL[health]}
    </span>
  )
}

export function LinkBadge({ type }: { type: LinkType }) {
  return <span className="badge link">{LINK_LABEL[type]}</span>
}

export function SeverityBadge({ severity }: { severity: Severity | string }) {
  const s = (severity in SEVERITY_LABEL ? severity : 'Info') as Severity
  return <span className={`badge sev-${s.toLowerCase()}`}>{SEVERITY_LABEL[s]}</span>
}

export function DeviceStateBadge({ state }: { state: DeviceState }) {
  return (
    <span className={`badge dev-${state.toLowerCase()}`}>
      <span className="dot" aria-hidden="true" />
      {DEVICE_STATE_LABEL[state]}
    </span>
  )
}
