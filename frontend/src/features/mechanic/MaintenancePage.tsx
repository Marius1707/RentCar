import { useState } from 'react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { useTranslation } from 'react-i18next'
import { Link, useSearchParams } from 'react-router'
import { ActionIcon, Alert, Anchor, Badge, Button, Card, Group, List, Modal, NumberInput, Select, SimpleGrid, Stack, Switch, Tabs, Text, TextInput, Title } from '@mantine/core'
import { IconAlertTriangle, IconMail, IconPencil, IconPhone, IconPlus, IconTrash } from '@tabler/icons-react'
import { useApi } from '../../api/ApiProvider'
import { unwrap } from '../../api/http'
import { Empty, ErrorAlert, PageLoader, notifySuccess } from '../../components/feedback'
import { formatDate, formatMoney } from '../../lib/format'
import { StatTile } from '../operator/components'
import { DUE_COLORS, mechKeys, useFleetIndex, useMe, type PlanDto, type ServiceDue, type VehicleDueDto, type WorkOrderKind, type WorkshopDto } from './common'
import { RowLink } from './MechanicDashboardPage'

const STATUS_ORDER = { Overdue: 0, DueSoon: 1, Ok: 2 } as const

function DueLine({ due }: { due: ServiceDue }) {
  const { t } = useTranslation()
  const km = due.kmLeft == null ? null : due.kmLeft >= 0 ? t('mech.maintenance.kmLeft', { km: due.kmLeft.toLocaleString() }) : t('mech.maintenance.kmOver', { km: (-due.kmLeft).toLocaleString() })
  const days = due.daysLeft == null ? null : due.daysLeft >= 0 ? t('mech.maintenance.daysLeft', { days: due.daysLeft }) : t('mech.maintenance.daysOver', { days: -due.daysLeft })
  return (
    <Text size="xs" c="dimmed">
      {[km, days].filter(Boolean).join(' · ')} · {t('mech.maintenance.lastDone', { date: formatDate(due.lastDoneOn), km: due.lastMileage.toLocaleString() })}
    </Text>
  )
}

function DuesTab() {
  const { t } = useTranslation()
  const api = useApi()
  const [showAll, setShowAll] = useState(false)
  const dues = useQuery({ queryKey: mechKeys.dues, queryFn: () => unwrap(api.client.GET('/api/maintenance/due', {})) })
  if (dues.isError) return <ErrorAlert error={dues.error} onRetry={() => dues.refetch()} />
  if (!dues.data) return <PageLoader />
  const worst = (v: VehicleDueDto) => Math.min(...v.dues.map((d) => STATUS_ORDER[d.status]), 2)
  const vehicles = dues.data.filter((v) => showAll || v.dues.some((d) => d.status !== 'Ok')).sort((a, b) => worst(a) - worst(b))

  return (
    <Stack>
      <Switch size="md" label={t('mech.maintenance.showAll')} checked={showAll} onChange={(e) => setShowAll(e.currentTarget.checked)} />
      {vehicles.length === 0 && <Empty title={t('mech.maintenance.noDues')} />}
      {vehicles.map((v) => (
        <Card key={v.vehicleId} withBorder radius="md" data-testid="due-vehicle">
          <Group justify="space-between" mb="xs">
            <div>
              <Text fw={700}>
                {v.registrationNumber} · {v.vehicle}
              </Text>
              <Text size="xs" c="dimmed">
                {v.mileage.toLocaleString()} km
              </Text>
            </div>
            <Anchor component={Link} to={`/staff/maintenance?tab=history&vehicle=${v.vehicleId}`} size="sm">
              {t('mech.maintenance.tabHistory')}
            </Anchor>
          </Group>
          <Stack gap="xs">
            {v.dues
              .filter((d) => showAll || d.status !== 'Ok')
              .map((d) => (
                <Group key={d.taskCode} justify="space-between" wrap="nowrap">
                  <div style={{ minWidth: 0 }}>
                    <Group gap={6}>
                      <Text size="sm" fw={600}>
                        {d.taskName}
                      </Text>
                      <Badge size="sm" color={DUE_COLORS[d.status]} variant="light">
                        {t(`mech.maintenance.dueStatus.${d.status}`)}
                      </Badge>
                    </Group>
                    <DueLine due={d} />
                  </div>
                  {d.status !== 'Ok' && (
                    <Button component={Link} to={`/staff/work-orders/new?vehicleId=${v.vehicleId}&kind=${d.kind}&task=${d.taskCode}`} size="sm" variant="light" leftSection={<IconPlus size={14} />} style={{ flexShrink: 0 }}>
                      {t('mech.maintenance.createOrder')}
                    </Button>
                  )}
                </Group>
              ))}
          </Stack>
        </Card>
      ))}
    </Stack>
  )
}

function HistoryTab({ vehicleId, onVehicle }: { vehicleId: string | null; onVehicle(id: string | null): void }) {
  const { t } = useTranslation()
  const api = useApi()
  const fleet = useFleetIndex()
  const orders = useQuery({
    queryKey: mechKeys.orders({ vehicleId }),
    queryFn: () => unwrap(api.client.GET('/api/maintenance/work-orders', { params: { query: { vehicleId: vehicleId! } } })),
    enabled: !!vehicleId,
  })
  const costs = useQuery({
    queryKey: mechKeys.costs(vehicleId ?? ''),
    queryFn: () => unwrap(api.client.GET('/api/maintenance/vehicles/{vehicleId}/costs', { params: { path: { vehicleId: vehicleId! } } })),
    enabled: !!vehicleId,
  })

  return (
    <Stack>
      <Select
        size="md"
        label={t('mech.maintenance.chooseVehicle')}
        searchable
        data={fleet.list.map((v) => ({ value: v.id, label: `${v.registrationNumber} · ${v.name}` }))}
        value={vehicleId}
        onChange={onVehicle}
        maw={420}
      />
      {vehicleId && costs.data && (
        <Card withBorder radius="md">
          <Title order={5} mb="sm">
            {t('mech.maintenance.costs12')}
          </Title>
          <SimpleGrid cols={{ base: 1, xs: 3 }}>
            <StatTile label={t('mech.maintenance.maintenanceCost')} value={formatMoney(costs.data.maintenanceCost, costs.data.currency)} color="orange" />
            <StatTile label={t('mech.maintenance.revenue')} value={formatMoney(costs.data.revenue, costs.data.currency)} color="teal" />
            <StatTile label={t('mech.maintenance.ratio')} value={costs.data.costToRevenuePercent == null ? '—' : `${costs.data.costToRevenuePercent.toFixed(1)}%`} />
          </SimpleGrid>
          {costs.data.considerSelling && (
            <Alert mt="sm" color="red" icon={<IconAlertTriangle />}>
              {t('mech.maintenance.considerSelling')}
            </Alert>
          )}
          {Object.keys(costs.data.costByKind).length > 0 && (
            <>
              <Text size="sm" fw={600} mt="sm">
                {t('mech.maintenance.byKind')}
              </Text>
              <List size="sm">
                {Object.entries(costs.data.costByKind).map(([kind, amount]) => (
                  <List.Item key={kind}>
                    {t(`op.workOrderKind.${kind}`)}: {formatMoney(amount, costs.data!.currency)}
                  </List.Item>
                ))}
              </List>
            </>
          )}
        </Card>
      )}
      {vehicleId && costs.isError && <ErrorAlert error={costs.error} />}
      {vehicleId &&
        (orders.isError ? (
          <ErrorAlert error={orders.error} onRetry={() => orders.refetch()} />
        ) : !orders.data ? (
          <PageLoader />
        ) : (
          <Card withBorder radius="md">
            <Title order={5} mb="sm">
              {t('mech.maintenance.orders', { count: orders.data.length })}
            </Title>
            {orders.data.length === 0 ? (
              <Text size="sm" c="dimmed">
                {t('mech.orders.empty')}
              </Text>
            ) : (
              <Stack gap={6}>
                {orders.data.map((o) => (
                  <RowLink key={o.id} to={`/staff/work-orders/${o.id}`}>
                    <Group justify="space-between" wrap="nowrap">
                      <Text size="sm" fw={600} truncate>
                        {o.number} · {o.title}
                      </Text>
                      <Badge variant="light">{t(`op.workOrderStatus.${o.status}`)}</Badge>
                    </Group>
                    <Text size="xs" c="dimmed">
                      {t(`op.workOrderKind.${o.kind}`)} · {formatDate(o.closedAt ?? o.plannedStart)} · {formatMoney(o.totalCost)}
                    </Text>
                  </RowLink>
                ))}
              </Stack>
            )}
          </Card>
        ))}
    </Stack>
  )
}

/** Operator / Admin: create or edit an external workshop of the company. */
function WorkshopDialog({ workshop, partnerId, onClose }: { workshop: WorkshopDto | null; partnerId: string; onClose(): void }) {
  const { t } = useTranslation()
  const api = useApi()
  const queryClient = useQueryClient()
  const [form, setForm] = useState({
    name: workshop?.name ?? '',
    contactPerson: workshop?.contactPerson ?? '',
    phone: workshop?.phone ?? '',
    email: workshop?.email ?? '',
    address: workshop?.address ?? '',
    specialties: workshop?.specialties ?? '',
    hourlyRate: (workshop?.hourlyRate ?? 300) as number | string,
    isActive: workshop?.isActive ?? true,
  })
  const text = (key: 'name' | 'contactPerson' | 'phone' | 'email' | 'address' | 'specialties') => (e: React.ChangeEvent<HTMLInputElement>) => {
    const value = e.currentTarget.value
    setForm((f) => ({ ...f, [key]: value }))
  }
  const save = useMutation({
    mutationFn: () => {
      const body = {
        name: form.name.trim(),
        contactPerson: form.contactPerson.trim() || null,
        phone: form.phone.trim() || null,
        email: form.email.trim() || null,
        address: form.address.trim() || null,
        specialties: form.specialties.trim() || null,
        hourlyRate: Number(form.hourlyRate),
        isActive: form.isActive,
      }
      return workshop
        ? unwrap(api.client.PUT('/api/maintenance/workshops/{workshopId}', { params: { path: { workshopId: workshop.id } }, body }))
        : unwrap(api.client.POST('/api/maintenance/partners/{partnerId}/workshops', { params: { path: { partnerId } }, body }))
    },
    onSuccess: () => {
      void queryClient.invalidateQueries({ queryKey: mechKeys.workshops })
      notifySuccess(t('op.common.saved'))
      onClose()
    },
  })
  return (
    <Modal opened onClose={onClose} title={workshop ? t('mech.maintenance.editWorkshop') : t('mech.maintenance.newWorkshop')} size="lg">
      <Stack>
        <SimpleGrid cols={{ base: 1, sm: 2 }}>
          <TextInput label={t('mech.maintenance.workshopName')} value={form.name} onChange={text('name')} required data-autofocus />
          <NumberInput label={t('mech.maintenance.hourlyRate')} value={form.hourlyRate} onChange={(v) => setForm((f) => ({ ...f, hourlyRate: v }))} min={0} suffix=" MDL" required />
          <TextInput label={t('mech.maintenance.contactPerson')} value={form.contactPerson} onChange={text('contactPerson')} />
          <TextInput label={t('mech.maintenance.phone')} value={form.phone} onChange={text('phone')} />
          <TextInput label={t('mech.maintenance.email')} value={form.email} onChange={text('email')} />
          <TextInput label={t('mech.maintenance.address')} value={form.address} onChange={text('address')} />
        </SimpleGrid>
        <TextInput label={t('mech.maintenance.specialties')} value={form.specialties} onChange={text('specialties')} />
        <Switch label={t('op.common.active')} checked={form.isActive} onChange={(e) => {
          const checked = e.currentTarget.checked
          setForm((f) => ({ ...f, isActive: checked }))
        }} />
        {save.isError && <ErrorAlert error={save.error} />}
        <Button onClick={() => save.mutate()} loading={save.isPending} disabled={!form.name.trim() || form.hourlyRate === ''} data-testid="save-workshop">
          {t('app.save')}
        </Button>
      </Stack>
    </Modal>
  )
}

function WorkshopsTab() {
  const { t } = useTranslation()
  const api = useApi()
  const me = useMe()
  const canEdit = me.role === 'Operator' || me.role === 'Admin'
  const [editing, setEditing] = useState<WorkshopDto | 'new' | null>(null)
  const workshops = useQuery({ queryKey: mechKeys.workshops, queryFn: () => unwrap(api.client.GET('/api/maintenance/workshops', {})) })
  if (workshops.isError) return <ErrorAlert error={workshops.error} onRetry={() => workshops.refetch()} />
  if (!workshops.data) return <PageLoader />
  return (
    <Stack>
      {canEdit && (
        <Group justify="flex-end">
          {me.partnerId ? (
            <Button leftSection={<IconPlus size={16} />} onClick={() => setEditing('new')}>
              {t('mech.maintenance.newWorkshop')}
            </Button>
          ) : (
            <Text size="sm" c="dimmed">
              {t('mech.maintenance.choosePartner')}
            </Text>
          )}
        </Group>
      )}
      {workshops.data.length === 0 ? (
        <Empty title={t('mech.maintenance.workshopsEmpty')} />
      ) : (
        <SimpleGrid cols={{ base: 1, sm: 2 }}>
          {workshops.data.map((w) => (
            <Card key={w.id} withBorder radius="md" data-testid="workshop">
              <Group justify="space-between">
                <Text fw={700}>{w.name}</Text>
                <Group gap="xs">
                  {!w.isActive && <Badge color="gray">{t('mech.maintenance.inactive')}</Badge>}
                  {canEdit && (
                    <ActionIcon variant="subtle" onClick={() => setEditing(w)} aria-label={t('mech.maintenance.editWorkshop')}>
                      <IconPencil size={16} />
                    </ActionIcon>
                  )}
                </Group>
              </Group>
              <Text size="sm">{t('mech.maintenance.rate', { amount: formatMoney(w.hourlyRate) })}</Text>
              {w.specialties && (
                <Text size="sm" c="dimmed">
                  {w.specialties}
                </Text>
              )}
              {w.address && <Text size="sm">{w.address}</Text>}
              <Group gap="xs" mt="xs">
                {w.contactPerson && <Text size="sm">{w.contactPerson}</Text>}
                {w.phone && (
                  <Button component="a" href={`tel:${w.phone}`} size="sm" variant="light" leftSection={<IconPhone size={14} />}>
                    {w.phone}
                  </Button>
                )}
                {w.email && (
                  <Button component="a" href={`mailto:${w.email}`} size="sm" variant="subtle" leftSection={<IconMail size={14} />}>
                    {w.email}
                  </Button>
                )}
              </Group>
            </Card>
          ))}
        </SimpleGrid>
      )}
      {editing && (me.partnerId || editing !== 'new') && (
        <WorkshopDialog workshop={editing === 'new' ? null : editing} partnerId={editing === 'new' ? me.partnerId! : editing.partnerId} onClose={() => setEditing(null)} />
      )}
    </Stack>
  )
}

type TaskRow = { code: string; name: string; kind: WorkOrderKind; intervalKm: number | string; intervalMonths: number | string; estimatedHours: number | string }
type Scope = 'fleet' | 'class' | 'model' | 'vehicle'

/** Operator / Admin: a maintenance plan — its scope (fleet, class, make + model, one vehicle) and its tasks ("X km OR Y months"). */
function PlanDialog({ plan, partnerId, onClose }: { plan: PlanDto | null; partnerId: string; onClose(): void }) {
  const { t } = useTranslation()
  const api = useApi()
  const queryClient = useQueryClient()
  const fleet = useFleetIndex()
  const [name, setName] = useState(plan?.name ?? '')
  const [scope, setScope] = useState<Scope>(plan?.vehicleId ? 'vehicle' : plan?.model ? 'model' : plan?.vehicleClass ? 'class' : 'fleet')
  const [vehicleId, setVehicleId] = useState<string | null>(plan?.vehicleId ?? null)
  const [make, setMake] = useState(plan?.make ?? '')
  const [model, setModel] = useState(plan?.model ?? '')
  const [vehicleClass, setVehicleClass] = useState<PlanDto['vehicleClass']>(plan?.vehicleClass ?? 'Economy')
  const [isActive, setIsActive] = useState(plan?.isActive ?? true)
  const [tasks, setTasks] = useState<TaskRow[]>(
    plan?.tasks.map((x) => ({ code: x.code, name: x.name, kind: x.kind, intervalKm: x.intervalKm ?? '', intervalMonths: x.intervalMonths ?? '', estimatedHours: x.estimatedHours })) ?? [
      { code: 'OIL', name: '', kind: 'ScheduledService', intervalKm: 15000, intervalMonths: 12, estimatedHours: 1.5 },
    ],
  )
  const setTask = (i: number, patch: Partial<TaskRow>) => setTasks((all) => all.map((x, j) => (j === i ? { ...x, ...patch } : x)))
  const save = useMutation({
    mutationFn: () => {
      const body = {
        name: name.trim(),
        vehicleId: scope === 'vehicle' ? vehicleId : null,
        make: scope === 'model' ? make.trim() || null : null,
        model: scope === 'model' ? model.trim() || null : null,
        vehicleClass: scope === 'class' ? vehicleClass : null,
        tasks: tasks.map((x) => ({
          code: x.code.trim().toUpperCase(),
          name: x.name.trim(),
          kind: x.kind,
          intervalKm: x.intervalKm === '' ? null : Number(x.intervalKm),
          intervalMonths: x.intervalMonths === '' ? null : Number(x.intervalMonths),
          estimatedHours: Number(x.estimatedHours) || 1,
          parts: null,
        })),
        startsOn: plan?.startsOn,
        isActive,
      }
      return plan
        ? unwrap(api.client.PUT('/api/maintenance/plans/{planId}', { params: { path: { planId: plan.id } }, body }))
        : unwrap(api.client.POST('/api/maintenance/partners/{partnerId}/plans', { params: { path: { partnerId } }, body }))
    },
    onSuccess: () => {
      void queryClient.invalidateQueries({ queryKey: mechKeys.plans })
      void queryClient.invalidateQueries({ queryKey: mechKeys.dues })
      notifySuccess(t('op.common.saved'))
      onClose()
    },
  })
  const valid = name.trim() && tasks.length > 0 && tasks.every((x) => x.code.trim() && x.name.trim() && (x.intervalKm !== '' || x.intervalMonths !== '')) && (scope !== 'vehicle' || vehicleId) && (scope !== 'model' || (make.trim() && model.trim()))

  return (
    <Modal opened onClose={onClose} title={plan ? t('mech.maintenance.editPlan') : t('mech.maintenance.newPlan')} size="xl">
      <Stack>
        <SimpleGrid cols={{ base: 1, sm: 2 }}>
          <TextInput label={t('mech.maintenance.planName')} value={name} onChange={(e) => setName(e.currentTarget.value)} required data-autofocus />
          <Select
            label={t('mech.maintenance.scope')}
            data={(['fleet', 'class', 'model', 'vehicle'] as Scope[]).map((s) => ({ value: s, label: t(`mech.maintenance.scopeName.${s}`) }))}
            value={scope}
            onChange={(v) => v && setScope(v as Scope)}
            allowDeselect={false}
          />
          {scope === 'class' && (
            <Select label={t('mech.maintenance.class')} data={(['Economy', 'Compact', 'Suv', 'Premium', 'Van'] as const).map((c) => ({ value: c, label: t(`vehicleClass.${c}`) }))} value={vehicleClass} onChange={(v) => v && setVehicleClass(v as PlanDto['vehicleClass'])} allowDeselect={false} />
          )}
          {scope === 'vehicle' && (
            <Select label={t('mech.orders.vehicle')} searchable data={fleet.list.map((v) => ({ value: v.id, label: `${v.registrationNumber} · ${v.name}` }))} value={vehicleId} onChange={setVehicleId} />
          )}
          {scope === 'model' && (
            <Group grow>
              <TextInput label={t('mech.maintenance.make')} value={make} onChange={(e) => setMake(e.currentTarget.value)} />
              <TextInput label={t('mech.maintenance.model')} value={model} onChange={(e) => setModel(e.currentTarget.value)} />
            </Group>
          )}
        </SimpleGrid>
        <Text fw={600} size="sm">
          {t('mech.maintenance.tasks')}
        </Text>
        {tasks.map((task, i) => (
          <Card key={i} withBorder padding="xs" data-testid="plan-task">
            <SimpleGrid cols={{ base: 2, md: 6 }} spacing="xs">
              <TextInput label={t('mech.maintenance.taskCode')} value={task.code} onChange={(e) => setTask(i, { code: e.currentTarget.value })} />
              <TextInput label={t('mech.maintenance.taskName')} value={task.name} onChange={(e) => setTask(i, { name: e.currentTarget.value })} />
              <Select label={t('mech.orders.kind')} data={(['ScheduledService', 'TireChange', 'Repair'] as WorkOrderKind[]).map((k) => ({ value: k, label: t(`op.workOrderKind.${k}`) }))} value={task.kind} onChange={(v) => v && setTask(i, { kind: v as WorkOrderKind })} allowDeselect={false} />
              <NumberInput label={t('mech.maintenance.everyKm')} value={task.intervalKm} onChange={(v) => setTask(i, { intervalKm: v })} min={1} thousandSeparator=" " />
              <NumberInput label={t('mech.maintenance.everyMonths')} value={task.intervalMonths} onChange={(v) => setTask(i, { intervalMonths: v })} min={1} />
              <Group gap={4} align="flex-end" wrap="nowrap">
                <NumberInput label={t('mech.maintenance.hours')} value={task.estimatedHours} onChange={(v) => setTask(i, { estimatedHours: v })} min={0.5} step={0.5} decimalScale={1} />
                <ActionIcon variant="subtle" color="red" mb={4} onClick={() => setTasks((all) => all.filter((_, j) => j !== i))} disabled={tasks.length === 1} aria-label={t('mech.maintenance.removeTask')}>
                  <IconTrash size={16} />
                </ActionIcon>
              </Group>
            </SimpleGrid>
          </Card>
        ))}
        <Group justify="space-between">
          <Button
            size="xs"
            variant="light"
            leftSection={<IconPlus size={14} />}
            onClick={() => setTasks((all) => [...all, { code: '', name: '', kind: 'ScheduledService', intervalKm: '', intervalMonths: 12, estimatedHours: 1 }])}
          >
            {t('mech.maintenance.addTask')}
          </Button>
          <Switch label={t('op.common.active')} checked={isActive} onChange={(e) => {
            const checked = e.currentTarget.checked
            setIsActive(checked)
          }} />
        </Group>
        {save.isError && <ErrorAlert error={save.error} />}
        <Button onClick={() => save.mutate()} loading={save.isPending} disabled={!valid} data-testid="save-plan">
          {t('app.save')}
        </Button>
      </Stack>
    </Modal>
  )
}

function PlansTab() {
  const { t } = useTranslation()
  const api = useApi()
  const fleet = useFleetIndex()
  const me = useMe()
  const canEdit = me.role === 'Operator' || me.role === 'Admin'
  const [editing, setEditing] = useState<PlanDto | 'new' | null>(null)
  const plans = useQuery({ queryKey: mechKeys.plans, queryFn: () => unwrap(api.client.GET('/api/maintenance/plans', {})) })
  if (plans.isError) return <ErrorAlert error={plans.error} onRetry={() => plans.refetch()} />
  if (!plans.data) return <PageLoader />
  return (
    <Stack>
      {canEdit && (
        <Group justify="flex-end">
          {me.partnerId ? (
            <Button leftSection={<IconPlus size={16} />} onClick={() => setEditing('new')}>
              {t('mech.maintenance.newPlan')}
            </Button>
          ) : (
            <Text size="sm" c="dimmed">
              {t('mech.maintenance.choosePartner')}
            </Text>
          )}
        </Group>
      )}
      {plans.data.length === 0 && <Empty title={t('mech.maintenance.plansEmpty')} />}
      {plans.data.map((p) => (
        <Card key={p.id} withBorder radius="md" data-testid="plan">
          <Group justify="space-between">
            <Group gap="xs">
              <Text fw={700}>{p.name}</Text>
              {!p.isActive && <Badge color="gray">{t('mech.maintenance.inactive')}</Badge>}
            </Group>
            <Group gap="xs">
              <Badge variant="light">
                {p.vehicleId
                  ? (fleet.index.get(p.vehicleId)?.registrationNumber ?? t('mech.maintenance.planScope.vehicle'))
                  : p.model
                    ? t('mech.maintenance.planScope.model', { model: `${p.make ?? ''} ${p.model}`.trim() })
                    : p.vehicleClass
                      ? t('mech.maintenance.planScope.class', { class: t(`vehicleClass.${p.vehicleClass}`) })
                      : t('mech.maintenance.planScope.fleet')}
              </Badge>
              {canEdit && (
                <ActionIcon variant="subtle" onClick={() => setEditing(p)} aria-label={t('mech.maintenance.editPlan')} data-testid="edit-plan">
                  <IconPencil size={16} />
                </ActionIcon>
              )}
            </Group>
          </Group>
          <List size="sm" mt="xs">
            {p.tasks.map((task) => (
              <List.Item key={task.code}>
                {task.name} ·{' '}
                {task.intervalKm && task.intervalMonths
                  ? t('mech.maintenance.interval', { km: task.intervalKm.toLocaleString(), months: task.intervalMonths })
                  : task.intervalKm
                    ? t('mech.maintenance.intervalKm', { km: task.intervalKm.toLocaleString() })
                    : t('mech.maintenance.intervalMonths', { months: task.intervalMonths ?? 0 })}
              </List.Item>
            ))}
          </List>
        </Card>
      ))}
      {editing && (me.partnerId || editing !== 'new') && (
        <PlanDialog plan={editing === 'new' ? null : editing} partnerId={editing === 'new' ? me.partnerId! : editing.partnerId} onClose={() => setEditing(null)} />
      )}
    </Stack>
  )
}

/** /staff/maintenance: due services (km and time), a vehicle's maintenance history and costs, external workshops, plans. */
export function MaintenancePage() {
  const { t } = useTranslation()
  const [params, setParams] = useSearchParams()
  const tab = params.get('tab') ?? 'dues'
  const vehicleId = params.get('vehicle')
  return (
    <Stack>
      <Title order={2}>{t('mech.maintenance.title')}</Title>
      <Tabs value={tab} onChange={(v) => setParams({ tab: v ?? 'dues' }, { replace: true })}>
        <Tabs.List grow>
          <Tabs.Tab value="dues">{t('mech.maintenance.tabDues')}</Tabs.Tab>
          <Tabs.Tab value="history">{t('mech.maintenance.tabHistory')}</Tabs.Tab>
          <Tabs.Tab value="workshops">{t('mech.maintenance.tabWorkshops')}</Tabs.Tab>
          <Tabs.Tab value="plans">{t('mech.maintenance.tabPlans')}</Tabs.Tab>
        </Tabs.List>
      </Tabs>
      {tab === 'dues' && <DuesTab />}
      {tab === 'history' && <HistoryTab vehicleId={vehicleId} onVehicle={(id) => setParams(id ? { tab: 'history', vehicle: id } : { tab: 'history' }, { replace: true })} />}
      {tab === 'workshops' && <WorkshopsTab />}
      {tab === 'plans' && <PlansTab />}
    </Stack>
  )
}
