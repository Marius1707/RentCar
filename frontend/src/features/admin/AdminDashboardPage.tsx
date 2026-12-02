import type { ReactNode } from 'react'
import { useQueries, useQuery } from '@tanstack/react-query'
import { useTranslation } from 'react-i18next'
import { Link } from 'react-router'
import { Alert, Anchor, Badge, Card, Group, Loader, SimpleGrid, Stack, Table, Title } from '@mantine/core'
import { IconAlertTriangle, IconCar, IconCarCrash, IconCash, IconChartBar, IconCircleCheck, IconTool } from '@tabler/icons-react'
import { Bar, BarChart, CartesianGrid, Legend, ResponsiveContainer, Tooltip, XAxis, YAxis } from 'recharts'
import { useApi } from '../../api/ApiProvider'
import { unwrap } from '../../api/http'
import { allPartners } from '../../api/partnerScope'
import { ErrorAlert } from '../../components/feedback'
import { formatMoney } from '../../lib/format'
import { StatTile } from '../operator/components'
import { admKeys, usePartners, type DashboardKpis, type HealthReport } from './common'

const COLORS = ['var(--mantine-color-blue-6)', 'var(--mantine-color-teal-6)', 'var(--mantine-color-orange-6)', 'var(--mantine-color-grape-6)', 'var(--mantine-color-red-6)']

function ChartCard({ title, children }: { title: string; children: ReactNode }) {
  return (
    <Card withBorder radius="md">
      <Title order={5} mb="sm">
        {title}
      </Title>
      <div style={{ width: '100%', height: 240 }}>
        <ResponsiveContainer>{children as React.ReactElement}</ResponsiveContainer>
      </div>
    </Card>
  )
}

/** /staff for the Admin: KPIs of the whole platform and of each company, comparisons, alerts. */
export function AdminDashboardPage() {
  const { t } = useTranslation()
  const api = useApi()
  const partners = usePartners()
  const items = partners.data?.items ?? []

  const global = useQuery({
    queryKey: admKeys.kpis(null),
    queryFn: () => unwrap(api.client.GET('/api/reporting/dashboard', allPartners)),
    refetchInterval: 60_000,
  })
  const perPartner = useQueries({
    queries: items.map((p) => ({
      queryKey: admKeys.kpis(p.id),
      queryFn: () => unwrap(api.client.GET('/api/reporting/dashboard', { params: { query: { partnerId: p.id } } })),
      refetchInterval: 60_000,
    })),
  })
  const documents = useQuery({
    queryKey: ['adm', 'documents'],
    queryFn: () => unwrap(api.client.GET('/api/fleet/documents/expiring', { params: { query: { days: 30 } }, ...allPartners })),
  })
  const dues = useQuery({ queryKey: ['adm', 'dues'], queryFn: () => unwrap(api.client.GET('/api/maintenance/due', allPartners)) })
  const outbox = useQuery({ queryKey: admKeys.outbox, queryFn: () => unwrap(api.client.GET('/api/admin/system/outbox', {})), refetchInterval: 30_000 })
  const health = useQuery({
    queryKey: admKeys.health,
    queryFn: async () => (await (await api.authFetch(new Request(`${api.baseUrl}/health`))).json()) as HealthReport,
    refetchInterval: 30_000,
  })

  const k = global.data
  const rows = items.map((p, i) => ({ partner: p, kpis: perPartner[i]?.data as DashboardKpis | undefined }))
  const chart = rows.filter((r) => r.kpis).map((r) => ({
    name: r.partner.name.replace(/ (Demo )?SRL$/, ''),
    revenue: r.kpis!.revenueThisMonth,
    occupancy: Math.round(r.kpis!.occupancyTodayPercent),
    active: r.kpis!.activeRentals,
    service: r.kpis!.vehiclesInService + r.kpis!.vehiclesDamaged,
    cases: r.kpis!.openDamageCases,
  }))
  const expired = (documents.data ?? []).filter((d) => d.isExpired).length
  const overdue = (dues.data ?? []).flatMap((v) => v.dues).filter((d) => d.status === 'Overdue').length
  const deadLettered = (outbox.data ?? []).reduce((sum, o) => sum + o.deadLettered, 0)
  const pending = (outbox.data ?? []).reduce((sum, o) => sum + o.pending, 0)

  return (
    <Stack>
      <Title order={2}>{t('adm.dashboard.title')}</Title>

      {global.isError ? (
        <ErrorAlert error={global.error} onRetry={() => global.refetch()} />
      ) : (
        <SimpleGrid cols={{ base: 2, md: 3, lg: 6 }}>
          <StatTile label={t('adm.dashboard.revenue')} value={k ? formatMoney(k.revenueThisMonth, k.currency) : '…'} hint={k?.revenueChangePercent != null ? t('adm.dashboard.change', { value: k.revenueChangePercent.toFixed(1) }) : undefined} icon={<IconCash size={20} />} />
          <StatTile label={t('adm.dashboard.occupancy')} value={k ? `${Math.round(k.occupancyTodayPercent)}%` : '…'} color="teal" icon={<IconChartBar size={20} />} />
          <StatTile label={t('adm.dashboard.active')} value={k?.activeRentals ?? '…'} hint={k ? t('adm.dashboard.fleet', { count: k.vehiclesTotal }) : undefined} color="grape" icon={<IconCar size={20} />} />
          <StatTile label={t('adm.dashboard.pending')} value={k?.pendingConfirmation ?? '…'} color="yellow" />
          <StatTile label={t('adm.dashboard.inService')} value={k ? `${k.vehiclesInService} / ${k.vehiclesDamaged}` : '…'} color="orange" icon={<IconTool size={20} />} />
          <StatTile label={t('adm.dashboard.cases')} value={k?.openDamageCases ?? '…'} color="red" icon={<IconCarCrash size={20} />} />
        </SimpleGrid>
      )}

      <Card withBorder radius="md" data-testid="platform-alerts">
        <Title order={5} mb="sm">
          {t('adm.dashboard.alerts')}
        </Title>
        <SimpleGrid cols={{ base: 1, sm: 2, lg: 4 }}>
          <Alert
            color={health.data?.status === 'Healthy' ? 'teal' : health.data ? 'red' : 'gray'}
            icon={health.data?.status === 'Healthy' ? <IconCircleCheck /> : <IconAlertTriangle />}
            title={t('adm.dashboard.health')}
          >
            {health.isPending ? <Loader size="xs" /> : health.data ? t(`adm.system.healthStatus.${health.data.status}`) : t('adm.dashboard.unreachable')}{' '}
            <Anchor component={Link} to="/staff/system?tab=health" size="sm">
              {t('adm.dashboard.details')}
            </Anchor>
          </Alert>
          <Alert color={deadLettered > 0 ? 'red' : 'teal'} icon={deadLettered > 0 ? <IconAlertTriangle /> : <IconCircleCheck />} title={t('adm.dashboard.outbox')}>
            {t('adm.dashboard.outboxText', { dead: deadLettered, pending })}{' '}
            <Anchor component={Link} to="/staff/system?tab=outbox" size="sm">
              {t('adm.dashboard.details')}
            </Anchor>
          </Alert>
          <Alert color={expired > 0 ? 'red' : (documents.data?.length ?? 0) > 0 ? 'yellow' : 'teal'} title={t('adm.dashboard.documents')}>
            {t('adm.dashboard.documentsText', { expiring: (documents.data?.length ?? 0) - expired, expired })}
          </Alert>
          <Alert color={overdue > 0 ? 'orange' : 'teal'} title={t('adm.dashboard.dues')}>
            {t('adm.dashboard.duesText', { count: overdue })}{' '}
            <Anchor component={Link} to="/staff/maintenance" size="sm">
              {t('adm.dashboard.details')}
            </Anchor>
          </Alert>
        </SimpleGrid>
      </Card>

      {chart.length > 0 && (
        <SimpleGrid cols={{ base: 1, lg: 2 }}>
          <ChartCard title={t('adm.dashboard.revenueByPartner')}>
            <BarChart data={chart} margin={{ left: 8, right: 8, top: 4, bottom: 0 }}>
              <CartesianGrid strokeDasharray="3 3" opacity={0.3} />
              <XAxis dataKey="name" fontSize={12} />
              <YAxis fontSize={12} width={70} />
              <Tooltip formatter={(v) => formatMoney(Number(v))} />
              <Bar dataKey="revenue" name={t('adm.dashboard.revenue')} fill={COLORS[0]} radius={[4, 4, 0, 0]} />
            </BarChart>
          </ChartCard>
          <ChartCard title={t('adm.dashboard.operationsByPartner')}>
            <BarChart data={chart} margin={{ left: 0, right: 8, top: 4, bottom: 0 }}>
              <CartesianGrid strokeDasharray="3 3" opacity={0.3} />
              <XAxis dataKey="name" fontSize={12} />
              <YAxis fontSize={12} allowDecimals={false} />
              <Tooltip />
              <Legend />
              <Bar dataKey="active" name={t('adm.dashboard.active')} fill={COLORS[3]} radius={[4, 4, 0, 0]} />
              <Bar dataKey="service" name={t('adm.dashboard.inServiceShort')} fill={COLORS[2]} radius={[4, 4, 0, 0]} />
              <Bar dataKey="cases" name={t('adm.dashboard.cases')} fill={COLORS[4]} radius={[4, 4, 0, 0]} />
            </BarChart>
          </ChartCard>
        </SimpleGrid>
      )}

      <Card withBorder radius="md" p={0}>
        <Group justify="space-between" p="sm">
          <Title order={5}>{t('adm.dashboard.byPartner')}</Title>
          {partners.isPending && <Loader size="xs" />}
        </Group>
        <Table.ScrollContainer minWidth={760}>
          <Table striped fz="sm" data-testid="partner-kpis">
            <Table.Thead>
              <Table.Tr>
                <Table.Th>{t('adm.partners.name')}</Table.Th>
                <Table.Th ta="right">{t('adm.dashboard.revenue')}</Table.Th>
                <Table.Th ta="right">{t('adm.dashboard.occupancy')}</Table.Th>
                <Table.Th ta="right">{t('adm.dashboard.active')}</Table.Th>
                <Table.Th ta="right">{t('adm.dashboard.inServiceShort')}</Table.Th>
                <Table.Th ta="right">{t('adm.dashboard.cases')}</Table.Th>
                <Table.Th ta="right">{t('adm.dashboard.documentsShort')}</Table.Th>
              </Table.Tr>
            </Table.Thead>
            <Table.Tbody>
              {rows.map(({ partner, kpis }) => (
                <Table.Tr key={partner.id}>
                  <Table.Td>
                    <Group gap={6} wrap="nowrap">
                      <Anchor component={Link} to={`/staff/partners/${partner.id}`}>
                        {partner.name}
                      </Anchor>
                      {partner.status === 'Suspended' && (
                        <Badge color="red" size="xs">
                          {t('adm.partners.status.Suspended')}
                        </Badge>
                      )}
                    </Group>
                  </Table.Td>
                  <Table.Td ta="right">{kpis ? formatMoney(kpis.revenueThisMonth, kpis.currency) : '…'}</Table.Td>
                  <Table.Td ta="right">{kpis ? `${Math.round(kpis.occupancyTodayPercent)}%` : '…'}</Table.Td>
                  <Table.Td ta="right">{kpis?.activeRentals ?? '…'}</Table.Td>
                  <Table.Td ta="right">{kpis ? kpis.vehiclesInService + kpis.vehiclesDamaged : '…'}</Table.Td>
                  <Table.Td ta="right">{kpis?.openDamageCases ?? '…'}</Table.Td>
                  <Table.Td ta="right">{kpis ? kpis.documentsExpiringSoon + kpis.documentsExpired : '…'}</Table.Td>
                </Table.Tr>
              ))}
            </Table.Tbody>
          </Table>
        </Table.ScrollContainer>
      </Card>
    </Stack>
  )
}
