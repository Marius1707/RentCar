import { useQuery } from '@tanstack/react-query'
import { useApi } from '../../api/ApiProvider'
import { unwrap } from '../../api/http'
import type { PublicLocationDto } from '../../api/types'

export const catalogKeys = {
  locations: ['catalog', 'locations'] as const,
  vehicle: (id: string) => ['catalog', 'vehicle', id] as const,
  extras: (partnerId: string) => ['catalog', 'extras', partnerId] as const,
}

/** Public locations of active companies (rarely changes: cached 10 minutes). */
export function useLocations() {
  const api = useApi()
  return useQuery({
    queryKey: catalogKeys.locations,
    queryFn: () => unwrap(api.client.GET('/api/catalog/locations')),
    staleTime: 10 * 60_000,
  })
}

export function useVehicle(id: string | undefined) {
  const api = useApi()
  return useQuery({
    queryKey: catalogKeys.vehicle(id ?? ''),
    queryFn: () => unwrap(api.client.GET('/api/catalog/vehicles/{id}', { params: { path: { id: id! } } })),
    enabled: !!id,
    staleTime: 5 * 60_000,
  })
}

export function useExtras(partnerId: string | undefined) {
  const api = useApi()
  return useQuery({
    queryKey: catalogKeys.extras(partnerId ?? ''),
    queryFn: () => unwrap(api.client.GET('/api/catalog/partners/{partnerId}/extras', { params: { path: { partnerId: partnerId! } } })),
    enabled: !!partnerId,
    staleTime: 5 * 60_000,
  })
}

export function locationLabel(location: PublicLocationDto | undefined): string {
  return location ? `${location.partnerName} · ${location.name}, ${location.city}` : '—'
}

/** "city:<name>" searches every branch of the city, "loc:<id>" one branch. */
export function locationsForSelection(selection: string | null, locations: PublicLocationDto[], partnerId: string | null): PublicLocationDto[] {
  if (!selection) return []
  const matching = selection.startsWith('city:')
    ? locations.filter((l) => l.city === selection.slice(5))
    : locations.filter((l) => l.id === selection.slice(4))
  return partnerId ? matching.filter((l) => l.partnerId === partnerId) : matching
}
