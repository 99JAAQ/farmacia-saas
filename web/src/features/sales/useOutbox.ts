import { useQuery, useQueryClient } from '@tanstack/react-query'
import { useEffect } from 'react'
import type { User } from '@/lib/api/types'
import { listOutbox, onOutboxChange, sendOutbox } from './outbox'
import { topUpTicketNumbers } from './ticketNumbers'

export const outboxKey = (pharmacyId: string) => ['outbox', pharmacyId] as const

/** The sales of this device not yet accepted by the server (any user's), kept up to date across tabs. */
export function useOutbox(pharmacyId: string | null | undefined) {
  const queryClient = useQueryClient()
  useEffect(
    () => onOutboxChange(() => void queryClient.invalidateQueries({ queryKey: ['outbox'] })),
    [queryClient],
  )
  return useQuery({
    queryKey: outboxKey(pharmacyId ?? ''),
    queryFn: () => listOutbox(pharmacyId ?? ''),
    enabled: pharmacyId != null,
    networkMode: 'always', // it reads the browser, not the API
  })
}

const retryEvery = 30_000

/**
 * Sends the queue while the user is signed in with a real session (offline there is no token): at once, on every
 * new sale, when the connection comes back, and every 30 s. Also keeps a reserve of ticket numbers. Mounted in the
 * layout, so sales leave even when the cashier is on another screen.
 */
export function useSalesQueueSender(user: User | null, enabled: boolean) {
  const queryClient = useQueryClient()
  const pharmacyId = user?.pharmacyId
  const userId = user?.id

  useEffect(() => {
    if (!enabled || !pharmacyId || !userId) return

    const run = async () => {
      const result = await sendOutbox(pharmacyId, userId).catch(() => null)
      if (result && result.sent > 0) {
        void queryClient.invalidateQueries({ queryKey: ['sales'] })
        void queryClient.invalidateQueries({ queryKey: ['cash-sessions'] })
      }
      void topUpTicketNumbers(pharmacyId).catch(() => {})
    }

    void run()
    const onChange = () => void run()
    const unsubscribe = onOutboxChange(onChange)
    window.addEventListener('online', onChange)
    const timer = window.setInterval(onChange, retryEvery)
    return () => {
      unsubscribe()
      window.removeEventListener('online', onChange)
      window.clearInterval(timer)
    }
  }, [enabled, pharmacyId, userId, queryClient])
}
