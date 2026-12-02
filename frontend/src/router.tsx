import { createBrowserRouter, type RouteObject } from 'react-router'
import { RequireRole } from './auth/RequireRole'
import { PageLoader } from './components/feedback'
import { NotFoundPage } from './features/NotFoundPage'
import { SearchPage } from './features/search/SearchPage'
import { ClientLayout } from './layouts/ClientLayout'

/** Pages loaded on demand (code splitting): the search page ships with the first bundle, the rest when visited. */
const page = (load: () => Promise<{ default: React.ComponentType }>, roles?: ('Client' | 'Operator' | 'Mechanic' | 'Admin')[]) => ({
  lazy: async () => {
    const { default: Component } = await load()
    return { element: roles ? <RequireRole roles={roles}><Component /></RequireRole> : <Component /> }
  },
  hydrateFallbackElement: <PageLoader />,
})

const CLIENT = ['Client'] as const
const OPERATOR: ('Operator' | 'Admin')[] = ['Operator', 'Admin']
/** Mechanic pages (step 3); operators and admins can open them too (work orders, inspections). */
/** Platform Admin pages (step 4). */
const ADMIN: 'Admin'[] = ['Admin']
const WORKSHOP: ('Mechanic' | 'Operator' | 'Admin')[] = ['Mechanic', 'Operator', 'Admin']

/** Public pages and the client portal share ClientLayout; staff (Operator / Mechanic / Admin) get StaffLayout under /staff. */
export const routes: RouteObject[] = [
  {
    element: <ClientLayout />,
    children: [
      { index: true, element: <SearchPage /> },
      { path: 'vehicles/:id', ...page(() => import('./features/booking/VehiclePage').then((m) => ({ default: m.VehiclePage }))) },
      { path: 'login', ...page(() => import('./features/auth/LoginPage').then((m) => ({ default: m.LoginPage }))) },
      { path: 'register', ...page(() => import('./features/auth/RegisterPage').then((m) => ({ default: m.RegisterPage }))) },
      { path: 'bookings', ...page(() => import('./features/booking/MyBookingsPage').then((m) => ({ default: m.MyBookingsPage })), [...CLIENT]) },
      { path: 'bookings/:id', ...page(() => import('./features/booking/BookingDetailPage').then((m) => ({ default: m.BookingDetailPage })), [...CLIENT]) },
      { path: 'bookings/:id/pay', ...page(() => import('./features/booking/CheckoutPage').then((m) => ({ default: m.CheckoutPage })), [...CLIENT]) },
      { path: 'bookings/:id/contract', ...page(() => import('./features/contracts/ContractPage').then((m) => ({ default: m.ContractPage })), [...CLIENT]) },
      { path: 'inspections/:id', ...page(() => import('./features/inspections/InspectionPage').then((m) => ({ default: m.InspectionPage })), [...CLIENT]) },
      { path: 'invoices', ...page(() => import('./features/invoices/InvoicesPage').then((m) => ({ default: m.InvoicesPage })), [...CLIENT]) },
      { path: 'profile', ...page(() => import('./features/profile/ProfilePage').then((m) => ({ default: m.ProfilePage })), [...CLIENT]) },
      { path: '*', element: <NotFoundPage /> },
    ],
  },
  {
    path: 'staff',
    lazy: async () => {
      const { StaffLayout } = await import('./layouts/StaffLayout')
      return { element: <RequireRole roles={['Operator', 'Mechanic', 'Admin']}><StaffLayout /></RequireRole> }
    },
    hydrateFallbackElement: <PageLoader />,
    children: [
      { index: true, ...page(() => import('./features/staff/StaffHome').then((m) => ({ default: m.StaffHome }))) },
      // Operator interface (frontend step 2); an Admin sees the same pages for every company
      { path: 'bookings', ...page(() => import('./features/operator/BookingsPage').then((m) => ({ default: m.BookingsPage })), OPERATOR) },
      { path: 'bookings/:id', ...page(() => import('./features/operator/BookingDetailPage').then((m) => ({ default: m.OperatorBookingDetailPage })), OPERATOR) },
      { path: 'bookings/:id/handover', ...page(() => import('./features/operator/HandoverWizard').then((m) => ({ default: m.HandoverWizard })), OPERATOR) },
      { path: 'bookings/:id/return', ...page(() => import('./features/operator/ReturnWizard').then((m) => ({ default: m.ReturnWizard })), OPERATOR) },
      { path: 'clients', ...page(() => import('./features/operator/ClientsPages').then((m) => ({ default: m.ClientsPage })), OPERATOR) },
      { path: 'clients/:id', ...page(() => import('./features/operator/ClientsPages').then((m) => ({ default: m.ClientDetailPage })), OPERATOR) },
      { path: 'corporate', ...page(() => import('./features/operator/ClientsPages').then((m) => ({ default: m.CorporateAccountsPage })), OPERATOR) },
      { path: 'fleet', ...page(() => import('./features/operator/FleetPages').then((m) => ({ default: m.FleetPage })), OPERATOR) },
      { path: 'fleet/new', ...page(() => import('./features/operator/FleetPages').then((m) => ({ default: m.NewVehiclePage })), OPERATOR) },
      { path: 'fleet/:id', ...page(() => import('./features/operator/FleetPages').then((m) => ({ default: m.VehicleDetailPage })), OPERATOR) },
      { path: 'pricing', ...page(() => import('./features/operator/PricingPage').then((m) => ({ default: m.PricingPage })), OPERATOR) },
      { path: 'payments', ...page(() => import('./features/operator/PaymentsPage').then((m) => ({ default: m.PaymentsPage })), OPERATOR) },
      { path: 'company', ...page(() => import('./features/operator/CompanyPage').then((m) => ({ default: m.CompanyPage })), OPERATOR) },
      { path: 'reports', ...page(() => import('./features/operator/ReportsPage').then((m) => ({ default: m.ReportsPage })), OPERATOR) },
      // Mechanic interface (frontend step 3)
      { path: 'inspections', ...page(() => import('./features/mechanic/InspectionsPages').then((m) => ({ default: m.MechanicInspectionsPage })), WORKSHOP) },
      { path: 'inspections/:id', ...page(() => import('./features/mechanic/InspectionsPages').then((m) => ({ default: m.StaffInspectionPage })), WORKSHOP) },
      { path: 'damage-cases', ...page(() => import('./features/mechanic/DamageCasesPages').then((m) => ({ default: m.DamageCasesPage })), WORKSHOP) },
      { path: 'damage-cases/:id', ...page(() => import('./features/mechanic/DamageCasesPages').then((m) => ({ default: m.DamageCasePage })), WORKSHOP) },
      { path: 'work-orders', ...page(() => import('./features/mechanic/WorkOrdersPages').then((m) => ({ default: m.WorkOrdersPage })), WORKSHOP) },
      { path: 'work-orders/new', ...page(() => import('./features/mechanic/WorkOrdersPages').then((m) => ({ default: m.NewWorkOrderPage })), WORKSHOP) },
      { path: 'work-orders/:id', ...page(() => import('./features/mechanic/WorkOrdersPages').then((m) => ({ default: m.WorkOrderPage })), WORKSHOP) },
      { path: 'maintenance', ...page(() => import('./features/mechanic/MaintenancePage').then((m) => ({ default: m.MaintenancePage })), WORKSHOP) },
      // Platform Admin (frontend step 4)
      { path: 'partners', ...page(() => import('./features/admin/PartnersPages').then((m) => ({ default: m.PartnersPage })), ADMIN) },
      { path: 'partners/:id', ...page(() => import('./features/admin/PartnersPages').then((m) => ({ default: m.PartnerDetailPage })), ADMIN) },
      { path: 'users', ...page(() => import('./features/admin/UsersPage').then((m) => ({ default: m.UsersPage })), ADMIN) },
      { path: 'system', ...page(() => import('./features/admin/SystemPage').then((m) => ({ default: m.SystemPage })), ADMIN) },
    ],
  },
]

export function createRouter() {
  return createBrowserRouter(routes)
}
