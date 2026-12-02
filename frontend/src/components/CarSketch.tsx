import type { KeyboardEvent } from 'react'
import { useTranslation } from 'react-i18next'
import type { DamageDto, VehicleZone } from '../api/types'

/** Top view of a car split into the inspection zones (spec §7). Each zone is coloured by its damages and can be selected. */
const SHAPES: Record<VehicleZone, { d: string; labelX: number; labelY: number }> = {
  Front: { d: 'M60 20 Q100 2 140 20 L150 70 L50 70 Z', labelX: 100, labelY: 48 },
  Left: { d: 'M40 72 L56 72 L56 248 L40 248 Q30 160 40 72 Z', labelX: 48, labelY: 160 },
  Right: { d: 'M144 72 L160 72 Q170 160 160 248 L144 248 Z', labelX: 152, labelY: 160 },
  Roof: { d: 'M60 92 L140 92 L140 220 L60 220 Z', labelX: 100, labelY: 124 },
  Interior: { d: 'M72 140 L128 140 L128 200 L72 200 Z', labelX: 100, labelY: 174 },
  Rear: { d: 'M50 250 L150 250 L144 292 Q100 306 56 292 Z', labelX: 100, labelY: 276 },
}

const ORDER: VehicleZone[] = ['Front', 'Left', 'Right', 'Roof', 'Interior', 'Rear']

function zoneColor(damages: DamageDto[]): string {
  if (damages.length === 0) return 'var(--mantine-color-gray-3)'
  const max = Math.max(...damages.map((d) => d.severity))
  if (max >= 4) return 'var(--mantine-color-red-5)'
  if (damages.some((d) => d.isNew)) return 'var(--mantine-color-orange-5)'
  return 'var(--mantine-color-yellow-4)'
}

export function CarSketch({
  damages,
  selected,
  onSelect,
}: {
  damages: DamageDto[]
  selected: VehicleZone | null
  onSelect(zone: VehicleZone | null): void
}) {
  const { t } = useTranslation()

  const handleKey = (zone: VehicleZone) => (event: KeyboardEvent<SVGGElement>) => {
    if (event.key === 'Enter' || event.key === ' ') {
      event.preventDefault()
      onSelect(selected === zone ? null : zone)
    }
  }

  return (
    <svg viewBox="0 0 200 310" width="100%" style={{ maxWidth: 260, display: 'block', margin: '0 auto' }} role="group" aria-label={t('inspection.sketch')}>
      {/* wheels */}
      {[
        [28, 86],
        [160, 86],
        [28, 206],
        [160, 206],
      ].map(([x, y]) => (
        <rect key={`${x}-${y}`} x={x} y={y} width="12" height="34" rx="4" fill="var(--mantine-color-dark-4)" />
      ))}
      {ORDER.map((zone) => {
        const zoneDamages = damages.filter((d) => d.zone === zone)
        const shape = SHAPES[zone]
        const isSelected = selected === zone
        return (
          <g
            key={zone}
            role="button"
            tabIndex={0}
            aria-pressed={isSelected}
            aria-label={`${t(`zone.${zone}`)}: ${zoneDamages.length}`}
            onClick={() => onSelect(isSelected ? null : zone)}
            onKeyDown={handleKey(zone)}
            style={{ cursor: 'pointer' }}
          >
            <path
              d={shape.d}
              fill={zoneColor(zoneDamages)}
              stroke={isSelected ? 'var(--mantine-color-blue-6)' : 'var(--mantine-color-dark-2)'}
              strokeWidth={isSelected ? 3 : 1.2}
              opacity={zone === 'Interior' ? 0.9 : 1}
            />
            {zone !== 'Left' && zone !== 'Right' && (
              <text x={shape.labelX} y={shape.labelY} textAnchor="middle" fontSize="10" fill="var(--mantine-color-dark-7)">
                {t(`zone.${zone}`)}
              </text>
            )}
            {zoneDamages.length > 0 && (
              <g>
                <circle cx={zone === 'Left' ? 48 : zone === 'Right' ? 152 : shape.labelX + 30} cy={zone === 'Left' || zone === 'Right' ? 130 : shape.labelY - 4} r="8" fill="var(--mantine-color-dark-6)" />
                <text
                  x={zone === 'Left' ? 48 : zone === 'Right' ? 152 : shape.labelX + 30}
                  y={(zone === 'Left' || zone === 'Right' ? 130 : shape.labelY - 4) + 3.5}
                  textAnchor="middle"
                  fontSize="10"
                  fill="white"
                >
                  {zoneDamages.length}
                </text>
              </g>
            )}
          </g>
        )
      })}
    </svg>
  )
}
