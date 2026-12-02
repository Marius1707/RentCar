import { useAuth } from '../../auth/AuthProvider'
import { AdminDashboardPage } from '../admin/AdminDashboardPage'
import { MechanicDashboardPage } from '../mechanic/MechanicDashboardPage'
import { OperatorDashboardPage } from '../operator/OperatorDashboardPage'
import { StaffHomePage } from './StaffHomePage'

/** /staff: the operator's company dashboard, the mechanic's day, the Admin's platform dashboard. */
export function StaffHome() {
  const { user } = useAuth()
  if (user?.role === 'Operator') return <OperatorDashboardPage />
  if (user?.role === 'Mechanic') return <MechanicDashboardPage />
  if (user?.role === 'Admin') return <AdminDashboardPage />
  return <StaffHomePage />
}
