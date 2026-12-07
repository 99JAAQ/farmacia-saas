import { api, ApiError } from '@/lib/api/http'
import { offlineDb } from '@/lib/offline/db'
import type { Sale } from './api'
import type { CounterSaleRequest } from './counterSale'

/**
 * The sales queue (ADR 0021). Every sale of the POS but credit goes through it, with or without internet: the sale
 * is kept here first, the ticket is printed, and the queue sends it with PUT /api/sales/{id}, which is idempotent
 * (a sale sent twice is recorded once). One path for online and offline, so the offline one is never the untested one.
 */
export interface OutboxEntry {
  id: string
  pharmacyId: string
  /** Only whoever opened the shift may send its sales (the server answers 403 to anyone else). */
  soldBy: string
  cashSessionId: string
  number: number
  request: CounterSaleRequest
  /** The ticket as printed, to print it again before the server has it. */
  ticket: Sale
  queuedAt: string
  /** "rejected": the server refused it for a rule (400, 403, 404); it is not sent again, someone must look at it. */
  status: 'pending' | 'rejected'
  error: string | null
}

/**
 * After a failed send: try again later, or give up on this sale. No connection, an expired session, a duplicate
 * being recorded at the same moment (409) or a server error can all change; a broken rule cannot.
 */
export function afterFailure(error: unknown): 'retry' | 'reject' {
  if (!(error instanceof ApiError) || error.isNetworkError) return 'retry'
  if (error.status === 401 || error.status === 408 || error.status === 409 || error.status === 429 || error.status >= 500)
    return 'retry'
  return 'reject'
}

export interface OutboxStore {
  list(): Promise<OutboxEntry[]>
  put(entry: OutboxEntry): Promise<void>
  remove(id: string): Promise<void>
}

export interface SendResult {
  sent: number
  rejected: number
  /** Something could not be sent now (no internet, most likely): the rest waits for the next try. */
  stopped: boolean
}

/**
 * Sends the user's pending sales, lowest number first. Stops at the first one that must be retried, so sales reach
 * the server in the order they were made.
 */
export async function sendQueue(
  store: OutboxStore,
  userId: string,
  send: (entry: OutboxEntry) => Promise<unknown>,
): Promise<SendResult> {
  const result: SendResult = { sent: 0, rejected: 0, stopped: false }
  const pending = (await store.list())
    .filter((entry) => entry.status === 'pending' && entry.soldBy === userId)
    .sort((a, b) => a.number - b.number)

  for (const entry of pending) {
    try {
      await send(entry)
      await store.remove(entry.id)
      result.sent++
    } catch (error) {
      if (afterFailure(error) === 'retry') return { ...result, stopped: true }
      await store.put({ ...entry, status: 'rejected', error: error instanceof Error ? error.message : String(error) })
      result.rejected++
    }
  }
  return result
}

function idbStore(pharmacyId: string): OutboxStore {
  return {
    list: async () => (await (await offlineDb()).getAll('outbox')).filter((entry) => entry.pharmacyId === pharmacyId),
    put: async (entry) => void (await (await offlineDb()).put('outbox', entry)),
    remove: async (id) => (await offlineDb()).delete('outbox', id),
  }
}

// Every tab of the POS learns about a change, whichever tab made it.
const channel = typeof BroadcastChannel === 'undefined' ? null : new BroadcastChannel('farmacia-outbox')
const local = new EventTarget()

function notifyChange() {
  local.dispatchEvent(new Event('change'))
  channel?.postMessage('change')
}

export function onOutboxChange(listener: () => void): () => void {
  local.addEventListener('change', listener)
  channel?.addEventListener('message', listener)
  return () => {
    local.removeEventListener('change', listener)
    channel?.removeEventListener('message', listener)
  }
}

export function listOutbox(pharmacyId: string): Promise<OutboxEntry[]> {
  return idbStore(pharmacyId).list()
}

export async function enqueueSale(entry: OutboxEntry): Promise<void> {
  await (await offlineDb()).put('outbox', entry)
  notifyChange()
}

let sending: Promise<SendResult> | null = null
let again = false

/**
 * Sends the queue: one run at a time in this tab, and one tab at a time on the device (Web Locks). A call while a
 * run is going schedules one more run after it, so a sale queued meanwhile is not left waiting for the next timer.
 */
export function sendOutbox(pharmacyId: string, userId: string): Promise<SendResult> {
  if (sending) {
    again = true
    return sending
  }
  sending = (async () => {
    const total: SendResult = { sent: 0, rejected: 0, stopped: false }
    try {
      do {
        again = false
        const run = () =>
          sendQueue(idbStore(pharmacyId), userId, (entry) =>
            api<Sale>(`/api/sales/${entry.id}`, { method: 'PUT', body: entry.request }),
          )
        const result = navigator.locks ? await navigator.locks.request('farmacia-outbox', run) : await run()
        total.sent += result.sent
        total.rejected += result.rejected
        total.stopped = result.stopped
      } while (again && !total.stopped)
      if (total.sent > 0 || total.rejected > 0) notifyChange()
      return total
    } finally {
      sending = null
    }
  })()
  return sending
}
