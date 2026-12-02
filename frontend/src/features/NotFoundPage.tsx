import { Link } from 'react-router'
import { Button, Container } from '@mantine/core'
import { IconMapOff } from '@tabler/icons-react'
import { useTranslation } from 'react-i18next'
import { Empty } from '../components/feedback'

export function NotFoundPage() {
  const { t } = useTranslation()
  return (
    <Container py="xl">
      <Empty icon={<IconMapOff />} title={t('app.notFoundTitle')} description={t('app.notFoundText')} action={<Button component={Link} to="/">{t('app.goHome')}</Button>} />
    </Container>
  )
}
