import { useState } from 'react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { useTranslation } from 'react-i18next'
import { Link, useSearchParams } from 'react-router'
import { Anchor, Badge, Button, Card, Group, Modal, PasswordInput, Select, SimpleGrid, Stack, Table, Tabs, Text, TextInput, Title, Tooltip } from '@mantine/core'
import { IconBan, IconLock, IconPlus, IconSearch, IconShieldOff } from '@tabler/icons-react'
import { useApi } from '../../api/ApiProvider'
import { unwrap } from '../../api/http'
import { useAuth } from '../../auth/AuthProvider'
import { Empty, ErrorAlert, PageLoader, notifySuccess } from '../../components/feedback'
import { formatDateTime } from '../../lib/format'
import { ConfirmAction, Pager } from '../operator/components'
import { ALL_ROLES, STAFF_ROLES, admKeys, usePartners, type UserDto, type UserRole } from './common'

const PAGE_SIZE = 25

/** Locked out now after too many failed sign-ins (the server unlocks by itself when the time passes). */
const isLocked = (user: UserDto, now: number) => user.lockoutEndUtc != null && Date.parse(user.lockoutEndUtc) > now

/** New Operator / Mechanic (or Admin) of a company; the user sets up 2FA at the first sign-in when the role requires it. */
export function CreateStaffDialog({ partnerId, onClose }: { partnerId?: string; onClose(): void }) {
  const { t } = useTranslation()
  const api = useApi()
  const queryClient = useQueryClient()
  const partners = usePartners()
  const [form, setForm] = useState({ email: '', firstName: '', lastName: '', password: '', role: 'Operator' as UserRole, partnerId: partnerId ?? null as string | null })
  const create = useMutation({
    mutationFn: () =>
      unwrap(
        api.client.POST('/api/identity/users', {
          body: { email: form.email.trim(), password: form.password, firstName: form.firstName.trim(), lastName: form.lastName.trim(), role: form.role, partnerId: form.role === 'Admin' ? null : form.partnerId },
        }),
      ),
    onSuccess: (user) => {
      void queryClient.invalidateQueries({ queryKey: ['adm', 'users'] })
      notifySuccess(t('adm.users.created', { email: user.email }))
      onClose()
    },
  })
  const set = (key: 'email' | 'firstName' | 'lastName' | 'password') => (e: React.ChangeEvent<HTMLInputElement>) => {
    const value = e.currentTarget.value
    setForm((f) => ({ ...f, [key]: value }))
  }

  return (
    <Modal opened onClose={onClose} title={t('adm.users.new')} size="lg">
      <Stack>
        <SimpleGrid cols={{ base: 1, sm: 2 }}>
          <Select label={t('adm.users.role')} data={STAFF_ROLES.map((r) => ({ value: r, label: t(`roles.${r}`) }))} value={form.role} onChange={(v) => v && setForm((f) => ({ ...f, role: v as UserRole }))} allowDeselect={false} />
          <Select
            label={t('adm.users.partner')}
            data={(partners.data?.items ?? []).map((p) => ({ value: p.id, label: p.name }))}
            value={form.partnerId}
            onChange={(v) => setForm((f) => ({ ...f, partnerId: v }))}
            disabled={form.role === 'Admin' || !!partnerId}
            required={form.role !== 'Admin'}
            searchable
          />
          <TextInput label={t('adm.users.firstName')} value={form.firstName} onChange={set('firstName')} required />
          <TextInput label={t('adm.users.lastName')} value={form.lastName} onChange={set('lastName')} required />
          <TextInput label={t('adm.users.email')} type="email" value={form.email} onChange={set('email')} required />
          <PasswordInput label={t('adm.users.password')} description={t('adm.users.passwordHint')} value={form.password} onChange={set('password')} required />
        </SimpleGrid>
        {form.role !== 'Mechanic' && (
          <Text size="xs" c="dimmed">
            {t('adm.users.twoFactorNote')}
          </Text>
        )}
        {create.isError && <ErrorAlert error={create.error} />}
        <Group justify="flex-end">
          <Button variant="default" onClick={onClose}>
            {t('app.cancel')}
          </Button>
          <Button
            onClick={() => create.mutate()}
            loading={create.isPending}
            disabled={!form.email.trim() || !form.firstName.trim() || !form.lastName.trim() || form.password.length < 8 || (form.role !== 'Admin' && !form.partnerId)}
            data-testid="create-staff"
          >
            {t('adm.users.create')}
          </Button>
        </Group>
      </Stack>
    </Modal>
  )
}

/** The actions on one account: deactivate / activate, unlock, reset 2FA (with a reason, kept in the audit journal). */
function UserActions({ user, onChanged }: { user: UserDto; onChanged(): void }) {
  const { t } = useTranslation()
  const api = useApi()
  const { user: me } = useAuth()
  const [now] = useState(() => Date.now()) // the moment the row was shown (a lockout ends by itself later)
  const locked = isLocked(user, now)
  const self = me?.id === user.id
  const path = { params: { path: { userId: user.id } } }
  return (
    <Group gap={4} wrap="nowrap" justify="flex-end">
      {locked && (
        <ConfirmAction
          size="xs"
          variant="light"
          color="orange"
          leftSection={<IconLock size={14} />}
          label={t('adm.users.unlock')}
          message={t('adm.users.unlockText', { email: user.email })}
          onConfirm={async () => (await unwrap(api.client.POST('/api/identity/users/{userId}/unlock', path)), onChanged())}
        />
      )}
      {user.twoFactorEnabled && !self && (
        <ConfirmAction
          size="xs"
          variant="light"
          color="grape"
          leftSection={<IconShieldOff size={14} />}
          label={t('adm.users.reset2fa')}
          message={t('adm.users.reset2faText', { email: user.email })}
          withReason
          onConfirm={async (reason) => (await unwrap(api.client.POST('/api/identity/users/{userId}/two-factor/reset', { ...path, body: { reason } })), onChanged())}
          data-testid="reset-2fa"
        />
      )}
      {!self &&
        (user.isActive ? (
          <ConfirmAction
            size="xs"
            variant="subtle"
            color="red"
            label={t('adm.users.deactivate')}
            message={t('adm.users.deactivateText', { email: user.email })}
            withReason
            onConfirm={async (reason) => (await unwrap(api.client.POST('/api/identity/users/{userId}/deactivate', { ...path, body: { reason } })), onChanged())}
          />
        ) : (
          <ConfirmAction
            size="xs"
            variant="subtle"
            color="teal"
            label={t('adm.users.activate')}
            message={t('adm.users.activateText', { email: user.email })}
            onConfirm={async () => (await unwrap(api.client.POST('/api/identity/users/{userId}/activate', path)), onChanged())}
          />
        ))}
    </Group>
  )
}

function UsersTab() {
  const { t } = useTranslation()
  const api = useApi()
  const queryClient = useQueryClient()
  const partners = usePartners()
  const [params, setParams] = useSearchParams()
  const [creating, setCreating] = useState(false)
  const [text, setText] = useState(params.get('q') ?? '')
  const [shownAt] = useState(() => Date.now())
  const role = (params.get('role') as UserRole | null) ?? null
  const partnerId = params.get('partner')
  const state = params.get('state')
  const page = Number(params.get('page') ?? 1)
  const query = {
    Role: role ?? undefined,
    PartnerId: partnerId ?? undefined,
    IsActive: state === 'active' ? true : state === 'inactive' ? false : undefined,
    LockedOut: state === 'locked' ? true : undefined,
    Text: params.get('q') ?? undefined,
    Page: page,
    PageSize: PAGE_SIZE,
  }
  const users = useQuery({ queryKey: admKeys.users(query), queryFn: () => unwrap(api.client.GET('/api/identity/users', { params: { query } })), placeholderData: (p) => p })
  const set = (key: string, value: string | null) =>
    setParams((p) => {
      if (value) p.set(key, value)
      else p.delete(key)
      p.delete('page')
      return p
    })
  const partnerName = (id: string | null | undefined) => (partners.data?.items ?? []).find((p) => p.id === id)?.name ?? '—'

  return (
    <Stack>
      <Group align="flex-end" wrap="wrap">
        <TextInput
          label={t('adm.users.search')}
          leftSection={<IconSearch size={16} />}
          value={text}
          onChange={(e) => setText(e.currentTarget.value)}
          onKeyDown={(e) => e.key === 'Enter' && set('q', text.trim() || null)}
          onBlur={() => set('q', text.trim() || null)}
          w={240}
        />
        <Select label={t('adm.users.role')} placeholder={t('op.common.all')} data={ALL_ROLES.map((r) => ({ value: r, label: t(`roles.${r}`) }))} value={role} onChange={(v) => set('role', v)} clearable w={150} />
        <Select label={t('adm.users.partner')} placeholder={t('op.common.all')} data={(partners.data?.items ?? []).map((p) => ({ value: p.id, label: p.name }))} value={partnerId} onChange={(v) => set('partner', v)} clearable searchable w={220} />
        <Select
          label={t('adm.users.state')}
          placeholder={t('op.common.all')}
          data={['active', 'inactive', 'locked'].map((s) => ({ value: s, label: t(`adm.users.stateName.${s}`) }))}
          value={state}
          onChange={(v) => set('state', v)}
          clearable
          w={160}
        />
        <Button ml="auto" leftSection={<IconPlus size={16} />} onClick={() => setCreating(true)} data-testid="new-staff">
          {t('adm.users.new')}
        </Button>
      </Group>
      {users.isError ? (
        <ErrorAlert error={users.error} onRetry={() => users.refetch()} />
      ) : !users.data ? (
        <PageLoader />
      ) : users.data.items.length === 0 ? (
        <Empty title={t('adm.users.empty')} />
      ) : (
        <Card withBorder radius="md" p={0}>
          <Table.ScrollContainer minWidth={900}>
            <Table striped fz="sm" verticalSpacing="xs">
              <Table.Thead>
                <Table.Tr>
                  <Table.Th>{t('adm.users.name')}</Table.Th>
                  <Table.Th>{t('adm.users.role')}</Table.Th>
                  <Table.Th>{t('adm.users.partner')}</Table.Th>
                  <Table.Th>{t('adm.users.state')}</Table.Th>
                  <Table.Th>{t('adm.users.lastLogin')}</Table.Th>
                  <Table.Th />
                </Table.Tr>
              </Table.Thead>
              <Table.Tbody>
                {users.data.items.map((u) => {
                  const locked = isLocked(u, shownAt)
                  return (
                    <Table.Tr key={u.id} data-testid="user-row">
                      <Table.Td>
                        {u.role === 'Client' ? (
                          <Anchor component={Link} to={`/staff/clients/${u.id}`} fw={600}>
                            {u.firstName} {u.lastName}
                          </Anchor>
                        ) : (
                          <Text fw={600} size="sm">
                            {u.firstName} {u.lastName}
                          </Text>
                        )}
                        <Text size="xs" c="dimmed">
                          {u.email}
                        </Text>
                      </Table.Td>
                      <Table.Td>{t(`roles.${u.role}`)}</Table.Td>
                      <Table.Td>{u.partnerId ? partnerName(u.partnerId) : '—'}</Table.Td>
                      <Table.Td>
                        <Group gap={4}>
                          <Badge size="sm" variant="light" color={u.isActive ? 'teal' : 'gray'}>
                            {u.isActive ? t('op.common.active') : t('op.common.inactive')}
                          </Badge>
                          {locked && (
                            <Tooltip label={t('adm.users.lockedUntil', { date: formatDateTime(u.lockoutEndUtc) })}>
                              <Badge size="sm" color="orange">
                                {t('adm.users.stateName.locked')}
                              </Badge>
                            </Tooltip>
                          )}
                          {u.twoFactorEnabled && (
                            <Badge size="sm" variant="outline" color="grape">
                              2FA
                            </Badge>
                          )}
                        </Group>
                      </Table.Td>
                      <Table.Td>{u.lastLoginAt ? formatDateTime(u.lastLoginAt) : '—'}</Table.Td>
                      <Table.Td>
                        <UserActions user={u} onChanged={() => void queryClient.invalidateQueries({ queryKey: ['adm', 'users'] })} />
                      </Table.Td>
                    </Table.Tr>
                  )
                })}
              </Table.Tbody>
            </Table>
          </Table.ScrollContainer>
        </Card>
      )}
      {users.data && <Pager page={page} total={users.data.totalCount} pageSize={PAGE_SIZE} onChange={(p) => setParams((prev) => (prev.set('page', String(p)), prev))} />}
      {creating && <CreateStaffDialog onClose={() => setCreating(false)} />}
    </Stack>
  )
}

/** The blacklisted clients and adding one (search a client, reason). */
function BlacklistTab() {
  const { t } = useTranslation()
  const api = useApi()
  const queryClient = useQueryClient()
  const [search, setSearch] = useState('')
  const [term, setTerm] = useState('')
  const listed = useQuery({
    queryKey: ['adm', 'blacklist'],
    queryFn: () => unwrap(api.client.GET('/api/identity/clients', { params: { query: { IsBlacklisted: true, PageSize: 100 } } })),
  })
  const found = useQuery({
    queryKey: ['adm', 'blacklist', 'search', term],
    queryFn: () => unwrap(api.client.GET('/api/identity/clients', { params: { query: { Text: term, IsBlacklisted: false, PageSize: 10 } } })),
    enabled: term.length >= 2,
  })
  const changed = () => void queryClient.invalidateQueries({ queryKey: ['adm', 'blacklist'] })

  return (
    <SimpleGrid cols={{ base: 1, lg: 2 }} spacing="lg">
      <Card withBorder radius="md">
        <Title order={5} mb="sm">
          {t('adm.blacklist.listed', { count: listed.data?.totalCount ?? 0 })}
        </Title>
        {listed.isError ? (
          <ErrorAlert error={listed.error} />
        ) : (listed.data?.items.length ?? 0) === 0 ? (
          <Text c="dimmed" size="sm">
            {t('adm.blacklist.none')}
          </Text>
        ) : (
          <Stack gap="xs">
            {listed.data!.items.map((c) => (
              <Group key={c.id} justify="space-between" wrap="nowrap" data-testid="blacklisted">
                <div>
                  <Anchor component={Link} to={`/staff/clients/${c.id}`} fw={600} size="sm">
                    {c.firstName} {c.lastName}
                  </Anchor>
                  <Text size="xs" c="dimmed">
                    {c.email} · {c.clientProfile?.blacklistReason} · {formatDateTime(c.clientProfile?.blacklistedAt)}
                  </Text>
                </div>
                <ConfirmAction
                  size="xs"
                  variant="light"
                  color="teal"
                  label={t('adm.blacklist.remove')}
                  message={t('adm.blacklist.removeText', { email: c.email })}
                  onConfirm={async () => (await unwrap(api.client.DELETE('/api/identity/clients/{clientId}/blacklist', { params: { path: { clientId: c.id } } })), changed())}
                />
              </Group>
            ))}
          </Stack>
        )}
      </Card>
      <Card withBorder radius="md">
        <Title order={5} mb="sm">
          {t('adm.blacklist.add')}
        </Title>
        <TextInput
          placeholder={t('adm.blacklist.searchPlaceholder')}
          leftSection={<IconSearch size={16} />}
          value={search}
          onChange={(e) => setSearch(e.currentTarget.value)}
          onKeyDown={(e) => e.key === 'Enter' && setTerm(search.trim())}
          rightSection={
            <Button size="compact-xs" variant="subtle" onClick={() => setTerm(search.trim())}>
              {t('adm.blacklist.find')}
            </Button>
          }
          rightSectionWidth={70}
          aria-label={t('adm.blacklist.searchPlaceholder')}
        />
        <Stack gap="xs" mt="sm">
          {(found.data?.items ?? []).map((c) => (
            <Group key={c.id} justify="space-between" wrap="nowrap" data-testid="blacklist-candidate">
              <div>
                <Text fw={600} size="sm">
                  {c.firstName} {c.lastName}
                </Text>
                <Text size="xs" c="dimmed">
                  {c.email}
                </Text>
              </div>
              <ConfirmAction
                size="xs"
                color="red"
                leftSection={<IconBan size={14} />}
                label={t('adm.blacklist.addButton')}
                message={t('adm.blacklist.addText', { email: c.email })}
                withReason
                onConfirm={async (reason) => (
                  await unwrap(api.client.POST('/api/identity/clients/{clientId}/blacklist', { params: { path: { clientId: c.id } }, body: { reason } })), changed(), setTerm('')
                )}
              />
            </Group>
          ))}
          {term.length >= 2 && found.data?.items.length === 0 && (
            <Text size="sm" c="dimmed">
              {t('adm.blacklist.noMatch')}
            </Text>
          )}
        </Stack>
      </Card>
    </SimpleGrid>
  )
}

/** /staff/users — accounts of the platform (filters, staff creation, deactivate, unlock, reset 2FA) and the blacklist. */
export function UsersPage() {
  const { t } = useTranslation()
  const [params, setParams] = useSearchParams()
  const tab = params.get('tab') ?? 'users'
  return (
    <Stack>
      <Title order={2}>{t('adm.users.title')}</Title>
      <Tabs value={tab} onChange={(v) => setParams(v === 'users' ? {} : { tab: v ?? 'users' })}>
        <Tabs.List>
          <Tabs.Tab value="users">{t('adm.users.tabUsers')}</Tabs.Tab>
          <Tabs.Tab value="blacklist" leftSection={<IconBan size={14} />}>
            {t('adm.users.tabBlacklist')}
          </Tabs.Tab>
        </Tabs.List>
      </Tabs>
      {tab === 'blacklist' ? <BlacklistTab /> : <UsersTab />}
    </Stack>
  )
}
