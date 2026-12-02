import { screen, waitFor, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { ReturnWizard } from './ReturnWizard'
import { fakeFetch, renderWithApp } from '../../test/render'

const BOOKING = '0193a1b2-0000-7000-8000-00000000b002'
const VEHICLE = '0193a1b2-0000-7000-8000-00000000d002'
const CLIENT = '0193a1b2-0000-7000-8000-00000000c002'

const booking = {
  id: BOOKING, status: 'Active', customerId: CLIENT, partnerId: 'p', vehicleId: VEHICLE, vehicleClass: 'Compact',
  pickupLocationId: 'l', returnLocationId: 'l', pickupAt: '2026-11-28T08:00:00Z', returnAt: '2026-12-01T08:00:00Z', blockedUntil: '2026-12-01T10:00:00Z',
  holdExpiresAt: null, extras: [], promoCode: null, currency: 'MDL', totalPrice: 1200, depositAmount: 1000, priceLines: [], paidAmount: 1200,
  refundedAmount: 0, charges: [], cancellationReason: null, rejectionReason: null, contractNumber: 'CTR-1', confirmedAt: '', startedAt: '2026-11-28T08:00:00Z',
  returnedAt: null, rebookedFromId: null, createdAt: '', paymentMethod: 'Card', pickupMileage: 1000, pickupFuelLevel: 100,
}
const returnInspection = (status: string) => ({
  id: 'ri', kind: 'Return', status, partnerId: 'p', vehicleId: VEHICLE, bookingId: BOOKING, customerId: CLIENT, inspectorId: null, mileage: 2000, fuelLevelPercent: 80,
  energySource: 'Fuel', isClean: false, notes: 'zgârietură ușă', checklist: [], damages: [], damageCount: 0, maxSeverity: 0, hasSevereDamage: false, pickupInspectionId: 'pi',
  drivenKm: 1000, missingFuelPercent: 20, startedAt: '', completedAt: '', contentHash: null, confirmation: null,
})
const damageCase = (id: string, status: string, extra: Record<string, unknown> = {}) => ({
  id, partnerId: 'p', vehicleId: VEHICLE, bookingId: BOOKING, inspectionId: 'ri', damageId: `d-${id}`, description: `Daună ${id}`, severity: 2, status,
  suggestedCost: 350, estimatedCost: status === 'Open' ? null : 400, estimateNote: null, approvedAmount: null, clientCharge: 0, coveredByInsurance: false,
  currency: 'MDL', waiveReason: null, openedAt: '', estimatedAt: null, approvedAt: null, closedAt: null, isLate: false, ...extra,
})
const preview = (approved: number) => ({
  charges: [
    { kind: 'ExtraKm', description: '100 km × 2.00', amount: 200 },
    { kind: 'Fuel', description: '20% × 15.00', amount: 300 },
    ...(approved > 0 ? [{ kind: 'Damage', description: 'daune aprobate', amount: approved }] : []),
  ],
  totalFees: 500 + approved, depositAmount: 1000, fromDeposit: Math.min(1000, 500 + approved), toCharge: Math.max(0, 500 + approved - 1000),
  depositReleased: Math.max(0, 1000 - 500 - approved), currency: 'MDL', pickupMileage: 1000, pickupFuelLevel: 100, drivenKm: 1000, includedKm: 900, returnedAt: '', hoursLate: 0,
})

function server(cases: ReturnType<typeof damageCase>[]) {
  const state: { cases: Record<string, unknown>[] } = { cases }
  const api = fakeFetch({
    [`GET /api/booking/operator/bookings/${BOOKING}`]: () => ({ body: booking }),
    [`GET /api/identity/clients/${CLIENT}`]: () => ({ status: 404 }),
    [`GET /api/fleet/vehicles/${VEHICLE}`]: () => ({ body: { id: VEHICLE, make: 'Skoda', model: 'Octavia', registrationNumber: 'CAB123', mileage: 1000 } }),
    [`GET /api/payments/bookings/${BOOKING}`]: () => ({ body: { bookingId: BOOKING, payments: [], deposits: [], refunds: [] } }),
    [`GET /api/contracts/bookings/${BOOKING}`]: () => ({ status: 404 }),
    'GET /api/inspections': () => ({ body: [returnInspection('Completed')] }),
    'GET /api/inspections/damage-cases': () => ({ body: state.cases }),
    'GET /api/inspections/ri/new-damages': () => ({ body: { inspectionId: 'ri', pickupInspectionId: 'pi', damages: [], suggestedTotal: 0, currency: 'MDL' } }),
    [`POST /api/booking/operator/bookings/${BOOKING}/return-preview`]: ({ body }) => ({ body: preview((body as { approvedDamages: number }).approvedDamages) }),
    'POST /api/inspections/damage-cases/c1/approve': ({ body }) => {
      const amount = (body as { amount: number }).amount
      state.cases = state.cases.map((c) => (c.id === 'c1' ? { ...c, status: 'Approved', approvedAmount: amount, clientCharge: amount } : c))
      return { body: state.cases[0] }
    },
    'POST /api/inspections/damage-cases/c2/waive': () => {
      state.cases = state.cases.map((c) => (c.id === 'c2' ? { ...c, status: 'Waived', waiveReason: 'mică' } : c))
      return { body: state.cases[1] }
    },
    [`POST /api/booking/operator/bookings/${BOOKING}/finish-rental`]: () => ({ body: { ...booking, status: 'Completed' } }),
  })
  return { ...api, state }
}

function render(api: ReturnType<typeof server>) {
  return renderWithApp(<ReturnWizard />, {
    fetch: api.fetch,
    path: `/staff/bookings/${BOOKING}/return`,
    routePath: '/staff/bookings/:id/return',
    extraRoutes: [{ path: '/staff/bookings/:id', element: <p>booking detail</p> }],
  })
}

const step = (name: RegExp) => userEvent.click(screen.getAllByRole('button', { name }).find((b) => b.className.includes('mantine-Stepper-step'))!)

describe('ReturnWizard', () => {
  it('previews the fees from the inspection readings and adds the fines', async () => {
    const api = server([])
    render(api)
    await screen.findByText('Returnarea mașinii', { selector: 'h2' })

    await step(/Taxe/)
    const fees = await screen.findByTestId('fees-preview')
    expect(within(fees).getByTestId('fees-total')).toHaveTextContent('500,00')
    expect(within(fees).getByText(/Garanție eliberată: 500,00/)).toBeInTheDocument()

    await userEvent.clear(screen.getByLabelText('Amenzi de circulație'))
    await userEvent.type(screen.getByLabelText('Amenzi de circulație'), '150')
    await waitFor(() => expect(api.calls.filter((c) => c.path.endsWith('/return-preview')).at(-1)?.body).toEqual({ mileage: 2000, fuelLevelPercent: 80, isClean: false, trafficFines: 150, approvedDamages: 0 }))
  })

  it('approves an estimated case, waives the open one, then the preview includes the approved damage and the return finishes', async () => {
    const api = server([damageCase('c1', 'Estimated'), damageCase('c2', 'Open')])
    render(api)
    await screen.findByText('Returnarea mașinii', { selector: 'h2' })

    // Finish is blocked while a case is undecided
    await step(/Finalizare/)
    expect(await screen.findByText('2 cazuri nedecise: returnarea nu se poate finaliza.')).toBeInTheDocument()
    expect(screen.getByTestId('finish-rental')).toBeDisabled()

    await step(/Cazuri de daună/)
    const [estimated, open] = await screen.findAllByTestId('damage-case')
    expect(within(open).getByText('Așteaptă estimarea mecanicului')).toBeInTheDocument()

    await userEvent.click(within(estimated).getByRole('button', { name: 'Aprobă' }))
    let dialog = await screen.findByRole('dialog')
    expect(within(dialog).getByLabelText('Suma pentru client')).toHaveValue('400 MDL')
    await userEvent.click(within(dialog).getByRole('button', { name: 'Confirmă' }))
    await waitFor(() => expect(api.calls.find((c) => c.path.endsWith('/c1/approve'))?.body).toEqual({ amount: 400 }))

    await userEvent.click(within(screen.getAllByTestId('damage-case')[1]).getByRole('button', { name: 'Renunță' }))
    dialog = await screen.findByRole('dialog')
    const confirm = within(dialog).getByRole('button', { name: 'Confirmă' })
    expect(confirm).toBeDisabled() // a reason is required
    await userEvent.type(within(dialog).getByLabelText(/Motivul renunțării/), 'mică')
    await userEvent.click(confirm)
    expect(await screen.findByText('Toate cazurile sunt decise.')).toBeInTheDocument()

    await step(/Finalizare/)
    await waitFor(() => expect(screen.getByTestId('fees-total')).toHaveTextContent('900,00')) // 500 + 400 approved
    expect(api.calls.filter((c) => c.path.endsWith('/return-preview')).at(-1)?.body).toMatchObject({ approvedDamages: 400 })
    expect(screen.getByText(/De încasat în plus|Garanție eliberată: 100,00/)).toBeInTheDocument()

    await userEvent.click(screen.getByTestId('finish-rental'))
    expect(await screen.findByText('booking detail')).toBeInTheDocument()
    expect(api.calls.find((c) => c.path.endsWith('/finish-rental'))?.body).toEqual({ mileage: 2000, fuelLevelPercent: 80, isClean: false, trafficFines: 0, notes: 'zgârietură ușă' })
  })
})
