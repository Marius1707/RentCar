import { useState } from 'react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { useTranslation } from 'react-i18next'
import { Link } from 'react-router'
import { ActionIcon, Anchor, Badge, Card, Group, Select, Skeleton, Stack, Table, Tabs, Text, Title, Tooltip } from '@mantine/core'
import { MonthPickerInput } from '@mantine/dates'
import { IconDownload } from '@tabler/icons-react'
import dayjs from 'dayjs'
import { useApi } from '../../api/ApiProvider'
import { saveBlob, unwrap } from '../../api/http'
import type { InvoiceDto } from '../../api/types'
import { ErrorAlert, notifySuccess, useNotifyError } from '../../components/feedback'
import { formatDate, formatDateTime, formatMoney, shortId } from '../../lib/format'
import { opKeys, type PaymentDto, type RefundDto } from './common'
import { ConfirmAction } from './components'

const INVOICE_TYPES = ['Rental', 'ReturnFees', 'Penalty', 'MonthlyB2B', 'LateDamage'] as const

function PendingTable({ rows, kind, onConfirm }: { rows: (PaymentDto | RefundDto)[]; kind: 'payment' | 'refund'; onConfirm(id: string): Promise<unknown> }) {
  const { t } = useTranslation()
  if (rows.length === 0)
    return (
      <Text size="sm" c="dimmed">
        {t('op.payments.noPending')}
      </Text>
    )
  return (
    <Table.ScrollContainer minWidth={640}>
      <Table striped fz="sm">
        <Table.Thead>
          <Table.Tr>
            <Table.Th>{t('op.common.date')}</Table.Th>
            <Table.Th>{t('op.payments.booking')}</Table.Th>
            <Table.Th>{t('op.payments.method')}</Table.Th>
            <Table.Th>{kind === 'payment' ? t('op.common.status') : t('op.payments.reason')}</Table.Th>
            <Table.Th ta="right">{t('op.common.amount')}</Table.Th>
            <Table.Th />
          </Table.Tr>
        </Table.Thead>
        <Table.Tbody>
          {rows.map((r) => (
            <Table.Tr key={r.id}>
              <Table.Td>{formatDateTime(r.createdAt)}</Table.Td>
              <Table.Td>
                <Anchor component={Link} to={`/staff/bookings/${r.bookingId}`} ff="monospace" size="sm">
                  {shortId(r.bookingId)}
                </Anchor>
              </Table.Td>
              <Table.Td>{t(`paymentMethod.${r.method}`)}</Table.Td>
              <Table.Td>{'reason' in r ? r.reason : <Badge variant="light">{t(`paymentStatus.${r.status}`)}</Badge>}</Table.Td>
              <Table.Td ta="right" fw={600}>
                {formatMoney(r.amount, r.currency)}
              </Table.Td>
              <Table.Td>
                <ConfirmAction
                  label={t('op.payments.confirm')}
                  size="xs"
                  message={kind === 'payment' ? t('op.payments.confirmPaymentText', { amount: formatMoney(r.amount, r.currency) }) : t('op.payments.confirmRefundText', { amount: formatMoney(r.amount, r.currency) })}
                  onConfirm={() => onConfirm(r.id)}
                />
              </Table.Td>
            </Table.Tr>
          ))}
        </Table.Tbody>
      </Table>
    </Table.ScrollContainer>
  )
}

function Invoices() {
  const { t } = useTranslation()
  const api = useApi()
  const queryClient = useQueryClient()
  const notifyError = useNotifyError()
  const [type, setType] = useState<string | null>(null)
  const [month, setMonth] = useState<string | null>(dayjs().subtract(1, 'month').startOf('month').format('YYYY-MM-DD'))
  const invoices = useQuery({
    queryKey: ['op', 'invoices', type],
    queryFn: () => unwrap(api.client.GET('/api/payments/operator/invoices', { params: { query: { type: (type as InvoiceDto['type'] | null) ?? undefined } } })),
  })
  const pdf = useMutation({
    mutationFn: (i: InvoiceDto) => api.download(`/api/payments/invoices/${i.id}/pdf`).then((f) => ({ ...f, i })),
    onSuccess: ({ blob, i }) => saveBlob(blob, `${i.number}.pdf`),
    onError: notifyError,
  })
  const rows = [...(invoices.data ?? [])].sort((a, b) => b.issueDate.localeCompare(a.issueDate) || b.number.localeCompare(a.number))

  return (
    <Stack>
      <Card withBorder radius="md">
        <Title order={5}>{t('op.payments.b2b')}</Title>
        <Text size="sm" c="dimmed" mb="xs">
          {t('op.payments.b2bText')}
        </Text>
        <Group align="flex-end">
          <MonthPickerInput label={t('op.payments.month')} value={month} onChange={setMonth} valueFormat="MM.YYYY" w={160} />
          <ConfirmAction
            label={t('op.payments.issue')}
            disabled={!month}
            message={`${t('op.payments.b2b')}: ${month ? dayjs(month).format('MM.YYYY') : ''}`}
            onConfirm={async () => {
              const d = dayjs(month)
              const count = await unwrap(api.client.POST('/api/payments/operator/b2b-invoices', { body: { year: d.year(), month: d.month() + 1 } }))
              notifySuccess(t('op.payments.issued', { count }))
              void queryClient.invalidateQueries({ queryKey: ['op', 'invoices'] })
            }}
          />
        </Group>
      </Card>
      <Group>
        <Select placeholder={t('invoices.filterAll')} clearable data={INVOICE_TYPES.map((v) => ({ value: v, label: t(`invoiceType.${v}`) }))} value={type} onChange={setType} w={220} aria-label={t('invoices.type')} />
      </Group>
      {invoices.isError ? (
        <ErrorAlert error={invoices.error} onRetry={() => invoices.refetch()} />
      ) : invoices.isPending ? (
        <Skeleton h={240} />
      ) : (
        <Card withBorder radius="md" p={0}>
          <Table.ScrollContainer minWidth={760}>
            <Table striped fz="sm">
              <Table.Thead>
                <Table.Tr>
                  <Table.Th>{t('invoices.number')}</Table.Th>
                  <Table.Th>{t('invoices.date')}</Table.Th>
                  <Table.Th>{t('invoices.type')}</Table.Th>
                  <Table.Th>{t('op.common.client')}</Table.Th>
                  <Table.Th ta="right">{t('invoices.vat')}</Table.Th>
                  <Table.Th ta="right">{t('invoices.total')}</Table.Th>
                  <Table.Th />
                </Table.Tr>
              </Table.Thead>
              <Table.Tbody>
                {rows.map((i) => (
                  <Table.Tr key={i.id}>
                    <Table.Td ff="monospace">{i.number}</Table.Td>
                    <Table.Td>{formatDate(i.issueDate)}</Table.Td>
                    <Table.Td>
                      <Badge variant="light" size="sm">
                        {t(`invoiceType.${i.type}`)}
                      </Badge>
                    </Table.Td>
                    <Table.Td>{i.buyerName}</Table.Td>
                    <Table.Td ta="right">{formatMoney(i.totalVat, i.currency)}</Table.Td>
                    <Table.Td ta="right" fw={600}>
                      {formatMoney(i.totalGross, i.currency)}
                    </Table.Td>
                    <Table.Td>
                      <Tooltip label={t('invoices.pdf')}>
                        <ActionIcon variant="subtle" onClick={() => pdf.mutate(i)} loading={pdf.isPending && pdf.variables?.id === i.id} aria-label={`PDF ${i.number}`}>
                          <IconDownload size={16} />
                        </ActionIcon>
                      </Tooltip>
                    </Table.Td>
                  </Table.Tr>
                ))}
              </Table.Tbody>
            </Table>
          </Table.ScrollContainer>
        </Card>
      )}
    </Stack>
  )
}

export function PaymentsPage() {
  const { t } = useTranslation()
  const api = useApi()
  const queryClient = useQueryClient()
  const payments = useQuery({ queryKey: opKeys.pendingPayments, queryFn: () => unwrap(api.client.GET('/api/payments/operator/payments/pending')) })
  const refunds = useQuery({ queryKey: opKeys.pendingRefunds, queryFn: () => unwrap(api.client.GET('/api/payments/operator/refunds/pending')) })
  const after = () => {
    notifySuccess(t('op.payments.confirmed'))
    void queryClient.invalidateQueries({ queryKey: ['op'] })
  }

  return (
    <Stack>
      <Title order={2}>{t('op.payments.title')}</Title>
      <Tabs defaultValue="pending" keepMounted={false}>
        <Tabs.List mb="md">
          <Tabs.Tab value="pending">
            {t('op.payments.pending')} {payments.data ? `(${payments.data.length})` : ''}
          </Tabs.Tab>
          <Tabs.Tab value="refunds">
            {t('op.payments.refunds')} {refunds.data ? `(${refunds.data.length})` : ''}
          </Tabs.Tab>
          <Tabs.Tab value="invoices">{t('op.payments.invoices')}</Tabs.Tab>
        </Tabs.List>
        <Tabs.Panel value="pending">
          {payments.isError ? (
            <ErrorAlert error={payments.error} onRetry={() => payments.refetch()} />
          ) : payments.isPending ? (
            <Skeleton h={160} />
          ) : (
            <PendingTable
              rows={payments.data}
              kind="payment"
              onConfirm={async (id) => {
                await unwrap(api.client.POST('/api/payments/operator/payments/{paymentId}/confirm', { params: { path: { paymentId: id } } }))
                after()
              }}
            />
          )}
        </Tabs.Panel>
        <Tabs.Panel value="refunds">
          {refunds.isError ? (
            <ErrorAlert error={refunds.error} onRetry={() => refunds.refetch()} />
          ) : refunds.isPending ? (
            <Skeleton h={160} />
          ) : (
            <PendingTable
              rows={refunds.data}
              kind="refund"
              onConfirm={async (id) => {
                await unwrap(api.client.POST('/api/payments/operator/refunds/{refundId}/confirm', { params: { path: { refundId: id } } }))
                after()
              }}
            />
          )}
        </Tabs.Panel>
        <Tabs.Panel value="invoices">
          <Invoices />
        </Tabs.Panel>
      </Tabs>
    </Stack>
  )
}
