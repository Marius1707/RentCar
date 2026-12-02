import { useState } from 'react'
import { useMutation } from '@tanstack/react-query'
import { useTranslation } from 'react-i18next'
import { Link, useNavigate, useParams } from 'react-router'
import { Alert, Anchor, Badge, Breadcrumbs, Button, Card, Group, NumberInput, SegmentedControl, Slider, Stack, Stepper, Text, TextInput, Title } from '@mantine/core'
import { IconDownload } from '@tabler/icons-react'
import { useApi } from '../../api/ApiProvider'
import { isApiError } from '../../api/errors'
import { saveBlob, unwrap } from '../../api/http'
import type { ContractDto, PaymentMethod } from '../../api/types'
import { BookingStatusBadge, ContractStatusBadge } from '../../components/badges'
import { ErrorAlert, PageLoader, notifySuccess, useNotifyError } from '../../components/feedback'
import { OtpDialog } from '../../components/OtpDialog'
import { formatDate, formatMoney, fullName, shortId } from '../../lib/format'
import { ageOn, type InspectionDto } from './common'
import { ConfirmAction, Requirement, SignaturePad } from './components'
import { InspectionEditor } from './InspectionEditor'
import { useOperatorBooking } from './useOperatorBooking'

type Data = ReturnType<typeof useOperatorBooking>

/** What each step still needs (computed from the server state, so reloading the page keeps the progress). */
export function handoverChecks(data: Data) {
  const b = data.booking.data
  const profile = data.customer.data?.clientProfile
  const contract = data.contract.data
  const pickup = data.inspections.data?.find((i) => i.kind === 'Pickup')
  const pending = (data.payments.data?.payments ?? []).filter((p) => p.status === 'Pending')
  return {
    clientOk: profile?.verificationStatus === 'Approved' && !profile.isBlacklisted,
    contractOk: contract != null && contract.status === 'Signed' && !contract.hasUnsignedAddenda,
    paymentOk: b != null && pending.length === 0 && b.paidAmount >= b.totalPrice,
    pendingPayments: pending,
    inspection: pickup,
    inspectionOk: pickup?.status === 'Completed' || pickup?.status === 'ConfirmedByClient',
  }
}

function ClientStep({ data }: { data: Data }) {
  const { t } = useTranslation()
  const c = data.customer.data
  const p = c?.clientProfile
  if (data.customer.isError) return <ErrorAlert error={data.customer.error} onRetry={() => data.customer.refetch()} />
  if (!c || !p) return <PageLoader />
  return (
    <Stack>
      <Card withBorder radius="md">
        <Text fw={700}>{fullName(c)}</Text>
        <Text size="sm">
          {c.email} · {p.phone}
        </Text>
        <Text size="sm">{t('op.handover.driverAge', { age: ageOn(p.dateOfBirth), date: formatDate(p.licenseIssuedOn) })}</Text>
        <Text size="sm">
          IDNP {p.idnp} · {t('op.clients.license', { category: p.licenseCategory, date: formatDate(p.licenseIssuedOn) })}
        </Text>
      </Card>
      <Requirement ok={p.verificationStatus === 'Approved'}>{p.verificationStatus === 'Approved' ? t('op.handover.clientVerified') : t('op.handover.clientNotVerified')}</Requirement>
      {p.isBlacklisted && <Requirement ok={false}>{t('op.handover.clientBlacklisted')}</Requirement>}
      <Group>
        <Button component={Link} to={`/staff/clients/${c.id}`} variant="light">
          {t('op.handover.checkClient')}
        </Button>
      </Group>
    </Stack>
  )
}

function ContractStep({ data }: { data: Data }) {
  const { t } = useTranslation()
  const api = useApi()
  const notifyError = useNotifyError()
  const [otpFor, setOtpFor] = useState<{ addendumId: string | null } | null>(null)
  const contract = data.contract.data
  const handwritten = useMutation({
    mutationFn: (dataUrl: string) => unwrap(api.client.POST('/api/contracts/{contractId}/handwritten-signature', { params: { path: { contractId: contract!.id } }, body: { imageBase64: dataUrl } })),
    onSuccess: () => {
      notifySuccess(t('op.handover.signatureSaved'))
      void data.contract.refetch()
    },
    onError: notifyError,
  })
  const pdf = useMutation({
    mutationFn: () => api.download(`/api/contracts/${contract!.id}/pdf`),
    onSuccess: ({ blob }) => saveBlob(blob, `${contract!.number}.pdf`),
    onError: notifyError,
  })

  if (!contract) {
    return data.contract.isError && !(isApiError(data.contract.error) && data.contract.error.status === 404) ? (
      <ErrorAlert error={data.contract.error} onRetry={() => data.contract.refetch()} />
    ) : (
      <Requirement ok={false}>{t('op.handover.contractMissing')}</Requirement>
    )
  }

  const c: ContractDto = contract
  const needsOtp = c.missingSignatures.includes('Otp')
  const needsDrawn = c.missingSignatures.includes('Handwritten')
  const pendingAddenda = c.addenda.filter((a) => a.status === 'PendingSignature')

  return (
    <Stack>
      <Group justify="space-between">
        <Group>
          <Text fw={600}>
            {c.number} · {t('contract.version', { version: c.version })}
          </Text>
          <ContractStatusBadge status={c.status} />
        </Group>
        <Button variant="default" size="xs" leftSection={<IconDownload size={14} />} onClick={() => pdf.mutate()} loading={pdf.isPending}>
          {t('op.handover.contractPdf')}
        </Button>
      </Group>
      <Requirement ok={!needsOtp}>{needsOtp ? t('op.handover.needOtp') : `${t('signatureMethod.Otp')} ✓`}</Requirement>
      {needsOtp && (
        <Group>
          <Button onClick={() => setOtpFor({ addendumId: null })}>{t('op.handover.sendOtp')}</Button>
          <Text size="xs" c="dimmed" maw={420}>
            {t('op.handover.otpText')}
          </Text>
        </Group>
      )}
      <Requirement ok={!needsDrawn}>{needsDrawn ? t('op.handover.needHandwritten') : `${t('signatureMethod.Handwritten')} ✓`}</Requirement>
      {needsDrawn && (
        <Card withBorder radius="md" maw={560}>
          <Text size="sm" fw={600} mb="xs">
            {t('op.handover.drawSignature')}
          </Text>
          <SignaturePad onSave={(dataUrl) => handwritten.mutate(dataUrl)} saving={handwritten.isPending} />
        </Card>
      )}
      {pendingAddenda.map((a) => (
        <Group key={a.id}>
          <Requirement ok={false}>
            {t('op.handover.unsignedAddenda')} {a.number}
          </Requirement>
          <Button size="xs" variant="light" onClick={() => setOtpFor({ addendumId: a.id })}>
            {t('contract.signAddendum')}
          </Button>
        </Group>
      ))}
      {c.status === 'Signed' && pendingAddenda.length === 0 && <Requirement ok>{t('op.handover.contractSigned')}</Requirement>}

      <OtpDialog
        opened={otpFor != null}
        title={t('op.handover.sendOtp')}
        description={t('op.handover.otpText')}
        onClose={() => setOtpFor(null)}
        requestCode={async (channel) => {
          const challenge = await unwrap(api.client.POST('/api/contracts/{contractId}/otp', { params: { path: { contractId: c.id } }, body: { channel, addendumId: otpFor?.addendumId ?? null } }))
          return { challengeId: challenge.challengeId, sentTo: challenge.sentTo, expiresAt: challenge.expiresAt, attemptsLeft: challenge.attemptsLeft }
        }}
        confirmCode={async (challengeId, code) => {
          await unwrap(api.client.POST('/api/contracts/{contractId}/sign', { params: { path: { contractId: c.id } }, body: { challengeId, code } }))
          notifySuccess(t('contract.signedOk'))
          void data.contract.refetch()
        }}
      />
    </Stack>
  )
}

export interface DepositChoice {
  method: PaymentMethod
  card: string
}

function PaymentStep({ data, deposit, onDeposit }: { data: Data; deposit: DepositChoice; onDeposit(d: DepositChoice): void }) {
  const { t } = useTranslation()
  const api = useApi()
  const b = data.booking.data!
  const checks = handoverChecks(data)
  if (data.payments.isError) return <ErrorAlert error={data.payments.error} onRetry={() => data.payments.refetch()} />

  return (
    <Stack>
      <Text size="sm">{t('op.handover.paymentMethod', { method: b.paymentMethod ? t(`paymentMethod.${b.paymentMethod}`) : '—' })}</Text>
      <Requirement ok={b.paidAmount >= b.totalPrice}>{t('op.handover.paid', { amount: formatMoney(b.paidAmount, b.currency), total: formatMoney(b.totalPrice, b.currency) })}</Requirement>
      {checks.pendingPayments.map((p) => (
        <Group key={p.id}>
          <Requirement ok={false}>{t('op.handover.cashPending', { amount: formatMoney(p.amount, p.currency) })}</Requirement>
          <ConfirmAction
            label={t('op.handover.confirmCash')}
            size="xs"
            message={t('op.payments.confirmPaymentText', { amount: formatMoney(p.amount, p.currency) })}
            onConfirm={async () => {
              await unwrap(api.client.POST('/api/payments/operator/payments/{paymentId}/confirm', { params: { path: { paymentId: p.id } } }))
              notifySuccess(t('op.handover.cashConfirmed'))
              data.refresh()
            }}
          />
        </Group>
      ))}
      {checks.paymentOk && <Requirement ok>{t('op.handover.paymentOk')}</Requirement>}
      <Card withBorder radius="md" maw={560}>
        <Text size="sm" fw={600}>
          {t('op.handover.deposit', { amount: formatMoney(b.depositAmount, b.currency) })}
        </Text>
        <Text size="sm" mt="xs">
          {t('op.handover.depositMethod')}
        </Text>
        <SegmentedControl
          mt={4}
          value={deposit.method}
          onChange={(v) => onDeposit({ ...deposit, method: v as PaymentMethod })}
          data={[
            { value: 'Card', label: t('op.handover.depositCard') },
            { value: 'Cash', label: t('op.handover.depositCash') },
          ]}
        />
        {deposit.method === 'Card' && (
          <TextInput mt="sm" label={t('op.handover.cardNumber')} value={deposit.card} onChange={(e) => onDeposit({ ...deposit, card: e.currentTarget.value })} inputMode="numeric" />
        )}
      </Card>
    </Stack>
  )
}

function InspectionStep({ data, defaultMileage }: { data: Data; defaultMileage?: number }) {
  const { t } = useTranslation()
  const api = useApi()
  const inspection = handoverChecks(data).inspection
  const create = useMutation({
    mutationFn: () => unwrap(api.client.POST('/api/inspections', { body: { kind: 'Pickup', bookingId: data.booking.data!.id, vehicleId: null, reason: null } })),
    onSuccess: () => data.inspections.refetch(),
  })
  const onChange = (_: InspectionDto) => void data.inspections.refetch()

  if (data.inspections.isError) return <ErrorAlert error={data.inspections.error} onRetry={() => data.inspections.refetch()} />
  if (!inspection) {
    return (
      <Stack align="flex-start">
        <Button onClick={() => create.mutate()} loading={create.isPending}>
          {t('op.handover.inspectionCreate')}
        </Button>
        <Text size="sm" c="dimmed">
          {t('op.handover.inspectionQuick')}
        </Text>
        {create.isError && <ErrorAlert error={create.error} />}
      </Stack>
    )
  }
  return (
    <Stack>
      {inspection.status !== 'Draft' && <Requirement ok>{t('op.handover.inspectionDone')}</Requirement>}
      <InspectionEditor
        inspection={inspection}
        defaultMileage={defaultMileage}
        damagesTitle={t('op.handover.existingDamages')}
        completeLabel={t('op.handover.completeInspection')}
        onChange={onChange}
      />
    </Stack>
  )
}

function StartStep({ data, deposit }: { data: Data; deposit: DepositChoice }) {
  const { t } = useTranslation()
  const api = useApi()
  const navigate = useNavigate()
  const checks = handoverChecks(data)
  const b = data.booking.data!
  const [mileage, setMileage] = useState<number | string>(checks.inspection?.mileage ?? data.vehicle.data?.mileage ?? '')
  const [fuel, setFuel] = useState(checks.inspection?.fuelLevelPercent ?? 100)
  const start = useMutation({
    mutationFn: () =>
      unwrap(
        api.client.POST('/api/booking/operator/bookings/{bookingId}/start-rental', {
          params: { path: { bookingId: b.id } },
          body: { mileage: Number(mileage), fuelLevelPercent: fuel, notes: null, depositMethod: deposit.method, cardToken: deposit.method === 'Card' ? deposit.card.replace(/\D/g, '') : null },
        }),
      ),
    onSuccess: () => {
      notifySuccess(t('op.handover.started'))
      data.refresh()
      navigate(`/staff/bookings/${b.id}`)
    },
  })

  return (
    <Stack>
      <Requirement ok={checks.clientOk}>{t('op.handover.stepClient')}</Requirement>
      <Requirement ok={checks.contractOk}>{t('op.handover.stepContract')}</Requirement>
      <Requirement ok={checks.paymentOk}>{t('op.handover.stepPayment')}</Requirement>
      <Requirement ok={checks.inspectionOk}>{checks.inspectionOk ? t('op.handover.stepInspection') : `${t('op.handover.stepInspection')} — ${t('op.handover.inspectionQuick')}`}</Requirement>
      {!checks.inspectionOk && (
        <Card withBorder radius="md" maw={560}>
          <NumberInput label={t('op.handover.mileage')} value={mileage} onChange={setMileage} min={0} suffix=" km" />
          <Text size="sm" mt="sm">
            {t('op.handover.fuel')}: {fuel}%
          </Text>
          <Slider value={fuel} onChange={setFuel} step={5} mb="sm" aria-label={t('op.handover.fuel')} />
        </Card>
      )}
      <Alert variant="light">{t('op.handover.startHint')}</Alert>
      {start.isError && <ErrorAlert error={start.error} />}
      <Group>
        <Button size="md" onClick={() => start.mutate()} loading={start.isPending} disabled={!checks.contractOk || !checks.paymentOk || mileage === ''} data-testid="start-rental">
          {t('op.handover.start')}
        </Button>
      </Group>
    </Stack>
  )
}

export function HandoverWizard() {
  const { t } = useTranslation()
  const { id } = useParams()
  const data = useOperatorBooking(id)
  const [step, setStep] = useState(0)
  const [deposit, setDeposit] = useState<DepositChoice>({ method: 'Card', card: '4242 4242 4242 4242' })

  if (data.booking.isPending) return <PageLoader />
  if (data.booking.isError) return <ErrorAlert error={data.booking.error} onRetry={() => data.booking.refetch()} />
  const b = data.booking.data
  const checks = handoverChecks(data)
  const status = (ok: boolean) => (
    <Badge size="xs" color={ok ? 'green' : 'red'} variant="light">
      {ok ? t('op.handover.ready') : t('op.handover.missing')}
    </Badge>
  )

  return (
    <Stack>
      <Breadcrumbs>
        <Anchor component={Link} to="/staff/bookings">
          {t('op.bookings.title')}
        </Anchor>
        <Anchor component={Link} to={`/staff/bookings/${b.id}`}>
          #{shortId(b.id)}
        </Anchor>
        <Text size="sm">{t('op.handover.title')}</Text>
      </Breadcrumbs>
      <Group>
        <Title order={2}>{t('op.handover.title')}</Title>
        <BookingStatusBadge status={b.status} />
        {data.vehicle.data && (
          <Text c="dimmed">
            {data.vehicle.data.make} {data.vehicle.data.model} · {data.vehicle.data.registrationNumber}
          </Text>
        )}
      </Group>
      {b.status !== 'Confirmed' ? (
        <Alert color="orange">{t('op.handover.notConfirmed')}</Alert>
      ) : (
        <Card withBorder radius="md" padding="lg">
          <Stepper active={step} onStepClick={setStep} allowNextStepsSelect size="sm" wrap>
            <Stepper.Step label={t('op.handover.stepClient')} description={status(checks.clientOk)}>
              <ClientStep data={data} />
            </Stepper.Step>
            <Stepper.Step label={t('op.handover.stepContract')} description={status(checks.contractOk)}>
              <ContractStep data={data} />
            </Stepper.Step>
            <Stepper.Step label={t('op.handover.stepPayment')} description={status(checks.paymentOk)}>
              <PaymentStep data={data} deposit={deposit} onDeposit={setDeposit} />
            </Stepper.Step>
            <Stepper.Step label={t('op.handover.stepInspection')} description={status(checks.inspectionOk)}>
              <InspectionStep data={data} defaultMileage={data.vehicle.data?.mileage} />
            </Stepper.Step>
            <Stepper.Step label={t('op.handover.stepStart')}>
              <StartStep data={data} deposit={deposit} />
            </Stepper.Step>
          </Stepper>
          <Group justify="space-between" mt="xl">
            <Button variant="default" onClick={() => setStep((s) => Math.max(0, s - 1))} disabled={step === 0}>
              {t('app.back')}
            </Button>
            {step < 4 && <Button onClick={() => setStep((s) => Math.min(4, s + 1))}>{t('app.continue')}</Button>}
          </Group>
        </Card>
      )}
    </Stack>
  )
}
