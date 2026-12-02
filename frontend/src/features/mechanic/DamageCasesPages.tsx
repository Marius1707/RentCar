import { useState } from 'react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { useTranslation } from 'react-i18next'
import { Link, useParams, useSearchParams } from 'react-router'
import { Alert, Anchor, Badge, Breadcrumbs, Button, Card, Group, NumberInput, SimpleGrid, Stack, Tabs, Text, Textarea, Title } from '@mantine/core'
import { IconCircleCheck, IconInfoCircle, IconSend } from '@tabler/icons-react'
import { useApi } from '../../api/ApiProvider'
import { unwrap } from '../../api/http'
import { AuthImage } from '../../components/AuthImage'
import { Empty, ErrorAlert, PageLoader, notifySuccess } from '../../components/feedback'
import { formatDateTime, formatMoney } from '../../lib/format'
import type { DamageCaseDto, InspectionDto } from '../operator/common'
import { mechKeys, useFleetIndex } from './common'
import { RowLink } from './MechanicDashboardPage'

const CASE_COLORS: Record<DamageCaseDto['status'], string> = { Open: 'orange', Estimated: 'blue', Approved: 'teal', Charged: 'teal', Waived: 'gray' }

/** /staff/damage-cases: the cases to estimate first, then the ones sent to the operator, then all. */
export function DamageCasesPage() {
  const { t } = useTranslation()
  const api = useApi()
  const fleet = useFleetIndex()
  const [params, setParams] = useSearchParams()
  const tab = params.get('tab') ?? 'Open'
  const status = tab === 'all' ? undefined : (tab as DamageCaseDto['status'])
  const cases = useQuery({
    queryKey: mechKeys.cases(tab),
    queryFn: () => unwrap(api.client.GET('/api/inspections/damage-cases', { params: { query: { status } } })),
  })

  return (
    <Stack>
      <Title order={2}>{t('mech.cases.title')}</Title>
      <Tabs value={tab} onChange={(v) => setParams(v === 'Open' ? {} : { tab: v ?? 'Open' }, { replace: true })}>
        <Tabs.List grow>
          <Tabs.Tab value="Open">{t('mech.cases.tabOpen')}</Tabs.Tab>
          <Tabs.Tab value="Estimated">{t('mech.cases.tabEstimated')}</Tabs.Tab>
          <Tabs.Tab value="all">{t('mech.cases.tabAll')}</Tabs.Tab>
        </Tabs.List>
      </Tabs>
      {cases.isError ? (
        <ErrorAlert error={cases.error} onRetry={() => cases.refetch()} />
      ) : !cases.data ? (
        <PageLoader />
      ) : cases.data.length === 0 ? (
        <Empty title={t('mech.cases.empty')} />
      ) : (
        <Stack gap={6}>
          {cases.data.map((c) => {
            const v = fleet.index.get(c.vehicleId)
            return (
              <RowLink key={c.id} to={`/staff/damage-cases/${c.id}`} testId="damage-case-row">
                <Group justify="space-between" wrap="nowrap">
                  <Text size="sm" fw={600} truncate>
                    {v ? `${v.registrationNumber} · ` : ''}
                    {c.description}
                  </Text>
                  <Badge color={CASE_COLORS[c.status]} variant="light" style={{ flexShrink: 0 }}>
                    {t(`op.takeBack.caseStatusName.${c.status}`)}
                  </Badge>
                </Group>
                <Text size="xs" c="dimmed">
                  {t('inspection.severity', { value: c.severity })} · {t('mech.cases.suggested', { amount: formatMoney(c.suggestedCost, c.currency) })}
                  {c.estimatedCost != null && ` · ${t('mech.cases.estimate', { amount: formatMoney(c.estimatedCost, c.currency) })}`} · {t('mech.cases.openedAt', { date: formatDateTime(c.openedAt) })}
                </Text>
              </RowLink>
            )
          })}
        </Stack>
      )}
    </Stack>
  )
}

/** The photos of a damage, or "no photos". */
function DamagePhotos({ inspectionId, damage }: { inspectionId: string; damage: InspectionDto['damages'][number] }) {
  const { t } = useTranslation()
  if (damage.photoCount === 0)
    return (
      <Text size="xs" c="dimmed">
        {t('mech.cases.noPhotos')}
      </Text>
    )
  return (
    <SimpleGrid cols={2} spacing={6}>
      {Array.from({ length: damage.photoCount }, (_, i) => (
        <AuthImage key={i} path={`/api/inspections/${inspectionId}/damages/${damage.id}/photos/${i}`} alt={damage.description} w="100%" h={140} />
      ))}
    </SimpleGrid>
  )
}

function DamageSide({ title, inspectionId, damages, empty }: { title: string; inspectionId?: string; damages: InspectionDto['damages']; empty: string }) {
  const { t } = useTranslation()
  return (
    <Card withBorder radius="md" data-testid="case-side">
      <Title order={5} mb="xs">
        {title}
      </Title>
      {!inspectionId || damages.length === 0 ? (
        <Text size="sm" c="dimmed">
          {empty}
        </Text>
      ) : (
        <Stack gap="sm">
          {damages.map((d) => (
            <div key={d.id}>
              <Text size="sm" fw={600}>
                {t(`zone.${d.zone}`)} · {t(`component.${d.component}`)}
              </Text>
              <Text size="xs" c="dimmed" mb={4}>
                {t(`damageType.${d.type}`)} · {t('inspection.severity', { value: d.severity })} · {d.description}
              </Text>
              <DamagePhotos inspectionId={inspectionId} damage={d} />
            </div>
          ))}
        </Stack>
      )}
    </Card>
  )
}

/** The mechanic's estimate: parts + labour (the total is their sum) and a note for the operator. */
function EstimateForm({ damageCase, onSaved }: { damageCase: DamageCaseDto; onSaved(c: DamageCaseDto): void }) {
  const { t } = useTranslation()
  const api = useApi()
  const [parts, setParts] = useState<number | string>(damageCase.estimatedPartsCost ?? '')
  const [labor, setLabor] = useState<number | string>(damageCase.estimatedLaborCost ?? '')
  const [note, setNote] = useState(damageCase.estimateNote ?? '')
  const total = Math.round(((Number(parts) || 0) + (Number(labor) || 0)) * 100) / 100
  const send = useMutation({
    mutationFn: () =>
      unwrap(
        api.client.POST('/api/inspections/damage-cases/{caseId}/estimate', {
          params: { path: { caseId: damageCase.id } },
          body: { amount: total, note: note.trim() || null, partsCost: Number(parts) || 0, laborCost: Number(labor) || 0 },
        }),
      ),
    onSuccess: (c) => {
      onSaved(c)
      notifySuccess(t('mech.cases.sent'))
    },
  })

  return (
    <Card withBorder radius="md">
      <Title order={5} mb="sm">
        {t('mech.cases.yourEstimate')}
      </Title>
      <Stack>
        <Button variant="light" size="md" onClick={() => (setParts(damageCase.suggestedCost), setLabor(0))}>
          {t('mech.cases.useSuggested')}
        </Button>
        <SimpleGrid cols={{ base: 1, xs: 2 }}>
          <NumberInput size="lg" label={t('mech.cases.parts')} value={parts} onChange={setParts} min={0} decimalScale={2} suffix={` ${damageCase.currency}`} thousandSeparator=" " inputMode="decimal" />
          <NumberInput size="lg" label={t('mech.cases.labor')} value={labor} onChange={setLabor} min={0} decimalScale={2} suffix={` ${damageCase.currency}`} thousandSeparator=" " inputMode="decimal" />
        </SimpleGrid>
        <Textarea label={t('mech.cases.note')} value={note} onChange={(e) => setNote(e.currentTarget.value)} autosize minRows={2} />
        <Text size="xl" fw={700} data-testid="estimate-total">
          {t('mech.cases.total', { amount: formatMoney(total, damageCase.currency) })}
        </Text>
        {send.isError && <ErrorAlert error={send.error} />}
        <Button size="xl" fullWidth leftSection={<IconSend size={18} />} onClick={() => send.mutate()} loading={send.isPending} disabled={total <= 0} data-testid="send-estimate">
          {damageCase.status === 'Estimated' ? t('mech.cases.resend') : t('mech.cases.send')}
        </Button>
      </Stack>
    </Card>
  )
}

/** /staff/damage-cases/:id — pickup and return photos side by side, the suggested cost and the mechanic's estimate. */
export function DamageCasePage() {
  const { t } = useTranslation()
  const { id = '' } = useParams()
  const api = useApi()
  const queryClient = useQueryClient()
  const fleet = useFleetIndex()
  const damageCase = useQuery({ queryKey: mechKeys.case(id), queryFn: () => unwrap(api.client.GET('/api/inspections/damage-cases/{caseId}', { params: { path: { caseId: id } } })) })
  const returnId = damageCase.data?.inspectionId
  const ret = useQuery({
    queryKey: mechKeys.inspection(returnId ?? ''),
    queryFn: () => unwrap(api.client.GET('/api/inspections/{id}', { params: { path: { id: returnId! } } })),
    enabled: !!returnId,
  })
  const pickupId = ret.data?.pickupInspectionId
  const pickup = useQuery({
    queryKey: mechKeys.inspection(pickupId ?? ''),
    queryFn: () => unwrap(api.client.GET('/api/inspections/{id}', { params: { path: { id: pickupId! } } })),
    enabled: !!pickupId,
  })

  if (damageCase.isError) return <ErrorAlert error={damageCase.error} onRetry={() => damageCase.refetch()} />
  if (!damageCase.data) return <PageLoader />
  const c = damageCase.data
  const v = fleet.index.get(c.vehicleId)
  const damage = ret.data?.damages.find((d) => d.id === c.damageId)
  // At pickup: the damages on the same component (else the same zone) of the pickup inspection.
  const pickupDamages = damage
    ? (pickup.data?.damages ?? []).filter((d) => d.zone === damage.zone && d.component === damage.component).length > 0
      ? (pickup.data?.damages ?? []).filter((d) => d.zone === damage.zone && d.component === damage.component)
      : (pickup.data?.damages ?? []).filter((d) => d.zone === damage.zone)
    : []
  const onSaved = (updated: DamageCaseDto) => {
    queryClient.setQueryData(mechKeys.case(id), updated)
    void queryClient.invalidateQueries({ queryKey: ['mech', 'cases'] })
  }
  const decided = c.status === 'Approved' || c.status === 'Charged' || c.status === 'Waived'

  return (
    <Stack>
      <Breadcrumbs>
        <Anchor component={Link} to="/staff/damage-cases">
          {t('mech.cases.title')}
        </Anchor>
        <Text>{c.description}</Text>
      </Breadcrumbs>
      <div>
        <Group gap="xs">
          <Title order={2}>{t('mech.cases.pageTitle')}</Title>
          <Badge color={CASE_COLORS[c.status]}>{t(`op.takeBack.caseStatusName.${c.status}`)}</Badge>
          {c.isLate && <Badge color="red">{t('mech.cases.late')}</Badge>}
        </Group>
        <Text c="dimmed">
          {v ? `${v.registrationNumber} · ${v.name} · ` : ''}
          {c.description} · {t('inspection.severity', { value: c.severity })}
        </Text>
        <Anchor component={Link} to={`/staff/inspections/${c.inspectionId}`} size="sm">
          {t('mech.cases.returnInspection')}
        </Anchor>
      </div>

      <SimpleGrid cols={{ base: 1, sm: 2 }}>
        <DamageSide title={t('mech.cases.atPickup')} inspectionId={pickupId ?? undefined} damages={pickupDamages} empty={ret.data && !pickupId ? t('mech.cases.noPickupInspection') : t('mech.cases.nothingAtPickup')} />
        <DamageSide title={t('mech.cases.atReturn')} inspectionId={returnId} damages={damage ? [damage] : []} empty={ret.isLoading ? t('app.loading') : t('mech.cases.noPhotos')} />
      </SimpleGrid>

      <Card withBorder radius="md">
        <Group justify="space-between">
          <div>
            <Text size="sm" c="dimmed">
              {t('mech.cases.suggestedTitle')}
            </Text>
            <Text size="xl" fw={700} data-testid="suggested-cost">
              {formatMoney(c.suggestedCost, c.currency)}
            </Text>
          </div>
          <IconInfoCircle size={20} color="var(--mantine-color-dimmed)" />
        </Group>
        <Text size="xs" c="dimmed" mt={4}>
          {t('mech.cases.suggestedHint')}
        </Text>
      </Card>

      {c.coveredByInsurance && <Alert color="blue">{t('mech.cases.covered')}</Alert>}

      {c.status === 'Estimated' && c.estimatedCost != null && (
        <Alert color="blue" icon={<IconSend />} data-testid="estimate-sent">
          {t('mech.cases.waitingApproval', { amount: formatMoney(c.estimatedCost, c.currency), date: formatDateTime(c.estimatedAt) })}
          {c.estimatedPartsCost != null && (
            <Text size="xs" mt={4}>
              {t('mech.cases.breakdown', { parts: formatMoney(c.estimatedPartsCost, c.currency), labor: formatMoney(c.estimatedLaborCost ?? 0, c.currency) })}
            </Text>
          )}
        </Alert>
      )}

      {decided ? (
        <Alert color="teal" icon={<IconCircleCheck />}>
          {t('mech.cases.decided', { status: t(`op.takeBack.caseStatusName.${c.status}`) })}{' '}
          {c.status === 'Waived' ? t('mech.cases.waived', { reason: c.waiveReason ?? '' }) : c.approvedAmount != null && t('mech.cases.approved', { amount: formatMoney(c.approvedAmount, c.currency) })}
        </Alert>
      ) : (
        <EstimateForm key={c.estimatedAt ?? 'new'} damageCase={c} onSaved={onSaved} />
      )}
    </Stack>
  )
}
