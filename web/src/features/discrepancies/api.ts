import { useQuery } from '@tanstack/react-query'
import { api } from '@/lib/api/http'

export type DiscrepancyType = 'PriceDifference' | 'StockShortage' | 'InactiveProduct' | 'ClosedShift'

/** What differed when a counter sale reached the server (ADR 0021). The sale was recorded as it happened. */
export interface SaleDiscrepancy {
  id: string
  saleId: string
  saleNumber: number
  soldAt: string
  soldByName: string | null
  type: DiscrepancyType
  productName: string | null
  /** Written by the server, ready to read: "Ibuprofeno (Caja): se cobró $11.000 y el catálogo dice $12.000." */
  description: string
  expected: number | null
  actual: number | null
  detectedAt: string
  reviewedByName: string | null
  reviewedAt: string | null
  reviewNote: string | null
}

// The real-time topic "discrepancies" invalidates everything under this prefix.
export const discrepancyKeys = {
  all: ['discrepancies'] as const,
  list: (includeReviewed: boolean) => ['discrepancies', { includeReviewed }] as const,
}

export function listDiscrepancies(includeReviewed: boolean, signal?: AbortSignal): Promise<SaleDiscrepancy[]> {
  return api<SaleDiscrepancy[]>(`/api/sale-discrepancies?includeReviewed=${includeReviewed}`, { signal })
}

export function reviewDiscrepancy(id: string, note: string): Promise<void> {
  return api<void>(`/api/sale-discrepancies/${id}/review`, { method: 'POST', body: { note } })
}

/** Pending ones, for the counter in the menu (same query as the page's default list). */
export function usePendingDiscrepancyCount(enabled: boolean): number {
  const pending = useQuery({
    queryKey: discrepancyKeys.list(false),
    queryFn: ({ signal }) => listDiscrepancies(false, signal),
    enabled,
  })
  return pending.data?.length ?? 0
}
