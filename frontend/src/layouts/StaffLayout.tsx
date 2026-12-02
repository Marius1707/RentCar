import { AppShell, Badge, Box, Burger, Divider, Group, NavLink as MantineNavLink, ScrollArea, Stack, Text } from '@mantine/core'
import { useDisclosure } from '@mantine/hooks'
import {
  IconActivityHeartbeat,
  IconApi,
  IconBuilding,
  IconBuildingStore,
  IconBuildingSkyscraper,
  IconCalendarDue,
  IconCar,
  IconCarCrash,
  IconCash,
  IconClipboardCheck,
  IconLayoutDashboard,
  IconListDetails,
  IconReportAnalytics,
  IconServerCog,
  IconTags,
  IconTool,
  IconUserCog,
  IconUsers,
} from '@tabler/icons-react'
import { useTranslation } from 'react-i18next'
import { NavLink, Outlet } from 'react-router'
import { useAuth } from '../auth/AuthProvider'
import { PartnerScopeSelect } from '../features/admin/PartnerScopeSelect'
import { NotificationBell } from '../features/notifications/NotificationBell'
import { Logo } from './ClientLayout'
import { ColorSchemeToggle, LanguageSelect, UserMenu } from './HeaderControls'

type Link = { to: string; label: string; icon: typeof IconUsers }

const ADMIN_LINKS: Link[] = [
  { to: '/staff/partners', label: 'adm.nav.partners', icon: IconBuildingSkyscraper },
  { to: '/staff/users', label: 'adm.nav.users', icon: IconUserCog },
  { to: '/staff/system', label: 'adm.nav.system', icon: IconServerCog },
]

const OPERATOR_LINKS: Link[] = [
  { to: '/staff/bookings', label: 'op.nav.bookings', icon: IconListDetails },
  { to: '/staff/clients', label: 'op.nav.clients', icon: IconUsers },
  { to: '/staff/corporate', label: 'op.nav.corporate', icon: IconBuilding },
  { to: '/staff/fleet', label: 'op.nav.fleet', icon: IconCar },
  { to: '/staff/pricing', label: 'op.nav.pricing', icon: IconTags },
  { to: '/staff/payments', label: 'op.nav.payments', icon: IconCash },
  { to: '/staff/company', label: 'op.nav.company', icon: IconBuildingStore },
  { to: '/staff/reports', label: 'op.nav.reports', icon: IconReportAnalytics },
]

const MECHANIC_LINKS: Link[] = [
  { to: '/staff/inspections', label: 'mech.nav.inspections', icon: IconClipboardCheck },
  { to: '/staff/damage-cases', label: 'mech.nav.damageCases', icon: IconCarCrash },
  { to: '/staff/work-orders', label: 'mech.nav.workOrders', icon: IconTool },
  { to: '/staff/maintenance', label: 'mech.nav.maintenance', icon: IconCalendarDue },
]

/** Operators, mechanics and admins: back-office shell with a sidebar; the Admin also picks the company it works on. */
export function StaffLayout() {
  const { t } = useTranslation()
  const { user } = useAuth()
  const [opened, { toggle, close }] = useDisclosure(false)
  const role = user?.role
  const isAdmin = role === 'Admin'

  const links = (items: Link[], large = false) =>
    items.map((link) => (
      <MantineNavLink key={link.to} component={NavLink} to={link.to} label={t(link.label)} leftSection={<link.icon size={large ? 20 : 18} />} onClick={close} py={large ? 'sm' : undefined} />
    ))
  const section = (label: string) => (
    <Divider
      mt="sm"
      mb={4}
      labelPosition="left"
      label={
        <Text size="xs" tt="uppercase" fw={700} c="dimmed">
          {label}
        </Text>
      }
    />
  )

  return (
    <AppShell header={{ height: 60 }} navbar={{ width: 250, breakpoint: 'sm', collapsed: { mobile: !opened } }} padding="md">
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
            {isAdmin && (
              <Box visibleFrom="md">
                <PartnerScopeSelect />
              </Box>
            )}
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
            {isAdmin && (
              <Box hiddenFrom="md" mb="xs">
                <PartnerScopeSelect />
              </Box>
            )}
            <MantineNavLink
              component={NavLink}
              to="/staff"
              end
              label={role === 'Operator' ? t('op.nav.dashboard') : role === 'Mechanic' ? t('mech.nav.dashboard') : isAdmin ? t('adm.nav.dashboard') : t('nav.staffHome')}
              leftSection={<IconLayoutDashboard size={18} />}
              onClick={close}
            />
            {isAdmin && links(ADMIN_LINKS)}
            {isAdmin && section(t('adm.nav.operations'))}
            {(role === 'Operator' || isAdmin) && links(OPERATOR_LINKS)}
            {isAdmin && section(t('adm.nav.workshop'))}
            {(role === 'Mechanic' || isAdmin) && links(MECHANIC_LINKS, role === 'Mechanic')}
            {isAdmin && section(t('adm.nav.tools'))}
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
