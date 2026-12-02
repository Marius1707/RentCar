import { useState } from 'react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { useTranslation } from 'react-i18next'
import { Link, useNavigate, useParams, useSearchParams } from 'react-router'
import {
  ActionIcon,
  Alert,
  Anchor,
  Badge,
  Breadcrumbs,
  Button,
  Card,
  Divider,
  Group,
  List,
  NumberInput,
  SegmentedControl,
  Select,
  SimpleGrid,
  Stack,
  Stepper,
  Tabs,
  Text,
  TextInput,
  Textarea,
  Title,
} from '@mantine/core'
import { DateTimePicker } from '@mantine/dates'
import { IconAlertTriangle, IconArrowRight, IconCheck, IconClipboardCheck, IconMinus, IconPlus, IconTrash } from '@tabler/icons-react'
import { useApi } from '../../api/ApiProvider'
import { isApiError } from '../../api/errors'
import { unwrap } from '../../api/http'
import { Empty, ErrorAlert, PageLoader, notifySuccess, useNotifyError } from '../../components/feedback'
import { formatDate, formatDateTime, formatMoney, localToUtcIso } from '../../lib/format'
import { WORK_ORDER_STEPS, isOpenOrder, mechKeys, stepViews, useFleetIndex, useMe, type WorkOrderDto, type WorkOrderKind } from './common'
import { RowLink } from './MechanicDashboardPage'

const STATUS_COLORS: Record<WorkOrderDto['status'], string> = { Open: 'yellow', InProgress: 'blue', Closed: 'teal', Cancelled: 'gray' }
const NEW_KINDS: WorkOrderKind[] = ['Repair', 'ScheduledService', 'TireChange']

function OrderRows({ orders }: { orders: WorkOrderDto[] }) {
  const { t } = useTranslation()
  const fleet = useFleetIndex()
  if (orders.length === 0) return <Empty title={t('mech.orders.empty')} />
  return (
    <Stack gap={6}>
      {orders.map((o) => {
        const v = fleet.index.get(o.vehicleId)
        return (
          <RowLink key={o.id} to={`/staff/work-orders/${o.id}`} testId="work-order-row">
            <Group justify="space-between" wrap="nowrap">
              <Text size="sm" fw={600} truncate>
                {o.number} · {o.title}
              </Text>
              <Badge color={STATUS_COLORS[o.status]} variant="light" style={{ flexShrink: 0 }}>
                {t(`op.workOrderStatus.${o.status}`)}
              </Badge>
            </Group>
            <Text size="xs" c="dimmed" truncate>
              {v ? `${v.registrationNumber} · ` : ''}
              {t(`op.workOrderKind.${o.kind}`)} ·{' '}
              {isOpenOrder(o) ? t('mech.dashboard.step', { step: t(`mech.orders.step.${o.currentStep}`) }) : t('mech.orders.total', { amount: formatMoney(o.totalCost) })}
              {' · '}
              {o.isExternal ? t('mech.orders.external', { name: o.workshopName ?? '' }) : o.mechanicId ? t('mech.orders.internal') : t('mech.orders.unassigned')}
            </Text>
          </RowLink>
        )
      })}
    </Stack>
  )
}

/** /staff/work-orders: my orders, the workshop's open orders, the closed ones. */
export function WorkOrdersPage() {
  const { t } = useTranslation()
  const api = useApi()
  const me = useMe()
  const [params, setParams] = useSearchParams()
  const tab = params.get('tab') ?? (me.role === 'Mechanic' ? 'mine' : 'workshop')
  const query = tab === 'mine' ? { mechanicId: me.userId ?? undefined } : {}
  const orders = useQuery({ queryKey: mechKeys.orders(query), queryFn: () => unwrap(api.client.GET('/api/maintenance/work-orders', { params: { query } })) })
  const shown = (orders.data ?? []).filter((o) => (tab === 'closed' ? !isOpenOrder(o) : isOpenOrder(o)))

  return (
    <Stack>
      <Group justify="space-between">
        <Title order={2}>{t('mech.orders.title')}</Title>
        <Button component={Link} to="/staff/work-orders/new" size="md" leftSection={<IconPlus size={18} />}>
          {t('mech.orders.new')}
        </Button>
      </Group>
      <Tabs value={tab} onChange={(v) => setParams({ tab: v ?? 'mine' }, { replace: true })}>
        <Tabs.List grow>
          {me.role === 'Mechanic' && <Tabs.Tab value="mine">{t('mech.orders.tabMine')}</Tabs.Tab>}
          <Tabs.Tab value="workshop">{t('mech.orders.tabWorkshop')}</Tabs.Tab>
          <Tabs.Tab value="closed">{t('mech.orders.tabClosed')}</Tabs.Tab>
        </Tabs.List>
      </Tabs>
      {orders.isError ? <ErrorAlert error={orders.error} onRetry={() => orders.refetch()} /> : !orders.data ? <PageLoader /> : <OrderRows orders={shown} />}
    </Stack>
  )
}

/** /staff/work-orders/new (?vehicleId=&kind=&task= from a due service). */
export function NewWorkOrderPage() {
  const { t } = useTranslation()
  const api = useApi()
  const navigate = useNavigate()
  const fleet = useFleetIndex()
  const [params] = useSearchParams()
  const task = params.get('task')
  const [kind, setKind] = useState<WorkOrderKind>((params.get('kind') as WorkOrderKind) ?? 'Repair')
  const [vehicleId, setVehicleId] = useState<string | null>(params.get('vehicleId'))
  const [title, setTitle] = useState('')
  const [description, setDescription] = useState('')
  const [start, setStart] = useState<string | null>(null)
  const [hours, setHours] = useState<number | string>('')
  const create = useMutation({
    mutationFn: () =>
      unwrap(
        api.client.POST('/api/maintenance/work-orders', {
          body: {
            kind,
            vehicleId: vehicleId!,
            title: title.trim() || null,
            description: description.trim() || null,
            plannedStart: localToUtcIso(start),
            plannedEnd: null,
            estimatedHours: hours === '' ? null : Number(hours),
            planTaskCode: task,
          },
        }),
      ),
    onSuccess: (o) => {
      notifySuccess(t('mech.orders.created', { number: o.number }))
      navigate(`/staff/work-orders/${o.id}`, { replace: true })
    },
  })

  return (
    <Stack maw={720}>
      <Breadcrumbs>
        <Anchor component={Link} to="/staff/work-orders">
          {t('mech.orders.title')}
        </Anchor>
        <Text>{t('mech.orders.newTitle')}</Text>
      </Breadcrumbs>
      <Title order={2}>{t('mech.orders.newTitle')}</Title>
      <Card withBorder radius="md">
        <Stack>
          <div>
            <Text size="sm" fw={500} mb={4}>
              {t('mech.orders.kind')}
            </Text>
            <SegmentedControl size="md" fullWidth value={kind} onChange={(v) => setKind(v as WorkOrderKind)} data={(NEW_KINDS.includes(kind) ? NEW_KINDS : [...NEW_KINDS, kind]).map((k) => ({ value: k, label: t(`op.workOrderKind.${k}`) }))} />
          </div>
          <Select
            size="md"
            label={t('mech.orders.vehicle')}
            placeholder={t('mech.orders.vehiclePlaceholder')}
            searchable
            data={fleet.list.map((v) => ({ value: v.id, label: `${v.registrationNumber} · ${v.name}` }))}
            value={vehicleId}
            onChange={setVehicleId}
            required
          />
          {task && <Badge variant="light">{t('mech.orders.planTask', { task })}</Badge>}
          <TextInput size="md" label={t('mech.orders.titleLabel')} placeholder={t('mech.orders.titlePlaceholder')} value={title} onChange={(e) => setTitle(e.currentTarget.value)} required={!task} />
          <Textarea label={t('mech.orders.description')} value={description} onChange={(e) => setDescription(e.currentTarget.value)} autosize minRows={2} />
          <SimpleGrid cols={{ base: 1, xs: 2 }}>
            <DateTimePicker size="md" label={t('mech.orders.plannedStart')} value={start} onChange={setStart} clearable valueFormat="DD.MM.YYYY HH:mm" />
            <NumberInput size="md" label={t('mech.orders.estimatedHours')} value={hours} onChange={setHours} min={0.5} step={0.5} decimalScale={1} />
          </SimpleGrid>
          {create.isError && <ErrorAlert error={create.error} />}
          <Button size="lg" fullWidth onClick={() => create.mutate()} loading={create.isPending} disabled={!vehicleId || (!task && !title.trim())} data-testid="create-work-order">
            {t('mech.orders.create')}
          </Button>
        </Stack>
      </Card>
    </Stack>
  )
}

/** The template method's steps as a vertical stepper: done (with the date and the server's note), skipped, current (with what it waits for). */
export function WorkOrderStepper({ order }: { order: WorkOrderDto }) {
  const { t } = useTranslation()
  const views = stepViews(order)
  const finished = !isOpenOrder(order)
  const active = finished ? WORK_ORDER_STEPS.length : Math.max(0, WORK_ORDER_STEPS.indexOf(order.currentStep))
  return (
    <Stepper active={active} orientation="vertical" size="sm" allowNextStepsSelect={false}>
      {views.map(({ step, view, at, note }) => (
        <Stepper.Step
          key={step}
          data-testid="wo-step"
          data-state={view}
          label={t(`mech.orders.step.${step}`)}
          color={view === 'skipped' ? 'gray' : undefined}
          completedIcon={view === 'skipped' ? <IconMinus size={16} /> : <IconCheck size={16} />}
          description={
            view === 'done' ? (
              <>
                {t('mech.orders.stepDone', { date: formatDateTime(at) })}
                {note ? ` · ${note}` : ''}
              </>
            ) : view === 'skipped' ? (
              t('mech.orders.stepSkipped')
            ) : view === 'current' && order.waitingFor ? (
              <Text span size="sm" c="orange" fw={500}>
                {t('mech.orders.waitingFor', { what: order.waitingFor })}
              </Text>
            ) : view === 'current' ? (
              t('mech.orders.stepCurrent')
            ) : undefined
          }
        />
      ))}
    </Stepper>
  )
}

function useOrderAction<TVars>(order: WorkOrderDto, call: (vars: TVars) => Promise<WorkOrderDto>, message?: string) {
  const { t } = useTranslation()
  const queryClient = useQueryClient()
  return useMutation({
    mutationFn: call,
    onSuccess: (updated) => {
      queryClient.setQueryData(mechKeys.order(order.id), updated)
      void queryClient.invalidateQueries({ queryKey: ['mech', 'orders'] })
      notifySuccess(message ?? t('op.common.saved'))
    },
  })
}

function AssignPanel({ order }: { order: WorkOrderDto }) {
  const { t } = useTranslation()
  const api = useApi()
  const me = useMe()
  const [workshopId, setWorkshopId] = useState<string | null>(null)
  const workshops = useQuery({ queryKey: mechKeys.workshops, queryFn: () => unwrap(api.client.GET('/api/maintenance/workshops', {})) })
  const assign = useOrderAction(
    order,
    (body: { workshopId: string | null; mechanicId: string | null }) => unwrap(api.client.PUT('/api/maintenance/work-orders/{id}/assignment', { params: { path: { id: order.id } }, body: { ...body, hourlyRate: null } })),
    t('mech.orders.assigned'),
  )
  return (
    <Stack>
      {me.role === 'Mechanic' && (
        <Button size="lg" fullWidth onClick={() => assign.mutate({ workshopId: null, mechanicId: me.userId })} loading={assign.isPending && !assign.variables?.workshopId} data-testid="take-order">
          {t('mech.orders.takeIt')}
        </Button>
      )}
      <Divider label={t('mech.orders.orExternal')} />
      <Group align="flex-end" wrap="wrap">
        <Select
          size="md"
          label={t('mech.orders.workshop')}
          data={(workshops.data ?? []).filter((w) => w.isActive).map((w) => ({ value: w.id, label: `${w.name} · ${t('mech.maintenance.rate', { amount: formatMoney(w.hourlyRate) })}` }))}
          value={workshopId}
          onChange={setWorkshopId}
          style={{ flex: 1, minWidth: 220 }}
        />
        <Button size="md" variant="light" disabled={!workshopId} onClick={() => assign.mutate({ workshopId, mechanicId: null })} loading={assign.isPending && !!assign.variables?.workshopId}>
          {t('mech.orders.sendToWorkshop')}
        </Button>
      </Group>
      {assign.isError && <ErrorAlert error={assign.error} />}
    </Stack>
  )
}

function DiagnosePanel({ order }: { order: WorkOrderDto }) {
  const { t } = useTranslation()
  const api = useApi()
  const [text, setText] = useState(order.diagnosis ?? '')
  const save = useOrderAction(order, () => unwrap(api.client.PUT('/api/maintenance/work-orders/{id}/diagnosis', { params: { path: { id: order.id } }, body: { diagnosis: text.trim() } })))
  return (
    <Stack>
      <Textarea size="md" label={t('mech.orders.diagnosis')} placeholder={t('mech.orders.diagnosisPlaceholder')} value={text} onChange={(e) => setText(e.currentTarget.value)} autosize minRows={3} />
      {save.isError && <ErrorAlert error={save.error} />}
      <Button size="lg" fullWidth onClick={() => save.mutate(undefined)} loading={save.isPending} disabled={!text.trim()} data-testid="save-diagnosis">
        {t('mech.orders.saveDiagnosis')}
      </Button>
    </Stack>
  )
}

/** The parts table; new parts can be added until the work is done. */
function PartsPanel({ order, editable }: { order: WorkOrderDto; editable: boolean }) {
  const { t } = useTranslation()
  const api = useApi()
  const [name, setName] = useState('')
  const [partNumber, setPartNumber] = useState('')
  const [quantity, setQuantity] = useState<number | string>(1)
  const [price, setPrice] = useState<number | string>('')
  const add = useOrderAction(order, () =>
    unwrap(api.client.POST('/api/maintenance/work-orders/{id}/parts', { params: { path: { id: order.id } }, body: { name: name.trim(), partNumber: partNumber.trim() || null, quantity: Number(quantity), unitPrice: Number(price) } })),
  )
  const remove = useOrderAction(order, (index: number) => unwrap(api.client.DELETE('/api/maintenance/work-orders/{id}/parts/{index}', { params: { path: { id: order.id, index } } })))

  return (
    <Stack gap="sm">
      {order.parts.length === 0 ? (
        <Text size="sm" c="dimmed">
          {t('mech.orders.noParts')}
        </Text>
      ) : (
        order.parts.map((p, i) => (
          <Group key={i} justify="space-between" wrap="nowrap" data-testid="part-row">
            <div>
              <Text size="sm" fw={600}>
                {p.name} {p.partNumber && <Text span size="xs" c="dimmed">({p.partNumber})</Text>}
              </Text>
              <Text size="xs" c="dimmed">
                {p.quantity} × {formatMoney(p.unitPrice)} = {formatMoney(p.total ?? p.quantity * p.unitPrice)}
                {p.reserved && ` · ${t('mech.orders.reserved')}`}
              </Text>
            </div>
            {editable && (
              <ActionIcon size="lg" variant="subtle" color="red" onClick={() => remove.mutate(i)} aria-label={t('mech.orders.removePart')}>
                <IconTrash size={18} />
              </ActionIcon>
            )}
          </Group>
        ))
      )}
      {editable && (
        <Card withBorder padding="sm" radius="sm" bg="var(--mantine-color-default-hover)">
          <SimpleGrid cols={{ base: 1, xs: 2 }} spacing="xs">
            <TextInput size="md" label={t('mech.orders.partName')} value={name} onChange={(e) => setName(e.currentTarget.value)} />
            <TextInput size="md" label={t('mech.orders.partNumber')} value={partNumber} onChange={(e) => setPartNumber(e.currentTarget.value)} />
            <NumberInput size="md" label={t('mech.orders.quantity')} value={quantity} onChange={setQuantity} min={0.01} step={1} decimalScale={2} />
            <NumberInput size="md" label={t('mech.orders.unitPrice')} value={price} onChange={setPrice} min={0} decimalScale={2} suffix=" MDL" thousandSeparator=" " />
          </SimpleGrid>
          {add.isError && <ErrorAlert error={add.error} />}
          <Button
            mt="sm"
            size="md"
            fullWidth
            variant="light"
            leftSection={<IconPlus size={16} />}
            onClick={() => add.mutate(undefined, { onSuccess: () => (setName(''), setPartNumber(''), setQuantity(1), setPrice('')) })}
            loading={add.isPending}
            disabled={!name.trim() || price === '' || Number(quantity) <= 0}
            data-testid="add-part"
          >
            {t('mech.orders.addPart')}
          </Button>
        </Card>
      )}
    </Stack>
  )
}

function WorkPanel({ order }: { order: WorkOrderDto }) {
  const { t } = useTranslation()
  const api = useApi()
  const [hours, setHours] = useState<number | string>(order.laborHours || '')
  const [notes, setNotes] = useState(order.workNotes ?? '')
  // A repair is done only with a description of what was repaired (backend RepairWorkOrder.PerformWorkAsync).
  const notesRequired = order.kind === 'Repair'
  const report = useOrderAction(
    order,
    () => unwrap(api.client.PUT('/api/maintenance/work-orders/{id}/work-report', { params: { path: { id: order.id } }, body: { laborHours: Number(hours), notes: notes.trim() || null } })),
    t('mech.orders.workReported'),
  )
  return (
    <Stack>
      <NumberInput size="lg" label={t('mech.orders.laborHours')} value={hours} onChange={setHours} min={0.5} step={0.5} decimalScale={1} suffix=" h" inputMode="decimal" />
      <Textarea
        label={notesRequired ? t('mech.orders.workNotesRequired') : t('mech.orders.workNotes')}
        required={notesRequired}
        value={notes}
        onChange={(e) => setNotes(e.currentTarget.value)}
        autosize
        minRows={2}
      />
      {report.isError && <ErrorAlert error={report.error} />}
      <Button size="lg" fullWidth onClick={() => report.mutate(undefined)} loading={report.isPending} disabled={!(Number(hours) > 0) || (notesRequired && !notes.trim())} data-testid="report-work">
        {t('mech.orders.reportWork')}
      </Button>
    </Stack>
  )
}

/** What the current step needs, as one panel with big controls. */
function CurrentStepPanel({ order }: { order: WorkOrderDto }) {
  const { t } = useTranslation()
  switch (order.currentStep) {
    case 'ScheduleWorkshop':
      return <AssignPanel order={order} />
    case 'Diagnose':
      return <DiagnosePanel order={order} />
    case 'ReserveParts':
      return (
        <Stack>
          <PartsPanel order={order} editable />
          <Text size="sm" c="dimmed">
            {t('mech.orders.partsNext')}
          </Text>
        </Stack>
      )
    case 'PerformWork':
      return (
        <Stack>
          <WorkPanel order={order} />
          <Text size="xs" c="dimmed">
            {t('mech.orders.partsStillOpen')}
          </Text>
        </Stack>
      )
    case 'QualityCheck':
      return (
        <Stack>
          <Text size="sm">{t('mech.orders.qualityHint')}</Text>
          {order.qualityInspectionId && (
            <Button component={Link} to={`/staff/inspections/${order.qualityInspectionId}?workOrder=${order.id}`} size="lg" fullWidth color="orange" leftSection={<IconClipboardCheck size={18} />} data-testid="open-quality">
              {t('mech.orders.qualityInspection')}
            </Button>
          )}
          <Text size="sm" c="dimmed">
            {t('mech.orders.qualityNext')}
          </Text>
        </Stack>
      )
    case 'Close':
      return <Text size="sm">{t('mech.orders.closeHint')}</Text>
    default:
      return null
  }
}

/** /staff/work-orders/:id — the stepper, the current step's panel, "Continue" (advance), parts and costs. */
export function WorkOrderPage() {
  const { t } = useTranslation()
  const { id = '' } = useParams()
  const api = useApi()
  const queryClient = useQueryClient()
  const notifyError = useNotifyError()
  const fleet = useFleetIndex()
  const order = useQuery({ queryKey: mechKeys.order(id), queryFn: () => unwrap(api.client.GET('/api/maintenance/work-orders/{id}', { params: { path: { id } } })) })
  const advance = useMutation({
    mutationFn: () => unwrap(api.client.POST('/api/maintenance/work-orders/{id}/advance', { params: { path: { id } } })),
    onSuccess: (updated) => {
      queryClient.setQueryData(mechKeys.order(id), updated)
      void queryClient.invalidateQueries({ queryKey: ['mech', 'orders'] })
      notifySuccess(t('mech.orders.advanced'))
    },
    onError: (error) => {
      // A failed quality check is saved by the server (work reopened): show the error and reload the order.
      void queryClient.invalidateQueries({ queryKey: mechKeys.order(id) })
      if (!(isApiError(error) && error.code === 'Maintenance.QualityCheckFailed')) notifyError(error)
    },
  })

  if (order.isError) return <ErrorAlert error={order.error} onRetry={() => order.refetch()} />
  if (!order.data) return <PageLoader />
  const o = order.data
  const v = fleet.index.get(o.vehicleId)
  const open = isOpenOrder(o)
  // The server takes parts until the work is reported (a part added after ReserveParts is reserved at once).
  const partsEditable = open && !o.steps.some((s) => s.step === 'PerformWork')

  return (
    <Stack>
      <Breadcrumbs>
        <Anchor component={Link} to="/staff/work-orders">
          {t('mech.orders.title')}
        </Anchor>
        <Text>{o.number}</Text>
      </Breadcrumbs>
      <div>
        <Group gap="xs">
          <Title order={2}>
            {o.number} · {o.title}
          </Title>
          <Badge color={STATUS_COLORS[o.status]}>{t(`op.workOrderStatus.${o.status}`)}</Badge>
        </Group>
        <Text c="dimmed">
          {v ? `${v.registrationNumber} · ${v.name} · ` : ''}
          {t(`op.workOrderKind.${o.kind}`)} · {o.isExternal ? t('mech.orders.external', { name: o.workshopName ?? '' }) : o.mechanicId ? t('mech.orders.internal') : t('mech.orders.unassigned')}
        </Text>
        {o.description && <Text size="sm">{o.description}</Text>}
      </div>

      {o.status === 'Closed' && (
        <Alert color="teal" icon={<IconCheck />} data-testid="order-closed">
          {t('mech.orders.closed', { date: formatDateTime(o.closedAt) })}
        </Alert>
      )}
      {o.status === 'Cancelled' && <Alert color="gray">{t('mech.orders.cancelled', { reason: o.cancelReason ?? '' })}</Alert>}
      {open && o.currentStep === 'PerformWork' && o.qualityFindings.length > 0 && (
        <Alert color="red" icon={<IconAlertTriangle />} title={t('mech.orders.qualityFailed')} data-testid="quality-failed">
          <List size="sm">
            {o.qualityFindings.map((f) => (
              <List.Item key={f}>{f}</List.Item>
            ))}
          </List>
        </Alert>
      )}

      <SimpleGrid cols={{ base: 1, md: 2 }} spacing="lg">
        <Card withBorder radius="md">
          <WorkOrderStepper order={o} />
        </Card>
        <Stack>
          {open && (
            <Card withBorder radius="md" data-testid="current-step">
              <Title order={5} mb="sm">
                {t(`mech.orders.step.${o.currentStep}`)}
              </Title>
              <CurrentStepPanel order={o} />
              <Divider my="md" />
              <Button size="xl" fullWidth variant="filled" color="teal" rightSection={<IconArrowRight size={18} />} onClick={() => advance.mutate()} loading={advance.isPending} data-testid="advance">
                {t('mech.orders.advance')}
              </Button>
            </Card>
          )}

          {o.currentStep !== 'ReserveParts' && (
            <Card withBorder radius="md">
              <Title order={5} mb="sm">
                {t('mech.orders.parts')}
              </Title>
              <PartsPanel order={o} editable={partsEditable} />
            </Card>
          )}

          {(o.diagnosis || o.workNotes) && (
            <Card withBorder radius="md">
              <Title order={5} mb="xs">
                {t('mech.orders.details')}
              </Title>
              {o.diagnosis && (
                <Text size="sm">
                  <b>{t('mech.orders.diagnosis')}:</b> {o.diagnosis}
                </Text>
              )}
              {o.workNotes && <Text size="sm">{o.workNotes}</Text>}
            </Card>
          )}

          <Card withBorder radius="md">
            <Title order={5} mb="xs">
              {t('mech.orders.costs')}
            </Title>
            <Text size="sm">{t('mech.orders.partsCost', { amount: formatMoney(o.partsCost) })}</Text>
            <Text size="sm">{t('mech.orders.laborCost', { hours: o.laborHours, rate: formatMoney(o.hourlyRate), amount: formatMoney(o.laborCost) })}</Text>
            <Text size="md" fw={700} mt={4}>
              {t('mech.orders.totalCost', { amount: formatMoney(o.totalCost) })}
            </Text>
            <Text size="xs" c="dimmed" mt={4}>
              {t('mech.orders.planned', { date: formatDate(o.plannedStart) })}
            </Text>
          </Card>

          {o.affectedBookings.length > 0 && (
            <Card withBorder radius="md">
              <Title order={5} mb="xs">
                {t('mech.orders.affected')}
              </Title>
              <List size="sm">
                {o.affectedBookings.map((b) => (
                  <List.Item key={b.bookingId}>
                    {formatDateTime(b.pickupAt)} · {b.moved ? t('mech.orders.moved', { vehicle: b.newVehicle ?? '' }) : t('mech.orders.notMoved', { reason: b.reason ?? '' })}
                  </List.Item>
                ))}
              </List>
            </Card>
          )}
        </Stack>
      </SimpleGrid>
    </Stack>
  )
}
