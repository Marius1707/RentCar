import { useTranslation } from 'react-i18next'
import { Select } from '@mantine/core'
import { IconBuildingStore } from '@tabler/icons-react'
import { useStaffPartner } from '../../auth/useStaffPartner'
import { usePartners } from './common'

const ALL = 'all'

/** Header select of the Admin: the company the operator / mechanic pages work on (empty = every company). */
export function PartnerScopeSelect() {
  const { t } = useTranslation()
  const partners = usePartners()
  const { partnerId, setPartnerId } = useStaffPartner()
  return (
    <Select
      aria-label={t('adm.scope.label')}
      leftSection={<IconBuildingStore size={16} />}
      data={[
        { value: ALL, label: t('adm.scope.all') },
        ...(partners.data?.items ?? []).map((p) => ({ value: p.id, label: p.status === 'Suspended' ? `${p.name} (${t('adm.partners.status.Suspended')})` : p.name })),
      ]}
      value={partnerId ?? ALL}
      onChange={(v) => setPartnerId(!v || v === ALL ? null : v)}
      allowDeselect={false}
      searchable
      w={230}
      data-testid="partner-scope"
    />
  )
}
