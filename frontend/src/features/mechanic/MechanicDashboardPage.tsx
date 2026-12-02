import type { ReactNode } from 'react'
import { useQuery } from '@tanstack/react-query'
import { useTranslation } from 'react-i18next'
import { Link } from 'react-router'
import { Anchor, Badge, Card, Group, Loader, SimpleGrid, Stack, Text, Title, UnstyledButton } from '@mantine/core'
import { IconCalendarEvent, IconCarCrash, IconChevronRight, IconClipboardCheck, IconTool } from '@tabler/icons-react'
import { useApi } from '../../api/ApiProvider'
import { unwrap } from '../../api/http'
import { ErrorAlert } from '../../components/feedback'
import { formatMoney } from '../../lib/format'
import { StatTile } from '../operator/components'
import { DUE_COLORS, isOpenOrder, localIsoDate, mechKeys, useFleetIndex, useMe } from './common'
import { AgendaList } from './InspectionsPages'

/** A dashboard box with a title, a count and a "see all" link. */
function Panel({ title, count, to, linkLabel, loading, error, onRetry, children, color = 'blue' }: {
  title: string
  count?: number
  to: string
  linkLabel: string
  loading?: boolean
  error?: unknown
  onRetry?(): void
  children: ReactNode
  color?: string
}) {
  const { t } = useTranslation()
  return (
    <Card withBorder radius="md" padding="md">
      <Group justify="space-between" mb="xs" wrap="nowrap">
        <Group gap="xs" wrap="nowrap">
          <Title order={5}>{title}</Title>
          {loading ? <Loader size="xs" /> : count != null && <Badge color={count > 0 ? color : 'gray'}>{count}</Badge>}
        </Group>
        <Anchor component={Link} to={to} size="sm">
          {linkLabel}
        </Anchor>
      </Group>
      {error != null ? (
        <ErrorAlert error={error} onRetry={onRetry} />
      ) : !loading && count === 0 ? (
        <Text size="sm" c="dimmed">
          {t('mech.common.nothing')}
        </Text>
      ) : (
        <Stack gap={6}>{children}</Stack>
      )}
    </Card>
  )
}

/** A big tappable row that opens a page. */
export function RowLink({ to, children, testId }: { to: string; children: ReactNode; testId?: string }) {
  return (
    <UnstyledButton component={Link} to={to} data-testid={testId} style={{ borderRadius: 8, padding: '10px 8px', border: '1px solid var(--mantine-color-default-border)' }}>
      <Group justify="space-between" wrap="nowrap">
        <div style={{ minWidth: 0, flex: 1 }}>{children}</div>
        <IconChevronRight size={20} color="var(--mantine-color-dimmed)" />
      </Group>
    </UnstyledButton>
  )
}

/** /staff for a mechanic: today's inspections, cases to estimate, my open work orders, dues and cars in service. */
export function MechanicDashboardPage() {
  const { t } = useTranslation()
  const api = useApi()
  const me = useMe()
  const fleet = useFleetIndex()
  const today = localIsoDate()

  const agenda = useQuery({
    queryKey: mechKeys.agenda(today),
    queryFn: () => unwrap(api.client.GET('/api/inspections/agenda', { params: { query: { date: today } } })),
    refetchInterval: 60_000,
  })
  const cases = useQuery({
    queryKey: mechKeys.cases('Open'),
    queryFn: () => unwrap(api.client.GET('/api/inspections/damage-cases', { params: { query: { status: 'Open' } } })),
    refetchInterval: 60_000,
  })
  const orders = useQuery({
    queryKey: mechKeys.orders({ mechanicId: me.userId }),
    queryFn: () => unwrap(api.client.GET('/api/maintenance/work-orders', { params: { query: { mechanicId: me.userId ?? undefined } } })),
    enabled: !!me.userId,
  })
  const dues = useQuery({ queryKey: mechKeys.dues, queryFn: () => unwrap(api.client.GET('/api/maintenance/due', {})) })

  const agendaItems = agenda.data?.items ?? []
  const pending = agendaItems.filter((i) => i.inspectionStatus == null || i.inspectionStatus === 'Draft')
  const myOpen = (orders.data ?? []).filter(isOpenOrder)
  const dueRows = (dues.data ?? []).flatMap((v) => v.dues.filter((d) => d.status !== 'Ok').map((d) => ({ vehicle: v, due: d })))
  dueRows.sort((a, b) => (a.due.status === b.due.status ? 0 : a.due.status === 'Overdue' ? -1 : 1))
  const inService = fleet.list.filter((v) => v.status === 'InService' || v.status === 'Damaged')
  const plate = (id: string) => fleet.index.get(id)

  return (
    <Stack>
      <div>
        <Title order={2}>{t('mech.dashboard.title')}</Title>
        {me.name && (
          <Text c="dimmed" size="sm">
            {t('mech.dashboard.greeting', { name: me.name })}
          </Text>
        )}
      </div>

      <SimpleGrid cols={{ base: 2, md: 4 }}>
        <StatTile label={t('mech.dashboard.todayInspections')} value={agenda.isLoading ? '…' : pending.length} icon={<IconCalendarEvent size={20} />} />
        <StatTile label={t('mech.dashboard.toEstimate')} value={cases.isLoading ? '…' : (cases.data?.length ?? 0)} color="orange" icon={<IconCarCrash size={20} />} />
        <StatTile label={t('mech.dashboard.myOrders')} value={orders.isLoading ? '…' : myOpen.length} color="grape" icon={<IconTool size={20} />} />
        <StatTile label={t('mech.dashboard.dues')} value={dues.isLoading ? '…' : dueRows.length} color="red" icon={<IconClipboardCheck size={20} />} />
      </SimpleGrid>

      <SimpleGrid cols={{ base: 1, md: 2 }}>
        <Panel title={t('mech.dashboard.todayInspections')} count={agendaItems.length} to="/staff/inspections" linkLabel={t('mech.dashboard.allInspections')} loading={agenda.isLoading} error={agenda.error} onRetry={() => agenda.refetch()}>
          <AgendaList items={agendaItems} />
        </Panel>

        <Panel title={t('mech.dashboard.toEstimate')} count={cases.data?.length} to="/staff/damage-cases" linkLabel={t('mech.dashboard.allCases')} loading={cases.isLoading} error={cases.error} onRetry={() => cases.refetch()} color="orange">
          {(cases.data ?? []).slice(0, 6).map((c) => (
            <RowLink key={c.id} to={`/staff/damage-cases/${c.id}`} testId="case-to-estimate">
              <Text size="sm" fw={600} truncate>
                {plate(c.vehicleId)?.registrationNumber ?? t('mech.common.vehicle')} · {c.description}
              </Text>
              <Text size="xs" c="dimmed">
                {t('inspection.severity', { value: c.severity })} · {t('mech.cases.suggested', { amount: formatMoney(c.suggestedCost, c.currency) })}
              </Text>
            </RowLink>
          ))}
        </Panel>

        <Panel title={t('mech.dashboard.myOrders')} count={myOpen.length} to="/staff/work-orders" linkLabel={t('mech.dashboard.allOrders')} loading={orders.isLoading} error={orders.error} onRetry={() => orders.refetch()} color="grape">
          {myOpen.slice(0, 6).map((o) => (
            <RowLink key={o.id} to={`/staff/work-orders/${o.id}`} testId="my-order">
              <Group gap={6} wrap="nowrap">
                <Text size="sm" fw={600} truncate>
                  {o.number} · {o.title}
                </Text>
              </Group>
              <Text size="xs" c="dimmed" truncate>
                {plate(o.vehicleId)?.registrationNumber} · {t('mech.dashboard.step', { step: t(`mech.orders.step.${o.currentStep}`) })}
                {o.waitingFor ? ` · ${o.waitingFor}` : ''}
              </Text>
            </RowLink>
          ))}
        </Panel>

        <Panel title={t('mech.dashboard.dues')} count={dueRows.length} to="/staff/maintenance" linkLabel={t('mech.dashboard.allDues')} loading={dues.isLoading} error={dues.error} onRetry={() => dues.refetch()} color="red">
          {dueRows.slice(0, 6).map(({ vehicle, due }) => (
            <RowLink key={`${vehicle.vehicleId}-${due.taskCode}`} to={`/staff/work-orders/new?vehicleId=${vehicle.vehicleId}&kind=${due.kind}&task=${due.taskCode}`}>
              <Group justify="space-between" wrap="nowrap">
                <Text size="sm" fw={600} truncate>
                  {vehicle.registrationNumber} · {due.taskName}
                </Text>
                <Badge color={DUE_COLORS[due.status]} variant="light" style={{ flexShrink: 0 }}>
                  {t(`mech.maintenance.dueStatus.${due.status}`)}
                </Badge>
              </Group>
              <Text size="xs" c="dimmed">
                {vehicle.vehicle} · {vehicle.mileage.toLocaleString()} km
              </Text>
            </RowLink>
          ))}
        </Panel>

        <Panel title={t('mech.dashboard.inService')} count={inService.length} to="/staff/maintenance?tab=history" linkLabel={t('mech.maintenance.tabHistory')} loading={fleet.isLoading} error={fleet.error} onRetry={() => fleet.refetch()} color="grape">
          {inService.map((v) => (
            <RowLink key={v.id} to={`/staff/maintenance?tab=history&vehicle=${v.id}`}>
              <Group justify="space-between" wrap="nowrap">
                <Text size="sm" fw={600}>
                  {v.registrationNumber} · {v.name}
                </Text>
                <Badge variant="light" color={v.status === 'Damaged' ? 'red' : 'grape'}>
                  {t(`op.vehicleStatus.${v.status}`)}
                </Badge>
              </Group>
            </RowLink>
          ))}
        </Panel>
      </SimpleGrid>
    </Stack>
  )
}
