import { useTranslation } from 'react-i18next'
import { Link } from 'react-router'
import { Button, Card, Container, Group, Stack, Text, Title } from '@mantine/core'
import { IconApi, IconLayoutDashboard } from '@tabler/icons-react'
import { useAuth } from '../../auth/AuthProvider'
import { fullName } from '../../lib/format'
import { Empty } from '../../components/feedback'

/** Landing page of operators, mechanics and admins; their screens come in the next frontend steps. */
export function StaffHomePage() {
  const { t } = useTranslation()
  const { user } = useAuth()
  return (
    <Container size="md" py="lg">
      <Stack>
        <Title order={2}>{t('staff.title')}</Title>
        <Card withBorder radius="md">
          <Text fw={600}>{fullName(user)}</Text>
          <Text size="sm" c="dimmed">
            {user?.email} · {user ? t(`roles.${user.role}`) : ''}
          </Text>
        </Card>
        <Empty
          icon={<IconLayoutDashboard />}
          title={t('staff.title')}
          description={t('staff.text', { role: user ? t(`roles.${user.role}`) : '' })}
          action={
            <Group justify="center">
              <Button component="a" href="/scalar" target="_blank" leftSection={<IconApi size={16} />}>
                {t('staff.scalar')}
              </Button>
              <Button component={Link} to="/" variant="default">
                {t('nav.search')}
              </Button>
            </Group>
          }
        />
      </Stack>
    </Container>
  )
}
