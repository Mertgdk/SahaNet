import { fmtDuration, relTime } from '../format'
import { useNow } from '../hooks'

// "12 sn önce" gibi; her saniye yalnız bu küçük bileşen yenilenir
export function RelTime({ iso }: { iso: string | null }) {
  const now = useNow()
  return <>{relTime(iso, now)}</>
}

// Açık bir olayın o ana kadar geçen süresi
export function Elapsed({ from }: { from: string }) {
  const now = useNow()
  return <>{fmtDuration(now - Date.parse(from))}</>
}
