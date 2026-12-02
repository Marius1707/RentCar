import { screen, waitFor, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { WorkOrderPage } from './WorkOrdersPages'
import { fakeFetch, renderWithApp } from '../../test/render'

const VEHICLE = '0193a1b2-0000-7000-8000-00000000d004'
type Step = 'Open' | 'ScheduleWorkshop' | 'Diagnose' | 'ReserveParts' | 'PerformWork' | 'QualityCheck' | 'Close'

const done = (step: Step, note: string | null = null) => ({ step, state: 'Done', at: '2026-12-01T09:00:00Z', note })

const order = (overrides: Record<string, unknown> = {}) => ({
  id: 'wo', number: 'WO-2026-000042', kind: 'Repair', status: 'InProgress', currentStep: 'Diagnose', waitingFor: 'Mecanicul completează diagnosticul',
  partnerId: 'p', vehicleId: VEHICLE, title: 'Frâne care scârțâie', description: null, planTaskCode: null, damageCaseId: null, isExternal: false, workshopId: null,
  workshopName: null, mechanicId: 'm1', hourlyRate: 300, diagnosis: null, parts: [] as Record<string, unknown>[], laborHours: 0, workNotes: null, partsCost: 0, laborCost: 0,
  totalCost: 0, qualityInspectionId: null, qualityFindings: [] as string[], mileageAtService: 28500, affectedBookings: [], plannedStart: '2026-12-01T08:00:00Z',
  plannedEnd: '2026-12-01T12:00:00Z', estimatedDurationHours: 4, actualDurationHours: null, startedAt: '2026-12-01T08:00:00Z', closedAt: null, cancelReason: null,
  steps: [done('Open', 'Vehicul în service'), done('ScheduleWorkshop', 'Atelier intern')],
  ...overrides,
})

/** A server that runs a tiny version of the template method: each action records its input, "advance" moves to the next waiting step. */
function server() {
  const state = { order: order(), qualityPasses: false }
  const set = (o: Record<string, unknown>) => (state.order = { ...state.order, ...o })
  const api = fakeFetch({
    'GET /api/maintenance/work-orders/wo': () => ({ body: state.order }),
    'GET /api/fleet/vehicles': () => ({ body: { items: [{ id: VEHICLE, registrationNumber: 'CDE 456', make: 'Dacia', model: 'Logan', status: 'InService' }], page: 1, pageSize: 100, totalCount: 1 } }),
    'PUT /api/maintenance/work-orders/wo/diagnosis': ({ body }) => {
      const diagnosis = (body as { diagnosis: string }).diagnosis
      set({ diagnosis, currentStep: 'ReserveParts', waitingFor: null, steps: [...state.order.steps, done('Diagnose', diagnosis)] })
      return { body: state.order }
    },
    'POST /api/maintenance/work-orders/wo/parts': ({ body }) => {
      const p = body as { name: string; quantity: number; unitPrice: number }
      set({ parts: [...state.order.parts, { ...p, partNumber: null, reserved: false, total: p.quantity * p.unitPrice }], partsCost: p.quantity * p.unitPrice })
      return { body: state.order }
    },
    'PUT /api/maintenance/work-orders/wo/work-report': ({ body }) => {
      const { laborHours: hours, notes } = body as { laborHours: number; notes: string | null }
      set({
        laborHours: hours, workNotes: notes, laborCost: hours * 300, currentStep: 'QualityCheck', qualityInspectionId: 'qi', qualityFindings: [],
        waitingFor: 'Completați inspecția de control qi', steps: [...state.order.steps, done('PerformWork', `${hours} h manoperă`)],
      })
      return { body: state.order }
    },
    'POST /api/maintenance/work-orders/wo/advance': () => {
      if (state.order.currentStep === 'ReserveParts') {
        set({ currentStep: 'PerformWork', waitingFor: 'Mecanicul raportează manopera', steps: [...state.order.steps, done('ReserveParts', '1 piese rezervate')] })
        return { body: state.order }
      }
      if (state.order.currentStep === 'QualityCheck' && !state.qualityPasses) {
        // The server saves the failure (work reopened) and answers 409.
        set({ currentStep: 'PerformWork', qualityInspectionId: null, qualityFindings: ['Frâne: zgomot la frânare'], steps: state.order.steps.filter((s) => s.step !== 'PerformWork') })
        return { status: 409, body: { title: 'Maintenance.QualityCheckFailed', status: 409, detail: 'The quality check found problems; the work is reopened.' } }
      }
      set({ status: 'Closed', currentStep: 'Close', closedAt: '2026-12-01T15:00:00Z', waitingFor: null, steps: [...state.order.steps, done('QualityCheck'), done('Close', 'Cost total')] })
      return { body: state.order }
    },
  })
  return { ...api, state }
}

const render = (api: ReturnType<typeof server>) =>
  renderWithApp(<WorkOrderPage />, { fetch: api.fetch, path: '/staff/work-orders/wo', routePath: '/staff/work-orders/:id' })

const states = () => screen.getAllByTestId('wo-step').map((s) => s.getAttribute('data-state'))
const lastBody = (api: ReturnType<typeof server>, method: string, path: string) => api.calls.filter((c) => c.method === method && c.path === path).at(-1)?.body

describe('Work order stepper', () => {
  it('shows the template method steps: done, current with what it waits for, pending; skipped steps are marked', async () => {
    const api = server()
    api.state.order = order({ kind: 'TireChange', currentStep: 'ReserveParts', waitingFor: null, steps: [done('Open'), done('ScheduleWorkshop'), { step: 'Diagnose', state: 'Skipped', at: '2026-12-01T09:00:00Z', note: null }] })
    render(api)

    expect(await screen.findByText('WO-2026-000042 · Frâne care scârțâie')).toBeInTheDocument()
    expect(states()).toEqual(['done', 'done', 'skipped', 'current', 'pending', 'pending', 'pending'])
    expect(within(screen.getAllByTestId('wo-step')[2]).getByText('Nu se aplică')).toBeInTheDocument()
    expect(within(screen.getByTestId('current-step')).getByText('Piese')).toBeInTheDocument()
  })

  it('walks a repair: diagnosis → parts → advance → labour → quality check fails once, then passes and the order closes', async () => {
    const api = server()
    render(api)

    // Diagnose: the step waits for the diagnosis.
    expect(await screen.findByText('Așteaptă: Mecanicul completează diagnosticul')).toBeInTheDocument()
    expect(states()).toEqual(['done', 'done', 'current', 'pending', 'pending', 'pending', 'pending'])
    await userEvent.type(screen.getByLabelText('Diagnostic'), 'Plăcuțe uzate')
    await userEvent.click(screen.getByTestId('save-diagnosis'))
    await waitFor(() => expect(states()[3]).toBe('current'))
    expect(lastBody(api, 'PUT', '/api/maintenance/work-orders/wo/diagnosis')).toEqual({ diagnosis: 'Plăcuțe uzate' })

    // ReserveParts: a part with quantity and price, then "Continue" reserves them.
    await userEvent.type(screen.getByLabelText('Piesa'), 'Plăcuțe frână față')
    await userEvent.clear(screen.getByLabelText('Cantitate'))
    await userEvent.type(screen.getByLabelText('Cantitate'), '2')
    await userEvent.type(screen.getByLabelText('Preț unitar'), '450')
    await userEvent.click(screen.getByTestId('add-part'))
    expect(await screen.findByText('2 × 450,00 MDL = 900,00 MDL')).toBeInTheDocument()
    expect(lastBody(api, 'POST', '/api/maintenance/work-orders/wo/parts')).toEqual({ name: 'Plăcuțe frână față', partNumber: null, quantity: 2, unitPrice: 450 })
    await userEvent.click(screen.getByTestId('advance'))
    await waitFor(() => expect(states()[4]).toBe('current'))

    // PerformWork: the labour hours.
    await userEvent.type(screen.getByLabelText('Ore de manoperă'), '1.5')
    expect(screen.getByTestId('report-work')).toBeDisabled() // a repair needs the description of the work
    await userEvent.type(screen.getByLabelText(/Ce s-a reparat/), 'Plăcuțe înlocuite')
    await userEvent.click(screen.getByTestId('report-work'))
    await waitFor(() => expect(states()[5]).toBe('current'))
    expect(lastBody(api, 'PUT', '/api/maintenance/work-orders/wo/work-report')).toEqual({ laborHours: 1.5, notes: 'Plăcuțe înlocuite' })
    expect(screen.getByTestId('open-quality')).toHaveAttribute('href', '/staff/inspections/qi?workOrder=wo')

    // QualityCheck fails: the work step is reopened and the findings are shown.
    await userEvent.click(screen.getByTestId('advance'))
    expect(await screen.findByTestId('quality-failed')).toHaveTextContent('Frâne: zgomot la frânare')
    await waitFor(() => expect(states()[4]).toBe('current'))

    // The mechanic fixes it, reports again, the check passes and the order closes.
    api.state.qualityPasses = true
    await userEvent.clear(screen.getByLabelText('Ore de manoperă'))
    await userEvent.type(screen.getByLabelText('Ore de manoperă'), '2')
    await userEvent.click(screen.getByTestId('report-work'))
    await waitFor(() => expect(states()[5]).toBe('current'))
    await userEvent.click(screen.getByTestId('advance'))
    expect(await screen.findByTestId('order-closed')).toBeInTheDocument()
    expect(states()).toEqual(['done', 'done', 'done', 'done', 'done', 'done', 'done'])
    expect(screen.queryByTestId('advance')).not.toBeInTheDocument()
  })
})
