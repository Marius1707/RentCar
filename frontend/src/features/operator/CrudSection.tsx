import { useState, type ReactNode } from 'react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { useTranslation } from 'react-i18next'
import { ActionIcon, Badge, Button, Checkbox, Group, Modal, NumberInput, Select, SimpleGrid, Skeleton, Stack, Table, Text, TextInput } from '@mantine/core'
import { DateInput } from '@mantine/dates'
import { IconPencil, IconPlus, IconTrash } from '@tabler/icons-react'
import { ErrorAlert, notifySuccess, useNotifyError } from '../../components/feedback'

export type Field<T> = {
  name: keyof T & string
  label: string
  kind: 'text' | 'number' | 'select' | 'date' | 'bool'
  options?: { value: string; label: string }[]
  optional?: boolean
  min?: number
  /** How the value is shown in the table (default: as is). */
  render?(value: unknown): ReactNode
}

/**
 * A list of a company's settings (tariffs, seasons, promo codes, extras): table, add / edit in a dialog, delete.
 * `toBody` maps an item to the request body (the same fields), `empty` is the body of a new item.
 */
export function CrudSection<TItem extends { id: string }, TBody extends Record<string, unknown>>({
  queryKey,
  list,
  create,
  update,
  remove,
  fields,
  empty,
  toBody,
  addLabel,
}: {
  queryKey: readonly unknown[]
  list(): Promise<TItem[]>
  create(body: TBody): Promise<unknown>
  update(id: string, body: TBody): Promise<unknown>
  remove(id: string): Promise<unknown>
  fields: Field<TBody>[]
  empty: TBody
  toBody(item: TItem): TBody
  addLabel: string
}) {
  const { t } = useTranslation()
  const queryClient = useQueryClient()
  const notifyError = useNotifyError()
  const items = useQuery({ queryKey, queryFn: list })
  const [editing, setEditing] = useState<{ id: string | null; body: TBody } | null>(null)

  const save = useMutation({
    mutationFn: () => (editing!.id ? update(editing!.id, editing!.body) : create(editing!.body)),
    onSuccess: () => {
      notifySuccess(t('op.common.saved'))
      setEditing(null)
      void queryClient.invalidateQueries({ queryKey })
    },
  })
  const del = useMutation({
    mutationFn: remove,
    onSuccess: () => {
      notifySuccess(t('op.common.deleted'))
      void queryClient.invalidateQueries({ queryKey })
    },
    onError: notifyError,
  })

  const set = (name: string, value: unknown) => setEditing((e) => (e ? { ...e, body: { ...e.body, [name]: value } } : e))
  const show = (field: Field<TBody>, value: unknown): ReactNode => {
    if (field.render) return field.render(value)
    if (field.kind === 'bool') return <Badge variant="light" color={value ? 'green' : 'gray'}>{value ? t('op.common.active') : t('op.common.inactive')}</Badge>
    if (field.kind === 'select') return field.options?.find((o) => o.value === value)?.label ?? (value as string) ?? '—'
    return value == null || value === '' ? '—' : String(value)
  }

  return (
    <Stack>
      <Group>
        <Button leftSection={<IconPlus size={16} />} onClick={() => setEditing({ id: null, body: { ...empty } })}>
          {addLabel}
        </Button>
      </Group>
      {items.isError ? (
        <ErrorAlert error={items.error} onRetry={() => items.refetch()} />
      ) : items.isPending ? (
        <Skeleton h={160} />
      ) : items.data.length === 0 ? (
        <Text size="sm" c="dimmed">
          {t('op.common.none')}
        </Text>
      ) : (
        <Table.ScrollContainer minWidth={640}>
          <Table striped fz="sm">
            <Table.Thead>
              <Table.Tr>
                {fields.map((f) => (
                  <Table.Th key={f.name}>{f.label}</Table.Th>
                ))}
                <Table.Th />
              </Table.Tr>
            </Table.Thead>
            <Table.Tbody>
              {items.data.map((item) => {
                const body = toBody(item)
                return (
                  <Table.Tr key={item.id}>
                    {fields.map((f) => (
                      <Table.Td key={f.name}>{show(f, body[f.name])}</Table.Td>
                    ))}
                    <Table.Td>
                      <Group gap={4} wrap="nowrap" justify="flex-end">
                        <ActionIcon variant="subtle" onClick={() => setEditing({ id: item.id, body })} aria-label={t('op.common.edit')}>
                          <IconPencil size={16} />
                        </ActionIcon>
                        <ActionIcon variant="subtle" color="red" onClick={() => del.mutate(item.id)} loading={del.isPending && del.variables === item.id} aria-label={t('op.common.delete')}>
                          <IconTrash size={16} />
                        </ActionIcon>
                      </Group>
                    </Table.Td>
                  </Table.Tr>
                )
              })}
            </Table.Tbody>
          </Table>
        </Table.ScrollContainer>
      )}

      <Modal opened={editing != null} onClose={() => (save.reset(), setEditing(null))} title={editing?.id ? t('op.common.edit') : addLabel} centered size="lg">
        {editing && (
          <Stack>
            <SimpleGrid cols={{ base: 1, sm: 2 }}>
              {fields.map((f) => {
                const value = editing.body[f.name]
                switch (f.kind) {
                  case 'number':
                    return <NumberInput key={f.name} label={f.label} value={(value as number | null) ?? ''} min={f.min ?? 0} decimalScale={2} onChange={(v) => set(f.name, v === '' ? (f.optional ? null : 0) : Number(v))} />
                  case 'select':
                    return <Select key={f.name} label={f.label} data={f.options ?? []} value={(value as string | null) ?? null} onChange={(v) => set(f.name, v)} clearable={f.optional} allowDeselect={f.optional} />
                  case 'date':
                    return <DateInput key={f.name} label={f.label} value={(value as string | null) ?? null} onChange={(v) => set(f.name, v)} valueFormat="DD.MM.YYYY" />
                  case 'bool':
                    return <Checkbox key={f.name} label={f.label} checked={!!value} onChange={(e) => set(f.name, e.currentTarget.checked)} mt="lg" />
                  default:
                    return <TextInput key={f.name} label={f.label} value={(value as string | null) ?? ''} onChange={(e) => set(f.name, e.currentTarget.value)} />
                }
              })}
            </SimpleGrid>
            {save.isError && <ErrorAlert error={save.error} />}
            <Group justify="flex-end">
              <Button variant="default" onClick={() => setEditing(null)}>
                {t('app.cancel')}
              </Button>
              <Button onClick={() => save.mutate()} loading={save.isPending}>
                {t('op.common.save')}
              </Button>
            </Group>
          </Stack>
        )}
      </Modal>
    </Stack>
  )
}
