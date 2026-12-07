import { useQueryClient } from '@tanstack/react-query'
import { useEffect, useMemo, useState, type ReactNode } from 'react'
import { onSessionChange, refreshSession } from '@/lib/api/http'
import type { User } from '@/lib/api/types'
import { deleteMeta, getMeta, setMeta, type OfflineSession } from '@/lib/offline/db'
import { login, logout } from './api'
import { AuthContext, type AuthContextValue, type AuthStatus } from './AuthContext'

interface AuthState {
  status: AuthStatus
  user: User | null
}

/** Where the device remembers its last user: only who they are, never a token (ADR 0021). */
const sessionKey = 'session'

export function AuthProvider({ children }: { children: ReactNode }) {
  const queryClient = useQueryClient()
  const [state, setState] = useState<AuthState>({ status: 'restoring', user: null })

  useEffect(() => {
    // The HTTP client is the single source of truth for the session (login, refresh, logout, expiration).
    const unsubscribe = onSessionChange((session) => {
      setState(session ? { status: 'authenticated', user: session.user } : { status: 'anonymous', user: null })
      if (session) {
        void setMeta(sessionKey, { user: session.user, savedAt: new Date().toISOString() } satisfies OfflineSession).catch(() => {})
      } else {
        // Logged out or the session ended: the device forgets its user, and never shows one user's data to the next.
        void deleteMeta(sessionKey).catch(() => {})
        queryClient.clear()
      }
    })

    // Restore the session after a reload: the access token died with the previous page, the HttpOnly cookie did not.
    // In development StrictMode runs this effect twice; the single-flight refresh makes both share one request.
    const restore = () =>
      refreshSession().catch(async () => {
        // The API could not be reached (a 401 resolves to null instead): keep working as the device's last user,
        // offline. Without a kept user, the login screen, which reports the connection problem on submit.
        const kept = await getMeta<OfflineSession>(sessionKey).catch(() => undefined)
        setState((current) => {
          if (current.status !== 'restoring' && current.status !== 'offline') return current
          return kept ? { status: 'offline', user: kept.user } : { status: 'anonymous', user: null }
        })
      })
    void restore()

    // Back online: recover the real session, so the queued sales can be sent.
    const onOnline = () => void restore()
    window.addEventListener('online', onOnline)

    return () => {
      unsubscribe()
      window.removeEventListener('online', onOnline)
    }
  }, [queryClient])

  const value = useMemo<AuthContextValue>(
    () => ({
      ...state,
      login: async (credentials) => {
        await login(credentials)
      },
      logout,
    }),
    [state],
  )

  return <AuthContext value={value}>{children}</AuthContext>
}
