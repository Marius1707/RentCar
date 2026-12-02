import { useState } from 'react'
import { useMutation, useQuery } from '@tanstack/react-query'
import { useTranslation } from 'react-i18next'
import { Link } from 'react-router'
import { ActionIcon, Anchor, Badge, Card, Container, Group, Select, Skeleton, Stack, Table, Text, Title, Tooltip } from '@mantine/core'
import { IconDownload, IconFileInvoice } from '@tabler/icons-react'
import { useApi } from '../../api/ApiProvider'
import { saveBlob, unwrap } from '../../api/http'
import type { InvoiceDto } from '../../api/types'
import { Empty, ErrorAlert, useNotifyError } from '../../components/feedback'
import { formatDate, formatMoney, shortId } from '../../lib/format'

export function InvoicesPage() {
  const { t } = useTranslation()
  const api = useApi()
  const notifyError = useNotifyError()
  const [type, setType] = useState<string | null>(null)

  const invoices = useQuery({ queryKey: ['invoices', 'mine'], queryFn: () => unwrap(api.client.GET('/api/payments/my-invoices')) })

  const download = useMutation({
    mutationFn: (invoice: InvoiceDto) => api.download(`/api/payments/invoices/${invoice.id}/pdf`).then((file) => ({ ...file, invoice })),
    onSuccess: ({ blob, invoice }) => saveBlob(blob, `${invoice.number}.pdf`),
    onError: notifyError,
  })

  const all = [...(invoices.data ?? [])].sort((a, b) => b.issueDate.localeCompare(a.issueDate) || b.number.localeCompare(a.number))
  const shown = type ? all.filter((i) => i.type === type) : all
  const types = [...new Set(all.map((i) => i.type))]
  const totals = shown.reduce<Record<string, number>>((acc, i) => ({ ...acc, [i.currency]: (acc[i.currency] ?? 0) + i.totalGross }), {})

  return (
    <Container size="lg" py="lg">
      <Group justify="space-between" mb="md">
        <Title order={2}>{t('invoices.title')}</Title>
        {types.length > 1 && (
          <Select
            aria-label={t('invoices.type')}
            placeholder={t('invoices.filterAll')}
            clearable
            data={types.map((v) => ({ value: v, label: t(`invoiceType.${v}`) }))}
            value={type}
            onChange={setType}
            w={220}
          />
        )}
      </Group>
      {invoices.isPending ? (
        <Stack>
          {[0, 1, 2].map((i) => (
            <Skeleton key={i} h={44} />
          ))}
        </Stack>
      ) : invoices.isError ? (
        <ErrorAlert error={invoices.error} onRetry={() => invoices.refetch()} />
      ) : shown.length === 0 ? (
        <Empty icon={<IconFileInvoice />} title={t('invoices.emptyTitle')} description={t('invoices.emptyText')} />
      ) : (
        <Card withBorder radius="md" p={0}>
          <Table.ScrollContainer minWidth={720}>
            <Table striped highlightOnHover verticalSpacing="sm">
              <Table.Thead>
                <Table.Tr>
                  <Table.Th>{t('invoices.number')}</Table.Th>
                  <Table.Th>{t('invoices.date')}</Table.Th>
                  <Table.Th>{t('invoices.type')}</Table.Th>
                  <Table.Th>{t('invoices.seller')}</Table.Th>
                  <Table.Th>{t('invoices.booking')}</Table.Th>
                  <Table.Th ta="right">{t('invoices.vat')}</Table.Th>
                  <Table.Th ta="right">{t('invoices.total')}</Table.Th>
                  <Table.Th />
                </Table.Tr>
              </Table.Thead>
              <Table.Tbody>
                {shown.map((invoice) => (
                  <Table.Tr key={invoice.id}>
                    <Table.Td ff="monospace">{invoice.number}</Table.Td>
                    <Table.Td>{formatDate(invoice.issueDate)}</Table.Td>
                    <Table.Td>
                      <Badge variant="light" size="sm">
                        {t(`invoiceType.${invoice.type}`)}
                      </Badge>
                    </Table.Td>
                    <Table.Td>{invoice.sellerName}</Table.Td>
                    <Table.Td>
                      {invoice.bookingId ? (
                        <Anchor component={Link} to={`/bookings/${invoice.bookingId}`} size="sm">
                          #{shortId(invoice.bookingId)}
                        </Anchor>
                      ) : (
                        '—'
                      )}
                    </Table.Td>
                    <Table.Td ta="right">{formatMoney(invoice.totalVat, invoice.currency)}</Table.Td>
                    <Table.Td ta="right" fw={600}>
                      {formatMoney(invoice.totalGross, invoice.currency)}
                    </Table.Td>
                    <Table.Td>
                      <Tooltip label={t('invoices.pdf')}>
                        <ActionIcon variant="subtle" onClick={() => download.mutate(invoice)} loading={download.isPending && download.variables?.id === invoice.id} aria-label={`${t('invoices.pdf')} ${invoice.number}`}>
                          <IconDownload size={18} />
                        </ActionIcon>
                      </Tooltip>
                    </Table.Td>
                  </Table.Tr>
                ))}
              </Table.Tbody>
            </Table>
          </Table.ScrollContainer>
          <Group justify="flex-end" p="sm">
            <Text size="sm" c="dimmed">
              {t('invoices.totalPaid')}:
            </Text>
            {Object.entries(totals).map(([currency, total]) => (
              <Text key={currency} fw={700}>
                {formatMoney(total, currency)}
              </Text>
            ))}
          </Group>
        </Card>
      )}
    </Container>
  )
}
