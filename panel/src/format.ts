// Gösterim biçimleri: tr-TR, Europe/Istanbul
const TZ = 'Europe/Istanbul'

const nf0 = new Intl.NumberFormat('tr-TR', { maximumFractionDigits: 0 })
const nf1 = new Intl.NumberFormat('tr-TR', { maximumFractionDigits: 1 })

const dateTimeFmt = new Intl.DateTimeFormat('tr-TR', {
  timeZone: TZ,
  day: '2-digit',
  month: '2-digit',
  year: 'numeric',
  hour: '2-digit',
  minute: '2-digit',
  second: '2-digit',
  hour12: false,
})
const clockFmt = new Intl.DateTimeFormat('tr-TR', {
  timeZone: TZ,
  hour: '2-digit',
  minute: '2-digit',
  second: '2-digit',
  hour12: false,
})
const hourMinFmt = new Intl.DateTimeFormat('tr-TR', {
  timeZone: TZ,
  hour: '2-digit',
  minute: '2-digit',
  hour12: false,
})
const longDateFmt = new Intl.DateTimeFormat('tr-TR', {
  timeZone: TZ,
  day: 'numeric',
  month: 'long',
  year: 'numeric',
  weekday: 'long',
})

const DASH = '-'

export function fmtNum(v: number | null | undefined, digits = 1): string {
  if (v == null) return DASH
  return (digits === 0 ? nf0 : nf1).format(v)
}

export function fmtMs(v: number | null | undefined): string {
  if (v == null) return DASH
  return `${(v >= 100 ? nf0 : nf1).format(v)} ms`
}

export function fmtPct(v: number | null | undefined): string {
  if (v == null) return DASH
  return `%${nf1.format(v)}`
}

export function fmtBps(v: number | null | undefined): string {
  if (v == null) return DASH
  if (v >= 1e9) return `${nf1.format(v / 1e9)} Gb/sn`
  if (v >= 1e6) return `${nf1.format(v / 1e6)} Mb/sn`
  if (v >= 1e3) return `${nf1.format(v / 1e3)} kb/sn`
  return `${nf0.format(v)} b/sn`
}

export function fmtDateTime(iso: string | null): string {
  return iso ? dateTimeFmt.format(new Date(iso)) : DASH
}

export function fmtClock(ms: number): string {
  return clockFmt.format(new Date(ms))
}

export function fmtHourMin(ms: number): string {
  return hourMinFmt.format(new Date(ms))
}

export function fmtLongDate(ms: number): string {
  return longDateFmt.format(new Date(ms))
}

export function relTime(iso: string | null, now: number): string {
  if (!iso) return 'hiç görülmedi'
  const s = Math.max(0, Math.floor((now - Date.parse(iso)) / 1000))
  if (s < 60) return `${s} sn önce`
  if (s < 3600) return `${Math.floor(s / 60)} dk önce`
  if (s < 86400) return `${Math.floor(s / 3600)} sa önce`
  return `${Math.floor(s / 86400)} gün önce`
}

export function fmtDuration(ms: number): string {
  const s = Math.max(0, Math.floor(ms / 1000))
  if (s < 60) return `${s} sn`
  const m = Math.floor(s / 60)
  if (s < 3600) return s % 60 === 0 ? `${m} dk` : `${m} dk ${s % 60} sn`
  const h = Math.floor(m / 60)
  if (s < 86400) return m % 60 === 0 ? `${h} sa` : `${h} sa ${m % 60} dk`
  const d = Math.floor(h / 24)
  return h % 24 === 0 ? `${d} gün` : `${d} gün ${h % 24} sa`
}

export function fmtUptime(seconds: number | null | undefined): string {
  if (seconds == null) return DASH
  return fmtDuration(seconds * 1000)
}
