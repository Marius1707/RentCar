import { useState } from 'react'
import { Controller, useForm } from 'react-hook-form'
import { zodResolver } from '@hookform/resolvers/zod'
import { z } from 'zod'
import { useTranslation } from 'react-i18next'
import { Alert, Badge, Button, Card, Divider, Group, SimpleGrid, Stack, Text, TextInput, Title } from '@mantine/core'
import { DateInput } from '@mantine/dates'
import { IconBan, IconClock, IconCircleCheck, IconCircleX } from '@tabler/icons-react'
import dayjs from 'dayjs'
import { useApi } from '../../api/ApiProvider'
import { unwrap } from '../../api/http'
import type { UserDto } from '../../api/types'
import { useAuth } from '../../auth/AuthProvider'
import { ErrorAlert, notifySuccess } from '../../components/feedback'
import { formatDateTime } from '../../lib/format'
import { applyServerErrors } from '../../lib/validation'

export function VerificationStatus({ user }: { user: UserDto }) {
  const { t } = useTranslation()
  const profile = user.clientProfile
  if (!profile) return null
  const status = profile.verificationStatus
  const color = status === 'Approved' ? 'green' : status === 'Rejected' ? 'red' : 'yellow'
  const Icon = status === 'Approved' ? IconCircleCheck : status === 'Rejected' ? IconCircleX : IconClock
  return (
    <Stack gap="xs">
      <Alert color={color} icon={<Icon size={18} />} title={`${t('profile.verification')}: ${t(`profile.verificationStatus.${status}`)}`}>
        {status === 'Pending' && <Text size="sm">{t('profile.verificationPendingText')}</Text>}
        {profile.verificationNote && <Text size="sm">{t('profile.verificationNote', { note: profile.verificationNote })}</Text>}
        {profile.verifiedAt && (
          <Text size="xs" c="dimmed">
            {formatDateTime(profile.verifiedAt)}
          </Text>
        )}
      </Alert>
      {profile.isBlacklisted && (
        <Alert color="red" icon={<IconBan size={18} />}>
          {t('profile.blacklisted', { reason: profile.blacklistReason ?? '' })}
        </Alert>
      )}
    </Stack>
  )
}

const FIELDS = ['firstName', 'lastName', 'phone', 'idnp', 'dateOfBirth', 'licenseNumber', 'licenseCategory', 'licenseIssuedOn'] as const

export function PersonalSection({ user }: { user: UserDto }) {
  const { t } = useTranslation()
  const api = useApi()
  const { setUser } = useAuth()
  const [error, setError] = useState<unknown>(null)
  const profile = user.clientProfile!
  const required = z.string().trim().min(1, t('validation.required'))
  const schema = z.object({
    firstName: required,
    lastName: required,
    phone: z.string().trim().regex(/^\+?[0-9 ()-]{6,20}$/, t('validation.phone')),
    idnp: z.string().trim().regex(/^\d{13}$/, t('validation.idnp')),
    dateOfBirth: required,
    licenseNumber: required,
    licenseCategory: required,
    licenseIssuedOn: required,
  })
  type Values = z.infer<typeof schema>
  const form = useForm<Values>({
    resolver: zodResolver(schema),
    defaultValues: {
      firstName: user.firstName,
      lastName: user.lastName,
      phone: profile.phone,
      idnp: profile.idnp,
      dateOfBirth: profile.dateOfBirth,
      licenseNumber: profile.licenseNumber,
      licenseCategory: profile.licenseCategory,
      licenseIssuedOn: profile.licenseIssuedOn,
    },
  })
  const errors = form.formState.errors

  const submit = form.handleSubmit(async (values) => {
    setError(null)
    try {
      const updated = await unwrap(api.client.PUT('/api/identity/me/profile', { body: values }))
      setUser(updated)
      form.reset(values)
      notifySuccess(t('profile.saved'))
    } catch (e) {
      if (!applyServerErrors(e, form.setError, FIELDS)) setError(e)
    }
  })

  const date = (name: 'dateOfBirth' | 'licenseIssuedOn', label: string) => (
    <Controller
      control={form.control}
      name={name}
      render={({ field }) => (
        <DateInput label={label} value={field.value || null} onChange={(v) => field.onChange(v ?? '')} valueFormat="DD.MM.YYYY" maxDate={dayjs().format('YYYY-MM-DD')} error={errors[name]?.message} />
      )}
    />
  )

  return (
    <Stack>
      <VerificationStatus user={user} />
      <Card withBorder radius="md">
        <form onSubmit={submit} noValidate>
          <Stack>
            <Group justify="space-between">
              <Title order={4}>{t('profile.tabPersonal')}</Title>
              <Badge variant="outline">{user.email}</Badge>
            </Group>
            <SimpleGrid cols={{ base: 1, sm: 2 }}>
              <TextInput label={t('register.firstName')} {...form.register('firstName')} error={errors.firstName?.message} />
              <TextInput label={t('register.lastName')} {...form.register('lastName')} error={errors.lastName?.message} />
              <TextInput label={t('register.phone')} type="tel" {...form.register('phone')} error={errors.phone?.message} />
              <TextInput label={t('register.idnp')} maxLength={13} {...form.register('idnp')} error={errors.idnp?.message} />
              {date('dateOfBirth', t('register.dateOfBirth'))}
            </SimpleGrid>
            <Divider label={t('register.license')} labelPosition="left" />
            <SimpleGrid cols={{ base: 1, sm: 3 }}>
              <TextInput label={t('register.licenseNumber')} {...form.register('licenseNumber')} error={errors.licenseNumber?.message} />
              <TextInput label={t('register.licenseCategory')} {...form.register('licenseCategory')} error={errors.licenseCategory?.message} />
              {date('licenseIssuedOn', t('register.licenseIssuedOn'))}
            </SimpleGrid>
            {error != null && <ErrorAlert error={error} />}
            <Group justify="flex-end">
              <Button type="submit" loading={form.formState.isSubmitting} disabled={!form.formState.isDirty}>
                {t('app.save')}
              </Button>
            </Group>
          </Stack>
        </form>
      </Card>
    </Stack>
  )
}
