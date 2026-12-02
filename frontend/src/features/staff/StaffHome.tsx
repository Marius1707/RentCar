import { useAuth } from '../../auth/AuthProvider'
import { OperatorDashboardPage } from '../operator/OperatorDashboardPage'
import { StaffHomePage } from './StaffHomePage'

/** /staff: the operator's company dashboard; mechanics (step 3) and admins (step 4) still get the basic page. */
export function StaffHome() {
  const { user } = useAuth()
  return user?.role === 'Operator' ? <OperatorDashboardPage /> : <StaffHomePage />
}
