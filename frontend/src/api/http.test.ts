import { createApi, unwrap } from './http'
import { ApiError } from './errors'
import { SessionStore } from '../auth/session'
import { BASE, fakeFetch } from '../test/render'

const session = (accessExpiresInMs = 10 * 60_000) => {
  localStorage.clear()
  const store = new SessionStore()
  store.set({
    accessToken: 'old-access',
    accessTokenExpiresAt: new Date(Date.now() + accessExpiresInMs).toISOString(),
    refreshToken: 'refresh-1',
    refreshTokenExpiresAt: new Date(Date.now() + 86_400_000).toISOString(),
    user: { id: 'u', email: 'c@demo.md', firstName: 'C', lastName: 'D', role: 'Client', partnerId: null, isActive: true, clientProfile: null, createdAt: '', preferredLanguage: 'ro', twoFactorEnabled: false, failedSignIns: 0 },
  })
  return store
}

const refreshed = () => ({
  body: {
    accessToken: 'new-access',
    accessTokenExpiresAt: new Date(Date.now() + 15 * 60_000).toISOString(),
    refreshToken: 'refresh-2',
    refreshTokenExpiresAt: new Date(Date.now() + 86_400_000).toISOString(),
    user: { id: 'u', email: 'c@demo.md', firstName: 'C', lastName: 'D', role: 'Client', partnerId: null, isActive: true, clientProfile: null, createdAt: '', preferredLanguage: 'ro', twoFactorEnabled: false },
    tokenType: 'Bearer',
  },
})

describe('HTTP layer', () => {
  it('sends the bearer token, refreshes once after a 401 and retries the call', async () => {
    const store = session()
    const api = fakeFetch({
      'GET /api/booking/my-bookings': ({ headers }) => (headers.get('Authorization') === 'Bearer new-access' ? { body: [] } : { status: 401 }),
      'POST /api/identity/auth/refresh': refreshed,
    })
    const client = createApi(store, { fetch: api.fetch, baseUrl: BASE })

    await expect(unwrap(client.client.GET('/api/booking/my-bookings'))).resolves.toEqual([])
    expect(api.calls.map((c) => c.path)).toEqual(['/api/booking/my-bookings', '/api/identity/auth/refresh', '/api/booking/my-bookings'])
    expect(api.calls[1].body).toEqual({ refreshToken: 'refresh-1' })
    expect(store.current?.refreshToken).toBe('refresh-2') // rotated
  })

  it('refreshes before the call when the access token is about to expire, once for parallel calls', async () => {
    const store = session(5_000)
    const api = fakeFetch({ 'GET /api/booking/my-bookings': () => ({ body: [] }), 'POST /api/identity/auth/refresh': refreshed })
    const client = createApi(store, { fetch: api.fetch, baseUrl: BASE })

    await Promise.all([unwrap(client.client.GET('/api/booking/my-bookings')), unwrap(client.client.GET('/api/booking/my-bookings'))])
    expect(api.calls.filter((c) => c.path.endsWith('/refresh'))).toHaveLength(1)
    expect(api.calls.filter((c) => c.path.endsWith('/my-bookings')).every((c) => c.headers.get('Authorization') === 'Bearer new-access')).toBe(true)
  })

  it('ends the session when the refresh token is rejected', async () => {
    const store = session()
    const ended = vi.fn()
    store.subscribe((current, reason) => current === null && ended(reason))
    const api = fakeFetch({ 'GET /api/booking/my-bookings': () => ({ status: 401 }), 'POST /api/identity/auth/refresh': () => ({ status: 401 }) })
    const client = createApi(store, { fetch: api.fetch, baseUrl: BASE })

    await expect(unwrap(client.client.GET('/api/booking/my-bookings'))).rejects.toMatchObject({ status: 401 })
    expect(store.current).toBeNull()
    expect(ended).toHaveBeenCalledWith('expired')
  })

  it('turns ProblemDetails into ApiError with code, field errors, correlation id and Retry-After', async () => {
    const store = session()
    const api = fakeFetch({
      'POST /api/booking/bookings': () => ({
        status: 400,
        body: { title: 'Validation', status: 400, errors: { PickupAt: ['Pickup must be in the future.'] }, correlationId: 'c-1' },
      }),
      'POST /api/contracts/x/otp': () => ({ status: 429, headers: { 'Retry-After': '42' }, body: { title: 'Contracts.OtpRateLimited', status: 429 } }),
    })
    const client = createApi(store, { fetch: api.fetch, baseUrl: BASE })

    const validation = await unwrap(client.client.POST('/api/booking/bookings', { body: { vehicleId: 'v', pickupAt: 'p', returnAt: 'r', returnLocationId: null, extras: null, promoCode: null } })).catch((e: unknown) => e)
    expect(validation).toBeInstanceOf(ApiError)
    expect((validation as ApiError).fieldMessages()).toEqual({ pickupAt: 'Pickup must be in the future.' })
    expect((validation as ApiError).correlationId).toBe('c-1')

    const limited = (await unwrap(client.client.POST('/api/contracts/{contractId}/otp', { params: { path: { contractId: 'x' } }, body: { channel: 'Email', addendumId: null } })).catch((e: unknown) => e)) as ApiError
    expect(limited.status).toBe(429)
    expect(limited.code).toBe('Contracts.OtpRateLimited')
    expect(limited.retryAfterSeconds).toBe(42)
  })

  it('reports a network failure as status 0', async () => {
    const store = session()
    const client = createApi(store, { fetch: (() => Promise.reject(new TypeError('Failed to fetch'))) as typeof fetch, baseUrl: BASE })
    await expect(unwrap(client.client.GET('/api/booking/my-bookings'))).rejects.toMatchObject({ status: 0 })
  })
})
