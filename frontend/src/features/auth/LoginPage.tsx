import { useState } from 'react'
import { useForm } from 'react-hook-form'
import { zodResolver } from '@hookform/resolvers/zod'
import { z } from 'zod'
import { useTranslation } from 'react-i18next'
import { Link, useLocation, useNavigate } from 'react-router'
import { Alert, Anchor, Button, Center, Code, Container, CopyButton, Group, Paper, PasswordInput, PinInput, SimpleGrid, Stack, Text, TextInput, Title } from '@mantine/core'
import { IconAlertTriangle, IconShieldLock } from '@tabler/icons-react'
import { QRCodeSVG } from 'qrcode.react'
import { isApiError } from '../../api/errors'
import type { LoginResponse, UserDto } from '../../api/types'
import { homeFor, useAuth, type LoginStep } from '../../auth/AuthProvider'
import { ErrorAlert, notifySuccess } from '../../components/feedback'
import { saveBlob } from '../../api/http'

type Step = { kind: 'credentials' } | Exclude<LoginStep, { kind: 'signedIn' }> | { kind: 'recovery'; response: LoginResponse }

/** Maps the sign-in errors to precise messages; everything else goes to ErrorAlert. */
function useLoginErrorText() {
  const { t } = useTranslation()
  return (error: unknown): string | null => {
    if (!isApiError(error)) return null
    switch (error.code) {
      case 'Identity.InvalidCredentials':
        return t('auth.invalidCredentials')
      case 'Identity.LockedOut':
        return t('auth.lockedOut')
      case 'Identity.TwoFactor.InvalidCode':
        return t('auth.invalidCode')
      default:
        return null
    }
  }
}

function LoginError({ error }: { error: unknown }) {
  const text = useLoginErrorText()(error)
  if (error == null) return null
  if (text)
    return (
      <Alert color="red" variant="light" icon={<IconAlertTriangle size={16} />} role="alert">
        {text}
      </Alert>
    )
  return <ErrorAlert error={error} />
}

function CredentialsForm({ onStep }: { onStep(step: LoginStep): void }) {
  const { t } = useTranslation()
  const { signIn } = useAuth()
  const [error, setError] = useState<unknown>(null)
  const schema = z.object({
    email: z.string().trim().min(1, t('validation.required')).email(t('validation.email')),
    password: z.string().min(1, t('validation.required')),
  })
  const form = useForm<z.infer<typeof schema>>({ resolver: zodResolver(schema), defaultValues: { email: '', password: '' } })

  const submit = form.handleSubmit(async (values) => {
    setError(null)
    try {
      onStep(await signIn(values.email, values.password))
    } catch (e) {
      setError(e)
    }
  })

  return (
    <form onSubmit={submit} noValidate>
      <Stack>
        <TextInput label={t('auth.email')} type="email" autoComplete="username" {...form.register('email')} error={form.formState.errors.email?.message} autoFocus />
        <PasswordInput label={t('auth.password')} autoComplete="current-password" {...form.register('password')} error={form.formState.errors.password?.message} />
        <LoginError error={error} />
        <Button type="submit" loading={form.formState.isSubmitting} fullWidth>
          {t('auth.signIn')}
        </Button>
      </Stack>
    </form>
  )
}

function TwoFactorForm({ token, onDone, onRestart }: { token: string; onDone(user: UserDto): void; onRestart(): void }) {
  const { t } = useTranslation()
  const { verifyTwoFactor } = useAuth()
  const [useRecovery, setUseRecovery] = useState(false)
  const [code, setCode] = useState('')
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState<unknown>(null)

  const submit = async (value = code) => {
    if (!useRecovery && value.length !== 6) return
    setBusy(true)
    setError(null)
    try {
      onDone(await verifyTwoFactor(token, value.trim()))
    } catch (e) {
      if (isApiError(e) && e.code === 'Identity.TwoFactor.InvalidToken') onRestart()
      setError(e)
      setCode('')
    } finally {
      setBusy(false)
    }
  }

  return (
    <form
      onSubmit={(e) => {
        e.preventDefault()
        void submit()
      }}
    >
      <Stack>
        <Text size="sm">{t('auth.twoFactorText')}</Text>
        {useRecovery ? (
          <TextInput label={t('auth.recoveryCode')} value={code} onChange={(e) => setCode(e.currentTarget.value)} autoFocus autoComplete="one-time-code" />
        ) : (
          <Center>
            <PinInput
              length={6}
              type="number"
              oneTimeCode
              value={code}
              onChange={setCode}
              onComplete={(value) => void submit(value)}
              aria-label={t('auth.code')}
              autoFocus
            />
          </Center>
        )}
        <LoginError error={error} />
        <Button type="submit" loading={busy} disabled={useRecovery ? code.trim().length < 4 : code.length !== 6} fullWidth>
          {t('auth.verify')}
        </Button>
        <Group justify="space-between">
          <Anchor component="button" type="button" size="sm" onClick={() => (setUseRecovery((r) => !r), setCode(''))}>
            {useRecovery ? t('auth.useAuthenticator') : t('auth.useRecovery')}
          </Anchor>
          <Anchor component="button" type="button" size="sm" onClick={onRestart}>
            {t('auth.backToLogin')}
          </Anchor>
        </Group>
      </Stack>
    </form>
  )
}

/** Forced setup (Admin / Operator): QR of the otpauth:// URI, the key for manual entry, the first code. */
function SetupForm({ step, onConfirmed, onRestart }: { step: Extract<Step, { kind: 'setup' }>; onConfirmed(response: LoginResponse): void; onRestart(): void }) {
  const { t } = useTranslation()
  const { completeSetup } = useAuth()
  const [code, setCode] = useState('')
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState<unknown>(null)

  const submit = async (value = code) => {
    if (value.length !== 6) return
    setBusy(true)
    setError(null)
    try {
      onConfirmed(await completeSetup(step.token, value))
    } catch (e) {
      if (isApiError(e) && e.code === 'Identity.TwoFactor.InvalidToken') onRestart()
      setError(e)
      setCode('')
    } finally {
      setBusy(false)
    }
  }

  return (
    <Stack>
      <Text size="sm">{t('auth.setupText')}</Text>
      <Center p="sm" bg="white" style={{ borderRadius: 8 }}>
        <QRCodeSVG value={step.otpAuthUri} size={180} title="otpauth" />
      </Center>
      <Text size="xs" c="dimmed">
        {t('auth.setupManual')}
      </Text>
      <CopyButton value={step.secret}>
        {({ copied, copy }) => (
          <Code block onClick={copy} style={{ cursor: 'pointer', wordBreak: 'break-all' }} data-testid="totp-secret">
            {step.secret}
            {copied ? `  ✓ ${t('app.copied')}` : ''}
          </Code>
        )}
      </CopyButton>
      <Center>
        <PinInput length={6} type="number" oneTimeCode value={code} onChange={setCode} onComplete={(v) => void submit(v)} aria-label={t('auth.code')} />
      </Center>
      <LoginError error={error} />
      <Button onClick={() => void submit()} loading={busy} disabled={code.length !== 6} fullWidth>
        {t('auth.setupConfirm')}
      </Button>
    </Stack>
  )
}

export function RecoveryCodes({ codes, onContinue }: { codes: string[]; onContinue(): void }) {
  const { t } = useTranslation()
  return (
    <Stack>
      <Alert color="yellow" variant="light" icon={<IconShieldLock size={18} />}>
        {t('auth.recoveryText')}
      </Alert>
      <SimpleGrid cols={2} spacing="xs">
        {codes.map((c) => (
          <Code key={c} ta="center" fz="sm" data-testid="recovery-code">
            {c}
          </Code>
        ))}
      </SimpleGrid>
      <Group grow>
        <Button variant="default" onClick={() => saveBlob(new Blob([codes.join('\n') + '\n'], { type: 'text/plain' }), 'rentcar-recovery-codes.txt')}>
          {t('auth.downloadCodes')}
        </Button>
        <Button onClick={onContinue}>{t('auth.recoverySaved')}</Button>
      </Group>
    </Stack>
  )
}

export function LoginPage() {
  const { t } = useTranslation()
  const { acceptLogin } = useAuth()
  const navigate = useNavigate()
  const location = useLocation()
  const from = (location.state as { from?: string } | null)?.from
  const [step, setStep] = useState<Step>({ kind: 'credentials' })

  // Clients go back where they came from (e.g. the vehicle page); staff go to their dashboard.
  const finish = (user: UserDto) => {
    notifySuccess(t('auth.welcome', { name: user.firstName }))
    const target = user.role === 'Client' ? from ?? '/' : from?.startsWith('/staff') ? from : homeFor(user.role)
    navigate(target, { replace: true })
  }

  const handleStep = (next: LoginStep) => {
    if (next.kind === 'signedIn') finish(next.user)
    else setStep(next)
  }

  const restart = () => setStep({ kind: 'credentials' })

  const title =
    step.kind === 'credentials' ? t('auth.loginTitle') : step.kind === 'twoFactor' ? t('auth.twoFactorTitle') : step.kind === 'setup' ? t('auth.setupTitle') : t('auth.recoveryTitle')

  return (
    <Container size={460} py={48}>
      <Paper withBorder shadow="sm" p="xl" radius="md">
        <Stack>
          <div>
            <Title order={2}>{title}</Title>
            {step.kind === 'credentials' && (
              <Text c="dimmed" size="sm">
                {t('auth.loginSubtitle')}
              </Text>
            )}
          </div>
          {step.kind === 'credentials' && <CredentialsForm onStep={handleStep} />}
          {step.kind === 'twoFactor' && <TwoFactorForm token={step.token} onDone={finish} onRestart={restart} />}
          {step.kind === 'setup' && <SetupForm step={step} onConfirmed={(response) => setStep({ kind: 'recovery', response })} onRestart={restart} />}
          {step.kind === 'recovery' && (
            <RecoveryCodes
              codes={step.response.recoveryCodes ?? []}
              onContinue={() => {
                finish(acceptLogin(step.response))
              }}
            />
          )}
          {step.kind === 'credentials' && (
            <Text size="sm" ta="center">
              {t('auth.noAccount')}{' '}
              <Anchor component={Link} to="/register">
                {t('auth.createAccount')}
              </Anchor>
            </Text>
          )}
        </Stack>
      </Paper>
    </Container>
  )
}
