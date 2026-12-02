import { useMemo } from 'react'
import { useQuery } from '@tanstack/react-query'
import { useApi } from '../../api/ApiProvider'
import { unwrap } from '../../api/http'
import type { components } from '../../api/schema'
import { useAuth } from '../../auth/AuthProvider'
import { useStaffPartner } from '../../auth/useStaffPartner'

type S = components['schemas']
export type WorkOrderDto = S['WorkOrderDto']
export type WorkOrderStep = S['WorkOrderStep']
export type WorkOrderKind = S['WorkOrderKind']
export type WorkOrderStatus = S['WorkOrderStatus']
export type AgendaItem = S['InspectionAgendaItemDto']
export type VehicleDueDto = S['VehicleDueDto']
export type ServiceDue = S['ServiceDue']
export type DueStatus = S['DueStatus']
export type WorkshopDto = S['WorkshopDto']
export type PlanDto = S['PlanDto']
export type InspectionKind = S['InspectionKind']

/** The steps of the work order template method, in order (backend WorkOrderProcess.ExecuteAsync). */
export const WORK_ORDER_STEPS: WorkOrderStep[] = ['Open', 'ScheduleWorkshop', 'Diagnose', 'ReserveParts', 'PerformWork', 'QualityCheck', 'Close']

export type StepView = 'done' | 'skipped' | 'current' | 'pending'

/** How each step is shown: from the steps the server recorded and its current step (a failed quality check removes PerformWork). */
export function stepViews(order: Pick<WorkOrderDto, 'steps' | 'currentStep' | 'status'>): { step: WorkOrderStep; view: StepView; at?: string; note?: string | null }[] {
  const finished = order.status === 'Closed' || order.status === 'Cancelled'
  return WORK_ORDER_STEPS.map((step) => {
    const entry = order.steps.find((s) => s.step === step)
    if (entry) return { step, view: entry.state === 'Skipped' ? 'skipped' : 'done', at: entry.at, note: entry.note }
    if (!finished && step === order.currentStep) return { step, view: 'current' }
    return { step, view: 'pending' }
  })
}

export const isOpenOrder = (o: Pick<WorkOrderDto, 'status'>) => o.status === 'Open' || o.status === 'InProgress'

export const DUE_COLORS: Record<DueStatus, string> = { Ok: 'teal', DueSoon: 'yellow', Overdue: 'red' }

export const KIND_COLORS: Record<InspectionKind, string> = { Pickup: 'blue', Return: 'grape', Maintenance: 'orange' }

export const mechKeys = {
  agenda: (date: string) => ['mech', 'agenda', date] as const,
  inspections: (filters: unknown) => ['mech', 'inspections', filters] as const,
  inspection: (id: string) => ['mech', 'inspection', id] as const,
  cases: (status: string) => ['mech', 'cases', status] as const,
  case: (id: string) => ['mech', 'case', id] as const,
  orders: (filters: unknown) => ['mech', 'orders', filters] as const,
  order: (id: string) => ['mech', 'order', id] as const,
  dues: ['mech', 'dues'] as const,
  workshops: ['mech', 'workshops'] as const,
  plans: ['mech', 'plans'] as const,
  fleet: ['mech', 'fleet'] as const,
  costs: (vehicleId: string) => ['mech', 'costs', vehicleId] as const,
}

/** The signed-in staff member (the mechanic's own id filters "my" work orders and inspections). */
export function useMe() {
  const { user } = useAuth()
  const scope = useStaffPartner()
  return { userId: user?.id ?? null, partnerId: user?.partnerId ?? scope.partnerId, role: user?.role ?? null, name: user?.firstName ?? '' }
}

export interface VehicleLabel {
  id: string
  registrationNumber: string
  name: string
  status: S['VehicleStatus']
}

/** The company's vehicles (plate + model) for the lists that only carry a vehicle id. */
export function useFleetIndex() {
  const api = useApi()
  const query = useQuery({
    queryKey: mechKeys.fleet,
    queryFn: () => unwrap(api.client.GET('/api/fleet/vehicles', { params: { query: { PageSize: 100 } } })),
    staleTime: 60_000,
  })
  const index = useMemo(() => {
    const map = new Map<string, VehicleLabel>()
    for (const v of query.data?.items ?? []) map.set(v.id, { id: v.id, registrationNumber: v.registrationNumber, name: `${v.make} ${v.model}`, status: v.status })
    return map
  }, [query.data])
  return { ...query, index, list: [...index.values()].sort((a, b) => a.registrationNumber.localeCompare(b.registrationNumber)) }
}

/** The local day as YYYY-MM-DD (the agenda's date parameter). */
export function localIsoDate(date = new Date()): string {
  const pad = (n: number) => String(n).padStart(2, '0')
  return `${date.getFullYear()}-${pad(date.getMonth() + 1)}-${pad(date.getDate())}`
}
