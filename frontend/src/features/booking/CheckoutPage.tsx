import { useCallback, useState } from 'react'
import { Controller, useForm } from 'react-hook-form'
import { zodResolver } from '@hookform/resolvers/zod'
import { z } from 'zod'
import { useMutation, useQueryClient } from '@tanstack/react-query'
import { useTranslation } from 'react-i18next'
import { Link, Navigate, useNavigate, useParams } from 'react-router'
import { Alert, Button, Card, Code, Container, Divider, Grid, Group, InputBase, Radio, SimpleGrid, Stack, Table, Text, TextInput, Title } from '@mantine/core'
import { IconAlertCircle, IconCreditCard, IconFlask } from '@tabler/icons-react'
import { useApi } from '../../api/ApiProvider'
import { unwrap } from '../../api/http'
import type { PaymentMethod } from '../../api/types'
import { ErrorAlert, PageLoader, notifySuccess } from '../../components/feedback'
import { HoldCountdown } from '../../components/HoldCountdown'
import { VehicleImage } from '../../components/VehicleImage'
import { formatDateTime, formatMoney } from '../../lib/format'
import { useVehicle } from '../search/useCatalog'
import { bookingKeys, isValidCardNumber, useMyBooking } from './useBookings'

const TEST_CARDS = [
  { number: '4242 4242 4242 4242', key: 'testOk' },
  { number: '5555 5555 5555 4444', key: 'testOk' },
  { number: '4000 0000 0000 0002', key: 'testDeclined' },
  { number: '4000 0000 0000 9995', key: 'testFunds' },
  { number: '4000 0000 0000 0069', key: 'testExpired' },
] as const

export function CheckoutPage() {
  const { t } = useTranslation()
  const { id } = useParams()
  const api = useApi()
  const navigate = useNavigate()
  const queryClient = useQueryClient()
  const booking = useMyBooking(id)
  const vehicle = useVehicle(booking.data?.vehicleId)
  const [method, setMethod] = useState<PaymentMethod>('Card')
  const [expired, setExpired] = useState(false)
  const [error, setError] = useState<unknown>(null)

  const schema = z.object({
    number: z.string().refine((v) => isValidCardNumber(v.replace(/\D/g, '')), t('checkout.invalidCard')),
    expiry: z.string().regex(/^(0[1-9]|1[0-2])\/\d{2}$/, t('validation.required')),
    cvc: z.string().regex(/^\d{3,4}$/, t('validation.required')),
    holder: z.string().trim().min(2, t('validation.required')),
  })
  const form = useForm<z.infer<typeof schema>>({ resolver: zodResolver(schema), defaultValues: { number: '', expiry: '', cvc: '', holder: '' } })

  const pay = useMutation({
    mutationFn: (cardToken: string | null) =>
      unwrap(api.client.POST('/api/booking/my-bookings/{bookingId}/pay', { params: { path: { bookingId: id! } }, body: { method, cardToken } })),
    onSuccess: (paid) => {
      queryClient.setQueryData(bookingKeys.detail(paid.id), paid)
      void queryClient.invalidateQueries({ queryKey: bookingKeys.all })
      notifySuccess(t('checkout.paid'))
      navigate(`/bookings/${paid.id}`, { replace: true })
    },
    onError: setError,
  })

  const onExpired = useCallback(() => {
    setExpired(true)
    void queryClient.invalidateQueries({ queryKey: bookingKeys.detail(id ?? '') })
  }, [queryClient, id])

  if (booking.isPending) return <PageLoader />
  if (booking.isError) return <Container py="xl"><ErrorAlert error={booking.error} onRetry={() => booking.refetch()} /></Container>

  const b = booking.data
  if (b.status !== 'Held' && !expired) return <Navigate to={`/bookings/${b.id}`} replace />

  const submit = () => {
    setError(null)
    if (method === 'Card') void form.handleSubmit((values) => pay.mutate(values.number.replace(/\D/g, '')))()
    else pay.mutate(null)
  }

  const name = vehicle.data ? `${vehicle.data.make} ${vehicle.data.model}` : '…'

  return (
    <Container size="lg" py="lg">
      <Title order={2} mb="md">
        {t('checkout.title')}
      </Title>
      <Grid gap="xl">
        <Grid.Col span={{ base: 12, md: 7 }} order={{ base: 2, md: 1 }}>
          <Card withBorder radius="md" padding="lg">
            {expired || b.status === 'Expired' ? (
              <Stack>
                <Alert color="red" icon={<IconAlertCircle size={18} />}>
                  {t('checkout.holdExpired')}
                </Alert>
                <Button component={Link} to="/">
                  {t('checkout.searchAgain')}
                </Button>
              </Stack>
            ) : (
              <Stack>
                {b.holdExpiresAt && <HoldCountdown key={b.holdExpiresAt} until={b.holdExpiresAt} onExpired={onExpired} />}
                <Divider />
                <Radio.Group label={t('checkout.method')} value={method} onChange={(v) => setMethod(v as PaymentMethod)}>
                  <Stack gap="xs" mt="xs">
                    <Radio value="Card" label={t('checkout.card')} />
                    <Radio value="Cash" label={t('checkout.cash')} />
                    <Radio value="BankTransfer" label={t('checkout.bankTransfer')} />
                  </Stack>
                </Radio.Group>

                {method === 'Card' && (
                  <Stack gap="sm">
                    <Controller
                      control={form.control}
                      name="number"
                      render={({ field, fieldState }) => (
                        <InputBase
                          label={t('checkout.cardNumber')}
                          leftSection={<IconCreditCard size={16} />}
                          inputMode="numeric"
                          autoComplete="cc-number"
                          placeholder="4242 4242 4242 4242"
                          value={field.value}
                          onChange={(e) => field.onChange(e.currentTarget.value.replace(/\D/g, '').slice(0, 16).replace(/(\d{4})(?=\d)/g, '$1 '))}
                          onBlur={field.onBlur}
                          error={fieldState.error?.message}
                        />
                      )}
                    />
                    <SimpleGrid cols={{ base: 1, xs: 3 }}>
                      <Controller
                        control={form.control}
                        name="expiry"
                        render={({ field, fieldState }) => (
                          <TextInput
                            label={t('checkout.cardExpiry')}
                            placeholder="12/29"
                            autoComplete="cc-exp"
                            inputMode="numeric"
                            value={field.value}
                            onChange={(e) => {
                              const digits = e.currentTarget.value.replace(/\D/g, '').slice(0, 4)
                              field.onChange(digits.length > 2 ? `${digits.slice(0, 2)}/${digits.slice(2)}` : digits)
                            }}
                            error={fieldState.error?.message}
                          />
                        )}
                      />
                      <TextInput label={t('checkout.cardCvc')} placeholder="123" autoComplete="cc-csc" inputMode="numeric" maxLength={4} {...form.register('cvc')} error={form.formState.errors.cvc?.message} />
                      <TextInput label={t('checkout.cardHolder')} autoComplete="cc-name" {...form.register('holder')} error={form.formState.errors.holder?.message} />
                    </SimpleGrid>
                    <Alert variant="light" color="grape" icon={<IconFlask size={18} />} title={t('checkout.testCardsTitle')}>
                      <Text size="xs" mb={6}>
                        {t('checkout.testCardsText')}
                      </Text>
                      <Table withRowBorders={false} verticalSpacing={2} fz="xs">
                        <Table.Tbody>
                          {TEST_CARDS.map((card) => (
                            <Table.Tr key={card.number}>
                              <Table.Td>
                                <Code
                                  style={{ cursor: 'pointer' }}
                                  onClick={() => form.setValue('number', card.number, { shouldValidate: true })}
                                  title={card.number}
                                >
                                  {card.number}
                                </Code>
                              </Table.Td>
                              <Table.Td>{t(`checkout.${card.key}`)}</Table.Td>
                            </Table.Tr>
                          ))}
                        </Table.Tbody>
                      </Table>
                    </Alert>
                  </Stack>
                )}
                {method === 'Cash' && <Alert variant="light">{t('checkout.cashNote')}</Alert>}
                {method === 'BankTransfer' && <Alert variant="light">{t('checkout.transferNote')}</Alert>}

                {error != null && <ErrorAlert error={error} />}
                <Button size="md" onClick={submit} loading={pay.isPending}>
                  {t('checkout.pay', { amount: formatMoney(b.totalPrice, b.currency) })}
                </Button>
              </Stack>
            )}
          </Card>
        </Grid.Col>

        <Grid.Col span={{ base: 12, md: 5 }} order={{ base: 1, md: 2 }}>
          <Card withBorder radius="md" padding="lg">
            <Stack gap="sm">
              <Title order={4}>{t('checkout.summary')}</Title>
              <VehicleImage photos={vehicle.data?.photos} vehicleClass={b.vehicleClass} color={vehicle.data?.color} alt={name} height={120} />
              <Text fw={700}>{name}</Text>
              <Group justify="space-between">
                <Text size="sm" c="dimmed">
                  {t('bookings.pickup')}
                </Text>
                <Text size="sm">{formatDateTime(b.pickupAt)}</Text>
              </Group>
              <Group justify="space-between">
                <Text size="sm" c="dimmed">
                  {t('bookings.return')}
                </Text>
                <Text size="sm">{formatDateTime(b.returnAt)}</Text>
              </Group>
              <Divider />
              {b.priceLines
                .filter((l) => l.kind !== 'Deposit')
                .map((line, i) => (
                  <Group key={i} justify="space-between" wrap="nowrap">
                    <Text size="sm">{line.description}</Text>
                    <Text size="sm">{formatMoney(line.amount, b.currency)}</Text>
                  </Group>
                ))}
              <Group justify="space-between">
                <Text fw={700}>{t('quote.total')}</Text>
                <Text fw={700} size="lg">
                  {formatMoney(b.totalPrice, b.currency)}
                </Text>
              </Group>
              <Group justify="space-between">
                <Text size="sm" c="dimmed">
                  {t('quote.deposit')}
                </Text>
                <Text size="sm" c="dimmed">
                  {formatMoney(b.depositAmount, b.currency)}
                </Text>
              </Group>
            </Stack>
          </Card>
        </Grid.Col>
      </Grid>
    </Container>
  )
}
