import { useState } from 'react'
import { useMutation, useQuery } from '@tanstack/react-query'
import { useTranslation } from 'react-i18next'
import { Link, useNavigate, useParams } from 'react-router'
import { Alert, Anchor, Badge, Breadcrumbs, Button, Card, Divider, Group, NumberInput, Stack, Stepper, Table, Text, Title } from '@mantine/core'
import { IconRefresh } from '@tabler/icons-react'
import { useApi } from '../../api/ApiProvider'
import { unwrap } from '../../api/http'
import { BookingStatusBadge } from '../../components/badges'
import { ErrorAlert, PageLoader, notifySuccess } from '../../components/feedback'
import { formatMoney, shortId } from '../../lib/format'
import type { DamageCaseDto, InspectionDto } from './common'
import { ConfirmAction, Requirement } from './components'
import { InspectionEditor } from './InspectionEditor'
import { useOperatorBooking } from './useOperatorBooking'

type Data = ReturnType<typeof useOperatorBooking>

const DECIDED = ['Approved', 'Charged', 'Waived']

/** The return's progress from the server state: inspection, cases, what the client pays for damages. */
export function returnChecks(data: Data) {
  const inspection = data.inspections.data?.find((i) => i.kind === 'Return')
  const cases = (data.cases.data ?? []).filter((c) => !c.isLate)
  const undecided = cases.filter((c) => !DECIDED.includes(c.status))
  return {
    inspection,
    inspectionOk: inspection != null && inspection.status !== 'Draft',
    cases,
    undecided,
    casesOk: undecided.length === 0,
    approvedDamages: cases.filter((c) => c.status === 'Approved' || c.status === 'Charged').reduce((sum, c) => sum + c.clientCharge, 0),
  }
}

function InspectionStep({ data }: { data: Data }) {
  const { t } = useTranslation()
  const api = useApi()
  const { inspection } = returnChecks(data)
  const create = useMutation({
    mutationFn: () => unwrap(api.client.POST('/api/inspections', { body: { kind: 'Return', bookingId: data.booking.data!.id, vehicleId: null, reason: null } })),
    onSuccess: () => data.inspections.refetch(),
  })
  const onChange = (i: InspectionDto) => {
    void data.inspections.refetch()
    if (i.status !== 'Draft') void data.cases.refetch() // completing opens the damage cases
  }

  if (data.inspections.isError) return <ErrorAlert error={data.inspections.error} onRetry={() => data.inspections.refetch()} />
  if (!inspection) {
    return (
      <Stack align="flex-start">
        <Button onClick={() => create.mutate()} loading={create.isPending}>
          {t('op.takeBack.createInspection')}
        </Button>
        {create.isError && <ErrorAlert error={create.error} />}
      </Stack>
    )
  }
  return (
    <InspectionEditor
      inspection={inspection}
      defaultMileage={data.booking.data?.pickupMileage ?? data.vehicle.data?.mileage}
      damagesTitle={t('op.takeBack.damages')}
      completeLabel={t('op.takeBack.completeInspection')}
      onChange={onChange}
    />
  )
}

function NewDamagesStep({ data }: { data: Data }) {
  const { t } = useTranslation()
  const api = useApi()
  const { inspection, inspectionOk } = returnChecks(data)
  const newDamages = useQuery({
    queryKey: ['op', 'new-damages', inspection?.id],
    queryFn: () => unwrap(api.client.GET('/api/inspections/{id}/new-damages', { params: { path: { id: inspection!.id } } })),
    enabled: inspectionOk,
  })
  if (!inspectionOk) return <Requirement ok={false}>{t('op.takeBack.stepInspection')}</Requirement>
  if (newDamages.isError) return <ErrorAlert error={newDamages.error} onRetry={() => newDamages.refetch()} />
  if (!newDamages.data) return <PageLoader />
  const d = newDamages.data
  if (d.damages.length === 0) return <Requirement ok>{t('op.takeBack.noNewDamages')}</Requirement>

  return (
    <Stack>
      <Alert color="orange">{t('op.takeBack.newDamagesFound', { count: d.damages.length })}</Alert>
      <Table fz="sm" striped>
        <Table.Tbody>
          {d.damages.map((x) => (
            <Table.Tr key={x.damageId} data-testid="new-damage">
              <Table.Td>
                {t(`zone.${x.zone}`)} · {t(`component.${x.component}`)}
              </Table.Td>
              <Table.Td>
                {t(`damageType.${x.type}`)} · {t('inspection.severity', { value: x.severity })}
              </Table.Td>
              <Table.Td>{x.description}</Table.Td>
              <Table.Td>{t('op.takeBack.suggested', { amount: formatMoney(x.suggestedCost, d.currency) })}</Table.Td>
              <Table.Td>{x.caseStatus && <Badge variant="light">{t(`op.takeBack.caseStatusName.${x.caseStatus}`)}</Badge>}</Table.Td>
            </Table.Tr>
          ))}
        </Table.Tbody>
      </Table>
    </Stack>
  )
}

/** The fees FinishRental would charge now (server calculation), with the deposit split. */
function FeesPreview({ data, fines }: { data: Data; fines: number }) {
  const { t } = useTranslation()
  const api = useApi()
  const checks = returnChecks(data)
  const i = checks.inspection
  const preview = useQuery({
    queryKey: ['op', 'return-preview', data.booking.data?.id, i?.mileage, i?.fuelLevelPercent, i?.isClean, fines, checks.approvedDamages],
    queryFn: () =>
      unwrap(
        api.client.POST('/api/booking/operator/bookings/{bookingId}/return-preview', {
          params: { path: { bookingId: data.booking.data!.id } },
          body: { mileage: i!.mileage ?? 0, fuelLevelPercent: i!.fuelLevelPercent ?? 100, isClean: i!.isClean ?? true, trafficFines: fines, approvedDamages: checks.approvedDamages },
        }),
      ),
    enabled: checks.inspectionOk && i?.mileage != null,
  })
  if (!checks.inspectionOk) return <Requirement ok={false}>{t('op.takeBack.stepInspection')}</Requirement>
  if (preview.isError) return <ErrorAlert error={preview.error} onRetry={() => preview.refetch()} />
  if (!preview.data) return <PageLoader />
  const p = preview.data

  return (
    <Card withBorder radius="md" maw={640} data-testid="fees-preview">
      <Title order={5} mb="xs">
        {t('op.takeBack.feesTitle')}
      </Title>
      <Text size="xs" c="dimmed">
        {t('op.takeBack.driven', { km: p.drivenKm, included: p.includedKm })}
        {p.hoursLate > 0 ? ` · ${t('op.takeBack.late', { hours: p.hoursLate })}` : ''}
      </Text>
      {p.charges.length === 0 ? (
        <Text size="sm" mt="xs">
          {t('op.takeBack.noFees')}
        </Text>
      ) : (
        <Table fz="sm" mt="xs" withRowBorders={false}>
          <Table.Tbody>
            {p.charges.map((c, idx) => (
              <Table.Tr key={idx}>
                <Table.Td>
                  <b>{t(`chargeKind.${c.kind}`)}</b> <Text span size="xs" c="dimmed">{c.description}</Text>
                </Table.Td>
                <Table.Td ta="right">{formatMoney(c.amount, p.currency)}</Table.Td>
              </Table.Tr>
            ))}
            <Table.Tr>
              <Table.Td fw={700}>{t('quote.total')}</Table.Td>
              <Table.Td ta="right" fw={700} data-testid="fees-total">
                {formatMoney(p.totalFees, p.currency)}
              </Table.Td>
            </Table.Tr>
          </Table.Tbody>
        </Table>
      )}
      <Divider my="xs" />
      <Text size="sm">{t('op.takeBack.fromDeposit', { amount: formatMoney(p.fromDeposit, p.currency) })}</Text>
      {p.toCharge > 0 && <Text size="sm">{t('op.takeBack.toCharge', { amount: formatMoney(p.toCharge, p.currency) })}</Text>}
      <Text size="sm" fw={600}>
        {t('op.takeBack.released', { amount: formatMoney(p.depositReleased, p.currency) })}
      </Text>
      {!checks.casesOk && (
        <Text size="xs" c="orange" mt="xs">
          {t('op.takeBack.damagesPending')}
        </Text>
      )}
    </Card>
  )
}

function FeesStep({ data, fines, onFines }: { data: Data; fines: number; onFines(v: number): void }) {
  const { t } = useTranslation()
  return (
    <Stack>
      <NumberInput label={t('op.takeBack.fines')} value={fines} onChange={(v) => onFines(Number(v) || 0)} min={0} suffix=" MDL" maw={240} />
      <FeesPreview data={data} fines={fines} />
    </Stack>
  )
}

function CaseRow({ damageCase, onDone }: { damageCase: DamageCaseDto; onDone(): void }) {
  const { t } = useTranslation()
  const api = useApi()
  const [amount, setAmount] = useState<number | string>(damageCase.estimatedCost ?? damageCase.suggestedCost)
  const c = damageCase

  return (
    <Card withBorder padding="sm" radius="md" data-testid="damage-case">
      <Group justify="space-between" align="flex-start">
        <div>
          <Group gap={6}>
            <Text size="sm" fw={600}>
              {c.description}
            </Text>
            <Badge variant="light" color={c.status === 'Open' ? 'orange' : c.status === 'Estimated' ? 'blue' : 'green'}>
              {t(`op.takeBack.caseStatusName.${c.status}`)}
            </Badge>
          </Group>
          <Text size="xs" c="dimmed">
            {t('inspection.severity', { value: c.severity })} · {t('op.takeBack.suggested', { amount: formatMoney(c.suggestedCost, c.currency) })}
            {c.estimatedCost != null ? ` · ${t('op.takeBack.estimated', { amount: formatMoney(c.estimatedCost, c.currency) })}` : ''}
          </Text>
          {c.coveredByInsurance && (
            <Text size="xs" c="teal">
              {t('op.takeBack.covered')}
            </Text>
          )}
          {DECIDED.includes(c.status) && (
            <Text size="xs">
              {t('op.common.amount')}: {formatMoney(c.clientCharge, c.currency)} {c.waiveReason ? `· ${c.waiveReason}` : ''}
            </Text>
          )}
        </div>
        <Group gap="xs">
          {c.status === 'Open' && (
            <Badge color="orange" variant="outline">
              {t('op.takeBack.waitingEstimate')}
            </Badge>
          )}
          {c.status === 'Estimated' && (
            <ConfirmAction
              label={t('op.takeBack.approve')}
              size="xs"
              message={c.description}
              onConfirm={async () => {
                await unwrap(api.client.POST('/api/inspections/damage-cases/{caseId}/approve', { params: { path: { caseId: c.id } }, body: { amount: Number(amount) } }))
                notifySuccess(t('op.common.saved'))
                onDone()
              }}
            >
              <NumberInput label={t('op.takeBack.approveAmount')} value={amount} onChange={setAmount} min={0} suffix={` ${c.currency}`} />
            </ConfirmAction>
          )}
          {(c.status === 'Open' || c.status === 'Estimated') && (
            <ConfirmAction
              label={t('op.takeBack.waive')}
              size="xs"
              variant="light"
              color="gray"
              message={c.description}
              withReason
              reasonLabel={t('op.takeBack.waiveReason')}
              onConfirm={async (reason) => {
                await unwrap(api.client.POST('/api/inspections/damage-cases/{caseId}/waive', { params: { path: { caseId: c.id } }, body: { reason } }))
                notifySuccess(t('op.common.saved'))
                onDone()
              }}
            />
          )}
        </Group>
      </Group>
    </Card>
  )
}

function CasesStep({ data }: { data: Data }) {
  const { t } = useTranslation()
  const checks = returnChecks(data)
  if (!checks.inspectionOk) return <Requirement ok={false}>{t('op.takeBack.stepInspection')}</Requirement>
  if (data.cases.isError) return <ErrorAlert error={data.cases.error} onRetry={() => data.cases.refetch()} />
  return (
    <Stack>
      <Group justify="space-between">
        <Requirement ok={checks.casesOk}>{checks.casesOk ? t('op.takeBack.allDecided') : t('op.takeBack.undecided', { count: checks.undecided.length })}</Requirement>
        <Button size="xs" variant="subtle" leftSection={<IconRefresh size={14} />} onClick={() => data.cases.refetch()} loading={data.cases.isFetching}>
          {t('op.common.refresh')}
        </Button>
      </Group>
      {checks.cases.map((c) => (
        <CaseRow key={c.id} damageCase={c} onDone={() => data.cases.refetch()} />
      ))}
    </Stack>
  )
}

function FinishStep({ data, fines }: { data: Data; fines: number }) {
  const { t } = useTranslation()
  const api = useApi()
  const navigate = useNavigate()
  const checks = returnChecks(data)
  const b = data.booking.data!
  const finish = useMutation({
    mutationFn: () =>
      unwrap(
        api.client.POST('/api/booking/operator/bookings/{bookingId}/finish-rental', {
          params: { path: { bookingId: b.id } },
          body: {
            mileage: checks.inspection!.mileage ?? 0,
            fuelLevelPercent: checks.inspection!.fuelLevelPercent ?? 100,
            isClean: checks.inspection!.isClean ?? true,
            trafficFines: fines,
            notes: checks.inspection!.notes,
          },
        }),
      ),
    onSuccess: () => {
      notifySuccess(t('op.takeBack.finished'))
      data.refresh()
      navigate(`/staff/bookings/${b.id}`)
    },
  })

  return (
    <Stack>
      <Requirement ok={checks.inspectionOk}>{t('op.takeBack.stepInspection')}</Requirement>
      <Requirement ok={checks.casesOk}>{checks.casesOk ? t('op.takeBack.allDecided') : t('op.takeBack.undecided', { count: checks.undecided.length })}</Requirement>
      {checks.inspectionOk && <FeesPreview data={data} fines={fines} />}
      <Alert variant="light">{t('op.takeBack.finishHint')}</Alert>
      {finish.isError && <ErrorAlert error={finish.error} />}
      <Group>
        <Button size="md" onClick={() => finish.mutate()} loading={finish.isPending} disabled={!checks.inspectionOk || !checks.casesOk} data-testid="finish-rental">
          {t('op.takeBack.finish')}
        </Button>
      </Group>
    </Stack>
  )
}

export function ReturnWizard() {
  const { t } = useTranslation()
  const { id } = useParams()
  const data = useOperatorBooking(id)
  const [step, setStep] = useState(0)
  const [fines, setFines] = useState(0)

  if (data.booking.isPending) return <PageLoader />
  if (data.booking.isError) return <ErrorAlert error={data.booking.error} onRetry={() => data.booking.refetch()} />
  const b = data.booking.data
  const checks = returnChecks(data)
  const done = (ok: boolean) => (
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
        <Text size="sm">{t('op.takeBack.title')}</Text>
      </Breadcrumbs>
      <Group>
        <Title order={2}>{t('op.takeBack.title')}</Title>
        <BookingStatusBadge status={b.status} />
        {data.vehicle.data && (
          <Text c="dimmed">
            {data.vehicle.data.make} {data.vehicle.data.model} · {data.vehicle.data.registrationNumber}
          </Text>
        )}
      </Group>
      {b.status !== 'Active' ? (
        <Alert color="orange">{t('op.takeBack.notActive')}</Alert>
      ) : (
        <Card withBorder radius="md" padding="lg">
          <Stepper active={step} onStepClick={setStep} allowNextStepsSelect size="sm" wrap>
            <Stepper.Step label={t('op.takeBack.stepInspection')} description={done(checks.inspectionOk)}>
              <InspectionStep data={data} />
            </Stepper.Step>
            <Stepper.Step label={t('op.takeBack.stepNewDamages')}>
              <NewDamagesStep data={data} />
            </Stepper.Step>
            <Stepper.Step label={t('op.takeBack.stepFees')}>
              <FeesStep data={data} fines={fines} onFines={setFines} />
            </Stepper.Step>
            <Stepper.Step label={t('op.takeBack.stepCases')} description={checks.inspectionOk ? done(checks.casesOk) : undefined}>
              <CasesStep data={data} />
            </Stepper.Step>
            <Stepper.Step label={t('op.takeBack.stepFinish')}>
              <FinishStep data={data} fines={fines} />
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
