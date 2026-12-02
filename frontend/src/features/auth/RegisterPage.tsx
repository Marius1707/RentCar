import { useState } from 'react'
import { Controller, useForm } from 'react-hook-form'
import { zodResolver } from '@hookform/resolvers/zod'
import { z } from 'zod'
import dayjs from 'dayjs'
import { useTranslation } from 'react-i18next'
import { Link, useNavigate } from 'react-router'
import { Anchor, Button, Checkbox, Container, Divider, Paper, PasswordInput, SimpleGrid, Stack, Text, TextInput, Title } from '@mantine/core'
import { DateInput } from '@mantine/dates'
import { useApi } from '../../api/ApiProvider'
import { unwrap } from '../../api/http'
import { ErrorAlert, notifySuccess } from '../../components/feedback'
import { applyServerErrors, passwordSchema } from '../../lib/validation'

function useSchema() {
  const { t } = useTranslation()
  const required = z.string().trim().min(1, t('validation.required'))
  return z
    .object({
      firstName: required,
      lastName: required,
      email: z.string().trim().min(1, t('validation.required')).email(t('validation.email')),
      phone: z.string().trim().regex(/^\+?[0-9 ()-]{6,20}$/, t('validation.phone')),
      idnp: z.string().trim().regex(/^\d{13}$/, t('validation.idnp')),
      dateOfBirth: z.string({ message: t('validation.required') }).min(1, t('validation.required')),
      licenseNumber: required,
      licenseCategory: required,
      licenseIssuedOn: z.string({ message: t('validation.required') }).min(1, t('validation.required')),
      password: passwordSchema(t),
      confirmPassword: z.string(),
      acceptTerms: z.boolean().refine((v) => v, t('validation.mustAccept')),
      acceptDataProcessing: z.boolean().refine((v) => v, t('validation.mustAccept')),
      acceptMarketing: z.boolean(),
    })
    .refine((v) => v.password === v.confirmPassword, { path: ['confirmPassword'], message: t('validation.passwordMatch') })
}

type FormValues = z.infer<ReturnType<typeof useSchema>>

const FIELDS = ['firstName', 'lastName', 'email', 'phone', 'idnp', 'dateOfBirth', 'licenseNumber', 'licenseCategory', 'licenseIssuedOn', 'password'] as const

export function RegisterPage() {
  const { t } = useTranslation()
  const api = useApi()
  const navigate = useNavigate()
  const [error, setError] = useState<unknown>(null)
  const form = useForm<FormValues>({
    resolver: zodResolver(useSchema()),
    defaultValues: {
      firstName: '',
      lastName: '',
      email: '',
      phone: '+373 ',
      idnp: '',
      dateOfBirth: '',
      licenseNumber: '',
      licenseCategory: 'B',
      licenseIssuedOn: '',
      password: '',
      confirmPassword: '',
      acceptTerms: false,
      acceptDataProcessing: false,
      acceptMarketing: false,
    },
  })
  const errors = form.formState.errors

  const submit = form.handleSubmit(async (form_) => {
    const { confirmPassword, ...values } = form_
    void confirmPassword
    setError(null)
    try {
      await unwrap(api.client.POST('/api/identity/auth/register', { body: values }))
      notifySuccess(t('register.created'))
      navigate('/login', { replace: true, state: { registered: true } })
    } catch (e) {
      if (!applyServerErrors(e, form.setError, FIELDS)) setError(e)
    }
  })

  const dateField = (name: 'dateOfBirth' | 'licenseIssuedOn', label: string) => (
    <Controller
      control={form.control}
      name={name}
      render={({ field }) => (
        <DateInput
          label={label}
          value={field.value || null}
          onChange={(value) => field.onChange(value ?? '')}
          onBlur={field.onBlur}
          valueFormat="DD.MM.YYYY"
          maxDate={dayjs().format('YYYY-MM-DD')}
          defaultLevel="decade"
          error={errors[name]?.message}
          required
        />
      )}
    />
  )

  return (
    <Container size={720} py={40}>
      <Paper withBorder shadow="sm" p={{ base: 'md', sm: 'xl' }} radius="md">
        <form onSubmit={submit} noValidate>
          <Stack>
            <div>
              <Title order={2}>{t('register.title')}</Title>
              <Text c="dimmed" size="sm">
                {t('register.subtitle')}
              </Text>
            </div>

            <Divider label={t('register.personal')} labelPosition="left" />
            <SimpleGrid cols={{ base: 1, sm: 2 }}>
              <TextInput label={t('register.firstName')} autoComplete="given-name" required {...form.register('firstName')} error={errors.firstName?.message} />
              <TextInput label={t('register.lastName')} autoComplete="family-name" required {...form.register('lastName')} error={errors.lastName?.message} />
              <TextInput label={t('register.phone')} type="tel" autoComplete="tel" required {...form.register('phone')} error={errors.phone?.message} />
              <TextInput label={t('register.idnp')} description={t('register.idnpHint')} inputMode="numeric" maxLength={13} required {...form.register('idnp')} error={errors.idnp?.message} />
              {dateField('dateOfBirth', t('register.dateOfBirth'))}
            </SimpleGrid>

            <Divider label={t('register.license')} labelPosition="left" />
            <SimpleGrid cols={{ base: 1, sm: 3 }}>
              <TextInput label={t('register.licenseNumber')} required {...form.register('licenseNumber')} error={errors.licenseNumber?.message} />
              <TextInput label={t('register.licenseCategory')} required {...form.register('licenseCategory')} error={errors.licenseCategory?.message} />
              {dateField('licenseIssuedOn', t('register.licenseIssuedOn'))}
            </SimpleGrid>

            <Divider label={t('register.account')} labelPosition="left" />
            <TextInput label={t('auth.email')} type="email" autoComplete="email" required {...form.register('email')} error={errors.email?.message} />
            <SimpleGrid cols={{ base: 1, sm: 2 }}>
              <PasswordInput label={t('auth.password')} description={t('register.passwordRules')} autoComplete="new-password" required {...form.register('password')} error={errors.password?.message} />
              <PasswordInput label={t('register.confirmPassword')} autoComplete="new-password" required {...form.register('confirmPassword')} error={errors.confirmPassword?.message} />
            </SimpleGrid>

            <Divider label={t('register.consents')} labelPosition="left" />
            <Checkbox label={t('register.acceptTerms')} {...form.register('acceptTerms')} error={errors.acceptTerms?.message} />
            <Checkbox label={t('register.acceptDataProcessing')} {...form.register('acceptDataProcessing')} error={errors.acceptDataProcessing?.message} />
            <Checkbox label={t('register.acceptMarketing')} {...form.register('acceptMarketing')} />

            {error != null && <ErrorAlert error={error} />}
            <Text size="xs" c="dimmed">
              {t('register.afterRegister')}
            </Text>
            <Button type="submit" size="md" loading={form.formState.isSubmitting}>
              {t('register.submit')}
            </Button>
            <Text size="sm" ta="center">
              {t('auth.haveAccount')}{' '}
              <Anchor component={Link} to="/login">
                {t('nav.login')}
              </Anchor>
            </Text>
          </Stack>
        </form>
      </Paper>
    </Container>
  )
}
