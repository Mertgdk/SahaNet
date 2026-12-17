import { useMemo } from 'react'
import {
  Bar,
  CartesianGrid,
  ComposedChart,
  Line,
  ReferenceArea,
  ResponsiveContainer,
  Tooltip,
  XAxis,
  YAxis,
} from 'recharts'
import { fmtClock, fmtHourMin, fmtMs, fmtPct } from '../format'
import type { IncidentView, MetricPoint } from '../types'

const MINUTES = 60
const TICK_MS = 10 * 60_000

const COLOR = {
  wan: '#4cc2ff',
  lan: '#2dd4bf',
  loss: '#f5a623',
  late: '#d946ef',
  critical: '#ef4444',
  warning: '#f5a623',
  grid: '#243447',
  axis: '#8aa0b4',
}

const LATE_TEXT = 'Kesinti sırasında biriktirilip sonradan gönderildi'

interface Row {
  t: number
  wan: number | null
  lan: number | null
  loss: number | null
  lateWan: number | null
  lateLan: number | null
}

function toRows(points: MetricPoint[]): Row[] {
  return points.map((p) => ({
    t: Date.parse(p.t),
    wan: p.wanRttMs,
    lan: p.lanRttMs,
    loss: p.wanLossPct,
    // Gecikmeli noktalar ayrı bir seride, ayrı renkte noktalanır
    lateWan: p.late ? p.wanRttMs : null,
    lateLan: p.late ? p.lanRttMs : null,
  }))
}

function ticksFor(start: number, end: number): number[] {
  const out: number[] = []
  for (let t = Math.ceil(start / TICK_MS) * TICK_MS; t <= end; t += TICK_MS) out.push(t)
  return out
}

function Legend({ hasCritical, hasWarning, hasLate }: { hasCritical: boolean; hasWarning: boolean; hasLate: boolean }) {
  return (
    <ul className="chart-legend" aria-label="Grafik göstergesi">
      <li><span className="lg-line" style={{ background: COLOR.wan }} />WAN gecikmesi (ms)</li>
      <li><span className="lg-line" style={{ background: COLOR.lan }} />LAN gecikmesi (ms)</li>
      <li><span className="lg-bar" style={{ background: COLOR.loss }} />WAN paket kaybı (%, sağ eksen)</li>
      {hasLate && <li><span className="lg-dot" style={{ background: COLOR.late }} />{LATE_TEXT}</li>}
      {hasCritical && <li><span className="lg-area crit" />Kritik olay aralığı</li>}
      {hasWarning && <li><span className="lg-area warn" />Uyarı olay aralığı</li>}
    </ul>
  )
}

interface Props {
  points: MetricPoint[]
  at: number // pencerenin sağ ucu (ölçümlerin alındığı an)
  incidents: IncidentView[]
}

export function MetricsChart({ points, at, incidents }: Props) {
  const rows = useMemo(() => toRows(points), [points])
  const end = at
  const start = end - MINUTES * 60_000

  // Bilgi düzeyindeki olaylar (ör. tanımsız cihaz) bağlantı kalitesini etkilemez; gölgelenmez
  const areas = incidents
    .filter((i) => i.severity !== 'Info')
    .map((i) => ({
      id: i.id,
      color: i.severity === 'Critical' ? COLOR.critical : COLOR.warning,
      critical: i.severity === 'Critical',
      x1: Math.max(start, Date.parse(i.openedAt)),
      x2: Math.min(end, i.resolvedAt ? Date.parse(i.resolvedAt) : end),
    }))
    .filter((a) => a.x2 > a.x1)

  if (rows.length === 0) return <p className="empty">Bu aralıkta ölçüm yok.</p>

  return (
    <>
      <div className="chart-box">
        <ResponsiveContainer width="100%" height={300}>
          <ComposedChart data={rows} margin={{ top: 8, right: 4, bottom: 0, left: 0 }}>
            <CartesianGrid stroke={COLOR.grid} strokeDasharray="3 3" />
            <XAxis
              dataKey="t"
              type="number"
              domain={[start, end]}
              ticks={ticksFor(start, end)}
              tickFormatter={fmtHourMin}
              stroke={COLOR.axis}
              tick={{ fill: COLOR.axis, fontSize: 12 }}
              allowDataOverflow
            />
            <YAxis
              yAxisId="rtt"
              stroke={COLOR.axis}
              tick={{ fill: COLOR.axis, fontSize: 12 }}
              width={66}
              unit=" ms"
              domain={[0, 'auto']}
            />
            <YAxis
              yAxisId="loss"
              orientation="right"
              stroke={COLOR.axis}
              tick={{ fill: COLOR.axis, fontSize: 12 }}
              width={44}
              unit="%"
              domain={[0, 100]}
            />
            <Tooltip
              labelFormatter={(t) => fmtClock(Number(t))}
              formatter={(v, name) => {
                const n = typeof v === 'number' ? v : null
                return name === 'WAN paket kaybı' ? fmtPct(n) : fmtMs(n)
              }}
              contentStyle={{ background: '#0f1822', border: '1px solid #243447', borderRadius: 6 }}
              labelStyle={{ color: '#e6edf3' }}
              itemStyle={{ color: '#e6edf3' }}
              isAnimationActive={false}
            />
            {areas.map((a) => (
              <ReferenceArea
                key={a.id}
                yAxisId="rtt"
                x1={a.x1}
                x2={a.x2}
                fill={a.color}
                fillOpacity={0.14}
                stroke={a.color}
                strokeOpacity={0.45}
              />
            ))}
            <Bar
              yAxisId="loss"
              dataKey="loss"
              name="WAN paket kaybı"
              fill={COLOR.loss}
              fillOpacity={0.5}
              barSize={2}
              isAnimationActive={false}
            />
            <Line
              yAxisId="rtt"
              dataKey="wan"
              name="WAN gecikmesi"
              stroke={COLOR.wan}
              strokeWidth={2}
              dot={false}
              connectNulls={false}
              isAnimationActive={false}
            />
            <Line
              yAxisId="rtt"
              dataKey="lan"
              name="LAN gecikmesi"
              stroke={COLOR.lan}
              strokeWidth={2}
              dot={false}
              connectNulls={false}
              isAnimationActive={false}
            />
            <Line
              yAxisId="rtt"
              dataKey="lateWan"
              name={LATE_TEXT}
              stroke="none"
              dot={{ r: 3.5, fill: COLOR.late, stroke: COLOR.late }}
              activeDot={false}
              tooltipType="none"
              isAnimationActive={false}
            />
            <Line
              yAxisId="rtt"
              dataKey="lateLan"
              name={LATE_TEXT}
              stroke="none"
              dot={{ r: 3.5, fill: COLOR.late, stroke: COLOR.late }}
              activeDot={false}
              tooltipType="none"
              isAnimationActive={false}
            />
          </ComposedChart>
        </ResponsiveContainer>
      </div>
      <Legend
        hasCritical={areas.some((a) => a.critical)}
        hasWarning={areas.some((a) => !a.critical)}
        hasLate={rows.some((r) => r.lateWan != null || r.lateLan != null)}
      />
    </>
  )
}
