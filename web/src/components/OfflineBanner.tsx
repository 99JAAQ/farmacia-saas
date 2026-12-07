import { WifiOff } from 'lucide-react'
import { useAuth } from '@/features/auth/useAuth'
import { useOutbox } from '@/features/sales/useOutbox'
import { useOnline } from '@/lib/offline/useOnline'

/** Says it plainly when there is no internet, and what still works (ADR 0021). */
export function OfflineBanner() {
  const online = useOnline()
  const { status, user } = useAuth()
  const outbox = useOutbox(user?.pharmacyId)
  if (online && status !== 'offline') return null
  const pending = (outbox.data ?? []).filter((entry) => entry.status === 'pending').length

  return (
    <div role="status" className="mb-6 flex items-start gap-3 rounded-lg border border-warning/40 bg-warning/10 p-4 text-sm">
      <WifiOff className="mt-0.5 size-4 shrink-0 text-warning" aria-hidden="true" />
      <p>
        <span className="font-medium">Sin conexión a internet.</span> Puede seguir vendiendo: las ventas se guardan en este
        equipo y se envían solas cuando vuelva la conexión. Lo demás (caja, compras, devoluciones, fiado) espera a que vuelva.
        {pending > 0 && <span className="font-medium"> {pending === 1 ? '1 venta guardada' : `${pending} ventas guardadas`} en este equipo.</span>}
      </p>
    </div>
  )
}
