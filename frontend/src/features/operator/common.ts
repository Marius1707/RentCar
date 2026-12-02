import { useAuth } from '../../auth/AuthProvider'
import { useStaffPartner } from '../../auth/useStaffPartner'
import type { components } from '../../api/schema'

type S = components['schemas']
export type OperatorBookingRow = S['OperatorBookingListItemDto']
export type AuditEntryDto = S['AuditEntryDto']
export type ReturnPreviewDto = S['ReturnPreviewDto']
export type DashboardKpis = S['DashboardKpis']
export type PaymentDto = S['PaymentDto']
export type RefundDto = S['RefundDto']
export type VehicleDto = S['VehicleDto']
export type VehicleListItemDto = S['VehicleListItemDto']
export type VehicleStatus = S['VehicleStatus']
export type VehicleDocumentType = S['VehicleDocumentType']
export type ExpiringDocumentDto = S['ExpiringDocumentDto']
export type DamageCaseDto = S['DamageCaseDto']
export type InspectionDto = S['InspectionDto']
export type NewDamagesDto = S['NewDamagesDto']
export type VehicleComponent = S['VehicleComponent']
export type DamageType = S['DamageType']
export type ChecklistResult = S['ChecklistResult']
export type LocationDto = S['LocationDto']
export type LocationRequest = S['LocationRequest']
export type TariffDto = S['TariffDto']
export type UserDto = S['UserDto']

/** The operator's company: every operator page works on it (the backend proxies enforce it too). */
export function useOperatorPartner(): string | null {
  const { user } = useAuth()
  const { partnerId } = useStaffPartner() // an Admin: the company chosen in the header
  return user?.partnerId ?? partnerId
}

export const opKeys = {
  bookings: (filters: unknown) => ['op', 'bookings', filters] as const,
  bookingsAll: ['op', 'bookings'] as const,
  booking: (id: string) => ['op', 'booking', id] as const,
  audit: (id: string) => ['op', 'booking', id, 'audit'] as const,
  payments: (bookingId: string) => ['op', 'booking', bookingId, 'payments'] as const,
  contract: (bookingId: string) => ['op', 'booking', bookingId, 'contract'] as const,
  inspections: (bookingId: string) => ['op', 'booking', bookingId, 'inspections'] as const,
  cases: (bookingId: string) => ['op', 'booking', bookingId, 'cases'] as const,
  client: (id: string) => ['op', 'client', id] as const,
  clients: (filters: unknown) => ['op', 'clients', filters] as const,
  vehicles: (filters: unknown) => ['op', 'vehicles', filters] as const,
  vehicle: (id: string) => ['op', 'vehicle', id] as const,
  locations: (partnerId: string) => ['op', 'locations', partnerId] as const,
  pendingPayments: ['op', 'payments', 'pending'] as const,
  pendingRefunds: ['op', 'refunds', 'pending'] as const,
}

export const ZONE_COMPONENTS: Record<S['VehicleZone'], VehicleComponent[]> = {
  Front: ['FrontBumper', 'Hood', 'Windshield', 'Headlight', 'Grille', 'LicensePlate'],
  Rear: ['RearBumper', 'Trunk', 'RearWindow', 'Taillight', 'LicensePlate'],
  Left: ['FrontDoor', 'RearDoor', 'Mirror', 'FrontFender', 'RearFender', 'Window', 'Sill', 'FrontRim', 'RearRim', 'FrontTyre', 'RearTyre'],
  Right: ['FrontDoor', 'RearDoor', 'Mirror', 'FrontFender', 'RearFender', 'Window', 'Sill', 'FrontRim', 'RearRim', 'FrontTyre', 'RearTyre'],
  Roof: ['RoofPanel', 'Sunroof', 'RoofRails', 'Antenna'],
  Interior: ['DriverSeat', 'PassengerSeat', 'RearSeats', 'Dashboard', 'SteeringWheel', 'Carpet', 'Headliner', 'CargoArea'],
}

export const DAMAGE_TYPES: DamageType[] = ['Scratch', 'Dent', 'Crack', 'Missing']
export const VEHICLE_STATUSES: VehicleStatus[] = ['Available', 'Reserved', 'Rented', 'UnderInspection', 'InService', 'Damaged', 'Decommissioned']
export const DOCUMENT_TYPES: VehicleDocumentType[] = ['Rca', 'Casco', 'Itp', 'Vignette']

export const VEHICLE_STATUS_COLORS: Record<VehicleStatus, string> = {
  Available: 'green',
  Reserved: 'blue',
  Rented: 'teal',
  UnderInspection: 'yellow',
  InService: 'orange',
  Damaged: 'red',
  Decommissioned: 'gray',
}

/** Start of the local day `offset` days from today, as UTC ISO (for the "today / tomorrow" windows). */
export function localDayStartUtc(offset: number): string {
  const d = new Date()
  d.setHours(0, 0, 0, 0)
  d.setDate(d.getDate() + offset)
  return d.toISOString()
}

/**
 * A photo from the camera / gallery as a JPEG data URL, scaled down to `maxSide` px so it stays under the backend limit (2 MB).
 * PNG / JPEG files that are already small are sent as they are.
 */
export async function imageToDataUrl(file: File, maxSide = 1600, quality = 0.85): Promise<string> {
  const original = await new Promise<string>((resolve, reject) => {
    const reader = new FileReader()
    reader.onload = () => resolve(String(reader.result))
    reader.onerror = () => reject(reader.error)
    reader.readAsDataURL(file)
  })
  if (file.size < 600_000 || typeof createImageBitmap !== 'function') return original
  try {
    const bitmap = await createImageBitmap(file)
    const scale = Math.min(1, maxSide / Math.max(bitmap.width, bitmap.height))
    const canvas = document.createElement('canvas')
    canvas.width = Math.round(bitmap.width * scale)
    canvas.height = Math.round(bitmap.height * scale)
    canvas.getContext('2d')?.drawImage(bitmap, 0, 0, canvas.width, canvas.height)
    return canvas.toDataURL('image/jpeg', quality)
  } catch {
    return original
  }
}

/** Age in full years on a local date. */
export function ageOn(dateOfBirth: string, on = new Date()): number {
  const born = new Date(`${dateOfBirth}T12:00:00`)
  let age = on.getFullYear() - born.getFullYear()
  const beforeBirthday = on.getMonth() < born.getMonth() || (on.getMonth() === born.getMonth() && on.getDate() < born.getDate())
  if (beforeBirthday) age--
  return age
}
