import { SOURCE_LABEL } from '../labels'
import { fmtDateTime } from '../format'
import type { SiteDetail } from '../types'

export function DiscoveredTable({ detail }: { detail: SiteDetail }) {
  if (detail.discovered.length === 0) return <p className="empty">Henüz ağ keşfi yapılmadı.</p>
  const names = new Map(detail.devices.map((d) => [d.id, d.name]))
  return (
    <div className="table-wrap">
      <table className="table">
        <thead>
          <tr>
            <th>IP</th>
            <th>MAC</th>
            <th>Kaynak</th>
            <th>Cihaz</th>
            <th>İlk görülme</th>
            <th>Son görülme</th>
          </tr>
        </thead>
        <tbody>
          {detail.discovered.map((h) => (
            <tr key={h.ip} className={h.knownDeviceId === null ? 'unknown-host' : undefined}>
              <td className="mono">{h.ip}</td>
              <td className="mono">{h.mac ?? '-'}</td>
              <td>{SOURCE_LABEL[h.source] ?? h.source}</td>
              <td>
                {h.knownDeviceId === null ? (
                  <span className="badge unknown-badge">TANIMSIZ</span>
                ) : (
                  (h.knownDeviceId === 'ajan' ? 'SahaNet ajanı' : names.get(h.knownDeviceId) ?? h.knownDeviceId)
                )}
              </td>
              <td className="nowrap">{fmtDateTime(h.firstSeen)}</td>
              <td className="nowrap">{fmtDateTime(h.lastSeen)}</td>
            </tr>
          ))}
        </tbody>
      </table>
    </div>
  )
}
