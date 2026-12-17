import { fmtClock, fmtLongDate } from '../format'
import { useNow } from '../hooks'
import { isMock } from '../mode'
import { LIVE_LABEL } from '../labels'
import type { LiveState } from '../live'

function Clock() {
  const now = useNow()
  return (
    <div className="clock" aria-label="Saat (Europe/Istanbul)">
      <span className="clock-time">{fmtClock(now)}</span>
      <span className="clock-date">{fmtLongDate(now)}</span>
    </div>
  )
}

export function Header({ live }: { live: LiveState }) {
  return (
    <header className="app-header">
      <a className="brand" href="#/" aria-label="SahaNet ana sayfa">
        <svg width="30" height="30" viewBox="0 0 32 32" aria-hidden="true">
          <circle cx="16" cy="22" r="3" fill="currentColor" />
          <path
            d="M9.5 16.5a9.2 9.2 0 0 1 13 0M5.5 12.5a14.8 14.8 0 0 1 21 0"
            fill="none"
            stroke="currentColor"
            strokeWidth="2.4"
            strokeLinecap="round"
          />
        </svg>
        <span className="brand-text">
          <span className="brand-name">SahaNet</span>
          <span className="brand-sub">Uzak Saha Ağ İzleme</span>
        </span>
      </a>
      <div className="header-right">
        {isMock && <span className="badge mock">Örnek veri</span>}
        <span className={`badge live live-${live}`} role="status">
          <span className="dot" aria-hidden="true" />
          {LIVE_LABEL[live]}
        </span>
        <Clock />
      </div>
    </header>
  )
}
