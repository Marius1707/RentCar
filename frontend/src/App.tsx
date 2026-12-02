import type { ReactNode } from 'react'
import { MantineProvider, createTheme, localStorageColorSchemeManager } from '@mantine/core'
import { DatesProvider } from '@mantine/dates'
import { Notifications } from '@mantine/notifications'
import { ModalsProvider } from '@mantine/modals'
import { QueryClient, QueryClientProvider } from '@tanstack/react-query'
import { I18nextProvider, useTranslation } from 'react-i18next'
import type { i18n as I18n } from 'i18next'
import { ApiProvider } from './api/ApiProvider'
import { isApiError } from './api/errors'
import type { Api } from './api/http'
import { AuthProvider } from './auth/AuthProvider'
import type { SessionStore } from './auth/session'

export const theme = createTheme({
  primaryColor: 'blue',
  defaultRadius: 'md',
  fontFamily: 'Inter, system-ui, -apple-system, "Segoe UI", Roboto, sans-serif',
  headings: { fontWeight: '700' },
})

const colorSchemeManager = localStorageColorSchemeManager({ key: 'rentcar.color-scheme' })

/** Retries only what can succeed later (network, 5xx); 4xx answers are final. */
export function createQueryClient() {
  return new QueryClient({
    defaultOptions: {
      queries: {
        staleTime: 30_000,
        refetchOnWindowFocus: false,
        retry: (count, error) => count < 2 && (!isApiError(error) || error.status === 0 || error.status >= 500),
      },
      mutations: { retry: false },
    },
  })
}

function LocalizedDates({ children }: { children: ReactNode }) {
  const { i18n } = useTranslation()
  return <DatesProvider settings={{ locale: i18n.language, firstDayOfWeek: 1 }}>{children}</DatesProvider>
}

/** Every provider of the app; main.tsx passes the real API, tests pass their own. */
export function AppProviders({ api, session, i18n, queryClient, children }: { api: Api; session: SessionStore; i18n: I18n; queryClient: QueryClient; children: ReactNode }) {
  return (
    <I18nextProvider i18n={i18n}>
      <MantineProvider theme={theme} colorSchemeManager={colorSchemeManager} defaultColorScheme="auto">
        <LocalizedDates>
          <QueryClientProvider client={queryClient}>
            <ApiProvider api={api} session={session}>
              <AuthProvider>
                <ModalsProvider>
                  <Notifications position="bottom-right" limit={4} />
                  {children}
                </ModalsProvider>
              </AuthProvider>
            </ApiProvider>
          </QueryClientProvider>
        </LocalizedDates>
      </MantineProvider>
    </I18nextProvider>
  )
}
