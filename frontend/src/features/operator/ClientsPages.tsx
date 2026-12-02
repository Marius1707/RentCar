import { useState } from 'react'
import { useQuery, useQueryClient } from '@tanstack/react-query'
import { useDebouncedValue } from '@mantine/hooks'
import { useTranslation } from 'react-i18next'
import { Link, useParams, useSearchParams } from 'react-router'
import { Accordion, Alert, Anchor, Badge, Breadcrumbs, Card, Checkbox, Grid, Group, Image, Modal, Select, SimpleGrid, Skeleton, Stack, Table, Text, TextInput, Title } from '@mantine/core'
import { IconBan, IconBuilding, IconSearch } from '@tabler/icons-react'
import { useApi } from '../../api/ApiProvider'
import { unwrap } from '../../api/http'
import type { VerificationStatus } from '../../api/types'
import { AuthImage } from '../../components/AuthImage'
import { BookingStatusBadge } from '../../components/badges'
import { Empty, ErrorAlert, PageLoader, notifySuccess } from '../../components/feedback'
import { formatDate, formatDateTime, formatMoney, fullName, shortId } from '../../lib/format'
import { ageOn, opKeys } from './common'
import { ConfirmAction, Pager } from './components'

const PAGE_SIZE = 20
const VERIFICATION_COLOR: Record<VerificationStatus, string> = { Pending: 'yellow', Approved: 'green', Rejected: 'red' }

export function ClientsPage() {
  const { t } = useTranslation()
  const api = useApi()
  const [params, setParams] = useSearchParams()
  const [text, setText] = useState(params.get('q') ?? '')
  const [q] = useDebouncedValue(text.trim(), 350)
  const status = (params.get('status') as VerificationStatus | null) ?? null
  const blacklisted = params.get('blacklisted') === '1'
  const page = Number(params.get('page') ?? '1')
  const set = (key: string, value: string | null) => {
    const next = new URLSearchParams(params)
    if (value) next.set(key, value)
    else next.delete(key)
    if (key !== 'page') next.delete('page')
    setParams(next, { replace: true })
  }

  const query = { Text: q || undefined, VerificationStatus: status ?? undefined, IsBlacklisted: blacklisted || undefined, Page: page, PageSize: PAGE_SIZE }
  const clients = useQuery({
    queryKey: opKeys.clients(query),
    queryFn: () => unwrap(api.client.GET('/api/identity/clients', { params: { query } })),
    placeholderData: (p) => p,
  })

  return (
    <Stack>
      <Title order={2}>{t('op.clients.title')}</Title>
      <Card withBorder radius="md">
        <Group align="flex-end">
          <TextInput label={t('op.common.search')} placeholder={t('op.clients.searchPlaceholder')} leftSection={<IconSearch size={16} />} value={text} onChange={(e) => setText(e.currentTarget.value)} style={{ flex: 1, minWidth: 220 }} />
          <Select
            label={t('op.clients.verification')}
            placeholder={t('op.common.all')}
            clearable
            data={(['Pending', 'Approved', 'Rejected'] as const).map((s) => ({ value: s, label: t(`profile.verificationStatus.${s}`) }))}
            value={status}
            onChange={(v) => set('status', v)}
            w={200}
          />
          <Checkbox label={t('op.clients.onlyBlacklisted')} checked={blacklisted} onChange={(e) => set('blacklisted', e.currentTarget.checked ? '1' : null)} mb={8} />
        </Group>
      </Card>
      {clients.isError ? (
        <ErrorAlert error={clients.error} onRetry={() => clients.refetch()} />
      ) : clients.isPending ? (
        <Skeleton h={300} />
      ) : clients.data.items.length === 0 ? (
        <Empty icon={<IconSearch />} title={t('op.clients.empty')} />
      ) : (
        <Card withBorder radius="md" p={0}>
          <Table.ScrollContainer minWidth={760}>
            <Table striped highlightOnHover>
              <Table.Thead>
                <Table.Tr>
                  <Table.Th>{t('op.common.client')}</Table.Th>
                  <Table.Th>{t('register.phone')}</Table.Th>
                  <Table.Th>{t('op.clients.verification')}</Table.Th>
                  <Table.Th>{t('op.clients.loyalty')}</Table.Th>
                  <Table.Th>{t('op.common.date')}</Table.Th>
                </Table.Tr>
              </Table.Thead>
              <Table.Tbody>
                {clients.data.items.map((c) => (
                  <Table.Tr key={c.id}>
                    <Table.Td>
                      <Anchor component={Link} to={`/staff/clients/${c.id}`} fw={600} size="sm">
                        {fullName(c)}
                      </Anchor>
                      <Text size="xs" c="dimmed">
                        {c.email}
                      </Text>
                    </Table.Td>
                    <Table.Td>{c.clientProfile?.phone}</Table.Td>
                    <Table.Td>
                      {c.clientProfile && (
                        <Group gap={4}>
                          <Badge variant="light" color={VERIFICATION_COLOR[c.clientProfile.verificationStatus]}>
                            {t(`profile.verificationStatus.${c.clientProfile.verificationStatus}`)}
                          </Badge>
                          {c.clientProfile.isBlacklisted && (
                            <Badge color="red" leftSection={<IconBan size={10} />}>
                              {t('op.clients.blacklisted')}
                            </Badge>
                          )}
                        </Group>
                      )}
                    </Table.Td>
                    <Table.Td>{c.clientProfile && `${t(`tier.${c.clientProfile.loyaltyTier}`)} · ${c.clientProfile.loyaltyPoints}`}</Table.Td>
                    <Table.Td>{formatDate(c.createdAt)}</Table.Td>
                  </Table.Tr>
                ))}
              </Table.Tbody>
            </Table>
          </Table.ScrollContainer>
        </Card>
      )}
      {clients.data && <Pager page={page} total={clients.data.totalCount} pageSize={PAGE_SIZE} onChange={(p) => set('page', String(p))} />}
    </Stack>
  )
}

export function ClientDetailPage() {
  const { t } = useTranslation()
  const { id } = useParams()
  const api = useApi()
  const queryClient = useQueryClient()
  const [photo, setPhoto] = useState<string | null>(null)

  const client = useQuery({ queryKey: opKeys.client(id ?? ''), queryFn: () => unwrap(api.client.GET('/api/identity/clients/{clientId}', { params: { path: { clientId: id! } } })), enabled: !!id })
  const photos = useQuery({ queryKey: ['op', 'client', id, 'photos'], queryFn: () => unwrap(api.client.GET('/api/identity/clients/{clientId}/documents/photos', { params: { path: { clientId: id! } } })), enabled: !!id })
  const history = useQuery({
    queryKey: ['op', 'client', id, 'bookings'],
    queryFn: () => unwrap(api.client.GET('/api/booking/operator/bookings', { params: { query: { CustomerId: id!, PageSize: 100 } } })),
    enabled: !!id,
  })
  const corporateId = client.data?.clientProfile?.corporateAccountId
  const corporate = useQuery({
    queryKey: ['op', 'corporate', corporateId],
    queryFn: () => unwrap(api.client.GET('/api/identity/corporate-accounts/{id}', { params: { path: { id: corporateId! } } })),
    enabled: !!corporateId,
  })

  if (client.isPending) return <PageLoader />
  if (client.isError) return <ErrorAlert error={client.error} onRetry={() => client.refetch()} />
  const c = client.data
  const p = c.clientProfile
  const refresh = (updated: typeof c) => {
    queryClient.setQueryData(opKeys.client(c.id), updated)
    void queryClient.invalidateQueries({ queryKey: ['op', 'clients'] })
  }

  return (
    <Stack>
      <Breadcrumbs>
        <Anchor component={Link} to="/staff/clients">
          {t('op.clients.title')}
        </Anchor>
        <Text size="sm">{fullName(c)}</Text>
      </Breadcrumbs>
      <Group justify="space-between">
        <Title order={2}>{fullName(c)}</Title>
        {p && (
          <Badge size="lg" variant="light" color={VERIFICATION_COLOR[p.verificationStatus]}>
            {t(`profile.verificationStatus.${p.verificationStatus}`)}
          </Badge>
        )}
      </Group>
      {p?.isBlacklisted && (
        <Alert color="red" icon={<IconBan size={18} />} title={t('op.clients.blacklisted')}>
          {t('op.clients.blacklistReason', { reason: p.blacklistReason ?? '' })}
        </Alert>
      )}
      <Grid gap="lg">
        <Grid.Col span={{ base: 12, md: 5 }}>
          <Stack>
            <Card withBorder radius="md">
              <Text size="sm">{c.email}</Text>
              {p && (
                <>
                  <Text size="sm">{p.phone}</Text>
                  <Text size="sm">IDNP {p.idnp}</Text>
                  <Text size="sm">
                    {t('op.clients.born', { date: formatDate(p.dateOfBirth) })} ({ageOn(p.dateOfBirth)})
                  </Text>
                  <Text size="sm">
                    {p.licenseNumber} · {t('op.clients.license', { category: p.licenseCategory, date: formatDate(p.licenseIssuedOn) })}
                  </Text>
                  <Text size="sm" mt="xs">
                    <b>{t('op.clients.loyalty')}:</b> {t(`tier.${p.loyaltyTier}`)} · {t('op.clients.points', { points: p.loyaltyPoints })}
                  </Text>
                  {p.verificationNote && (
                    <Text size="xs" c="dimmed" mt="xs">
                      {t('profile.verificationNote', { note: p.verificationNote })}
                    </Text>
                  )}
                </>
              )}
            </Card>
            {corporate.data && (
              <Card withBorder radius="md">
                <Group gap="xs">
                  <IconBuilding size={18} />
                  <Text fw={600}>{t('op.clients.corporate')}</Text>
                </Group>
                <Text size="sm">
                  {corporate.data.companyName} · IDNO {corporate.data.idno}
                </Text>
                <Text size="xs" c="dimmed">
                  {corporate.data.frameworkContractNumber}
                </Text>
              </Card>
            )}
          </Stack>
        </Grid.Col>
        <Grid.Col span={{ base: 12, md: 7 }}>
          <Card withBorder radius="md">
            <Title order={4} mb="sm">
              {t('op.clients.documents')}
            </Title>
            {photos.isError ? (
              <ErrorAlert error={photos.error} onRetry={() => photos.refetch()} />
            ) : (photos.data ?? []).length === 0 ? (
              <Text size="sm" c="dimmed">
                {t('op.clients.noPhotos')}
              </Text>
            ) : (
              <SimpleGrid cols={{ base: 1, sm: 2 }}>
                {(photos.data ?? []).map((ph) => (
                  <Stack key={ph.id} gap={4}>
                    <Text size="xs" fw={600}>
                      {ph.kind === 'IdentityCard' ? t('profile.identityCard') : t('profile.drivingLicense')} · {formatDateTime(ph.uploadedAt)}
                    </Text>
                    <AuthImage path={`/api/identity/clients/${c.id}/documents/photos/${ph.id}`} alt={ph.kind} h={160} onOpen={setPhoto} />
                  </Stack>
                ))}
              </SimpleGrid>
            )}
            {p && (
              <Group mt="md">
                <ConfirmAction
                  label={t('op.clients.approve')}
                  color="green"
                  disabled={p.verificationStatus === 'Approved'}
                  message={t('op.clients.approve')}
                  onConfirm={async () => {
                    refresh(await unwrap(api.client.POST('/api/identity/clients/{clientId}/documents/approve', { params: { path: { clientId: c.id } } })))
                    notifySuccess(t('op.clients.approved'))
                  }}
                />
                <ConfirmAction
                  label={t('op.clients.reject')}
                  color="red"
                  variant="light"
                  message={t('op.clients.reject')}
                  withReason
                  reasonLabel={t('op.clients.rejectReason')}
                  onConfirm={async (reason) => {
                    refresh(await unwrap(api.client.POST('/api/identity/clients/{clientId}/documents/reject', { params: { path: { clientId: c.id } }, body: { reason } })))
                    notifySuccess(t('op.clients.rejected'))
                  }}
                />
              </Group>
            )}
          </Card>
        </Grid.Col>
      </Grid>
      <Card withBorder radius="md">
        <Title order={4} mb="sm">
          {t('op.clients.history')}
        </Title>
        {history.isError ? (
          <ErrorAlert error={history.error} onRetry={() => history.refetch()} />
        ) : (history.data?.items ?? []).length === 0 ? (
          <Text size="sm" c="dimmed">
            {t('op.common.none')}
          </Text>
        ) : (
          <Table.ScrollContainer minWidth={640}>
            <Table fz="sm" striped>
              <Table.Tbody>
                {[...(history.data?.items ?? [])].reverse().map((b) => (
                  <Table.Tr key={b.id}>
                    <Table.Td>
                      <Anchor component={Link} to={`/staff/bookings/${b.id}`} ff="monospace" size="sm">
                        {shortId(b.id)}
                      </Anchor>
                    </Table.Td>
                    <Table.Td>
                      {b.registrationNumber} · {b.vehicleName}
                    </Table.Td>
                    <Table.Td>
                      {formatDateTime(b.pickupAt)} → {formatDateTime(b.returnAt)}
                    </Table.Td>
                    <Table.Td>
                      <BookingStatusBadge status={b.status} size="sm" />
                    </Table.Td>
                    <Table.Td ta="right">{formatMoney(b.totalPrice, b.currency)}</Table.Td>
                  </Table.Tr>
                ))}
              </Table.Tbody>
            </Table>
          </Table.ScrollContainer>
        )}
      </Card>
      <Modal opened={photo != null} onClose={() => setPhoto(null)} size="xl" centered>
        {photo && <Image src={photo} alt="" radius="md" />}
      </Modal>
    </Stack>
  )
}

export function CorporateAccountsPage() {
  const { t } = useTranslation()
  const api = useApi()
  const accounts = useQuery({ queryKey: ['op', 'corporate'], queryFn: () => unwrap(api.client.GET('/api/identity/corporate-accounts')) })

  return (
    <Stack>
      <Title order={2}>{t('op.corporate.title')}</Title>
      <Text size="sm" c="dimmed">
        {t('op.corporate.readOnly')}
      </Text>
      {accounts.isError ? (
        <ErrorAlert error={accounts.error} onRetry={() => accounts.refetch()} />
      ) : accounts.isPending ? (
        <Skeleton h={200} />
      ) : accounts.data.length === 0 ? (
        <Empty icon={<IconBuilding />} title={t('op.corporate.empty')} />
      ) : (
        <Accordion variant="separated">
          {accounts.data.map((a) => (
            <Accordion.Item key={a.id} value={a.id}>
              <Accordion.Control>
                <Group justify="space-between" pr="md">
                  <div>
                    <Text fw={600}>{a.companyName}</Text>
                    <Text size="xs" c="dimmed">
                      IDNO {a.idno} · {a.frameworkContractNumber}
                    </Text>
                  </div>
                  <Badge color={a.isActive ? 'green' : 'gray'} variant="light">
                    {a.isActive ? t('op.common.active') : t('op.common.inactive')}
                  </Badge>
                </Group>
              </Accordion.Control>
              <Accordion.Panel>
                <Text size="sm">
                  {t('op.corporate.validity', { from: formatDate(a.contractStart), to: a.contractEnd ? formatDate(a.contractEnd) : t('op.corporate.openEnded') })} · {t('op.corporate.billing')}:{' '}
                  {a.monthlyBilling ? t('op.corporate.monthly') : t('op.corporate.perRental')} · {a.billingEmail}
                </Text>
                <Text size="sm" fw={600} mt="sm">
                  {t('op.corporate.drivers')} ({a.drivers.length})
                </Text>
                <Stack gap={2}>
                  {a.drivers.map((d) => (
                    <Anchor key={d.id} component={Link} to={`/staff/clients/${d.id}`} size="sm">
                      {fullName(d)} · {d.email}
                    </Anchor>
                  ))}
                </Stack>
              </Accordion.Panel>
            </Accordion.Item>
          ))}
        </Accordion>
      )}
    </Stack>
  )
}
