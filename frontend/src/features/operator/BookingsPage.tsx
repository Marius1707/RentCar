import { useState } from 'react'
import { useQuery } from '@tanstack/react-query'
import { useDebouncedValue } from '@mantine/hooks'
import { useTranslation } from 'react-i18next'
import { Link, useSearchParams } from 'react-router'
import { Anchor, Card, Checkbox, Group, Select, Skeleton, Stack, Table, Text, TextInput, Title } from '@mantine/core'
import { DatePickerInput } from '@mantine/dates'
import { IconSearch } from '@tabler/icons-react'
import { useApi } from '../../api/ApiProvider'
import { unwrap } from '../../api/http'
import type { BookingStatus } from '../../api/types'
import { BookingStatusBadge } from '../../components/badges'
import { Empty, ErrorAlert } from '../../components/feedback'
import { formatDateTime, formatMoney, shortId } from '../../lib/format'
import { Pager } from './components'

const STATUSES: BookingStatus[] = ['Held', 'PendingConfirmation', 'Confirmed', 'Active', 'Completed', 'Cancelled', 'Rejected', 'NoShow', 'Expired']
const PAGE_SIZE = 20

/** The company's bookings: free-text search, status, interval and overdue filters, all kept in the URL. */
export function BookingsPage() {
  const { t } = useTranslation()
  const api = useApi()
  const [params, setParams] = useSearchParams()
  const [text, setText] = useState(params.get('q') ?? '')
  const [debouncedText] = useDebouncedValue(text.trim(), 350)
  const status = params.get('status') as BookingStatus | null
  const from = params.get('from')
  const to = params.get('to')
  const overduePickup = params.get('overduePickup') === '1'
  const overdueReturn = params.get('overdueReturn') === '1'
  const page = Number(params.get('page') ?? '1')

  const set = (key: string, value: string | null) => {
    const next = new URLSearchParams(params)
    if (value) next.set(key, value)
    else next.delete(key)
    if (key !== 'page') next.delete('page')
    setParams(next, { replace: true })
  }

  const query = {
    Text: debouncedText || undefined,
    Status: status ?? undefined,
    From: from ? new Date(`${from}T00:00:00`).toISOString() : undefined,
    To: to ? new Date(`${to}T23:59:59`).toISOString() : undefined,
    OverduePickup: overduePickup || undefined,
    OverdueReturn: overdueReturn || undefined,
    NewestFirst: true,
    Page: page,
    PageSize: PAGE_SIZE,
  }
  const bookings = useQuery({
    queryKey: ['op', 'bookings', query],
    queryFn: () => unwrap(api.client.GET('/api/booking/operator/bookings', { params: { query } })),
    placeholderData: (previous) => previous,
  })

  return (
    <Stack>
      <Title order={2}>{t('op.bookings.title')}</Title>
      <Card withBorder radius="md" padding="md">
        <Group align="flex-end" wrap="wrap">
          <TextInput
            label={t('op.common.search')}
            placeholder={t('op.bookings.searchPlaceholder')}
            leftSection={<IconSearch size={16} />}
            value={text}
            onChange={(e) => {
              setText(e.currentTarget.value)
              set('q', e.currentTarget.value.trim() || null)
            }}
            style={{ flex: 2, minWidth: 220 }}
          />
          <Select
            label={t('op.bookings.statusFilter')}
            placeholder={t('op.common.all')}
            clearable
            data={STATUSES.map((s) => ({ value: s, label: t(`status.${s}`) }))}
            value={status}
            onChange={(v) => set('status', v)}
            w={200}
          />
          <DatePickerInput
            type="range"
            label={t('op.bookings.period')}
            valueFormat="DD.MM.YYYY"
            clearable
            value={[from, to]}
            onChange={([a, b]) => {
              const next = new URLSearchParams(params)
              if (a) next.set('from', a.slice(0, 10))
              else next.delete('from')
              if (b) next.set('to', b.slice(0, 10))
              else next.delete('to')
              next.delete('page')
              setParams(next, { replace: true })
            }}
            w={240}
          />
          <Stack gap={4}>
            <Checkbox label={t('op.bookings.overduePickup')} checked={overduePickup} onChange={(e) => set('overduePickup', e.currentTarget.checked ? '1' : null)} />
            <Checkbox label={t('op.bookings.overdueReturn')} checked={overdueReturn} onChange={(e) => set('overdueReturn', e.currentTarget.checked ? '1' : null)} />
          </Stack>
        </Group>
      </Card>

      {bookings.isError ? (
        <ErrorAlert error={bookings.error} onRetry={() => bookings.refetch()} />
      ) : bookings.isPending ? (
        <Skeleton h={320} />
      ) : bookings.data.items.length === 0 ? (
        <Empty icon={<IconSearch />} title={t('op.bookings.empty')} />
      ) : (
        <Card withBorder radius="md" p={0}>
          <Table.ScrollContainer minWidth={900}>
            <Table striped highlightOnHover verticalSpacing="xs" style={{ opacity: bookings.isFetching ? 0.7 : 1 }}>
              <Table.Thead>
                <Table.Tr>
                  <Table.Th>#</Table.Th>
                  <Table.Th>{t('op.common.client')}</Table.Th>
                  <Table.Th>{t('op.common.vehicle')}</Table.Th>
                  <Table.Th>{t('op.bookings.pickup')}</Table.Th>
                  <Table.Th>{t('op.bookings.return')}</Table.Th>
                  <Table.Th>{t('op.common.status')}</Table.Th>
                  <Table.Th ta="right">{t('op.common.total')}</Table.Th>
                </Table.Tr>
              </Table.Thead>
              <Table.Tbody>
                {bookings.data.items.map((b) => (
                  <Table.Tr key={b.id}>
                    <Table.Td>
                      <Anchor component={Link} to={`/staff/bookings/${b.id}`} ff="monospace" size="sm">
                        {shortId(b.id)}
                      </Anchor>
                    </Table.Td>
                    <Table.Td>
                      <Text size="sm">{b.customerName ?? '—'}</Text>
                      <Text size="xs" c="dimmed">
                        {b.customerPhone ?? b.customerEmail}
                      </Text>
                    </Table.Td>
                    <Table.Td>
                      <Text size="sm">{b.registrationNumber ?? '—'}</Text>
                      <Text size="xs" c="dimmed">
                        {b.vehicleName} · {t(`vehicleClass.${b.vehicleClass}`)}
                      </Text>
                    </Table.Td>
                    <Table.Td>{formatDateTime(b.pickupAt)}</Table.Td>
                    <Table.Td>{formatDateTime(b.returnAt)}</Table.Td>
                    <Table.Td>
                      <BookingStatusBadge status={b.status} size="sm" />
                    </Table.Td>
                    <Table.Td ta="right">
                      <Text size="sm" fw={600}>
                        {formatMoney(b.totalPrice, b.currency)}
                      </Text>
                      <Text size="xs" c="dimmed">
                        {t('op.bookings.paid')}: {formatMoney(b.paidAmount, b.currency)}
                      </Text>
                    </Table.Td>
                  </Table.Tr>
                ))}
              </Table.Tbody>
            </Table>
          </Table.ScrollContainer>
        </Card>
      )}
      {bookings.data && <Pager page={page} total={bookings.data.totalCount} pageSize={PAGE_SIZE} onChange={(p) => set('page', String(p))} />}
    </Stack>
  )
}
