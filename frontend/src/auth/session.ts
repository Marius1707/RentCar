// The signed-in session: tokens + user. Kept in memory and in localStorage (so a reload keeps the user signed in);
// the access token lives 15 minutes and is refreshed with the rotating refresh token (7 days).
import type { AuthTokensResponse, UserDto } from '../api/types'

export interface Session {
  accessToken: string
  accessTokenExpiresAt: string
  refreshToken: string
  refreshTokenExpiresAt: string
  user: UserDto
}

export type SessionEndReason = 'signedOut' | 'expired'

const STORAGE_KEY = 'rentcar.session'
const PARTNER_KEY = 'rentcar.staffPartner'

type Listener = (session: Session | null, reason?: SessionEndReason) => void

function load(): Session | null {
  try {
    const raw = localStorage.getItem(STORAGE_KEY)
    if (!raw) return null
    const session = JSON.parse(raw) as Session
    return Date.parse(session.refreshTokenExpiresAt) > Date.now() ? session : null
  } catch {
    return null
  }
}

/** Holds the session for the HTTP layer and notifies React (AuthProvider) of changes. Created once in main.tsx. */
export class SessionStore {
  private session: Session | null = load()
  private listeners = new Set<Listener>()
  private partnerListeners = new Set<() => void>()
  private partner: string | null = localStorage.getItem(PARTNER_KEY)

  /** The company an Admin works on behalf of in the staff pages (null = every company). Ignored for other roles. */
  get staffPartnerId(): string | null {
    return this.session?.user.role === 'Admin' ? this.partner : null
  }

  setStaffPartner(partnerId: string | null): void {
    this.partner = partnerId
    if (partnerId) localStorage.setItem(PARTNER_KEY, partnerId)
    else localStorage.removeItem(PARTNER_KEY)
    for (const listener of this.partnerListeners) listener()
  }

  subscribeStaffPartner(listener: () => void): () => void {
    this.partnerListeners.add(listener)
    return () => this.partnerListeners.delete(listener)
  }

  get current(): Session | null {
    return this.session
  }

  subscribe(listener: Listener): () => void {
    this.listeners.add(listener)
    return () => this.listeners.delete(listener)
  }

  set(tokens: AuthTokensResponse | Session): void {
    this.session = {
      accessToken: tokens.accessToken,
      accessTokenExpiresAt: tokens.accessTokenExpiresAt,
      refreshToken: tokens.refreshToken,
      refreshTokenExpiresAt: tokens.refreshTokenExpiresAt,
      user: tokens.user,
    }
    localStorage.setItem(STORAGE_KEY, JSON.stringify(this.session))
    this.emit()
  }

  updateUser(user: UserDto): void {
    if (!this.session) return
    this.set({ ...this.session, user })
  }

  clear(reason: SessionEndReason = 'signedOut'): void {
    if (!this.session) return
    this.session = null
    localStorage.removeItem(STORAGE_KEY)
    this.setStaffPartner(null)
    this.emit(reason)
  }

  private emit(reason?: SessionEndReason): void {
    for (const listener of this.listeners) listener(this.session, reason)
  }
}
