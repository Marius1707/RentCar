import { useState } from 'react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { useDebouncedValue } from '@mantine/hooks'
import { useForm, Controller } from 'react-hook-form'
import { zodResolver } from '@hookform/resolvers/zod'
import { z } from 'zod'
import { useTranslation } from 'react-i18next'
import { Link, useNavigate, useParams, useSearchParams } from 'react-router'
import {
  ActionIcon,
  Anchor,
  Badge,
  Breadcrumbs,
  Button,
  Card,
  Grid,
  Group,
  Image,
  NumberInput,
  Select,
  SimpleGrid,
  Skeleton,
  Stack,
  Table,
  Tabs,
  TagsInput,
  Text,
  TextInput,
  Timeline,
  Title,
} from '@mantine/core'
import { DateInput } from '@mantine/dates'
import { IconCar, IconPlus, IconSearch, IconTrash } from '@tabler/icons-react'
import dayjs from 'dayjs'
import { useApi } from '../../api/ApiProvider'
import { unwrap } from '../../api/http'
import { FUEL_TYPES, TRANSMISSIONS, VEHICLE_CLASSES, type FuelType, type Transmission, type VehicleClass } from '../../api/types'
import { Empty, ErrorAlert, PageLoader, notifySuccess, useNotifyError } from '../../components/feedback'
import { formatDate, formatDateTime, formatMoney } from '../../lib/format'
import { applyServerErrors } from '../../lib/validation'
import type { components } from '../../api/schema'
import { DOCUMENT_TYPES, VEHICLE_STATUSES, opKeys, useOperatorPartner, type VehicleDocumentType, type VehicleDto, type VehicleStatus } from './common'
import { ConfirmAction, Pager, PhotoButton, VehicleStatusBadge } from './components'

const PAGE_SIZE = 20
type Transition = components['schemas']['VehicleTransition']
const TRANSITIONS: Transition[] = ['SendToService', 'CompleteService', 'ReportDamage', 'CompleteInspection', 'Decommission']

function useLocations() {
  const api = useApi()
  const partnerId = useOperatorPartner()
  return useQuery({
    queryKey: opKeys.locations(partnerId ?? ''),
    queryFn: () => unwrap(api.client.GET('/api/partners/{partnerId}/locations', { params: { path: { partnerId: partnerId! } } })),
    enabled: !!partnerId,
  })
}

export function FleetPage() {
  const { t } = useTranslation()
  const api = useApi()
  const [params, setParams] = useSearchParams()
  const [text, setText] = useState(params.get('q') ?? '')
  const [q] = useDebouncedValue(text.trim(), 350)
  const status = params.get('status') as VehicleStatus | null
  const vehicleClass = params.get('class') as VehicleClass | null
  const page = Number(params.get('page') ?? '1')
  const locations = useLocations()
  const set = (key: string, value: string | null) => {
    const next = new URLSearchParams(params)
    if (value) next.set(key, value)
    else next.delete(key)
    if (key !== 'page') next.delete('page')
    setParams(next, { replace: true })
  }
  const query = { Text: q || undefined, Status: status ?? undefined, Class: vehicleClass ?? undefined, Page: page, PageSize: PAGE_SIZE }
  const vehicles = useQuery({ queryKey: opKeys.vehicles(query), queryFn: () => unwrap(api.client.GET('/api/fleet/vehicles', { params: { query } })), placeholderData: (p) => p })

  return (
    <Stack>
      <Group justify="space-between">
        <Title order={2}>{t('op.fleet.title')}</Title>
        <Button component={Link} to="/staff/fleet/new" leftSection={<IconPlus size={16} />}>
          {t('op.fleet.add')}
        </Button>
      </Group>
      <Card withBorder radius="md">
        <Group align="flex-end">
          <TextInput label={t('op.common.search')} placeholder={t('op.fleet.searchPlaceholder')} leftSection={<IconSearch size={16} />} value={text} onChange={(e) => setText(e.currentTarget.value)} style={{ flex: 1, minWidth: 200 }} />
          <Select label={t('op.common.status')} placeholder={t('op.common.all')} clearable data={VEHICLE_STATUSES.map((s) => ({ value: s, label: t(`op.vehicleStatus.${s}`) }))} value={status} onChange={(v) => set('status', v)} w={190} />
          <Select label={t('search.class')} placeholder={t('op.common.all')} clearable data={VEHICLE_CLASSES.map((c) => ({ value: c, label: t(`vehicleClass.${c}`) }))} value={vehicleClass} onChange={(v) => set('class', v)} w={160} />
        </Group>
      </Card>
      {vehicles.isError ? (
        <ErrorAlert error={vehicles.error} onRetry={() => vehicles.refetch()} />
      ) : vehicles.isPending ? (
        <Skeleton h={300} />
      ) : vehicles.data.items.length === 0 ? (
        <Empty icon={<IconCar />} title={t('op.fleet.empty')} />
      ) : (
        <Card withBorder radius="md" p={0}>
          <Table.ScrollContainer minWidth={760}>
            <Table striped highlightOnHover>
              <Table.Thead>
                <Table.Tr>
                  <Table.Th>{t('op.fleet.plate')}</Table.Th>
                  <Table.Th>{t('op.common.vehicle')}</Table.Th>
                  <Table.Th>{t('search.class')}</Table.Th>
                  <Table.Th>{t('op.fleet.location')}</Table.Th>
                  <Table.Th>{t('op.common.status')}</Table.Th>
                </Table.Tr>
              </Table.Thead>
              <Table.Tbody>
                {vehicles.data.items.map((v) => (
                  <Table.Tr key={v.id}>
                    <Table.Td>
                      <Anchor component={Link} to={`/staff/fleet/${v.id}`} fw={600} size="sm">
                        {v.registrationNumber}
                      </Anchor>
                    </Table.Td>
                    <Table.Td>
                      {v.make} {v.model} · {v.year}
                    </Table.Td>
                    <Table.Td>{t(`vehicleClass.${v.class}`)}</Table.Td>
                    <Table.Td>{locations.data?.find((l) => l.id === v.currentLocationId)?.name ?? '—'}</Table.Td>
                    <Table.Td>
                      <VehicleStatusBadge status={v.status} />
                    </Table.Td>
                  </Table.Tr>
                ))}
              </Table.Tbody>
            </Table>
          </Table.ScrollContainer>
        </Card>
      )}
      {vehicles.data && <Pager page={page} total={vehicles.data.totalCount} pageSize={PAGE_SIZE} onChange={(p) => set('page', String(p))} />}
    </Stack>
  )
}

function useVehicleSchema() {
  const { t } = useTranslation()
  const required = z.string().trim().min(1, t('validation.required'))
  return z.object({
    vin: z.string().trim().length(17, 'VIN: 17'),
    registrationNumber: required,
    make: required,
    model: required,
    year: z.number().int().min(1990).max(new Date().getFullYear() + 1),
    mileage: z.number().int().min(0),
    fuelType: z.enum(FUEL_TYPES as [FuelType, ...FuelType[]]),
    transmission: z.enum(TRANSMISSIONS as [Transmission, ...Transmission[]]),
    seats: z.number().int().min(1).max(60),
    class: z.enum(VEHICLE_CLASSES as [VehicleClass, ...VehicleClass[]]),
    color: required,
    currentLocationId: z.string().min(1, t('validation.required')),
    features: z.array(z.string()),
  })
}
type VehicleForm = z.infer<ReturnType<typeof useVehicleSchema>>
const FIELDS = ['vin', 'registrationNumber', 'make', 'model', 'year', 'mileage', 'seats', 'color', 'currentLocationId'] as const

/** Register (no vehicle) or edit (vehicle given). VIN is fixed after registration. */
function VehicleFormCard({ vehicle, onSaved }: { vehicle?: VehicleDto; onSaved(v: VehicleDto): void }) {
  const { t } = useTranslation()
  const api = useApi()
  const partnerId = useOperatorPartner()
  const locations = useLocations()
  const [error, setError] = useState<unknown>(null)
  const form = useForm<VehicleForm>({
    resolver: zodResolver(useVehicleSchema()),
    defaultValues: vehicle
      ? { ...vehicle, features: vehicle.features }
      : { vin: '', registrationNumber: '', make: '', model: '', year: new Date().getFullYear(), mileage: 0, fuelType: 'Petrol', transmission: 'Manual', seats: 5, class: 'Compact', color: '', currentLocationId: '', features: [] },
  })
  const e = form.formState.errors

  const submit = form.handleSubmit(async (v) => {
    setError(null)
    try {
      const body = { ...v, photos: vehicle?.photos ?? [] }
      const saved = vehicle
        ? await unwrap(api.client.PUT('/api/fleet/vehicles/{id}', { params: { path: { id: vehicle.id } }, body }))
        : await unwrap(api.client.POST('/api/fleet/vehicles', { body: { ...body, partnerId: partnerId! } }))
      onSaved(saved)
    } catch (err) {
      if (!applyServerErrors(err, form.setError, FIELDS)) setError(err)
    }
  })

  const number = (name: 'year' | 'mileage' | 'seats', label: string) => (
    <Controller control={form.control} name={name} render={({ field }) => <NumberInput label={label} value={field.value} onChange={(v) => field.onChange(Number(v) || 0)} error={e[name]?.message} min={0} />} />
  )
  const select = (name: 'fuelType' | 'transmission' | 'class' | 'currentLocationId', label: string, data: { value: string; label: string }[]) => (
    <Controller control={form.control} name={name} render={({ field }) => <Select label={label} data={data} value={field.value} onChange={(v) => field.onChange(v ?? '')} error={e[name]?.message} allowDeselect={false} />} />
  )

  return (
    <Card withBorder radius="md">
      <form onSubmit={submit} noValidate>
        <SimpleGrid cols={{ base: 1, sm: 2, md: 3 }}>
          <TextInput label={t('op.fleet.vin')} {...form.register('vin')} error={e.vin?.message} disabled={!!vehicle} maxLength={17} />
          <TextInput label={t('op.fleet.plate')} {...form.register('registrationNumber')} error={e.registrationNumber?.message} />
          {select('currentLocationId', t('op.fleet.location'), (locations.data ?? []).map((l) => ({ value: l.id, label: l.name })))}
          <TextInput label={t('op.fleet.make')} {...form.register('make')} error={e.make?.message} />
          <TextInput label={t('op.fleet.model')} {...form.register('model')} error={e.model?.message} />
          {number('year', t('op.fleet.year'))}
          {select('class', t('search.class'), VEHICLE_CLASSES.map((c) => ({ value: c, label: t(`vehicleClass.${c}`) })))}
          {select('fuelType', t('search.fuel'), FUEL_TYPES.map((c) => ({ value: c, label: t(`fuel.${c}`) })))}
          {select('transmission', t('search.transmission'), TRANSMISSIONS.map((c) => ({ value: c, label: t(`transmission.${c}`) })))}
          {number('mileage', t('op.fleet.mileage'))}
          {number('seats', t('op.fleet.seats'))}
          <TextInput label={t('op.fleet.color')} {...form.register('color')} error={e.color?.message} />
        </SimpleGrid>
        <Controller
          control={form.control}
          name="features"
          render={({ field }) => <TagsInput mt="sm" label={t('op.fleet.features')} description={t('op.fleet.featuresHint')} value={field.value} onChange={field.onChange} />}
        />
        {error != null && <ErrorAlert error={error} />}
        <Group justify="flex-end" mt="md">
          <Button type="submit" loading={form.formState.isSubmitting}>
            {t('op.common.save')}
          </Button>
        </Group>
      </form>
    </Card>
  )
}

export function NewVehiclePage() {
  const { t } = useTranslation()
  const navigate = useNavigate()
  const queryClient = useQueryClient()
  return (
    <Stack>
      <Breadcrumbs>
        <Anchor component={Link} to="/staff/fleet">
          {t('op.fleet.title')}
        </Anchor>
        <Text size="sm">{t('op.fleet.add')}</Text>
      </Breadcrumbs>
      <Title order={2}>{t('op.fleet.add')}</Title>
      <VehicleFormCard
        onSaved={(v) => {
          void queryClient.invalidateQueries({ queryKey: ['op', 'vehicles'] })
          notifySuccess(t('op.fleet.created'))
          navigate(`/staff/fleet/${v.id}`, { replace: true })
        }}
      />
    </Stack>
  )
}

function Documents({ vehicle, onChanged }: { vehicle: VehicleDto; onChanged(): void }) {
  const { t } = useTranslation()
  const api = useApi()
  const [type, setType] = useState<VehicleDocumentType>('Rca')
  const [number, setNumber] = useState('')
  const [validFrom, setValidFrom] = useState<string | null>(dayjs().format('YYYY-MM-DD'))
  const [expiresOn, setExpiresOn] = useState<string | null>(dayjs().add(1, 'year').format('YYYY-MM-DD'))
  const add = useMutation({
    mutationFn: () => unwrap(api.client.POST('/api/fleet/vehicles/{id}/documents', { params: { path: { id: vehicle.id } }, body: { type, number: number.trim(), validFrom: validFrom!, expiresOn: expiresOn! } })),
    onSuccess: () => {
      notifySuccess(t('op.fleet.documentAdded'))
      setNumber('')
      onChanged()
    },
  })
  const docs = [...vehicle.documents].sort((a, b) => b.expiresOn.localeCompare(a.expiresOn))

  return (
    <Stack>
      {docs.length === 0 ? (
        <Text size="sm" c="dimmed">
          {t('op.fleet.noDocuments')}
        </Text>
      ) : (
        <Table fz="sm" striped>
          <Table.Thead>
            <Table.Tr>
              <Table.Th>{t('op.fleet.docType')}</Table.Th>
              <Table.Th>{t('op.fleet.docNumber')}</Table.Th>
              <Table.Th>{t('op.fleet.validFrom')}</Table.Th>
              <Table.Th>{t('op.fleet.expiresOn')}</Table.Th>
              <Table.Th />
            </Table.Tr>
          </Table.Thead>
          <Table.Tbody>
            {docs.map((d) => (
              <Table.Tr key={d.id}>
                <Table.Td>{t(`op.documentType.${d.type}`)}</Table.Td>
                <Table.Td>{d.number}</Table.Td>
                <Table.Td>{formatDate(d.validFrom)}</Table.Td>
                <Table.Td>{formatDate(d.expiresOn)}</Table.Td>
                <Table.Td>
                  <Badge color={d.isExpired ? 'red' : d.daysUntilExpiry <= 30 ? 'orange' : 'green'} variant="light">
                    {d.isExpired ? t('op.dashboard.expired') : t('op.fleet.daysLeft', { days: d.daysUntilExpiry })}
                  </Badge>
                </Table.Td>
              </Table.Tr>
            ))}
          </Table.Tbody>
        </Table>
      )}
      <Card withBorder radius="md">
        <Text fw={600} size="sm" mb="xs">
          {t('op.fleet.addDocument')}
        </Text>
        <Group align="flex-end">
          <Select label={t('op.fleet.docType')} data={DOCUMENT_TYPES.map((d) => ({ value: d, label: t(`op.documentType.${d}`) }))} value={type} onChange={(v) => setType((v as VehicleDocumentType) ?? 'Rca')} w={170} allowDeselect={false} />
          <TextInput label={t('op.fleet.docNumber')} value={number} onChange={(e) => setNumber(e.currentTarget.value)} w={180} />
          <DateInput label={t('op.fleet.validFrom')} value={validFrom} onChange={setValidFrom} valueFormat="DD.MM.YYYY" w={150} />
          <DateInput label={t('op.fleet.expiresOn')} value={expiresOn} onChange={setExpiresOn} valueFormat="DD.MM.YYYY" w={150} />
          <Button onClick={() => add.mutate()} loading={add.isPending} disabled={!number.trim() || !validFrom || !expiresOn}>
            {t('op.common.add')}
          </Button>
        </Group>
        {add.isError && <ErrorAlert error={add.error} />}
      </Card>
    </Stack>
  )
}

function Photos({ vehicle, onSaved }: { vehicle: VehicleDto; onSaved(v: VehicleDto): void }) {
  const { t } = useTranslation()
  const api = useApi()
  const notifyError = useNotifyError()
  const upload = useMutation({
    mutationFn: (dataUrl: string) => unwrap(api.client.POST('/api/fleet/vehicles/{id}/photos', { params: { path: { id: vehicle.id } }, body: { imageBase64: dataUrl } })),
    onSuccess: onSaved,
    onError: notifyError,
  })
  const remove = useMutation({
    mutationFn: (url: string) => unwrap(api.client.DELETE('/api/fleet/vehicles/{id}/photos/{fileName}', { params: { path: { id: vehicle.id, fileName: url.split('/').pop()! } } })),
    onSuccess: onSaved,
    onError: notifyError,
  })
  return (
    <Stack>
      <Group>
        <PhotoButton onPhoto={(d) => upload.mutate(d)} loading={upload.isPending} label={t('op.fleet.uploadPhoto')} />
      </Group>
      {vehicle.photos.length === 0 ? (
        <Text size="sm" c="dimmed">
          {t('op.fleet.noPhotos')}
        </Text>
      ) : (
        <SimpleGrid cols={{ base: 2, sm: 3, md: 4 }}>
          {vehicle.photos.map((url) => (
            <Card key={url} withBorder padding={4} radius="md">
              <Image src={url} h={130} fit="cover" radius="sm" alt={vehicle.registrationNumber} />
              <Group justify="flex-end" mt={4}>
                <ActionIcon variant="subtle" color="red" onClick={() => remove.mutate(url)} aria-label={t('op.fleet.removePhoto')}>
                  <IconTrash size={16} />
                </ActionIcon>
              </Group>
            </Card>
          ))}
        </SimpleGrid>
      )}
    </Stack>
  )
}

function History({ vehicle, onChanged }: { vehicle: VehicleDto; onChanged(): void }) {
  const { t } = useTranslation()
  const api = useApi()
  const [transition, setTransition] = useState<Transition | null>(null)
  const history = useQuery({
    queryKey: ['op', 'vehicle', vehicle.id, 'history'],
    queryFn: () => unwrap(api.client.GET('/api/reporting/vehicles/{vehicleId}/status-history', { params: { path: { vehicleId: vehicle.id } } })),
  })
  return (
    <Grid gap="lg">
      <Grid.Col span={{ base: 12, md: 7 }}>
        {history.isError ? (
          <ErrorAlert error={history.error} onRetry={() => history.refetch()} />
        ) : (history.data ?? []).length === 0 ? (
          <Text size="sm" c="dimmed">
            {t('op.fleet.noHistory')}
          </Text>
        ) : (
          <Timeline bulletSize={14} active={history.data!.length}>
            {history.data!.map((h, i) => (
              <Timeline.Item key={i} title={`${t(`op.vehicleStatus.${h.fromStatus}`, { defaultValue: h.fromStatus })} → ${t(`op.vehicleStatus.${h.toStatus}`, { defaultValue: h.toStatus })}`}>
                <Text size="xs" c="dimmed">
                  {formatDateTime(h.occurredAt)}
                </Text>
              </Timeline.Item>
            ))}
          </Timeline>
        )}
      </Grid.Col>
      <Grid.Col span={{ base: 12, md: 5 }}>
        <Card withBorder radius="md">
          <Text fw={600} size="sm" mb="xs">
            {t('op.fleet.changeStatus')}
          </Text>
          <Select label={t('op.fleet.transition')} data={TRANSITIONS.map((x) => ({ value: x, label: t(`op.transition.${x}`) }))} value={transition} onChange={(v) => setTransition(v as Transition | null)} mb="sm" />
          <ConfirmAction
            label={t('op.fleet.changeStatus')}
            disabled={!transition}
            message={transition ? t(`op.transition.${transition}`) : ''}
            withReason
            onConfirm={async (reason) => {
              await unwrap(api.client.POST('/api/fleet/vehicles/{id}/status', { params: { path: { id: vehicle.id } }, body: { transition: transition!, reason } }))
              notifySuccess(t('op.fleet.statusChanged'))
              onChanged()
              void history.refetch()
            }}
          />
        </Card>
      </Grid.Col>
    </Grid>
  )
}

function Maintenance({ vehicle }: { vehicle: VehicleDto }) {
  const { t } = useTranslation()
  const api = useApi()
  const from = dayjs().subtract(12, 'month').format('YYYY-MM-DD')
  const to = dayjs().format('YYYY-MM-DD')
  const orders = useQuery({ queryKey: ['op', 'vehicle', vehicle.id, 'work-orders'], queryFn: () => unwrap(api.client.GET('/api/maintenance/work-orders', { params: { query: { vehicleId: vehicle.id } } })) })
  const costs = useQuery({ queryKey: ['op', 'vehicle', vehicle.id, 'costs'], queryFn: () => unwrap(api.client.GET('/api/maintenance/vehicles/{vehicleId}/costs', { params: { path: { vehicleId: vehicle.id }, query: { from, to } } })) })

  return (
    <Stack>
      {costs.isError ? (
        <ErrorAlert error={costs.error} onRetry={() => costs.refetch()} />
      ) : costs.data ? (
        <SimpleGrid cols={{ base: 1, sm: 3 }}>
          <Card withBorder radius="md">
            <Text size="xs" c="dimmed">
              {t('op.fleet.maintenanceCost')}
            </Text>
            <Title order={4}>{formatMoney(costs.data.maintenanceCost, costs.data.currency)}</Title>
          </Card>
          <Card withBorder radius="md">
            <Text size="xs" c="dimmed">
              {t('op.fleet.revenue')}
            </Text>
            <Title order={4}>{formatMoney(costs.data.revenue, costs.data.currency)}</Title>
          </Card>
          <Card withBorder radius="md">
            <Text size="xs" c="dimmed">
              {t('op.fleet.ratio')}
            </Text>
            <Title order={4} c={costs.data.considerSelling ? 'red' : undefined}>
              {costs.data.costToRevenuePercent != null ? `${costs.data.costToRevenuePercent.toFixed(0)}%` : '—'}
            </Title>
            {costs.data.considerSelling && (
              <Text size="xs" c="red">
                {t('op.fleet.considerSelling')}
              </Text>
            )}
          </Card>
        </SimpleGrid>
      ) : (
        <Skeleton h={80} />
      )}
      <Text fw={600}>{t('op.fleet.workOrders')}</Text>
      {orders.isError ? (
        <ErrorAlert error={orders.error} onRetry={() => orders.refetch()} />
      ) : (orders.data ?? []).length === 0 ? (
        <Text size="sm" c="dimmed">
          {t('op.common.none')}
        </Text>
      ) : (
        <Table fz="sm" striped>
          <Table.Tbody>
            {orders.data!.map((o) => (
              <Table.Tr key={o.id}>
                <Table.Td>{o.number}</Table.Td>
                <Table.Td>{t(`op.workOrderKind.${o.kind}`)}</Table.Td>
                <Table.Td>{o.title}</Table.Td>
                <Table.Td>
                  <Badge variant="light">{t(`op.workOrderStatus.${o.status}`)}</Badge>
                </Table.Td>
                <Table.Td ta="right">{formatMoney(o.totalCost, costs.data?.currency ?? 'MDL')}</Table.Td>
              </Table.Tr>
            ))}
          </Table.Tbody>
        </Table>
      )}
    </Stack>
  )
}

export function VehicleDetailPage() {
  const { t } = useTranslation()
  const { id } = useParams()
  const api = useApi()
  const queryClient = useQueryClient()
  const vehicle = useQuery({ queryKey: opKeys.vehicle(id ?? ''), queryFn: () => unwrap(api.client.GET('/api/fleet/vehicles/{id}', { params: { path: { id: id! } } })), enabled: !!id })

  if (vehicle.isPending) return <PageLoader />
  if (vehicle.isError) return <ErrorAlert error={vehicle.error} onRetry={() => vehicle.refetch()} />
  const v = vehicle.data
  const saved = (updated: VehicleDto) => {
    queryClient.setQueryData(opKeys.vehicle(v.id), updated)
    void queryClient.invalidateQueries({ queryKey: ['op', 'vehicles'] })
  }

  return (
    <Stack>
      <Breadcrumbs>
        <Anchor component={Link} to="/staff/fleet">
          {t('op.fleet.title')}
        </Anchor>
        <Text size="sm">{v.registrationNumber}</Text>
      </Breadcrumbs>
      <Group>
        <Title order={2}>
          {v.make} {v.model} · {v.registrationNumber}
        </Title>
        <VehicleStatusBadge status={v.status} />
      </Group>
      <Tabs defaultValue="details" keepMounted={false}>
        <Tabs.List mb="md">
          <Tabs.Tab value="details">{t('op.fleet.details')}</Tabs.Tab>
          <Tabs.Tab value="documents">{t('op.fleet.documents')}</Tabs.Tab>
          <Tabs.Tab value="photos">{t('op.fleet.photos')}</Tabs.Tab>
          <Tabs.Tab value="history">{t('op.fleet.history')}</Tabs.Tab>
          <Tabs.Tab value="maintenance">{t('op.fleet.maintenance')}</Tabs.Tab>
        </Tabs.List>
        <Tabs.Panel value="details">
          <VehicleFormCard
            vehicle={v}
            onSaved={(u) => {
              saved(u)
              notifySuccess(t('op.common.saved'))
            }}
          />
        </Tabs.Panel>
        <Tabs.Panel value="documents">
          <Documents vehicle={v} onChanged={() => vehicle.refetch()} />
        </Tabs.Panel>
        <Tabs.Panel value="photos">
          <Photos vehicle={v} onSaved={saved} />
        </Tabs.Panel>
        <Tabs.Panel value="history">
          <History vehicle={v} onChanged={() => vehicle.refetch()} />
        </Tabs.Panel>
        <Tabs.Panel value="maintenance">
          <Maintenance vehicle={v} />
        </Tabs.Panel>
      </Tabs>
    </Stack>
  )
}
