import { screen, waitFor, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { UsersPage } from './UsersPage'
import { fakeFetch, renderWithApp } from '../../test/render'

const PARTNER = '0193a1b2-0000-7000-8000-0000000000aa'

const user = (id: string, overrides: Record<string, unknown> = {}) => ({
  id, email: `${id}@demo.md`, firstName: id, lastName: 'Demo', role: 'Operator', partnerId: PARTNER, isActive: true, clientProfile: null, createdAt: '',
  preferredLanguage: 'ro', twoFactorEnabled: true, lastLoginAt: '2026-12-01T08:00:00Z', lockoutEndUtc: null, failedSignIns: 0, ...overrides,
})

function server() {
  const state = {
    users: [
      user('ana'),
      user('vasile', { role: 'Mechanic', twoFactorEnabled: false, lockoutEndUtc: new Date(Date.now() + 600_000).toISOString(), failedSignIns: 5 }),
    ],
  }
  const api = fakeFetch({
    'GET /api/identity/users': () => ({ body: { items: state.users, page: 1, pageSize: 25, totalCount: state.users.length } }),
    'GET /api/partners': () => ({ body: { items: [{ id: PARTNER, name: 'AutoRent Demo SRL', idno: '1', status: 'Active', locationCount: 3 }], page: 1, pageSize: 100, totalCount: 1 } }),
    'POST /api/identity/users/ana/two-factor/reset': () => {
      state.users = state.users.map((u) => (u.id === 'ana' ? { ...u, twoFactorEnabled: false } : u))
      return { body: state.users[0] }
    },
    'POST /api/identity/users/vasile/unlock': () => {
      state.users = state.users.map((u) => (u.id === 'vasile' ? { ...u, lockoutEndUtc: null, failedSignIns: 0 } : u))
      return { body: state.users[1] }
    },
    'POST /api/identity/users': ({ body }) => ({ status: 201, body: user('nou', body as Record<string, unknown>) }),
  })
  return { ...api, state }
}

const render = (api: ReturnType<typeof server>, path = '/staff/users') => renderWithApp(<UsersPage />, { fetch: api.fetch, path, routePath: '/staff/users' })
const lastCall = (api: ReturnType<typeof server>, method: string, path: string) => api.calls.filter((c) => c.method === method && c.path === path).at(-1)

describe('Admin users page', () => {
  it('lists the accounts with their state and sends the filters from the URL', async () => {
    const api = server()
    render(api, `/staff/users?role=Mechanic&partner=${PARTNER}&state=locked`)

    const rows = await screen.findAllByTestId('user-row')
    expect(rows).toHaveLength(2)
    expect(within(rows[1]).getByText('Blocat')).toBeInTheDocument()
    expect(within(rows[0]).getByText('2FA')).toBeInTheDocument()
    expect(within(rows[0]).getByText('AutoRent Demo SRL')).toBeInTheDocument()
    expect(lastCall(api, 'GET', '/api/identity/users')!.search).toBe(`?Role=Mechanic&PartnerId=${PARTNER}&LockedOut=true&Page=1&PageSize=25`)
  })

  it('resets the 2FA of an operator only with a reason, and unlocks a locked account', async () => {
    const api = server()
    render(api)
    const [ana, vasile] = await screen.findAllByTestId('user-row')

    await userEvent.click(within(ana).getByRole('button', { name: 'Resetează 2FA' }))
    const dialog = await screen.findByRole('dialog')
    expect(within(dialog).getByText(/Sesiunile lui se închid/)).toBeInTheDocument()
    const confirm = within(dialog).getByRole('button', { name: 'Confirmă' })
    expect(confirm).toBeDisabled()
    await userEvent.type(within(dialog).getByRole('textbox'), 'Telefon pierdut')
    await userEvent.click(confirm)
    await waitFor(() => expect(lastCall(api, 'POST', '/api/identity/users/ana/two-factor/reset')?.body).toEqual({ reason: 'Telefon pierdut' }))
    await waitFor(() => expect(within(screen.getAllByTestId('user-row')[0]).queryByText('2FA')).not.toBeInTheDocument())

    expect(within(vasile).queryByRole('button', { name: 'Resetează 2FA' })).not.toBeInTheDocument() // no 2FA to reset
    await userEvent.click(within(vasile).getByRole('button', { name: 'Deblochează' }))
    await userEvent.click(within(await screen.findByRole('dialog')).getByRole('button', { name: 'Confirmă' }))
    await waitFor(() => expect(within(screen.getAllByTestId('user-row')[1]).queryByText('Blocat')).not.toBeInTheDocument())
  })

  it('creates an operator for a company', async () => {
    const api = server()
    render(api)
    await screen.findAllByTestId('user-row')

    await userEvent.click(screen.getByTestId('new-staff'))
    const dialog = await screen.findByRole('dialog')
    await userEvent.click(within(dialog).getAllByLabelText(/^Firma/)[0])
    await userEvent.click((await screen.findAllByRole('option', { name: 'AutoRent Demo SRL', hidden: true })).at(-1)!)
    await userEvent.type(within(dialog).getByRole('textbox', { name: /Prenume/ }), 'Ion')
    await userEvent.type(within(dialog).getByRole('textbox', { name: /^Nume/ }), 'Rusu')
    await userEvent.type(within(dialog).getByRole('textbox', { name: /E-mail/ }), 'ion.rusu@autorent.md')
    await userEvent.type(within(dialog).getByLabelText(/Parola inițială/), 'Str0ng!Pass#1')
    await userEvent.click(within(dialog).getByTestId('create-staff'))

    await waitFor(() =>
      expect(lastCall(api, 'POST', '/api/identity/users')?.body).toEqual({
        email: 'ion.rusu@autorent.md', password: 'Str0ng!Pass#1', firstName: 'Ion', lastName: 'Rusu', role: 'Operator', partnerId: PARTNER,
      }),
    )
  })
})
