// The HTTP layer: JWT on every call, automatic refresh (one refresh in flight, the failed call retried once),
// failures as ApiError. Created once at startup (main.tsx) and handed to the app through ApiProvider.
import createClient from 'openapi-fetch'
import { withPartnerScope } from './partnerScope'
import type { paths } from './schema'
import { ApiError, networkError } from './errors'
import type { AuthTokensResponse } from './types'
import type { SessionStore } from '../auth/session'

/** Empty in development: Vite forwards /api to the backend. Set VITE_API_URL when the frontend is served elsewhere. */
export const API_BASE_URL: string = import.meta.env.VITE_API_URL ?? ''

const REFRESH_MARGIN_MS = 30_000

export interface ApiOptions {
  /** Defaults to the global fetch (tests pass a fake). */
  fetch?: typeof fetch
  /** Defaults to API_BASE_URL. */
  baseUrl?: string
}

export function createApi(session: SessionStore, options: ApiOptions = {}) {
  const fetchImpl: typeof fetch = options.fetch ?? ((...args) => fetch(...args))
  const baseUrl = options.baseUrl ?? API_BASE_URL
  let refreshing: Promise<boolean> | null = null

  const refresh = (): Promise<boolean> => {
    refreshing ??= (async () => {
      const current = session.current
      if (!current) return false
      try {
        const response = await fetchImpl(`${baseUrl}/api/identity/auth/refresh`, {
          method: 'POST',
          headers: { 'Content-Type': 'application/json' },
          body: JSON.stringify({ refreshToken: current.refreshToken }),
        })
        if (!response.ok) {
          session.clear('expired')
          return false
        }
        session.set((await response.json()) as AuthTokensResponse)
        return true
      } catch {
        return false // network: keep the session, the call fails as a network error
      } finally {
        refreshing = null
      }
    })()
    return refreshing
  }

  const withToken = (original: Request): Request => {
    const request = withPartnerScope(original, session.staffPartnerId)
    const token = session.current?.accessToken
    if (token) request.headers.set('Authorization', `Bearer ${token}`)
    return request
  }

  const isAuthCall = (url: string) => /\/api\/identity\/auth\/(login|refresh|register)/.test(url)

  /** fetch with the access token; refreshes before expiry and once more after a 401. */
  const authFetch = async (request: Request): Promise<Response> => {
    const current = session.current
    if (current && !isAuthCall(request.url) && Date.parse(current.accessTokenExpiresAt) - Date.now() < REFRESH_MARGIN_MS) {
      await refresh()
    }

    const retry = request.clone()
    let response: Response
    try {
      response = await fetchImpl(withToken(request))
    } catch (error) {
      throw networkError(error)
    }

    if (response.status !== 401 || !session.current || isAuthCall(request.url)) return response
    if (!(await refresh())) return response
    try {
      return await fetchImpl(withToken(retry))
    } catch (error) {
      throw networkError(error)
    }
  }

  const client = createClient<paths>({ baseUrl, fetch: authFetch })

  /** Downloads a protected file (PDF, ZIP) and returns it as a Blob with its file name. */
  const download = async (path: string): Promise<{ blob: Blob; fileName: string }> => {
    const response = await authFetch(new Request(`${baseUrl}${path}`))
    if (!response.ok) throw await ApiError.from(response)
    const disposition = response.headers.get('Content-Disposition') ?? ''
    const match = /filename\*?=(?:UTF-8'')?"?([^";]+)"?/i.exec(disposition)
    return { blob: await response.blob(), fileName: match ? decodeURIComponent(match[1]) : path.split('/').pop() ?? 'file' }
  }

  return { client, authFetch, download, refresh, baseUrl }
}

export type Api = ReturnType<typeof createApi>
export type ApiClient = Api['client']

/** Unwraps an openapi-fetch result: the data, or an ApiError built from the ProblemDetails. */
export async function unwrap<T>(call: Promise<{ data?: T; error?: unknown; response: Response }>): Promise<T> {
  const { data, error, response } = await call
  if (!response.ok) throw await ApiError.from(response, error)
  return data as T
}

/** Saves a Blob through the browser (PDF / ZIP downloads). */
export function saveBlob(blob: Blob, fileName: string): void {
  const url = URL.createObjectURL(blob)
  const link = document.createElement('a')
  link.href = url
  link.download = fileName
  document.body.appendChild(link)
  link.click()
  link.remove()
  setTimeout(() => URL.revokeObjectURL(url), 10_000)
}
