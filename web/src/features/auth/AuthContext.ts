import { createContext } from 'react'
import type { User } from '@/lib/api/types'
import type { Credentials } from './api'

/**
 * "restoring": the page just loaded and the session is being recovered from the refresh cookie.
 * "offline": the page loaded without internet; the device's last user keeps working (the POS sells into its queue)
 * until the connection returns and the real session is recovered (ADR 0021). There is no token meanwhile.
 */
export type AuthStatus = 'restoring' | 'authenticated' | 'offline' | 'anonymous'

export interface AuthContextValue {
  status: AuthStatus
  /** null unless status is "authenticated" or "offline". */
  user: User | null
  login: (credentials: Credentials) => Promise<void>
  logout: () => Promise<void>
}

export const AuthContext = createContext<AuthContextValue | null>(null)
