import { useMemo } from 'react'
import { useQueries } from '@tanstack/react-query'
import { useTranslation } from 'react-i18next'
import { Link } from 'react-router'
import { Button, Card, Container, Group, SimpleGrid, Skeleton, Stack, Tabs, Text, Title } from '@mantine/core'
import { IconCalendarOff, IconChevronRight } from '@tabler/icons-react'
import { useApi } from '../../api/ApiProvider'
import { unwrap } from '../../api/http'
import type { BookingSummaryDto, PublicVehicleDto } from '../../api/types'
import { BookingStatusBadge, OPEN_STATUSES } from '../../components/badges'
import { Empty, ErrorAlert } from '../../components/feedback'
import { VehicleImage } from '../../components/VehicleImage'
import { formatDateTime, formatMoney, shortId } from '../../lib/format'
import { catalogKeys } from '../search/useCatalog'
import { useMyBookings } from './useBookings'

function BookingRow({ booking, vehicle }: { booking: BookingSummaryDto; vehicle?: PublicVehicleDto }) {
  const name = vehicle ? `${vehicle.make} ${vehicle.model}` : `#${shortId(booking.vehicleId)}`
  return (
    <Card withBorder radius="md" padding="sm" component={Link} to={`/bookings/${booking.id}`} aria-label={`${name} ${shortId(booking.id)}`}>
      <Group wrap="nowrap" align="center" gap="md">
        <div style={{ width: 120, flexShrink: 0 }}>
          {vehicle ? <VehicleImage photos={vehicle.photos} vehicleClass={vehicle.class} color={vehicle.color} alt={name} height={72} /> : <Skeleton h={72} />}
        </div>
        <Stack gap={2} style={{ flex: 1, minWidth: 0 }}>
          <Group justify="space-between" wrap="nowrap">
            <Text fw={600} truncate>
              {name}
            </Text>
            <BookingStatusBadge status={booking.status} size="sm" />
          </Group>
          <Text size="sm" c="dimmed">
            {formatDateTime(booking.pickupAt)} → {formatDateTime(booking.returnAt)}
          </Text>
          <Group justify="space-between">
            <Text size="xs" c="dimmed" ff="monospace">
              #{shortId(booking.id)}
            </Text>
            <Text fw={700}>{formatMoney(booking.totalPrice, booking.currency)}</Text>
          </Group>
        </Stack>
        <IconChevronRight size={18} style={{ flexShrink: 0 }} />
      </Group>
    </Card>
  )
}

export function MyBookingsPage() {
  const { t } = useTranslation()
  const api = useApi()
  const bookings = useMyBookings()

  const vehicleIds = useMemo(() => [...new Set((bookings.data ?? []).map((b) => b.vehicleId))], [bookings.data])
  const vehicles = useQueries({
    queries: vehicleIds.map((id) => ({
      queryKey: catalogKeys.vehicle(id),
      queryFn: () => unwrap(api.client.GET('/api/catalog/vehicles/{id}', { params: { path: { id } } })),
      staleTime: 5 * 60_000,
      retry: false,
    })),
  })
  const byId = new Map(vehicles.flatMap((q) => (q.data ? [[q.data.id, q.data] as const] : [])))

  const sorted = [...(bookings.data ?? [])].sort((a, b) => Date.parse(b.pickupAt) - Date.parse(a.pickupAt))
  const open = sorted.filter((b) => OPEN_STATUSES.includes(b.status)).reverse()
  const past = sorted.filter((b) => !OPEN_STATUSES.includes(b.status))

  const list = (items: BookingSummaryDto[]) =>
    items.length === 0 ? (
      <Empty icon={<IconCalendarOff />} title={t('bookings.emptyTitle')} description={t('bookings.emptyText')} action={<Button component={Link} to="/">{t('nav.search')}</Button>} />
    ) : (
      <Stack gap="sm">
        {items.map((b) => (
          <BookingRow key={b.id} booking={b} vehicle={byId.get(b.vehicleId)} />
        ))}
      </Stack>
    )

  return (
    <Container size="md" py="lg">
      <Title order={2} mb="md">
        {t('bookings.title')}
      </Title>
      {bookings.isPending ? (
        <SimpleGrid cols={1}>
          {[0, 1, 2].map((i) => (
            <Skeleton key={i} h={96} radius="md" />
          ))}
        </SimpleGrid>
      ) : bookings.isError ? (
        <ErrorAlert error={bookings.error} onRetry={() => bookings.refetch()} />
      ) : (
        <Tabs defaultValue={open.length > 0 || past.length === 0 ? 'open' : 'past'}>
          <Tabs.List mb="md">
            <Tabs.Tab value="open">
              {t('bookings.upcoming')} ({open.length})
            </Tabs.Tab>
            <Tabs.Tab value="past">
              {t('bookings.past')} ({past.length})
            </Tabs.Tab>
          </Tabs.List>
          <Tabs.Panel value="open">{list(open)}</Tabs.Panel>
          <Tabs.Panel value="past">{list(past)}</Tabs.Panel>
        </Tabs>
      )}
    </Container>
  )
}
