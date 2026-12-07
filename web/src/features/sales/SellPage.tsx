import { useMutation, useQueryClient } from '@tanstack/react-query'
import { useEffect, useEffectEvent, useRef, useState } from 'react'
import { Alert, AlertDescription } from '@/components/ui/alert'
import { Button } from '@/components/ui/button'
import { Card, CardContent, CardDescription, CardHeader, CardTitle } from '@/components/ui/card'
import type { CashSession } from '@/features/cash/api'
import { RequireOwnShift } from '@/features/cash/RequireOwnShift'
import { customerKeys, type Customer } from '@/features/customers/api'
import { ProductPicker } from '@/features/products/ProductPicker'
import type { User } from '@/lib/api/types'
import { useAuth } from '@/features/auth/useAuth'
import { formatMoney } from '@/lib/format'
import { getDeviceId } from '@/lib/offline/device'
import { uuidv7 } from '@/lib/offline/uuid'
import { registerSale, saleKeys, type RegisterSaleRequest, type Sale } from './api'
import {
  addToCart,
  changeUnit,
  emptyCart,
  estimatedTotal,
  needsPrescription,
  removeLine,
  setQuantity,
  unavailableLines,
  withCatalogPrices,
  type Cart,
} from './cart'
import { buildCounterSale } from './counterSale'
import { enqueueSale } from './outbox'
import { CartTable } from './CartTable'
import { PaymentPanel } from './PaymentPanel'
import { summarizePayment, toAmount, type NonCashRow, type PaymentSummary } from './payment'
import { usePosCatalog } from './posCatalog'
import { ShiftSales } from './ShiftSales'
import { TicketDialog } from './Ticket'
import { nextTicketNumber } from './ticketNumbers'
import { useCart } from './useCart'
import { useOutbox } from './useOutbox'

/** What "Cobrar" decided, taken at the moment of charging (the screen is cleared right after). */
type Charge =
  | { kind: 'credit'; request: RegisterSaleRequest }
  | { kind: 'counter'; cart: Cart; payment: PaymentSummary; prescriptionChecked: boolean }

/** Selling needs a shift of one's own: the cash of every sale belongs to whoever opened the register. */
export function SellPage() {
  return <RequireOwnShift action="vender">{(session, user) => <PointOfSale user={user} session={session} />}</RequireOwnShift>
}

function PointOfSale({ user, session }: { user: User; session: CashSession }) {
  const queryClient = useQueryClient()
  const { status } = useAuth()
  const searchRef = useRef<HTMLInputElement>(null)
  const catalog = usePosCatalog()
  const outbox = useOutbox(user.pharmacyId)
  const [storedCart, setCart] = useCart(user)
  // Always with the catalog's current prices: what is shown is what is charged (ADR 0021).
  const cart = withCatalogPrices(storedCart, catalog.data)
  const [rows, setRows] = useState<NonCashRow[]>([])
  const [creditCustomer, setCreditCustomer] = useState<Customer | null>(null)
  const [cashText, setCashText] = useState('')
  const [prescriptionChecked, setPrescriptionChecked] = useState(false)
  const [ticket, setTicket] = useState<Sale | null>(null)

  const total = estimatedTotal(cart)
  const summary = summarizePayment(
    total,
    rows.map((row) => ({ method: row.method, amount: toAmount(row.text) })),
    cashText.trim() === '' ? null : toAmount(cashText),
    creditCustomer?.credit ?? null,
  )
  const prescriptionNeeded = needsPrescription(cart)
  const onCredit = rows.some((row) => row.method === 'Credit')
  const unavailable = unavailableLines(cart)
  const problem =
    summary.problem ??
    (prescriptionNeeded && !prescriptionChecked ? 'Marque que revisó la fórmula médica.' : null) ??
    (unavailable.length > 0 ? `Quite ${unavailable[0].productName}: ya no se vende (está descontinuado).` : null) ??
    // Credit is checked against the customer's limit at that moment: only with the server (ADR 0021).
    (onCredit && status !== 'authenticated' ? 'El fiado necesita conexión a internet.' : null) ??
    (!onCredit && catalog.data === undefined ? (catalog.isError ? catalog.error.message : 'Cargando el catálogo…') : null)
  const pendingHere = (outbox.data ?? []).filter((entry) => entry.cashSessionId === session.id)

  const mutation = useMutation({
    // The queue works without internet: TanStack Query must not hold the mutation until it is "online".
    networkMode: 'always',
    mutationFn: async (charge: Charge): Promise<Sale> => {
      if (charge.kind === 'credit') return registerSale(charge.request)

      const pharmacyId = user.pharmacyId ?? ''
      const number = await nextTicketNumber(pharmacyId)
      if (number === null)
        throw new Error(
          'Este equipo no tiene números de tiquete reservados. Conéctese a internet un momento para reservarlos y vuelva a cobrar.',
        )
      const id = uuidv7()
      const soldAt = new Date().toISOString()
      const { request, ticket } = buildCounterSale({
        id,
        number,
        deviceId: await getDeviceId(),
        cashSessionId: session.id,
        soldAt,
        sellerName: user.fullName,
        cart: charge.cart,
        payment: charge.payment,
        prescriptionChecked: charge.prescriptionChecked,
      })
      await enqueueSale({
        id,
        pharmacyId,
        soldBy: user.id,
        cashSessionId: session.id,
        number,
        request,
        ticket,
        queuedAt: soldAt,
        status: 'pending',
        error: null,
      })
      return ticket
    },
    onSuccess: (sale) => {
      setTicket(sale)
      setCart(emptyCart)
      setRows([])
      setCreditCustomer(null)
      setCashText('')
      setPrescriptionChecked(false)
      void queryClient.invalidateQueries({ queryKey: saleKeys.byShift(session.id) })
      // A sale on credit changed the customer's balance and what is available.
      if (sale.creditAmount > 0) void queryClient.invalidateQueries({ queryKey: customerKeys.all })
    },
  })

  // Any change to the sale makes an earlier error stale (e.g. "not enough stock" after lowering the quantity).
  const edit = (next: (cart: Cart) => Cart) => {
    mutation.reset()
    // On the priced cart: a presentation added to the catalog since the cart was saved can be chosen too.
    setCart((current) => next(withCatalogPrices(current, catalog.data)))
  }

  const charge = () => {
    if (problem !== null || mutation.isPending) return
    if (onCredit)
      mutation.mutate({
        kind: 'credit',
        request: {
          lines: cart.map(({ productId, saleUnitId, quantity }) => ({ productId, saleUnitId, quantity })),
          payments: summary.payments,
          prescriptionChecked: prescriptionNeeded && prescriptionChecked,
          customerId: creditCustomer?.id,
        },
      })
    else mutation.mutate({ kind: 'counter', cart, payment: summary, prescriptionChecked })
  }

  // F2 charges from anywhere on the page (the cashier's hands stay on the keyboard and the scanner); Esc goes back
  // to the product search. Esc never empties the cart: too easy to press by mistake.
  const onKeyDown = useEffectEvent((event: KeyboardEvent) => {
    if (ticket !== null) return // the ticket dialog handles its own keys
    if (event.key === 'F2') {
      event.preventDefault()
      charge()
    } else if (event.key === 'Escape') {
      searchRef.current?.focus()
    }
  })
  useEffect(() => {
    const listener = (event: KeyboardEvent) => onKeyDown(event)
    window.addEventListener('keydown', listener)
    return () => window.removeEventListener('keydown', listener)
  }, [])

  return (
    <div className="grid gap-6">
      <div className="flex items-baseline justify-between gap-4">
        <h1 className="text-2xl font-semibold">Vender</h1>
        <span className="flex flex-wrap items-baseline gap-x-4 text-sm text-muted-foreground">
          {pendingHere.length > 0 && (
            <span role="status" className="font-medium text-warning">
              {pendingHere.length === 1 ? '1 venta pendiente de enviar' : `${pendingHere.length} ventas pendientes de enviar`}
            </span>
          )}
          <span>F2 cobra · Esc vuelve al buscador</span>
        </span>
      </div>

      <div className="grid gap-6 lg:grid-cols-[1fr_22rem] lg:items-start">
        <section aria-label="Productos" className="grid gap-4">
          <ProductPicker
            ref={searchRef}
            id="pos-search"
            autoFocus
            catalog={catalog.data}
            onSelect={(selection) => edit((current) => addToCart(current, selection))}
          />
          <CartTable
            cart={cart}
            onQuantity={(line, quantity) => edit((current) => setQuantity(current, line.productId, line.saleUnitId, quantity))}
            onUnit={(line, unitId) => edit((current) => changeUnit(current, line.productId, line.saleUnitId, unitId))}
            onRemove={(line) => edit((current) => removeLine(current, line.productId, line.saleUnitId))}
          />
          {cart.length > 0 && (
            <div className="flex justify-end">
              <Button variant="ghost" size="sm" onClick={() => edit(() => emptyCart)}>
                Vaciar la venta
              </Button>
            </div>
          )}
        </section>

        <Card className="lg:sticky lg:top-8">
          <CardHeader>
            <CardDescription>Total estimado</CardDescription>
            <CardTitle className="text-4xl font-semibold tabular-nums">{formatMoney(total)}</CardTitle>
          </CardHeader>
          <CardContent className="grid gap-4">
            <PaymentPanel
              summary={summary}
              cashText={cashText}
              onCashText={(text) => {
                mutation.reset()
                setCashText(text)
              }}
              rows={rows}
              onRows={(next) => {
                mutation.reset()
                setRows(next)
              }}
              creditCustomer={creditCustomer}
              onCreditCustomer={(customer) => {
                mutation.reset()
                setCreditCustomer(customer)
              }}
            />

            {prescriptionNeeded && (
              <label className="flex items-start gap-3 rounded-lg border border-warning/40 bg-warning/10 p-3 text-sm">
                <input
                  type="checkbox"
                  className="mt-0.5 size-4 accent-primary"
                  checked={prescriptionChecked}
                  onChange={(event) => setPrescriptionChecked(event.target.checked)}
                />
                <span>
                  <span className="font-medium">Fórmula revisada.</span> Hay productos que requieren fórmula médica.
                </span>
              </label>
            )}

            {mutation.isError && (
              <Alert variant="destructive" role="alert">
                <AlertDescription>{mutation.error.message}</AlertDescription>
              </Alert>
            )}

            <Button size="lg" className="h-12 text-base" disabled={problem !== null || mutation.isPending} onClick={charge}>
              {mutation.isPending ? 'Cobrando…' : 'Cobrar (F2)'}
            </Button>
            {problem !== null && cart.length > 0 && <p className="text-center text-sm text-muted-foreground">{problem}</p>}
          </CardContent>
        </Card>
      </div>

      <section aria-labelledby="shift-sales" className="grid gap-3">
        <h2 id="shift-sales" className="text-lg font-semibold">
          Ventas de este turno
        </h2>
        <ShiftSales cashSessionId={session.id} pending={pendingHere} />
      </section>

      <TicketDialog sale={ticket} finalFocus={searchRef} onClose={() => setTicket(null)} />
    </div>
  )
}
