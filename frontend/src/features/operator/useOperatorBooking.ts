import { useQuery, useQueryClient } from '@tanstack/react-query'
import { useApi } from '../../api/ApiProvider'
import { isApiError } from '../../api/errors'
import { unwrap } from '../../api/http'
import { opKeys } from './common'

/** The booking and everything around it that the operator screens show (each part loads and fails on its own). */
export function useOperatorBooking(id: string | undefined) {
  const api = useApi()
  const queryClient = useQueryClient()
  const enabled = !!id

  const booking = useQuery({
    queryKey: opKeys.booking(id ?? ''),
    queryFn: () => unwrap(api.client.GET('/api/booking/operator/bookings/{bookingId}', { params: { path: { bookingId: id! } } })),
    enabled,
  })
  const b = booking.data

  const customer = useQuery({
    queryKey: opKeys.client(b?.customerId ?? ''),
    queryFn: () => unwrap(api.client.GET('/api/identity/clients/{clientId}', { params: { path: { clientId: b!.customerId } } })),
    enabled: !!b,
  })
  const vehicle = useQuery({
    queryKey: opKeys.vehicle(b?.vehicleId ?? ''),
    queryFn: () => unwrap(api.client.GET('/api/fleet/vehicles/{id}', { params: { path: { id: b!.vehicleId } } })),
    enabled: !!b,
  })
  const payments = useQuery({
    queryKey: opKeys.payments(id ?? ''),
    queryFn: () => unwrap(api.client.GET('/api/payments/bookings/{bookingId}', { params: { path: { bookingId: id! } } })),
    enabled,
  })
  const contract = useQuery({
    queryKey: opKeys.contract(id ?? ''),
    queryFn: () => unwrap(api.client.GET('/api/contracts/bookings/{bookingId}', { params: { path: { bookingId: id! } } })),
    enabled: !!b && ['Confirmed', 'Active', 'Completed'].includes(b.status),
    retry: (count, error) => !(isApiError(error) && error.status === 404) && count < 2,
    // generated asynchronously after the confirmation (outbox): poll while it is missing
    refetchInterval: (q) => (isApiError(q.state.error) && q.state.error.status === 404 ? 3000 : false),
  })
  const inspections = useQuery({
    queryKey: opKeys.inspections(id ?? ''),
    queryFn: () => unwrap(api.client.GET('/api/inspections', { params: { query: { bookingId: id! } } })),
    enabled: !!b && ['Confirmed', 'Active', 'Completed'].includes(b.status),
  })
  const cases = useQuery({
    queryKey: opKeys.cases(id ?? ''),
    queryFn: () => unwrap(api.client.GET('/api/inspections/damage-cases', { params: { query: { bookingId: id! } } })),
    enabled: !!b && ['Active', 'Completed'].includes(b.status),
  })

  /** After an action: everything about this booking (and the lists) is stale. */
  const refresh = () => {
    void queryClient.invalidateQueries({ queryKey: ['op', 'booking', id] })
    void queryClient.invalidateQueries({ queryKey: opKeys.bookingsAll })
  }

  return { booking, customer, vehicle, payments, contract, inspections, cases, refresh }
}
