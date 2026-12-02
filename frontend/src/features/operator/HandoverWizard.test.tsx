import { fireEvent, screen, waitFor, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { HandoverWizard } from './HandoverWizard'
import { fakeFetch, renderWithApp } from '../../test/render'

const BOOKING = '0193a1b2-0000-7000-8000-00000000b001'
const CLIENT = '0193a1b2-0000-7000-8000-00000000c001'
const VEHICLE = '0193a1b2-0000-7000-8000-00000000d001'
const CONTRACT = '0193a1b2-0000-7000-8000-00000000e001'
const PAYMENT = '0193a1b2-0000-7000-8000-00000000f001'

const booking = {
  id: BOOKING, status: 'Confirmed', customerId: CLIENT, partnerId: 'p', vehicleId: VEHICLE, vehicleClass: 'Compact',
  pickupLocationId: 'l', returnLocationId: 'l', pickupAt: '2026-12-05T08:00:00Z', returnAt: '2026-12-08T08:00:00Z', blockedUntil: '2026-12-08T10:00:00Z',
  holdExpiresAt: null, extras: [], promoCode: null, currency: 'MDL', totalPrice: 1200, depositAmount: 3000, priceLines: [], paidAmount: 1200,
  refundedAmount: 0, charges: [], cancellationReason: null, rejectionReason: null, contractNumber: null, confirmedAt: '2026-12-01T08:00:00Z',
  startedAt: null, returnedAt: null, rebookedFromId: null, createdAt: '2026-12-01T07:00:00Z', paymentMethod: 'Cash', pickupMileage: null, pickupFuelLevel: null,
}
const client = {
  id: CLIENT, email: 'maria@demo.md', firstName: 'Maria', lastName: 'Popa', role: 'Client', partnerId: null, isActive: true, createdAt: '', preferredLanguage: 'ro', twoFactorEnabled: false, failedSignIns: 0,
  clientProfile: { phone: '+373 69 000 111', idnp: '2000000000001', dateOfBirth: '1990-05-01', licenseNumber: 'MD1', licenseCategory: 'B', licenseIssuedOn: '2010-06-01',
    verificationStatus: 'Approved', verificationNote: null, verifiedAt: null, isBlacklisted: false, blacklistReason: null, blacklistedAt: null, loyaltyPoints: 10, loyaltyTier: 'Bronze', corporateAccountId: null },
}
const vehicle = { id: VEHICLE, partnerId: 'p', currentLocationId: 'l', vin: 'V', registrationNumber: 'CAB123', make: 'Skoda', model: 'Octavia', year: 2023, mileage: 12000,
  fuelType: 'Diesel', transmission: 'Automatic', seats: 5, class: 'Compact', color: 'Alb', photos: [], features: [], status: 'Reserved', documents: [], createdAt: '', updatedAt: null }

function contract(signed: boolean, missing: string[]) {
  return { id: CONTRACT, bookingId: BOOKING, partnerId: 'p', customerId: CLIENT, number: 'CTR-2026-000001', kind: 'Standard', status: signed ? 'Signed' : 'PendingSignature',
    version: 1, contentHash: 'abc', requiredSignatures: ['Otp', 'Handwritten'], missingSignatures: missing, hasUnsignedAddenda: false, terms: {}, signatures: [], addenda: [],
    generatedAt: '', signedAt: null, activatedAt: null, closedAt: null, voidedAt: null, voidReason: null }
}
const payment = (status: string) => ({ id: PAYMENT, bookingId: BOOKING, partnerId: 'p', amount: 1200, currency: 'MDL', method: 'Cash', status, description: 'Rental payment',
  externalReference: null, gateway: null, failureCode: null, refundedAmount: 0, createdAt: '2026-12-01T07:00:00Z', completedAt: null })
const pickupInspection = { id: 'i1', kind: 'Pickup', status: 'Completed', partnerId: 'p', vehicleId: VEHICLE, bookingId: BOOKING, customerId: CLIENT, inspectorId: null, mileage: 12050,
  fuelLevelPercent: 90, energySource: 'Fuel', isClean: true, notes: null, checklist: [], damages: [], damageCount: 0, maxSeverity: 0, hasSevereDamage: false, pickupInspectionId: null,
  drivenKm: null, missingFuelPercent: null, startedAt: '', completedAt: '', contentHash: null, confirmation: null }

/** A server whose answers change after the actions, like the real one. */
function server(initial: { signed?: boolean; missing?: string[]; paymentStatus?: string; inspected?: boolean } = {}) {
  const state = { missing: initial.missing ?? ['Otp', 'Handwritten'], signed: initial.signed ?? false, paymentStatus: initial.paymentStatus ?? 'Pending', inspected: initial.inspected ?? false }
  const api = fakeFetch({
    [`GET /api/booking/operator/bookings/${BOOKING}`]: () => ({ body: booking }),
    [`GET /api/identity/clients/${CLIENT}`]: () => ({ body: client }),
    [`GET /api/fleet/vehicles/${VEHICLE}`]: () => ({ body: vehicle }),
    [`GET /api/payments/bookings/${BOOKING}`]: () => ({ body: { bookingId: BOOKING, payments: [payment(state.paymentStatus)], deposits: [], refunds: [] } }),
    [`GET /api/contracts/bookings/${BOOKING}`]: () => ({ body: contract(state.signed, state.missing) }),
    'GET /api/inspections': () => ({ body: state.inspected ? [pickupInspection] : [] }),
    [`POST /api/payments/operator/payments/${PAYMENT}/confirm`]: () => {
      state.paymentStatus = 'Completed'
      return { body: payment('Completed') }
    },
    [`POST /api/contracts/${CONTRACT}/handwritten-signature`]: () => {
      state.missing = state.missing.filter((m) => m !== 'Handwritten')
      state.signed = state.missing.length === 0
      return { body: contract(state.signed, state.missing) }
    },
    [`POST /api/booking/operator/bookings/${BOOKING}/start-rental`]: () => ({ body: { ...booking, status: 'Active' } }),
  })
  return { ...api, state }
}

function render(api: ReturnType<typeof server>) {
  return renderWithApp(<HandoverWizard />, {
    fetch: api.fetch,
    path: `/staff/bookings/${BOOKING}/handover`,
    routePath: '/staff/bookings/:id/handover',
    extraRoutes: [{ path: '/staff/bookings/:id', element: <p>booking detail</p> }],
  })
}

const step = (name: RegExp) => userEvent.click(screen.getAllByRole('button', { name }).find((b) => b.className.includes('mantine-Stepper-step'))!)

describe('HandoverWizard', () => {
  it('shows per step what is ready and what is missing, and keeps the start disabled', async () => {
    render(server())

    expect(await screen.findByText('Documentele clientului sunt aprobate.')).toBeInTheDocument()
    const steps = screen.getAllByRole('button').filter((b) => b.className.includes('mantine-Stepper-step'))
    expect(within(steps[0]).getByText('Gata')).toBeInTheDocument() // client
    await waitFor(() => expect(within(steps[1]).getByText('Lipsește')).toBeInTheDocument()) // contract
    expect(within(steps[2]).getByText('Lipsește')).toBeInTheDocument() // cash not confirmed
    expect(within(steps[3]).getByText('Lipsește')).toBeInTheDocument() // no inspection

    await step(/Start închiriere/)
    expect(screen.getAllByTestId('requirement-missing').length).toBeGreaterThanOrEqual(3)
    expect(screen.getByTestId('start-rental')).toBeDisabled()
  })

  it('confirms the cash payment after asking, then the payment step is ready', async () => {
    const api = server()
    render(api)
    await screen.findByText('Documentele clientului sunt aprobate.')

    await step(/Plată și garanție/)
    expect(await screen.findByText(/Plată în numerar de confirmat/)).toBeInTheDocument()
    await userEvent.click(screen.getByRole('button', { name: 'Confirmă încasarea' }))
    const dialog = await screen.findByRole('dialog')
    expect(within(dialog).getByText(/Confirmi că ai încasat/)).toBeInTheDocument()
    await userEvent.click(within(dialog).getByRole('button', { name: 'Confirmă' }))

    expect(await screen.findByText('Plata e încasată.')).toBeInTheDocument()
    expect(api.calls.some((c) => c.method === 'POST' && c.path === `/api/payments/operator/payments/${PAYMENT}/confirm`)).toBe(true)
  })

  it('saves the client\x27s drawn signature as a PNG', async () => {
    const api = server({ missing: ['Handwritten'] })
    const ctx = { scale: vi.fn(), beginPath: vi.fn(), moveTo: vi.fn(), lineTo: vi.fn(), stroke: vi.fn(), clearRect: vi.fn() }
    vi.spyOn(HTMLCanvasElement.prototype, 'getContext').mockReturnValue(ctx as unknown as CanvasRenderingContext2D)
    vi.spyOn(HTMLCanvasElement.prototype, 'toDataURL').mockReturnValue('data:image/png;base64,iVBORw0KGgo=')
    render(api)
    await screen.findByText('Documentele clientului sunt aprobate.')

    await step(/Contract/)
    const pad = await screen.findByTestId('signature-pad')
    const save = screen.getByRole('button', { name: 'Salvează semnătura' })
    expect(save).toBeDisabled() // nothing drawn yet
    fireEvent.pointerDown(pad, { clientX: 10, clientY: 10, pointerId: 1 })
    fireEvent.pointerMove(pad, { clientX: 60, clientY: 40, pointerId: 1 })
    fireEvent.pointerUp(pad, { pointerId: 1 })
    await userEvent.click(save)

    await waitFor(() => expect(api.calls.find((c) => c.path === `/api/contracts/${CONTRACT}/handwritten-signature`)?.body).toEqual({ imageBase64: 'data:image/png;base64,iVBORw0KGgo=' }))
    expect(await screen.findByText('Contractul e semnat.')).toBeInTheDocument()
    vi.restoreAllMocks()
  })

  it('starts the rental with the inspection readings and the deposit card when everything is ready', async () => {
    const api = server({ signed: true, missing: [], paymentStatus: 'Completed', inspected: true })
    render(api)
    await screen.findByText('Documentele clientului sunt aprobate.')

    await step(/Start închiriere/)
    await waitFor(() => expect(screen.getByTestId('start-rental')).toBeEnabled())
    expect(screen.queryAllByTestId('requirement-missing')).toHaveLength(0)
    await userEvent.click(screen.getByTestId('start-rental'))

    expect(await screen.findByText('booking detail')).toBeInTheDocument()
    expect(api.calls.find((c) => c.path.endsWith('/start-rental'))?.body).toEqual({
      mileage: 12050,
      fuelLevelPercent: 90,
      notes: null,
      depositMethod: 'Card',
      cardToken: '4242424242424242',
    })
  })
})
