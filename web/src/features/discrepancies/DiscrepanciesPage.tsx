import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { useState } from 'react'
import { Alert, AlertDescription } from '@/components/ui/alert'
import { Button } from '@/components/ui/button'
import { Card, CardContent, CardDescription, CardHeader, CardTitle } from '@/components/ui/card'
import { Dialog, DialogContent, DialogDescription, DialogFooter, DialogHeader, DialogTitle } from '@/components/ui/dialog'
import { Input } from '@/components/ui/input'
import { Label } from '@/components/ui/label'
import { formatDateTime } from '@/lib/format'
import { discrepancyKeys, listDiscrepancies, reviewDiscrepancy, type SaleDiscrepancy } from './api'
import { describePending, discrepancyAdvice, discrepancyTypeLabels } from './labels'

/**
 * Sales made without internet are recorded as they happened; what no longer matched the server when they arrived
 * waits here for the owner (ADR 0021). Reviewing changes nothing in the sale: it records who looked and what was done.
 */
export function DiscrepanciesPage() {
  const [includeReviewed, setIncludeReviewed] = useState(false)
  const [reviewing, setReviewing] = useState<SaleDiscrepancy | null>(null)
  const list = useQuery({
    queryKey: discrepancyKeys.list(includeReviewed),
    queryFn: ({ signal }) => listDiscrepancies(includeReviewed, signal),
  })

  const pending = (list.data ?? []).filter((d) => d.reviewedAt === null)
  const reviewed = (list.data ?? []).filter((d) => d.reviewedAt !== null)

  return (
    <div className="grid gap-6">
      <div className="grid gap-1">
        <h1 className="text-2xl font-semibold">Inconsistencias</h1>
        <p className="text-sm text-muted-foreground">
          Ventas hechas sin conexión que, al llegar, no cuadraban con el sistema. La venta se registró tal como ocurrió
          en el mostrador; aquí se revisa cada diferencia.
        </p>
      </div>

      {list.isPending && <p className="text-sm text-muted-foreground">Cargando…</p>}
      {list.isError && <p className="text-sm text-destructive">{list.error.message}</p>}

      {list.isSuccess && (
        <>
          <p className="font-medium">{describePending(pending.length)}</p>
          <div className="grid gap-4">
            {pending.map((discrepancy) => (
              <DiscrepancyCard key={discrepancy.id} discrepancy={discrepancy} onReview={() => setReviewing(discrepancy)} />
            ))}
          </div>

          <div>
            <Button variant="outline" size="sm" onClick={() => setIncludeReviewed((value) => !value)}>
              {includeReviewed ? 'Ocultar las revisadas' : 'Ver las revisadas'}
            </Button>
          </div>
          {includeReviewed && (
            <div className="grid gap-4">
              {reviewed.length === 0 && <p className="text-sm text-muted-foreground">Todavía no hay inconsistencias revisadas.</p>}
              {reviewed.map((discrepancy) => (
                <DiscrepancyCard key={discrepancy.id} discrepancy={discrepancy} />
              ))}
            </div>
          )}
        </>
      )}

      <ReviewDialog discrepancy={reviewing} onClose={() => setReviewing(null)} />
    </div>
  )
}

function DiscrepancyCard({ discrepancy, onReview }: { discrepancy: SaleDiscrepancy; onReview?: () => void }) {
  const isReviewed = discrepancy.reviewedAt !== null
  return (
    <Card className={isReviewed ? 'opacity-80' : 'border-warning/40'}>
      <CardHeader>
        <CardDescription>
          Tiquete N.º {discrepancy.saleNumber} · {formatDateTime(discrepancy.soldAt)}
          {discrepancy.soldByName && ` · ${discrepancy.soldByName}`}
        </CardDescription>
        <CardTitle className="text-base">{discrepancyTypeLabels[discrepancy.type]}</CardTitle>
      </CardHeader>
      <CardContent className="grid gap-3 text-sm">
        <p>{discrepancy.description}</p>
        {isReviewed ? (
          <p className="rounded-lg bg-muted p-3">
            <span className="font-medium">Revisada</span>
            {discrepancy.reviewedByName && ` por ${discrepancy.reviewedByName}`} el {formatDateTime(discrepancy.reviewedAt ?? '')}:{' '}
            {discrepancy.reviewNote}
          </p>
        ) : (
          <>
            <p className="text-muted-foreground">{discrepancyAdvice[discrepancy.type]}</p>
            <div>
              <Button size="sm" onClick={onReview}>
                Marcar como revisada
              </Button>
            </div>
          </>
        )}
      </CardContent>
    </Card>
  )
}

function ReviewDialog({ discrepancy, onClose }: { discrepancy: SaleDiscrepancy | null; onClose: () => void }) {
  const queryClient = useQueryClient()
  const [note, setNote] = useState('')
  const mutation = useMutation({
    mutationFn: () => reviewDiscrepancy(discrepancy?.id ?? '', note.trim()),
    onSuccess: () => {
      void queryClient.invalidateQueries({ queryKey: discrepancyKeys.all })
      close()
    },
  })

  const close = () => {
    setNote('')
    mutation.reset()
    onClose()
  }

  return (
    <Dialog open={discrepancy !== null} onOpenChange={(open) => !open && close()}>
      <DialogContent>
        <DialogHeader>
          <DialogTitle>Revisar la inconsistencia</DialogTitle>
          <DialogDescription>{discrepancy?.description}</DialogDescription>
        </DialogHeader>
        <form
          id="review-discrepancy"
          className="grid gap-2"
          onSubmit={(event) => {
            event.preventDefault()
            if (note.trim() !== '') mutation.mutate()
          }}
        >
          <Label htmlFor="review-note">Qué se hizo</Label>
          <Input
            id="review-note"
            autoFocus
            placeholder="Por ejemplo: se contó y se ajustó el lote"
            value={note}
            onChange={(event) => setNote(event.target.value)}
          />
        </form>
        {mutation.isError && (
          <Alert variant="destructive" role="alert">
            <AlertDescription>{mutation.error.message}</AlertDescription>
          </Alert>
        )}
        <DialogFooter>
          <Button variant="outline" onClick={close}>
            Cancelar
          </Button>
          <Button type="submit" form="review-discrepancy" disabled={note.trim() === '' || mutation.isPending}>
            {mutation.isPending ? 'Guardando…' : 'Marcar como revisada'}
          </Button>
        </DialogFooter>
      </DialogContent>
    </Dialog>
  )
}
