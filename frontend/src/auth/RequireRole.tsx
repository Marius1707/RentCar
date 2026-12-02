import type { ReactNode } from 'react'
import { Navigate, useLocation } from 'react-router'
import { useTranslation } from 'react-i18next'
import { Alert, Button, Container, Stack } from '@mantine/core'
import { IconLock } from '@tabler/icons-react'
import { Link } from 'react-router'
import type { UserRole } from '../api/types'
import { homeFor, useAuth } from './AuthProvider'

/** Protected route: not signed in → /login (with the way back); wrong role → a clear message and the role's home. */
export function RequireRole({ roles, children }: { roles: UserRole[]; children: ReactNode }) {
  const { user } = useAuth()
  const location = useLocation()
  const { t } = useTranslation()

  if (!user) {
    return <Navigate to="/login" replace state={{ from: location.pathname + location.search }} />
  }

  if (!roles.includes(user.role)) {
    return (
      <Container size="sm" py="xl">
        <Stack>
          <Alert color="orange" icon={<IconLock size={18} />} title={t('errors.forbidden')}>
            {t('auth.forbiddenRole')}
          </Alert>
          <Button component={Link} to={homeFor(user.role)} variant="light">
            {t('app.goHome')}
          </Button>
        </Stack>
      </Container>
    )
  }

  return <>{children}</>
}
