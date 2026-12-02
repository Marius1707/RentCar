import { useEffect, useRef, useState } from 'react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { useTranslation } from 'react-i18next'
import { ActionIcon, Alert, Badge, Button, Card, Checkbox, Grid, Group, Modal, NumberInput, Paper, SimpleGrid, Skeleton, Stack, Table, Tabs, Text, TextInput, Textarea, Title, Tooltip } from '@mantine/core'
import { TimeInput } from '@mantine/dates'
import { IconPencil, IconPlus, IconTrash } from '@tabler/icons-react'
import { useApi } from '../../api/ApiProvider'
import { unwrap } from '../../api/http'
import type { components } from '../../api/schema'
import { ErrorAlert, notifySuccess, useNotifyError } from '../../components/feedback'
import { opKeys, useOperatorPartner, type LocationDto, type LocationRequest } from './common'

type Day = components['schemas']['DayOfWeek']
const DAYS: Day[] = ['Monday', 'Tuesday', 'Wednesday', 'Thursday', 'Friday', 'Saturday', 'Sunday']

const emptyLocation = (): LocationRequest => ({
  name: '',
  address: '',
  city: '',
  country: 'MD',
  phone: null,
  latitude: null,
  longitude: null,
  isActive: true,
  openingHours: DAYS.filter((d) => d !== 'Sunday').map((day) => ({ day, opens: '09:00:00', closes: '18:00:00' })),
})

function LocationForm({ value, onChange }: { value: LocationRequest; onChange(v: LocationRequest): void }) {
  const { t } = useTranslation()
  const hours = value.openingHours ?? []
  const setDay = (day: Day, patch: { opens?: string; closes?: string } | null) => {
    const others = hours.filter((h) => h.day !== day)
    const current = hours.find((h) => h.day === day) ?? { day, opens: '09:00:00', closes: '18:00:00' }
    onChange({ ...value, openingHours: patch === null ? others : [...others, { ...current, ...patch }] })
  }
  return (
    <Stack>
      <SimpleGrid cols={{ base: 1, sm: 2 }}>
        <TextInput label={t('op.company.name')} value={value.name} onChange={(e) => onChange({ ...value, name: e.currentTarget.value })} required />
        <TextInput label={t('op.company.address')} value={value.address} onChange={(e) => onChange({ ...value, address: e.currentTarget.value })} required />
        <TextInput label={t('op.company.city')} value={value.city} onChange={(e) => onChange({ ...value, city: e.currentTarget.value })} required />
        <TextInput label={t('op.company.country')} value={value.country} onChange={(e) => onChange({ ...value, country: e.currentTarget.value })} maxLength={2} />
        <TextInput label={t('op.company.phone')} value={value.phone ?? ''} onChange={(e) => onChange({ ...value, phone: e.currentTarget.value || null })} />
        <Checkbox label={t('op.common.active')} checked={value.isActive} onChange={(e) => onChange({ ...value, isActive: e.currentTarget.checked })} mt="lg" />
        <NumberInput label={t('op.company.latitude')} value={value.latitude ?? ''} decimalScale={6} onChange={(v) => onChange({ ...value, latitude: v === '' ? null : Number(v) })} />
        <NumberInput label={t('op.company.longitude')} value={value.longitude ?? ''} decimalScale={6} onChange={(v) => onChange({ ...value, longitude: v === '' ? null : Number(v) })} />
      </SimpleGrid>
      <Text fw={600} size="sm">
        {t('op.company.hours')}
      </Text>
      <Stack gap={4}>
        {DAYS.map((day) => {
          const h = hours.find((x) => x.day === day)
          return (
            <Group key={day} wrap="nowrap">
              <Checkbox w={150} label={t(`op.company.dayName.${day}`)} checked={!!h} onChange={(e) => setDay(day, e.currentTarget.checked ? {} : null)} />
              {h ? (
                <>
                  <TimeInput aria-label={`${t('op.company.opens')} ${day}`} value={h.opens.slice(0, 5)} onChange={(e) => setDay(day, { opens: `${e.currentTarget.value}:00` })} w={110} />
                  <TimeInput aria-label={`${t('op.company.closes')} ${day}`} value={h.closes.slice(0, 5)} onChange={(e) => setDay(day, { closes: `${e.currentTarget.value}:00` })} w={110} />
                </>
              ) : (
                <Text size="sm" c="dimmed">
                  {t('op.company.closed')}
                </Text>
              )}
            </Group>
          )
        })}
      </Stack>
    </Stack>
  )
}

function Locations({ partnerId }: { partnerId: string }) {
  const { t } = useTranslation()
  const api = useApi()
  const queryClient = useQueryClient()
  const notifyError = useNotifyError()
  const path = { params: { path: { partnerId } } }
  const locations = useQuery({ queryKey: opKeys.locations(partnerId), queryFn: () => unwrap(api.client.GET('/api/partners/{partnerId}/locations', path)) })
  const [editing, setEditing] = useState<{ id: string | null; body: LocationRequest } | null>(null)
  const save = useMutation({
    mutationFn: () =>
      editing!.id
        ? unwrap(api.client.PUT('/api/partners/{partnerId}/locations/{locationId}', { params: { path: { partnerId, locationId: editing!.id } }, body: editing!.body }))
        : unwrap(api.client.POST('/api/partners/{partnerId}/locations', { ...path, body: editing!.body })),
    onSuccess: () => {
      notifySuccess(t('op.common.saved'))
      setEditing(null)
      void queryClient.invalidateQueries({ queryKey: opKeys.locations(partnerId) })
    },
  })
  const remove = useMutation({
    mutationFn: (id: string) => unwrap(api.client.DELETE('/api/partners/{partnerId}/locations/{locationId}', { params: { path: { partnerId, locationId: id } } })),
    onSuccess: () => {
      notifySuccess(t('op.common.deleted'))
      void queryClient.invalidateQueries({ queryKey: opKeys.locations(partnerId) })
    },
    onError: notifyError,
  })
  const toRequest = (l: LocationDto): LocationRequest => ({ name: l.name, address: l.address, city: l.city, country: l.country, phone: l.phone, latitude: l.latitude, longitude: l.longitude, isActive: l.isActive, openingHours: l.openingHours })

  return (
    <Stack>
      <Group>
        <Button leftSection={<IconPlus size={16} />} onClick={() => setEditing({ id: null, body: emptyLocation() })}>
          {t('op.company.addLocation')}
        </Button>
      </Group>
      {locations.isError ? (
        <ErrorAlert error={locations.error} onRetry={() => locations.refetch()} />
      ) : locations.isPending ? (
        <Skeleton h={160} />
      ) : (
        <Table.ScrollContainer minWidth={640}>
          <Table striped fz="sm">
            <Table.Tbody>
              {locations.data.map((l) => (
                <Table.Tr key={l.id}>
                  <Table.Td fw={600}>{l.name}</Table.Td>
                  <Table.Td>
                    {l.address}, {l.city}
                  </Table.Td>
                  <Table.Td>{l.phone}</Table.Td>
                  <Table.Td>
                    <Badge variant="light" color={l.isActive ? 'green' : 'gray'}>
                      {l.isActive ? t('op.common.active') : t('op.common.inactive')}
                    </Badge>
                  </Table.Td>
                  <Table.Td>
                    <Group gap={4} justify="flex-end" wrap="nowrap">
                      <ActionIcon variant="subtle" onClick={() => setEditing({ id: l.id, body: toRequest(l) })} aria-label={t('op.common.edit')}>
                        <IconPencil size={16} />
                      </ActionIcon>
                      <ActionIcon variant="subtle" color="red" onClick={() => remove.mutate(l.id)} aria-label={t('op.common.delete')}>
                        <IconTrash size={16} />
                      </ActionIcon>
                    </Group>
                  </Table.Td>
                </Table.Tr>
              ))}
            </Table.Tbody>
          </Table>
        </Table.ScrollContainer>
      )}
      <Modal opened={editing != null} onClose={() => (save.reset(), setEditing(null))} title={editing?.id ? t('op.common.edit') : t('op.company.addLocation')} size="lg" centered>
        {editing && (
          <Stack>
            <LocationForm value={editing.body} onChange={(body) => setEditing({ ...editing, body })} />
            {save.isError && <ErrorAlert error={save.error} />}
            <Group justify="flex-end">
              <Button onClick={() => save.mutate()} loading={save.isPending} disabled={!editing.body.name || !editing.body.address || !editing.body.city}>
                {t('op.common.save')}
              </Button>
            </Group>
          </Stack>
        )}
      </Modal>
    </Stack>
  )
}

/** Sample values for the preview; unknown placeholders are shown as [Name]. */
const SAMPLE: Record<string, string> = {
  ContractNumber: 'CTR-2026-000123',
  ContractDate: '02.12.2026',
  CompanyName: 'AutoRent Demo SRL',
  CompanyIdno: '1012600012345',
  CompanyEmail: 'office@autorent.md',
  CompanyPhone: '+373 22 200 300',
  CustomerName: 'Maria Popa',
  CustomerEmail: 'maria.popa@example.md',
  Vehicle: 'Skoda Octavia',
  RegistrationNumber: 'CAB 123',
  VehicleClass: 'Compact',
  PickupAt: '05.12.2026 10:00',
  ReturnAt: '08.12.2026 10:00',
  PickupLocation: 'Chișinău Centru',
  ReturnLocation: 'Chișinău Aeroport',
  Total: '1 500,00',
  Deposit: '3 000,00',
  Currency: 'MDL',
  Extras: 'GPS, scaun copil',
  CorporateName: 'Agrologistic SRL',
  CorporateIdno: '1003600099999',
  FrameworkContractNumber: 'CC-2026-007',
}

export function fillTemplate(text: string, placeholders: string[]): string {
  return text.replace(/\{\{\s*(\w+)\s*\}\}/g, (match, name: string) => (placeholders.includes(name) ? SAMPLE[name] ?? `[${name}]` : match))
}

function TemplateEditor({ partnerId }: { partnerId: string }) {
  const { t } = useTranslation()
  const api = useApi()
  const queryClient = useQueryClient()
  const path = { params: { path: { partnerId } } }
  const template = useQuery({ queryKey: ['op', 'template', partnerId], queryFn: () => unwrap(api.client.GET('/api/contracts/partners/{partnerId}/template', path)) })
  const placeholders = useQuery({ queryKey: ['op', 'placeholders'], queryFn: () => unwrap(api.client.GET('/api/contracts/template-placeholders')), staleTime: Infinity })
  const [draft, setDraft] = useState<{ title: string; body: string; corporateClause: string } | null>(null)
  const [target, setTarget] = useState<'body' | 'corporateClause'>('body')
  const bodyRef = useRef<HTMLTextAreaElement>(null)
  const clauseRef = useRef<HTMLTextAreaElement>(null)
  useEffect(() => {
    if (template.data) setDraft({ title: template.data.title, body: template.data.body, corporateClause: template.data.corporateClause })
  }, [template.data])
  const save = useMutation({
    mutationFn: () => unwrap(api.client.PUT('/api/contracts/partners/{partnerId}/template', { ...path, body: draft! })),
    onSuccess: (saved) => {
      queryClient.setQueryData(['op', 'template', partnerId], saved)
      notifySuccess(t('op.common.saved'))
    },
  })

  if (template.isError) return <ErrorAlert error={template.error} onRetry={() => template.refetch()} />
  if (!draft) return <Skeleton h={300} />
  const names = (placeholders.data ?? []).map((p) => p.name)

  const insert = (name: string) => {
    const el = target === 'body' ? bodyRef.current : clauseRef.current
    const text = draft[target]
    const at = el?.selectionStart ?? text.length
    const token = `{{${name}}}`
    setDraft({ ...draft, [target]: text.slice(0, at) + token + text.slice(el?.selectionEnd ?? at) })
    requestAnimationFrame(() => {
      el?.focus()
      el?.setSelectionRange(at + token.length, at + token.length)
    })
  }

  return (
    <Grid gap="lg">
      <Grid.Col span={{ base: 12, lg: 7 }}>
        <Stack>
          {template.data?.isDefault && <Alert variant="light">{t('op.company.defaultTemplate')}</Alert>}
          <TextInput label={t('op.company.templateTitle')} value={draft.title} onChange={(e) => setDraft({ ...draft, title: e.currentTarget.value })} />
          <Textarea ref={bodyRef} label={t('op.company.templateBody')} value={draft.body} onChange={(e) => setDraft({ ...draft, body: e.currentTarget.value })} onFocus={() => setTarget('body')} autosize minRows={10} maxRows={22} />
          <Textarea ref={clauseRef} label={t('op.company.corporateClause')} value={draft.corporateClause} onChange={(e) => setDraft({ ...draft, corporateClause: e.currentTarget.value })} onFocus={() => setTarget('corporateClause')} autosize minRows={3} />
          <Card withBorder radius="md">
            <Text size="sm" fw={600} mb="xs">
              {t('op.company.placeholders')}
            </Text>
            <Group gap={6}>
              {(placeholders.data ?? []).map((p) => (
                <Tooltip key={p.name} label={p.description} withArrow multiline maw={260}>
                  <Badge component="button" variant="outline" style={{ cursor: 'pointer', textTransform: 'none' }} onClick={() => insert(p.name)}>
                    {`{{${p.name}}}`}
                  </Badge>
                </Tooltip>
              ))}
            </Group>
          </Card>
          {save.isError && <ErrorAlert error={save.error} />}
          <Group>
            <Button onClick={() => save.mutate()} loading={save.isPending}>
              {t('op.common.save')}
            </Button>
          </Group>
        </Stack>
      </Grid.Col>
      <Grid.Col span={{ base: 12, lg: 5 }}>
        <Paper withBorder p="md" radius="md" data-testid="template-preview">
          <Text size="xs" c="dimmed" mb="xs">
            {t('op.company.preview')} — {t('op.company.previewHint')}
          </Text>
          <Title order={4} mb="sm">
            {fillTemplate(draft.title, names)}
          </Title>
            <Text size="sm" style={{ whiteSpace: 'pre-line' }}>
              {fillTemplate(draft.body, names)}
            </Text>
          <Text size="sm" mt="sm" c="dimmed" style={{ whiteSpace: 'pre-line' }}>
            {fillTemplate(draft.corporateClause, names)}
          </Text>
        </Paper>
      </Grid.Col>
    </Grid>
  )
}

export function CompanyPage() {
  const { t } = useTranslation()
  const partnerId = useOperatorPartner()
  if (!partnerId) return <Alert color="orange">{t('op.common.noPartner')}</Alert>
  return (
    <Stack>
      <Title order={2}>{t('op.company.title')}</Title>
      <Tabs defaultValue="locations" keepMounted={false}>
        <Tabs.List mb="md">
          <Tabs.Tab value="locations">{t('op.company.locations')}</Tabs.Tab>
          <Tabs.Tab value="template">{t('op.company.template')}</Tabs.Tab>
        </Tabs.List>
        <Tabs.Panel value="locations">
          <Locations partnerId={partnerId} />
        </Tabs.Panel>
        <Tabs.Panel value="template">
          <TemplateEditor partnerId={partnerId} />
        </Tabs.Panel>
      </Tabs>
    </Stack>
  )
}
