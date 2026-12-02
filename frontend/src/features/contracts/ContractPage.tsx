import { useState } from 'react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { useTranslation } from 'react-i18next'
import { Link, useParams } from 'react-router'
import { Accordion, Alert, Anchor, Badge, Breadcrumbs, Button, Card, Code, Container, Grid, Group, Modal, SimpleGrid, Stack, Table, Text, Title } from '@mantine/core'
import { IconDownload, IconMail, IconSignature } from '@tabler/icons-react'
import { useApi } from '../../api/ApiProvider'
import { isApiError } from '../../api/errors'
import { saveBlob, unwrap } from '../../api/http'
import type { ContractAddendumDto, ContractDifference, ContractDto } from '../../api/types'
import { ContractStatusBadge } from '../../components/badges'
import { Empty, ErrorAlert, PageLoader, notifySuccess, useNotifyError } from '../../components/feedback'
import { OtpDialog } from '../../components/OtpDialog'
import { formatDateTime, formatMoney, shortId } from '../../lib/format'
import { bookingKeys } from '../booking/useBookings'

function Differences({ items }: { items: ContractDifference[] }) {
  const { t } = useTranslation()
  if (items.length === 0)
    return (
      <Text size="sm" c="dimmed">
        {t('contract.noDifferences')}
      </Text>
    )
  return (
    <Table.ScrollContainer minWidth={420}>
      <Table fz="sm" striped>
        <Table.Thead>
          <Table.Tr>
            <Table.Th>{t('contract.field')}</Table.Th>
            <Table.Th>{t('contract.before')}</Table.Th>
            <Table.Th>{t('contract.after')}</Table.Th>
          </Table.Tr>
        </Table.Thead>
        <Table.Tbody>
          {items.map((d) => (
            <Table.Tr key={d.field}>
              <Table.Td>{d.field}</Table.Td>
              <Table.Td c="dimmed">{d.before ?? '—'}</Table.Td>
              <Table.Td>{d.after ?? '—'}</Table.Td>
            </Table.Tr>
          ))}
        </Table.Tbody>
      </Table>
    </Table.ScrollContainer>
  )
}

function Terms({ contract }: { contract: ContractDto }) {
  const { t } = useTranslation()
  const terms = contract.terms
  return (
    <Stack>
      <SimpleGrid cols={{ base: 1, sm: 2 }}>
        <div>
          <Text size="xs" c="dimmed" tt="uppercase" fw={600}>
            {t('contract.company')}
          </Text>
          <Text size="sm" fw={600}>
            {terms.company.name}
          </Text>
          <Text size="xs">IDNO {terms.company.idno}</Text>
          <Text size="xs">
            {terms.company.email} · {terms.company.phone}
          </Text>
        </div>
        <div>
          <Text size="xs" c="dimmed" tt="uppercase" fw={600}>
            {t('contract.customer')}
          </Text>
          <Text size="sm" fw={600}>
            {terms.customer.fullName}
          </Text>
          <Text size="xs">{terms.customer.email}</Text>
          {terms.corporate && <Text size="xs">{terms.corporate.companyName}</Text>}
        </div>
        <div>
          <Text size="xs" c="dimmed" tt="uppercase" fw={600}>
            {t('contract.vehicle')}
          </Text>
          <Text size="sm">
            {terms.vehicle.make} {terms.vehicle.model} · {terms.vehicle.registrationNumber}
          </Text>
          <Text size="xs">
            {t(`vehicleClass.${terms.vehicle.class}`)} · {t(`fuel.${terms.vehicle.fuelType}`)} · {t(`transmission.${terms.vehicle.transmission}`)}
          </Text>
        </div>
        <div>
          <Text size="xs" c="dimmed" tt="uppercase" fw={600}>
            {t('contract.period')}
          </Text>
          <Text size="sm">
            {formatDateTime(terms.period.pickupAt)} → {formatDateTime(terms.period.returnAt)}
          </Text>
          <Text size="xs">
            {terms.period.pickupLocation.name} → {terms.period.returnLocation.name}
          </Text>
        </div>
      </SimpleGrid>
      <div>
        <Text size="xs" c="dimmed" tt="uppercase" fw={600} mb={4}>
          {t('contract.price')}
        </Text>
        {terms.priceLines.map((l, i) => (
          <Group key={i} justify="space-between" wrap="nowrap">
            <Text size="sm">{l.description}</Text>
            <Text size="sm">{formatMoney(l.amount, terms.currency)}</Text>
          </Group>
        ))}
        <Group justify="space-between" mt={4}>
          <Text fw={700}>{t('quote.total')}</Text>
          <Text fw={700}>{formatMoney(terms.total, terms.currency)}</Text>
        </Group>
        <Group justify="space-between">
          <Text size="sm" c="dimmed">
            {t('contract.deposit')}
          </Text>
          <Text size="sm" c="dimmed">
            {formatMoney(terms.deposit, terms.currency)}
          </Text>
        </Group>
      </div>
      <Accordion variant="contained">
        <Accordion.Item value="conditions">
          <Accordion.Control>{t('contract.conditions')}</Accordion.Control>
          <Accordion.Panel>

              <Text size="sm" style={{ whiteSpace: 'pre-line' }}>
                {terms.conditions}
              </Text>

          </Accordion.Panel>
        </Accordion.Item>
      </Accordion>
    </Stack>
  )
}

export function ContractPage() {
  const { t } = useTranslation()
  const { id: bookingId } = useParams()
  const api = useApi()
  const queryClient = useQueryClient()
  const notifyError = useNotifyError()
  const [signing, setSigning] = useState<{ addendum: ContractAddendumDto | null } | null>(null)
  const [compareVersion, setCompareVersion] = useState<number | null>(null)

  const contract = useQuery({
    queryKey: bookingKeys.contract(bookingId ?? ''),
    queryFn: () => unwrap(api.client.GET('/api/contracts/bookings/{bookingId}', { params: { path: { bookingId: bookingId! } } })),
    enabled: !!bookingId,
    retry: (count, error) => !(isApiError(error) && error.status === 404) && count < 2,
  })
  const contractId = contract.data?.id

  const versions = useQuery({
    queryKey: ['contracts', contractId, 'versions'],
    queryFn: () => unwrap(api.client.GET('/api/contracts/{contractId}/versions', { params: { path: { contractId: contractId! } } })),
    enabled: !!contractId,
  })

  const comparison = useQuery({
    queryKey: ['contracts', contractId, 'compare', compareVersion],
    queryFn: () =>
      unwrap(api.client.GET('/api/contracts/{contractId}/compare', { params: { path: { contractId: contractId! }, query: { version: compareVersion!, with: contract.data!.version } } })),
    enabled: !!contractId && compareVersion != null,
  })

  const pdf = useMutation({
    mutationFn: () => api.download(`/api/contracts/${contractId}/pdf`),
    onSuccess: ({ blob, fileName }) => saveBlob(blob, fileName.endsWith('.pdf') ? fileName : `${contract.data?.number ?? 'contract'}.pdf`),
    onError: notifyError,
  })

  const send = useMutation({
    mutationFn: () => unwrap(api.client.POST('/api/contracts/{contractId}/send', { params: { path: { contractId: contractId! } } })),
    onSuccess: (sent) => notifySuccess(t('contract.sent', { email: sent.sentTo })),
    onError: notifyError,
  })

  if (contract.isPending) return <PageLoader />
  if (contract.isError) {
    return (
      <Container size="md" py="xl">
        {isApiError(contract.error) && contract.error.status === 404 ? (
          <Empty icon={<IconSignature />} title={t('contract.title')} description={t('contract.notYet')} action={<Button component={Link} to={`/bookings/${bookingId}`} variant="light">{t('app.back')}</Button>} />
        ) : (
          <ErrorAlert error={contract.error} onRetry={() => contract.refetch()} />
        )}
      </Container>
    )
  }

  const c = contract.data
  const needsOtp = c.missingSignatures.includes('Otp') && ['Draft', 'PendingSignature'].includes(c.status)
  const pendingAddenda = c.addenda.filter((a) => a.status === 'PendingSignature')

  return (
    <Container size="xl" py="lg">
      <Stack>
        <Breadcrumbs>
          <Anchor component={Link} to="/bookings">
            {t('bookings.title')}
          </Anchor>
          <Anchor component={Link} to={`/bookings/${bookingId}`}>
            #{shortId(bookingId!)}
          </Anchor>
          <Text size="sm">{t('contract.title')}</Text>
        </Breadcrumbs>
        <Group justify="space-between">
          <Group>
            <Title order={2}>
              {t('contract.title')} {c.number}
            </Title>
            <ContractStatusBadge status={c.status} />
            <Badge variant="outline">{t('contract.version', { version: c.version })}</Badge>
          </Group>
          <Group gap="xs">
            <Button variant="default" leftSection={<IconDownload size={16} />} onClick={() => pdf.mutate()} loading={pdf.isPending}>
              {t('contract.pdf')}
            </Button>
            <Button variant="default" leftSection={<IconMail size={16} />} onClick={() => send.mutate()} loading={send.isPending}>
              {t('contract.sendEmail')}
            </Button>
          </Group>
        </Group>

        {needsOtp && (
          <Alert color="orange" icon={<IconSignature size={18} />} title={t('contractStatus.PendingSignature')}>
            <Stack gap="xs">
              {c.missingSignatures.includes('Handwritten') && <Text size="sm">{t('contract.handwrittenAtPickup')}</Text>}
              <Group>
                <Button onClick={() => setSigning({ addendum: null })}>{t('contract.sign')}</Button>
              </Group>
            </Stack>
          </Alert>
        )}
        {pendingAddenda.map((a) => (
          <Alert key={a.id} color="orange" icon={<IconSignature size={18} />} title={`${a.number} · ${t(`addendumKind.${a.kind}`)}`}>
            <Group justify="space-between">
              <Text size="sm">{a.title}</Text>
              <Button size="xs" onClick={() => setSigning({ addendum: a })}>
                {t('contract.signAddendum')}
              </Button>
            </Group>
          </Alert>
        ))}

        <Grid gap="lg">
          <Grid.Col span={{ base: 12, md: 8 }}>
            <Card withBorder radius="md">
              <Terms contract={c} />
            </Card>
          </Grid.Col>
          <Grid.Col span={{ base: 12, md: 4 }}>
            <Stack>
              <Card withBorder radius="md">
                <Title order={4} mb="xs">
                  {t('contract.signatures')}
                </Title>
                {c.signatures.length === 0 ? (
                  <Text size="sm" c="dimmed">
                    {t('contract.noSignatures')}
                  </Text>
                ) : (
                  <Stack gap={6}>
                    {c.signatures.map((s) => (
                      <Text key={s.id} size="sm">
                        {t('contract.signedBy', { name: s.signerName, method: t(`signatureMethod.${s.method}`), date: formatDateTime(s.signedAt) })}
                        {s.addendumId ? ` (${c.addenda.find((a) => a.id === s.addendumId)?.number ?? ''})` : ''}
                      </Text>
                    ))}
                  </Stack>
                )}
                <Text size="xs" c="dimmed" mt="sm">
                  {t('contract.hash')}
                </Text>
                <Code fz={10} style={{ wordBreak: 'break-all' }}>
                  {c.contentHash}
                </Code>
              </Card>

              <Card withBorder radius="md">
                <Title order={4} mb="xs">
                  {t('contract.addenda')}
                </Title>
                {c.addenda.length === 0 ? (
                  <Text size="sm" c="dimmed">
                    {t('contract.noAddenda')}
                  </Text>
                ) : (
                  <Accordion variant="separated">
                    {c.addenda.map((a) => (
                      <Accordion.Item key={a.id} value={a.id}>
                        <Accordion.Control>
                          <Group gap="xs" wrap="nowrap">
                            <Text size="sm" fw={600}>
                              {a.number}
                            </Text>
                            <Badge size="xs" variant="light" color={a.status === 'PendingSignature' ? 'orange' : 'gray'}>
                              {t(`addendumStatus.${a.status}`)}
                            </Badge>
                          </Group>
                        </Accordion.Control>
                        <Accordion.Panel>
                          <Stack gap={6}>
                            <Text size="sm">
                              {t(`addendumKind.${a.kind}`)} · {formatDateTime(a.issuedAt)}
                            </Text>
                            <Text size="sm" c="dimmed">
                              {a.description}
                            </Text>
                            {a.priceChange !== 0 && <Text size="sm">{t('contract.priceChange', { amount: formatMoney(a.priceChange, a.currency) })}</Text>}
                            <Differences items={a.changes} />
                          </Stack>
                        </Accordion.Panel>
                      </Accordion.Item>
                    ))}
                  </Accordion>
                )}
              </Card>

              <Card withBorder radius="md">
                <Title order={4} mb="xs">
                  {t('contract.versions')}
                </Title>
                {versions.isError ? (
                  <ErrorAlert error={versions.error} onRetry={() => versions.refetch()} />
                ) : (
                  <Stack gap={6}>
                    {(versions.data ?? []).map((ver) => (
                      <Group key={ver.version} justify="space-between" wrap="nowrap">
                        <div>
                          <Text size="sm" fw={ver.isCurrent ? 700 : 400}>
                            {t('contract.version', { version: ver.version })} {ver.isCurrent ? `(${t('contract.current')})` : ''}
                          </Text>
                          {ver.replacedBecause && (
                            <Text size="xs" c="dimmed">
                              {t('contract.replacedBecause', { reason: ver.replacedBecause })} · {formatDateTime(ver.replacedAt)}
                            </Text>
                          )}
                        </div>
                        {!ver.isCurrent && (
                          <Button size="compact-xs" variant="subtle" onClick={() => setCompareVersion(ver.version)}>
                            {t('contract.compare')}
                          </Button>
                        )}
                      </Group>
                    ))}
                  </Stack>
                )}
              </Card>
            </Stack>
          </Grid.Col>
        </Grid>
      </Stack>

      <OtpDialog
        opened={signing != null}
        title={signing?.addendum ? `${t('contract.signAddendum')} ${signing.addendum.number}` : t('contract.sign')}
        onClose={() => setSigning(null)}
        requestCode={async (channel) => {
          const challenge = await unwrap(
            api.client.POST('/api/contracts/{contractId}/otp', { params: { path: { contractId: c.id } }, body: { channel, addendumId: signing?.addendum?.id ?? null } }),
          )
          return { challengeId: challenge.challengeId, sentTo: challenge.sentTo, expiresAt: challenge.expiresAt, attemptsLeft: challenge.attemptsLeft }
        }}
        confirmCode={async (challengeId, code) => {
          const signed = await unwrap(api.client.POST('/api/contracts/{contractId}/sign', { params: { path: { contractId: c.id } }, body: { challengeId, code } }))
          queryClient.setQueryData(bookingKeys.contract(bookingId!), signed)
          void queryClient.invalidateQueries({ queryKey: ['contracts', c.id] })
          notifySuccess(signing?.addendum ? t('contract.addendumSignedOk') : t('contract.signedOk'))
        }}
      />

      <Modal opened={compareVersion != null} onClose={() => setCompareVersion(null)} title={`${t('contract.differences')}: v${compareVersion} → v${c.version}`} size="lg" centered>
        {comparison.isPending ? <PageLoader /> : comparison.isError ? <ErrorAlert error={comparison.error} /> : <Differences items={comparison.data.differences} />}
      </Modal>
    </Container>
  )
}
