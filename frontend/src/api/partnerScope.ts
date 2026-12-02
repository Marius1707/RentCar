// The Admin works "on behalf of" a company: the staff pages (operator, mechanic) call list endpoints without a company
// filter (an operator's company is forced by the backend proxies). For an Admin with a company chosen in the header, the
// HTTP layer adds that company to these GET calls when the page did not set it. The backend proxies accept the filter for
// an Admin (multi-tenant Proxy pattern), so nothing else changes.

/** GET paths of the staff pages that take a company filter, with the parameter's exact name. */
export const PARTNER_SCOPED_PATHS: Record<string, 'PartnerId' | 'partnerId'> = {
  '/api/booking/operator/bookings': 'PartnerId',
  '/api/booking/operator/audit': 'PartnerId',
  '/api/fleet/vehicles': 'PartnerId',
  '/api/fleet/documents/expiring': 'partnerId',
  '/api/inspections': 'partnerId',
  '/api/inspections/agenda': 'partnerId',
  '/api/inspections/damage-cases': 'partnerId',
  '/api/maintenance/work-orders': 'partnerId',
  '/api/maintenance/plans': 'partnerId',
  '/api/maintenance/due': 'partnerId',
  '/api/maintenance/workshops': 'partnerId',
  '/api/payments/operator/payments/pending': 'partnerId',
  '/api/payments/operator/refunds/pending': 'partnerId',
  '/api/payments/operator/invoices': 'partnerId',
  '/api/reporting/dashboard': 'partnerId',
  '/api/reporting/dashboard/series': 'partnerId',
}

/** Header of a call that wants every company even when the Admin chose one (the global pages); removed before sending. */
export const ALL_PARTNERS_HEADER = 'X-RentCar-All-Partners'

/** Options of an openapi-fetch call that must not be narrowed to the chosen company. */
export const allPartners = { headers: { [ALL_PARTNERS_HEADER]: '1' } }

/** The request with the company filter added (GET, a scoped path, no filter set yet); otherwise the same request. */
export function withPartnerScope(request: Request, partnerId: string | null): Request {
  if (request.headers.has(ALL_PARTNERS_HEADER)) {
    const headers = new Headers(request.headers)
    headers.delete(ALL_PARTNERS_HEADER)
    return new Request(request, { headers })
  }
  if (!partnerId || request.method !== 'GET') return request
  const url = new URL(request.url)
  const param = PARTNER_SCOPED_PATHS[url.pathname]
  if (!param || url.searchParams.has('PartnerId') || url.searchParams.has('partnerId')) return request
  url.searchParams.set(param, partnerId)
  return new Request(url, request)
}
