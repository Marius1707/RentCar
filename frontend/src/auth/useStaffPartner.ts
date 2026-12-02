import { useCallback, useSyncExternalStore } from 'react'
import { useQueryClient } from '@tanstack/react-query'
import { useApiContext } from '../api/ApiProvider'

/**
 * The company an Admin works on behalf of in the staff pages (null = every company). Changing it reloads the staff data:
 * the HTTP layer adds the company to the list calls (api/partnerScope.ts).
 */
export function useStaffPartner() {
  const { session } = useApiContext()
  const queryClient = useQueryClient()
  const partnerId = useSyncExternalStore(
    useCallback((listener: () => void) => session.subscribeStaffPartner(listener), [session]),
    () => session.staffPartnerId,
  )
  const setPartnerId = useCallback(
    (id: string | null) => {
      session.setStaffPartner(id)
      void queryClient.resetQueries({ predicate: (q) => ['op', 'mech', 'adm'].includes(String(q.queryKey[0])) })
    },
    [session, queryClient],
  )
  return { partnerId, setPartnerId }
}
