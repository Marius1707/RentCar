import { Divider, Group, Stack, Text } from '@mantine/core'
import { useTranslation } from 'react-i18next'
import type { PriceQuoteDto } from '../api/types'
import { formatMoney } from '../lib/format'

function Row({ label, value, strong, dimmed, testId }: { label: string; value: string; strong?: boolean; dimmed?: boolean; testId?: string }) {
  return (
    <Group justify="space-between" wrap="nowrap" gap="md">
      <Text size="sm" c={dimmed ? 'dimmed' : undefined} fw={strong ? 700 : undefined}>
        {label}
      </Text>
      <Text size={strong ? 'lg' : 'sm'} fw={strong ? 700 : 500} c={dimmed ? 'dimmed' : undefined} data-testid={testId} style={{ whiteSpace: 'nowrap' }}>
        {value}
      </Text>
    </Group>
  )
}

/** The detailed offer from POST /api/pricing/quote: every line (base, discounts, season, extras, promo), totals and deposit. */
export function PriceBreakdown({ quote }: { quote: PriceQuoteDto }) {
  const { t } = useTranslation()
  const lines = quote.breakdown.filter((l) => l.kind !== 'Deposit')
  const duration = quote.chargedHours ? t('quote.hours', { count: quote.chargedHours }) : t('quote.days', { count: quote.chargedDays })

  return (
    <Stack gap={6}>
      <Text size="xs" c="dimmed">
        {t('quote.strategy')}: {quote.strategy} · {duration}
      </Text>
      {lines.map((line, index) => (
        <Row
          key={`${line.kind}-${index}`}
          label={line.extra ? t(`extra.${line.extra}`) : line.description}
          value={formatMoney(line.amount, quote.currency)}
          dimmed={line.amount < 0}
        />
      ))}
      <Divider my={4} />
      <Row label={t('quote.rental')} value={formatMoney(quote.rentalPrice, quote.currency)} />
      {quote.extrasTotal !== 0 && <Row label={t('quote.extras')} value={formatMoney(quote.extrasTotal, quote.currency)} />}
      {quote.promoDiscount !== 0 && <Row label={t('quote.promo')} value={formatMoney(-Math.abs(quote.promoDiscount), quote.currency)} />}
      <Row label={t('quote.total')} value={formatMoney(quote.total, quote.currency)} strong testId="quote-total" />
      <Row label={t('quote.deposit')} value={formatMoney(quote.deposit, quote.currency)} dimmed />
      {quote.youngDriverFeeApplied && (
        <Text size="xs" c="orange">
          {t('vehicle.youngDriver')}
        </Text>
      )}
    </Stack>
  )
}
