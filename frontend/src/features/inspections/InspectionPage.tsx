import { useEffect, useState } from 'react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { useTranslation } from 'react-i18next'
import { Link, useParams } from 'react-router'
import { Alert, Anchor, Badge, Breadcrumbs, Button, Card, Container, Grid, Group, Image, Modal, Progress, SimpleGrid, Skeleton, Stack, Table, Text, Title, UnstyledButton } from '@mantine/core'
import { IconCircleCheck, IconDownload, IconPhoto } from '@tabler/icons-react'
import { useApi } from '../../api/ApiProvider'
import { saveBlob, unwrap } from '../../api/http'
import type { DamageDto, InspectionDto, VehicleZone } from '../../api/types'
import { CarSketch } from '../../components/CarSketch'
import { Empty, ErrorAlert, PageLoader, notifySuccess, useNotifyError } from '../../components/feedback'
import { OtpDialog } from '../../components/OtpDialog'
import { formatDateTime, shortId } from '../../lib/format'
import { bookingKeys } from '../booking/useBookings'

/** A protected image (damage photo): fetched with the token, shown from an object URL. */
function DamagePhoto({ inspectionId, damage, index, onOpen }: { inspectionId: string; damage: DamageDto; index: number; onOpen(url: string): void }) {
  const api = useApi()
  const [url, setUrl] = useState<string | null>(null)
  const [failed, setFailed] = useState(false)

  useEffect(() => {
    let objectUrl: string | null = null
    let cancelled = false
    api
      .download(`/api/inspections/${inspectionId}/damages/${damage.id}/photos/${index}`)
      .then(({ blob }) => {
        if (cancelled) return
        objectUrl = URL.createObjectURL(blob)
        setUrl(objectUrl)
      })
      .catch(() => !cancelled && setFailed(true))
    return () => {
      cancelled = true
      if (objectUrl) URL.revokeObjectURL(objectUrl)
    }
  }, [api, inspectionId, damage.id, index])

  if (failed) return <IconPhoto size={28} color="var(--mantine-color-gray-5)" />
  if (!url) return <Skeleton w={64} h={48} />
  return (
    <UnstyledButton onClick={() => onOpen(url)} aria-label={`${damage.description} ${index + 1}`}>
      <Image src={url} w={64} h={48} fit="cover" radius="sm" alt="" />
    </UnstyledButton>
  )
}

function DamageList({ inspection, damages, onPhoto }: { inspection: InspectionDto; damages: DamageDto[]; onPhoto(url: string): void }) {
  const { t } = useTranslation()
  if (damages.length === 0)
    return (
      <Text size="sm" c="dimmed">
        {t('inspection.noDamages')}
      </Text>
    )
  return (
    <Stack gap="sm">
      {damages.map((d) => (
        <Card key={d.id} withBorder padding="sm" radius="md">
          <Group justify="space-between" align="flex-start" wrap="nowrap">
            <Stack gap={2}>
              <Group gap={6}>
                <Text size="sm" fw={600}>
                  {t(`zone.${d.zone}`)} · {t(`component.${d.component}`, { defaultValue: d.component })}
                </Text>
                {d.isNew && (
                  <Badge size="xs" color="orange">
                    {t('inspection.newDamage')}
                  </Badge>
                )}
                {d.isLate && (
                  <Badge size="xs" color="grape">
                    {t('inspection.lateDamage')}
                  </Badge>
                )}
              </Group>
              <Text size="sm">
                {t(`damageType.${d.type}`)} — {d.description}
              </Text>
              <Group gap={6}>
                <Progress value={d.severity * 20} w={80} size="sm" color={d.severity >= 4 ? 'red' : d.severity >= 3 ? 'orange' : 'yellow'} />
                <Text size="xs" c="dimmed">
                  {t('inspection.severity', { value: d.severity })}
                </Text>
              </Group>
            </Stack>
            {d.photoCount > 0 && (
              <Group gap={4} wrap="nowrap">
                {Array.from({ length: Math.min(d.photoCount, 3) }, (_, i) => (
                  <DamagePhoto key={i} inspectionId={inspection.id} damage={d} index={i} onOpen={onPhoto} />
                ))}
              </Group>
            )}
          </Group>
        </Card>
      ))}
    </Stack>
  )
}

export function InspectionPage() {
  const { t } = useTranslation()
  const { id } = useParams()
  const api = useApi()
  const queryClient = useQueryClient()
  const notifyError = useNotifyError()
  const [zone, setZone] = useState<VehicleZone | null>(null)
  const [confirming, setConfirming] = useState(false)
  const [photo, setPhoto] = useState<string | null>(null)

  const inspection = useQuery({
    queryKey: ['inspections', id],
    queryFn: () => unwrap(api.client.GET('/api/inspections/{id}', { params: { path: { id: id! } } })),
    enabled: !!id,
  })

  const pdf = useMutation({
    mutationFn: () => api.download(`/api/inspections/${id}/pdf`),
    onSuccess: ({ blob, fileName }) => saveBlob(blob, fileName.endsWith('.pdf') ? fileName : `INSP-${shortId(id!)}.pdf`),
    onError: notifyError,
  })

  if (inspection.isPending) return <PageLoader />
  if (inspection.isError) return <Container py="xl"><ErrorAlert error={inspection.error} onRetry={() => inspection.refetch()} /></Container>

  const i = inspection.data
  const damages = zone ? i.damages.filter((d) => d.zone === zone) : i.damages

  return (
    <Container size="xl" py="lg">
      <Stack>
        {i.bookingId && (
          <Breadcrumbs>
            <Anchor component={Link} to="/bookings">
              {t('bookings.title')}
            </Anchor>
            <Anchor component={Link} to={`/bookings/${i.bookingId}`}>
              #{shortId(i.bookingId)}
            </Anchor>
            <Text size="sm">{t('inspection.title')}</Text>
          </Breadcrumbs>
        )}
        <Group justify="space-between">
          <Group>
            <Title order={2}>
              {t('inspection.title')} · {t(`inspection.kind.${i.kind}`)}
            </Title>
            <Badge variant="light" color={i.status === 'ConfirmedByClient' ? 'green' : i.status === 'Completed' ? 'blue' : 'gray'}>
              {t(`inspection.status.${i.status}`)}
            </Badge>
          </Group>
          <Group gap="xs">
            <Button variant="default" leftSection={<IconDownload size={16} />} onClick={() => pdf.mutate()} loading={pdf.isPending} disabled={i.status === 'Draft'}>
              {t('inspection.pdf')}
            </Button>
            {i.status === 'Completed' && (
              <Button leftSection={<IconCircleCheck size={16} />} onClick={() => setConfirming(true)}>
                {t('inspection.confirm')}
              </Button>
            )}
          </Group>
        </Group>
        {i.status === 'Draft' && <Alert color="gray">{t('inspection.notCompleted')}</Alert>}
        {i.confirmation && (
          <Alert color="green" icon={<IconCircleCheck size={18} />}>
            {t('inspection.confirmedBy', { name: i.confirmation.signerName, date: formatDateTime(i.confirmation.signedAt) })}
          </Alert>
        )}

        <Grid gap="lg">
          <Grid.Col span={{ base: 12, md: 4 }}>
            <Stack>
              <Card withBorder radius="md">
                <Title order={4}>{t('inspection.sketch')}</Title>
                <Text size="xs" c="dimmed" mb="sm">
                  {t('inspection.sketchHint')}
                </Text>
                <CarSketch damages={i.damages} selected={zone} onSelect={setZone} />
              </Card>
              <Card withBorder radius="md">
                <Title order={4} mb="xs">
                  {t('inspection.readings')}
                </Title>
                <SimpleGrid cols={2} spacing="xs">
                  <Text size="sm" c="dimmed">
                    {t('inspection.mileage')}
                  </Text>
                  <Text size="sm">{i.mileage != null ? `${i.mileage.toLocaleString()} km` : '—'}</Text>
                  <Text size="sm" c="dimmed">
                    {i.energySource === 'Battery' ? t('inspection.battery') : t('inspection.fuel')}
                  </Text>
                  <Text size="sm">{i.fuelLevelPercent != null ? `${i.fuelLevelPercent}%` : '—'}</Text>
                  <Text size="sm" c="dimmed">
                    {t('inspection.clean')}
                  </Text>
                  <Text size="sm">{i.isClean == null ? '—' : i.isClean ? t('inspection.cleanYes') : t('inspection.cleanNo')}</Text>
                  {i.drivenKm != null && (
                    <>
                      <Text size="sm" c="dimmed">
                        {t('inspection.driven')}
                      </Text>
                      <Text size="sm">{i.drivenKm} km</Text>
                    </>
                  )}
                  {i.missingFuelPercent != null && i.missingFuelPercent > 0 && (
                    <>
                      <Text size="sm" c="dimmed">
                        {t('inspection.missingFuel')}
                      </Text>
                      <Text size="sm">{i.missingFuelPercent}%</Text>
                    </>
                  )}
                </SimpleGrid>
                {i.notes && (
                  <Text size="sm" mt="xs" c="dimmed">
                    {i.notes}
                  </Text>
                )}
              </Card>
            </Stack>
          </Grid.Col>
          <Grid.Col span={{ base: 12, md: 8 }}>
            <Stack>
              <Card withBorder radius="md">
                <Group justify="space-between" mb="sm">
                  <Title order={4}>{zone ? t('inspection.zoneDamages', { zone: t(`zone.${zone}`) }) : t('inspection.damages')}</Title>
                  {zone && (
                    <Button size="compact-xs" variant="subtle" onClick={() => setZone(null)}>
                      {t('inspection.allZones')}
                    </Button>
                  )}
                </Group>
                <DamageList inspection={i} damages={damages} onPhoto={setPhoto} />
              </Card>
              <Card withBorder radius="md">
                <Title order={4} mb="xs">
                  {t('inspection.checklist')}
                </Title>
                {i.checklist.length === 0 ? (
                  <Empty title="—" />
                ) : (
                  <Table.ScrollContainer minWidth={400}>
                    <Table fz="sm" striped>
                      <Table.Tbody>
                        {i.checklist.map((item) => (
                          <Table.Tr key={item.code}>
                            <Table.Td>{item.label}</Table.Td>
                            <Table.Td>
                              <Badge size="sm" variant="light" color={item.result === 'Ok' ? 'green' : item.result === 'NotOk' ? 'red' : 'gray'}>
                                {t(`checklistResult.${item.result}`)}
                              </Badge>
                            </Table.Td>
                            <Table.Td c="dimmed">{item.note}</Table.Td>
                          </Table.Tr>
                        ))}
                      </Table.Tbody>
                    </Table>
                  </Table.ScrollContainer>
                )}
              </Card>
            </Stack>
          </Grid.Col>
        </Grid>
      </Stack>

      <OtpDialog
        opened={confirming}
        title={t('inspection.confirm')}
        description={t('inspection.confirmText')}
        onClose={() => setConfirming(false)}
        requestCode={(channel) => unwrap(api.client.POST('/api/inspections/{id}/confirmation/otp', { params: { path: { id: i.id } }, body: { channel } }))}
        confirmCode={async (challengeId, code) => {
          const confirmed = await unwrap(api.client.POST('/api/inspections/{id}/confirmation/sign', { params: { path: { id: i.id } }, body: { challengeId, code } }))
          queryClient.setQueryData(['inspections', id], confirmed)
          if (i.bookingId) void queryClient.invalidateQueries({ queryKey: bookingKeys.inspections(i.bookingId) })
          notifySuccess(t('inspection.confirmed'))
        }}
      />
      <Modal opened={photo != null} onClose={() => setPhoto(null)} size="xl" centered withCloseButton>
        {photo && <Image src={photo} alt="" radius="md" />}
      </Modal>
    </Container>
  )
}
