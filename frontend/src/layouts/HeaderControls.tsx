import { ActionIcon, Avatar, Group, Menu, Select, Text, Tooltip, useComputedColorScheme, useMantineColorScheme } from '@mantine/core'
import { IconChevronDown, IconLogout, IconMoon, IconSun, IconUser } from '@tabler/icons-react'
import { useTranslation } from 'react-i18next'
import { Link, useNavigate } from 'react-router'
import { useMutation } from '@tanstack/react-query'
import { useApi } from '../api/ApiProvider'
import { unwrap } from '../api/http'
import { useAuth } from '../auth/AuthProvider'
import { LANGUAGES, isLanguage, setLanguage, type Language } from '../i18n'
import { fullName } from '../lib/format'

export function ColorSchemeToggle() {
  const { t } = useTranslation()
  const { setColorScheme } = useMantineColorScheme()
  const computed = useComputedColorScheme('light', { getInitialValueInEffect: true })
  const next = computed === 'dark' ? 'light' : 'dark'
  return (
    <Tooltip label={`${t('app.theme')}: ${next === 'dark' ? t('app.themeDark') : t('app.themeLight')}`}>
      <ActionIcon variant="subtle" size="lg" onClick={() => setColorScheme(next)} aria-label={t('app.theme')}>
        {computed === 'dark' ? <IconSun size={20} /> : <IconMoon size={20} />}
      </ActionIcon>
    </Tooltip>
  )
}

/** UI language; for a signed-in user it is also saved as the notifications language (Identity). */
export function LanguageSelect() {
  const { t, i18n } = useTranslation()
  const { user, setUser } = useAuth()
  const api = useApi()
  const save = useMutation({
    mutationFn: (language: Language) => unwrap(api.client.PUT('/api/identity/me/language', { body: { language } })),
    onSuccess: (updated) => setUser(updated),
  })

  return (
    <Select
      aria-label={t('app.language')}
      size="xs"
      w={110}
      allowDeselect={false}
      data={LANGUAGES.map((l) => ({ value: l.value, label: l.label }))}
      value={i18n.language}
      onChange={(value) => {
        if (!isLanguage(value)) return
        setLanguage(value)
        if (user) save.mutate(value)
      }}
      comboboxProps={{ withinPortal: true }}
    />
  )
}

export function UserMenu() {
  const { t } = useTranslation()
  const { user, signOut } = useAuth()
  const navigate = useNavigate()
  if (!user) return null
  const initials = `${user.firstName[0] ?? ''}${user.lastName[0] ?? ''}`.toUpperCase()

  return (
    <Menu position="bottom-end" withinPortal>
      <Menu.Target>
        <Group gap={6} style={{ cursor: 'pointer' }} role="button" aria-label={fullName(user)} tabIndex={0}>
          <Avatar color="blue" radius="xl" size="sm">
            {initials}
          </Avatar>
          <Text size="sm" visibleFrom="sm">
            {user.firstName}
          </Text>
          <IconChevronDown size={14} />
        </Group>
      </Menu.Target>
      <Menu.Dropdown>
        <Menu.Label>
          {fullName(user)} · {t(`roles.${user.role}`)}
        </Menu.Label>
        {user.role === 'Client' && (
          <Menu.Item component={Link} to="/profile" leftSection={<IconUser size={16} />}>
            {t('nav.profile')}
          </Menu.Item>
        )}
        <Menu.Item
          color="red"
          leftSection={<IconLogout size={16} />}
          onClick={async () => {
            await signOut()
            navigate('/')
          }}
        >
          {t('nav.logout')}
        </Menu.Item>
      </Menu.Dropdown>
    </Menu>
  )
}
