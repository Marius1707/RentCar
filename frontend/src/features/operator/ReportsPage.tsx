import { useState } from 'react'
import { useMutation, useQuery } from '@tanstack/react-query'
import { useTranslation } from 'react-i18next'
import { Alert, Button, Card, Group, List, Select, SimpleGrid, Stack, Table, Text, Title } from '@mantine/core'
import { DatePickerInput } from '@mantine/dates'
import { IconDatabaseCog, IconFileSpreadsheet, IconFileText, IconFileTypeCsv, IconMailForward, IconReportAnalytics } from '@tabler/icons-react'
import dayjs from 'dayjs'
import { useApi } from '../../api/ApiProvider'
import { ApiError } from '../../api/errors'
import { saveBlob, unwrap } from '../../api/http'
import { Empty, ErrorAlert, PageLoader, useNotifyError } from '../../components/feedback'
import { formatDate, formatMoney } from '../../lib/format'
import { useAuth } from '../../auth/AuthProvider'
import { usePartners } from '../admin/common'
import { opKeys, useOperatorPartner } from './common'
import { ConfirmAction } from './components'
import { StatTile } from './components'

export const REPORT_KINDS = ['occupancy', 'revenue', 'maintenance-costs', 'damages', 'extras', 'cancellations', 'weekly-summary'] as const
type ReportKind = (typeof REPORT_KINDS)[number]
type ColumnType = 'Text' | 'Integer' | 'Money' | 'Percent' | 'Number'

/** The JSON form of Reporting's ReportDocument (the same model the PDF / XLSX / CSV exporters receive). */
export interface ReportDocument {
  kind: string
  title: string
  scope: string
  from: string
  to: string
  currency: string
  generatedAtLocal: string
  filters: Record<string, string>
  /** The KPIs with their label and type (kpis is the same as a key → value map). */
  kpiList: { key: string; label: string; value: number; type: ColumnType }[]
  /** Each row and the totals are objects keyed by the column keys. */
  sections: { key: string; title: string; columns: { key: string; title: string; type: ColumnType }[]; rows: Record<string, unknown>[]; totals?: Record<string, unknown> | null }[]
  notes: string[]
}

export function formatCell(value: unknown, type: ColumnType, currency: string): string {
  if (value == null || value === '') return '—'
  switch (type) {
    case 'Money':
      return formatMoney(Number(value), currency)
    case 'Percent':
      return `${Number(value).toFixed(1)}%`
    case 'Number':
      return Number(value).toLocaleString(undefined, { maximumFractionDigits: 2 })
    default:
      return String(value)
  }
}

export function ReportsPage() {
  const { t } = useTranslation()
  const api = useApi()
  const { user } = useAuth()
  const isAdmin = user?.role === 'Admin'
  const scopedPartner = useOperatorPartner()
  const partners = usePartners()
  // An operator: its company. An Admin: a chosen company, or every company (global reports).
  const [chosenPartner, setChosenPartner] = useState<string | null>(scopedPartner)
  const partnerId = isAdmin ? chosenPartner : scopedPartner
  const notifyError = useNotifyError()
  const [kind, setKind] = useState<ReportKind>('revenue')
  const [range, setRange] = useState<[string | null, string | null]>([dayjs().subtract(30, 'day').format('YYYY-MM-DD'), dayjs().format('YYYY-MM-DD')])
  const [locationId, setLocationId] = useState<string | null>(null)
  const [granularity, setGranularity] = useState('Day')
  const [groupBy, setGroupBy] = useState('Vehicle')
  const [submitted, setSubmitted] = useState<string | null>(null)

  const locations = useQuery({
    queryKey: opKeys.locations(partnerId ?? ''),
    queryFn: async () => (await api.client.GET('/api/partners/{partnerId}/locations', { params: { path: { partnerId: partnerId! } } })).data ?? [],
    enabled: !!partnerId,
  })

  const queryString = (format: string) => {
    const q = new URLSearchParams({ format, granularity, groupBy })
    if (isAdmin && partnerId) q.set('partnerId', partnerId)
    if (range[0]) q.set('from', range[0].slice(0, 10))
    if (range[1]) q.set('to', range[1].slice(0, 10))
    if (locationId) q.set('locationId', locationId)
    return `/api/reporting/reports/${kind}?${q}`
  }

  const report = useQuery({
    queryKey: ['op', 'report', submitted],
    queryFn: async () => {
      const response = await api.authFetch(new Request(`${api.baseUrl}${submitted}`))
      if (!response.ok) throw await ApiError.from(response)
      return (await response.json()) as ReportDocument
    },
    enabled: !!submitted,
  })

  const exportFile = useMutation({
    mutationFn: (format: 'pdf' | 'xlsx' | 'csv') => api.download(queryString(format)),
    onSuccess: ({ blob, fileName }) => saveBlob(blob, fileName),
    onError: notifyError,
  })

  const doc = report.data

  return (
    <Stack>
      <Title order={2}>{t('op.reports.title')}</Title>
      <Card withBorder radius="md">
        <Group align="flex-end" wrap="wrap">
          <Select label={t('op.reports.report')} data={REPORT_KINDS.map((k) => ({ value: k, label: t(`op.reports.kind.${k}`) }))} value={kind} onChange={(v) => v && setKind(v as ReportKind)} allowDeselect={false} w={240} />
          <DatePickerInput type="range" label={t('op.reports.period')} value={range} onChange={setRange} valueFormat="DD.MM.YYYY" w={240} />
          {isAdmin && (
            <Select
              label={t('adm.reports.partner')}
              placeholder={t('adm.reports.allPartners')}
              data={(partners.data?.items ?? []).map((p) => ({ value: p.id, label: p.name }))}
              value={chosenPartner}
              onChange={(v) => (setChosenPartner(v), setLocationId(null))}
              clearable
              w={220}
            />
          )}
          <Select label={t('op.reports.location')} placeholder={t('op.common.all')} clearable data={(locations.data ?? []).map((l) => ({ value: l.id, label: l.name }))} value={locationId} onChange={setLocationId} w={200} />
          <Select label={t('op.reports.granularity')} data={['Day', 'Week', 'Month'].map((g) => ({ value: g, label: t(`op.reports.granularityName.${g}`) }))} value={granularity} onChange={(v) => v && setGranularity(v)} allowDeselect={false} w={140} />
          {kind === 'revenue' && (
            <Select label={t('op.reports.groupBy')} data={['Vehicle', 'Class', 'Location'].map((g) => ({ value: g, label: t(`op.reports.groupName.${g}`) }))} value={groupBy} onChange={(v) => v && setGroupBy(v)} allowDeselect={false} w={150} />
          )}
          <Button onClick={() => setSubmitted(queryString('json'))} leftSection={<IconReportAnalytics size={16} />} disabled={!range[0] || !range[1]}>
            {t('op.reports.show')}
          </Button>
        </Group>
        <Group mt="sm" gap="xs">
          <Text size="sm" c="dimmed">
            {t('op.reports.export')}:
          </Text>
          <Button size="xs" variant="default" leftSection={<IconFileText size={14} />} onClick={() => exportFile.mutate('pdf')} loading={exportFile.isPending && exportFile.variables === 'pdf'}>
            {t('op.reports.pdf')}
          </Button>
          <Button size="xs" variant="default" leftSection={<IconFileSpreadsheet size={14} />} onClick={() => exportFile.mutate('xlsx')} loading={exportFile.isPending && exportFile.variables === 'xlsx'}>
            {t('op.reports.excel')}
          </Button>
          <Button size="xs" variant="default" leftSection={<IconFileTypeCsv size={14} />} onClick={() => exportFile.mutate('csv')} loading={exportFile.isPending && exportFile.variables === 'csv'}>
            {t('op.reports.csv')}
          </Button>
        </Group>
      </Card>

      {isAdmin && <AdminReportTools partnerId={partnerId} />}

      {!submitted ? (
        <Empty icon={<IconReportAnalytics />} title={t('op.reports.title')} description={t('op.reports.chooseHint')} />
      ) : report.isError ? (
        <ErrorAlert error={report.error} onRetry={() => report.refetch()} />
      ) : !doc ? (
        <PageLoader />
      ) : (
        <Stack data-testid="report-document">
          <div>
            <Title order={3}>{doc.title}</Title>
            <Text size="sm" c="dimmed">
              {doc.scope} · {formatDate(doc.from)} – {formatDate(doc.to)}
            </Text>
          </div>
          {doc.kpiList.length > 0 && (
            <SimpleGrid cols={{ base: 1, xs: 2, md: 4 }}>
              {doc.kpiList.map((k) => (
                <StatTile key={k.key} label={k.label} value={formatCell(k.value, k.type, doc.currency)} />
              ))}
            </SimpleGrid>
          )}
          {doc.sections.map((section) => (
            <Card key={section.key} withBorder radius="md" p={0}>
              <Title order={5} p="sm">
                {section.title}
              </Title>
              {section.rows.length === 0 ? (
                <Text size="sm" c="dimmed" px="sm" pb="sm">
                  {t('op.common.none')}
                </Text>
              ) : (
                <Table.ScrollContainer minWidth={Math.max(480, section.columns.length * 120)}>
                  <Table striped fz="sm">
                    <Table.Thead>
                      <Table.Tr>
                        {section.columns.map((c) => (
                          <Table.Th key={c.key} ta={c.type === 'Text' ? undefined : 'right'}>
                            {c.title}
                          </Table.Th>
                        ))}
                      </Table.Tr>
                    </Table.Thead>
                    <Table.Tbody>
                      {section.rows.map((row, i) => (
                        <Table.Tr key={i}>
                          {section.columns.map((c) => (
                            <Table.Td key={c.key} ta={c.type === 'Text' ? undefined : 'right'}>
                              {formatCell(row[c.key], c.type, doc.currency)}
                            </Table.Td>
                          ))}
                        </Table.Tr>
                      ))}
                      {section.totals && (
                        <Table.Tr fw={700}>
                          {section.columns.map((c) => (
                            <Table.Td key={c.key} ta={c.type === 'Text' ? undefined : 'right'}>
                              {section.totals![c.key] == null ? '' : formatCell(section.totals![c.key], c.type, doc.currency)}
                            </Table.Td>
                          ))}
                        </Table.Tr>
                      )}
                    </Table.Tbody>
                  </Table>
                </Table.ScrollContainer>
              )}
            </Card>
          ))}
          {doc.notes.length > 0 && (
            <Card withBorder radius="md">
              <Text fw={600} size="sm">
                {t('op.reports.notes')}
              </Text>
              <List size="sm">
                {doc.notes.map((n, i) => (
                  <List.Item key={i}>{n}</List.Item>
                ))}
              </List>
            </Card>
          )}
        </Stack>
      )}
    </Stack>
  )
}

/** Admin: the weekly report e-mail run by hand (idempotent per week) and the rebuild of Reporting's read model. */
function AdminReportTools({ partnerId }: { partnerId: string | null }) {
  const { t } = useTranslation()
  const api = useApi()
  const [weekStart, setWeekStart] = useState<string | null>(dayjs().startOf('week').add(1, 'day').subtract(7, 'day').format('YYYY-MM-DD'))
  const weekly = useMutation({
    mutationFn: () =>
      unwrap(api.client.POST('/api/reporting/scheduled/weekly/run', { params: { query: { weekStart: weekStart ?? undefined, partnerId: partnerId ?? undefined } } })),
  })
  const [rebuilt, setRebuilt] = useState<{ bookings: number; invoices: number; workOrders: number; durationMs: number } | null>(null)

  return (
    <Card withBorder radius="md">
      <Title order={5} mb="sm">
        {t('adm.reports.tools')}
      </Title>
      <SimpleGrid cols={{ base: 1, md: 2 }}>
        <Stack gap="xs">
          <Text size="sm" fw={600}>
            {t('adm.reports.weekly')}
          </Text>
          <Text size="xs" c="dimmed">
            {t('adm.reports.weeklyHint')}
          </Text>
          <Group align="flex-end">
            <DatePickerInput label={t('adm.reports.weekStart')} value={weekStart} onChange={setWeekStart} valueFormat="DD.MM.YYYY" w={170} />
            <Button leftSection={<IconMailForward size={16} />} onClick={() => weekly.mutate()} loading={weekly.isPending} disabled={!weekStart} data-testid="run-weekly">
              {t('adm.reports.runWeekly')}
            </Button>
          </Group>
          {weekly.isError && <ErrorAlert error={weekly.error} />}
          {weekly.data && (
            <Alert color={weekly.data.alreadySent ? 'yellow' : 'teal'}>
              {weekly.data.alreadySent
                ? t('adm.reports.weeklyAlready', { from: formatDate(weekly.data.weekStart), to: formatDate(weekly.data.weekEnd) })
                : t('adm.reports.weeklySent', { reports: weekly.data.reports, recipients: weekly.data.recipients })}
            </Alert>
          )}
        </Stack>
        <Stack gap="xs">
          <Text size="sm" fw={600}>
            {t('adm.reports.rebuild')}
          </Text>
          <Text size="xs" c="dimmed">
            {t('adm.reports.rebuildHint')}
          </Text>
          <Group>
            <ConfirmAction
              label={t('adm.reports.rebuildButton')}
              color="orange"
              leftSection={<IconDatabaseCog size={16} />}
              message={t('adm.reports.rebuildConfirm')}
              onConfirm={async () => setRebuilt(await unwrap(api.client.POST('/api/reporting/projections/rebuild', {})))}
              data-testid="rebuild"
            />
          </Group>
          {rebuilt && (
            <Alert color="teal" data-testid="rebuilt">
              {t('adm.reports.rebuilt', { bookings: rebuilt.bookings, invoices: rebuilt.invoices, workOrders: rebuilt.workOrders, ms: rebuilt.durationMs })}
            </Alert>
          )}
        </Stack>
      </SimpleGrid>
    </Card>
  )
}
