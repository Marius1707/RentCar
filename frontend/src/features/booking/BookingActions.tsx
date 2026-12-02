import { useState } from 'react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { useTranslation } from 'react-i18next'
import { useNavigate } from 'react-router'
import { Alert, Button, Group, List, Modal, Skeleton, Stack, Text, Textarea } from '@mantine/core'
import { DateTimePicker } from '@mantine/dates'
import dayjs from 'dayjs'
import { useApi } from '../../api/ApiProvider'
import { isApiError } from '../../api/errors'
import { unwrap } from '../../api/http'
import type { BookingDto } from '../../api/types'
import { ErrorAlert, notifySuccess } from '../../components/feedback'
import { formatMoney, localHoursFromNow, localToUtcIso, utcToLocal } from '../../lib/format'
import { bookingKeys } from './useBookings'

/** Cancel: the penalty and refund (company policy, time left) are shown before the client confirms. */
export function CancelBookingModal({ booking, opened, onClose }: { booking: BookingDto; opened: boolean; onClose(): void }) {
  const { t } = useTranslation()
  const api = useApi()
  const queryClient = useQueryClient()
  const [reason, setReason] = useState('')

  const preview = useQuery({
    queryKey: bookingKeys.cancellation(booking.id),
    queryFn: () => unwrap(api.client.GET('/api/booking/my-bookings/{bookingId}/cancellation-preview', { params: { path: { bookingId: booking.id } } })),
    enabled: opened,
    staleTime: 0,
  })

  const cancel = useMutation({
    mutationFn: () => unwrap(api.client.POST('/api/booking/my-bookings/{bookingId}/cancel', { params: { path: { bookingId: booking.id } }, body: { reason: reason.trim() } })),
    onSuccess: (updated) => {
      queryClient.setQueryData(bookingKeys.detail(updated.id), updated)
      void queryClient.invalidateQueries({ queryKey: bookingKeys.all })
      notifySuccess(t('bookings.cancelled'))
      onClose()
    },
  })

  const p = preview.data
  return (
    <Modal opened={opened} onClose={onClose} title={t('bookings.cancelTitle')} centered>
      <Stack>
        {preview.isPending ? (
          <Skeleton h={90} />
        ) : preview.isError ? (
          <ErrorAlert error={preview.error} onRetry={() => preview.refetch()} />
        ) : (
          <>
            <Text size="sm">{t('bookings.cancelHoursLeft', { hours: Math.max(0, Math.round(p!.hoursBeforePickup)) })}</Text>
            {p!.penalty > 0 ? (
              <Alert color="orange" variant="light">
                <Text size="sm" fw={600} data-testid="cancel-penalty">
                  {t('bookings.cancelPenalty', { amount: formatMoney(p!.penalty, p!.currency), percent: p!.penaltyPercent })}
                </Text>
                <Text size="sm">{t('bookings.cancelRefund', { amount: formatMoney(p!.refund, p!.currency) })}</Text>
              </Alert>
            ) : (
              <Alert color="teal" variant="light">
                <Text size="sm">{t('bookings.cancelFree')}</Text>
                {p!.refund > 0 && <Text size="sm">{t('bookings.cancelRefund', { amount: formatMoney(p!.refund, p!.currency) })}</Text>}
              </Alert>
            )}
            <div>
              <Text size="xs" fw={600}>
                {t('bookings.cancelPolicy')}
              </Text>
              <List size="xs">
                {[...p!.tiers]
                  .sort((a, b) => b.minHoursBeforePickup - a.minHoursBeforePickup)
                  .map((tier) => (
                    <List.Item key={tier.minHoursBeforePickup}>{t('bookings.cancelTier', { hours: tier.minHoursBeforePickup, percent: tier.penaltyPercent })}</List.Item>
                  ))}
              </List>
            </div>
          </>
        )}
        <Textarea label={t('bookings.cancelReason')} value={reason} onChange={(e) => setReason(e.currentTarget.value)} minRows={2} autosize required />
        {cancel.isError && <ErrorAlert error={cancel.error} />}
        <Group justify="flex-end">
          <Button variant="default" onClick={onClose}>
            {t('app.cancel')}
          </Button>
          <Button color="red" onClick={() => cancel.mutate()} loading={cancel.isPending} disabled={!reason.trim() || !p?.canCancel}>
            {t('bookings.cancelConfirm')}
          </Button>
        </Group>
      </Stack>
    </Modal>
  )
}

/** Extension of an active rental: estimate through the public quote, charged by the backend; 409 lists alternatives. */
export function ExtendBookingModal({ booking, opened, onClose }: { booking: BookingDto; opened: boolean; onClose(): void }) {
  const { t } = useTranslation()
  const api = useApi()
  const queryClient = useQueryClient()
  const [newReturn, setNewReturn] = useState<string | null>(dayjs(booking.returnAt).add(1, 'day').format('YYYY-MM-DD HH:mm:ss'))
  const newReturnAt = localToUtcIso(newReturn)
  const valid = !!newReturnAt && Date.parse(newReturnAt) > Date.parse(booking.returnAt)

  const estimate = useQuery({
    queryKey: ['extension-quote', booking.id, newReturnAt],
    queryFn: () =>
      unwrap(
        api.client.POST('/api/pricing/quote', {
          body: { partnerId: booking.partnerId, vehicleId: booking.vehicleId, vehicleClass: null, pickupAt: booking.returnAt, returnAt: newReturnAt!, extras: booking.extras.filter((e) => e.type !== 'YoungDriverFee'), promoCode: null, customer: null },
        }),
      ),
    enabled: opened && valid,
    retry: false,
  })

  const extend = useMutation({
    mutationFn: () => unwrap(api.client.POST('/api/booking/my-bookings/{bookingId}/extend', { params: { path: { bookingId: booking.id } }, body: { newReturnAt: newReturnAt! } })),
    onSuccess: (updated) => {
      queryClient.setQueryData(bookingKeys.detail(updated.id), updated)
      void queryClient.invalidateQueries({ queryKey: bookingKeys.all })
      notifySuccess(t('bookings.extended'))
      onClose()
    },
  })

  const alternatives = isApiError(extend.error) && extend.error.status === 409 ? extend.error.fieldErrors.alternatives ?? [] : []

  return (
    <Modal opened={opened} onClose={onClose} title={t('bookings.extendTitle')} centered>
      <Stack>
        <DateTimePicker label={t('bookings.extendNewReturn')} value={newReturn} onChange={setNewReturn} valueFormat="DD.MM.YYYY HH:mm" minDate={dayjs(booking.returnAt).format('YYYY-MM-DD')} />
        {valid && estimate.data && <Text size="sm">{t('bookings.extendEstimate', { amount: formatMoney(estimate.data.total, estimate.data.currency) })}</Text>}
        {estimate.isError && <ErrorAlert error={estimate.error} />}
        {alternatives.length > 0 ? (
          <Alert color="orange" title={t('bookings.extendUnavailable')}>
            <Text size="sm" fw={600}>
              {t('bookings.alternatives')}
            </Text>
            <List size="sm">
              {alternatives.map((a) => (
                <List.Item key={a}>{a.split('|').slice(1).join(' · ').trim()}</List.Item>
              ))}
            </List>
          </Alert>
        ) : (
          extend.isError && <ErrorAlert error={extend.error} />
        )}
        <Group justify="flex-end">
          <Button variant="default" onClick={onClose}>
            {t('app.cancel')}
          </Button>
          <Button onClick={() => extend.mutate()} loading={extend.isPending} disabled={!valid}>
            {t('bookings.extendConfirm')}
          </Button>
        </Group>
      </Stack>
    </Modal>
  )
}

/** "Book the same again" (Prototype on the backend): same car, locations and extras, new interval → new hold → payment. */
export function RebookModal({ booking, opened, onClose }: { booking: BookingDto; opened: boolean; onClose(): void }) {
  const { t } = useTranslation()
  const api = useApi()
  const navigate = useNavigate()
  const queryClient = useQueryClient()
  const days = Math.max(1, Math.round((Date.parse(booking.returnAt) - Date.parse(booking.pickupAt)) / 86_400_000))
  const [from, setFrom] = useState<string | null>(localHoursFromNow(24))
  const [to, setTo] = useState<string | null>(utcToLocal(dayjs(localToUtcIso(localHoursFromNow(24))).add(days, 'day').toISOString()))
  const pickupAt = localToUtcIso(from)
  const returnAt = localToUtcIso(to)
  const valid = !!pickupAt && !!returnAt && Date.parse(returnAt) > Date.parse(pickupAt) && Date.parse(pickupAt) > Date.now()

  const rebook = useMutation({
    mutationFn: () => unwrap(api.client.POST('/api/booking/my-bookings/{bookingId}/rebook', { params: { path: { bookingId: booking.id } }, body: { pickupAt: pickupAt!, returnAt: returnAt! } })),
    onSuccess: (created) => {
      void queryClient.invalidateQueries({ queryKey: bookingKeys.all })
      notifySuccess(t('bookings.rebooked'))
      onClose()
      navigate(`/bookings/${created.id}/pay`)
    },
  })

  return (
    <Modal opened={opened} onClose={onClose} title={t('bookings.rebookTitle')} centered>
      <Stack>
        <Text size="sm">{t('bookings.rebookText')}</Text>
        <DateTimePicker label={t('search.pickupAt')} value={from} onChange={setFrom} valueFormat="DD.MM.YYYY HH:mm" minDate={dayjs().format('YYYY-MM-DD')} />
        <DateTimePicker label={t('search.returnAt')} value={to} onChange={setTo} valueFormat="DD.MM.YYYY HH:mm" minDate={from ?? undefined} error={from && to && !valid ? t('validation.returnAfterPickup') : null} />
        {rebook.isError && <ErrorAlert error={rebook.error} />}
        <Group justify="flex-end">
          <Button variant="default" onClick={onClose}>
            {t('app.cancel')}
          </Button>
          <Button onClick={() => rebook.mutate()} loading={rebook.isPending} disabled={!valid}>
            {t('bookings.rebookConfirm')}
          </Button>
        </Group>
      </Stack>
    </Modal>
  )
}
