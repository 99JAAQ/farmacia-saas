import { describe, expect, it } from 'vitest'
import type { Product } from '@/features/products/api'
import { ApiError } from '@/lib/api/http'
import type { Sale } from './api'
import { addToCart, estimatedTotal, unavailableLines, withCatalogPrices, type Cart } from './cart'
import { buildCounterSale, vatIncluded } from './counterSale'
import { afterFailure, sendQueue, type OutboxEntry, type OutboxStore } from './outbox'
import { summarizePayment } from './payment'
import { remaining, takeFrom } from './ticketNumbers'

const product = (id: string, price: number, vatRate: Product['vatRate'] = 'Exempt', requiresPrescription = false): Product => ({
  id,
  name: `Producto ${id}`,
  baseUnitName: 'Tableta',
  requiresPrescription,
  vatRate,
  activeIngredient: null,
  concentration: null,
  pharmaceuticalForm: null,
  sanitaryRegistration: null,
  categoryId: null,
  isActive: true,
  minimumStock: null,
  saleUnits: [{ id: `${id}-caja`, name: 'Caja', conversionFactor: 10, price, barcode: null }],
})

const sell = (cart: Cart, products: Product[], cash: number | null, nonCash: { method: 'Card'; amount: number }[] = []) => {
  const priced = withCatalogPrices(cart, products)
  return buildCounterSale({
    id: 'sale-1',
    number: 51,
    deviceId: 'device-1',
    cashSessionId: 'shift-1',
    soldAt: '2026-12-07T15:00:00.000Z',
    sellerName: 'Ana Cajera',
    cart: priced,
    payment: summarizePayment(estimatedTotal(priced), nonCash, cash),
    prescriptionChecked: true,
  })
}

describe('the sale the POS makes on its own (ADR 0021)', () => {
  const ibuprofen = product('ibu', 12_000, 'Standard')
  const syrup = product('jarabe', 8_500, 'Reduced', true)
  const cart = addToCart(addToCart(addToCart([], { product: ibuprofen, saleUnit: ibuprofen.saleUnits[0] }), {
    product: ibuprofen,
    saleUnit: ibuprofen.saleUnits[0],
  }), { product: syrup, saleUnit: syrup.saleUnits[0] })

  it('breaks down the VAT like VatRate.IncludedIn on the server', () => {
    expect(vatIncluded(12_000, 'Standard')).toBe(1_915.97)
    expect(vatIncluded(8_500, 'Reduced')).toBe(404.76)
    expect(vatIncluded(5_000, 'Exempt')).toBe(0)
  })

  it('prints the ticket with the numbers the server will keep', () => {
    const { ticket } = sell(cart, [ibuprofen, syrup], 50_000)

    expect(ticket.number).toBe(51)
    expect(ticket.total).toBe(32_500)
    expect(ticket.vat).toBe(3_831.93 + 404.76)
    expect(ticket.change).toBe(17_500)
    expect(ticket.payments).toEqual([{ method: 'Cash', amount: 32_500, received: 50_000, change: 17_500 }])
    expect(ticket.prescriptionChecked).toBe(true)
  })

  it('sends the prices it charged and the cash handed over, as the server expects them', () => {
    const { request } = sell(cart, [ibuprofen, syrup], 20_000, [{ method: 'Card', amount: 12_500 }])

    expect(request.lines).toEqual([
      { productId: 'jarabe', saleUnitId: 'jarabe-caja', quantity: 1, unitPrice: 8_500 },
      { productId: 'ibu', saleUnitId: 'ibu-caja', quantity: 2, unitPrice: 12_000 },
    ])
    expect(request.payments).toEqual([
      { method: 'Cash', amount: 20_000 },
      { method: 'Card', amount: 12_500 },
    ])
    expect(request).toMatchObject({ deviceId: 'device-1', number: 51, cashSessionId: 'shift-1' })
  })

  it('charges the catalog price of now, not the one saved with the cart', () => {
    const raised = { ...ibuprofen, saleUnits: [{ ...ibuprofen.saleUnits[0], price: 13_000 }] }
    const { request } = sell(cart, [raised, syrup], 50_000)

    expect(request.lines.find((line) => line.productId === 'ibu')?.unitPrice).toBe(13_000)
  })

  it('marks a product that left the catalog, so it is removed before charging', () => {
    expect(unavailableLines(withCatalogPrices(cart, [ibuprofen])).map((line) => line.productId)).toEqual(['jarabe'])
    expect(unavailableLines(withCatalogPrices(cart, undefined))).toEqual([]) // no catalog yet: nothing to say
  })
})

describe('ticket numbers of this device', () => {
  it('takes the lowest one left and moves on to the next block', () => {
    let ranges = [{ first: 101, last: 102 }, { first: 51, last: 51 }]
    const taken: number[] = []
    for (let i = 0; i < 3; i++) {
      const next = takeFrom(ranges)!
      taken.push(next.number)
      ranges = next.rest
    }
    expect(taken).toEqual([51, 101, 102])
    expect(takeFrom(ranges)).toBeNull()
  })

  it('counts what is left', () => {
    expect(remaining([{ first: 1, last: 50 }, { first: 151, last: 160 }])).toBe(60)
  })
})

describe('the sales queue', () => {
  const entry = (number: number, soldBy = 'ana'): OutboxEntry => ({
    id: `sale-${number}`,
    pharmacyId: 'farmacia',
    soldBy,
    cashSessionId: 'shift-1',
    number,
    request: {} as OutboxEntry['request'],
    ticket: {} as Sale,
    queuedAt: '2026-12-07T15:00:00.000Z',
    status: 'pending',
    error: null,
  })

  const memoryStore = (entries: OutboxEntry[]): OutboxStore & { entries: Map<string, OutboxEntry> } => {
    const map = new Map(entries.map((e) => [e.id, e]))
    return {
      entries: map,
      list: async () => [...map.values()],
      put: async (e) => void map.set(e.id, e),
      remove: async (id) => void map.delete(id),
    }
  }

  it('sends in the order the sales were made, and forgets each one the server accepted', async () => {
    const store = memoryStore([entry(53), entry(51), entry(52)])
    const sentOrder: number[] = []

    const result = await sendQueue(store, 'ana', async (e) => sentOrder.push(e.number))

    expect(sentOrder).toEqual([51, 52, 53])
    expect(result).toEqual({ sent: 3, rejected: 0, stopped: false })
    expect(store.entries.size).toBe(0)
  })

  it('without internet stops and keeps the rest, in order, for the next try', async () => {
    const store = memoryStore([entry(51), entry(52), entry(53)])

    const result = await sendQueue(store, 'ana', async (e) => {
      if (e.number === 52) throw new ApiError(0, 'Sin conexión')
    })

    expect(result).toEqual({ sent: 1, rejected: 0, stopped: true })
    expect([...store.entries.keys()]).toEqual(['sale-52', 'sale-53'])
  })

  it('keeps a sale the server refused for a rule, marked, and goes on with the others', async () => {
    const store = memoryStore([entry(51), entry(52)])

    const result = await sendQueue(store, 'ana', async (e) => {
      if (e.number === 51) throw new ApiError(400, 'El número 51 no es de este equipo.')
    })

    expect(result).toEqual({ sent: 1, rejected: 1, stopped: false })
    expect(store.entries.get('sale-51')).toMatchObject({ status: 'rejected', error: 'El número 51 no es de este equipo.' })
  })

  it("only sends the signed-in user's sales (the server accepts them only from whoever opened the shift)", async () => {
    const store = memoryStore([entry(51, 'ana'), entry(52, 'luis')])
    const sent: string[] = []

    await sendQueue(store, 'luis', async (e) => sent.push(e.id))

    expect(sent).toEqual(['sale-52'])
    expect(store.entries.has('sale-51')).toBe(true)
  })

  it('retries what can change and gives up on what cannot', () => {
    expect(afterFailure(new ApiError(0, 'red'))).toBe('retry')
    expect(afterFailure(new ApiError(401, 'sesión'))).toBe('retry')
    expect(afterFailure(new ApiError(409, 'copia simultánea'))).toBe('retry')
    expect(afterFailure(new ApiError(503, 'servidor'))).toBe('retry')
    expect(afterFailure(new ApiError(400, 'regla'))).toBe('reject')
    expect(afterFailure(new ApiError(403, 'turno ajeno'))).toBe('reject')
    expect(afterFailure(new ApiError(404, 'turno no existe'))).toBe('reject')
  })
})
