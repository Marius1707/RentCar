import { useTranslation } from 'react-i18next'
import { useSearchParams } from 'react-router'
import { Container, Tabs, Title } from '@mantine/core'
import { IconAward, IconFileDescription, IconLock, IconSettings, IconShieldCheck, IconUser } from '@tabler/icons-react'
import { useQuery } from '@tanstack/react-query'
import { useApi } from '../../api/ApiProvider'
import { unwrap } from '../../api/http'
import { useAuth } from '../../auth/AuthProvider'
import { ErrorAlert, PageLoader } from '../../components/feedback'
import { DocumentsSection } from './DocumentsSection'
import { PersonalSection } from './PersonalSection'
import { LoyaltySection, PreferencesSection } from './PreferencesSection'
import { PrivacySection, SecuritySection } from './SecuritySection'

const TABS = ['personal', 'documents', 'loyalty', 'preferences', 'security', 'privacy'] as const

export function ProfilePage() {
  const { t } = useTranslation()
  const api = useApi()
  const { setUser } = useAuth()
  const [params, setParams] = useSearchParams()
  const tab = TABS.includes(params.get('tab') as (typeof TABS)[number]) ? params.get('tab')! : 'personal'

  // Fresh profile (verification status, loyalty points change on the server)
  const me = useQuery({
    queryKey: ['me'],
    queryFn: async () => {
      const user = await unwrap(api.client.GET('/api/identity/me'))
      setUser(user)
      return user
    },
  })

  if (me.isPending) return <PageLoader />
  if (me.isError) return <Container py="xl"><ErrorAlert error={me.error} onRetry={() => me.refetch()} /></Container>
  const user = me.data

  return (
    <Container size="lg" py="lg">
      <Title order={2} mb="md">
        {t('profile.title')}
      </Title>
      <Tabs value={tab} onChange={(value) => setParams(value && value !== 'personal' ? { tab: value } : {}, { replace: true })} keepMounted={false}>
        <Tabs.List mb="md">
          <Tabs.Tab value="personal" leftSection={<IconUser size={16} />}>
            {t('profile.tabPersonal')}
          </Tabs.Tab>
          <Tabs.Tab value="documents" leftSection={<IconFileDescription size={16} />}>
            {t('profile.tabDocuments')}
          </Tabs.Tab>
          <Tabs.Tab value="loyalty" leftSection={<IconAward size={16} />}>
            {t('profile.tabLoyalty')}
          </Tabs.Tab>
          <Tabs.Tab value="preferences" leftSection={<IconSettings size={16} />}>
            {t('profile.tabPreferences')}
          </Tabs.Tab>
          <Tabs.Tab value="security" leftSection={<IconLock size={16} />}>
            {t('profile.tabSecurity')}
          </Tabs.Tab>
          <Tabs.Tab value="privacy" leftSection={<IconShieldCheck size={16} />}>
            {t('profile.tabPrivacy')}
          </Tabs.Tab>
        </Tabs.List>
        <Tabs.Panel value="personal">{user.clientProfile && <PersonalSection user={user} />}</Tabs.Panel>
        <Tabs.Panel value="documents">
          <DocumentsSection user={user} />
        </Tabs.Panel>
        <Tabs.Panel value="loyalty">{user.clientProfile && <LoyaltySection user={user} />}</Tabs.Panel>
        <Tabs.Panel value="preferences">
          <PreferencesSection />
        </Tabs.Panel>
        <Tabs.Panel value="security">
          <SecuritySection user={user} />
        </Tabs.Panel>
        <Tabs.Panel value="privacy">
          <PrivacySection />
        </Tabs.Panel>
      </Tabs>
    </Container>
  )
}
