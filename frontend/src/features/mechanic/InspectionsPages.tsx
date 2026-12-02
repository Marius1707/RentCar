import { useState } from 'react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { useTranslation } from 'react-i18next'
import { Link, useNavigate, useParams, useSearchParams } from 'react-router'
import { Alert, Anchor, Badge, Breadcrumbs, Button, Card, Group, Stack, Tabs, Text, Title } from '@mantine/core'
import { DatePickerInput } from '@mantine/dates'
import { IconAlertTriangle, IconArrowLeft, IconCircleCheck, IconDownload } from '@tabler/icons-react'
import { useApi } from '../../api/ApiProvider'
import { saveBlob, unwrap } from '../../api/http'
import { Empty, ErrorAlert, PageLoader, useNotifyError } from '../../components/feedback'
import { formatDateTime, formatTime, shortId } from '../../lib/format'
import type { InspectionDto } from '../operator/common'
import { InspectionEditor } from '../operator/InspectionEditor'
import { KIND_COLORS, localIsoDate, mechKeys, useFleetIndex, useMe, type AgendaItem } from './common'
import { RowLink } from './MechanicDashboardPage'

/** Opens the agenda item's inspection, starting it first for a booking that has none yet. */
function useOpenAgendaItem() {
  const api = useApi()
  const navigate = useNavigate()
  const queryClient = useQueryClient()
  const notifyError = useNotifyError()
  return useMutation({
    mutationFn: async (item: AgendaItem) =>
      item.inspectionId ?? (await unwrap(api.client.POST('/api/inspections', { body: { kind: item.kind, bookingId: item.bookingId, vehicleId: null, reason: null } }))).id,
    onSuccess: (id) => {
      void queryClient.invalidateQueries({ queryKey: ['mech', 'agenda'] })
      navigate(`/staff/inspections/${id}`)
    },
    onError: notifyError,
  })
}

/** The inspections of a day as big rows: kind, time, car, client, and start / continue. */
export function AgendaList({ items }: { items: AgendaItem[] }) {
  const { t } = useTranslation()
  const open = useOpenAgendaItem()
  return (
    <Stack gap={6}>
      {items.map((item) => {
        const done = item.inspectionStatus === 'Completed' || item.inspectionStatus === 'ConfirmedByClient'
        const key = `${item.kind}-${item.bookingId ?? item.inspectionId}`
        return (
          <Card key={key} withBorder padding="sm" radius="sm" data-testid="agenda-item">
            <Group justify="space-between" wrap="nowrap" align="center">
              <div style={{ minWidth: 0 }}>
                <Group gap={6} wrap="nowrap">
                  <Badge color={KIND_COLORS[item.kind]} variant="light">
                    {item.kind === 'Maintenance' ? t('mech.agenda.qualityCheck') : t(`inspection.kind.${item.kind}`)}
                  </Badge>
                  <Text size="sm" fw={700}>
                    {formatTime(item.scheduledAt)}
                  </Text>
                  {item.isOverdue && (
                    <Badge color="red" size="sm">
                      {t('mech.agenda.overdue')}
                    </Badge>
                  )}
                </Group>
                <Text size="sm" fw={600} truncate mt={2}>
                  {item.registrationNumber} · {item.vehicle}
                </Text>
                <Text size="xs" c="dimmed" truncate>
                  {item.customerName ? t('mech.agenda.customer', { name: item.customerName }) : item.reason}
                </Text>
              </div>
              {done ? (
                <Button size="md" variant="light" color="teal" component={Link} to={`/staff/inspections/${item.inspectionId}`} leftSection={<IconCircleCheck size={18} />}>
                  {t('mech.common.done')}
                </Button>
              ) : (
                <Button size="md" onClick={() => open.mutate(item)} loading={open.isPending && open.variables === item} data-testid="agenda-open">
                  {item.inspectionId ? t('mech.common.resume') : t('mech.common.start')}
                </Button>
              )}
            </Group>
          </Card>
        )
      })}
    </Stack>
  )
}

function InspectionRows({ inspections }: { inspections: InspectionDto[] }) {
  const { t } = useTranslation()
  const fleet = useFleetIndex()
  if (inspections.length === 0) return <Empty title={t('mech.inspections.empty')} />
  return (
    <Stack gap={6}>
      {inspections.map((i) => {
        const v = fleet.index.get(i.vehicleId)
        return (
          <RowLink key={i.id} to={`/staff/inspections/${i.id}`}>
            <Group gap={6} wrap="nowrap">
              <Badge color={KIND_COLORS[i.kind]} variant="light">
                {t(`inspection.kind.${i.kind}`)}
              </Badge>
              <Badge color={i.status === 'Draft' ? 'yellow' : 'teal'} variant="dot">
                {t(`inspection.status.${i.status}`)}
              </Badge>
            </Group>
            <Text size="sm" fw={600} mt={2}>
              {v ? `${v.registrationNumber} · ${v.name}` : t('mech.common.unknownVehicle')}
            </Text>
            <Text size="xs" c="dimmed">
              {t('mech.inspections.startedAt', { date: formatDateTime(i.startedAt) })} · {t('mech.inspections.damages', { count: i.damageCount })}
            </Text>
          </RowLink>
        )
      })}
    </Stack>
  )
}

/** /staff/inspections: the day's agenda, my inspections, the ones still in progress. */
export function MechanicInspectionsPage() {
  const { t } = useTranslation()
  const api = useApi()
  const me = useMe()
  const [params, setParams] = useSearchParams()
  const tab = params.get('tab') ?? 'today'
  const [date, setDate] = useState<string | null>(params.get('date') ?? localIsoDate())

  const agenda = useQuery({
    queryKey: mechKeys.agenda(date ?? ''),
    queryFn: () => unwrap(api.client.GET('/api/inspections/agenda', { params: { query: { date: date ?? undefined } } })),
    enabled: tab === 'today' && !!date,
  })
  const filters = tab === 'mine' ? { inspectorId: me.userId ?? undefined } : { status: 'Draft' as const }
  const list = useQuery({
    queryKey: mechKeys.inspections(filters),
    queryFn: () => unwrap(api.client.GET('/api/inspections', { params: { query: filters } })),
    enabled: tab !== 'today',
  })

  return (
    <Stack>
      <Title order={2}>{t('mech.inspections.title')}</Title>
      <Tabs value={tab} onChange={(v) => setParams(v === 'today' ? {} : { tab: v ?? 'today' }, { replace: true })}>
        <Tabs.List grow>
          <Tabs.Tab value="today">{t('mech.inspections.tabToday')}</Tabs.Tab>
          <Tabs.Tab value="mine">{t('mech.inspections.tabMine')}</Tabs.Tab>
          <Tabs.Tab value="draft">{t('mech.inspections.tabDraft')}</Tabs.Tab>
        </Tabs.List>
      </Tabs>
      {tab === 'today' ? (
        <>
          <DatePickerInput label={t('mech.agenda.date')} value={date} onChange={setDate} valueFormat="DD.MM.YYYY" size="md" maw={240} />
          {agenda.isError ? (
            <ErrorAlert error={agenda.error} onRetry={() => agenda.refetch()} />
          ) : !agenda.data ? (
            <PageLoader />
          ) : agenda.data.items.length === 0 ? (
            <Empty title={t('mech.agenda.empty')} />
          ) : (
            <AgendaList items={agenda.data.items} />
          )}
        </>
      ) : list.isError ? (
        <ErrorAlert error={list.error} onRetry={() => list.refetch()} />
      ) : !list.data ? (
        <PageLoader />
      ) : (
        <InspectionRows inspections={list.data} />
      )}
    </Stack>
  )
}

/** /staff/inspections/:id — the tablet form of one inspection (?workOrder= brings the mechanic back to the work order). */
export function StaffInspectionPage() {
  const { t } = useTranslation()
  const { id = '' } = useParams()
  const [params] = useSearchParams()
  const workOrderId = params.get('workOrder')
  const api = useApi()
  const queryClient = useQueryClient()
  const notifyError = useNotifyError()
  const fleet = useFleetIndex()
  const inspection = useQuery({ queryKey: mechKeys.inspection(id), queryFn: () => unwrap(api.client.GET('/api/inspections/{id}', { params: { path: { id } } })) })
  const pdf = useMutation({ mutationFn: () => api.download(`/api/inspections/${id}/pdf`), onSuccess: ({ blob, fileName }) => saveBlob(blob, fileName), onError: notifyError })

  if (inspection.isError) return <ErrorAlert error={inspection.error} onRetry={() => inspection.refetch()} />
  if (!inspection.data) return <PageLoader />
  const i = inspection.data
  const v = fleet.index.get(i.vehicleId)
  const onChange = (updated: InspectionDto) => {
    queryClient.setQueryData(mechKeys.inspection(id), updated)
    void queryClient.invalidateQueries({ queryKey: ['mech', 'agenda'] })
    void queryClient.invalidateQueries({ queryKey: ['mech', 'inspections'] })
    void queryClient.invalidateQueries({ queryKey: ['mech', 'cases'] }) // completing a return opens the damage cases
  }
  const newDamages = i.damages.filter((d) => d.isNew).length
  const completed = i.status !== 'Draft'
  const back = workOrderId ? `/staff/work-orders/${workOrderId}` : '/staff'

  return (
    <Stack>
      <Breadcrumbs>
        <Anchor component={Link} to="/staff/inspections">
          {t('mech.inspections.title')}
        </Anchor>
        <Text>{shortId(i.id)}</Text>
      </Breadcrumbs>
      <Group justify="space-between" align="flex-start">
        <div>
          <Group gap="xs">
            <Title order={2}>{i.kind === 'Maintenance' ? t('mech.agenda.qualityCheck') : t('mech.inspections.pageTitle', { kind: t(`inspection.kind.${i.kind}`).toLowerCase() })}</Title>
            <Badge color={completed ? 'teal' : 'yellow'}>{t(`inspection.status.${i.status}`)}</Badge>
          </Group>
          <Text c="dimmed">
            {v ? `${v.registrationNumber} · ${v.name}` : t('mech.common.unknownVehicle')}
            {i.bookingId ? ` · ${t('mech.inspections.booking', { id: shortId(i.bookingId) })}` : ''}
          </Text>
          {i.reason && (
            <Text size="sm" c="dimmed">
              {t('mech.inspections.reason', { reason: i.reason })}
            </Text>
          )}
        </div>
        {completed && (
          <Button variant="default" leftSection={<IconDownload size={16} />} onClick={() => pdf.mutate()} loading={pdf.isPending}>
            {t('mech.inspections.pdf')}
          </Button>
        )}
      </Group>

      {completed && (
        <Alert color={newDamages > 0 ? 'orange' : 'teal'} icon={newDamages > 0 ? <IconAlertTriangle /> : <IconCircleCheck />} data-testid="inspection-completed">
          <Stack gap="xs">
            <Text size="sm">{newDamages > 0 && i.kind === 'Return' ? t('mech.inspections.completedNew', { count: newDamages }) : t('mech.inspections.completed')}</Text>
            <Group>
              {newDamages > 0 && i.kind === 'Return' && (
                <Button component={Link} to="/staff/damage-cases" size="md" color="orange">
                  {t('mech.inspections.toCases')}
                </Button>
              )}
              <Button component={Link} to={back} size="md" variant="light" leftSection={<IconArrowLeft size={16} />}>
                {workOrderId ? t('mech.inspections.backToOrder') : t('mech.inspections.backToDashboard')}
              </Button>
            </Group>
          </Stack>
        </Alert>
      )}

      <InspectionEditor
        inspection={i}
        damagesTitle={i.kind === 'Pickup' ? t('op.handover.existingDamages') : t('op.takeBack.damages')}
        completeLabel={i.kind === 'Return' ? t('op.takeBack.completeInspection') : i.kind === 'Maintenance' ? t('mech.inspections.completeQuality') : t('mech.inspections.completeGeneric')}
        onChange={onChange}
      />

      {!completed && workOrderId && (
        <Button component={Link} to={back} variant="subtle" leftSection={<IconArrowLeft size={16} />}>
          {t('mech.inspections.backToOrder')}
        </Button>
      )}
    </Stack>
  )
}
