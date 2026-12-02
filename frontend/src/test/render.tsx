import type { ReactElement } from 'react'
import { render } from '@testing-library/react'
import { createMemoryRouter, RouterProvider, type RouteObject } from 'react-router'
import { AppProviders, createQueryClient } from '../App'
import { createApi } from '../api/http'
import { SessionStore } from '../auth/session'
import { createI18n } from '../i18n'

export const BASE = 'http://localhost'

export interface FakeCall {
  method: string
  path: string
  body: unknown
  headers: Headers
  /** The query string (with "?"), or "". */
  search: string
}

type Handler = (call: FakeCall) => { status?: number; body?: unknown; headers?: Record<string, string> } | undefined

/** A fetch that answers from handlers (method + path) and records every call. Unknown routes → 404 ProblemDetails. */
export function fakeFetch(handlers: Record<string, Handler>) {
  const calls: FakeCall[] = []
  const fetchImpl = async (input: RequestInfo | URL, init?: RequestInit): Promise<Response> => {
    const request = input instanceof Request ? input : new Request(String(input), init)
    const url = new URL(request.url)
    const text = request.method === 'GET' || request.method === 'HEAD' ? '' : await request.text()
    const call: FakeCall = { method: request.method, path: url.pathname, search: url.search, body: text ? JSON.parse(text) : null, headers: request.headers }
    calls.push(call)
    const handler = handlers[`${request.method} ${url.pathname}`]
    const result = handler?.(call) ?? { status: 404, body: { title: 'NotFound', status: 404, detail: `No fake for ${request.method} ${url.pathname}` } }
    const status = result.status ?? 200
    return new Response(status === 204 || result.body === undefined ? null : JSON.stringify(result.body), {
      status,
      headers: { 'Content-Type': 'application/json', ...(result.headers ?? {}) },
    })
  }
  return { fetch: fetchImpl as typeof fetch, calls }
}

/** Renders `element` at `path` with every provider (fake API, fresh session, Romanian). */
export function renderWithApp(element: ReactElement, options: { fetch: typeof fetch; path?: string; routePath?: string; extraRoutes?: RouteObject[] }) {
  localStorage.clear()
  const session = new SessionStore()
  const api = createApi(session, { fetch: options.fetch, baseUrl: BASE })
  const i18n = createI18n('ro')
  const queryClient = createQueryClient()
  const router = createMemoryRouter([{ path: options.routePath ?? '/', element }, ...(options.extraRoutes ?? [])], {
    initialEntries: [options.path ?? '/'],
  })
  const utils = render(
    <AppProviders api={api} session={session} i18n={i18n} queryClient={queryClient}>
      <RouterProvider router={router} />
    </AppProviders>,
  )
  return { ...utils, session, router, api }
}
