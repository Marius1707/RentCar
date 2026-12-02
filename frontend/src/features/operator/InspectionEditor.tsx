import { useState } from 'react'
import { useMutation } from '@tanstack/react-query'
import { useTranslation } from 'react-i18next'
import { ActionIcon, Badge, Button, Card, Checkbox, Grid, Group, NumberInput, SegmentedControl, Select, Slider, Stack, Table, Text, Textarea, Title } from '@mantine/core'
import { IconTrash } from '@tabler/icons-react'
import { useApi } from '../../api/ApiProvider'
import { unwrap } from '../../api/http'
import type { DamageDto, VehicleZone } from '../../api/types'
import { ZONES } from '../../api/types'
import { CarSketch } from '../../components/CarSketch'
import { ErrorAlert, notifySuccess, useNotifyError } from '../../components/feedback'
import { DAMAGE_TYPES, ZONE_COMPONENTS, type ChecklistResult, type DamageType, type InspectionDto, type VehicleComponent } from './common'
import { PhotoButton } from './components'

const RESULTS: ChecklistResult[] = ['Ok', 'NotOk', 'NotApplicable']

function Readings({ inspection, defaultMileage, onSaved }: { inspection: InspectionDto; defaultMileage?: number; onSaved(i: InspectionDto): void }) {
  const { t } = useTranslation()
  const api = useApi()
  const [mileage, setMileage] = useState<number | string>(inspection.mileage ?? defaultMileage ?? '')
  const [fuel, setFuel] = useState(inspection.fuelLevelPercent ?? 100)
  const [clean, setClean] = useState(inspection.isClean ?? true)
  const [notes, setNotes] = useState(inspection.notes ?? '')
  const save = useMutation({
    mutationFn: () =>
      unwrap(api.client.PUT('/api/inspections/{id}/readings', { params: { path: { id: inspection.id } }, body: { mileage: Number(mileage), fuelLevelPercent: fuel, isClean: clean, notes: notes || null } })),
    onSuccess: (i) => {
      onSaved(i)
      notifySuccess(t('op.common.saved'))
    },
  })

  return (
    <Card withBorder radius="md">
      <Title order={5} mb="sm">
        {t('op.handover.readings')}
      </Title>
      <Grid align="flex-end">
        <Grid.Col span={{ base: 12, sm: 4 }}>
          <NumberInput label={t('op.handover.mileage')} value={mileage} onChange={setMileage} min={0} suffix=" km" thousandSeparator=" " required />
        </Grid.Col>
        <Grid.Col span={{ base: 12, sm: 5 }}>
          <Text size="sm" fw={500} mb={4}>
            {t('op.handover.fuel')}: {fuel}%
          </Text>
          <Slider value={fuel} onChange={setFuel} step={5} marks={[{ value: 0 }, { value: 25 }, { value: 50 }, { value: 75 }, { value: 100 }]} aria-label={t('op.handover.fuel')} />
        </Grid.Col>
        <Grid.Col span={{ base: 12, sm: 3 }}>
          <Checkbox label={t('op.handover.clean')} checked={clean} onChange={(e) => setClean(e.currentTarget.checked)} />
        </Grid.Col>
        <Grid.Col span={12}>
          <Textarea label={t('op.handover.notes')} value={notes} onChange={(e) => setNotes(e.currentTarget.value)} autosize minRows={1} />
        </Grid.Col>
      </Grid>
      {save.isError && <ErrorAlert error={save.error} />}
      <Group justify="flex-end" mt="sm">
        <Button onClick={() => save.mutate()} loading={save.isPending} disabled={mileage === ''}>
          {t('op.handover.saveReadings')}
        </Button>
      </Group>
    </Card>
  )
}

function Checklist({ inspection, onSaved }: { inspection: InspectionDto; onSaved(i: InspectionDto): void }) {
  const { t } = useTranslation()
  const api = useApi()
  const [answers, setAnswers] = useState<Record<string, ChecklistResult>>(() =>
    Object.fromEntries(inspection.checklist.map((c) => [c.code, (c.result === "NotChecked" ? "Ok" : c.result) as ChecklistResult])) as Record<string, ChecklistResult>,
  )
  const save = useMutation({
    mutationFn: () =>
      unwrap(
        api.client.PUT('/api/inspections/{id}/checklist', {
          params: { path: { id: inspection.id } },
          body: { items: Object.entries(answers).map(([code, result]) => ({ code, result, note: null })) },
        }),
      ),
    onSuccess: (i) => {
      onSaved(i)
      notifySuccess(t('op.common.saved'))
    },
  })
  if (inspection.checklist.length === 0) return null

  return (
    <Card withBorder radius="md">
      <Title order={5} mb="sm">
        {t('op.handover.checklist')}
      </Title>
      <Table.ScrollContainer minWidth={480}>
        <Table fz="sm" verticalSpacing={4}>
          <Table.Tbody>
            {inspection.checklist.map((item) => (
              <Table.Tr key={item.code}>
                <Table.Td>{item.label}</Table.Td>
                <Table.Td w={290}>
                  <SegmentedControl
                    size="xs"
                    fullWidth
                    value={answers[item.code]}
                    onChange={(v) => setAnswers((a) => ({ ...a, [item.code]: v as ChecklistResult }))}
                    data={RESULTS.map((r) => ({ value: r, label: t(`checklistResult.${r}`) }))}
                    aria-label={item.label}
                  />
                </Table.Td>
              </Table.Tr>
            ))}
          </Table.Tbody>
        </Table>
      </Table.ScrollContainer>
      {save.isError && <ErrorAlert error={save.error} />}
      <Group justify="flex-end" mt="sm">
        <Button variant="light" onClick={() => save.mutate()} loading={save.isPending}>
          {t('op.handover.saveChecklist')}
        </Button>
      </Group>
    </Card>
  )
}

/** Damages on the sketch: add one (zone → component → type → severity → description), photos from the camera, remove. */
function Damages({ inspection, title, onSaved }: { inspection: InspectionDto; title: string; onSaved(i: InspectionDto): void }) {
  const { t } = useTranslation()
  const api = useApi()
  const notifyError = useNotifyError()
  const [zone, setZone] = useState<VehicleZone | null>(null)
  const [component, setComponent] = useState<VehicleComponent | null>(null)
  const [type, setType] = useState<DamageType>('Scratch')
  const [severity, setSeverity] = useState(2)
  const [description, setDescription] = useState('')
  const editable = inspection.status === 'Draft'

  const add = useMutation({
    mutationFn: () =>
      unwrap(
        api.client.POST('/api/inspections/{id}/damages', {
          params: { path: { id: inspection.id } },
          body: { zone: zone!, component: component!, type, severity, description: description.trim(), photos: null },
        }),
      ),
    onSuccess: (i) => {
      onSaved(i)
      setComponent(null)
      setDescription('')
    },
  })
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

  return (
    <Card withBorder radius="md">
      <Title order={5} mb="sm">
        {title}
      </Title>
      <Grid gap="lg">
        <Grid.Col span={{ base: 12, sm: 5 }}>
          <CarSketch damages={inspection.damages} selected={zone} onSelect={(z) => (setZone(z), setComponent(null))} />
          <Text size="xs" c="dimmed" ta="center" mt={4}>
            {t('inspection.sketchHint')}
          </Text>
        </Grid.Col>
        <Grid.Col span={{ base: 12, sm: 7 }}>
          <Stack gap="xs">
            {shown.length === 0 && (
              <Text size="sm" c="dimmed">
                {t('inspection.noDamages')}
              </Text>
            )}
            {shown.map((d) => (
              <Card key={d.id} withBorder padding="xs" radius="sm" data-testid="damage-row">
                <Group justify="space-between" wrap="nowrap" align="flex-start">
                  <div>
                    <Group gap={6}>
                      <Text size="sm" fw={600}>
                        {t(`zone.${d.zone}`)} · {t(`component.${d.component}`)}
                      </Text>
                      {d.isNew && <Badge size="xs" color="orange">{t('inspection.newDamage')}</Badge>}
                    </Group>
                    <Text size="xs">
                      {t(`damageType.${d.type}`)} · {t('inspection.severity', { value: d.severity })} · {d.description}
                    </Text>
                    <Text size="xs" c="dimmed">
                      {t('inspection.photos', { count: d.photoCount })}
                    </Text>
                  </div>
                  {editable && (
                    <Group gap={4} wrap="nowrap">
                      <PhotoButton onPhoto={(dataUrl) => photo.mutate({ damage: d, dataUrl })} loading={photo.isPending && photo.variables?.damage.id === d.id} />
                      <ActionIcon variant="subtle" color="red" onClick={() => remove.mutate(d.id)} aria-label={t('op.takeBack.removeDamage')}>
                        <IconTrash size={16} />
                      </ActionIcon>
                    </Group>
                  )}
                </Group>
              </Card>
            ))}

            {editable && (
              <Card withBorder padding="sm" radius="sm" bg="var(--mantine-color-default-hover)">
                <Text size="sm" fw={600} mb={6}>
                  {t('op.takeBack.addDamage')}
                </Text>
                <Grid gap="xs">
                  <Grid.Col span={6}>
                    <Select label={t('op.takeBack.zone')} data={ZONES.map((z) => ({ value: z, label: t(`zone.${z}`) }))} value={zone} onChange={(v) => (setZone(v as VehicleZone | null), setComponent(null))} />
                  </Grid.Col>
                  <Grid.Col span={6}>
                    <Select
                      label={t('op.takeBack.component')}
                      data={(zone ? ZONE_COMPONENTS[zone] : []).map((c) => ({ value: c, label: t(`component.${c}`) }))}
                      value={component}
                      onChange={(v) => setComponent(v as VehicleComponent | null)}
                      disabled={!zone}
                    />
                  </Grid.Col>
                  <Grid.Col span={6}>
                    <Select label={t('op.takeBack.type')} data={DAMAGE_TYPES.map((d) => ({ value: d, label: t(`damageType.${d}`) }))} value={type} onChange={(v) => setType((v as DamageType) ?? 'Scratch')} allowDeselect={false} />
                  </Grid.Col>
                  <Grid.Col span={6}>
                    <Text size="sm" fw={500}>
                      {t('op.takeBack.severity')}: {severity}/5
                    </Text>
                    <Slider min={1} max={5} step={1} value={severity} onChange={setSeverity} marks={[1, 2, 3, 4, 5].map((v) => ({ value: v, label: String(v) }))} mb="md" aria-label={t('op.takeBack.severity')} />
                  </Grid.Col>
                  <Grid.Col span={12}>
                    <Textarea label={t('op.takeBack.description')} value={description} onChange={(e) => setDescription(e.currentTarget.value)} autosize minRows={1} />
                  </Grid.Col>
                </Grid>
                {add.isError && <ErrorAlert error={add.error} />}
                <Group justify="flex-end" mt="xs">
                  <Button size="xs" onClick={() => add.mutate()} loading={add.isPending} disabled={!zone || !component || !description.trim()}>
                    {t('op.takeBack.addDamage')}
                  </Button>
                </Group>
              </Card>
            )}
          </Stack>
        </Grid.Col>
      </Grid>
    </Card>
  )
}

/** The whole inspection of a wizard step: readings, checklist, damages with photos, and "complete". */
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
      <Damages inspection={inspection} title={damagesTitle} onSaved={onChange} />
      {draft && (
        <>
          {complete.isError && <ErrorAlert error={complete.error} />}
          <Group justify="flex-end">
            <Button size="md" onClick={() => complete.mutate()} loading={complete.isPending} disabled={inspection.mileage == null} data-testid="complete-inspection">
              {completeLabel}
            </Button>
          </Group>
        </>
      )}
    </Stack>
  )
}
