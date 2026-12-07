import { api } from '@/lib/api/http'
import { offlineDb } from '@/lib/offline/db'
import { getDeviceId } from '@/lib/offline/device'

/** A range of ticket numbers still unused on this device. */
export interface NumberRange {
  first: number
  last: number
}

/** Ask for another block before running out: half a block (25 sales) is a long power cut at the counter. */
export const refillBelow = 25

/** Takes the lowest unused number; null when none is left. Pure: the ranges come back without it. */
export function takeFrom(ranges: readonly NumberRange[]): { number: number; rest: NumberRange[] } | null {
  const sorted = [...ranges].filter((r) => r.first <= r.last).sort((a, b) => a.first - b.first)
  if (sorted.length === 0) return null
  const [lowest, ...others] = sorted
  const rest = lowest.first < lowest.last ? [{ first: lowest.first + 1, last: lowest.last }, ...others] : others
  return { number: lowest.first, rest }
}

export function remaining(ranges: readonly NumberRange[]): number {
  return ranges.reduce((sum, r) => sum + Math.max(r.last - r.first + 1, 0), 0)
}

/** Per pharmacy: the server issued the blocks to this device for that pharmacy only. */
const rangesKey = (pharmacyId: string) => `ticket-numbers:${pharmacyId}`

/**
 * Takes the next number inside one IndexedDB transaction: two tabs of the POS on the same device (same device id,
 * same blocks) never print the same number.
 */
async function takeKept(pharmacyId: string): Promise<number | null> {
  const db = await offlineDb()
  const transaction = db.transaction('meta', 'readwrite')
  const ranges = ((await transaction.store.get(rangesKey(pharmacyId))) as NumberRange[] | undefined) ?? []
  const taken = takeFrom(ranges)
  if (taken) await transaction.store.put(taken.rest, rangesKey(pharmacyId))
  await transaction.done
  return taken?.number ?? null
}

async function keptRanges(pharmacyId: string): Promise<NumberRange[]> {
  return ((await (await offlineDb()).get('meta', rangesKey(pharmacyId))) as NumberRange[] | undefined) ?? []
}

/** Asks the server for a block of 50 numbers for this device and keeps it. Needs internet. */
async function reserveBlock(pharmacyId: string): Promise<void> {
  const block = await api<NumberRange>('/api/sales/number-blocks', { method: 'POST', body: { deviceId: await getDeviceId() } })
  const db = await offlineDb()
  const transaction = db.transaction('meta', 'readwrite')
  const ranges = ((await transaction.store.get(rangesKey(pharmacyId))) as NumberRange[] | undefined) ?? []
  await transaction.store.put([...ranges, block], rangesKey(pharmacyId))
  await transaction.done
}

let refilling: Promise<void> | null = null

/** Keeps a reserve of numbers while there is internet. Errors are left for the next try (no internet, most likely). */
export function topUpTicketNumbers(pharmacyId: string): Promise<void> {
  refilling ??= (async () => {
    try {
      if (remaining(await keptRanges(pharmacyId)) < refillBelow) await reserveBlock(pharmacyId)
    } finally {
      refilling = null
    }
  })()
  return refilling
}

/**
 * The number for the next ticket. Without numbers left, one try to reserve a block (works only with internet);
 * null if that fails too: the POS cannot print a ticket with a number that could repeat.
 */
export async function nextTicketNumber(pharmacyId: string): Promise<number | null> {
  const number = await takeKept(pharmacyId)
  if (number !== null) {
    void topUpTicketNumbers(pharmacyId).catch(() => {})
    return number
  }
  await topUpTicketNumbers(pharmacyId).catch(() => {})
  return takeKept(pharmacyId)
}
