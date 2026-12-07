import { openDB, type DBSchema, type IDBPDatabase } from 'idb'
import type { Product } from '@/features/products/api'
import type { OutboxEntry } from '@/features/sales/outbox'
import type { User } from '@/lib/api/types'

/**
 * What the POS keeps in the browser to work without internet (ADR 0021). IndexedDB, not localStorage: it holds
 * thousands of products, survives a reload or a power cut, and is asynchronous (it does not freeze the screen).
 * Never a token: only what the screens need.
 */
interface OfflineSchema extends DBSchema {
  /** Single values: the device's id, the last session's user, the ticket numbers, kept copies of answers. */
  meta: { key: string; value: unknown }
  /** The POS catalog: active products with their presentations and prices. */
  products: { key: string; value: Product }
  /** Sales made at the counter and not yet accepted by the server, oldest first by their ticket number. */
  outbox: { key: string; value: OutboxEntry }
}

const name = 'farmacia-offline'
let database: Promise<IDBPDatabase<OfflineSchema>> | null = null

export function offlineDb(): Promise<IDBPDatabase<OfflineSchema>> {
  database ??= openDB<OfflineSchema>(name, 2, {
    upgrade(db, oldVersion) {
      if (oldVersion < 1) {
        db.createObjectStore('meta')
        db.createObjectStore('products', { keyPath: 'id' })
      }
      if (oldVersion < 2) db.createObjectStore('outbox', { keyPath: 'id' })
    },
  })
  return database
}

/**
 * Asks the browser not to evict this data when the disk runs low. Browsers grant it to installed apps and sites the
 * user engages with; when they do not, the data is still kept unless space is really short.
 */
export async function requestPersistentStorage(): Promise<boolean> {
  if (!navigator.storage?.persist) return false
  return (await navigator.storage.persisted()) || navigator.storage.persist()
}

export async function getMeta<T>(key: string): Promise<T | undefined> {
  return (await (await offlineDb()).get('meta', key)) as T | undefined
}

export async function setMeta(key: string, value: unknown): Promise<void> {
  await (await offlineDb()).put('meta', value, key)
}

export async function deleteMeta(key: string): Promise<void> {
  await (await offlineDb()).delete('meta', key)
}

/** The last signed-in user of this device, to keep the POS open after a reload without internet. */
export interface OfflineSession {
  user: User
  savedAt: string
}
