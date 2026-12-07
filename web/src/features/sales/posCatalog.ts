import { useQuery } from '@tanstack/react-query'
import type { Product, SaleUnit } from '@/features/products/api'
import { api, ApiError } from '@/lib/api/http'
import { offlineDb } from '@/lib/offline/db'

/**
 * The POS's own copy of the catalog (ADR 0021): downloaded while there is internet, searched in the browser always,
 * so searching works the same with or without connection, and without a request per keystroke.
 */
export const posCatalogKey = ['pos-catalog'] as const

/** Downloads the catalog and keeps it; without internet, the last copy kept. */
export async function loadPosCatalog(signal?: AbortSignal): Promise<Product[]> {
  try {
    const products = await api<Product[]>('/api/products/pos-catalog', { signal })
    const db = await offlineDb()
    const transaction = db.transaction('products', 'readwrite')
    // Replace, not merge: a product discontinued since the last download must disappear from the POS.
    await transaction.store.clear()
    await Promise.all(products.map((product) => transaction.store.put(product)))
    await transaction.done
    return products
  } catch (error) {
    if (!(error instanceof ApiError) || !error.isNetworkError) throw error
    const kept = await (await offlineDb()).getAll('products')
    if (kept.length === 0) throw new ApiError(0, 'Sin conexión y sin catálogo guardado en este equipo: conéctese una vez para descargarlo.')
    return kept
  }
}

export function usePosCatalog() {
  return useQuery({
    queryKey: posCatalogKey,
    queryFn: ({ signal }) => loadPosCatalog(signal),
    // "always": TanStack Query pauses queries while the browser says it is offline; this one must run then too,
    // to read the copy kept in IndexedDB.
    networkMode: 'always',
    staleTime: 5 * 60 * 1000,
  })
}

/** Lower case and no accents: "Acetaminofén" is found with "acetaminofen", as the server's search does. */
export function normalize(text: string): string {
  return text.normalize('NFD').replace(/\p{Diacritic}/gu, '').toLowerCase().trim()
}

export interface CatalogMatch {
  product: Product
  /** The presentation whose barcode was scanned, if the search was a barcode. */
  scannedUnit: SaleUnit | null
}

/**
 * The same rules as the server's product search (SearchPattern): an exact barcode, or the text inside the name or the
 * active ingredient, ignoring case and accents. Barcode matches first, then by name.
 */
export function searchCatalog(products: readonly Product[], term: string, limit = 20): CatalogMatch[] {
  const text = term.trim()
  if (text === '') return []

  const byBarcode = products.flatMap((product) =>
    product.saleUnits.filter((unit) => unit.barcode === text).map((unit) => ({ product, scannedUnit: unit })),
  )
  if (byBarcode.length > 0) return byBarcode

  const wanted = normalize(text)
  return products
    .filter((p) => normalize(p.name).includes(wanted) || (p.activeIngredient !== null && normalize(p.activeIngredient).includes(wanted)))
    .sort((a, b) => a.name.localeCompare(b.name, 'es'))
    .slice(0, limit)
    .map((product) => ({ product, scannedUnit: null }))
}
