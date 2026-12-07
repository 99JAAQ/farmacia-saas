import type { Role, User } from '@/lib/api/types'

/**
 * Mirrors the API's named policies (src/Farmacia.Api/Authentication/Policies.cs).
 * Only for the user experience (hiding routes and buttons): the API is what actually enforces them.
 */
const policies: Record<'manageCatalog' | 'receivePurchases' | 'operateCash' | 'manageCredit' | 'manageInventory' | 'paySuppliers' | 'managePharmacy' | 'manageUsers' | 'managePlatform' | 'viewDashboard' | 'reviewDiscrepancies', readonly Role[]> = {
  manageCatalog: ['Owner', 'StockKeeper'],
  receivePurchases: ['Owner', 'StockKeeper'],
  operateCash: ['Owner', 'Cashier'],
  manageCredit: ['Owner'],
  manageInventory: ['Owner', 'StockKeeper'],
  paySuppliers: ['Owner'],
  managePharmacy: ['Owner'],
  manageUsers: ['Owner'],
  managePlatform: ['PlatformAdmin'],
  viewDashboard: ['Owner'],
  reviewDiscrepancies: ['Owner'],
}

export type Policy = keyof typeof policies

/** Refused to the public demo's users, whom every visitor shares (ADR 0022). */
const notInDemo: ReadonlySet<Policy> = new Set<Policy>(['managePharmacy', 'manageUsers'])

/** Like the API, every policy refuses a user who still has a temporary password. */
export function can(user: User | null, policy: Policy): boolean {
  if (user === null || user.mustChangePassword) return false
  if (user.isDemo && notInDemo.has(policy)) return false
  return user.roles.some((role) => policies[policy].includes(role))
}
