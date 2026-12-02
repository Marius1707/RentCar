import { useState } from 'react'
import { useQuery } from '@tanstack/react-query'
import { useTranslation } from 'react-i18next'
import { Link, useParams } from 'react-router'
import { Anchor, Badge, Breadcrumbs, Button, Card, Divider, Grid, Group, Select, Stack, Table, Text, Timeline, Title } from '@mantine/core'
import { DateTimePicker } from '@mantine/dates'
import { IconArrowBackUp, IconCarGarage, IconKey } from '@tabler/icons-react'
import dayjs from 'dayjs'
import { useApi } from '../../api/ApiProvider'
import { unwrap } from '../../api/http'
import type { BookingDto } from '../../api/types'
import { BookingStatusBadge, ContractStatusBadge } from '../../components/badges'
import { ErrorAlert, PageLoader, notifySuccess } from '../../components/feedback'
import { formatDateTime, formatMoney, fullName, localToUtcIso, shortId } from '../../lib/format'
import { opKeys, type AuditEntryDto, useOperatorPartner } from './common'
import { ConfirmAction } from './components'
import { useOperatorBooking } from './useOperatorBooking'

function AuditLog({ entries }: { entries: AuditEntryDto[] }) {
  const { t } = useTranslation()
  if (entries.length === 0)
    return (
      <Text size="sm" c="dimmed">
        {t('op.bookings.auditEmpty')}
      </Text>
    )
  return (
    <Timeline bulletSize={16} lineWidth={2} active={entries.length}>
      {[...entries].reverse().map((e) => (
        <Timeline.Item
          key={e.id}
          color={!e.succeeded ? 'red' : e.isUndone ? 'gray' : e.kind === 'Undo' ? 'orange' : 'blue'}
          title={
            <Group gap={6}>
              <Text size="sm" fw={600} td={e.isUndone ? 'line-through' : undefined}>
                {e.kind === 'Undo' ? '↶ ' : ''}
                {t(`op.bookings.action.${e.action}`, { defaultValue: e.action })}
              </Text>
              {e.isUndone && <Badge size="xs" color="gray">{t('op.bookings.auditUndone')}</Badge>}
              {!e.succeeded && <Badge size="xs" color="red">{t('op.bookings.auditFailed', { code: e.errorCode ?? '' })}</Badge>}
            </Group>
          }
        >
          <Text size="xs" c="dimmed">
            {formatDateTime(e.performedAt)} · {e.performedByRole ? t(`roles.${e.performedByRole}`, { defaultValue: e.performedByRole }) : '—'}
          </Text>
        </Timeline.Item>
      ))}
    </Timeline>
  )
}

/** Free vehicles of the company at the pickup location for the booking's interval; mounted only inside the open dialog. */
function AlternativesSelect({ booking, value, onChange }: { booking: BookingDto; value: string | null; onChange(id: string | null): void }) {
  const { t } = useTranslation()
  const api = useApi()
  const alternatives = useQuery({
    queryKey: ['op', 'alternatives', booking.id],
    queryFn: () =>
      unwrap(
        api.client.GET('/api/booking/availability', {
          params: { query: { LocationId: booking.pickupLocationId, PickupAt: booking.pickupAt, ReturnAt: booking.returnAt, PartnerId: booking.partnerId } },
        }),
      ),
  })
  const options = (alternatives.data ?? []).filter((v) => v.vehicleId !== booking.vehicleId)
  if (alternatives.isError) return <ErrorAlert error={alternatives.error} />
  if (!alternatives.isPending && options.length === 0)
    return (
      <Text size="sm" c="dimmed">
        {t('op.bookings.noAlternatives')}
      </Text>
    )
  return (
    <Select
      label={t('op.bookings.newVehicle')}
      data={options.map((v) => ({ value: v.vehicleId, label: `${v.make} ${v.model} · ${t(`vehicleClass.${v.class}`)} · ${formatMoney(v.totalPrice, v.currency)}` }))}
      value={value}
      onChange={onChange}
      disabled={alternatives.isPending}
      comboboxProps={{ withinPortal: true }}
    />
  )
}

function ReassignAction({ booking, onDone }: { booking: BookingDto; onDone(): void }) {
  const { t } = useTranslation()
  const api = useApi()
  const [vehicleId, setVehicleId] = useState<string | null>(null)
  return (
    <ConfirmAction
      label={t('op.bookings.reassign')}
      variant="light"
      message={t('op.bookings.reassignText')}
      onConfirm={async () => {
        if (!vehicleId) throw new Error(t('op.bookings.newVehicle'))
        await unwrap(api.client.POST('/api/booking/operator/bookings/{bookingId}/reassign', { params: { path: { bookingId: booking.id } }, body: { vehicleId } }))
        notifySuccess(t('op.bookings.reassigned'))
        onDone()
      }}
    >
      <AlternativesSelect booking={booking} value={vehicleId} onChange={setVehicleId} />
    </ConfirmAction>
  )
}

export function BookingActions({ booking, audit, onDone }: { booking: BookingDto; audit: AuditEntryDto[]; onDone(): void }) {
  const { t } = useTranslation()
  const api = useApi()
  const [newReturn, setNewReturn] = useState<string | null>(dayjs(booking.returnAt).add(1, 'day').format('YYYY-MM-DD HH:mm:ss'))
  const path = { params: { path: { bookingId: booking.id } } }
  const s = booking.status
  const lastUndoable = [...audit].reverse().find((e) => e.kind === 'Execute' && e.succeeded)
  const canUndo = lastUndoable?.supportsUndo && !lastUndoable.isUndone

  const run = async (call: Promise<unknown>, message: string) => {
    await unwrap(call as Promise<{ data?: unknown; error?: unknown; response: Response }>)
    notifySuccess(message)
    onDone()
  }

  return (
    <Group gap="xs">
      {s === 'PendingConfirmation' && (
        <>
          <ConfirmAction label={t('op.bookings.confirm')} message={t('op.bookings.confirmText')} onConfirm={() => run(api.client.POST('/api/booking/operator/bookings/{bookingId}/confirm', path), t('op.bookings.confirmed'))} />
          <ConfirmAction
            label={t('op.bookings.reject')}
            color="red"
            variant="light"
            message={t('op.bookings.rejectText')}
            withReason
            onConfirm={(reason) => run(api.client.POST('/api/booking/operator/bookings/{bookingId}/reject', { ...path, body: { reason } }), t('op.bookings.rejected'))}
          />
        </>
      )}
      {s === 'Confirmed' && (
        <Button component={Link} to={`/staff/bookings/${booking.id}/handover`} leftSection={<IconKey size={16} />}>
          {t('op.bookings.handover')}
        </Button>
      )}
      {s === 'Active' && (
        <>
          <Button component={Link} to={`/staff/bookings/${booking.id}/return`} leftSection={<IconCarGarage size={16} />}>
            {t('op.bookings.takeBack')}
          </Button>
          <ConfirmAction
            label={t('op.bookings.extend')}
            variant="light"
            message={t('bookings.extendTitle')}
            onConfirm={() =>
              run(api.client.POST('/api/booking/operator/bookings/{bookingId}/extend', { ...path, body: { newReturnAt: localToUtcIso(newReturn)! } }), t('op.bookings.extended'))
            }
          >
            <DateTimePicker label={t('bookings.extendNewReturn')} value={newReturn} onChange={setNewReturn} valueFormat="DD.MM.YYYY HH:mm" minDate={dayjs(booking.returnAt).format('YYYY-MM-DD')} />
          </ConfirmAction>
        </>
      )}
      {(s === 'PendingConfirmation' || s === 'Confirmed') && <ReassignAction booking={booking} onDone={onDone} />}
      {s === 'Confirmed' && Date.parse(booking.pickupAt) < Date.now() && (
        <ConfirmAction
          label={t('op.bookings.noShow')}
          color="orange"
          variant="light"
          message={t('op.bookings.noShowText')}
          onConfirm={() => run(api.client.POST('/api/booking/operator/bookings/{bookingId}/no-show', path), t('op.bookings.markedNoShow'))}
        />
      )}
      {['Held', 'PendingConfirmation', 'Confirmed'].includes(s) && (
        <ConfirmAction
          label={t('op.bookings.cancel')}
          color="red"
          variant="outline"
          message={t('op.bookings.cancelText')}
          withReason
          onConfirm={(reason) => run(api.client.POST('/api/booking/operator/bookings/{bookingId}/cancel', { ...path, body: { reason } }), t('op.bookings.cancelled'))}
        />
      )}
      {canUndo && (
        <ConfirmAction
          label={t('op.bookings.undo')}
          variant="subtle"
          leftSection={<IconArrowBackUp size={16} />}
          message={t('op.bookings.undoTitle', { action: t(`op.bookings.action.${lastUndoable.action}`, { defaultValue: lastUndoable.action }) })}
          onConfirm={() => run(api.client.POST('/api/booking/operator/bookings/{bookingId}/undo', path), t('op.bookings.undone'))}
        />
      )}
    </Group>
  )
}

export function OperatorBookingDetailPage() {
  const { t } = useTranslation()
  const { id } = useParams()
  const api = useApi()
  const partnerId = useOperatorPartner()
  const { booking, customer, vehicle, payments, contract, refresh } = useOperatorBooking(id)
  const audit = useQuery({
    queryKey: opKeys.audit(id ?? ''),
    queryFn: () => unwrap(api.client.GET('/api/booking/operator/bookings/{bookingId}/audit', { params: { path: { bookingId: id! } } })),
    enabled: !!id,
  })
  const locations = useQuery({
    queryKey: opKeys.locations(partnerId ?? booking.data?.partnerId ?? ''),
    queryFn: () => unwrap(api.client.GET('/api/partners/{partnerId}/locations', { params: { path: { partnerId: partnerId ?? booking.data!.partnerId } } })),
    enabled: !!(partnerId ?? booking.data?.partnerId),
  })

  if (booking.isPending) return <PageLoader />
  if (booking.isError) return <ErrorAlert error={booking.error} onRetry={() => booking.refetch()} />
  const b = booking.data
  const location = (lid: string) => locations.data?.find((l) => l.id === lid)?.name ?? '—'
  const c = customer.data
  const v = vehicle.data

  return (
    <Stack>
      <Breadcrumbs>
        <Anchor component={Link} to="/staff/bookings">
          {t('op.bookings.title')}
        </Anchor>
        <Text size="sm">#{shortId(b.id)}</Text>
      </Breadcrumbs>
      <Group justify="space-between">
        <Group>
          <Title order={2}>{t('op.bookings.detail', { id: shortId(b.id) })}</Title>
          <BookingStatusBadge status={b.status} size="lg" />
        </Group>
      </Group>
      <BookingActions booking={b} audit={audit.data ?? []} onDone={() => (refresh(), void audit.refetch())} />

      <Grid gap="lg">
        <Grid.Col span={{ base: 12, md: 8 }}>
          <Stack>
            <Card withBorder radius="md">
              <Grid>
                <Grid.Col span={{ base: 12, sm: 6 }}>
                  <Text size="xs" c="dimmed" tt="uppercase" fw={600}>
                    {t('op.bookings.customer')}
                  </Text>
                  {customer.isError ? (
                    <ErrorAlert error={customer.error} />
                  ) : (
                    <>
                      <Anchor component={Link} to={`/staff/clients/${b.customerId}`} fw={600}>
                        {c ? fullName(c) : '…'}
                      </Anchor>
                      <Text size="sm">{c?.email}</Text>
                      <Text size="sm">{c?.clientProfile?.phone}</Text>
                      {c?.clientProfile && (
                        <Badge mt={4} variant="light" color={c.clientProfile.verificationStatus === 'Approved' ? 'green' : c.clientProfile.verificationStatus === 'Rejected' ? 'red' : 'yellow'}>
                          {t(`profile.verificationStatus.${c.clientProfile.verificationStatus}`)}
                        </Badge>
                      )}
                    </>
                  )}
                </Grid.Col>
                <Grid.Col span={{ base: 12, sm: 6 }}>
                  <Text size="xs" c="dimmed" tt="uppercase" fw={600}>
                    {t('op.bookings.vehicle')}
                  </Text>
                  <Anchor component={Link} to={`/staff/fleet/${b.vehicleId}`} fw={600}>
                    {v ? `${v.make} ${v.model} · ${v.registrationNumber}` : '…'}
                  </Anchor>
                  <Text size="sm">{t(`vehicleClass.${b.vehicleClass}`)}</Text>
                </Grid.Col>
              </Grid>
              <Divider my="sm" />
              <Text size="sm">
                <b>{t('op.bookings.pickup')}:</b> {formatDateTime(b.pickupAt)} — {location(b.pickupLocationId)}
              </Text>
              <Text size="sm">
                <b>{t('op.bookings.return')}:</b> {formatDateTime(b.returnAt)} — {location(b.returnLocationId)}
              </Text>
              {b.extras.length > 0 && (
                <Text size="sm">
                  <b>{t('bookings.extras')}:</b> {b.extras.map((e) => `${t(`extra.${e.type}`)}${e.quantity > 1 ? ` ×${e.quantity}` : ''}`).join(', ')}
                </Text>
              )}
              {(b.cancellationReason || b.rejectionReason) && (
                <Text size="sm" c="red">
                  {b.cancellationReason ?? b.rejectionReason}
                </Text>
              )}
            </Card>

            <Card withBorder radius="md">
              <Title order={4} mb="xs">
                {t('op.bookings.price')}
              </Title>
              <Table fz="sm" withRowBorders={false}>
                <Table.Tbody>
                  {b.priceLines
                    .filter((l) => l.kind !== 'Deposit')
                    .map((l, i) => (
                      <Table.Tr key={i}>
                        <Table.Td>{l.description}</Table.Td>
                        <Table.Td ta="right">{formatMoney(l.amount, b.currency)}</Table.Td>
                      </Table.Tr>
                    ))}
                  {b.charges.map((c, i) => (
                    <Table.Tr key={`c${i}`}>
                      <Table.Td c="orange">{t(`chargeKind.${c.kind}`)}</Table.Td>
                      <Table.Td ta="right" c="orange">
                        {formatMoney(c.amount, b.currency)}
                      </Table.Td>
                    </Table.Tr>
                  ))}
                  <Table.Tr>
                    <Table.Td fw={700}>{t('quote.total')}</Table.Td>
                    <Table.Td ta="right" fw={700}>
                      {formatMoney(b.totalPrice, b.currency)}
                    </Table.Td>
                  </Table.Tr>
                  <Table.Tr>
                    <Table.Td c="dimmed">
                      {t('bookings.paid')} / {t('bookings.refunded')} / {t('quote.deposit')}
                    </Table.Td>
                    <Table.Td ta="right" c="dimmed">
                      {formatMoney(b.paidAmount, b.currency)} / {formatMoney(b.refundedAmount, b.currency)} / {formatMoney(b.depositAmount, b.currency)}
                    </Table.Td>
                  </Table.Tr>
                </Table.Tbody>
              </Table>
            </Card>

            <Card withBorder radius="md">
              <Title order={4} mb="xs">
                {t('op.bookings.payments')}
              </Title>
              {payments.isError ? (
                <ErrorAlert error={payments.error} onRetry={() => payments.refetch()} />
              ) : (
                <Table fz="sm">
                  <Table.Tbody>
                    {[...(payments.data?.payments ?? []).map((p) => ({ id: p.id, at: p.createdAt, label: `${t('payments.payment')} · ${t(`paymentMethod.${p.method}`)}`, status: t(`paymentStatus.${p.status}`), amount: p.amount })),
                      ...(payments.data?.deposits ?? []).map((d) => ({ id: d.id, at: d.heldAt, label: `${t('payments.deposit')} · ${t(`paymentMethod.${d.method}`)}`, status: t(`depositStatus.${d.status}`), amount: d.amount })),
                      ...(payments.data?.refunds ?? []).map((r) => ({ id: r.id, at: r.createdAt, label: `${t('payments.refund')} · ${r.reason}`, status: t(`refundStatus.${r.status}`), amount: -r.amount }))]
                      .sort((a, z) => a.at.localeCompare(z.at))
                      .map((row) => (
                        <Table.Tr key={row.id}>
                          <Table.Td>{formatDateTime(row.at)}</Table.Td>
                          <Table.Td>{row.label}</Table.Td>
                          <Table.Td>
                            <Badge size="sm" variant="light" color="gray">
                              {row.status}
                            </Badge>
                          </Table.Td>
                          <Table.Td ta="right">{formatMoney(row.amount, b.currency)}</Table.Td>
                        </Table.Tr>
                      ))}
                  </Table.Tbody>
                </Table>
              )}
            </Card>
          </Stack>
        </Grid.Col>
        <Grid.Col span={{ base: 12, md: 4 }}>
          <Stack>
            <Card withBorder radius="md">
              <Group justify="space-between" mb="xs">
                <Title order={4}>{t('op.bookings.contract')}</Title>
                {contract.data && <ContractStatusBadge status={contract.data.status} />}
              </Group>
              {contract.data ? (
                <Text size="sm">
                  {contract.data.number} · {t('contract.version', { version: contract.data.version })}
                </Text>
              ) : (
                <Text size="sm" c="dimmed">
                  {t('contract.notYet')}
                </Text>
              )}
            </Card>
            <Card withBorder radius="md">
              <Title order={4} mb="sm">
                {t('op.bookings.audit')}
              </Title>
              {audit.isError ? <ErrorAlert error={audit.error} onRetry={() => audit.refetch()} /> : <AuditLog entries={audit.data ?? []} />}
            </Card>
          </Stack>
        </Grid.Col>
      </Grid>
    </Stack>
  )
}
