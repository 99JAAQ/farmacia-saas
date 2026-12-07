import type { Product } from '@/features/products/api'
import type { ProductSelection } from '@/features/products/scan'
import type { VatRate } from '@/features/purchases/api'

export interface CartUnit {
  id: string
  name: string
  price: number
}

/** One line of the cart: a product in one presentation. Prices are copies, for the estimate only. */
export interface CartLine {
  productId: string
  productName: string
  requiresPrescription: boolean
  saleUnitId: string
  quantity: number
  /** The product's presentations, so the line can switch between box, blister and unit. */
  units: CartUnit[]
  /** To break down the VAT on a ticket made in the browser. Missing in carts saved before the offline POS. */
  vatRate?: VatRate
  /** The product or the presentation is no longer in the POS catalog (discontinued): it cannot be sold. */
  unavailable?: boolean
}

export type Cart = CartLine[]

export const emptyCart: Cart = []

const sameLine = (line: CartLine, productId: string, saleUnitId: string) =>
  line.productId === productId && line.saleUnitId === saleUnitId

export function unitOf(line: CartLine): CartUnit {
  return line.units.find((unit) => unit.id === line.saleUnitId) ?? { id: line.saleUnitId, name: '', price: 0 }
}

/**
 * Scanning the same box again adds one more instead of a second line (a reader may scan it three times).
 * A new line goes on top: the cashier looks at what was just scanned.
 */
export function addToCart(cart: Cart, { product, saleUnit }: ProductSelection): Cart {
  if (cart.some((line) => sameLine(line, product.id, saleUnit.id)))
    return cart.map((line) => (sameLine(line, product.id, saleUnit.id) ? { ...line, quantity: line.quantity + 1 } : line))

  const line: CartLine = {
    productId: product.id,
    productName: product.name,
    requiresPrescription: product.requiresPrescription,
    saleUnitId: saleUnit.id,
    quantity: 1,
    units: product.saleUnits.map(({ id, name, price }) => ({ id, name, price })),
    vatRate: product.vatRate,
  }
  return [line, ...cart]
}

/** Whole units of at least 1; anything else is ignored (removing a line is an explicit action). */
export function setQuantity(cart: Cart, productId: string, saleUnitId: string, quantity: number): Cart {
  if (!Number.isInteger(quantity) || quantity < 1) return cart
  return cart.map((line) => (sameLine(line, productId, saleUnitId) ? { ...line, quantity } : line))
}

/** Box -> blister, say. If the product already has a line in that presentation, both merge. */
export function changeUnit(cart: Cart, productId: string, fromUnitId: string, toUnitId: string): Cart {
  const moving = cart.find((line) => sameLine(line, productId, fromUnitId))
  if (!moving || fromUnitId === toUnitId || !moving.units.some((unit) => unit.id === toUnitId)) return cart

  const target = cart.find((line) => sameLine(line, productId, toUnitId))
  if (target)
    return cart
      .filter((line) => line !== moving)
      .map((line) => (line === target ? { ...line, quantity: line.quantity + moving.quantity } : line))

  return cart.map((line) => (line === moving ? { ...line, saleUnitId: toUnitId } : line))
}

export function removeLine(cart: Cart, productId: string, saleUnitId: string): Cart {
  return cart.filter((line) => !sameLine(line, productId, saleUnitId))
}

export function lineTotal(line: CartLine): number {
  return unitOf(line).price * line.quantity
}

/**
 * Estimated total, to show while the cart is built. Selling has no discounts, so this is plain arithmetic, but the
 * ticket's total (from the server, with the catalog's current prices) is the official one.
 */
export function estimatedTotal(cart: Cart): number {
  return cart.reduce((sum, line) => sum + lineTotal(line), 0)
}

/** The "Fórmula revisada" box is asked for only when some product needs it. */
export function needsPrescription(cart: Cart): boolean {
  return cart.some((line) => line.requiresPrescription)
}

/**
 * The cart with the names, prices and VAT of the POS catalog (ADR 0021): what the cashier sees and charges is the
 * catalog's current price, even for a cart saved hours ago. A line whose product or presentation left the catalog
 * is marked unavailable. Without a catalog yet, the cart as it is.
 */
export function withCatalogPrices(cart: Cart, products: readonly Product[] | undefined): Cart {
  if (!products) return cart
  const byId = new Map(products.map((product) => [product.id, product]))
  return cart.map((line) => {
    const product = byId.get(line.productId)
    if (!product || !product.saleUnits.some((unit) => unit.id === line.saleUnitId)) return { ...line, unavailable: true }
    return {
      ...line,
      productName: product.name,
      requiresPrescription: product.requiresPrescription,
      vatRate: product.vatRate,
      units: product.saleUnits.map(({ id, name, price }) => ({ id, name, price })),
      unavailable: false,
    }
  })
}

/** Lines that cannot be sold any more, to ask the cashier to remove them. */
export function unavailableLines(cart: Cart): CartLine[] {
  return cart.filter((line) => line.unavailable === true)
}
