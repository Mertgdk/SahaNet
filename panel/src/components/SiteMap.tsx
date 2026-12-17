import 'leaflet/dist/leaflet.css'
import { CircleMarker, MapContainer, Popup, TileLayer, Tooltip } from 'react-leaflet'
import { HEALTH_COLOR } from '../labels'
import type { SiteHealth, SiteSummary } from '../types'
import { HealthBadge, LinkBadge } from './badges'

type Located = SiteSummary & { lat: number; lon: number }

const hasLocation = (s: SiteSummary): s is Located => s.lat != null && s.lon != null

function markerStyle(health: SiteHealth) {
  const color = HEALTH_COLOR[health]
  return {
    color,
    fillColor: health === 'Silent' ? '#7f1d1d' : color,
    fillOpacity: 0.85,
    weight: 3,
    dashArray: health === 'Silent' ? '4 4' : undefined,
  }
}

export function SiteMap({ sites }: { sites: SiteSummary[] }) {
  // Komşu etiketler üst üste binmesin diye doğudan batıya sıralanıp sırayla üste/alta konur
  const located = sites.filter(hasLocation).sort((a, b) => a.lon - b.lon)
  return (
    <MapContainer center={[39, 35]} zoom={6} scrollWheelZoom={false} className="map">
      <TileLayer
        attribution='&copy; <a href="https://www.openstreetmap.org/copyright">OpenStreetMap</a> katkıda bulunanlar'
        url="https://tile.openstreetmap.org/{z}/{x}/{y}.png"
        maxZoom={19}
      />
      {located.map((s, idx) => (
        <CircleMarker key={s.id} center={[s.lat, s.lon]} radius={12} pathOptions={markerStyle(s.health)}>
          <Tooltip permanent direction={idx % 2 === 0 ? "top" : "bottom"} offset={[0, idx % 2 === 0 ? -10 : 10]} className="map-label">
            {s.name}
          </Tooltip>
          <Popup>
            <div className="map-popup">
              <strong>{s.name}</strong>
              <div className="row">
                <HealthBadge health={s.health} />
                <LinkBadge type={s.linkType} />
              </div>
              <div>{s.headline}</div>
              <a href={`#/saha/${encodeURIComponent(s.id)}`}>Saha ayrıntısı</a>
            </div>
          </Popup>
        </CircleMarker>
      ))}
    </MapContainer>
  )
}
