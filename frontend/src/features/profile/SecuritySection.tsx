import { useState } from 'react'
import { useForm } from 'react-hook-form'
import { zodResolver } from '@hookform/resolvers/zod'
import { z } from 'zod'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { useTranslation } from 'react-i18next'
import { useNavigate } from 'react-router'
import { Alert, Badge, Button, Card, Center, Code, Group, Modal, PasswordInput, PinInput, Stack, Switch, Text, TextInput, Title } from '@mantine/core'
import { IconDownload, IconTrash } from '@tabler/icons-react'
import { QRCodeSVG } from 'qrcode.react'
import { useApi, useApiContext } from '../../api/ApiProvider'
import { saveBlob, unwrap } from '../../api/http'
import type { TwoFactorSetupDto, UserDto } from '../../api/types'
import { useAuth } from '../../auth/AuthProvider'
import { ErrorAlert, notifySuccess, useNotifyError } from '../../components/feedback'
import { formatDateTime } from '../../lib/format'
import { applyServerErrors, passwordSchema } from '../../lib/validation'
import { RecoveryCodes } from '../auth/LoginPage'

function ChangePassword() {
  const { t } = useTranslation()
  const api = useApi()
  const [error, setError] = useState<unknown>(null)
  const schema = z
    .object({ currentPassword: z.string().min(1, t('validation.required')), newPassword: passwordSchema(t), confirm: z.string() })
    .refine((v) => v.newPassword === v.confirm, { path: ['confirm'], message: t('validation.passwordMatch') })
  const form = useForm<z.infer<typeof schema>>({ resolver: zodResolver(schema), defaultValues: { currentPassword: '', newPassword: '', confirm: '' } })

  const submit = form.handleSubmit(async ({ currentPassword, newPassword }) => {
    setError(null)
    try {
      await unwrap(api.client.POST('/api/identity/me/password', { body: { currentPassword, newPassword } }))
      form.reset()
      notifySuccess(t('profile.passwordChanged'))
    } catch (e) {
      if (!applyServerErrors(e, form.setError, ['currentPassword', 'newPassword'])) setError(e)
    }
  })

  return (
    <Card withBorder radius="md">
      <form onSubmit={submit} noValidate>
        <Stack>
          <Title order={4}>{t('profile.changePassword')}</Title>
          <PasswordInput label={t('profile.currentPassword')} autoComplete="current-password" {...form.register('currentPassword')} error={form.formState.errors.currentPassword?.message} />
          <PasswordInput label={t('profile.newPassword')} description={t('register.passwordRules')} autoComplete="new-password" {...form.register('newPassword')} error={form.formState.errors.newPassword?.message} />
          <PasswordInput label={t('register.confirmPassword')} autoComplete="new-password" {...form.register('confirm')} error={form.formState.errors.confirm?.message} />
          {error != null && <ErrorAlert error={error} />}
          <Group justify="flex-end">
            <Button type="submit" loading={form.formState.isSubmitting}>
              {t('app.save')}
            </Button>
          </Group>
        </Stack>
      </form>
    </Card>
  )
}

type TwoFactorDialog = { kind: 'enable'; setup: TwoFactorSetupDto } | { kind: 'disable' } | { kind: 'regenerate' } | { kind: 'codes'; codes: string[] }

function TwoFactor({ user }: { user: UserDto }) {
  const { t } = useTranslation()
  const api = useApi()
  const { reloadUser } = useAuth()
  const notifyError = useNotifyError()
  const [dialog, setDialog] = useState<TwoFactorDialog | null>(null)
  const [code, setCode] = useState('')

  const begin = useMutation({
    mutationFn: () => unwrap(api.client.POST('/api/identity/me/2fa/setup')),
    onSuccess: (setup) => {
      setCode('')
      setDialog({ kind: 'enable', setup })
    },
    onError: notifyError,
  })

  const confirm = useMutation({
    mutationFn: async () => {
      if (dialog?.kind === 'enable') return (await unwrap(api.client.POST('/api/identity/me/2fa/enable', { body: { code } }))).recoveryCodes
      if (dialog?.kind === 'regenerate') return (await unwrap(api.client.POST('/api/identity/me/2fa/recovery-codes', { body: { code } }))).recoveryCodes
      await unwrap(api.client.POST('/api/identity/me/2fa/disable', { body: { code } }))
      return null
    },
    onSuccess: async (codes) => {
      const wasEnable = dialog?.kind === 'enable'
      await reloadUser()
      if (codes) setDialog({ kind: 'codes', codes })
      else {
        setDialog(null)
        notifySuccess(t('profile.disabled2fa'))
      }
      if (wasEnable) notifySuccess(t('profile.enabled2fa'))
      setCode('')
    },
  })

  const title = dialog?.kind === 'enable' ? t('profile.enable2fa') : dialog?.kind === 'disable' ? t('profile.disable2fa') : dialog?.kind === 'regenerate' ? t('profile.regenerateCodes') : t('auth.recoveryTitle')

  return (
    <Card withBorder radius="md">
      <Stack>
        <Group justify="space-between">
          <Title order={4}>{t('profile.twoFactor')}</Title>
          <Badge color={user.twoFactorEnabled ? 'green' : 'gray'} variant="light">
            {user.twoFactorEnabled ? t('profile.twoFactorOn') : t('profile.twoFactorOff')}
          </Badge>
        </Group>
        <Text size="sm" c="dimmed">
          {t('profile.twoFactorText')}
        </Text>
        <Group>
          {user.twoFactorEnabled ? (
            <>
              <Button variant="light" onClick={() => (setCode(''), setDialog({ kind: 'regenerate' }))}>
                {t('profile.regenerateCodes')}
              </Button>
              <Button variant="outline" color="red" onClick={() => (setCode(''), setDialog({ kind: 'disable' }))}>
                {t('profile.disable2fa')}
              </Button>
            </>
          ) : (
            <Button onClick={() => begin.mutate()} loading={begin.isPending}>
              {t('profile.enable2fa')}
            </Button>
          )}
        </Group>
      </Stack>

      <Modal opened={dialog != null} onClose={() => (confirm.reset(), setDialog(null))} title={title} centered>
        {dialog?.kind === 'codes' ? (
          <RecoveryCodes codes={dialog.codes} onContinue={() => setDialog(null)} />
        ) : (
          <Stack>
            {dialog?.kind === 'enable' && (
              <>
                <Text size="sm">{t('auth.setupText')}</Text>
                <Center p="sm" bg="white" style={{ borderRadius: 8 }}>
                  <QRCodeSVG value={dialog.setup.otpAuthUri} size={170} />
                </Center>
                <Text size="xs" c="dimmed">
                  {t('auth.setupManual')}
                </Text>
                <Code block style={{ wordBreak: 'break-all' }}>
                  {dialog.setup.secret}
                </Code>
              </>
            )}
            <Text size="sm" fw={500}>
              {t('profile.codeToConfirm')}
            </Text>
            <Center>
              <PinInput length={6} type="number" oneTimeCode value={code} onChange={setCode} aria-label={t('auth.code')} />
            </Center>
            {confirm.isError && <ErrorAlert error={confirm.error} />}
            <Button onClick={() => confirm.mutate()} loading={confirm.isPending} disabled={code.length !== 6} color={dialog?.kind === 'disable' ? 'red' : undefined}>
              {t('app.confirm')}
            </Button>
          </Stack>
        )}
      </Modal>
    </Card>
  )
}

export function SecuritySection({ user }: { user: UserDto }) {
  return (
    <Stack>
      <ChangePassword />
      <TwoFactor user={user} />
    </Stack>
  )
}

/** GDPR: consents (marketing can be withdrawn), export of all my data (ZIP), erasure of the account. */
export function PrivacySection() {
  const { t } = useTranslation()
  const { api, session } = useApiContext()
  const queryClient = useQueryClient()
  const navigate = useNavigate()
  const notifyError = useNotifyError()
  const [eraseOpen, setEraseOpen] = useState(false)
  const [word, setWord] = useState('')

  const consents = useQuery({ queryKey: ['me', 'consents'], queryFn: () => unwrap(api.client.GET('/api/identity/me/consents')) })

  const marketing = useMutation({
    mutationFn: (granted: boolean) => unwrap(api.client.PUT('/api/identity/me/consents/marketing', { body: { granted } })),
    onSuccess: (list) => queryClient.setQueryData(['me', 'consents'], list),
    onError: notifyError,
  })

  const exportData = useMutation({
    mutationFn: () => api.download('/api/identity/me/data-export'),
    onSuccess: ({ blob, fileName }) => saveBlob(blob, fileName.endsWith('.zip') ? fileName : 'rentcar-my-data.zip'),
    onError: notifyError,
  })

  const erase = useMutation({
    mutationFn: () => unwrap(api.client.POST('/api/identity/me/erasure')),
    onSuccess: () => {
      notifySuccess(t('profile.erased'))
      session.clear('signedOut')
      navigate('/', { replace: true })
    },
  })

  // Latest record per consent type (the history is append-only)
  const latest = new Map<string, NonNullable<typeof consents.data>[number]>()
  for (const c of [...(consents.data ?? [])].sort((a, b) => a.recordedAt.localeCompare(b.recordedAt))) latest.set(c.type, c)
  const marketingGranted = latest.get('Marketing')?.granted ?? false

  return (
    <Stack>
      <Card withBorder radius="md">
        <Title order={4} mb="xs">
          {t('profile.consents')}
        </Title>
        {consents.isError ? (
          <ErrorAlert error={consents.error} onRetry={() => consents.refetch()} />
        ) : (
          <Stack gap="xs">
            {[...latest.values()].map((c) => (
              <Group key={c.type} justify="space-between">
                <div>
                  <Text size="sm">{t(`profile.consentType.${c.type}`)}</Text>
                  <Text size="xs" c="dimmed">
                    {t('profile.consentVersion', { version: c.version, date: formatDateTime(c.recordedAt) })}
                  </Text>
                </div>
                <Badge color={c.granted ? 'green' : 'gray'} variant="light">
                  {c.granted ? t('profile.consentGranted') : t('profile.consentWithdrawn')}
                </Badge>
              </Group>
            ))}
            <Switch mt="xs" label={t('profile.marketing')} checked={marketingGranted} disabled={consents.isPending || marketing.isPending} onChange={(e) => marketing.mutate(e.currentTarget.checked)} />
          </Stack>
        )}
      </Card>

      <Card withBorder radius="md">
        <Title order={4} mb="xs">
          {t('profile.export')}
        </Title>
        <Text size="sm" c="dimmed" mb="sm">
          {t('profile.exportText')}
        </Text>
        <Button variant="light" leftSection={<IconDownload size={16} />} onClick={() => exportData.mutate()} loading={exportData.isPending}>
          {t('profile.exportButton')}
        </Button>
      </Card>

      <Card withBorder radius="md" style={{ borderColor: 'var(--mantine-color-red-4)' }}>
        <Title order={4} mb="xs" c="red">
          {t('profile.erase')}
        </Title>
        <Text size="sm" c="dimmed" mb="sm">
          {t('profile.eraseText')}
        </Text>
        <Button color="red" variant="outline" leftSection={<IconTrash size={16} />} onClick={() => (setWord(''), setEraseOpen(true))}>
          {t('profile.eraseButton')}
        </Button>
      </Card>

      <Modal opened={eraseOpen} onClose={() => (erase.reset(), setEraseOpen(false))} title={t('profile.eraseConfirmTitle')} centered>
        <Stack>
          <Alert color="red">{t('profile.eraseText')}</Alert>
          <TextInput label={t('profile.eraseConfirmText')} value={word} onChange={(e) => setWord(e.currentTarget.value)} />
          {erase.isError && <ErrorAlert error={erase.error} />}
          <Button color="red" disabled={word.trim().toUpperCase() !== t('profile.eraseWord')} loading={erase.isPending} onClick={() => erase.mutate()}>
            {t('profile.eraseButton')}
          </Button>
        </Stack>
      </Modal>
    </Stack>
  )
}
