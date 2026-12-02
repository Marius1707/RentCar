import { createContext, useContext, type ReactNode } from 'react'
import type { Api } from './http'
import type { SessionStore } from '../auth/session'

interface ApiContextValue {
  api: Api
  session: SessionStore
}

const ApiContext = createContext<ApiContextValue | null>(null)

/** Provides the HTTP client and the session store created at startup (or by a test). */
export function ApiProvider({ api, session, children }: ApiContextValue & { children: ReactNode }) {
  return <ApiContext.Provider value={{ api, session }}>{children}</ApiContext.Provider>
}

export function useApiContext(): ApiContextValue {
  const value = useContext(ApiContext)
  if (!value) throw new Error('useApi must be used inside <ApiProvider>')
  return value
}

export function useApi(): Api {
  return useApiContext().api
}
