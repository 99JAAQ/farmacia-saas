import { ApiError } from '@/lib/api/http'
import { getMeta, setMeta } from './db'

/**
 * Loads from the API and keeps the answer; without internet, answers with the copy kept last time (ADR 0021). For
 * what the POS must show offline: the cashier's own shift, the pharmacy's name on the ticket. Any other error (a 403,
 * a 404) is a real answer and is not hidden behind an old copy.
 *
 * The key must say whose copy it is (user, pharmacy): a copy is never shown to someone else.
 */
export async function withKeptCopy<T>(key: string, load: () => Promise<T>): Promise<T> {
  try {
    const value = await load()
    void setMeta(`kept:${key}`, value).catch(() => {})
    return value
  } catch (error) {
    if (!(error instanceof ApiError) || !error.isNetworkError) throw error
    const kept = await getMeta<T>(`kept:${key}`).catch(() => undefined)
    if (kept === undefined) throw error
    return kept
  }
}
