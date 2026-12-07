import { LogoutButton } from './LogoutButton'
import { OfflineBanner } from './OfflineBanner'
import { usePendingDiscrepancyCount } from '@/features/discrepancies/api'
import { useStockAlertCount } from '@/features/inventory/alerts'
import { LowStockNotice } from '@/features/inventory/StockAlertsWatcher'
import { can } from '@/features/auth/permissions'
import { useRealtime } from '@/lib/realtime/useRealtime'
import { useSalesQueueSender } from '@/features/sales/useOutbox'
import { usePharmacy } from '@/features/pharmacy/usePharmacy'
import { useEffect } from 'react'
import { Link, NavLink, Outlet, useLocation } from 'react-router'
import { applyUpdateOnNavigation } from '@/lib/offline/appUpdate'
import { roleLabels } from '@/features/auth/roles'
import { useAuth } from '@/features/auth/useAuth'
import { cn } from '@/lib/utils'
import { Logo } from './Logo'
import { sectionsFor } from './navigation'

/**
 * Sidebar on wide screens (the register's computer); a top bar with scrollable links on narrow ones.
 * Both read the same sections, filtered by the user's permissions.
 */
export function AppLayout() {
  const { user, status } = useAuth()
  const { pathname } = useLocation()
  // A new version of the app starts on a move between screens, never in the middle of a sale.
  useEffect(() => void applyUpdateOnNavigation(), [pathname])
  const sections = sectionsFor(user)
  const pharmacy = usePharmacy()
  // Live updates for every screen of a pharmacy's user (the hub refuses the platform administrator).
  useRealtime(status === 'authenticated' && user?.pharmacyId != null && !user.mustChangePassword)
  // Sends the sales queue from any screen (ADR 0021); only with a real session, there is no token offline.
  useSalesQueueSender(user, status === 'authenticated' && can(user, 'operateCash'))
  const roles = user?.roles.map((role) => roleLabels[role]).join(', ')
  const watchesStock = can(user, 'manageInventory')
  const alertCount = useStockAlertCount(watchesStock)
  const discrepancyCount = usePendingDiscrepancyCount(status === 'authenticated' && can(user, 'reviewDiscrepancies'))

  const links = sections.map(({ to, label, icon: Icon }) => (
    <NavLink
      key={to}
      to={to}
      end={to === '/'} // "Compras" stays highlighted on /compras/nueva too
      className={({ isActive }) =>
        cn(
          'flex shrink-0 items-center gap-3 rounded-lg px-3 py-2 text-sm font-medium text-sidebar-foreground/75 transition-colors',
          'hover:bg-sidebar-accent hover:text-sidebar-accent-foreground',
          isActive && 'bg-sidebar-accent text-sidebar-accent-foreground',
        )
      }
    >
      <Icon className="size-4" aria-hidden="true" />
      {label}
      {to === '/alertas' && alertCount > 0 && (
        <span className="ml-auto rounded-full bg-warning/15 px-2 py-0.5 text-xs font-semibold text-warning tabular-nums" aria-label={`${alertCount} alertas`}>
          {alertCount}
        </span>
      )}
      {to === '/inconsistencias' && discrepancyCount > 0 && (
        <span className="ml-auto rounded-full bg-warning/15 px-2 py-0.5 text-xs font-semibold text-warning tabular-nums" aria-label={`${discrepancyCount} por revisar`}>
          {discrepancyCount}
        </span>
      )}
    </NavLink>
  ))

  return (
    <div className="min-h-svh bg-muted md:grid md:grid-cols-[15rem_1fr]">
      <aside className="hidden border-r bg-sidebar md:sticky md:top-0 md:flex md:h-svh md:flex-col">
        <div className="grid gap-1 px-5 py-5">
          <Logo />
          {/* Which pharmacy this session works in: with several on the platform, it must be obvious. */}
          <div className="truncate pl-[2.625rem] text-xs text-muted-foreground">
            {user?.pharmacyId === null ? 'Plataforma' : pharmacy.data?.name}
          </div>
        </div>
        <nav aria-label="Secciones" className="grid gap-1 px-3">
          {links}
        </nav>
        <div className="mt-auto border-t p-4">
          <div className="truncate text-sm font-medium">{user?.fullName}</div>
          <div className="truncate text-xs text-muted-foreground">{roles}</div>
          {user?.isDemo ? (
            <p className="mt-2 text-xs text-muted-foreground">Demostración: los datos vuelven a empezar cada día.</p>
          ) : (
            <Link to="/cambiar-clave" className="mt-2 block text-xs text-muted-foreground underline-offset-4 hover:text-foreground hover:underline">
              Cambiar contraseña
            </Link>
          )}
          <LogoutButton label="Cerrar sesión" className="mt-3 w-full" />
        </div>
      </aside>

      <header className="border-b bg-sidebar md:hidden">
        <div className="flex items-center justify-between px-4 py-3">
          <Logo />
          <LogoutButton label="Salir" />
        </div>
        <nav aria-label="Secciones" className="flex gap-1 overflow-x-auto px-3 pb-2">
          {links}
        </nav>
      </header>

      <main className="mx-auto w-full max-w-6xl px-4 py-6 md:px-8 md:py-8">
        <OfflineBanner />
        {watchesStock && status === 'authenticated' && <LowStockNotice />}
        <Outlet />
      </main>
    </div>
  )
}
