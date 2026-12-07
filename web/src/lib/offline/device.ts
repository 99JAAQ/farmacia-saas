import { getMeta, setMeta } from './db'
import { uuidv7 } from './uuid'

/**
 * This browser's identity for the server (ADR 0021): blocks of ticket numbers are issued to it. Created once and
 * kept in IndexedDB; clearing the site's data makes a new device (its unused numbers become gaps, as expected).
 */
export async function getDeviceId(): Promise<string> {
  const existing = await getMeta<string>('deviceId')
  if (existing) return existing

  const id = uuidv7()
  await setMeta('deviceId', id)
  return id
}
