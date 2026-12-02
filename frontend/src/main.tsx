import { StrictMode } from 'react'
import { createRoot } from 'react-dom/client'
import { RouterProvider } from 'react-router'
import '@mantine/core/styles.css'
import '@mantine/dates/styles.css'
import '@mantine/notifications/styles.css'
import { AppProviders, createQueryClient } from './App'
import { createApi } from './api/http'
import { SessionStore } from './auth/session'
import { createI18n } from './i18n'
import { createRouter } from './router'

// Composition root: everything shared is created here once and handed down (no module-level state).
const session = new SessionStore()
const api = createApi(session)
const i18n = createI18n()
const queryClient = createQueryClient()
const router = createRouter()

createRoot(document.getElementById('root')!).render(
  <StrictMode>
    <AppProviders api={api} session={session} i18n={i18n} queryClient={queryClient}>
      <RouterProvider router={router} />
    </AppProviders>
  </StrictMode>,
)
