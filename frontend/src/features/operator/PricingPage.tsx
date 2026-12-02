import { useEffect, useState } from 'react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { useTranslation } from 'react-i18next'
import { ActionIcon, Alert, Button, Card, Group, NumberInput, SimpleGrid, Skeleton, Stack, Tabs, Title } from '@mantine/core'
import { IconPlus, IconTrash } from '@tabler/icons-react'
import { useApi } from '../../api/ApiProvider'
import { unwrap } from '../../api/http'
import type { components } from '../../api/schema'
import { VEHICLE_CLASSES, type ExtraType } from '../../api/types'
import { ErrorAlert, notifySuccess } from '../../components/feedback'
import { formatDate, formatMoney } from '../../lib/format'
import { useOperatorPartner } from './common'
import { CrudSection, type Field } from './CrudSection'

type S = components['schemas']
const EXTRA_TYPES: ExtraType[] = ['ChildSeat', 'Gps', 'AdditionalDriver', 'FullInsurance', 'UnlimitedKm', 'OneWayDropOff', 'AddressDelivery', 'WinterEquipment', 'RoofRack', 'WifiHotspot', 'CrossBorderPermit']

/** A settings form over an object (policies, rate card): loads, edits a copy, saves the whole object. */
function useSettings<T>(queryKey: readonly unknown[], load: () => Promise<T>, saveFn: (value: T) => Promise<T>) {
  const { t } = useTranslation()
  const queryClient = useQueryClient()
  const query = useQuery({ queryKey, queryFn: load })
  const [draft, setDraft] = useState<T | null>(null)
  useEffect(() => {
    if (query.data) setDraft(query.data)
  }, [query.data])
  const save = useMutation({
    mutationFn: () => saveFn(draft!),
    onSuccess: (saved) => {
      queryClient.setQueryData(queryKey, saved)
      notifySuccess(t('op.common.saved'))
    },
  })
  return { query, draft, setDraft, save }
}

function Num({ label, value, onChange, max, step }: { label: string; value: number; onChange(v: number): void; max?: number; step?: number }) {
  return <NumberInput label={label} value={value} onChange={(v) => onChange(Number(v) || 0)} min={0} max={max} step={step} decimalScale={2} />
}

function PolicyTab({ partnerId }: { partnerId: string }) {
  const { t } = useTranslation()
  const api = useApi()
  const path = { params: { path: { partnerId } } }
  const { query, draft, setDraft, save } = useSettings<S['PricingPolicyDto']>(
    ['op', 'pricing', partnerId, 'policy'],
    () => unwrap(api.client.GET('/api/pricing/partners/{partnerId}/policy', path)),
    (d) => unwrap(api.client.PUT('/api/pricing/partners/{partnerId}/policy', { ...path, body: d })),
  )
  if (query.isError) return <ErrorAlert error={query.error} onRetry={() => query.refetch()} />
  if (!draft) return <Skeleton h={240} />
  const set = (patch: Partial<S['PricingPolicyDto']>) => setDraft({ ...draft, ...patch })

  return (
    <Stack maw={720}>
      {draft.isDefault && <Alert variant="light">{t('op.pricing.defaultPolicy')}</Alert>}
      <Card withBorder radius="md">
        <Title order={5} mb="xs">
          {t('op.pricing.durationTiers')}
        </Title>
        <Stack gap="xs">
          {draft.durationTiers.map((tier, i) => (
            <Group key={i} align="flex-end">
              <NumberInput label={t('op.pricing.fromDays')} value={tier.minDays} min={1} onChange={(v) => set({ durationTiers: draft.durationTiers.map((x, j) => (j === i ? { ...x, minDays: Number(v) || 1 } : x)) })} w={140} />
              <NumberInput label={`-${t('op.pricing.percent')}`} value={tier.percent} min={0} max={90} onChange={(v) => set({ durationTiers: draft.durationTiers.map((x, j) => (j === i ? { ...x, percent: Number(v) || 0 } : x)) })} w={120} />
              <ActionIcon variant="subtle" color="red" mb={4} onClick={() => set({ durationTiers: draft.durationTiers.filter((_, j) => j !== i) })} aria-label={t('op.common.delete')}>
                <IconTrash size={16} />
              </ActionIcon>
            </Group>
          ))}
          <Group>
            <Button size="xs" variant="light" leftSection={<IconPlus size={14} />} onClick={() => set({ durationTiers: [...draft.durationTiers, { minDays: 30, percent: 35 }] })}>
              {t('op.pricing.addTier')}
            </Button>
          </Group>
        </Stack>
      </Card>
      <SimpleGrid cols={{ base: 1, sm: 3 }}>
        <Num label={t('op.pricing.weekend')} value={draft.weekendSurchargePercent} onChange={(v) => set({ weekendSurchargePercent: v })} max={100} />
        <Num label={t('op.pricing.corporate')} value={draft.corporateDiscountPercent} onChange={(v) => set({ corporateDiscountPercent: v })} max={90} />
        <Num label={t('op.pricing.youngDriverAge')} value={draft.youngDriverMaxAge} onChange={(v) => set({ youngDriverMaxAge: v })} max={40} />
        <Num label={t('op.pricing.bronze')} value={draft.bronzeDiscountPercent} onChange={(v) => set({ bronzeDiscountPercent: v })} max={90} />
        <Num label={t('op.pricing.silver')} value={draft.silverDiscountPercent} onChange={(v) => set({ silverDiscountPercent: v })} max={90} />
        <Num label={t('op.pricing.gold')} value={draft.goldDiscountPercent} onChange={(v) => set({ goldDiscountPercent: v })} max={90} />
      </SimpleGrid>
      {save.isError && <ErrorAlert error={save.error} />}
      <Group>
        <Button onClick={() => save.mutate()} loading={save.isPending}>
          {t('op.common.save')}
        </Button>
      </Group>
    </Stack>
  )
}

function BookingPolicyTab({ partnerId }: { partnerId: string }) {
  const { t } = useTranslation()
  const api = useApi()
  const path = { params: { path: { partnerId } } }
  const { query, draft, setDraft, save } = useSettings<S['BookingPolicyDto']>(
    ['op', 'booking-policy', partnerId],
    () => unwrap(api.client.GET('/api/booking/operator/partners/{partnerId}/policy', path)),
    (d) => unwrap(api.client.PUT('/api/booking/operator/partners/{partnerId}/policy', { ...path, body: d.settings })),
  )
  if (query.isError) return <ErrorAlert error={query.error} onRetry={() => query.refetch()} />
  if (!draft) return <Skeleton h={240} />
  const s = draft.settings
  const set = (patch: Partial<S['BookingPolicyRequest']>) => setDraft({ ...draft, settings: { ...s, ...patch } })

  return (
    <Stack maw={820}>
      {draft.isDefault && <Alert variant="light">{t('op.pricing.defaultPolicy')}</Alert>}
      <SimpleGrid cols={{ base: 1, sm: 3 }}>
        <Num label={t('op.pricing.holdMinutes')} value={s.holdMinutes} onChange={(v) => set({ holdMinutes: v })} />
        <Num label={t('op.pricing.bufferMinutes')} value={s.bufferMinutes} onChange={(v) => set({ bufferMinutes: v })} />
        <Num label={t('op.pricing.noShowTolerance')} value={s.noShowToleranceMinutes} onChange={(v) => set({ noShowToleranceMinutes: v })} />
        <Num label={t('op.pricing.noShowPenalty')} value={s.noShowPenaltyPercent} onChange={(v) => set({ noShowPenaltyPercent: v })} max={100} />
        <Num label={t('op.pricing.minDriverAge')} value={s.minDriverAge} onChange={(v) => set({ minDriverAge: v })} />
        <Num label={t('op.pricing.minLicenseYears')} value={s.minLicenseYears} onChange={(v) => set({ minLicenseYears: v })} />
        <Num label={t('op.pricing.premiumMinAge')} value={s.premiumMinDriverAge} onChange={(v) => set({ premiumMinDriverAge: v })} />
        <Num label={t('op.pricing.premiumMinLicense')} value={s.premiumMinLicenseYears} onChange={(v) => set({ premiumMinLicenseYears: v })} />
        <Num label={t('op.pricing.includedKm')} value={s.includedKmPerDay} onChange={(v) => set({ includedKmPerDay: v })} />
        <Num label={t('op.pricing.extraKmFee')} value={s.extraKmFee} onChange={(v) => set({ extraKmFee: v })} />
        <Num label={t('op.pricing.fuelFee')} value={s.fuelFeePerPercent} onChange={(v) => set({ fuelFeePerPercent: v })} />
        <Num label={t('op.pricing.lateGrace')} value={s.lateReturnGraceMinutes} onChange={(v) => set({ lateReturnGraceMinutes: v })} />
        <Num label={t('op.pricing.lateFee')} value={s.lateFeePerHour} onChange={(v) => set({ lateFeePerHour: v })} />
        <Num label={t('op.pricing.cleaningFee')} value={s.cleaningFee} onChange={(v) => set({ cleaningFee: v })} />
      </SimpleGrid>
      <Card withBorder radius="md">
        <Title order={5} mb="xs">
          {t('op.pricing.cancellationTiers')}
        </Title>
        <Stack gap="xs">
          {s.cancellationTiers.map((tier, i) => (
            <Group key={i} align="flex-end">
              <NumberInput label={t('op.pricing.minHours')} value={tier.minHoursBeforePickup} min={0} onChange={(v) => set({ cancellationTiers: s.cancellationTiers.map((x, j) => (j === i ? { ...x, minHoursBeforePickup: Number(v) || 0 } : x)) })} w={200} />
              <NumberInput label={t('op.pricing.percent')} value={tier.penaltyPercent} min={0} max={100} onChange={(v) => set({ cancellationTiers: s.cancellationTiers.map((x, j) => (j === i ? { ...x, penaltyPercent: Number(v) || 0 } : x)) })} w={120} />
              <ActionIcon variant="subtle" color="red" mb={4} onClick={() => set({ cancellationTiers: s.cancellationTiers.filter((_, j) => j !== i) })} aria-label={t('op.common.delete')}>
                <IconTrash size={16} />
              </ActionIcon>
            </Group>
          ))}
          <Group>
            <Button size="xs" variant="light" leftSection={<IconPlus size={14} />} onClick={() => set({ cancellationTiers: [...s.cancellationTiers, { minHoursBeforePickup: 72, penaltyPercent: 0 }] })}>
              {t('op.pricing.addTier')}
            </Button>
          </Group>
        </Stack>
      </Card>
      {save.isError && <ErrorAlert error={save.error} />}
      <Group>
        <Button onClick={() => save.mutate()} loading={save.isPending}>
          {t('op.common.save')}
        </Button>
      </Group>
    </Stack>
  )
}

/** Damage rate card: base cost per damage type, factor per component and per severity (the Visitor's suggested cost). */
function DamageRatesTab({ partnerId }: { partnerId: string }) {
  const { t } = useTranslation()
  const api = useApi()
  const path = { params: { path: { partnerId } } }
  const { query, draft, setDraft, save } = useSettings<S['DamageRateCardDto']>(
    ['op', 'damage-rates', partnerId],
    () => unwrap(api.client.GET('/api/inspections/partners/{partnerId}/damage-rates', path)),
    (d) => unwrap(api.client.PUT('/api/inspections/partners/{partnerId}/damage-rates', { ...path, body: { currency: d.currency, baseCosts: d.baseCosts, componentFactors: d.componentFactors, severityFactors: d.severityFactors } })),
  )
  if (query.isError) return <ErrorAlert error={query.error} onRetry={() => query.refetch()} />
  if (!draft) return <Skeleton h={240} />
  const base = draft.baseCosts as Record<string, number>
  const factors = draft.componentFactors as Record<string, number>

  return (
    <Stack>
      {draft.isDefault && <Alert variant="light">{t('op.pricing.defaultPolicy')}</Alert>}
      <Card withBorder radius="md">
        <Title order={5} mb="xs">
          {t('op.pricing.baseCosts')} ({draft.currency})
        </Title>
        <SimpleGrid cols={{ base: 2, sm: 4 }}>
          {Object.entries(base).map(([k, v]) => (
            <Num key={k} label={t(`damageType.${k}`, { defaultValue: k })} value={v} onChange={(n) => setDraft({ ...draft, baseCosts: { ...base, [k]: n } })} />
          ))}
        </SimpleGrid>
      </Card>
      <Card withBorder radius="md">
        <Title order={5} mb="xs">
          {t('op.pricing.severityFactors')}
        </Title>
        <SimpleGrid cols={{ base: 3, sm: 5 }}>
          {draft.severityFactors.map((v, i) => (
            <Num key={i} label={String(i + 1)} value={v} step={0.1} onChange={(n) => setDraft({ ...draft, severityFactors: draft.severityFactors.map((x, j) => (j === i ? n : x)) })} />
          ))}
        </SimpleGrid>
      </Card>
      <Card withBorder radius="md">
        <Title order={5} mb="xs">
          {t('op.pricing.componentFactors')}
        </Title>
        <SimpleGrid cols={{ base: 2, sm: 4, md: 6 }}>
          {Object.entries(factors).map(([k, v]) => (
            <Num key={k} label={t(`component.${k}`, { defaultValue: k })} value={v} step={0.1} onChange={(n) => setDraft({ ...draft, componentFactors: { ...factors, [k]: n } })} />
          ))}
        </SimpleGrid>
      </Card>
      {save.isError && <ErrorAlert error={save.error} />}
      <Group>
        <Button onClick={() => save.mutate()} loading={save.isPending}>
          {t('op.common.save')}
        </Button>
      </Group>
    </Stack>
  )
}

export function PricingPage() {
  const { t } = useTranslation()
  const api = useApi()
  const partnerId = useOperatorPartner()
  if (!partnerId) return <Alert color="orange">{t('op.common.noPartner')}</Alert>
  const path = { params: { path: { partnerId } } }
  const classes = VEHICLE_CLASSES.map((c) => ({ value: c, label: t(`vehicleClass.${c}`) }))
  const money = (v: unknown) => formatMoney(Number(v))
  const date = (v: unknown) => formatDate(v as string)

  const tariffFields: Field<S['TariffRequest']>[] = [
    { name: 'vehicleClass', label: t('op.pricing.class'), kind: 'select', options: classes },
    { name: 'vehicleId', label: t('op.pricing.vehicleSpecific'), kind: 'text', optional: true },
    { name: 'hourlyRate', label: t('op.pricing.hourly'), kind: 'number', render: money },
    { name: 'dailyRate', label: t('op.pricing.daily'), kind: 'number', render: money },
    { name: 'depositAmount', label: t('op.pricing.deposit'), kind: 'number', render: money },
    { name: 'isActive', label: t('op.common.active'), kind: 'bool' },
  ]
  const seasonFields: Field<S['SeasonRequest']>[] = [
    { name: 'name', label: t('op.pricing.seasonName'), kind: 'text' },
    { name: 'startDate', label: t('op.pricing.start'), kind: 'date', render: date },
    { name: 'endDate', label: t('op.pricing.end'), kind: 'date', render: date },
    { name: 'percent', label: '%', kind: 'number', min: -90, render: (v) => `${Number(v) > 0 ? '+' : ''}${v}%` },
  ]
  const promoFields: Field<S['PromoCodeRequest']>[] = [
    { name: 'code', label: t('op.pricing.code'), kind: 'text' },
    { name: 'discountType', label: t('op.pricing.discountType'), kind: 'select', options: [{ value: 'Percent', label: t('op.pricing.percentType') }, { value: 'FixedAmount', label: t('op.pricing.fixedType') }] },
    { name: 'value', label: t('op.pricing.value'), kind: 'number' },
    { name: 'validFrom', label: t('op.pricing.validFrom'), kind: 'date', render: date },
    { name: 'validTo', label: t('op.pricing.validTo'), kind: 'date', render: date },
    { name: 'maxUses', label: t('op.pricing.maxUses'), kind: 'number', optional: true },
    { name: 'isActive', label: t('op.common.active'), kind: 'bool' },
  ]
  const extraFields: Field<S['ExtraOptionRequest']>[] = [
    { name: 'type', label: t('op.pricing.extraType'), kind: 'select', options: EXTRA_TYPES.map((e) => ({ value: e, label: t(`extra.${e}`) })) },
    { name: 'name', label: t('op.pricing.name'), kind: 'text' },
    { name: 'priceType', label: t('op.pricing.priceType'), kind: 'select', options: [{ value: 'PerDay', label: t('op.pricing.perDay') }, { value: 'PerRental', label: t('op.pricing.perRental') }] },
    { name: 'price', label: t('op.pricing.price'), kind: 'number', render: money },
    { name: 'isActive', label: t('op.common.active'), kind: 'bool' },
  ]
  const today = new Date().toISOString().slice(0, 10)

  return (
    <Stack>
      <Title order={2}>{t('op.pricing.title')}</Title>
      <Tabs defaultValue="tariffs" keepMounted={false}>
        <Tabs.List mb="md">
          <Tabs.Tab value="tariffs">{t('op.pricing.tariffs')}</Tabs.Tab>
          <Tabs.Tab value="policy">{t('op.pricing.policy')}</Tabs.Tab>
          <Tabs.Tab value="seasons">{t('op.pricing.seasons')}</Tabs.Tab>
          <Tabs.Tab value="promo">{t('op.pricing.promo')}</Tabs.Tab>
          <Tabs.Tab value="extras">{t('op.pricing.extras')}</Tabs.Tab>
          <Tabs.Tab value="damage">{t('op.pricing.damageRates')}</Tabs.Tab>
          <Tabs.Tab value="booking">{t('op.pricing.bookingPolicy')}</Tabs.Tab>
        </Tabs.List>
        <Tabs.Panel value="tariffs">
          <CrudSection<S['TariffDto'], S['TariffRequest']>
            queryKey={['op', 'pricing', partnerId, 'tariffs']}
            list={async () => [...(await unwrap(api.client.GET('/api/pricing/partners/{partnerId}/tariffs', path)))]}
            create={(body) => unwrap(api.client.POST('/api/pricing/partners/{partnerId}/tariffs', { ...path, body: { ...body, vehicleId: body.vehicleId || null } }))}
            update={(id, body) => unwrap(api.client.PUT('/api/pricing/partners/{partnerId}/tariffs/{tariffId}', { params: { path: { partnerId, tariffId: id } }, body: { ...body, vehicleId: body.vehicleId || null } }))}
            remove={(id) => unwrap(api.client.DELETE('/api/pricing/partners/{partnerId}/tariffs/{tariffId}', { params: { path: { partnerId, tariffId: id } } }))}
            fields={tariffFields}
            empty={{ vehicleClass: 'Compact', vehicleId: null, hourlyRate: 60, dailyRate: 500, depositAmount: 3000, isActive: true }}
            toBody={(x) => ({ vehicleClass: x.vehicleClass, vehicleId: x.vehicleId, hourlyRate: x.hourlyRate, dailyRate: x.dailyRate, depositAmount: x.depositAmount, isActive: x.isActive })}
            addLabel={t('op.common.add')}
          />
        </Tabs.Panel>
        <Tabs.Panel value="policy">
          <PolicyTab partnerId={partnerId} />
        </Tabs.Panel>
        <Tabs.Panel value="seasons">
          <CrudSection<S['SeasonDto'], S['SeasonRequest']>
            queryKey={['op', 'pricing', partnerId, 'seasons']}
            list={async () => [...(await unwrap(api.client.GET('/api/pricing/partners/{partnerId}/seasons', path)))]}
            create={(body) => unwrap(api.client.POST('/api/pricing/partners/{partnerId}/seasons', { ...path, body }))}
            update={(id, body) => unwrap(api.client.PUT('/api/pricing/partners/{partnerId}/seasons/{seasonId}', { params: { path: { partnerId, seasonId: id } }, body }))}
            remove={(id) => unwrap(api.client.DELETE('/api/pricing/partners/{partnerId}/seasons/{seasonId}', { params: { path: { partnerId, seasonId: id } } }))}
            fields={seasonFields}
            empty={{ name: '', startDate: today, endDate: today, percent: 10 }}
            toBody={(x) => ({ name: x.name, startDate: x.startDate, endDate: x.endDate, percent: x.percent })}
            addLabel={t('op.common.add')}
          />
        </Tabs.Panel>
        <Tabs.Panel value="promo">
          <CrudSection<S['PromoCodeDto'], S['PromoCodeRequest']>
            queryKey={['op', 'pricing', partnerId, 'promo']}
            list={async () => [...(await unwrap(api.client.GET('/api/pricing/partners/{partnerId}/promo-codes', path)))]}
            create={(body) => unwrap(api.client.POST('/api/pricing/partners/{partnerId}/promo-codes', { ...path, body }))}
            update={(id, body) => unwrap(api.client.PUT('/api/pricing/partners/{partnerId}/promo-codes/{promoCodeId}', { params: { path: { partnerId, promoCodeId: id } }, body }))}
            remove={(id) => unwrap(api.client.DELETE('/api/pricing/partners/{partnerId}/promo-codes/{promoCodeId}', { params: { path: { partnerId, promoCodeId: id } } }))}
            fields={promoFields}
            empty={{ code: '', discountType: 'Percent', value: 10, validFrom: today, validTo: today, maxUses: null, isActive: true }}
            toBody={(x) => ({ code: x.code, discountType: x.discountType, value: x.value, validFrom: x.validFrom, validTo: x.validTo, maxUses: x.maxUses, isActive: x.isActive })}
            addLabel={t('op.common.add')}
          />
        </Tabs.Panel>
        <Tabs.Panel value="extras">
          <CrudSection<S['ExtraOptionDto'], S['ExtraOptionRequest']>
            queryKey={['op', 'pricing', partnerId, 'extras']}
            list={async () => [...(await unwrap(api.client.GET('/api/pricing/partners/{partnerId}/extras', path)))]}
            create={(body) => unwrap(api.client.POST('/api/pricing/partners/{partnerId}/extras', { ...path, body }))}
            update={(id, body) => unwrap(api.client.PUT('/api/pricing/partners/{partnerId}/extras/{extraId}', { params: { path: { partnerId, extraId: id } }, body }))}
            remove={(id) => unwrap(api.client.DELETE('/api/pricing/partners/{partnerId}/extras/{extraId}', { params: { path: { partnerId, extraId: id } } }))}
            fields={extraFields}
            empty={{ type: 'Gps', name: '', priceType: 'PerDay', price: 50, isActive: true }}
            toBody={(x) => ({ type: x.type, name: x.name, priceType: x.priceType, price: x.price, isActive: x.isActive })}
            addLabel={t('op.common.add')}
          />
        </Tabs.Panel>
        <Tabs.Panel value="damage">
          <DamageRatesTab partnerId={partnerId} />
        </Tabs.Panel>
        <Tabs.Panel value="booking">
          <BookingPolicyTab partnerId={partnerId} />
        </Tabs.Panel>
      </Tabs>
    </Stack>
  )
}
