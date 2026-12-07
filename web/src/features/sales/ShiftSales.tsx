import { useQuery } from '@tanstack/react-query'
import { useState } from 'react'
import { Button } from '@/components/ui/button'
import { Table, TableBody, TableCell, TableHead, TableHeader, TableRow } from '@/components/ui/table'
import { formatMoney, formatTime } from '@/lib/format'
import { getSale, listShiftSales, saleKeys, type Sale } from './api'
import { paymentMethodLabels } from './labels'
import type { OutboxEntry } from './outbox'
import { TicketDialog } from './Ticket'

/**
 * The shift's sales, newest first, to print a ticket again. Sales still in this device's queue come first, with
 * their state, and print from the copy kept in the browser (ADR 0021).
 */
export function ShiftSales({ cashSessionId, pending = [] }: { cashSessionId: string; pending?: readonly OutboxEntry[] }) {
  const [selectedId, setSelectedId] = useState<string | null>(null)
  const [localTicket, setLocalTicket] = useState<Sale | null>(null)

  const sales = useQuery({
    queryKey: saleKeys.byShift(cashSessionId),
    queryFn: ({ signal }) => listShiftSales(cashSessionId, signal),
  })
  const selected = useQuery({
    queryKey: saleKeys.detail(selectedId ?? ''),
    queryFn: ({ signal }) => getSale(selectedId ?? '', signal),
    enabled: selectedId !== null,
  })

  const queued = [...pending].sort((a, b) => b.number - a.number)
  const queuedIds = new Set(queued.map((entry) => entry.id))
  // Without internet the server's list cannot load: the queued sales are shown anyway.
  const sent = (sales.data ?? []).filter((sale) => !queuedIds.has(sale.id))

  if (queued.length === 0) {
    if (sales.isPending) return <p className="text-sm text-muted-foreground">Cargando las ventas del turno…</p>
    if (sales.isError) return <p className="text-sm text-destructive">{sales.error.message}</p>
    if (sent.length === 0) return <p className="text-sm text-muted-foreground">Todavía no hay ventas en este turno.</p>
  }

  return (
    <>
      <Table>
        <TableHeader>
          <TableRow>
            <TableHead>N.º</TableHead>
            <TableHead>Hora</TableHead>
            <TableHead>Pago</TableHead>
            <TableHead className="text-right">Total</TableHead>
            <TableHead className="w-0" />
          </TableRow>
        </TableHeader>
        <TableBody>
          {queued.map(({ ticket, status, error }) => (
            <TableRow key={ticket.id}>
              <TableCell className="font-medium">{ticket.number}</TableCell>
              <TableCell>{formatTime(ticket.soldAt)}</TableCell>
              <TableCell>
                {ticket.payments.map((payment) => paymentMethodLabels[payment.method]).join(' + ')}
                <div className={status === 'rejected' ? 'text-xs text-destructive' : 'text-xs text-warning'}>
                  {status === 'rejected' ? `El servidor no la aceptó: ${error}` : 'Pendiente de enviar'}
                </div>
              </TableCell>
              <TableCell className="text-right tabular-nums">{formatMoney(ticket.total)}</TableCell>
              <TableCell>
                <Button variant="outline" size="sm" onClick={() => setLocalTicket(ticket)}>
                  Ver tiquete
                </Button>
              </TableCell>
            </TableRow>
          ))}
          {sent.map((sale) => (
            <TableRow key={sale.id}>
              <TableCell className="font-medium">{sale.number}</TableCell>
              <TableCell>{formatTime(sale.soldAt)}</TableCell>
              <TableCell>{sale.methods.map((method) => paymentMethodLabels[method]).join(' + ')}</TableCell>
              <TableCell className="text-right tabular-nums">{formatMoney(sale.total)}</TableCell>
              <TableCell>
                <Button variant="outline" size="sm" onClick={() => setSelectedId(sale.id)}>
                  Ver tiquete
                </Button>
              </TableCell>
            </TableRow>
          ))}
        </TableBody>
      </Table>
      {selected.isError && <p className="text-sm text-destructive">{selected.error.message}</p>}
      <TicketDialog
        sale={selectedId !== null && selected.data?.id === selectedId ? selected.data : null}
        title="Tiquete"
        closeLabel="Cerrar"
        onClose={() => setSelectedId(null)}
      />
      <TicketDialog sale={localTicket} title="Tiquete" closeLabel="Cerrar" onClose={() => setLocalTicket(null)} />
    </>
  )
}
