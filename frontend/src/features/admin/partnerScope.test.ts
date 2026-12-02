import { createApi } from '../../api/http'
import { allPartners, withPartnerScope } from '../../api/partnerScope'
import { SessionStore } from '../../auth/session'
import { BASE, fakeFetch } from '../../test/render'

const PARTNER = '0193a1b2-0000-7000-8000-0000000000aa'

function adminSession(role: 'Admin' | 'Operator' = 'Admin') {
  localStorage.clear()
  const session = new SessionStore()
  session.set({
    accessToken: 'token',
    accessTokenExpiresAt: new Date(Date.now() + 600_000).toISOString(),
    refreshToken: 'refresh',
    refreshTokenExpiresAt: new Date(Date.now() + 86_400_000).toISOString(),
    user: { id: 'a', email: 'admin@rentcar.local', firstName: 'A', lastName: 'D', role, partnerId: null, isActive: true, clientProfile: null, createdAt: '', preferredLanguage: 'ro', twoFactorEnabled: true, failedSignIns: 0 },
  })
  return session
}

describe('Admin company scope', () => {
  it('adds the chosen company to the scoped GET calls only, with the parameter name of each endpoint', () => {
    const url = (r: Request) => new URL(r.url).search
    expect(url(withPartnerScope(new Request(`${BASE}/api/fleet/vehicles?PageSize=100`), PARTNER))).toBe(`?PageSize=100&PartnerId=${PARTNER}`)
    expect(url(withPartnerScope(new Request(`${BASE}/api/inspections/damage-cases`), PARTNER))).toBe(`?partnerId=${PARTNER}`)
    // a filter set by the page wins; other endpoints and writes are left alone
    expect(url(withPartnerScope(new Request(`${BASE}/api/reporting/dashboard?partnerId=x`), PARTNER))).toBe('?partnerId=x')
    expect(url(withPartnerScope(new Request(`${BASE}/api/partners`), PARTNER))).toBe('')
    expect(url(withPartnerScope(new Request(`${BASE}/api/fleet/vehicles`, { method: 'POST', body: '{}' }), PARTNER))).toBe('')
    expect(url(withPartnerScope(new Request(`${BASE}/api/fleet/vehicles`), null))).toBe('')
  })

  it('applies to an Admin who chose a company, never to an operator, and a global page can ask for every company', async () => {
    const { fetch, calls } = fakeFetch({ 'GET /api/maintenance/due': () => ({ body: [] }), 'GET /api/reporting/dashboard': () => ({ body: {} }) })
    const session = adminSession()
    const api = createApi(session, { fetch, baseUrl: BASE })

    await api.client.GET('/api/maintenance/due', {})
    session.setStaffPartner(PARTNER)
    await api.client.GET('/api/maintenance/due', {})
    await api.client.GET('/api/reporting/dashboard', allPartners)

    expect(calls.map((c) => c.path + (c.headers.has('X-RentCar-All-Partners') ? ' [header]' : ''))).toEqual(['/api/maintenance/due', '/api/maintenance/due', '/api/reporting/dashboard'])
    const searches = calls.map((c) => c.search)
    expect(searches).toEqual(['', `?partnerId=${PARTNER}`, ''])

    const operator = adminSession('Operator')
    operator.setStaffPartner(PARTNER)
    expect(operator.staffPartnerId).toBeNull()
  })
})
