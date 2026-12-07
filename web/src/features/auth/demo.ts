import { Package, ShoppingCart, Store } from 'lucide-react'
import type { ComponentType } from 'react'
import type { Role, User } from '@/lib/api/types'

/** What each role does in the demo, and where it starts. */
export const demoRoles: Partial<Record<Role, { icon: ComponentType<{ className?: string }>; does: string; startsAt: string }>> = {
  Owner: { icon: Store, does: 'Panel del día, fiado, cuentas por pagar e inconsistencias', startsAt: '/' },
  Cashier: { icon: ShoppingCart, does: 'Vender (también sin internet), devoluciones y caja', startsAt: '/vender' },
  StockKeeper: { icon: Package, does: 'Compras con lotes, alertas de stock y vencimientos', startsAt: '/alertas' },
}

/** Where a demo user starts: the screen that shows their role best. */
export function demoStartPath(user: User): string {
  const role = user.roles[0]
  return (role && demoRoles[role]?.startsAt) ?? '/'
}
