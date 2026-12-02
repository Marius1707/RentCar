import { createContext, useCallback, useContext, useEffect, useMemo, useState, type ReactNode } from 'react'
import { useTranslation } from 'react-i18next'
import { notifications } from '@mantine/notifications'
import { useQueryClient } from '@tanstack/react-query'
import { useApiContext } from '../api/ApiProvider'
import { unwrap } from '../api/http'
import type { LoginResponse, UserDto, UserRole } from '../api/types'
import { isLanguage, setLanguage } from '../i18n'
import type { Session } from './session'

/** Result of the password step: signed in, or the second factor (code / forced setup) is required. */
export type LoginStep =
  | { kind: 'signedIn'; user: UserDto }
  | { kind: 'twoFactor'; token: string }
  | { kind: 'setup'; token: string; secret: string; otpAuthUri: string }

interface AuthContextValue {
  user: UserDto | null
  role: UserRole | null
  isAuthenticated: boolean
  signIn(email: string, password: string): Promise<LoginStep>
  verifyTwoFactor(token: string, code: string): Promise<UserDto>
  /** Forced setup: returns the response (with the recovery codes); the caller signs in with acceptLogin after showing them. */
  completeSetup(token: string, code: string): Promise<LoginResponse>
  acceptLogin(response: LoginResponse): UserDto
  signOut(): Promise<void>
  reloadUser(): Promise<UserDto | null>
  setUser(user: UserDto): void
}

const AuthContext = createContext<AuthContextValue | null>(null)

function toSession(response: LoginResponse): Session {
  if (!response.accessToken || !response.refreshToken || !response.user || !response.accessTokenExpiresAt || !response.refreshTokenExpiresAt) {
    throw new Error('The login response has no tokens.')
  }
  return {
    accessToken: response.accessToken,
    accessTokenExpiresAt: response.accessTokenExpiresAt,
    refreshToken: response.refreshToken,
    refreshTokenExpiresAt: response.refreshTokenExpiresAt,
    user: response.user,
  }
}

export function AuthProvider({ children }: { children: ReactNode }) {
  const { api, session } = useApiContext()
  const queryClient = useQueryClient()
  const { t } = useTranslation()
  const [user, setUserState] = useState<UserDto | null>(session.current?.user ?? null)

  useEffect(
    () =>
      session.subscribe((current, reason) => {
        setUserState(current?.user ?? null)
        if (!current) {
          queryClient.clear()
          if (reason === 'expired') {
            notifications.show({ color: 'yellow', title: t('errors.sessionExpired'), message: t('errors.sessionExpiredText') })
          }
        }
      }),
    [session, queryClient, t],
  )

  // The signed-in user's language (Identity) drives the UI language
  useEffect(() => {
    if (user && isLanguage(user.preferredLanguage)) setLanguage(user.preferredLanguage)
  }, [user])

  const acceptLogin = useCallback(
    (response: LoginResponse): UserDto => {
      const next = toSession(response)
      session.set(next)
      return next.user
    },
    [session],
  )

  const signIn = useCallback(
    async (email: string, password: string): Promise<LoginStep> => {
      const response = await unwrap(api.client.POST('/api/identity/auth/login', { body: { email, password } }))
      if (response.twoFactorSetupRequired && response.twoFactorToken && response.twoFactorSetup) {
        return { kind: 'setup', token: response.twoFactorToken, secret: response.twoFactorSetup.secret, otpAuthUri: response.twoFactorSetup.otpAuthUri }
      }
      if (response.twoFactorRequired && response.twoFactorToken) return { kind: 'twoFactor', token: response.twoFactorToken }
      return { kind: 'signedIn', user: acceptLogin(response) }
    },
    [api, acceptLogin],
  )

  const verifyTwoFactor = useCallback(
    async (token: string, code: string) =>
      acceptLogin(await unwrap(api.client.POST('/api/identity/auth/login/2fa', { body: { twoFactorToken: token, code } }))),
    [api, acceptLogin],
  )

  const completeSetup = useCallback(
    (token: string, code: string) => unwrap(api.client.POST('/api/identity/auth/login/2fa/setup', { body: { twoFactorToken: token, code } })),
    [api],
  )

  const signOut = useCallback(async () => {
    const refreshToken = session.current?.refreshToken
    if (refreshToken) {
      try {
        await api.client.POST('/api/identity/auth/logout', { body: { refreshToken } })
      } catch {
        // signing out locally is enough when the server cannot be reached
      }
    }
    session.clear('signedOut')
  }, [api, session])

  const reloadUser = useCallback(async () => {
    if (!session.current) return null
    const me = await unwrap(api.client.GET('/api/identity/me'))
    session.updateUser(me)
    return me
  }, [api, session])

  const setUser = useCallback((next: UserDto) => session.updateUser(next), [session])

  const value = useMemo<AuthContextValue>(
    () => ({
      user,
      role: user?.role ?? null,
      isAuthenticated: user != null,
      signIn,
      verifyTwoFactor,
      completeSetup,
      acceptLogin,
      signOut,
      reloadUser,
      setUser,
    }),
    [user, signIn, verifyTwoFactor, completeSetup, acceptLogin, signOut, reloadUser, setUser],
  )

  return <AuthContext.Provider value={value}>{children}</AuthContext.Provider>
}

export function useAuth(): AuthContextValue {
  const value = useContext(AuthContext)
  if (!value) throw new Error('useAuth must be used inside <AuthProvider>')
  return value
}

/** Where each role lands after signing in. */
export function homeFor(role: UserRole | null | undefined): string {
  return role && role !== 'Client' ? '/staff' : '/'
}
