import { AppShell, Box, Burger, Button, Container, Group, NavLink as MantineNavLink, Stack, Text, UnstyledButton } from '@mantine/core'
import { useDisclosure } from '@mantine/hooks'
import { IconCar, IconFileInvoice, IconListDetails, IconSearch, IconUser } from '@tabler/icons-react'
import { useTranslation } from 'react-i18next'
import { Link, NavLink, Outlet, useLocation } from 'react-router'
import { useAuth } from '../auth/AuthProvider'
import { NotificationBell } from '../features/notifications/NotificationBell'
import { ColorSchemeToggle, LanguageSelect, UserMenu } from './HeaderControls'

export function Logo() {
  const { t } = useTranslation()
  return (
    <UnstyledButton component={Link} to="/" aria-label={t('app.name')}>
      <Group gap={8} wrap="nowrap">
        <IconCar size={26} color="var(--mantine-color-blue-6)" />
        <Text fw={800} size="lg">
          Rent<span style={{ color: 'var(--mantine-color-blue-6)' }}>Car</span>
        </Text>
      </Group>
    </UnstyledButton>
  )
}

/** Public pages and the client portal: header navigation (drawer on mobile), no sidebar. */
export function ClientLayout() {
  const { t } = useTranslation()
  const { user } = useAuth()
  const location = useLocation()
  const [opened, { toggle, close }] = useDisclosure(false)

  const links = [
    { to: '/', label: t('nav.search'), icon: IconSearch },
    ...(user?.role === 'Client'
      ? [
          { to: '/bookings', label: t('nav.myBookings'), icon: IconListDetails },
          { to: '/invoices', label: t('nav.invoices'), icon: IconFileInvoice },
          { to: '/profile', label: t('nav.profile'), icon: IconUser },
        ]
      : []),
  ]

  const isActive = (to: string) => (to === '/' ? location.pathname === '/' || location.pathname.startsWith('/vehicles') : location.pathname.startsWith(to))

  return (
    <AppShell header={{ height: 64 }} navbar={{ width: 260, breakpoint: 'sm', collapsed: { desktop: true, mobile: !opened } }} padding={0}>
      <AppShell.Header>
        <Container size="xl" h="100%">
          <Group h="100%" justify="space-between" wrap="nowrap">
            <Group gap="lg" wrap="nowrap">
              <Burger opened={opened} onClick={toggle} hiddenFrom="sm" size="sm" aria-label={t('nav.openMenu')} />
              <Logo />
              <Group gap={4} visibleFrom="sm">
                {links.map((link) => (
                  <Button key={link.to} component={NavLink} to={link.to} variant={isActive(link.to) ? 'light' : 'subtle'} size="sm" leftSection={<link.icon size={16} />}>
                    {link.label}
                  </Button>
                ))}
                {user && user.role !== 'Client' && (
                  <Button component={Link} to="/staff" variant="subtle" size="sm">
                    {t('nav.staffHome')}
                  </Button>
                )}
              </Group>
            </Group>
            <Group gap="xs" wrap="nowrap">
              <Box visibleFrom="sm">
                <LanguageSelect />
              </Box>
              <ColorSchemeToggle />
              {user ? (
                <>
                  <NotificationBell />
                  <UserMenu />
                </>
              ) : (
                <Group gap="xs" visibleFrom="xs" wrap="nowrap">
                  <Button component={Link} to="/login" variant="default" size="sm" state={{ from: location.pathname + location.search }}>
                    {t('nav.login')}
                  </Button>
                  <Button component={Link} to="/register" size="sm">
                    {t('nav.register')}
                  </Button>
                </Group>
              )}
            </Group>
          </Group>
        </Container>
      </AppShell.Header>

      <AppShell.Navbar p="md">
        <Stack gap={4}>
          {links.map((link) => (
            <MantineNavLink key={link.to} component={NavLink} to={link.to} label={link.label} leftSection={<link.icon size={18} />} active={isActive(link.to)} onClick={close} />
          ))}
          {!user && (
            <>
              <MantineNavLink component={Link} to="/login" label={t('nav.login')} onClick={close} />
              <MantineNavLink component={Link} to="/register" label={t('nav.register')} onClick={close} />
            </>
          )}
          <Group mt="md" hiddenFrom="sm">
            <LanguageSelect />
          </Group>
        </Stack>
      </AppShell.Navbar>

      <AppShell.Main>
        <Outlet />
      </AppShell.Main>
    </AppShell>
  )
}
