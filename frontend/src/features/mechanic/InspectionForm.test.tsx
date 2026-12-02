import { screen, waitFor, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { StaffInspectionPage } from './InspectionsPages'
import { fakeFetch, renderWithApp } from '../../test/render'

const VEHICLE = '0193a1b2-0000-7000-8000-00000000d003'

const damage = (id: string, zone: string, component: string, type: string, severity: number, description: string, isNew = false) => ({
  id, zone, component, type, severity, description, isNew, photoCount: 0, recordedAt: '2026-12-01T09:00:00Z', isLate: false,
})

const inspection = (overrides: Record<string, unknown> = {}) => ({
  id: 'ri', kind: 'Return', status: 'Draft', partnerId: 'p', vehicleId: VEHICLE, bookingId: 'b1', customerId: 'c1', inspectorId: 'm1',
  mileage: null as number | null, fuelLevelPercent: null as number | null, energySource: 'Fuel', isClean: null as boolean | null, notes: null as string | null,
  checklist: [
    { code: 'LIGHTS', category: 'Exterior', label: 'Lumini', result: 'NotChecked', note: null as string | null },
    { code: 'TYRES', category: 'Exterior', label: 'Anvelope', result: 'NotChecked', note: null as string | null },
  ],
  damages: [] as ReturnType<typeof damage>[], damageCount: 0, maxSeverity: 0, hasSevereDamage: false, pickupInspectionId: 'pi', drivenKm: null, missingFuelPercent: null,
  startedAt: '2026-12-01T09:00:00Z', completedAt: null, contentHash: null, confirmation: null, reason: null, ...overrides,
})

function server() {
  const state = { inspection: inspection() }
  const api = fakeFetch({
    'GET /api/inspections/ri': () => ({ body: state.inspection }),
    'GET /api/inspections/pi': () => ({ body: inspection({ id: 'pi', kind: 'Pickup', status: 'Completed', pickupInspectionId: null, damages: [damage('pd1', 'Left', 'Mirror', 'Scratch', 2, 'zgârietură veche')] }) }),
    'GET /api/fleet/vehicles': () => ({ body: { items: [{ id: VEHICLE, registrationNumber: 'CAB 123', make: 'Skoda', model: 'Octavia', status: 'Rented' }], page: 1, pageSize: 100, totalCount: 1 } }),
    'PUT /api/inspections/ri/readings': ({ body }) => {
      const b = body as { mileage: number; fuelLevelPercent: number; isClean: boolean; notes: string | null }
      state.inspection = { ...state.inspection, mileage: b.mileage, fuelLevelPercent: b.fuelLevelPercent, isClean: b.isClean, notes: b.notes }
      return { body: state.inspection }
    },
    'PUT /api/inspections/ri/checklist': ({ body }) => {
      const items = (body as { items: { code: string; result: string; note: string | null }[] }).items
      state.inspection = { ...state.inspection, checklist: state.inspection.checklist.map((c) => ({ ...c, ...(items.find((i) => i.code === c.code) ?? {}) })) }
      return { body: state.inspection }
    },
    'POST /api/inspections/ri/damages': ({ body }) => {
      const b = body as { zone: string; component: string; type: string; severity: number; description: string }
      state.inspection = { ...state.inspection, damages: [...state.inspection.damages, damage(`d${state.inspection.damages.length + 1}`, b.zone, b.component, b.type, b.severity, b.description)] }
      return { body: state.inspection }
    },
    'POST /api/inspections/ri/complete': () => {
      state.inspection = { ...state.inspection, status: 'Completed', damages: state.inspection.damages.map((d) => ({ ...d, isNew: d.zone === 'Front' })) }
      return { body: state.inspection }
    },
  })
  return { ...api, state }
}

const render = (api: ReturnType<typeof server>) =>
  renderWithApp(<StaffInspectionPage />, { fetch: api.fetch, path: '/staff/inspections/ri', routePath: '/staff/inspections/:id' })

const lastBody = (api: ReturnType<typeof server>, method: string, path: string) => api.calls.filter((c) => c.method === method && c.path === path).at(-1)?.body

describe('Inspection form (tablet)', () => {
  it('records the readings with big controls and the checklist with a note for a problem', async () => {
    const api = server()
    render(api)
    expect(await screen.findByText(/CAB 123 · Skoda Octavia · Rezervarea #B1/)).toBeInTheDocument()

    await userEvent.type(screen.getByLabelText(/Kilometraj/), '12500')
    await userEvent.click(screen.getByRole('button', { name: 'Combustibil 50%' }))
    expect(screen.getByText('Combustibil: 50%')).toBeInTheDocument()
    await userEvent.click(screen.getByLabelText('Curată'))
    await userEvent.click(screen.getByRole('button', { name: 'Salvează citirile' }))
    await waitFor(() => expect(lastBody(api, 'PUT', '/api/inspections/ri/readings')).toEqual({ mileage: 12500, fuelLevelPercent: 50, isClean: false, notes: null }))

    const [lights] = screen.getAllByTestId('checklist-item')
    expect(screen.getByText('2 fără răspuns')).toBeInTheDocument()
    await userEvent.click(within(lights).getByText('Problemă'))
    await userEvent.type(within(lights).getByLabelText('Ce nu e în regulă? (opțional)'), 'Far stânga ars')
    await userEvent.click(screen.getByRole('button', { name: 'Restul sunt în regulă' }))
    expect(screen.queryByText(/fără răspuns/)).not.toBeInTheDocument()
    await userEvent.click(screen.getByRole('button', { name: 'Salvează verificările' }))
    await waitFor(() =>
      expect(lastBody(api, 'PUT', '/api/inspections/ri/checklist')).toEqual({
        items: [
          { code: 'LIGHTS', result: 'NotOk', note: 'Far stânga ars' },
          { code: 'TYRES', result: 'Ok', note: null },
        ],
      }),
    )
  })

  it('adds a damage from the sketch (zone → component → type and severity), marks a pickup damage and completes', async () => {
    const api = server()
    render(api)

    // A damage recorded at pickup that is still there: one tap, the same damage is added (so it is not "new").
    const pickupDamage = await screen.findByTestId('pickup-damage')
    await userEvent.click(within(pickupDamage).getByRole('button', { name: 'Încă prezentă' }))
    expect(await within(pickupDamage).findByText('Marcată')).toBeInTheDocument()
    expect(lastBody(api, 'POST', '/api/inspections/ri/damages')).toMatchObject({ zone: 'Left', component: 'Mirror', type: 'Scratch', severity: 2, description: 'zgârietură veche' })

    // A new damage: tap the front of the car, then the hood → the damage form.
    await userEvent.click(screen.getByRole('button', { name: /^Față:/ }))
    await userEvent.click(screen.getByRole('button', { name: 'Capotă' }))
    const dialog = await screen.findByRole('dialog')
    expect(within(dialog).getByText('Daună: Față · Capotă')).toBeInTheDocument()
    await userEvent.click(within(dialog).getByRole('button', { name: 'Lovitură' }))
    await userEvent.click(within(dialog).getByRole('button', { name: 'Gravitatea 4' }))
    expect(within(dialog).getByText(/mașina trece în „Avariată”/)).toBeInTheDocument()
    expect(within(dialog).getByText('Dacă lași gol: „Lovitură – Capotă”')).toBeInTheDocument()
    await userEvent.click(within(dialog).getByTestId('save-damage'))
    await waitFor(() => expect(screen.queryByRole('dialog')).not.toBeInTheDocument())
    expect(lastBody(api, 'POST', '/api/inspections/ri/damages')).toEqual({ zone: 'Front', component: 'Hood', type: 'Dent', severity: 4, description: 'Lovitură – Capotă', photos: null })
    expect(screen.getAllByTestId('damage-row')).toHaveLength(1) // the zone filter shows only the front damage

    // Completing needs the mileage first.
    expect(screen.getByTestId('complete-inspection')).toBeDisabled()
    await userEvent.type(screen.getByLabelText(/Kilometraj/), '12500')
    await userEvent.click(screen.getByRole('button', { name: 'Salvează citirile' }))
    await waitFor(() => expect(screen.getByTestId('complete-inspection')).toBeEnabled())
    await userEvent.click(screen.getByTestId('complete-inspection'))
    expect(await screen.findByText('Inspecția e finalizată: 1 daune noi, cazurile așteaptă estimarea.')).toBeInTheDocument()
    expect(screen.getByRole('link', { name: 'Estimează cazurile' })).toHaveAttribute('href', '/staff/damage-cases')
  })
})
