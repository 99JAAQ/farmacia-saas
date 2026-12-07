import { LogOut } from 'lucide-react'
import { useState } from 'react'
import { Button } from '@/components/ui/button'
import { Dialog, DialogContent, DialogDescription, DialogFooter, DialogHeader, DialogTitle } from '@/components/ui/dialog'
import { useAuth } from '@/features/auth/useAuth'
import { useOutbox } from '@/features/sales/useOutbox'

/**
 * Logs out, but first warns if this user still has sales in the device's queue: only they can send them (the server
 * accepts a shift's sales only from whoever opened it), so they wait until this user signs in here again (ADR 0021).
 */
export function LogoutButton({ label, className }: { label: string; className?: string }) {
  const { user, logout } = useAuth()
  const outbox = useOutbox(user?.pharmacyId)
  const [asking, setAsking] = useState(false)
  const unsent = (outbox.data ?? []).filter((entry) => entry.soldBy === user?.id && entry.status === 'pending').length

  return (
    <>
      <Button variant="outline" size="sm" className={className} onClick={() => (unsent > 0 ? setAsking(true) : void logout())}>
        <LogOut aria-hidden="true" />
        {label}
      </Button>
      <Dialog open={asking} onOpenChange={setAsking}>
        <DialogContent>
          <DialogHeader>
            <DialogTitle>{unsent === 1 ? 'Hay 1 venta sin enviar' : `Hay ${unsent} ventas sin enviar`}</DialogTitle>
            <DialogDescription>
              Están guardadas en este equipo y se envían cuando hay internet, pero solo con su sesión: si cierra sesión,
              esperarán a que usted vuelva a entrar en este equipo. Lo mejor es esperar a que se envíen.
            </DialogDescription>
          </DialogHeader>
          <DialogFooter>
            <Button variant="outline" onClick={() => void logout()}>
              Cerrar sesión de todos modos
            </Button>
            <Button onClick={() => setAsking(false)}>Esperar</Button>
          </DialogFooter>
        </DialogContent>
      </Dialog>
    </>
  )
}
