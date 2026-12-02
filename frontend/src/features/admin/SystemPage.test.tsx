import { screen, waitFor, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { SystemPage } from './SystemPage'
import { fakeFetch, renderWithApp } from '../../test/render'

const message = (id: string) => ({
  id, module: 'Booking', type: 'RentCar.Shared.Contracts.BookingConfirmedIntegrationEvent, RentCar.Shared', occurredOnUtc: '2026-12-01T08:00:00Z', attempts: 10,
  nextAttemptAtUtc: '2026-12-01T09:00:00Z', lastError: 'Npgsql: connection refused', isDeadLettered: true,
})

function server() {
  const state = { dead: [message('m1'), message('m2')] }
  const api = fakeFetch({
    'GET /api/admin/system/outbox': () => ({
      body: [
        { module: 'Booking', pending: 1, deadLettered: state.dead.length, oldestPendingUtc: '2026-12-01T08:00:00Z' },
        { module: 'Payments', pending: 0, deadLettered: 0, oldestPendingUtc: null },
      ],
    }),
    'GET /api/admin/system/outbox/Booking/messages': ({ search }) => ({ body: search.includes('deadLettered=true') ? state.dead : [] }),
    'POST /api/admin/system/outbox/Booking/messages/m1/retry': () => {
      state.dead = state.dead.filter((m) => m.id !== 'm1')
      return { body: { module: 'Booking', requeued: 1 } }
    },
    'POST /api/admin/system/outbox/Booking/retry-dead-lettered': () => {
      const requeued = state.dead.length
      state.dead = []
      return { body: { module: 'Booking', requeued } }
    },
    'GET /api/notifications/topics': () => ({ body: [{ topic: 'Otp', audience: 'Client', defaultChannels: ['Email'], isCritical: true }] }),
    'GET /api/notifications/admin/log': () => ({
      body: {
        items: [
          { id: 'n1', topic: 'Otp', channel: 'Sms', recipientUserId: null, destination: '+37369990000', subject: 'Cod', body: null, language: 'ro', status: 'Abandoned', attempts: 5,
            queuedAt: '2026-12-01T08:00:00Z', nextAttemptAt: null, sentAt: null, lastError: 'rejected', providerReference: null, attachments: [], idempotencyKey: 'k' },
        ],
        page: 1, pageSize: 25, totalCount: 1,
      },
    }),
    'POST /api/notifications/admin/log/n1/resend': () => ({ body: {} }),
  })
  return { ...api, state }
}

const render = (api: ReturnType<typeof server>, tab: string) => renderWithApp(<SystemPage />, { fetch: api.fetch, path: `/staff/system?tab=${tab}`, routePath: '/staff/system' })

describe('Admin system page', () => {
  it('shows every module outbox, the dead-lettered messages and retries one or all of them', async () => {
    const api = server()
    render(api, 'outbox')

    const modules = await screen.findAllByTestId('outbox-module')
    expect(modules).toHaveLength(2)
    expect(within(modules[0]).getByText('2 eșuate')).toBeInTheDocument()
    await userEvent.click(within(modules[0]).getByText('Booking'))
    const messages = await screen.findAllByTestId('outbox-message')
    expect(within(messages[0]).getByText('BookingConfirmedIntegrationEvent')).toBeInTheDocument()
    expect(within(messages[0]).getByText('Npgsql: connection refused')).toBeInTheDocument()

    await userEvent.click(within(messages[0]).getByRole('button', { name: 'Reia' }))
    await waitFor(() => expect(api.calls.some((c) => c.method === 'POST' && c.path.endsWith('/m1/retry'))).toBe(true))

    await userEvent.click(await screen.findByRole('button', { name: 'Reia toate' }))
    const dialog = await screen.findByRole('dialog')
    expect(within(dialog).getByText(/mesaje eșuate ale modulului Booking/)).toBeInTheDocument()
    await userEvent.click(within(dialog).getByRole('button', { name: 'Confirmă' }))
    await waitFor(() => expect(api.calls.some((c) => c.method === 'POST' && c.path.endsWith('/retry-dead-lettered'))).toBe(true))
  })

  it('lists the notification log and resends an abandoned message', async () => {
    const api = server()
    render(api, 'notifications')

    const row = await screen.findByTestId('notification-row')
    expect(within(row).getByText('Abandonată')).toBeInTheDocument()
    expect(within(row).getByText('+37369990000')).toBeInTheDocument()
    await userEvent.click(within(row).getByTestId('resend'))
    await waitFor(() => expect(api.calls.some((c) => c.method === 'POST' && c.path === '/api/notifications/admin/log/n1/resend')).toBe(true))
    expect(await screen.findByText('Notificarea a fost pusă din nou în coadă.')).toBeInTheDocument()
  })
})
