import { Badge } from '@mantine/core'
import { useTranslation } from 'react-i18next'
import type { BookingStatus, RentalContractStatus } from '../api/types'

const BOOKING_COLORS: Record<BookingStatus, string> = {
  Draft: 'gray',
  Held: 'yellow',
  PendingConfirmation: 'orange',
  Confirmed: 'blue',
  Active: 'teal',
  Completed: 'green',
  Cancelled: 'gray',
  Rejected: 'red',
  NoShow: 'red',
  Expired: 'gray',
}

export function BookingStatusBadge({ status, size = 'md' }: { status: BookingStatus; size?: 'sm' | 'md' | 'lg' }) {
  const { t } = useTranslation()
  return (
    <Badge color={BOOKING_COLORS[status]} variant="light" size={size}>
      {t(`status.${status}`)}
    </Badge>
  )
}

const CONTRACT_COLORS: Record<RentalContractStatus, string> = {
  Draft: 'gray',
  PendingSignature: 'orange',
  Signed: 'blue',
  Active: 'teal',
  Closed: 'green',
  Voided: 'red',
}

export function ContractStatusBadge({ status }: { status: RentalContractStatus }) {
  const { t } = useTranslation()
  return (
    <Badge color={CONTRACT_COLORS[status]} variant="light">
      {t(`contractStatus.${status}`)}
    </Badge>
  )
}

/** Bookings the client can still act on (shown first in "My bookings"). */
export const OPEN_STATUSES: BookingStatus[] = ['Draft', 'Held', 'PendingConfirmation', 'Confirmed', 'Active']
