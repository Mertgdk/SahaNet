import { DEVICE_STATE_LABEL, KIND_LABEL, LINK_LABEL } from '../labels'
import type { DeviceState, SiteDetail } from '../types'

const NODE_W = 176
const NODE_H = 66
const COL_GAP = 84
const ROW_GAP = 24
const PAD = 16
const TAG_SPACE = 14 // kök neden etiketi için üstte boşluk

interface TNode {
  id: string
  kind: 'center' | 'device' | 'agent'
  title: string
  line2: string
  line3: string
  state: DeviceState
  rootCause: boolean
  note: string | null
  children: TNode[]
  x: number
  y: number
}

const clip = (s: string, max: number) => (s.length > max ? `${s.slice(0, max - 3)}...` : s)

// Merkez -> router -> switch -> cihazlar ağacını ve ajan düğümünü kurar
function buildTree(d: SiteDetail): TNode {
  const rootCauseIds = new Set(
    d.findings.filter((f) => f.severity !== 'Info' && f.targetId).map((f) => f.targetId as string),
  )
  const nodes = new Map<string, TNode>(
    d.devices.map((v) => [
      v.id,
      {
        id: v.id,
        kind: 'device',
        title: v.name,
        line2: `${KIND_LABEL[v.kind] ?? v.kind} - ${DEVICE_STATE_LABEL[v.state]}`,
        line3: v.ip,
        state: v.state,
        rootCause: rootCauseIds.has(v.id),
        note: v.note,
        children: [],
        x: 0,
        y: 0,
      },
    ]),
  )

  const center: TNode = {
    id: 'center',
    kind: 'center',
    title: 'Merkez',
    line2: 'SahaNet sunucusu',
    line3: `WAN hattı: ${LINK_LABEL[d.linkType]}`,
    state: 'Up',
    rootCause: false,
    note: null,
    children: [],
    x: 0,
    y: 0,
  }

  for (const v of d.devices) {
    const node = nodes.get(v.id) as TNode
    const parent = v.parentId ? nodes.get(v.parentId) : undefined
    ;(parent ?? center).children.push(node)
  }

  // Ajan LAN'da, router'ın yanında durur; saha sessizse durumu bilinmez
  const silent = d.health === 'Silent' || d.health === 'Unknown'
  const agent: TNode = {
    id: 'agent',
    kind: 'agent',
    title: 'SahaNet ajanı',
    line2: `Ajan - ${DEVICE_STATE_LABEL[silent ? 'Unknown' : 'Up']}`,
    line3: d.agentOs ?? '',
    state: silent ? 'Unknown' : 'Up',
    rootCause: false,
    note: silent ? 'Ajandan veri gelmiyor' : null,
    children: [],
    x: 0,
    y: 0,
  }
  ;(center.children[0] ?? center).children.push(agent)
  return center
}

// Yapraklar alt alta dizilir, üst düğümler çocuklarının ortasına oturur
function layout(root: TNode): { all: TNode[]; width: number; height: number } {
  const all: TNode[] = []
  let row = 0
  let maxCol = 0
  const place = (n: TNode, col: number) => {
    all.push(n)
    maxCol = Math.max(maxCol, col)
    n.x = PAD + col * (NODE_W + COL_GAP)
    if (n.children.length === 0) {
      n.y = PAD + TAG_SPACE + row * (NODE_H + ROW_GAP)
      row++
      return
    }
    n.children.forEach((c) => place(c, col + 1))
    n.y = (n.children[0].y + n.children[n.children.length - 1].y) / 2
  }
  place(root, 0)
  return {
    all,
    width: PAD * 2 + (maxCol + 1) * NODE_W + maxCol * COL_GAP,
    height: PAD * 2 + TAG_SPACE + row * NODE_H + (row - 1) * ROW_GAP,
  }
}

type WanStatus = 'down' | 'degraded' | 'unknown' | 'up'

function wanStatus(d: SiteDetail): WanStatus {
  const codes = new Set(d.findings.map((f) => f.code))
  if (d.health === 'Silent' || codes.has('WanDown')) return 'down'
  if (codes.has('WanDegraded')) return 'degraded'
  if (d.health === 'Unknown') return 'unknown'
  return 'up'
}

const WAN_TEXT: Record<WanStatus, string> = {
  down: 'Kopuk',
  degraded: 'Kalitesiz',
  unknown: 'Bilinmiyor',
  up: 'Sağlam',
}

function linkClass(parent: TNode, child: TNode, wan: WanStatus): string {
  if (parent.kind === 'center') return `link link-${wan}`
  if (child.kind === 'agent') return `link link-lan link-${child.state.toLowerCase()}`
  return `link link-${child.state.toLowerCase()}`
}

function linkPath(p: TNode, c: TNode): string {
  const x1 = p.x + NODE_W
  const y1 = p.y + NODE_H / 2
  const x2 = c.x
  const y2 = c.y + NODE_H / 2
  const mx = (x1 + x2) / 2
  return `M${x1},${y1} C${mx},${y1} ${mx},${y2} ${x2},${y2}`
}

function Node({ n }: { n: TNode }) {
  const cls = `tnode ${n.kind} state-${n.state.toLowerCase()}${n.rootCause ? ' root' : ''}`
  return (
    <g className={cls} transform={`translate(${n.x},${n.y})`}>
      <title>{[n.title, n.line2, n.line3, n.note].filter(Boolean).join('\n')}</title>
      <rect width={NODE_W} height={NODE_H} rx={9} />
      <text className="t-title" x={12} y={23}>
        {clip(n.title, 22)}
      </text>
      <text className="t-sub" x={12} y={41}>
        {clip(n.line2, 26)}
      </text>
      <text className="t-ip" x={12} y={57}>
        {clip(n.line3, 22)}
      </text>
      {n.rootCause && (
        <g className="root-tag" transform={`translate(${NODE_W - 84},-10)`}>
          <rect width={80} height={18} rx={9} />
          <text x={40} y={13} textAnchor="middle">
            KÖK NEDEN
          </text>
        </g>
      )}
    </g>
  )
}

export function Topology({ detail }: { detail: SiteDetail }) {
  const root = buildTree(detail)
  const { all, width, height } = layout(root)
  const wan = wanStatus(detail)
  const edges = all.flatMap((p) => p.children.map((c) => ({ p, c })))

  return (
    <div className="topology">
      <div className="topology-scroll">
        <svg
          viewBox={`0 0 ${width} ${height}`}
          style={{ minWidth: width }}
          role="img"
          aria-label="Saha ağ topolojisi"
        >
          <defs>
            <pattern id="hatch" width="8" height="8" patternUnits="userSpaceOnUse" patternTransform="rotate(45)">
              <line x1="0" y1="0" x2="0" y2="8" className="hatch-line" />
            </pattern>
          </defs>
          {edges.map(({ p, c }) => (
            <path key={`${p.id}-${c.id}`} className={linkClass(p, c, wan)} d={linkPath(p, c)} />
          ))}
          {edges
            .filter(({ p }) => p.kind === 'center')
            .map(({ p, c }) => {
              const x = (p.x + NODE_W + c.x) / 2
              const y = (p.y + c.y) / 2 + NODE_H / 2
              return (
                <g key={`wan-${c.id}`} className={`wan-label wan-${wan}`}>
                  <text x={x} y={y - 8} textAnchor="middle">
                    WAN ({LINK_LABEL[detail.linkType]})
                  </text>
                  <text x={x} y={y + 16} textAnchor="middle">
                    {WAN_TEXT[wan]}
                  </text>
                </g>
              )
            })}
          {all.map((n) => (
            <Node key={n.id} n={n} />
          ))}
        </svg>
      </div>
      <ul className="legend" aria-label="Topoloji göstergesi">
        <li><span className="sw sw-up" />Çalışıyor</li>
        <li><span className="sw sw-down" />Arızalı (kök neden)</li>
        <li><span className="sw sw-affected" />Etkilenen (üst cihaz ya da port yüzünden erişilemiyor)</li>
        <li><span className="sw sw-degraded" />Kalitesiz</li>
        <li><span className="sw sw-unknown" />Bilinmiyor</li>
        <li><span className="sw-line sw-line-down" />WAN kopuk</li>
        <li><span className="sw-line sw-line-degraded" />WAN kalitesiz</li>
      </ul>
    </div>
  )
}
