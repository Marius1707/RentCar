import { useState } from 'react'
import { useQuery } from '@tanstack/react-query'
import { useDebouncedValue } from '@mantine/hooks'
import { useTranslation } from 'react-i18next'
import { Alert, Button, Checkbox, Divider, Group, NumberInput, Paper, Select, SimpleGrid, Skeleton, Stack, Text, TextInput, Title } from '@mantine/core'
import { DateTimePicker } from '@mantine/dates'
import { IconDiscount, IconInfoCircle } from '@tabler/icons-react'
import dayjs from 'dayjs'
import { useApi } from '../../api/ApiProvider'
import { unwrap } from '../../api/http'
import type { ExtraType, PriceQuoteRequest, PublicExtraDto, PublicLocationDto, PublicVehicleDto, UserDto } from '../../api/types'
import { ErrorAlert } from '../../components/feedback'
import { PriceBreakdown } from '../../components/PriceBreakdown'
import { formatMoney, localToUtcIso } from '../../lib/format'

export interface BookingDraft {
  pickupAt: string
  returnAt: string
  returnLocationId: string | null
  extras: { type: ExtraType; quantity: number }[]
  promoCode: string | null
}

/** Extras that make sense more than once (the rest are on / off). */
const COUNTABLE: ExtraType[] = ['ChildSeat', 'AdditionalDriver']

/**
 * The booking form of the vehicle page: interval, return location, extras, promo code and the live offer
 * (POST /api/pricing/quote on every change, debounced). Calls onBook with the request when the client confirms.
 */
export function BookingConfigurator({
  vehicle,
  extras,
  locations,
  initialFrom,
  initialTo,
  user,
  canBook,
  bookLabel,
  booking,
  onBook,
}: {
  vehicle: PublicVehicleDto
  extras: PublicExtraDto[]
  locations: PublicLocationDto[]
  initialFrom: string | null
  initialTo: string | null
  user: UserDto | null
  canBook: boolean
  bookLabel: string
  booking?: boolean
  onBook(draft: BookingDraft): void
}) {
  const { t } = useTranslation()
  const api = useApi()
  const [from, setFrom] = useState<string | null>(initialFrom)
  const [to, setTo] = useState<string | null>(initialTo)
  const [returnLocationId, setReturnLocationId] = useState<string>(vehicle.locationId)
  const [selected, setSelected] = useState<Partial<Record<ExtraType, number>>>({})
  const [promoInput, setPromoInput] = useState('')
  const [promoCode, setPromoCode] = useState<string | null>(null)

  const pickupAt = localToUtcIso(from)
  const returnAt = localToUtcIso(to)
  const intervalError = from && to && !dayjs(to).isAfter(dayjs(from)) ? t('validation.returnAfterPickup') : from && dayjs(from).isBefore(dayjs()) ? t('validation.pickupInFuture') : null
  const oneWay = returnLocationId !== vehicle.locationId
  const chosenExtras = Object.entries(selected)
    .filter(([, quantity]) => (quantity ?? 0) > 0)
    .map(([type, quantity]) => ({ type: type as ExtraType, quantity: quantity! }))

  const profile = user?.clientProfile
  const request: PriceQuoteRequest | null =
    pickupAt && returnAt && !intervalError
      ? {
          partnerId: vehicle.partnerId,
          vehicleId: vehicle.id,
          vehicleClass: null,
          pickupAt,
          returnAt,
          extras: oneWay ? [...chosenExtras, { type: 'OneWayDropOff', quantity: 1 }] : chosenExtras,
          promoCode,
          customer: profile ? { dateOfBirth: profile.dateOfBirth, loyaltyTier: profile.loyaltyTier, isCorporate: profile.corporateAccountId != null } : null,
        }
      : null
  const [debounced] = useDebouncedValue(request, 350)

  const quote = useQuery({
    queryKey: ['quote', debounced],
    queryFn: () => unwrap(api.client.POST('/api/pricing/quote', { body: debounced! })),
    enabled: debounced != null,
    placeholderData: (previous) => previous,
    retry: false,
  })

  const partnerLocations = locations.filter((l) => l.partnerId === vehicle.partnerId)
  const toggle = (type: ExtraType, on: boolean) => setSelected((s) => ({ ...s, [type]: on ? 1 : 0 }))

  return (
    <Stack>
      <SimpleGrid cols={{ base: 1, sm: 2 }}>
        <DateTimePicker label={t('search.pickupAt')} value={from} onChange={setFrom} valueFormat="DD.MM.YYYY HH:mm" minDate={dayjs().format('YYYY-MM-DD')} required />
        <DateTimePicker label={t('search.returnAt')} value={to} onChange={setTo} valueFormat="DD.MM.YYYY HH:mm" minDate={from ?? undefined} error={intervalError} required />
      </SimpleGrid>

      <SimpleGrid cols={{ base: 1, sm: 2 }}>
        <TextInput label={t('vehicle.pickupLocation')} value={partnerLocations.find((l) => l.id === vehicle.locationId)?.name ?? '—'} readOnly />
        <Select
          label={t('vehicle.returnLocation')}
          data={partnerLocations.map((l) => ({ value: l.id, label: l.id === vehicle.locationId ? `${l.name} (${t('vehicle.sameLocation').toLowerCase()})` : `${l.name}, ${l.city}` }))}
          value={returnLocationId}
          onChange={(v) => setReturnLocationId(v ?? vehicle.locationId)}
          allowDeselect={false}
        />
      </SimpleGrid>
      {oneWay && (
        <Text size="xs" c="dimmed">
          {t('vehicle.oneWayNote')}
        </Text>
      )}

      <Divider label={t('vehicle.extras')} labelPosition="left" />
      {extras.length === 0 ? (
        <Text size="sm" c="dimmed">
          {t('vehicle.noExtras')}
        </Text>
      ) : (
        <Stack gap="xs">
          {extras.map((extra) => {
            const quantity = selected[extra.type] ?? 0
            const label = (
              <Group gap={6} wrap="nowrap">
                <Text size="sm">{t(`extra.${extra.type}`)}</Text>
                <Text size="xs" c="dimmed">
                  {formatMoney(extra.price)} {extra.priceType === 'PerDay' ? t('vehicle.perDay') : t('vehicle.perRental')}
                </Text>
              </Group>
            )
            return (
              <Group key={extra.type} justify="space-between" wrap="nowrap">
                <Checkbox label={label} checked={quantity > 0} onChange={(e) => toggle(extra.type, e.currentTarget.checked)} aria-label={t(`extra.${extra.type}`)} />
                {COUNTABLE.includes(extra.type) && quantity > 0 && (
                  <NumberInput
                    size="xs"
                    w={80}
                    min={1}
                    max={3}
                    value={quantity}
                    onChange={(v) => setSelected((s) => ({ ...s, [extra.type]: Math.max(1, Number(v) || 1) }))}
                    aria-label={`${t('vehicle.quantity')} ${t(`extra.${extra.type}`)}`}
                  />
                )}
              </Group>
            )
          })}
        </Stack>
      )}

      <Group align="flex-end" gap="xs">
        <TextInput
          label={t('vehicle.promoCode')}
          leftSection={<IconDiscount size={16} />}
          value={promoInput}
          onChange={(e) => setPromoInput(e.currentTarget.value.toUpperCase())}
          style={{ flex: 1 }}
          disabled={promoCode != null}
        />
        {promoCode ? (
          <Button
            variant="default"
            onClick={() => {
              setPromoCode(null)
              setPromoInput('')
            }}
          >
            {t('vehicle.promoRemove')}
          </Button>
        ) : (
          <Button variant="light" onClick={() => setPromoCode(promoInput.trim() || null)} disabled={!promoInput.trim()}>
            {t('vehicle.promoApply')}
          </Button>
        )}
      </Group>

      <Paper withBorder p="md" radius="md" bg="var(--mantine-color-default-hover)" aria-live="polite" aria-busy={quote.isFetching}>
        <Stack gap="xs">
          <Group justify="space-between">
            <Title order={4}>{t('vehicle.offer')}</Title>
            <Text size="xs" c="dimmed">
              {t('vehicle.offerLive')}
            </Text>
          </Group>
          {!request ? (
            <Text size="sm" c="dimmed">
              {t('quote.noOffer')}
            </Text>
          ) : quote.isError ? (
            <ErrorAlert error={quote.error} onRetry={() => quote.refetch()} />
          ) : !quote.data ? (
            <Skeleton h={160} />
          ) : (
            <div style={{ opacity: quote.isFetching ? 0.6 : 1, transition: 'opacity 150ms' }}>
              <PriceBreakdown quote={quote.data} />
            </div>
          )}
        </Stack>
      </Paper>

      {!vehicle.isBookable && (
        <Alert color="orange" icon={<IconInfoCircle size={16} />}>
          {t('vehicle.notBookable')}
        </Alert>
      )}
      <Button
        size="md"
        disabled={!canBook || !request || !quote.data || quote.isError || !vehicle.isBookable}
        loading={booking}
        onClick={() =>
          request &&
          onBook({ pickupAt: request.pickupAt, returnAt: request.returnAt, returnLocationId: oneWay ? returnLocationId : null, extras: chosenExtras, promoCode })
        }
      >
        {bookLabel}
      </Button>
      <Text size="xs" c="dimmed" ta="center">
        {t('vehicle.holdNote')}
      </Text>
    </Stack>
  )
}
