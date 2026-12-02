import { useQuery } from '@tanstack/react-query'
import { useApi } from '../../api/ApiProvider'
import { unwrap } from '../../api/http'

export const bookingKeys = {
  all: ['bookings'] as const,
  list: ['bookings', 'list'] as const,
  detail: (id: string) => ['bookings', 'detail', id] as const,
  payments: (id: string) => ['bookings', 'payments', id] as const,
  contract: (id: string) => ['bookings', 'contract', id] as const,
  inspections: (id: string) => ['bookings', 'inspections', id] as const,
  cancellation: (id: string) => ['bookings', 'cancellation', id] as const,
}

export function useMyBookings() {
  const api = useApi()
  return useQuery({ queryKey: bookingKeys.list, queryFn: () => unwrap(api.client.GET('/api/booking/my-bookings')) })
}

export function useMyBooking(id: string | undefined, options?: { refetchInterval?: number | false }) {
  const api = useApi()
  return useQuery({
    queryKey: bookingKeys.detail(id ?? ''),
    queryFn: () => unwrap(api.client.GET('/api/booking/my-bookings/{bookingId}', { params: { path: { bookingId: id! } } })),
    enabled: !!id,
    refetchInterval: options?.refetchInterval,
  })
}

/** Luhn check of a card number (digits only). */
export function isValidCardNumber(digits: string): boolean {
  if (!/^\d{13,19}$/.test(digits)) return false
  let sum = 0
  for (let i = 0; i < digits.length; i++) {
    let d = Number(digits[digits.length - 1 - i])
    if (i % 2 === 1) {
      d *= 2
      if (d > 9) d -= 9
    }
    sum += d
  }
  return sum % 10 === 0
}
