import type { VatRate } from '@/features/purchases/api'
import type { Payment, PaymentMethod, Sale } from './api'
import { unitOf, type Cart } from './cart'
import type { PaymentSummary } from './payment'

/** PUT /api/sales/{id}: a sale as it happened at the counter, prices included (ADR 0021). */
export interface CounterSaleRequest {
  deviceId: string
  number: number
  cashSessionId: string
  soldAt: string
  lines: { productId: string; saleUnitId: string; quantity: number; unitPrice: number }[]
  /** Cash: what the customer handed over (the server works out the change, as for any sale). */
  payments: { method: PaymentMethod; amount: number }[]
  prescriptionChecked: boolean
}

const vatPercent: Record<VatRate, number> = { Exempt: 0, Reduced: 5, Standard: 19 }

/** Cents, rounding half away from zero like Money.Round on the server (amounts here are never negative). */
export function roundMoney(amount: number): number {
  return Math.round((amount + Number.EPSILON) * 100) / 100
}

/** The VAT inside a price that includes it, as VatRate.IncludedIn: 12.000 at 19% contains 1.915,97. */
export function vatIncluded(amountWithVat: number, rate: VatRate): number {
  const percent = vatPercent[rate]
  return roundMoney((amountWithVat * percent) / (100 + percent))
}

export interface CounterSaleInput {
  id: string
  number: number
  deviceId: string
  cashSessionId: string
  soldAt: string
  sellerName: string
  /** Priced with the POS catalog (withCatalogPrices). */
  cart: Cart
  payment: PaymentSummary
  prescriptionChecked: boolean
}

/**
 * The sale the POS makes on its own, with or without internet: the request for the queue and the ticket to print
 * now. The ticket follows the server's arithmetic (line totals, VAT per line, cash applied and change), so the copy
 * the server keeps says the same as the paper the customer took.
 */
export function buildCounterSale(input: CounterSaleInput): { request: CounterSaleRequest; ticket: Sale } {
  const { cart, payment } = input
  const prescriptionChecked = input.prescriptionChecked && cart.some((line) => line.requiresPrescription)

  const items = cart.map((line, index) => {
    const unit = unitOf(line)
    const total = roundMoney(unit.price * line.quantity)
    const vatRate = line.vatRate ?? 'Exempt'
    return {
      id: `${input.id}-${index}`,
      productId: line.productId,
      productName: line.productName,
      saleUnitName: unit.name,
      quantity: line.quantity,
      unitPrice: unit.price,
      vatRate,
      total,
      vat: vatIncluded(total, vatRate),
      requiresPrescription: line.requiresPrescription,
      returnedQuantity: 0,
    }
  })

  const payments: Payment[] = payment.payments.map((p) =>
    p.method === 'Cash'
      ? { method: 'Cash', amount: payment.cashDue, received: p.amount, change: payment.change }
      : { method: p.method, amount: p.amount, received: null, change: 0 },
  )

  const ticket: Sale = {
    id: input.id,
    number: input.number,
    soldAt: input.soldAt,
    cashSessionId: input.cashSessionId,
    soldByName: input.sellerName,
    total: roundMoney(items.reduce((sum, item) => sum + item.total, 0)),
    vat: roundMoney(items.reduce((sum, item) => sum + item.vat, 0)),
    change: payment.change,
    customerName: null,
    creditAmount: 0,
    prescriptionChecked,
    items,
    payments,
  }

  const request: CounterSaleRequest = {
    deviceId: input.deviceId,
    number: input.number,
    cashSessionId: input.cashSessionId,
    soldAt: input.soldAt,
    lines: cart.map((line) => ({
      productId: line.productId,
      saleUnitId: line.saleUnitId,
      quantity: line.quantity,
      unitPrice: unitOf(line).price,
    })),
    payments: payment.payments,
    prescriptionChecked,
  }

  return { request, ticket }
}
