import type { ReactNode } from 'react'
import { useQuery } from '@tanstack/react-query'
import { useTranslation } from 'react-i18next'
import { Link } from 'react-router'
import { Anchor, Badge, Card, Group, Loader, ScrollArea, SimpleGrid, Stack, Text, Title, useComputedColorScheme } from '@mantine/core'
import { IconCar, IconCash, IconChartBar, IconClock, IconTool } from '@tabler/icons-react'
import { Area, AreaChart, Bar, BarChart, CartesianGrid, ResponsiveContainer, Tooltip, XAxis, YAxis } from 'recharts'
import { useApi } from '../../api/ApiProvider'
import { unwrap } from '../../api/http'
import { ErrorAlert } from '../../components/feedback'
import { formatDate, formatDateTime, formatMoney, formatTime, shortId } from '../../lib/format'
import { localDayStartUtc, useOperatorPartner, type OperatorBookingRow } from './common'
import { StatTile } from './components'

type BookingQuery = Record<string, string | boolean | number | undefined>

function useBookingList(key: string, query: BookingQuery) {
  const api = useApi()
  return useQuery({
    queryKey: ['op', 'bookings', 'dashboard', key, query],
    queryFn: () => unwrap(api.client.GET('/api/booking/operator/bookings', { params: { query: { PageSize: 50, ...query } } })),
    refetchInterval: 60_000,
  })
}

/** A dashboard box: title with a count, the rows, loading / error / empty handled. */
function Panel({ title, count, loading, error, onRetry, children, color = 'blue' }: { title: string; count?: number; loading?: boolean; error?: unknown; onRetry?(): void; children: ReactNode; color?: string }) {
  const { t } = useTranslation()
  return (
    <Card withBorder radius="md" padding="md">
      <Group justify="space-between" mb="xs">
        <Title order={5}>{title}</Title>
        {loading ? <Loader size="xs" /> : count != null && <Badge color={count > 0 ? color : 'gray'}>{count}</Badge>}
      </Group>
      {error != null ? (
        <ErrorAlert error={error} onRetry={onRetry} />
      ) : !loading && count === 0 ? (
        <Text size="sm" c="dimmed">
          {t('op.dashboard.nothing')}
        </Text>
      ) : (
        <ScrollArea.Autosize mah={260}>{children}</ScrollArea.Autosize>
      )}
    </Card>
  )
}

function BookingRows({ rows, time, action }: { rows: OperatorBookingRow[]; time: 'pickup' | 'return'; action?: 'handover' | 'return' }) {
  const { t } = useTranslation()
  return (
    <Stack gap={6}>
      {rows.map((b) => (
        <Group key={b.id} justify="space-between" wrap="nowrap" gap="xs">
          <div style={{ minWidth: 0 }}>
            <Anchor component={Link} to={`/staff/bookings/${b.id}`} size="sm" fw={600}>
              {formatTime(time === 'pickup' ? b.pickupAt : b.returnAt)} · {b.registrationNumber ?? `#${shortId(b.vehicleId)}`}
            </Anchor>
            <Text size="xs" c="dimmed" truncate>
              {b.customerName} · {b.vehicleName}
            </Text>
          </div>
          {action ? (
            <Anchor component={Link} to={`/staff/bookings/${b.id}/${action === 'handover' ? 'handover' : 'return'}`} size="xs">
              {action === 'handover' ? t('op.dashboard.handover') : t('op.dashboard.takeBack')}
            </Anchor>
          ) : (
            <Text size="xs" fw={600} style={{ whiteSpace: 'nowrap' }}>
              {formatMoney(b.totalPrice, b.currency)}
            </Text>
          )}
        </Group>
      ))}
    </Stack>
  )
}

function SeriesChart({ metric, granularity, days, kind, title }: { metric: 'Revenue' | 'Bookings' | 'Occupancy'; granularity: 'Day' | 'Week'; days: number; kind: 'area' | 'bar'; title: string }) {
  const api = useApi()
  const dark = useComputedColorScheme('light') === 'dark'
  const to = new Date().toISOString().slice(0, 10)
  const from = new Date(Date.now() - days * 86_400_000).toISOString().slice(0, 10)
  const series = useQuery({
    queryKey: ['op', 'series', metric, granularity, from, to],
    queryFn: () => unwrap(api.client.GET('/api/reporting/dashboard/series', { params: { query: { metric, granularity, from, to } } })),
  })
  const data = (series.data?.points ?? []).map((p) => ({ label: p.label, value: Number(p.value) }))
  const color = 'var(--mantine-color-blue-6)'
  const axis = { fontSize: 11, fill: dark ? '#adb5bd' : '#495057' }

  return (
    <Card withBorder radius="md" padding="md">
      <Title order={5} mb="sm">
        {title}
      </Title>
      {series.isError ? (
        <ErrorAlert error={series.error} onRetry={() => series.refetch()} />
      ) : (
        <div style={{ width: '100%', height: 200 }} aria-label={title} role="img">
          <ResponsiveContainer>
            {kind === 'area' ? (
              <AreaChart data={data} margin={{ left: 0, right: 8, top: 4, bottom: 0 }}>
                <CartesianGrid strokeDasharray="3 3" opacity={0.3} />
                <XAxis dataKey="label" tick={axis} minTickGap={16} />
                <YAxis tick={axis} width={48} />
                <Tooltip />
                <Area type="monotone" dataKey="value" stroke={color} fill={color} fillOpacity={0.2} />
              </AreaChart>
            ) : (
              <BarChart data={data} margin={{ left: 0, right: 8, top: 4, bottom: 0 }}>
                <CartesianGrid strokeDasharray="3 3" opacity={0.3} />
                <XAxis dataKey="label" tick={axis} minTickGap={8} />
                <YAxis tick={axis} width={36} allowDecimals={false} />
                <Tooltip />
                <Bar dataKey="value" fill={color} radius={[4, 4, 0, 0]} />
              </BarChart>
            )}
          </ResponsiveContainer>
        </div>
      )}
    </Card>
  )
}

export function OperatorDashboardPage() {
  const { t } = useTranslation()
  const api = useApi()
  const partnerId = useOperatorPartner()
  const today = localDayStartUtc(0)
  const tomorrow = localDayStartUtc(1)
  const afterTomorrow = localDayStartUtc(2)

  const pickupsToday = useBookingList('pickups-today', { Status: 'Confirmed', PickupFrom: today, PickupTo: tomorrow })
  const pickupsTomorrow = useBookingList('pickups-tomorrow', { Status: 'Confirmed', PickupFrom: tomorrow, PickupTo: afterTomorrow })
  const returnsToday = useBookingList('returns-today', { Status: 'Active', ReturnFrom: today, ReturnTo: tomorrow })
  const returnsTomorrow = useBookingList('returns-tomorrow', { Status: 'Active', ReturnFrom: tomorrow, ReturnTo: afterTomorrow })
  const toConfirm = useBookingList('to-confirm', { Status: 'PendingConfirmation' })
  const late = useBookingList('late', { OverdueReturn: true })

  const kpis = useQuery({ queryKey: ['op', 'kpis'], queryFn: () => unwrap(api.client.GET('/api/reporting/dashboard')), refetchInterval: 120_000 })
  const payments = useQuery({ queryKey: ['op', 'payments', 'pending'], queryFn: () => unwrap(api.client.GET('/api/payments/operator/payments/pending')) })
  const refunds = useQuery({ queryKey: ['op', 'refunds', 'pending'], queryFn: () => unwrap(api.client.GET('/api/payments/operator/refunds/pending')) })
  const cases = useQuery({ queryKey: ['op', 'damage-cases', 'open'], queryFn: () => unwrap(api.client.GET('/api/inspections/damage-cases')) })
  const documents = useQuery({ queryKey: ['op', 'documents', 'expiring'], queryFn: () => unwrap(api.client.GET('/api/fleet/documents/expiring', { params: { query: { days: 30 } } })) })

  const openCases = (cases.data ?? []).filter((c) => c.status === 'Open' || c.status === 'Estimated')
  const k = kpis.data

  const list = (q: ReturnType<typeof useBookingList>, title: string, time: 'pickup' | 'return', action?: 'handover' | 'return', color?: string) => (
    <Panel title={title} count={q.data?.totalCount} loading={q.isPending} error={q.error} onRetry={() => q.refetch()} color={color}>
      <BookingRows rows={q.data?.items ?? []} time={time} action={action} />
    </Panel>
  )

  return (
    <Stack>
      <Title order={2}>{t('op.dashboard.title')}</Title>
      {!partnerId && <Text c="dimmed">{t('op.common.adminHint')}</Text>}

      {kpis.isError ? (
        <ErrorAlert error={kpis.error} onRetry={() => kpis.refetch()} />
      ) : (
        <SimpleGrid cols={{ base: 1, xs: 2, md: 4 }}>
          <StatTile
            label={t('op.dashboard.kpiRevenue')}
            value={k ? formatMoney(k.revenueThisMonth, k.currency) : '…'}
            hint={k?.revenueChangePercent != null ? t('op.dashboard.kpiRevenueChange', { percent: (k.revenueChangePercent > 0 ? '+' : '') + k.revenueChangePercent.toFixed(1) }) : undefined}
            icon={<IconCash size={20} />}
          />
          <StatTile label={t('op.dashboard.kpiOccupancy')} value={k ? `${k.occupancyTodayPercent.toFixed(0)}%` : '…'} icon={<IconChartBar size={20} />} color="teal" />
          <StatTile label={t('op.dashboard.kpiActive')} value={k?.activeRentals ?? '…'} hint={k ? `${t('op.dashboard.kpiFleet')}: ${k.vehiclesTotal}` : undefined} icon={<IconCar size={20} />} color="grape" />
          <StatTile label={t('op.dashboard.kpiInService')} value={k ? `${k.vehiclesInService} / ${k.vehiclesDamaged}` : '…'} icon={<IconTool size={20} />} color="orange" />
        </SimpleGrid>
      )}

      <SimpleGrid cols={{ base: 1, sm: 2, lg: 4 }}>
        {list(pickupsToday, t('op.dashboard.pickupsToday'), 'pickup', 'handover')}
        {list(returnsToday, t('op.dashboard.returnsToday'), 'return', 'return')}
        {list(pickupsTomorrow, t('op.dashboard.pickupsTomorrow'), 'pickup')}
        {list(returnsTomorrow, t('op.dashboard.returnsTomorrow'), 'return')}
      </SimpleGrid>

      <SimpleGrid cols={{ base: 1, sm: 2, lg: 3 }}>
        {list(toConfirm, t('op.dashboard.toConfirm'), 'pickup', undefined, 'orange')}
        <Panel title={t('op.dashboard.lateReturns')} count={late.data?.totalCount} loading={late.isPending} error={late.error} onRetry={() => late.refetch()} color="red">
          <Stack gap={6}>
            {(late.data?.items ?? []).map((b) => (
              <Group key={b.id} justify="space-between" wrap="nowrap">
                <Anchor component={Link} to={`/staff/bookings/${b.id}`} size="sm">
                  {b.registrationNumber} · {b.customerName}
                </Anchor>
                <Group gap={4} wrap="nowrap">
                  <IconClock size={12} color="var(--mantine-color-red-6)" />
                  <Text size="xs" c="red" fw={600} style={{ whiteSpace: 'nowrap' }}>
                    {t('op.dashboard.hoursLate', { hours: Math.round((Date.now() - Date.parse(b.returnAt)) / 3_600_000) })}
                  </Text>
                </Group>
              </Group>
            ))}
          </Stack>
        </Panel>
        <Panel title={t('op.dashboard.paymentsToConfirm')} count={payments.data?.length} loading={payments.isPending} error={payments.error} onRetry={() => payments.refetch()} color="orange">
          <Stack gap={6}>
            {(payments.data ?? []).map((p) => (
              <Group key={p.id} justify="space-between" wrap="nowrap">
                <Anchor component={Link} to={`/staff/bookings/${p.bookingId}`} size="sm">
                  #{shortId(p.bookingId)} · {t(`paymentMethod.${p.method}`)}
                </Anchor>
                <Text size="sm" fw={600}>
                  {formatMoney(p.amount, p.currency)}
                </Text>
              </Group>
            ))}
            {(refunds.data?.length ?? 0) > 0 && (
              <Anchor component={Link} to="/staff/payments" size="xs">
                {t('op.dashboard.refundsToConfirm')}: {refunds.data?.length}
              </Anchor>
            )}
          </Stack>
        </Panel>
        <Panel title={t('op.dashboard.openDamageCases')} count={openCases.length} loading={cases.isPending} error={cases.error} onRetry={() => cases.refetch()} color="red">
          <Stack gap={6}>
            {openCases.map((c) => (
              <Group key={c.id} justify="space-between" wrap="nowrap">
                <Anchor component={Link} to={c.bookingId ? `/staff/bookings/${c.bookingId}` : '/staff/bookings'} size="sm" lineClamp={1}>
                  {c.description}
                </Anchor>
                <Badge variant="light" color={c.status === 'Open' ? 'orange' : 'blue'}>
                  {t(`op.takeBack.caseStatusName.${c.status}`)}
                </Badge>
              </Group>
            ))}
          </Stack>
        </Panel>
        <Panel title={t('op.dashboard.expiringDocuments')} count={documents.data?.length} loading={documents.isPending} error={documents.error} onRetry={() => documents.refetch()} color="orange">
          <Stack gap={6}>
            {(documents.data ?? []).map((d) => (
              <Group key={`${d.vehicleId}-${d.type}`} justify="space-between" wrap="nowrap">
                <Anchor component={Link} to={`/staff/fleet/${d.vehicleId}`} size="sm">
                  {d.registrationNumber} · {t(`op.documentType.${d.type}`)}
                </Anchor>
                <Text size="xs" c={d.isExpired ? 'red' : d.daysLeft <= 7 ? 'orange' : 'dimmed'}>
                  {d.isExpired ? t('op.dashboard.expired') : t('op.dashboard.daysLeft', { days: d.daysLeft })} · {formatDate(d.expiresOn)}
                </Text>
              </Group>
            ))}
          </Stack>
        </Panel>
      </SimpleGrid>

      <SimpleGrid cols={{ base: 1, lg: 3 }}>
        <SeriesChart metric="Revenue" granularity="Day" days={30} kind="area" title={t('op.dashboard.revenueChart')} />
        <SeriesChart metric="Occupancy" granularity="Day" days={30} kind="area" title={t('op.dashboard.occupancyChart')} />
        <SeriesChart metric="Bookings" granularity="Week" days={84} kind="bar" title={t('op.dashboard.bookingsChart')} />
      </SimpleGrid>
      <Text size="xs" c="dimmed">
        {k && formatDateTime(k.generatedAtUtc)}
      </Text>
    </Stack>
  )
}
