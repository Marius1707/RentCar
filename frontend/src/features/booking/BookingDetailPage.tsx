import { useState } from 'react'
import { useQuery } from '@tanstack/react-query'
import { useTranslation } from 'react-i18next'
import { Link, useParams } from 'react-router'
import { Alert, Anchor, Badge, Breadcrumbs, Button, Card, Container, Divider, Grid, Group, Stack, Table, Text, Timeline, Title } from '@mantine/core'
import { IconCalendarPlus, IconCopy, IconCreditCard, IconFileText, IconSearch, IconX } from '@tabler/icons-react'
import { useApi } from '../../api/ApiProvider'
import { isApiError } from '../../api/errors'
import { unwrap } from '../../api/http'
import type { BookingDto, BookingPaymentsDto } from '../../api/types'
import { BookingStatusBadge, ContractStatusBadge } from '../../components/badges'
import { ErrorAlert, PageLoader } from '../../components/feedback'
import { VehicleImage } from '../../components/VehicleImage'
import { formatDateTime, formatMoney, shortId } from '../../lib/format'
import { locationLabel, useLocations, useVehicle } from '../search/useCatalog'
import { CancelBookingModal, ExtendBookingModal, RebookModal } from './BookingActions'
import { bookingKeys, useMyBooking } from './useBookings'

const ENDED = ['Completed', 'Cancelled', 'Rejected', 'NoShow', 'Expired']

/** The timeline of the booking: the steps reached so far, with their time. */
function BookingTimeline({ booking }: { booking: BookingDto }) {
  const { t } = useTranslation()
  const failed = ['Cancelled', 'Rejected', 'NoShow', 'Expired'].includes(booking.status)
  const steps = [
    { label: t('timeline.created'), at: booking.createdAt, done: true },
    { label: t('timeline.paid'), at: null, done: booking.paidAmount > 0 },
    { label: t('timeline.confirmed'), at: booking.confirmedAt, done: !!booking.confirmedAt },
    { label: t('timeline.started'), at: booking.startedAt, done: !!booking.startedAt },
    { label: t('timeline.returned'), at: booking.returnedAt, done: !!booking.returnedAt },
  ]
  const active = steps.reduce((last, step, index) => (step.done ? index : last), 0)

  return (
    <Timeline active={failed ? steps.length : active} bulletSize={20} lineWidth={2}>
      {steps.map((step) => (
        <Timeline.Item key={step.label} title={step.label} color={step.done ? 'blue' : 'gray'}>
          {step.at && (
            <Text size="xs" c="dimmed">
              {formatDateTime(step.at)}
            </Text>
          )}
        </Timeline.Item>
      ))}
      {(failed || booking.status === 'Completed') && (
        <Timeline.Item title={t(`status.${booking.status}`)} color={failed ? 'red' : 'green'} bullet={failed ? <IconX size={12} /> : undefined}>
          {(booking.cancellationReason || booking.rejectionReason) && (
            <Text size="xs" c="dimmed">
              {booking.cancellationReason ?? booking.rejectionReason}
            </Text>
          )}
        </Timeline.Item>
      )}
    </Timeline>
  )
}

function PaymentsSection({ data, currency }: { data: BookingPaymentsDto; currency: string }) {
  const { t } = useTranslation()
  const rows = [
    ...data.payments.map((p) => ({ id: p.id, at: p.createdAt, kind: t('payments.payment'), method: p.method, status: t(`paymentStatus.${p.status}`), amount: p.amount, note: p.description })),
    ...data.deposits.map((d) => ({
      id: d.id,
      at: d.heldAt,
      kind: t('payments.deposit'),
      method: d.method,
      status: t(`depositStatus.${d.status}`),
      amount: d.amount,
      note: d.capturedAmount > 0 ? t('payments.captured', { amount: formatMoney(d.capturedAmount, d.currency) }) : '',
    })),
    ...data.refunds.map((r) => ({ id: r.id, at: r.createdAt, kind: t('payments.refund'), method: r.method, status: t(`refundStatus.${r.status}`), amount: -r.amount, note: r.reason })),
  ].sort((a, b) => Date.parse(a.at) - Date.parse(b.at))

  if (rows.length === 0)
    return (
      <Text size="sm" c="dimmed">
        {t('bookings.noPayments')}
      </Text>
    )
  return (
    <Table.ScrollContainer minWidth={520}>
      <Table striped fz="sm">
        <Table.Tbody>
          {rows.map((r) => (
            <Table.Tr key={r.id}>
              <Table.Td>{formatDateTime(r.at)}</Table.Td>
              <Table.Td>
                {r.kind} · {t(`paymentMethod.${r.method}`)}
              </Table.Td>
              <Table.Td>
                <Badge variant="light" size="sm" color="gray">
                  {r.status}
                </Badge>
              </Table.Td>
              <Table.Td c="dimmed">{r.note}</Table.Td>
              <Table.Td ta="right" fw={600}>
                {formatMoney(r.amount, currency)}
              </Table.Td>
            </Table.Tr>
          ))}
        </Table.Tbody>
      </Table>
    </Table.ScrollContainer>
  )
}

export function BookingDetailPage() {
  const { t } = useTranslation()
  const { id } = useParams()
  const api = useApi()
  const booking = useMyBooking(id, { refetchInterval: 15_000 })
  const vehicle = useVehicle(booking.data?.vehicleId)
  const locations = useLocations()
  const [modal, setModal] = useState<'cancel' | 'extend' | 'rebook' | null>(null)
  const status = booking.data?.status

  const payments = useQuery({
    queryKey: bookingKeys.payments(id ?? ''),
    queryFn: () => unwrap(api.client.GET('/api/payments/bookings/{bookingId}', { params: { path: { bookingId: id! } } })),
    enabled: !!id,
  })
  const contract = useQuery({
    queryKey: bookingKeys.contract(id ?? ''),
    queryFn: () => unwrap(api.client.GET('/api/contracts/bookings/{bookingId}', { params: { path: { bookingId: id! } } })),
    enabled: !!id && !!status && ['Confirmed', 'Active', 'Completed'].includes(status),
    retry: (count, error) => !(isApiError(error) && error.status === 404) && count < 2,
  })
  const inspections = useQuery({
    queryKey: bookingKeys.inspections(id ?? ''),
    queryFn: () => unwrap(api.client.GET('/api/inspections', { params: { query: { bookingId: id! } } })),
    enabled: !!id && !!status && ['Active', 'Completed'].includes(status),
  })

  if (booking.isPending) return <PageLoader />
  if (booking.isError) return <Container py="xl"><ErrorAlert error={booking.error} onRetry={() => booking.refetch()} /></Container>

  const b = booking.data
  const v = vehicle.data
  const name = v ? `${v.make} ${v.model}` : `#${shortId(b.vehicleId)}`
  const pickup = locations.data?.find((l) => l.id === b.pickupLocationId)
  const dropOff = locations.data?.find((l) => l.id === b.returnLocationId)
  const canCancel = ['Held', 'PendingConfirmation', 'Confirmed'].includes(b.status)
  const contractMissing = isApiError(contract.error) && contract.error.status === 404

  return (
    <Container size="xl" py="lg">
      <Stack>
        <Breadcrumbs>
          <Anchor component={Link} to="/bookings">
            {t('bookings.title')}
          </Anchor>
          <Text size="sm">#{shortId(b.id)}</Text>
        </Breadcrumbs>
        <Group justify="space-between">
          <Group>
            <Title order={2}>
              {t('bookings.detailTitle')} #{shortId(b.id)}
            </Title>
            <BookingStatusBadge status={b.status} size="lg" />
          </Group>
          <Group gap="xs">
            {b.status === 'Held' && (
              <Button component={Link} to={`/bookings/${b.id}/pay`} leftSection={<IconCreditCard size={16} />}>
                {t('bookings.payNow')}
              </Button>
            )}
            {b.status === 'Active' && (
              <Button variant="light" leftSection={<IconCalendarPlus size={16} />} onClick={() => setModal('extend')}>
                {t('bookings.extend')}
              </Button>
            )}
            {ENDED.includes(b.status) && (
              <Button variant="light" leftSection={<IconCopy size={16} />} onClick={() => setModal('rebook')}>
                {t('bookings.rebook')}
              </Button>
            )}
            {canCancel && (
              <Button variant="outline" color="red" leftSection={<IconX size={16} />} onClick={() => setModal('cancel')}>
                {t('bookings.cancel')}
              </Button>
            )}
          </Group>
        </Group>

        <Grid gap="lg">
          <Grid.Col span={{ base: 12, md: 8 }}>
            <Stack>
              <Card withBorder radius="md">
                <Group align="flex-start" wrap="wrap">
                  <div style={{ width: 200, maxWidth: '100%' }}>
                    <VehicleImage photos={v?.photos} vehicleClass={b.vehicleClass} color={v?.color} alt={name} height={110} />
                  </div>
                  <Stack gap={4} style={{ flex: 1, minWidth: 240 }}>
                    <Text fw={700} size="lg">
                      {name}
                    </Text>
                    <Text size="sm">
                      <b>{t('bookings.pickup')}:</b> {formatDateTime(b.pickupAt)} — {locationLabel(pickup)}
                    </Text>
                    <Text size="sm">
                      <b>{t('bookings.return')}:</b> {formatDateTime(b.returnAt)} — {locationLabel(dropOff)}
                    </Text>
                    {b.extras.length > 0 && (
                      <Text size="sm">
                        <b>{t('bookings.extras')}:</b> {b.extras.map((e) => `${t(`extra.${e.type}`)}${e.quantity > 1 ? ` ×${e.quantity}` : ''}`).join(', ')}
                      </Text>
                    )}
                    {b.promoCode && (
                      <Text size="sm">
                        <b>{t('bookings.promo')}:</b> {b.promoCode}
                      </Text>
                    )}
                    {b.rebookedFromId && (
                      <Anchor component={Link} to={`/bookings/${b.rebookedFromId}`} size="xs">
                        {t('bookings.rebookedFrom', { id: shortId(b.rebookedFromId) })}
                      </Anchor>
                    )}
                  </Stack>
                </Group>
              </Card>

              <Card withBorder radius="md">
                <Title order={4} mb="sm">
                  {t('bookings.priceDetails')}
                </Title>
                <Stack gap={4}>
                  {b.priceLines
                    .filter((l) => l.kind !== 'Deposit')
                    .map((line, i) => (
                      <Group key={i} justify="space-between" wrap="nowrap">
                        <Text size="sm">{line.description}</Text>
                        <Text size="sm">{formatMoney(line.amount, b.currency)}</Text>
                      </Group>
                    ))}
                  <Divider my={4} />
                  <Group justify="space-between">
                    <Text fw={700}>{t('quote.total')}</Text>
                    <Text fw={700}>{formatMoney(b.totalPrice, b.currency)}</Text>
                  </Group>
                  <Group justify="space-between">
                    <Text size="sm" c="dimmed">
                      {t('quote.deposit')}
                    </Text>
                    <Text size="sm" c="dimmed">
                      {formatMoney(b.depositAmount, b.currency)}
                    </Text>
                  </Group>
                  <Group justify="space-between">
                    <Text size="sm">{t('bookings.paid')}</Text>
                    <Text size="sm">{formatMoney(b.paidAmount, b.currency)}</Text>
                  </Group>
                  {b.refundedAmount > 0 && (
                    <Group justify="space-between">
                      <Text size="sm">{t('bookings.refunded')}</Text>
                      <Text size="sm">{formatMoney(b.refundedAmount, b.currency)}</Text>
                    </Group>
                  )}
                </Stack>
                {b.charges.length > 0 && (
                  <>
                    <Title order={5} mt="md" mb={4}>
                      {t('bookings.charges')}
                    </Title>
                    {b.charges.map((c, i) => (
                      <Group key={i} justify="space-between">
                        <Text size="sm">{t(`chargeKind.${c.kind}`)}</Text>
                        <Text size="sm">{formatMoney(c.amount, b.currency)}</Text>
                      </Group>
                    ))}
                  </>
                )}
              </Card>

              <Card withBorder radius="md">
                <Title order={4} mb="sm">
                  {t('bookings.payments')}
                </Title>
                {payments.isPending ? <Text size="sm">{t('app.loading')}</Text> : payments.isError ? <ErrorAlert error={payments.error} onRetry={() => payments.refetch()} /> : <PaymentsSection data={payments.data} currency={b.currency} />}
              </Card>
            </Stack>
          </Grid.Col>

          <Grid.Col span={{ base: 12, md: 4 }}>
            <Stack>
              <Card withBorder radius="md">
                <Title order={4} mb="md">
                  {t('bookings.timeline')}
                </Title>
                <BookingTimeline booking={b} />
              </Card>

              <Card withBorder radius="md">
                <Group justify="space-between" mb="xs">
                  <Title order={4}>{t('bookings.contract')}</Title>
                  {contract.data && <ContractStatusBadge status={contract.data.status} />}
                </Group>
                {!['Confirmed', 'Active', 'Completed'].includes(b.status) || contractMissing ? (
                  <Text size="sm" c="dimmed">
                    {t('contract.notYet')}
                  </Text>
                ) : contract.isPending ? (
                  <Text size="sm">{t('app.loading')}</Text>
                ) : contract.isError ? (
                  <ErrorAlert error={contract.error} onRetry={() => contract.refetch()} />
                ) : (
                  <Stack gap="xs">
                    <Text size="sm">
                      {t('contract.number')} {contract.data.number} · {t('contract.version', { version: contract.data.version })}
                    </Text>
                    {(contract.data.missingSignatures.includes('Otp') || contract.data.hasUnsignedAddenda) && (
                      <Alert color="orange" p="xs">
                        <Text size="xs">{contract.data.hasUnsignedAddenda ? t('contract.unsignedAddenda') : t('contractStatus.PendingSignature')}</Text>
                      </Alert>
                    )}
                    <Button component={Link} to={`/bookings/${b.id}/contract`} variant="light" leftSection={<IconFileText size={16} />}>
                      {t('app.details')}
                    </Button>
                  </Stack>
                )}
              </Card>

              {['Active', 'Completed'].includes(b.status) && (
                <Card withBorder radius="md">
                  <Title order={4} mb="xs">
                    {t('bookings.inspections')}
                  </Title>
                  {inspections.isPending ? (
                    <Text size="sm">{t('app.loading')}</Text>
                  ) : inspections.isError ? (
                    <ErrorAlert error={inspections.error} onRetry={() => inspections.refetch()} />
                  ) : inspections.data.length === 0 ? (
                    <Text size="sm" c="dimmed">
                      {t('inspection.none')}
                    </Text>
                  ) : (
                    <Stack gap="xs">
                      {inspections.data.map((i) => (
                        <Button key={i.id} component={Link} to={`/inspections/${i.id}`} variant="default" leftSection={<IconSearch size={16} />} justify="space-between" rightSection={<Badge size="xs" variant="light">{t(`inspection.status.${i.status}`)}</Badge>}>
                          {t(`inspection.kind.${i.kind}`)}
                        </Button>
                      ))}
                    </Stack>
                  )}
                </Card>
              )}
            </Stack>
          </Grid.Col>
        </Grid>
      </Stack>

      <CancelBookingModal booking={b} opened={modal === 'cancel'} onClose={() => setModal(null)} />
      {modal === 'extend' && <ExtendBookingModal booking={b} opened onClose={() => setModal(null)} />}
      {modal === 'rebook' && <RebookModal booking={b} opened onClose={() => setModal(null)} />}
    </Container>
  )
}
