import { screen, waitFor, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { PartnerDetailPage } from './PartnersPages'
import { fakeFetch, renderWithApp } from '../../test/render'

const ID = '0193a1b2-0000-7000-8000-0000000000aa'

function server() {
  const state = {
    partner: {
      id: ID, name: 'AutoRent Demo SRL', idno: '1003600150011', contactEmail: 'office@autorent.md', contactPhone: '+373 22 200 300', contactPerson: 'Ana Ciobanu',
      website: null, status: 'Active', suspensionReason: null as string | null, createdAt: '2026-09-01T08:00:00Z', updatedAt: null,
      locations: [{ id: 'l1', partnerId: ID, name: 'Chișinău Centru', address: 'bd. Ștefan cel Mare 75', city: 'Chișinău', country: 'MD', phone: null, latitude: null, longitude: null, isActive: true, openingHours: [] }],
    },
  }
  const api = fakeFetch({
    [`GET /api/partners/${ID}`]: () => ({ body: state.partner }),
    'GET /api/reporting/dashboard': () => ({
      body: { partnerId: ID, currency: 'MDL', revenueThisMonth: 125000, revenueLastMonth: 100000, revenueChangePercent: 25, occupancyTodayPercent: 41.7, vehiclesTotal: 12, activeRentals: 5,
        confirmedUpcoming: 3, pendingConfirmation: 1, vehiclesInService: 1, vehiclesDamaged: 1, documentsExpiringSoon: 2, documentsExpired: 0, openDamageCases: 2, generatedAtUtc: '' },
    }),
    'GET /api/fleet/vehicles': () => ({ body: { items: [], page: 1, pageSize: 100, totalCount: 12 } }),
    'GET /api/identity/users': () => ({ body: { items: [], page: 1, pageSize: 100, totalCount: 3 } }),
    [`POST /api/partners/${ID}/suspend`]: ({ body }) => {
      state.partner = { ...state.partner, status: 'Suspended', suspensionReason: (body as { reason: string }).reason }
      return { body: state.partner }
    },
  })
  return { ...api, state }
}

describe('Admin partner page', () => {
  it('shows the company with its indicators and suspends it with a reason', async () => {
    const api = server()
    renderWithApp(<PartnerDetailPage />, { fetch: api.fetch, path: `/staff/partners/${ID}`, routePath: '/staff/partners/:id' })

    expect(await screen.findByRole('heading', { name: 'AutoRent Demo SRL' })).toBeInTheDocument()
    expect(screen.getByTestId('partner-status')).toHaveTextContent('Activă')
    expect(await screen.findByText('125.000,00 MDL')).toBeInTheDocument()
    expect(screen.getByText('42%')).toBeInTheDocument()
    expect(screen.getByTestId('location-card')).toHaveTextContent('bd. Ștefan cel Mare 75, Chișinău')
    expect(screen.getByRole('tab', { name: 'Flota (12)' })).toBeInTheDocument()
    // the company's data are asked for this company explicitly
    expect(api.calls.find((c) => c.path === '/api/fleet/vehicles')!.search).toContain(`PartnerId=${ID}`)

    await userEvent.click(screen.getByRole('button', { name: 'Suspendă' }))
    const dialog = await screen.findByRole('dialog')
    await userEvent.type(within(dialog).getByRole('textbox'), 'Contract reziliat')
    await userEvent.click(within(dialog).getByRole('button', { name: 'Confirmă' }))

    await waitFor(() => expect(screen.getByTestId('partner-status')).toHaveTextContent('Suspendată'))
    expect(screen.getByText('Contract reziliat')).toBeInTheDocument()
    expect(screen.getByRole('button', { name: 'Reactivează' })).toBeInTheDocument()
  })
})
