import { useEffect, useState } from 'react'
import { Group, Progress, Stack, Text } from '@mantine/core'
import { IconClock } from '@tabler/icons-react'
import { useTranslation } from 'react-i18next'

function remaining(until: string) {
  return Math.max(0, Math.floor((Date.parse(until) - Date.now()) / 1000))
}

/** Countdown of the 15-minute hold; calls onExpired once when it reaches zero. */
export function HoldCountdown({ until, totalSeconds = 15 * 60, onExpired }: { until: string; totalSeconds?: number; onExpired?: () => void }) {
  const { t } = useTranslation()
  const [seconds, setSeconds] = useState(() => remaining(until))

  useEffect(() => {
    const timer = window.setInterval(() => setSeconds(remaining(until)), 1000)
    return () => window.clearInterval(timer)
  }, [until])

  useEffect(() => {
    if (seconds === 0) onExpired?.()
  }, [seconds, onExpired])

  const minutes = Math.floor(seconds / 60)
  const color = seconds < 60 ? 'red' : seconds < 180 ? 'orange' : 'blue'

  return (
    <Stack gap={6} aria-live="polite">
      <Group gap="xs" justify="space-between">
        <Group gap={6}>
          <IconClock size={18} />
          <Text size="sm">{t('checkout.holdRemaining')}</Text>
        </Group>
        <Text fw={700} ff="monospace" size="lg" c={color} data-testid="hold-countdown">
          {String(minutes).padStart(2, '0')}:{String(seconds % 60).padStart(2, '0')}
        </Text>
      </Group>
      <Progress value={(seconds / totalSeconds) * 100} color={color} size="sm" animated={seconds > 0} />
    </Stack>
  )
}
