import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { useTranslation } from 'react-i18next'
import { Badge, Card, Checkbox, Group, Progress, SegmentedControl, Stack, Table, Text, ThemeIcon, Title, Tooltip } from '@mantine/core'
import { IconAward, IconBuilding, IconLock } from '@tabler/icons-react'
import { useApi } from '../../api/ApiProvider'
import { unwrap } from '../../api/http'
import type { LoyaltyTier, NotificationChannel, PreferenceDto, UserDto } from '../../api/types'
import { useAuth } from '../../auth/AuthProvider'
import { ErrorAlert, notifySuccess, useNotifyError } from '../../components/feedback'
import { LANGUAGES, isLanguage, setLanguage } from '../../i18n'

const TIERS: { tier: LoyaltyTier; from: number }[] = [
  { tier: 'Bronze', from: 0 },
  { tier: 'Silver', from: 1000 },
  { tier: 'Gold', from: 3000 },
]

export function LoyaltySection({ user }: { user: UserDto }) {
  const { t } = useTranslation()
  const profile = user.clientProfile!
  const points = profile.loyaltyPoints
  const next = TIERS.find((tier) => tier.from > points)
  const current = [...TIERS].reverse().find((tier) => tier.from <= points)!
  const progress = next ? ((points - current.from) / (next.from - current.from)) * 100 : 100
  const color = profile.loyaltyTier === 'Gold' ? 'yellow' : profile.loyaltyTier === 'Silver' ? 'gray' : 'orange'

  return (
    <Card withBorder radius="md">
      <Stack>
        <Group>
          <ThemeIcon size={56} radius="xl" color={color} variant="light">
            <IconAward size={32} />
          </ThemeIcon>
          <div>
            <Text size="sm" c="dimmed">
              {t('profile.loyaltyTier')}
            </Text>
            <Title order={2}>{t(`tier.${profile.loyaltyTier}`)}</Title>
          </div>
          <div style={{ marginLeft: 'auto', textAlign: 'right' }}>
            <Text size="sm" c="dimmed">
              {t('profile.loyaltyPoints')}
            </Text>
            <Title order={2} data-testid="loyalty-points">
              {points.toLocaleString()}
            </Title>
          </div>
        </Group>
        <Progress value={progress} color={color} size="lg" radius="xl" />
        <Text size="sm">{next ? t('profile.loyaltyNext', { points: next.from - points, tier: t(`tier.${next.tier}`) }) : t('profile.loyaltyTop')}</Text>
        <Text size="xs" c="dimmed">
          {t('profile.loyaltyRules')}
        </Text>
        {profile.corporateAccountId && (
          <Group gap="xs">
            <IconBuilding size={16} />
            <Text size="sm">{t('profile.corporate')}</Text>
          </Group>
        )}
      </Stack>
    </Card>
  )
}

const CHANNELS: NotificationChannel[] = ['InApp', 'Email', 'Sms']

export function PreferencesSection() {
  const { t, i18n } = useTranslation()
  const api = useApi()
  const queryClient = useQueryClient()
  const { setUser } = useAuth()
  const notifyError = useNotifyError()

  const preferences = useQuery({ queryKey: ['notifications', 'preferences'], queryFn: () => unwrap(api.client.GET('/api/notifications/preferences')) })

  const language = useMutation({
    mutationFn: (value: string) => unwrap(api.client.PUT('/api/identity/me/language', { body: { language: value } })),
    onSuccess: (updated) => {
      setUser(updated)
      notifySuccess(t('profile.languageSaved'))
    },
    onError: notifyError,
  })

  const update = useMutation({
    mutationFn: ({ topic, channels }: { topic: string; channels: NotificationChannel[] }) =>
      unwrap(api.client.PUT('/api/notifications/preferences/{topic}', { params: { path: { topic } }, body: { channels } })),
    onSuccess: (updated) => {
      queryClient.setQueryData<PreferenceDto[]>(['notifications', 'preferences'], (list) => list?.map((p) => (p.topic === updated.topic ? updated : p)))
    },
    onError: notifyError,
  })

  return (
    <Stack>
      <Card withBorder radius="md">
        <Title order={4} mb="xs">
          {t('profile.language')}
        </Title>
        <SegmentedControl
          data={LANGUAGES.map((l) => ({ value: l.value, label: l.label }))}
          value={i18n.language}
          onChange={(value) => {
            if (!isLanguage(value)) return
            setLanguage(value)
            language.mutate(value)
          }}
        />
      </Card>
      <Card withBorder radius="md">
        <Title order={4}>{t('profile.notifications')}</Title>
        <Text size="sm" c="dimmed" mb="sm">
          {t('profile.notificationsText')}
        </Text>
        {preferences.isPending ? (
          <Text size="sm">{t('app.loading')}</Text>
        ) : preferences.isError ? (
          <ErrorAlert error={preferences.error} onRetry={() => preferences.refetch()} />
        ) : (
          <Table.ScrollContainer minWidth={460}>
            <Table striped fz="sm">
              <Table.Thead>
                <Table.Tr>
                  <Table.Th>{t('profile.topic')}</Table.Th>
                  {CHANNELS.map((c) => (
                    <Table.Th key={c} ta="center">
                      {t(`channel.${c}`)}
                    </Table.Th>
                  ))}
                </Table.Tr>
              </Table.Thead>
              <Table.Tbody>
                {preferences.data.map((pref) => (
                  <Table.Tr key={pref.topic}>
                    <Table.Td>
                      <Group gap={6} wrap="nowrap">
                        <Text size="sm">{t(`topic.${pref.topic}`, { defaultValue: pref.topic })}</Text>
                        {pref.locked && (
                          <Tooltip label={t('profile.locked')}>
                            <IconLock size={14} aria-label={t('profile.locked')} />
                          </Tooltip>
                        )}
                        {!pref.isCustomized && (
                          <Badge size="xs" variant="outline" color="gray">
                            {t('profile.resetDefault')}
                          </Badge>
                        )}
                      </Group>
                    </Table.Td>
                    {CHANNELS.map((channel) => (
                      <Table.Td key={channel} ta="center">
                        <Checkbox
                          mx="auto"
                          w="fit-content"
                          aria-label={`${t(`topic.${pref.topic}`, { defaultValue: pref.topic })} — ${t(`channel.${channel}`)}`}
                          checked={pref.channels.includes(channel)}
                          disabled={pref.locked || update.isPending}
                          onChange={(e) => {
                            const channels = e.currentTarget.checked ? [...pref.channels, channel] : pref.channels.filter((c) => c !== channel)
                            update.mutate({ topic: pref.topic, channels })
                          }}
                        />
                      </Table.Td>
                    ))}
                  </Table.Tr>
                ))}
              </Table.Tbody>
            </Table>
          </Table.ScrollContainer>
        )}
      </Card>
    </Stack>
  )
}
