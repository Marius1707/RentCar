import { useState } from 'react'
import { useMutation, useQuery } from '@tanstack/react-query'
import { useTranslation } from 'react-i18next'
import {
  ActionIcon,
  Badge,
  Button,
  Card,
  CloseButton,
  Grid,
  Group,
  Image,
  Modal,
  NumberInput,
  SegmentedControl,
  SimpleGrid,
  Slider,
  Stack,
  Switch,
  Text,
  TextInput,
  Textarea,
  Title,
} from '@mantine/core'
import { useMediaQuery } from '@mantine/hooks'
import { IconAlertTriangle, IconCheck, IconTrash } from '@tabler/icons-react'
import { useApi } from '../../api/ApiProvider'
import { unwrap } from '../../api/http'
import type { DamageDto, VehicleZone } from '../../api/types'
import { AuthImage } from '../../components/AuthImage'
import { CarSketch } from '../../components/CarSketch'
import { ErrorAlert, notifySuccess, useNotifyError } from '../../components/feedback'
import { DAMAGE_TYPES, ZONE_COMPONENTS, type ChecklistResult, type DamageType, type InspectionDto, type VehicleComponent } from './common'
import { PhotoButton } from './components'

const RESULTS: ChecklistResult[] = ['Ok', 'NotOk', 'NotApplicable']
const LEVELS = [0, 25, 50, 75, 100]
const SEVERITY_COLORS = ['', 'teal', 'lime', 'yellow', 'orange', 'red']
const MAX_PHOTOS = 6

const photoPath = (inspectionId: string, damageId: string, index: number) => `/api/inspections/${inspectionId}/damages/${damageId}/photos/${index}`

/** Mileage (big field), fuel / battery level (quick buttons + slider), clean (switch), optional notes. */
function Readings({ inspection, defaultMileage, onSaved }: { inspection: InspectionDto; defaultMileage?: number; onSaved(i: InspectionDto): void }) {
  const { t } = useTranslation()
  const api = useApi()
  const [mileage, setMileage] = useState<number | string>(inspection.mileage ?? defaultMileage ?? '')
  const [level, setLevel] = useState(inspection.fuelLevelPercent ?? 100)
  const [clean, setClean] = useState(inspection.isClean ?? true)
  const [notes, setNotes] = useState(inspection.notes ?? '')
  const levelLabel = inspection.energySource === 'Battery' ? t('mech.editor.battery') : t('mech.editor.fuel')
  const save = useMutation({
    mutationFn: () =>
      unwrap(api.client.PUT('/api/inspections/{id}/readings', { params: { path: { id: inspection.id } }, body: { mileage: Number(mileage), fuelLevelPercent: level, isClean: clean, notes: notes.trim() || null } })),
    onSuccess: (i) => {
      onSaved(i)
      notifySuccess(t('op.common.saved'))
    },
  })

  return (
    <Card withBorder radius="md">
      <Title order={5} mb="sm">
        {t('mech.editor.readings')}
      </Title>
      <Grid gap="md" align="flex-end">
        <Grid.Col span={{ base: 12, sm: 6 }}>
          <NumberInput
            size="lg"
            label={t('op.handover.mileage')}
            description={defaultMileage != null && inspection.kind === 'Return' ? t('mech.editor.mileageAtPickup', { km: defaultMileage.toLocaleString() }) : undefined}
            value={mileage}
            onChange={setMileage}
            min={0}
            suffix=" km"
            thousandSeparator=" "
            inputMode="numeric"
            required
          />
        </Grid.Col>
        <Grid.Col span={{ base: 12, sm: 6 }}>
          <Switch size="lg" label={t('op.handover.clean')} checked={clean} onChange={(e) => setClean(e.currentTarget.checked)} />
        </Grid.Col>
        <Grid.Col span={12}>
          <Text size="sm" fw={500} mb={6}>
            {t('mech.editor.level', { label: levelLabel, value: level })}
          </Text>
          <SimpleGrid cols={5} spacing={6} mb="sm">
            {LEVELS.map((v) => (
              <Button key={v} size="md" variant={level === v ? 'filled' : 'default'} onClick={() => setLevel(v)} aria-label={`${levelLabel} ${v}%`}>
                {v === 0 ? t('mech.editor.empty') : v === 100 ? t('mech.editor.full') : `${v}%`}
              </Button>
            ))}
          </SimpleGrid>
          <Slider value={level} onChange={setLevel} step={5} size="lg" thumbSize={26} label={(v) => `${v}%`} aria-label={levelLabel} />
        </Grid.Col>
        <Grid.Col span={12}>
          <Textarea label={t('mech.editor.notesOptional')} value={notes} onChange={(e) => setNotes(e.currentTarget.value)} autosize minRows={1} />
        </Grid.Col>
      </Grid>
      {save.isError && <ErrorAlert error={save.error} />}
      <Button mt="md" size="lg" fullWidth onClick={() => save.mutate()} loading={save.isPending} disabled={mileage === ''}>
        {t('op.handover.saveReadings')}
      </Button>
    </Card>
  )
}

/** The checklist of the inspection kind: one big three-way switch per item, a short note when something is wrong. */
function Checklist({ inspection, onSaved }: { inspection: InspectionDto; onSaved(i: InspectionDto): void }) {
  const { t } = useTranslation()
  const api = useApi()
  const [answers, setAnswers] = useState<Record<string, ChecklistResult | null>>(() =>
    Object.fromEntries(inspection.checklist.map((c) => [c.code, c.result === 'NotChecked' ? null : (c.result as ChecklistResult)])),
  )
  const [notes, setNotes] = useState<Record<string, string>>(() => Object.fromEntries(inspection.checklist.map((c) => [c.code, c.note ?? ''])))
  const save = useMutation({
    mutationFn: () =>
      unwrap(
        api.client.PUT('/api/inspections/{id}/checklist', {
          params: { path: { id: inspection.id } },
          body: {
            items: Object.entries(answers)
              .filter(([, result]) => result != null)
              .map(([code, result]) => ({ code, result: result!, note: result === 'NotOk' ? notes[code]?.trim() || null : null })),
          },
        }),
      ),
    onSuccess: (i) => {
      onSaved(i)
      notifySuccess(t('op.common.saved'))
    },
  })
  if (inspection.checklist.length === 0) return null
  const unanswered = Object.values(answers).filter((a) => a == null).length
  const failed = Object.values(answers).filter((a) => a === 'NotOk').length

  return (
    <Card withBorder radius="md">
      <Group justify="space-between" mb={4}>
        <Title order={5}>{t('op.handover.checklist')}</Title>
        <Group gap={6}>
          {failed > 0 && <Badge color="red">{t('mech.inspections.checklistFailed', { count: failed })}</Badge>}
          {unanswered > 0 && <Badge color="gray">{t('mech.editor.notAnswered', { count: unanswered })}</Badge>}
        </Group>
      </Group>
      <Group justify="space-between" mb="sm" wrap="nowrap">
        <Text size="xs" c="dimmed">
          {t('mech.editor.checklistHint')}
        </Text>
        {unanswered > 0 && (
          <Button size="sm" variant="light" color="teal" onClick={() => setAnswers((a) => Object.fromEntries(Object.entries(a).map(([k, v]) => [k, v ?? 'Ok'])))}>
            {t('mech.editor.allOk')}
          </Button>
        )}
      </Group>
      <Stack gap="sm">
        {inspection.checklist.map((item) => (
          <div key={item.code} data-testid="checklist-item">
            <Text size="sm" fw={500} mb={4}>
              {item.label}
            </Text>
            <SegmentedControl
              size="md"
              fullWidth
              value={answers[item.code] ?? ''}
              onChange={(v) => setAnswers((a) => ({ ...a, [item.code]: v as ChecklistResult }))}
              data={RESULTS.map((r) => ({ value: r, label: t(`checklistResult.${r}`) }))}
              color={answers[item.code] === 'NotOk' ? 'red' : answers[item.code] === 'Ok' ? 'teal' : undefined}
              aria-label={item.label}
            />
            {answers[item.code] === 'NotOk' && (
              <TextInput mt={6} placeholder={t('mech.editor.whatIsWrong')} aria-label={t('mech.editor.whatIsWrong')} value={notes[item.code] ?? ''} onChange={(e) => {
                const value = e.currentTarget.value
                setNotes((n) => ({ ...n, [item.code]: value }))
              }} />
            )}
          </div>
        ))}
      </Stack>
      {save.isError && <ErrorAlert error={save.error} />}
      <Button mt="md" size="lg" fullWidth variant="light" onClick={() => save.mutate()} loading={save.isPending}>
        {t('op.handover.saveChecklist')}
      </Button>
    </Card>
  )
}

/** The form of one damage (opened from a component of the sketch): type, severity, optional text, photos from the camera. */
function DamageForm({ inspection, zone, component, onClose, onSaved }: { inspection: InspectionDto; zone: VehicleZone; component: VehicleComponent; onClose(): void; onSaved(i: InspectionDto): void }) {
  const { t } = useTranslation()
  const api = useApi()
  const [type, setType] = useState<DamageType>('Scratch')
  const [severity, setSeverity] = useState(2)
  const [description, setDescription] = useState('')
  const [photos, setPhotos] = useState<string[]>([])
  const autoText = `${t(`damageType.${type}`)} – ${t(`component.${component}`)}`
  const add = useMutation({
    mutationFn: () =>
      unwrap(
        api.client.POST('/api/inspections/{id}/damages', {
          params: { path: { id: inspection.id } },
          body: { zone, component, type, severity, description: description.trim() || autoText, photos: photos.length ? photos : null },
        }),
      ),
    onSuccess: (i) => {
      onSaved(i)
      notifySuccess(t('mech.editor.damageAdded'))
      onClose()
    },
  })

  return (
    <Stack>
      <div>
        <Text size="sm" fw={500} mb={4}>
          {t('mech.editor.type')}
        </Text>
        <SimpleGrid cols={{ base: 2, xs: 4 }} spacing={6}>
          {DAMAGE_TYPES.map((d) => (
            <Button key={d} size="lg" variant={type === d ? 'filled' : 'default'} onClick={() => setType(d)}>
              {t(`damageType.${d}`)}
            </Button>
          ))}
        </SimpleGrid>
      </div>
      <div>
        <Text size="sm" fw={500} mb={4}>
          {t('mech.editor.severity')}: {severity}/5 · {t(`mech.editor.severityHint.${severity}`)}
        </Text>
        <SimpleGrid cols={5} spacing={6}>
          {[1, 2, 3, 4, 5].map((v) => (
            <Button key={v} size="lg" color={SEVERITY_COLORS[v]} variant={severity === v ? 'filled' : 'light'} onClick={() => setSeverity(v)} aria-label={`${t('mech.editor.severity')} ${v}`}>
              {v}
            </Button>
          ))}
        </SimpleGrid>
        {severity >= 4 && (
          <Text size="xs" c="red" mt={4}>
            <IconAlertTriangle size={12} /> {t('mech.editor.severe')}
          </Text>
        )}
      </div>
      <TextInput
        size="md"
        label={t('mech.editor.descriptionOptional')}
        description={description.trim() ? undefined : t('mech.editor.descriptionAuto', { text: autoText })}
        value={description}
        onChange={(e) => setDescription(e.currentTarget.value)}
      />
      <div>
        <Group justify="space-between" mb={6}>
          <Text size="sm" fw={500}>
            {t('mech.editor.photos', { count: photos.length })}
          </Text>
          {photos.length < MAX_PHOTOS && <PhotoButton label={t('mech.editor.takePhoto')} onPhoto={(url) => setPhotos((p) => [...p, url])} />}
        </Group>
        {photos.length > 0 && (
          <SimpleGrid cols={{ base: 3, sm: 4 }} spacing={6}>
            {photos.map((url, i) => (
              <div key={i} style={{ position: 'relative' }}>
                <Image src={url} alt="" radius="sm" h={80} fit="cover" />
                <CloseButton size="sm" variant="filled" style={{ position: 'absolute', top: 2, right: 2 }} onClick={() => setPhotos((p) => p.filter((_, j) => j !== i))} aria-label={t('mech.editor.removePhoto')} />
              </div>
            ))}
          </SimpleGrid>
        )}
      </div>
      {add.isError && <ErrorAlert error={add.error} />}
      <Button size="lg" fullWidth onClick={() => add.mutate()} loading={add.isPending} data-testid="save-damage">
        {t('mech.editor.saveDamage')}
      </Button>
    </Stack>
  )
}

/** Damages recorded at pickup: on a return, the inspector marks the ones still there (they are then not "new"). */
function PickupDamages({ inspection, onSaved }: { inspection: InspectionDto; onSaved(i: InspectionDto): void }) {
  const { t } = useTranslation()
  const api = useApi()
  const notifyError = useNotifyError()
  const pickupId = inspection.pickupInspectionId!
  const pickup = useQuery({
    queryKey: ['mech', 'inspection', pickupId],
    queryFn: () => unwrap(api.client.GET('/api/inspections/{id}', { params: { path: { id: pickupId } } })),
  })
  const mark = useMutation({
    mutationFn: (d: DamageDto) =>
      unwrap(
        api.client.POST('/api/inspections/{id}/damages', {
          params: { path: { id: inspection.id } },
          body: { zone: d.zone, component: d.component, type: d.type, severity: d.severity, description: d.description, photos: null },
        }),
      ),
    onSuccess: onSaved,
    onError: notifyError,
  })
  const damages = pickup.data?.damages ?? []
  if (damages.length === 0) return null
  const isMarked = (d: DamageDto) => inspection.damages.some((x) => x.zone === d.zone && x.component === d.component && x.type === d.type)
  const editable = inspection.status === 'Draft'

  return (
    <Card withBorder radius="md">
      <Title order={5}>{t('mech.editor.pickupDamages', { count: damages.length })}</Title>
      <Text size="xs" c="dimmed" mb="sm">
        {t('mech.editor.pickupHint')}
      </Text>
      <Stack gap="xs">
        {damages.map((d) => (
          <Group key={d.id} justify="space-between" wrap="nowrap" data-testid="pickup-damage">
            <Group gap="sm" wrap="nowrap">
              {d.photoCount > 0 && <AuthImage path={photoPath(pickupId, d.id, 0)} alt={d.description} w={56} h={56} />}
              <div>
                <Text size="sm" fw={600}>
                  {t(`zone.${d.zone}`)} · {t(`component.${d.component}`)}
                </Text>
                <Text size="xs" c="dimmed">
                  {t(`damageType.${d.type}`)} · {t('inspection.severity', { value: d.severity })} · {d.description}
                </Text>
              </div>
            </Group>
            {isMarked(d) ? (
              <Badge color="teal" leftSection={<IconCheck size={12} />}>
                {t('mech.editor.marked')}
              </Badge>
            ) : (
              editable && (
                <Button size="md" variant="light" onClick={() => mark.mutate(d)} loading={mark.isPending && mark.variables?.id === d.id}>
                  {t('mech.editor.stillThere')}
                </Button>
              )
            )}
          </Group>
        ))}
      </Stack>
    </Card>
  )
}

/** The sketch: tap a zone → its components as big buttons → tap one → the damage form. Below, the damages with photos. */
function Damages({ inspection, title, onSaved }: { inspection: InspectionDto; title: string; onSaved(i: InspectionDto): void }) {
  const { t } = useTranslation()
  const api = useApi()
  const notifyError = useNotifyError()
  const phone = useMediaQuery('(max-width: 36em)')
  const [zone, setZone] = useState<VehicleZone | null>(null)
  const [component, setComponent] = useState<VehicleComponent | null>(null)
  const editable = inspection.status === 'Draft'

  const remove = useMutation({
    mutationFn: (damageId: string) => unwrap(api.client.DELETE('/api/inspections/{id}/damages/{damageId}', { params: { path: { id: inspection.id, damageId } } })),
    onSuccess: onSaved,
    onError: notifyError,
  })
  const photo = useMutation({
    mutationFn: ({ damage, dataUrl }: { damage: DamageDto; dataUrl: string }) =>
      unwrap(api.client.POST('/api/inspections/{id}/damages/{damageId}/photos', { params: { path: { id: inspection.id, damageId: damage.id } }, body: { imageBase64: dataUrl } })),
    onSuccess: (i) => {
      onSaved(i)
      notifySuccess(t('op.takeBack.photoAdded'))
    },
    onError: notifyError,
  })

  const shown = zone ? inspection.damages.filter((d) => d.zone === zone) : inspection.damages
  const countOn = (c: VehicleComponent) => inspection.damages.filter((d) => d.zone === zone && d.component === c).length

  return (
    <Card withBorder radius="md">
      <Title order={5} mb={4}>
        {title}
      </Title>
      {inspection.kind === 'Pickup' && editable && (
        <Text size="xs" c="dimmed" mb="sm">
          {t('mech.editor.pickupKindHint')}
        </Text>
      )}
      <Grid gap="lg">
        <Grid.Col span={{ base: 12, sm: 5 }}>
          <CarSketch damages={inspection.damages} selected={zone} onSelect={(z) => (setZone(z), setComponent(null))} />
          <Text size="xs" c="dimmed" ta="center" mt={4}>
            {editable ? t('mech.editor.tapZone') : t('inspection.sketchHint')}
          </Text>
        </Grid.Col>
        <Grid.Col span={{ base: 12, sm: 7 }}>
          <Stack gap="sm">
            {editable && zone && (
              <div>
                <Text size="sm" fw={600} mb={6}>
                  {t('mech.editor.components', { zone: t(`zone.${zone}`) })}
                </Text>
                <SimpleGrid cols={{ base: 2, md: 3 }} spacing={6}>
                  {ZONE_COMPONENTS[zone].map((c) => (
                    <Button
                      key={c}
                      size="md"
                      h={52}
                      variant="default"
                      onClick={() => setComponent(c)}
                      rightSection={countOn(c) > 0 ? <Badge size="sm" color="orange">{countOn(c)}</Badge> : undefined}
                      styles={{ label: { whiteSpace: 'normal', lineHeight: 1.15 } }}
                    >
                      {t(`component.${c}`)}
                    </Button>
                  ))}
                </SimpleGrid>
              </div>
            )}
            <Text size="sm" fw={600}>
              {zone ? t('mech.editor.zoneDamages', { zone: t(`zone.${zone}`), count: shown.length }) : t('mech.editor.allDamages', { count: shown.length })}
            </Text>
            {shown.length === 0 && (
              <Text size="sm" c="dimmed">
                {t('inspection.noDamages')}
              </Text>
            )}
            {shown.map((d) => (
              <Card key={d.id} withBorder padding="xs" radius="sm" data-testid="damage-row">
                <Group justify="space-between" wrap="nowrap" align="flex-start">
                  <div style={{ minWidth: 0 }}>
                    <Group gap={6}>
                      <Text size="sm" fw={600}>
                        {t(`zone.${d.zone}`)} · {t(`component.${d.component}`)}
                      </Text>
                      {d.isNew && <Badge size="xs" color="orange">{t('inspection.newDamage')}</Badge>}
                      {inspection.status !== 'Draft' && inspection.kind === 'Return' && !d.isNew && <Badge size="xs" color="gray">{t('mech.editor.preExisting')}</Badge>}
                    </Group>
                    <Text size="xs">
                      {t(`damageType.${d.type}`)} · {t('inspection.severity', { value: d.severity })} · {d.description}
                    </Text>
                    <Group gap={4} mt={4}>
                      {Array.from({ length: Math.min(d.photoCount, 4) }, (_, i) => (
                        <AuthImage key={i} path={photoPath(inspection.id, d.id, i)} alt={d.description} w={52} h={52} />
                      ))}
                      <Text size="xs" c="dimmed">
                        {t('inspection.photos', { count: d.photoCount })}
                      </Text>
                    </Group>
                  </div>
                  {editable && (
                    <Stack gap={4} align="flex-end">
                      <PhotoButton onPhoto={(dataUrl) => photo.mutate({ damage: d, dataUrl })} loading={photo.isPending && photo.variables?.damage.id === d.id} label={t('mech.editor.takePhoto')} />
                      <ActionIcon size="lg" variant="subtle" color="red" onClick={() => remove.mutate(d.id)} aria-label={t('op.takeBack.removeDamage')}>
                        <IconTrash size={18} />
                      </ActionIcon>
                    </Stack>
                  )}
                </Group>
              </Card>
            ))}
          </Stack>
        </Grid.Col>
      </Grid>
      <Modal
        opened={!!zone && !!component}
        onClose={() => setComponent(null)}
        fullScreen={phone}
        size="lg"
        title={zone && component ? t('mech.editor.newDamageTitle', { zone: t(`zone.${zone}`), component: t(`component.${component}`) }) : ''}
      >
        {zone && component && <DamageForm inspection={inspection} zone={zone} component={component} onClose={() => setComponent(null)} onSaved={onSaved} />}
      </Modal>
    </Card>
  )
}

/** The whole inspection (operator's wizards and mechanic's tablet): readings, checklist, damages with photos, and "complete". */
export function InspectionEditor({
  inspection,
  defaultMileage,
  damagesTitle,
  completeLabel,
  onChange,
}: {
  inspection: InspectionDto
  defaultMileage?: number
  damagesTitle: string
  completeLabel: string
  onChange(i: InspectionDto): void
}) {
  const api = useApi()
  const complete = useMutation({
    mutationFn: () => unwrap(api.client.POST('/api/inspections/{id}/complete', { params: { path: { id: inspection.id } } })),
    onSuccess: onChange,
  })
  const draft = inspection.status === 'Draft'

  return (
    <Stack>
      {draft && <Readings inspection={inspection} defaultMileage={defaultMileage} onSaved={onChange} />}
      {draft && <Checklist inspection={inspection} onSaved={onChange} />}
      {inspection.kind === 'Return' && inspection.pickupInspectionId && <PickupDamages inspection={inspection} onSaved={onChange} />}
      <Damages inspection={inspection} title={damagesTitle} onSaved={onChange} />
      {draft && (
        <>
          {complete.isError && <ErrorAlert error={complete.error} />}
          <Button size="xl" fullWidth onClick={() => complete.mutate()} loading={complete.isPending} disabled={inspection.mileage == null} data-testid="complete-inspection">
            {completeLabel}
          </Button>
        </>
      )}
    </Stack>
  )
}
