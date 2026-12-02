import { useState } from 'react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { useTranslation } from 'react-i18next'
import { useSearchParams } from 'react-router'
import { Accordion, Alert, Badge, Button, Card, Code, Group, Loader, Select, SimpleGrid, Stack, Table, Tabs, Text, TextInput, Title, Tooltip } from '@mantine/core'
import { IconAlertTriangle, IconCircleCheck, IconRefresh, IconSend } from '@tabler/icons-react'
import { useApi } from '../../api/ApiProvider'
import { unwrap } from '../../api/http'
import { allPartners } from '../../api/partnerScope'
import { Empty, ErrorAlert, PageLoader, notifySuccess, useNotifyError } from '../../components/feedback'
import { formatDateTime, shortId } from '../../lib/format'
import { ConfirmAction, Pager, StatTile } from '../operator/components'
import { admKeys, usePartners, type HealthReport, type NotificationLogDto } from './common'

const STATUS_COLORS: Record<NotificationLogDto['status'], string> = { Pending: 'yellow', Sent: 'teal', Failed: 'orange', Abandoned: 'red' }
const HEALTH_COLORS: Record<string, string> = { Healthy: 'teal', Degraded: 'yellow', Unhealthy: 'red' }

/** Notification log: every message per channel and recipient, filters, resend (failed / abandoned ones). */
function NotificationsTab() {
  const { t } = useTranslation()
  const api = useApi()
  const queryClient = useQueryClient()
  const notifyError = useNotifyError()
  const [status, setStatus] = useState<NotificationLogDto['status'] | null>(null)
  const [channel, setChannel] = useState<NotificationLogDto['channel'] | null>(null)
  const [topic, setTopic] = useState<string | null>(null)
  const [destination, setDestination] = useState('')
  const [page, setPage] = useState(1)
  const topics = useQuery({ queryKey: ['adm', 'topics'], queryFn: () => unwrap(api.client.GET('/api/notifications/topics', {})), staleTime: 600_000 })
  const query = { status: status ?? undefined, channel: channel ?? undefined, topic: topic ?? undefined, destination: destination.trim() || undefined, page, pageSize: 25 }
  const log = useQuery({ queryKey: admKeys.notifications(query), queryFn: () => unwrap(api.client.GET('/api/notifications/admin/log', { params: { query } })), placeholderData: (p) => p })
  const resend = useMutation({
    mutationFn: (id: string) => unwrap(api.client.POST('/api/notifications/admin/log/{id}/resend', { params: { path: { id } } })),
    onSuccess: () => {
      notifySuccess(t('adm.system.resent'))
      void queryClient.invalidateQueries({ queryKey: ['adm', 'notifications'] })
    },
    onError: notifyError,
  })

  return (
    <Stack>
      <Group align="flex-end" wrap="wrap">
        <Select label={t('adm.system.status')} placeholder={t('op.common.all')} data={(['Pending', 'Sent', 'Failed', 'Abandoned'] as const).map((s) => ({ value: s, label: t(`adm.system.deliveryStatus.${s}`) }))} value={status} onChange={(v) => (setStatus(v as typeof status), setPage(1))} clearable w={160} />
        <Select label={t('adm.system.channel')} placeholder={t('op.common.all')} data={(['Email', 'Sms', 'InApp'] as const).map((c) => ({ value: c, label: t(`channel.${c}`) }))} value={channel} onChange={(v) => (setChannel(v as typeof channel), setPage(1))} clearable w={150} />
        <Select label={t('adm.system.topic')} placeholder={t('op.common.all')} data={[...new Set((topics.data ?? []).map((x) => x.topic))].map((topic) => ({ value: topic, label: t(`topic.${topic}`, { defaultValue: topic }) }))} value={topic} onChange={(v) => (setTopic(v), setPage(1))} clearable searchable w={230} />
        <TextInput label={t('adm.system.destination')} value={destination} onChange={(e) => (setDestination(e.currentTarget.value), setPage(1))} w={220} />
      </Group>
      {log.isError ? (
        <ErrorAlert error={log.error} onRetry={() => log.refetch()} />
      ) : !log.data ? (
        <PageLoader />
      ) : log.data.items.length === 0 ? (
        <Empty title={t('adm.system.noNotifications')} />
      ) : (
        <Card withBorder radius="md" p={0}>
          <Table.ScrollContainer minWidth={900}>
            <Table striped fz="sm">
              <Table.Thead>
                <Table.Tr>
                  <Table.Th>{t('adm.system.queuedAt')}</Table.Th>
                  <Table.Th>{t('adm.system.topic')}</Table.Th>
                  <Table.Th>{t('adm.system.channel')}</Table.Th>
                  <Table.Th>{t('adm.system.destination')}</Table.Th>
                  <Table.Th>{t('adm.system.status')}</Table.Th>
                  <Table.Th ta="right">{t('adm.system.attempts')}</Table.Th>
                  <Table.Th />
                </Table.Tr>
              </Table.Thead>
              <Table.Tbody>
                {log.data.items.map((n) => (
                  <Table.Tr key={n.id} data-testid="notification-row">
                    <Table.Td>{formatDateTime(n.queuedAt)}</Table.Td>
                    <Table.Td>
                      <Text size="sm">{t(`topic.${n.topic}`, { defaultValue: n.topic })}</Text>
                      <Text size="xs" c="dimmed" lineClamp={1}>
                        {n.subject}
                      </Text>
                    </Table.Td>
                    <Table.Td>{t(`channel.${n.channel}`)}</Table.Td>
                    <Table.Td>{n.destination}</Table.Td>
                    <Table.Td>
                      <Tooltip label={n.lastError ?? ''} disabled={!n.lastError}>
                        <Badge color={STATUS_COLORS[n.status]} variant="light">
                          {t(`adm.system.deliveryStatus.${n.status}`)}
                        </Badge>
                      </Tooltip>
                    </Table.Td>
                    <Table.Td ta="right">{n.attempts}</Table.Td>
                    <Table.Td ta="right">
                      <Button size="xs" variant="light" leftSection={<IconSend size={14} />} onClick={() => resend.mutate(n.id)} loading={resend.isPending && resend.variables === n.id} data-testid="resend">
                        {t('adm.system.resend')}
                      </Button>
                    </Table.Td>
                  </Table.Tr>
                ))}
              </Table.Tbody>
            </Table>
          </Table.ScrollContainer>
        </Card>
      )}
      {log.data && <Pager page={page} total={log.data.totalCount} pageSize={25} onChange={setPage} />}
    </Stack>
  )
}

/** The undelivered messages of one module's outbox, with retry. */
function OutboxMessages({ module, deadLettered }: { module: string; deadLettered: boolean }) {
  const { t } = useTranslation()
  const api = useApi()
  const queryClient = useQueryClient()
  const notifyError = useNotifyError()
  const messages = useQuery({
    queryKey: admKeys.outboxMessages(module, deadLettered),
    queryFn: () => unwrap(api.client.GET('/api/admin/system/outbox/{module}/messages', { params: { path: { module }, query: { deadLettered } } })),
  })
  const retry = useMutation({
    mutationFn: (messageId: string) => unwrap(api.client.POST('/api/admin/system/outbox/{module}/messages/{messageId}/retry', { params: { path: { module, messageId } } })),
    onSuccess: () => {
      notifySuccess(t('adm.system.requeued', { count: 1 }))
      void queryClient.invalidateQueries({ queryKey: admKeys.outbox })
    },
    onError: notifyError,
  })
  if (messages.isError) return <ErrorAlert error={messages.error} />
  if (!messages.data) return <Loader size="sm" />
  if (messages.data.length === 0)
    return (
      <Text size="sm" c="dimmed">
        {t('adm.system.noMessages')}
      </Text>
    )
  return (
    <Table fz="xs" striped>
      <Table.Tbody>
        {messages.data.map((m) => (
          <Table.Tr key={m.id} data-testid="outbox-message">
            <Table.Td>{formatDateTime(m.occurredOnUtc)}</Table.Td>
            <Table.Td>
              <Code>{m.type.split(',')[0].split('.').pop()}</Code>
            </Table.Td>
            <Table.Td>{t('adm.system.attemptsCount', { count: m.attempts })}</Table.Td>
            <Table.Td>
              <Text size="xs" c="red" lineClamp={2}>
                {m.lastError}
              </Text>
            </Table.Td>
            <Table.Td ta="right">
              <Button size="compact-xs" variant="light" leftSection={<IconRefresh size={12} />} onClick={() => retry.mutate(m.id)} loading={retry.isPending && retry.variables === m.id}>
                {t('adm.system.retry')}
              </Button>
            </Table.Td>
          </Table.Tr>
        ))}
      </Table.Tbody>
    </Table>
  )
}

/** Every module's outbox: waiting and dead-lettered messages, retry one or all. */
export function OutboxTab() {
  const { t } = useTranslation()
  const api = useApi()
  const queryClient = useQueryClient()
  const outbox = useQuery({ queryKey: admKeys.outbox, queryFn: () => unwrap(api.client.GET('/api/admin/system/outbox', {})), refetchInterval: 15_000 })
  if (outbox.isError) return <ErrorAlert error={outbox.error} onRetry={() => outbox.refetch()} />
  if (!outbox.data) return <PageLoader />
  const dead = outbox.data.reduce((s, o) => s + o.deadLettered, 0)
  const waiting = outbox.data.reduce((s, o) => s + o.pending, 0)

  return (
    <Stack>
      <SimpleGrid cols={{ base: 2, sm: 3 }}>
        <StatTile label={t('adm.system.modules')} value={outbox.data.length} />
        <StatTile label={t('adm.system.pending')} value={waiting} color="yellow" />
        <StatTile label={t('adm.system.deadLettered')} value={dead} color={dead > 0 ? 'red' : 'teal'} />
      </SimpleGrid>
      <Text size="sm" c="dimmed">
        {t('adm.system.outboxHint')}
      </Text>
      <Accordion variant="separated" multiple>
        {outbox.data.map((o) => (
          <Accordion.Item key={o.module} value={o.module} data-testid="outbox-module">
            <Accordion.Control>
              <Group justify="space-between" pr="md">
                <Text fw={600}>{o.module}</Text>
                <Group gap="xs">
                  <Badge color={o.pending > 0 ? 'yellow' : 'gray'} variant="light">
                    {t('adm.system.pendingCount', { count: o.pending })}
                  </Badge>
                  <Badge color={o.deadLettered > 0 ? 'red' : 'gray'} variant="light">
                    {t('adm.system.deadCount', { count: o.deadLettered })}
                  </Badge>
                </Group>
              </Group>
            </Accordion.Control>
            <Accordion.Panel>
              <Stack>
                {o.oldestPendingUtc && (
                  <Text size="xs" c="dimmed">
                    {t('adm.system.oldest', { date: formatDateTime(o.oldestPendingUtc) })}
                  </Text>
                )}
                <Group justify="space-between">
                  <Text size="sm" fw={600}>
                    {t('adm.system.deadLettered')}
                  </Text>
                  {o.deadLettered > 0 && (
                    <ConfirmAction
                      size="xs"
                      color="orange"
                      label={t('adm.system.retryAll')}
                      message={t('adm.system.retryAllText', { count: o.deadLettered, module: o.module })}
                      onConfirm={async () => {
                        const result = await unwrap(api.client.POST('/api/admin/system/outbox/{module}/retry-dead-lettered', { params: { path: { module: o.module } } }))
                        notifySuccess(t('adm.system.requeued', { count: result.requeued }))
                        await queryClient.invalidateQueries({ queryKey: admKeys.outbox })
                      }}
                    />
                  )}
                </Group>
                <OutboxMessages module={o.module} deadLettered />
                {o.pending > 0 && (
                  <>
                    <Text size="sm" fw={600}>
                      {t('adm.system.pending')}
                    </Text>
                    <OutboxMessages module={o.module} deadLettered={false} />
                  </>
                )}
              </Stack>
            </Accordion.Panel>
          </Accordion.Item>
        ))}
      </Accordion>
    </Stack>
  )
}

/** /health and the background jobs with their last run. */
function HealthTab() {
  const { t } = useTranslation()
  const api = useApi()
  const health = useQuery({
    queryKey: admKeys.health,
    queryFn: async () => (await (await api.authFetch(new Request(`${api.baseUrl}/health`))).json()) as HealthReport,
    refetchInterval: 15_000,
  })
  const jobs = useQuery({ queryKey: admKeys.jobs, queryFn: () => unwrap(api.client.GET('/api/admin/system/jobs', {})), refetchInterval: 15_000 })

  return (
    <Stack>
      {health.isError ? (
        <ErrorAlert error={health.error} onRetry={() => health.refetch()} />
      ) : !health.data ? (
        <PageLoader />
      ) : (
        <Card withBorder radius="md">
          <Group justify="space-between" mb="sm">
            <Title order={5}>{t('adm.system.health')}</Title>
            <Badge size="lg" color={HEALTH_COLORS[health.data.status]} data-testid="health-status">
              {t(`adm.system.healthStatus.${health.data.status}`)} · {health.data.durationMs} ms
            </Badge>
          </Group>
          <SimpleGrid cols={{ base: 1, md: 3 }}>
            {Object.entries(health.data.checks).map(([name, check]) => (
              <Alert key={name} color={HEALTH_COLORS[check.status] ?? 'gray'} title={name} icon={check.status === 'Healthy' ? <IconCircleCheck /> : <IconAlertTriangle />}>
                <Text size="sm">{check.description}</Text>
                {check.error && (
                  <Text size="xs" c="red">
                    {check.error}
                  </Text>
                )}
              </Alert>
            ))}
          </SimpleGrid>
        </Card>
      )}
      <Card withBorder radius="md" p={0}>
        <Title order={5} p="sm">
          {t('adm.system.jobs')}
        </Title>
        {jobs.isError ? (
          <ErrorAlert error={jobs.error} />
        ) : (
          <Table striped fz="sm">
            <Table.Thead>
              <Table.Tr>
                <Table.Th>{t('adm.system.job')}</Table.Th>
                <Table.Th>{t('adm.system.lastRun')}</Table.Th>
                <Table.Th>{t('adm.system.interval')}</Table.Th>
                <Table.Th>{t('adm.system.status')}</Table.Th>
              </Table.Tr>
            </Table.Thead>
            <Table.Tbody>
              {(jobs.data ?? []).map((j) => (
                <Table.Tr key={j.name} data-testid="job-row">
                  <Table.Td>
                    <Code>{j.name}</Code>
                  </Table.Td>
                  <Table.Td>{formatDateTime(j.lastRunUtc)}</Table.Td>
                  <Table.Td>{j.expectedIntervalSeconds >= 3600 ? `${Math.round(j.expectedIntervalSeconds / 3600)} h` : j.expectedIntervalSeconds >= 60 ? `${Math.round(j.expectedIntervalSeconds / 60)} min` : `${j.expectedIntervalSeconds} s`}</Table.Td>
                  <Table.Td>
                    <Tooltip label={j.lastError ?? ''} disabled={!j.lastError}>
                      <Badge color={!j.lastSucceeded ? 'red' : j.late ? 'orange' : 'teal'} variant="light">
                        {!j.lastSucceeded ? t('adm.system.jobFailed') : j.late ? t('adm.system.jobLate') : t('adm.system.jobOk')}
                      </Badge>
                    </Tooltip>
                  </Table.Td>
                </Table.Tr>
              ))}
            </Table.Tbody>
          </Table>
        )}
      </Card>
    </Stack>
  )
}

/** The global audit: the Admin's actions (Identity) and the booking commands (Booking), with filters. */
function AuditTab() {
  const { t } = useTranslation()
  const api = useApi()
  const partners = usePartners()
  const [kind, setKind] = useState<'admin' | 'bookings'>('admin')
  const [text, setText] = useState('')
  const [succeeded, setSucceeded] = useState<string | null>(null)
  const [partnerId, setPartnerId] = useState<string | null>(null)
  const [action, setAction] = useState('')
  const [page, setPage] = useState(1)
  const ok = succeeded == null ? undefined : succeeded === 'ok'
  const adminQuery = { Text: text.trim() || undefined, Succeeded: ok, Page: page, PageSize: 25 }
  const bookingQuery = { PartnerId: partnerId ?? undefined, Action: action.trim() || undefined, Succeeded: ok, Page: page, PageSize: 25 }
  const admin = useQuery({
    queryKey: admKeys.audit('admin', adminQuery),
    queryFn: () => unwrap(api.client.GET('/api/identity/admin/audit', { params: { query: adminQuery } })),
    enabled: kind === 'admin',
    placeholderData: (p) => p,
  })
  const bookings = useQuery({
    queryKey: admKeys.audit('bookings', bookingQuery),
    queryFn: () => unwrap(api.client.GET('/api/booking/operator/audit', { params: { query: bookingQuery }, ...(partnerId ? {} : allPartners) })),
    enabled: kind === 'bookings',
    placeholderData: (p) => p,
  })
  const partnerName = (id: string) => (partners.data?.items ?? []).find((p) => p.id === id)?.name ?? shortId(id)
  const current = kind === 'admin' ? admin : bookings

  return (
    <Stack>
      <Group align="flex-end" wrap="wrap">
        <Select
          label={t('adm.system.auditKind')}
          data={[
            { value: 'admin', label: t('adm.system.auditAdmin') },
            { value: 'bookings', label: t('adm.system.auditBookings') },
          ]}
          value={kind}
          onChange={(v) => (setKind((v as typeof kind) ?? 'admin'), setPage(1))}
          allowDeselect={false}
          w={220}
        />
        {kind === 'admin' ? (
          <TextInput label={t('adm.system.auditText')} value={text} onChange={(e) => (setText(e.currentTarget.value), setPage(1))} w={240} />
        ) : (
          <>
            <Select label={t('adm.users.partner')} placeholder={t('op.common.all')} data={(partners.data?.items ?? []).map((p) => ({ value: p.id, label: p.name }))} value={partnerId} onChange={(v) => (setPartnerId(v), setPage(1))} clearable w={220} />
            <TextInput label={t('adm.system.command')} placeholder="Confirm, Cancel…" value={action} onChange={(e) => (setAction(e.currentTarget.value), setPage(1))} w={170} />
          </>
        )}
        <Select
          label={t('adm.system.result')}
          placeholder={t('op.common.all')}
          data={[
            { value: 'ok', label: t('adm.system.resultOk') },
            { value: 'failed', label: t('adm.system.resultFailed') },
          ]}
          value={succeeded}
          onChange={(v) => (setSucceeded(v), setPage(1))}
          clearable
          w={150}
        />
      </Group>
      {current.isError ? (
        <ErrorAlert error={current.error} onRetry={() => current.refetch()} />
      ) : !current.data ? (
        <PageLoader />
      ) : current.data.items.length === 0 ? (
        <Empty title={t('adm.system.noAudit')} />
      ) : (
        <Card withBorder radius="md" p={0}>
          <Table.ScrollContainer minWidth={860}>
            <Table striped fz="sm">
              <Table.Tbody>
                {kind === 'admin'
                  ? admin.data!.items.map((e) => (
                      <Table.Tr key={e.id} data-testid="audit-row">
                        <Table.Td w={150}>{formatDateTime(e.atUtc)}</Table.Td>
                        <Table.Td>{e.actorEmail ?? '—'}</Table.Td>
                        <Table.Td>
                          <Text size="sm" fw={600}>
                            {e.action}
                          </Text>
                          <Text size="xs" c="dimmed">
                            {e.method} {e.path}
                          </Text>
                          {e.details && (
                            <Code block fz="xs" mt={4} style={{ whiteSpace: 'pre-wrap', wordBreak: 'break-all' }}>
                              {e.details}
                            </Code>
                          )}
                        </Table.Td>
                        <Table.Td w={90}>
                          <Badge color={e.succeeded ? 'teal' : 'red'} variant="light">
                            {e.statusCode}
                          </Badge>
                        </Table.Td>
                      </Table.Tr>
                    ))
                  : bookings.data!.items.map((e) => (
                      <Table.Tr key={e.id} data-testid="audit-row">
                        <Table.Td w={150}>{formatDateTime(e.performedAt)}</Table.Td>
                        <Table.Td>{partnerName(e.partnerId)}</Table.Td>
                        <Table.Td>
                          <Text size="sm" fw={600}>
                            {e.kind === 'Undo' ? '↶ ' : ''}
                            {e.action} · #{shortId(e.bookingId)}
                          </Text>
                          <Text size="xs" c="dimmed">
                            {e.performedByRole ?? '—'} · {e.parameters}
                          </Text>
                        </Table.Td>
                        <Table.Td w={140}>
                          <Badge color={e.succeeded ? 'teal' : 'red'} variant="light">
                            {e.succeeded ? t('adm.system.resultOk') : (e.errorCode ?? t('adm.system.resultFailed'))}
                          </Badge>
                        </Table.Td>
                      </Table.Tr>
                    ))}
              </Table.Tbody>
            </Table>
          </Table.ScrollContainer>
        </Card>
      )}
      {current.data && <Pager page={page} total={current.data.totalCount} pageSize={25} onChange={setPage} />}
    </Stack>
  )
}

/** GDPR requests (exports, erasures) with their outcome. */
function PrivacyTab() {
  const { t } = useTranslation()
  const api = useApi()
  const [kind, setKind] = useState<'Export' | 'Erasure' | null>(null)
  const [page, setPage] = useState(1)
  const query = { Kind: kind ?? undefined, Page: page, PageSize: 25 }
  const requests = useQuery({ queryKey: admKeys.privacy(query), queryFn: () => unwrap(api.client.GET('/api/identity/admin/privacy-requests', { params: { query } })), placeholderData: (p) => p })
  return (
    <Stack>
      <Select label={t('adm.system.privacyKind')} placeholder={t('op.common.all')} data={(['Export', 'Erasure'] as const).map((k) => ({ value: k, label: t(`adm.system.privacyKindName.${k}`) }))} value={kind} onChange={(v) => (setKind(v as typeof kind), setPage(1))} clearable w={200} />
      {requests.isError ? (
        <ErrorAlert error={requests.error} onRetry={() => requests.refetch()} />
      ) : !requests.data ? (
        <PageLoader />
      ) : requests.data.items.length === 0 ? (
        <Empty title={t('adm.system.noPrivacy')} />
      ) : (
        <Card withBorder radius="md" p={0}>
          <Table striped fz="sm">
            <Table.Tbody>
              {requests.data.items.map((r) => (
                <Table.Tr key={r.id} data-testid="privacy-row">
                  <Table.Td>{formatDateTime(r.atUtc)}</Table.Td>
                  <Table.Td>{t(`adm.system.privacyKindName.${r.kind}`)}</Table.Td>
                  <Table.Td>{r.subjectErased ? <Text size="sm" c="dimmed">{t('adm.system.erasedSubject', { id: shortId(r.subjectId) })}</Text> : r.subjectLabel}</Table.Td>
                  <Table.Td>{r.byAdmin ? t('adm.system.byAdmin') : t('adm.system.byClient')}</Table.Td>
                  <Table.Td>
                    <Badge color={r.status === 'Completed' ? 'teal' : 'orange'} variant="light">
                      {t(`adm.system.privacyStatus.${r.status}`)}
                    </Badge>
                  </Table.Td>
                  <Table.Td>
                    <Text size="xs" c="dimmed">
                      {r.detail}
                    </Text>
                  </Table.Td>
                </Table.Tr>
              ))}
            </Table.Tbody>
          </Table>
        </Card>
      )}
      {requests.data && <Pager page={page} total={requests.data.totalCount} pageSize={25} onChange={setPage} />}
    </Stack>
  )
}

/** Consent versions and how many users granted them; the effective settings (read-only, without secrets). */
function SettingsTab() {
  const { t } = useTranslation()
  const api = useApi()
  const consents = useQuery({ queryKey: admKeys.consents, queryFn: () => unwrap(api.client.GET('/api/identity/admin/consents', {})) })
  const settings = useQuery({ queryKey: admKeys.settings, queryFn: () => unwrap(api.client.GET('/api/admin/system/settings', {})) })
  const sections = [...new Set((settings.data ?? []).map((s) => s.section))]

  return (
    <Stack>
      <Card withBorder radius="md">
        <Title order={5} mb="sm">
          {t('adm.system.consents')}
        </Title>
        {consents.isError ? (
          <ErrorAlert error={consents.error} />
        ) : !consents.data ? (
          <Loader size="sm" />
        ) : (
          <>
            <Table fz="sm" data-testid="consents">
              <Table.Thead>
                <Table.Tr>
                  <Table.Th>{t('adm.system.consent')}</Table.Th>
                  <Table.Th>{t('adm.system.version')}</Table.Th>
                  <Table.Th ta="right">{t('adm.system.grantedCurrent')}</Table.Th>
                  <Table.Th ta="right">{t('adm.system.grantedOlder')}</Table.Th>
                  <Table.Th ta="right">{t('adm.system.withdrawn')}</Table.Th>
                </Table.Tr>
              </Table.Thead>
              <Table.Tbody>
                {consents.data.consents.map((c) => (
                  <Table.Tr key={c.type}>
                    <Table.Td>
                      {t(`profile.consentType.${c.type}`)} {c.required && <Badge size="xs">{t('adm.system.required')}</Badge>}
                    </Table.Td>
                    <Table.Td>
                      <Code>{c.currentVersion}</Code>
                    </Table.Td>
                    <Table.Td ta="right">{c.grantedCurrent}</Table.Td>
                    <Table.Td ta="right">{c.grantedOlder}</Table.Td>
                    <Table.Td ta="right">{c.withdrawn}</Table.Td>
                  </Table.Tr>
                ))}
              </Table.Tbody>
            </Table>
            <Text size="xs" c="dimmed" mt="xs">
              {t('adm.system.consentsHint', { months: consents.data.documentPhotoRetentionMonths })}
            </Text>
          </>
        )}
      </Card>
      <Card withBorder radius="md">
        <Title order={5}>{t('adm.system.settings')}</Title>
        <Text size="xs" c="dimmed" mb="sm">
          {t('adm.system.settingsHint')}
        </Text>
        {settings.isError ? (
          <ErrorAlert error={settings.error} />
        ) : !settings.data ? (
          <Loader size="sm" />
        ) : (
          <Accordion variant="contained">
            {sections.map((section) => (
              <Accordion.Item key={section} value={section}>
                <Accordion.Control>
                  <Code>{section}</Code>
                </Accordion.Control>
                <Accordion.Panel>
                  <Table fz="xs">
                    <Table.Tbody>
                      {settings.data!.filter((s) => s.section === section).map((s) => (
                        <Table.Tr key={s.key}>
                          <Table.Td>
                            <Code>{s.key}</Code>
                          </Table.Td>
                          <Table.Td>{s.value}</Table.Td>
                        </Table.Tr>
                      ))}
                    </Table.Tbody>
                  </Table>
                </Accordion.Panel>
              </Accordion.Item>
            ))}
          </Accordion>
        )}
      </Card>
    </Stack>
  )
}

const TABS = ['notifications', 'outbox', 'health', 'audit', 'privacy', 'settings'] as const

/** /staff/system — notifications, outbox, health and jobs, audit, GDPR requests, consents and settings. */
export function SystemPage() {
  const { t } = useTranslation()
  const [params, setParams] = useSearchParams()
  const tab = (params.get('tab') as (typeof TABS)[number] | null) ?? 'notifications'
  return (
    <Stack>
      <Title order={2}>{t('adm.system.title')}</Title>
      <Tabs value={tab} onChange={(v) => setParams({ tab: v ?? 'notifications' })} keepMounted={false}>
        <Tabs.List>
          {TABS.map((x) => (
            <Tabs.Tab key={x} value={x}>
              {t(`adm.system.tab.${x}`)}
            </Tabs.Tab>
          ))}
        </Tabs.List>
        <Tabs.Panel value="notifications" pt="md">
          <NotificationsTab />
        </Tabs.Panel>
        <Tabs.Panel value="outbox" pt="md">
          <OutboxTab />
        </Tabs.Panel>
        <Tabs.Panel value="health" pt="md">
          <HealthTab />
        </Tabs.Panel>
        <Tabs.Panel value="audit" pt="md">
          <AuditTab />
        </Tabs.Panel>
        <Tabs.Panel value="privacy" pt="md">
          <PrivacyTab />
        </Tabs.Panel>
        <Tabs.Panel value="settings" pt="md">
          <SettingsTab />
        </Tabs.Panel>
      </Tabs>
    </Stack>
  )
}
