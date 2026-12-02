import type { ReactNode } from 'react'
import { useTranslation } from 'react-i18next'
import { Alert, Button, Center, CopyButton, EmptyState, Group, Loader, Stack, Text, Tooltip, UnstyledButton } from '@mantine/core'
import { notifications } from '@mantine/notifications'
import { IconAlertTriangle, IconCheck, IconCopy } from '@tabler/icons-react'
import { describeError } from '../lib/errorMessages'

/** The correlation id of a failed call, copyable (support can find the request in the server log). */
export function CorrelationId({ id }: { id: string | null }) {
  const { t } = useTranslation()
  if (!id) return null
  return (
    <CopyButton value={id}>
      {({ copied, copy }) => (
        <Tooltip label={copied ? t('app.copied') : t('app.copy')} withArrow>
          <UnstyledButton onClick={copy} aria-label={t('app.copy')}>
            <Group gap={4} wrap="nowrap">
              <Text size="xs" c="dimmed" ff="monospace">
                {t('errors.correlation', { id })}
              </Text>
              {copied ? <IconCheck size={12} /> : <IconCopy size={12} />}
            </Group>
          </UnstyledButton>
        </Tooltip>
      )}
    </CopyButton>
  )
}

/** In-page error with the message for its status, the correlation id and a retry. */
export function ErrorAlert({ error, onRetry }: { error: unknown; onRetry?: () => void }) {
  const { t } = useTranslation()
  const text = describeError(error, t)
  return (
    <Alert color="red" variant="light" icon={<IconAlertTriangle size={18} />} title={text.title} role="alert">
      <Stack gap="xs">
        <Text size="sm">{text.message}</Text>
        <CorrelationId id={text.correlationId} />
        {onRetry && (
          <Group>
            <Button size="xs" variant="white" color="red" onClick={onRetry}>
              {t('app.retry')}
            </Button>
          </Group>
        )}
      </Stack>
    </Alert>
  )
}

export function PageLoader({ label }: { label?: string }) {
  const { t } = useTranslation()
  return (
    <Center py="xl" mih={200}>
      <Stack align="center" gap="xs">
        <Loader />
        <Text size="sm" c="dimmed">
          {label ?? t('app.loading')}
        </Text>
      </Stack>
    </Center>
  )
}

export function Empty({ icon, title, description, action }: { icon?: ReactNode; title: string; description?: string; action?: ReactNode }) {
  return (
    <EmptyState icon={icon} title={title} description={description} py="xl">
      {action}
    </EmptyState>
  )
}

/** The toast for a failed action (mutations): same texts as ErrorAlert. */
export function useNotifyError() {
  const { t } = useTranslation()
  return (error: unknown) => {
    const text = describeError(error, t)
    notifications.show({
      color: 'red',
      title: text.title,
      message: (
        <Stack gap={4}>
          <Text size="sm">{text.message}</Text>
          <CorrelationId id={text.correlationId} />
        </Stack>
      ),
      autoClose: 8000,
    })
  }
}

export function notifySuccess(message: string) {
  notifications.show({ color: 'teal', message, icon: <IconCheck size={16} /> })
}
