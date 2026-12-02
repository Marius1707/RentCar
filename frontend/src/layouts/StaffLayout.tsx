import { AppShell, Badge, Box, Burger, Group, NavLink as MantineNavLink, ScrollArea, Stack, Text } from '@mantine/core'
import { useDisclosure } from '@mantine/hooks'
import { IconActivityHeartbeat, IconApi, IconBuildingStore, IconBuilding, IconCar, IconCash, IconLayoutDashboard, IconListDetails, IconReportAnalytics, IconTags, IconUsers } from '@tabler/icons-react'

const OPERATOR_LINKS = [
  { to: '/staff/bookings', label: 'op.nav.bookings', icon: IconListDetails },
  { to: '/staff/clients', label: 'op.nav.clients', icon: IconUsers },
  { to: '/staff/corporate', label: 'op.nav.corporate', icon: IconBuilding },
  { to: '/staff/fleet', label: 'op.nav.fleet', icon: IconCar },
  { to: '/staff/pricing', label: 'op.nav.pricing', icon: IconTags },
  { to: '/staff/payments', label: 'op.nav.payments', icon: IconCash },
  { to: '/staff/company', label: 'op.nav.company', icon: IconBuildingStore },
  { to: '/staff/reports', label: 'op.nav.reports', icon: IconReportAnalytics },
] as const
import { useTranslation } from 'react-i18next'
import { NavLink, Outlet } from 'react-router'
import { useAuth } from '../auth/AuthProvider'
import { NotificationBell } from '../features/notifications/NotificationBell'
import { Logo } from './ClientLayout'
import { ColorSchemeToggle, LanguageSelect, UserMenu } from './HeaderControls'

/** Operators, mechanics and admins: back-office shell with a sidebar (filled in the next frontend steps). */
export function StaffLayout() {
  const { t } = useTranslation()
  const { user } = useAuth()
  const [opened, { toggle, close }] = useDisclosure(false)

  return (
    <AppShell header={{ height: 60 }} navbar={{ width: 240, breakpoint: 'sm', collapsed: { mobile: !opened } }} padding="md">
      <AppShell.Header>
        <Group h="100%" px="md" justify="space-between" wrap="nowrap">
          <Group wrap="nowrap">
            <Burger opened={opened} onClick={toggle} hiddenFrom="sm" size="sm" aria-label={t('nav.openMenu')} />
            <Logo />
            {user && (
              <Badge variant="light" visibleFrom="xs">
                {t(`roles.${user.role}`)}
              </Badge>
            )}
          </Group>
          <Group gap="xs" wrap="nowrap">
            <Box visibleFrom="sm">
              <LanguageSelect />
            </Box>
            <ColorSchemeToggle />
            <NotificationBell />
            <UserMenu />
          </Group>
        </Group>
      </AppShell.Header>
      <AppShell.Navbar p="sm">
        <AppShell.Section grow component={ScrollArea}>
          <Stack gap={4}>
            <MantineNavLink component={NavLink} to="/staff" end label={user?.role === 'Operator' ? t('op.nav.dashboard') : t('nav.staffHome')} leftSection={<IconLayoutDashboard size={18} />} onClick={close} />
            {(user?.role === 'Operator' || user?.role === 'Admin') &&
              OPERATOR_LINKS.map((link) => (
                <MantineNavLink key={link.to} component={NavLink} to={link.to} label={t(link.label)} leftSection={<link.icon size={18} />} onClick={close} />
              ))}
            <MantineNavLink component="a" href="/scalar" target="_blank" label="API (Scalar)" leftSection={<IconApi size={18} />} />
            <MantineNavLink component="a" href="/health" target="_blank" label={t('staff.health')} leftSection={<IconActivityHeartbeat size={18} />} />
          </Stack>
        </AppShell.Section>
        <AppShell.Section>
          <Box hiddenFrom="sm" mb="sm">
            <LanguageSelect />
          </Box>
          <Text size="xs" c="dimmed">
            RentCar · {user?.email}
          </Text>
        </AppShell.Section>
      </AppShell.Navbar>
      <AppShell.Main>
        <Outlet />
      </AppShell.Main>
    </AppShell>
  )
}
