import { screen, waitFor } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { LoginPage } from './LoginPage'
import { fakeFetch, renderWithApp } from '../../test/render'
import type { UserDto } from '../../api/types'

const user = (role: UserDto['role']): UserDto => ({
  id: '0193a1b2-0000-7000-8000-000000000001',
  email: 'op@demo.md',
  firstName: 'Ana',
  lastName: 'Rusu',
  role,
  partnerId: null,
  isActive: true,
  clientProfile: null,
  createdAt: '2026-11-01T10:00:00Z',
  preferredLanguage: 'ro',
  twoFactorEnabled: true, failedSignIns: 0,
})

const tokens = (role: UserDto['role'], extra: Record<string, unknown> = {}) => ({
  accessToken: 'access-1',
  accessTokenExpiresAt: new Date(Date.now() + 15 * 60_000).toISOString(),
  refreshToken: 'refresh-1',
  refreshTokenExpiresAt: new Date(Date.now() + 7 * 86_400_000).toISOString(),
  user: user(role),
  twoFactorRequired: false,
  twoFactorSetupRequired: false,
  twoFactorToken: null,
  twoFactorSetup: null,
  recoveryCodes: null,
  tokenType: 'Bearer',
  ...extra,
})

const staffRoute = [{ path: '/staff', element: <p>staff home</p> }]
const homeRoute = [{ path: '/', element: <p>client home</p> }]

async function signIn(email = 'op@demo.md', password = 'Parola!Corecta1') {
  await userEvent.type(screen.getByLabelText('E-mail'), email)
  await userEvent.type(screen.getByLabelText('Parola'), password)
  await userEvent.click(screen.getByRole('button', { name: 'Intră în cont' }))
}

describe('LoginPage (two steps)', () => {
  it('asks for the 2FA code after the password, then signs in and goes to the staff home', async () => {
    const api = fakeFetch({
      'POST /api/identity/auth/login': () => ({ body: { ...tokens('Operator'), accessToken: null, refreshToken: null, user: null, twoFactorRequired: true, twoFactorToken: 'step-token' } }),
      'POST /api/identity/auth/login/2fa': ({ body }) =>
        (body as { code: string }).code === '123456' ? { body: tokens('Operator') } : { status: 401, body: { title: 'Identity.TwoFactor.InvalidCode', status: 401 } },
    })
    const { session } = renderWithApp(<LoginPage />, { fetch: api.fetch, path: '/login', routePath: '/login', extraRoutes: staffRoute })

    await signIn()
    expect(await screen.findByText('Verificare în doi pași')).toBeInTheDocument()
    expect(session.current).toBeNull() // no token after the password alone

    // wrong code: precise message, still on the code step
    const pins = screen.getAllByRole('textbox')
    await userEvent.type(pins[0], '000000')
    expect(await screen.findByText('Codul nu e corect sau a expirat.')).toBeInTheDocument()

    await userEvent.type(screen.getAllByRole('textbox')[0], '123456')
    expect(await screen.findByText('staff home')).toBeInTheDocument()
    expect(session.current?.accessToken).toBe('access-1')
    const twoFactorCalls = api.calls.filter((c) => c.path === '/api/identity/auth/login/2fa')
    expect(twoFactorCalls.at(-1)?.body).toEqual({ twoFactorToken: 'step-token', code: '123456' })
  })

  it('accepts a recovery code instead of the authenticator code', async () => {
    const api = fakeFetch({
      'POST /api/identity/auth/login': () => ({ body: { ...tokens('Client'), accessToken: null, twoFactorRequired: true, twoFactorToken: 't' } }),
      'POST /api/identity/auth/login/2fa': () => ({ body: tokens('Client') }),
    })
    renderWithApp(<LoginPage />, { fetch: api.fetch, path: '/login', routePath: '/login', extraRoutes: homeRoute })

    await signIn()
    await userEvent.click(await screen.findByText('Folosește un cod de recuperare'))
    await userEvent.type(screen.getByLabelText('Cod de recuperare'), 'ABCD-EFGH')
    await userEvent.click(screen.getByRole('button', { name: 'Verifică' }))

    expect(await screen.findByText('client home')).toBeInTheDocument()
    expect(api.calls.at(-1)?.body).toEqual({ twoFactorToken: 't', code: 'ABCD-EFGH' })
  })

  it('forces the 2FA setup for an operator: QR + key, first code, recovery codes, then signed in', async () => {
    const api = fakeFetch({
      'POST /api/identity/auth/login': () => ({
        body: {
          ...tokens('Operator'),
          accessToken: null,
          twoFactorSetupRequired: true,
          twoFactorToken: 'setup-token',
          twoFactorSetup: { secret: 'JBSWY3DPEHPK3PXP', otpAuthUri: 'otpauth://totp/RentCar:op@demo.md?secret=JBSWY3DPEHPK3PXP&issuer=RentCar', issuer: 'RentCar', account: 'op@demo.md' },
        },
      }),
      'POST /api/identity/auth/login/2fa/setup': () => ({ body: tokens('Operator', { recoveryCodes: ['AAAA-1111', 'BBBB-2222'] }) }),
    })
    const { session } = renderWithApp(<LoginPage />, { fetch: api.fetch, path: '/login', routePath: '/login', extraRoutes: staffRoute })

    await signIn()
    expect(await screen.findByText('Configurează verificarea în doi pași')).toBeInTheDocument()
    expect(screen.getByTestId('totp-secret')).toHaveTextContent('JBSWY3DPEHPK3PXP')

    await userEvent.type(screen.getAllByRole('textbox')[0], '654321')
    expect(await screen.findByText('Codurile de recuperare')).toBeInTheDocument()
    expect(screen.getAllByTestId('recovery-code').map((e) => e.textContent)).toEqual(['AAAA-1111', 'BBBB-2222'])
    expect(session.current).toBeNull() // signed in only after the codes were shown

    await userEvent.click(screen.getByRole('button', { name: 'Le-am salvat, continuă' }))
    expect(await screen.findByText('staff home')).toBeInTheDocument()
    expect(session.current?.user.role).toBe('Operator')
  })

  it('shows the precise message for wrong credentials and for a locked account', async () => {
    let attempt = 0
    const api = fakeFetch({
      'POST /api/identity/auth/login': () =>
        ++attempt === 1
          ? { status: 401, body: { title: 'Identity.InvalidCredentials', status: 401, detail: 'Invalid email or password.' } }
          : { status: 429, body: { title: 'Identity.LockedOut', status: 429, correlationId: 'corr-1' } },
    })
    renderWithApp(<LoginPage />, { fetch: api.fetch, path: '/login', routePath: '/login' })

    await signIn()
    expect(await screen.findByText('E-mailul sau parola nu sunt corecte.')).toBeInTheDocument()
    await userEvent.click(screen.getByRole('button', { name: 'Intră în cont' }))
    expect(await screen.findByText(/Contul e blocat temporar/)).toBeInTheDocument()
  })

  it('validates the form before calling the API', async () => {
    const api = fakeFetch({})
    renderWithApp(<LoginPage />, { fetch: api.fetch, path: '/login', routePath: '/login' })
    await userEvent.click(screen.getByRole('button', { name: 'Intră în cont' }))
    await waitFor(() => expect(screen.getAllByText('Câmp obligatoriu').length).toBeGreaterThan(0))
    expect(api.calls).toHaveLength(0)
  })
})
