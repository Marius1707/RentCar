import { useQuery } from '@tanstack/react-query'
import { useApi } from '../../api/ApiProvider'
import { unwrap } from '../../api/http'
import type { components } from '../../api/schema'

type S = components['schemas']
export type PartnerDto = S['PartnerDto']
export type PartnerListItemDto = S['PartnerListItemDto']
export type UserDto = S['UserDto']
export type UserRole = S['UserRole']
export type OutboxStats = S['OutboxStats']
export type OutboxMessageDto = S['OutboxMessageDto']
export type JobStatusDto = S['JobStatusDto']
export type NotificationLogDto = S['NotificationLogDto']
export type AdminAuditEntryDto = S['AdminAuditEntryDto']
export type GlobalAuditEntryDto = S['GlobalAuditEntryDto']
export type PrivacyRequestDto = S['PrivacyRequestDto']
export type DashboardKpis = S['DashboardKpis']

export const admKeys = {
  partners: ['adm', 'partners'] as const,
  partner: (id: string) => ['adm', 'partner', id] as const,
  users: (filters: unknown) => ['adm', 'users', filters] as const,
  kpis: (partnerId: string | null) => ['adm', 'kpis', partnerId] as const,
  outbox: ['adm', 'outbox'] as const,
  outboxMessages: (module: string, dead: boolean) => ['adm', 'outbox', module, dead] as const,
  jobs: ['adm', 'jobs'] as const,
  health: ['adm', 'health'] as const,
  notifications: (filters: unknown) => ['adm', 'notifications', filters] as const,
  audit: (kind: string, filters: unknown) => ['adm', 'audit', kind, filters] as const,
  privacy: (filters: unknown) => ['adm', 'privacy', filters] as const,
  consents: ['adm', 'consents'] as const,
  settings: ['adm', 'settings'] as const,
}

/** Every company (Admin): for the company selector, the filters and the comparisons. */
export function usePartners() {
  const api = useApi()
  return useQuery({
    queryKey: admKeys.partners,
    queryFn: () => unwrap(api.client.GET('/api/partners', { params: { query: { PageSize: 100 } } })),
    staleTime: 60_000,
  })
}

export const STAFF_ROLES: UserRole[] = ['Operator', 'Mechanic', 'Admin']
export const ALL_ROLES: UserRole[] = ['Client', 'Operator', 'Mechanic', 'Admin']

/** /health as JSON (anonymous endpoint, read through the proxy). */
export interface HealthReport {
  status: 'Healthy' | 'Degraded' | 'Unhealthy'
  durationMs: number
  checks: Record<string, { status: string; description: string | null; data: Record<string, unknown> | null; error: string | null }>
}
