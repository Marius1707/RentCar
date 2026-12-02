import { Image } from '@mantine/core'
import { useTranslation } from 'react-i18next'
import type { VehicleClass } from '../api/types'

const COLORS: Record<string, string> = {
  alb: '#e9ecef', white: '#e9ecef', negru: '#343a40', black: '#343a40', gri: '#868e96', grey: '#868e96', gray: '#868e96',
  argintiu: '#ced4da', silver: '#ced4da', albastru: '#1c7ed6', blue: '#1c7ed6', rosu: '#e03131', roșu: '#e03131', red: '#e03131',
  verde: '#2f9e44', green: '#2f9e44',
}

/** Body outline per class (side view), drawn so every car has a picture even without photos. */
const BODIES: Record<VehicleClass, string> = {
  Economy: 'M30 78 L46 56 Q54 46 70 46 L128 46 Q142 46 152 58 L170 78 L196 82 Q206 84 206 94 L206 102 L14 102 L14 92 Q14 80 30 78 Z',
  Compact: 'M24 78 L44 54 Q52 44 70 44 L134 44 Q148 44 158 56 L178 76 L202 80 Q212 82 212 94 L212 102 L10 102 L10 90 Q10 80 24 78 Z',
  Suv: 'M18 72 L36 44 Q42 34 58 34 L150 34 Q164 34 172 46 L190 70 L206 74 Q214 76 214 88 L214 102 L8 102 L8 84 Q8 74 18 72 Z',
  Premium: 'M20 80 L50 56 Q60 48 78 48 L138 48 Q154 48 166 60 L186 78 L210 82 Q218 84 218 94 L218 102 L8 102 L8 92 Q8 82 20 80 Z',
  Van: 'M14 66 L26 36 Q30 26 44 26 L176 26 Q190 26 196 40 L204 64 Q214 68 214 80 L214 102 L8 102 L8 76 Q8 68 14 66 Z',
}

export function VehicleImage({
  photos,
  vehicleClass,
  color,
  alt,
  height = 140,
}: {
  photos?: string[] | null
  vehicleClass: VehicleClass
  color?: string | null
  alt: string
  height?: number
}) {
  const { t } = useTranslation()
  if (photos && photos.length > 0) {
    return <Image src={photos[0]} alt={alt} h={height} fit="cover" radius="md" fallbackSrc={undefined} />
  }

  const paint = COLORS[(color ?? '').trim().toLowerCase()] ?? '#4dabf7'
  return (
    <svg
      role="img"
      aria-label={`${alt} — ${t('vehicle.orSimilar', { class: t(`vehicleClass.${vehicleClass}`) })}`}
      viewBox="0 0 224 124"
      width="100%"
      height={height}
      style={{ display: 'block', background: 'var(--mantine-color-default-hover)', borderRadius: 'var(--mantine-radius-md)' }}
    >
      <ellipse cx="112" cy="112" rx="100" ry="6" fill="rgba(0,0,0,.12)" />
      <path d={BODIES[vehicleClass]} fill={paint} stroke="rgba(0,0,0,.35)" strokeWidth="1.5" />
      <path d="M62 52 L74 50 L126 50 L144 62 L60 62 Z" fill="rgba(255,255,255,.55)" transform={vehicleClass === 'Van' ? 'translate(-20,-16) scale(1.2,1.3)' : vehicleClass === 'Suv' ? 'translate(-6,-12)' : undefined} />
      <circle cx="56" cy="102" r="14" fill="#212529" />
      <circle cx="56" cy="102" r="6" fill="#adb5bd" />
      <circle cx="168" cy="102" r="14" fill="#212529" />
      <circle cx="168" cy="102" r="6" fill="#adb5bd" />
    </svg>
  )
}
