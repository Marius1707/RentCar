import { useState } from 'react'
import { Alert, Button, Group, Modal, PinInput, SegmentedControl, Stack, Text } from '@mantine/core'
import { IconInfoCircle } from '@tabler/icons-react'
import { useTranslation } from 'react-i18next'
import type { NotificationChannel } from '../api/types'
import { formatTime } from '../lib/format'
import { ErrorAlert } from './feedback'

export interface OtpSent {
  challengeId: string
  sentTo: string
  expiresAt: string
  attemptsLeft: number
}

/**
 * Two steps shared by the contract, the addenda and the inspection report: send a code (e-mail / SMS), then type it.
 * 429 (too many codes) and wrong codes are shown in place.
 */
export function OtpDialog({
  opened,
  title,
  description,
  onClose,
  requestCode,
  confirmCode,
}: {
  opened: boolean
  title: string
  description?: string
  onClose(): void
  requestCode(channel: NotificationChannel): Promise<OtpSent>
  confirmCode(challengeId: string, code: string): Promise<unknown>
}) {
  const { t } = useTranslation()
  const [channel, setChannel] = useState<NotificationChannel>('Email')
  const [sent, setSent] = useState<OtpSent | null>(null)
  const [code, setCode] = useState('')
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState<unknown>(null)

  const reset = () => {
    setSent(null)
    setCode('')
    setError(null)
  }

  const close = () => {
    reset()
    onClose()
  }

  const send = async () => {
    setBusy(true)
    setError(null)
    try {
      setSent(await requestCode(channel))
      setCode('')
    } catch (e) {
      setError(e)
    } finally {
      setBusy(false)
    }
  }

  const confirm = async () => {
    if (!sent || code.length !== 6) return
    setBusy(true)
    setError(null)
    try {
      await confirmCode(sent.challengeId, code)
      reset()
      onClose()
    } catch (e) {
      setError(e)
      setSent((s) => (s ? { ...s, attemptsLeft: Math.max(0, s.attemptsLeft - 1) } : s))
    } finally {
      setBusy(false)
    }
  }

  return (
    <Modal opened={opened} onClose={close} title={title} centered>
      <Stack>
        {description && <Text size="sm">{description}</Text>}
        {!sent ? (
          <>
            <Text size="sm" fw={500}>
              {t('otp.channel')}
            </Text>
            <SegmentedControl
              value={channel}
              onChange={(v) => setChannel(v as NotificationChannel)}
              data={[
                { value: 'Email', label: t('channel.Email') },
                { value: 'Sms', label: t('channel.Sms') },
              ]}
            />
            <Button onClick={send} loading={busy}>
              {t('otp.send')}
            </Button>
          </>
        ) : (
          <>
            <Text size="sm">{t('otp.sentTo', { destination: sent.sentTo, time: formatTime(sent.expiresAt) })}</Text>
            <Stack gap={4} align="center">
              <Text size="sm" fw={500}>
                {t('otp.enterCode')}
              </Text>
              <PinInput length={6} type="number" oneTimeCode value={code} onChange={setCode} onComplete={() => undefined} aria-label={t('otp.enterCode')} autoFocus />
              <Text size="xs" c="dimmed">
                {t('otp.attemptsLeft', { count: sent.attemptsLeft })}
              </Text>
            </Stack>
            <Group justify="space-between">
              <Button variant="subtle" onClick={send} loading={busy}>
                {t('otp.resend')}
              </Button>
              <Button onClick={confirm} loading={busy} disabled={code.length !== 6}>
                {t('otp.confirm')}
              </Button>
            </Group>
          </>
        )}
        {error != null && <ErrorAlert error={error} />}
        {import.meta.env.DEV && (
          <Alert variant="light" color="gray" icon={<IconInfoCircle size={16} />}>
            <Text size="xs">{t('otp.devHint')}</Text>
          </Alert>
        )}
      </Stack>
    </Modal>
  )
}
