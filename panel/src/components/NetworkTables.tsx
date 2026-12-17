import { fmtDateTime, fmtMs, fmtPct } from '../format'
import type { SiteDetail, Traceroute } from '../types'

function Reach({ ok }: { ok: boolean }) {
  return (
    <span className={`badge ${ok ? 'reach-ok' : 'reach-bad'}`}>
      <span className="dot" aria-hidden="true" />
      {ok ? 'Erişilebilir' : 'Erişilemiyor'}
    </span>
  )
}

export function WanDnsTables({ detail }: { detail: SiteDetail }) {
  const gw = detail.lanGateway
  return (
    <>
      <h3>Yerel ağ geçidi ve WAN hedefleri</h3>
      {gw == null && detail.wanTargets.length === 0 ? (
        <p className="empty">Güncel ölçüm yok.</p>
      ) : (
        <div className="table-wrap">
          <table className="table compact">
            <thead>
              <tr>
                <th>Hedef</th>
                <th>Durum</th>
                <th>Gecikme</th>
                <th>Kayıp</th>
                <th>Jitter</th>
              </tr>
            </thead>
            <tbody>
              {gw && (
                <tr>
                  <td>
                    <span className="mono">{gw.target}</span>
                    <div className="muted">Yerel ağ geçidi</div>
                  </td>
                  <td><Reach ok={gw.reachable} /></td>
                  <td>{fmtMs(gw.rttMs)}</td>
                  <td>-</td>
                  <td>-</td>
                </tr>
              )}
              {detail.wanTargets.map((w) => (
                <tr key={w.target}>
                  <td className="mono">{w.target}</td>
                  <td><Reach ok={w.reachable} /></td>
                  <td>{fmtMs(w.rttMs)}</td>
                  <td>{fmtPct(w.lossPct)}</td>
                  <td>{fmtMs(w.jitterMs)}</td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      )}

      <h3>DNS çözümleme</h3>
      {detail.dns.length === 0 ? (
        <p className="empty">Güncel ölçüm yok.</p>
      ) : (
        <div className="table-wrap">
          <table className="table compact">
            <thead>
              <tr>
                <th>Ad</th>
                <th>Durum</th>
                <th>Süre</th>
                <th>Hata</th>
              </tr>
            </thead>
            <tbody>
              {detail.dns.map((q) => (
                <tr key={q.name}>
                  <td className="mono">{q.name}</td>
                  <td>
                    <span className={`badge ${q.ok ? 'reach-ok' : 'reach-bad'}`}>
                      <span className="dot" aria-hidden="true" />
                      {q.ok ? 'Çözüldü' : 'Çözülemedi'}
                    </span>
                  </td>
                  <td>{fmtMs(q.durationMs)}</td>
                  <td>{q.error ?? '-'}</td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      )}
    </>
  )
}

export function TracerouteTable({ trace }: { trace: Traceroute | null }) {
  if (!trace) return <p className="empty">Henüz traceroute yapılmadı.</p>
  return (
    <>
      <p className="muted trace-head">
        Hedef <span className="mono">{trace.target}</span> - {fmtDateTime(trace.at)} -{' '}
        <strong className={trace.reached ? 'ok-text' : 'bad-text'}>
          {trace.reached ? 'Hedefe ulaşıldı' : 'Hedefe ulaşılamadı'}
        </strong>
      </p>
      <div className="table-wrap">
        <table className="table compact">
          <thead>
            <tr>
              <th>Atlama</th>
              <th>Adres</th>
              <th>Gecikme</th>
            </tr>
          </thead>
          <tbody>
            {trace.hops.map((h) => (
              <tr key={h.ttl}>
                <td>{h.ttl}</td>
                <td className="mono">{h.address ?? <span className="muted">* (yanıt yok)</span>}</td>
                <td>{fmtMs(h.rttMs)}</td>
              </tr>
            ))}
          </tbody>
        </table>
      </div>
    </>
  )
}
