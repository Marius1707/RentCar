import { useState } from 'react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { ActionIcon, Badge, Button, Divider, Group, Indicator, Loader, Popover, ScrollArea, Stack, Switch, Text, Tooltip, UnstyledButton } from '@mantine/core'
import { IconBell, IconCircleFilled, IconPointFilled } from '@tabler/icons-react'
import { useTranslation } from 'react-i18next'
import { useApi } from '../../api/ApiProvider'
import { unwrap } from '../../api/http'
import { ErrorAlert, useNotifyError } from '../../components/feedback'
import { formatDateTime } from '../../lib/format'
import { notificationKeys, useNotificationsHub } from './useNotificationsHub'

/** Bell in the header: unread count, the latest notifications, mark read / unread / all; live through SignalR. */
export function NotificationBell() {
  const { t } = useTranslation()
  const api = useApi()
  const queryClient = useQueryClient()
  const notifyError = useNotifyError()
  const live = useNotificationsHub()
  const [opened, setOpened] = useState(false)
  const [unreadOnly, setUnreadOnly] = useState(false)

  const unread = useQuery({
    queryKey: notificationKeys.unread,
    queryFn: () => unwrap(api.client.GET('/api/notifications/me/unread-count')),
    refetchInterval: live ? false : 60_000, // without the hub, poll
  })

  const list = useQuery({
    queryKey: notificationKeys.list(unreadOnly),
    queryFn: () => unwrap(api.client.GET('/api/notifications/me', { params: { query: { unreadOnly, page: 1, pageSize: 20 } } })),
    enabled: opened,
  })

  const invalidate = () => queryClient.invalidateQueries({ queryKey: notificationKeys.all })

  const toggleRead = useMutation({
    mutationFn: ({ id, read }: { id: string; read: boolean }) =>
      unwrap(
        read
          ? api.client.POST('/api/notifications/me/{id}/read', { params: { path: { id } } })
          : api.client.POST('/api/notifications/me/{id}/unread', { params: { path: { id } } }),
      ),
    onSuccess: invalidate,
    onError: notifyError,
  })

  const readAll = useMutation({
    mutationFn: () => unwrap(api.client.POST('/api/notifications/me/read-all')),
    onSuccess: invalidate,
    onError: notifyError,
  })

  const count = unread.data?.unread ?? 0

  return (
    <Popover width={380} position="bottom-end" shadow="md" opened={opened} onChange={setOpened} withinPortal>
      <Popover.Target>
        <Indicator label={count > 99 ? '99+' : count} size={16} disabled={count === 0} color="red" offset={4}>
          <Tooltip label={t('notifications.title')}>
            <ActionIcon variant="subtle" size="lg" onClick={() => setOpened((o) => !o)} aria-label={`${t('notifications.title')} (${count})`}>
              <IconBell size={20} />
            </ActionIcon>
          </Tooltip>
        </Indicator>
      </Popover.Target>
      <Popover.Dropdown p={0}>
        <Group justify="space-between" p="sm" pb="xs">
          <Group gap={6}>
            <Text fw={600}>{t('notifications.title')}</Text>
            <Tooltip label={live ? t('notifications.live') : t('notifications.offline')}>
              <IconCircleFilled size={8} color={live ? 'var(--mantine-color-teal-6)' : 'var(--mantine-color-gray-5)'} aria-label={live ? t('notifications.live') : t('notifications.offline')} />
            </Tooltip>
          </Group>
          <Button size="compact-xs" variant="subtle" onClick={() => readAll.mutate()} disabled={count === 0} loading={readAll.isPending}>
            {t('notifications.markAllRead')}
          </Button>
        </Group>
        <Switch px="sm" pb="xs" size="xs" label={t('notifications.unreadOnly')} checked={unreadOnly} onChange={(e) => setUnreadOnly(e.currentTarget.checked)} />
        <Divider />
        <ScrollArea.Autosize mah={420}>
          {list.isPending ? (
            <Group justify="center" p="md">
              <Loader size="sm" />
            </Group>
          ) : list.isError ? (
            <Stack p="sm">
              <ErrorAlert error={list.error} onRetry={() => list.refetch()} />
            </Stack>
          ) : list.data.items.length === 0 ? (
            <Text c="dimmed" size="sm" ta="center" p="lg">
              {t('notifications.empty')}
            </Text>
          ) : (
            <Stack gap={0}>
              {list.data.items.map((n) => (
                <UnstyledButton
                  key={n.id}
                  onClick={() => toggleRead.mutate({ id: n.id, read: !n.isRead })}
                  p="sm"
                  style={{ borderBottom: '1px solid var(--mantine-color-default-border)', background: n.isRead ? undefined : 'var(--mantine-color-blue-light)' }}
                  aria-label={n.isRead ? t('notifications.markUnread') : t('notifications.markRead')}
                >
                  <Group align="flex-start" wrap="nowrap" gap="xs">
                    <IconPointFilled size={14} style={{ marginTop: 4, flexShrink: 0, visibility: n.isRead ? 'hidden' : 'visible' }} color="var(--mantine-color-blue-6)" />
                    <Stack gap={2} style={{ minWidth: 0 }}>
                      <Text size="sm" fw={n.isRead ? 400 : 600} lineClamp={1}>
                        {n.title}
                      </Text>
                      <Text size="xs" c="dimmed" lineClamp={3} style={{ whiteSpace: 'pre-line' }}>
                        {n.body}
                      </Text>
                      <Group gap={6}>
                        <Text size="xs" c="dimmed">
                          {formatDateTime(n.postedAt)}
                        </Text>
                        <Badge size="xs" variant="outline">
                          {t(`topic.${n.topic}`, { defaultValue: n.topic })}
                        </Badge>
                      </Group>
                    </Stack>
                  </Group>
                </UnstyledButton>
              ))}
            </Stack>
          )}
        </ScrollArea.Autosize>
      </Popover.Dropdown>
    </Popover>
  )
}
