import { KIND_LABEL } from '../labels'
import { fmtBps, fmtMs, fmtUptime } from '../format'
import type { DeviceView } from '../types'
import { DeviceStateBadge } from './badges'

type Iface = NonNullable<DeviceView['snmp']>['interfaces'][number]

function ifaceState(i: Iface): { text: string; cls: string } {
  if (i.operUp) return { text: 'Yukarı', cls: 'ok' }
  if (!i.adminUp) return { text: 'Yönetimsel kapalı', cls: 'muted-dot' }
  return { text: 'Aşağı', cls: 'bad' }
}

function Interfaces({ snmp }: { snmp: DeviceView['snmp'] }) {
  if (!snmp || !snmp.ok || snmp.interfaces.length === 0) return <span className="muted">-</span>
  const up = snmp.interfaces.filter((i) => i.operUp).length
  return (
    <div>
      <div>
        <strong>{up} yukarı</strong> / {snmp.interfaces.length - up} aşağı
      </div>
      <ul className="ifaces">
        {snmp.interfaces.map((i) => {
          const st = ifaceState(i)
          return (
            <li key={i.name}>
              <span className={`dot ${st.cls}`} aria-hidden="true" />
              {i.name}: {st.text}
              {i.operUp && (
                <span className="muted"> (giriş {fmtBps(i.inBps)}, çıkış {fmtBps(i.outBps)})</span>
              )}
            </li>
          )
        })}
      </ul>
    </div>
  )
}

function SnmpCell({ snmp }: { snmp: DeviceView['snmp'] }) {
  if (!snmp) return <span className="muted">Tanımsız</span>
  if (!snmp.ok) return <span className="bad-text">Yanıt yok</span>
  return (
    <>
      <div>{fmtUptime(snmp.uptimeSeconds)}</div>
      {snmp.sysName && <div className="muted mono">{snmp.sysName}</div>}
    </>
  )
}

export function DevicesTable({ devices }: { devices: DeviceView[] }) {
  if (devices.length === 0) return <p className="empty">Tanımlı cihaz yok.</p>
  return (
    <div className="table-wrap">
      <table className="table">
        <thead>
          <tr>
            <th>Cihaz</th>
            <th>Durum</th>
            <th>IP</th>
            <th>Ping</th>
            <th>TCP portları</th>
            <th>SNMP çalışma süresi</th>
            <th>Arayüzler</th>
          </tr>
        </thead>
        <tbody>
          {devices.map((d) => (
            <tr key={d.id}>
              <td>
                <strong>{d.name}</strong>
                <div className="muted">{KIND_LABEL[d.kind] ?? d.kind}</div>
              </td>
              <td>
                <DeviceStateBadge state={d.state} />
                {d.note && <div className="muted">{d.note}</div>}
              </td>
              <td className="mono">{d.ip}</td>
              <td className="nowrap">{d.pingRttMs == null ? <span className="muted">yanıt yok</span> : fmtMs(d.pingRttMs)}</td>
              <td>
                {d.tcp.length === 0 ? (
                  <span className="muted">-</span>
                ) : (
                  <div className="chips">
                    {d.tcp.map((p) => (
                      <span key={p.port} className={`chip ${p.open ? 'open' : 'closed'}`}>
                        {p.port} {p.open ? 'açık' : 'kapalı'}
                      </span>
                    ))}
                  </div>
                )}
              </td>
              <td>
                <SnmpCell snmp={d.snmp} />
              </td>
              <td>
                <Interfaces snmp={d.snmp} />
              </td>
            </tr>
          ))}
        </tbody>
      </table>
    </div>
  )
}
