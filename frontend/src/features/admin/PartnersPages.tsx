import { useState } from 'react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { useTranslation } from 'react-i18next'
import { Link, useNavigate, useParams } from 'react-router'
import { Alert, Anchor, Badge, Breadcrumbs, Button, Card, Group, Modal, SimpleGrid, Stack, Table, Tabs, Text, TextInput, Title } from '@mantine/core'
import { IconBuildingSkyscraper, IconPlayerPlay, IconPlus, IconUserPlus, IconLogin } from '@tabler/icons-react'
import { useApi } from '../../api/ApiProvider'
import { unwrap } from '../../api/http'
import { useStaffPartner } from '../../auth/useStaffPartner'
import { Empty, ErrorAlert, PageLoader, notifySuccess } from '../../components/feedback'
import { formatDate, formatDateTime, formatMoney } from '../../lib/format'
import { ConfirmAction, StatTile, VehicleStatusBadge } from '../operator/components'
import { admKeys, usePartners, type PartnerDto } from './common'
import { CreateStaffDialog } from './UsersPage'

interface PartnerForm {
  name: string
  idno: string
  contactEmail: string
  contactPhone: string
  contactPerson: string
  website: string
}

const EMPTY: PartnerForm = { name: '', idno: '', contactEmail: '', contactPhone: '', contactPerson: '', website: '' }

/** Create / edit a company (IDNO only at creation: it identifies the company). */
function PartnerDialog({ partner, opened, onClose }: { partner?: PartnerDto; opened: boolean; onClose(): void }) {
  const { t } = useTranslation()
  const api = useApi()
  const queryClient = useQueryClient()
  const navigate = useNavigate()
  const [form, setForm] = useState<PartnerForm>(() =>
    partner
      ? { name: partner.name, idno: partner.idno, contactEmail: partner.contactEmail, contactPhone: partner.contactPhone ?? '', contactPerson: partner.contactPerson ?? '', website: partner.website ?? '' }
      : EMPTY,
  )
  const set = (key: keyof PartnerForm) => (e: React.ChangeEvent<HTMLInputElement>) => {
    const value = e.currentTarget.value
    setForm((f) => ({ ...f, [key]: value }))
  }
  const save = useMutation({
    mutationFn: () => {
      const body = { name: form.name.trim(), contactEmail: form.contactEmail.trim(), contactPhone: form.contactPhone.trim(), contactPerson: form.contactPerson.trim() || null, website: form.website.trim() || null }
      return partner
        ? unwrap(api.client.PUT('/api/partners/{partnerId}', { params: { path: { partnerId: partner.id } }, body }))
        : unwrap(api.client.POST('/api/partners', { body: { ...body, idno: form.idno.trim() } }))
    },
    onSuccess: (saved) => {
      void queryClient.invalidateQueries({ queryKey: ['adm'] })
      queryClient.setQueryData(admKeys.partner(saved.id), saved)
      notifySuccess(t('op.common.saved'))
      onClose()
      if (!partner) navigate(`/staff/partners/${saved.id}`)
    },
  })

  return (
    <Modal opened={opened} onClose={onClose} title={partner ? t('adm.partners.edit') : t('adm.partners.new')} size="lg">
      <Stack>
        <TextInput label={t('adm.partners.name')} value={form.name} onChange={set('name')} required data-autofocus />
        <TextInput label={t('adm.partners.idno')} value={form.idno} onChange={set('idno')} required disabled={!!partner} description={t('adm.partners.idnoHint')} />
        <SimpleGrid cols={{ base: 1, sm: 2 }}>
          <TextInput label={t('adm.partners.email')} type="email" value={form.contactEmail} onChange={set('contactEmail')} required />
          <TextInput label={t('adm.partners.phone')} value={form.contactPhone} onChange={set('contactPhone')} />
          <TextInput label={t('adm.partners.person')} value={form.contactPerson} onChange={set('contactPerson')} />
          <TextInput label={t('adm.partners.website')} value={form.website} onChange={set('website')} />
        </SimpleGrid>
        {save.isError && <ErrorAlert error={save.error} />}
        <Group justify="flex-end">
          <Button variant="default" onClick={onClose}>
            {t('app.cancel')}
          </Button>
          <Button onClick={() => save.mutate()} loading={save.isPending} disabled={!form.name.trim() || !form.contactEmail.trim() || (!partner && !form.idno.trim())} data-testid="save-partner">
            {t('app.save')}
          </Button>
        </Group>
      </Stack>
    </Modal>
  )
}

/** /staff/partners — every company with its status and locations. */
export function PartnersPage() {
  const { t } = useTranslation()
  const partners = usePartners()
  const [creating, setCreating] = useState(false)

  return (
    <Stack>
      <Group justify="space-between">
        <Title order={2}>{t('adm.partners.title')}</Title>
        <Button leftSection={<IconPlus size={16} />} onClick={() => setCreating(true)}>
          {t('adm.partners.new')}
        </Button>
      </Group>
      {partners.isError ? (
        <ErrorAlert error={partners.error} onRetry={() => partners.refetch()} />
      ) : !partners.data ? (
        <PageLoader />
      ) : partners.data.items.length === 0 ? (
        <Empty icon={<IconBuildingSkyscraper />} title={t('adm.partners.empty')} />
      ) : (
        <Card withBorder radius="md" p={0}>
          <Table.ScrollContainer minWidth={560}>
            <Table striped highlightOnHover fz="sm">
              <Table.Thead>
                <Table.Tr>
                  <Table.Th>{t('adm.partners.name')}</Table.Th>
                  <Table.Th>{t('adm.partners.idno')}</Table.Th>
                  <Table.Th ta="right">{t('adm.partners.locations')}</Table.Th>
                  <Table.Th>{t('adm.partners.statusLabel')}</Table.Th>
                </Table.Tr>
              </Table.Thead>
              <Table.Tbody>
                {partners.data.items.map((p) => (
                  <Table.Tr key={p.id} data-testid="partner-row">
                    <Table.Td>
                      <Anchor component={Link} to={`/staff/partners/${p.id}`} fw={600}>
                        {p.name}
                      </Anchor>
                    </Table.Td>
                    <Table.Td>{p.idno}</Table.Td>
                    <Table.Td ta="right">{p.locationCount}</Table.Td>
                    <Table.Td>
                      <Badge color={p.status === 'Active' ? 'teal' : 'red'} variant="light">
                        {t(`adm.partners.status.${p.status}`)}
                      </Badge>
                    </Table.Td>
                  </Table.Tr>
                ))}
              </Table.Tbody>
            </Table>
          </Table.ScrollContainer>
        </Card>
      )}
      {creating && <PartnerDialog opened onClose={() => setCreating(false)} />}
    </Stack>
  )
}

/** A location added from the company's page (address + city; the opening hours are edited in the company's pages). */
function AddLocation({ partnerId }: { partnerId: string }) {
  const { t } = useTranslation()
  const api = useApi()
  const queryClient = useQueryClient()
  const [opened, setOpened] = useState(false)
  const [form, setForm] = useState({ name: '', address: '', city: '', phone: '' })
  const add = useMutation({
    mutationFn: () =>
      unwrap(
        api.client.POST('/api/partners/{partnerId}/locations', {
          params: { path: { partnerId } },
          body: { name: form.name.trim(), address: form.address.trim(), city: form.city.trim(), country: 'MD', phone: form.phone.trim() || null, latitude: null, longitude: null, openingHours: null, isActive: true },
        }),
      ),
    onSuccess: () => {
      void queryClient.invalidateQueries({ queryKey: ['adm'] })
      notifySuccess(t('op.common.saved'))
      setOpened(false)
      setForm({ name: '', address: '', city: '', phone: '' })
    },
  })
  const set = (key: keyof typeof form) => (e: React.ChangeEvent<HTMLInputElement>) => {
    const value = e.currentTarget.value
    setForm((f) => ({ ...f, [key]: value }))
  }
  return (
    <>
      <Button size="xs" variant="light" leftSection={<IconPlus size={14} />} onClick={() => setOpened(true)}>
        {t('adm.partners.addLocation')}
      </Button>
      <Modal opened={opened} onClose={() => setOpened(false)} title={t('adm.partners.addLocation')}>
        <Stack>
          <TextInput label={t('adm.partners.locationName')} value={form.name} onChange={set('name')} required data-autofocus />
          <TextInput label={t('adm.partners.address')} value={form.address} onChange={set('address')} required />
          <SimpleGrid cols={2}>
            <TextInput label={t('adm.partners.city')} value={form.city} onChange={set('city')} required />
            <TextInput label={t('adm.partners.phone')} value={form.phone} onChange={set('phone')} />
          </SimpleGrid>
          {add.isError && <ErrorAlert error={add.error} />}
          <Button onClick={() => add.mutate()} loading={add.isPending} disabled={!form.name.trim() || !form.address.trim() || !form.city.trim()} data-testid="save-location">
            {t('app.save')}
          </Button>
        </Stack>
      </Modal>
    </>
  )
}

/** /staff/partners/:id — the company: data, status, locations, fleet, users, indicators; "work as this company". */
export function PartnerDetailPage() {
  const { t } = useTranslation()
  const { id = '' } = useParams()
  const api = useApi()
  const queryClient = useQueryClient()
  const navigate = useNavigate()
  const { setPartnerId } = useStaffPartner()
  const [editing, setEditing] = useState(false)
  const [creatingUser, setCreatingUser] = useState(false)
  const partner = useQuery({ queryKey: admKeys.partner(id), queryFn: () => unwrap(api.client.GET('/api/partners/{partnerId}', { params: { path: { partnerId: id } } })) })
  const kpis = useQuery({ queryKey: admKeys.kpis(id), queryFn: () => unwrap(api.client.GET('/api/reporting/dashboard', { params: { query: { partnerId: id } } })) })
  const fleet = useQuery({ queryKey: ['adm', 'fleet', id], queryFn: () => unwrap(api.client.GET('/api/fleet/vehicles', { params: { query: { PartnerId: id, PageSize: 100 } } })) })
  const users = useQuery({ queryKey: admKeys.users({ PartnerId: id }), queryFn: () => unwrap(api.client.GET('/api/identity/users', { params: { query: { PartnerId: id, PageSize: 100 } } })) })

  if (partner.isError) return <ErrorAlert error={partner.error} onRetry={() => partner.refetch()} />
  if (!partner.data) return <PageLoader />
  const p = partner.data
  const k = kpis.data
  const changed = (updated: PartnerDto) => {
    queryClient.setQueryData(admKeys.partner(id), updated)
    void queryClient.invalidateQueries({ queryKey: admKeys.partners })
  }

  return (
    <Stack>
      <Breadcrumbs>
        <Anchor component={Link} to="/staff/partners">
          {t('adm.partners.title')}
        </Anchor>
        <Text>{p.name}</Text>
      </Breadcrumbs>
      <Group justify="space-between" align="flex-start">
        <div>
          <Group gap="xs">
            <Title order={2}>{p.name}</Title>
            <Badge color={p.status === 'Active' ? 'teal' : 'red'} data-testid="partner-status">
              {t(`adm.partners.status.${p.status}`)}
            </Badge>
          </Group>
          <Text c="dimmed" size="sm">
            IDNO {p.idno} · {p.contactEmail}
            {p.contactPhone ? ` · ${p.contactPhone}` : ''}
            {p.contactPerson ? ` · ${p.contactPerson}` : ''} · {t('adm.partners.since', { date: formatDate(p.createdAt) })}
          </Text>
        </div>
        <Group>
          <Button
            variant="light"
            leftSection={<IconLogin size={16} />}
            onClick={() => {
              setPartnerId(p.id)
              navigate('/staff/bookings')
            }}
            data-testid="act-as-partner"
          >
            {t('adm.partners.actAs')}
          </Button>
          <Button variant="default" onClick={() => setEditing(true)}>
            {t('adm.partners.edit')}
          </Button>
          {p.status === 'Active' ? (
            <ConfirmAction
              label={t('adm.partners.suspend')}
              color="red"
              message={t('adm.partners.suspendText', { name: p.name })}
              withReason
              onConfirm={async (reason) => changed(await unwrap(api.client.POST('/api/partners/{partnerId}/suspend', { params: { path: { partnerId: p.id } }, body: { reason } })))}
            />
          ) : (
            <ConfirmAction
              label={t('adm.partners.activate')}
              color="teal"
              leftSection={<IconPlayerPlay size={16} />}
              message={t('adm.partners.activateText', { name: p.name })}
              onConfirm={async () => changed(await unwrap(api.client.POST('/api/partners/{partnerId}/activate', { params: { path: { partnerId: p.id } } })))}
            />
          )}
        </Group>
      </Group>
      {p.status === 'Suspended' && (
        <Alert color="red" title={t('adm.partners.suspendedTitle')}>
          {p.suspensionReason}
        </Alert>
      )}

      <SimpleGrid cols={{ base: 2, md: 5 }}>
        <StatTile label={t('adm.dashboard.revenue')} value={k ? formatMoney(k.revenueThisMonth, k.currency) : '…'} />
        <StatTile label={t('adm.dashboard.occupancy')} value={k ? `${Math.round(k.occupancyTodayPercent)}%` : '…'} color="teal" />
        <StatTile label={t('adm.dashboard.active')} value={k?.activeRentals ?? '…'} color="grape" />
        <StatTile label={t('adm.dashboard.inServiceShort')} value={k ? k.vehiclesInService + k.vehiclesDamaged : '…'} color="orange" />
        <StatTile label={t('adm.dashboard.cases')} value={k?.openDamageCases ?? '…'} color="red" />
      </SimpleGrid>

      <Tabs defaultValue="locations">
        <Tabs.List>
          <Tabs.Tab value="locations">{t('adm.partners.locations')} ({p.locations.length})</Tabs.Tab>
          <Tabs.Tab value="fleet">{t('adm.partners.fleet')} ({fleet.data?.totalCount ?? '…'})</Tabs.Tab>
          <Tabs.Tab value="users">{t('adm.partners.users')} ({users.data?.totalCount ?? '…'})</Tabs.Tab>
        </Tabs.List>
        <Tabs.Panel value="locations" pt="sm">
          <Stack>
            <Group justify="flex-end">
              <AddLocation partnerId={p.id} />
            </Group>
            {p.locations.length === 0 ? (
              <Text c="dimmed" size="sm">
                {t('adm.partners.noLocations')}
              </Text>
            ) : (
              <SimpleGrid cols={{ base: 1, sm: 2, lg: 3 }}>
                {p.locations.map((l) => (
                  <Card key={l.id} withBorder radius="md" data-testid="location-card">
                    <Text fw={600}>{l.name}</Text>
                    <Text size="sm">
                      {l.address}, {l.city}
                    </Text>
                    {l.phone && (
                      <Text size="sm" c="dimmed">
                        {l.phone}
                      </Text>
                    )}
                  </Card>
                ))}
              </SimpleGrid>
            )}
          </Stack>
        </Tabs.Panel>
        <Tabs.Panel value="fleet" pt="sm">
          {fleet.isError ? (
            <ErrorAlert error={fleet.error} />
          ) : (
            <Table striped fz="sm">
              <Table.Tbody>
                {(fleet.data?.items ?? []).map((v) => (
                  <Table.Tr key={v.id}>
                    <Table.Td fw={600}>{v.registrationNumber}</Table.Td>
                    <Table.Td>
                      {v.make} {v.model} ({v.year})
                    </Table.Td>
                    <Table.Td>{t(`vehicleClass.${v.class}`)}</Table.Td>
                    <Table.Td>
                      <VehicleStatusBadge status={v.status} />
                    </Table.Td>
                  </Table.Tr>
                ))}
              </Table.Tbody>
            </Table>
          )}
        </Tabs.Panel>
        <Tabs.Panel value="users" pt="sm">
          <Stack>
            <Group justify="flex-end">
              <Button size="xs" variant="light" leftSection={<IconUserPlus size={14} />} onClick={() => setCreatingUser(true)}>
                {t('adm.users.new')}
              </Button>
            </Group>
            <Table striped fz="sm">
              <Table.Tbody>
                {(users.data?.items ?? []).map((u) => (
                  <Table.Tr key={u.id}>
                    <Table.Td fw={600}>
                      {u.firstName} {u.lastName}
                    </Table.Td>
                    <Table.Td>{u.email}</Table.Td>
                    <Table.Td>{t(`roles.${u.role}`)}</Table.Td>
                    <Table.Td>{u.isActive ? t('op.common.active') : t('op.common.inactive')}</Table.Td>
                    <Table.Td>{u.lastLoginAt ? formatDateTime(u.lastLoginAt) : '—'}</Table.Td>
                  </Table.Tr>
                ))}
              </Table.Tbody>
            </Table>
          </Stack>
        </Tabs.Panel>
      </Tabs>
      {editing && <PartnerDialog partner={p} opened onClose={() => setEditing(false)} />}
      {creatingUser && <CreateStaffDialog partnerId={p.id} onClose={() => setCreatingUser(false)} />}
    </Stack>
  )
}
