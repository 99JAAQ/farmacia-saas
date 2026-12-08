import { mkdir } from 'node:fs/promises'
import { expect, test, type APIRequestContext, type Page } from '@playwright/test'
import { card, pause, pointerScript, say, typeSlowly } from './stage'

/**
 * The demo video (ADR 0022): a 2-3 minute tour of the public demo, with subtitles in Spanish or English
 * (VIDEO_LANG=es|en). npm run video records both and converts them to MP4 in video/out/.
 */
const lang = process.env.VIDEO_LANG === 'en' ? 'en' : 'es'
const t = (es: string, en: string) => (lang === 'en' ? en : es)

test('recorrido de la demo', async ({ browser, baseURL, playwright }) => {
  const outDir = `video/out/${lang}`
  await mkdir(outDir, { recursive: true })
  const context = await browser.newContext({
    viewport: { width: 1280, height: 720 },
    recordVideo: { dir: outDir, size: { width: 1280, height: 720 } },
    serviceWorkers: 'allow',
  })
  await context.addInitScript(pointerScript)
  const page = await context.newPage()

  // ---- Opening -------------------------------------------------------------------------------------------------
  await page.goto('/login')
  await expect(page.getByRole('button', { name: /Entrar como cajero/ })).toBeVisible()
  await card(page, 'Farmacia SaaS', [
    t('Gestión para una droguería real en Colombia', 'Management software for a real drugstore in Colombia'),
    t('Punto de venta · caja · inventario por lotes · compras · fiado', 'Point of sale · cash register · batch inventory · purchases · store credit'),
    t('Multi-tenant, en tiempo real y funciona sin internet', 'Multi-tenant, real-time, and it works without internet'),
  ], 5500)

  await say(page, t(
    'La demo pública: se entra con un rol, sin contraseña. Los datos vuelven a empezar cada día.',
    'The public demo: pick a role, no password. The data starts over every day.'))
  await page.getByRole('button', { name: /Entrar como cajero/ }).hover()
  await pause(page, 600)
  await page.getByRole('button', { name: /Entrar como cajero/ }).click()

  // ---- The cashier sells ----------------------------------------------------------------------------------------
  await page.waitForURL('**/vender')
  await page.waitForFunction(() => navigator.serviceWorker.controller !== null, undefined, { timeout: 30_000 })
  await say(page, t(
    'El cajero vende en su turno abierto. La búsqueda ignora tildes y mayúsculas; también sirve el lector de código de barras.',
    'The cashier sells in their open shift. Search ignores accents and case; a barcode scanner works too.'))

  await addToCart(page, 'acetaminofen', /Acetaminofén 500 mg/)
  const presentation = page.getByLabel('Presentación de Acetaminofén 500 mg')
  const sobre = await presentation.locator('option', { hasText: 'Sobre' }).getAttribute('value')
  await presentation.selectOption(sobre!)
  await page.getByLabel(/Agregar una unidad de Acetaminofén/).click()
  await say(page, t(
    'Venta fraccionada: caja, sobre o unidad, cada una con su precio. El stock se lleva en tabletas.',
    'Fractional sales: box, sachet or single unit, each with its own price. Stock is kept in tablets.'))

  await addToCart(page, 'dolex', /Dolex Forte/)
  await say(page, t(
    'Pago mixto, como es común en el mostrador: una parte por Nequi y el resto en efectivo, con la devuelta.',
    'Split payment, common at the counter: part by mobile wallet and the rest in cash, with change.'))
  await page.getByRole('button', { name: 'Nequi / Daviplata' }).click()
  await page.locator('#pay-DigitalWallet').fill('5000')
  await typeSlowly(page.locator('#cashReceived'), '20000')
  await pause(page, 1500)
  await page.getByRole('button', { name: /Cobrar/ }).click()
  await expect(page.getByRole('dialog')).toContainText('Tiquete N.º')
  await say(page, t(
    'El tiquete, para impresora térmica de 80 mm. Los lotes salen por FEFO: primero lo que vence primero.',
    'The receipt, for an 80 mm thermal printer. Batches go out FEFO: first to expire, first out.'))
  await page.getByRole('button', { name: 'Nueva venta' }).click()

  // ---- Without internet -----------------------------------------------------------------------------------------
  await say(page, t(
    'Se va el internet (en la farmacia pasa seguido). Incluso al recargar, la app abre: es una PWA.',
    'The internet goes down (it often does at the pharmacy). Even after a reload the app opens: it is a PWA.'))
  await context.setOffline(true)
  await page.reload()
  await expect(page.getByText('Sin conexión a internet.')).toBeVisible()
  await pause(page, 1500)
  await addToCart(page, 'suero', /Suero oral/)
  await page.getByRole('button', { name: 'Exacto' }).click()
  await page.getByRole('button', { name: /Cobrar/ }).click()
  await expect(page.getByRole('dialog')).toContainText('Tiquete N.º')
  await say(page, t(
    'Se sigue vendiendo. El tiquete sale con su número definitivo: el equipo tiene reservado un bloque de números.',
    'Sales go on. The receipt gets its final number: this device holds a reserved block of numbers.'))
  await page.getByRole('button', { name: 'Nueva venta' }).click()
  await expect(page.getByText(/1 venta pendiente de enviar/)).toBeVisible()
  await say(page, t(
    'La venta espera en una cola local (IndexedDB)…',
    'The sale waits in a local queue (IndexedDB)…'))
  await context.setOffline(false)
  await expect(page.getByText(/pendiente de enviar/)).toHaveCount(0, { timeout: 30_000 })
  await say(page, t(
    '…y al volver la conexión se envía sola. El envío es idempotente: un reintento nunca duplica la venta.',
    '…and when the connection returns it is sent by itself. Sending is idempotent: a retry never duplicates a sale.'))

  // ---- The owner -------------------------------------------------------------------------------------------------
  await page.getByRole('button', { name: 'Cerrar sesión' }).click()
  await page.getByRole('button', { name: /Entrar como dueño/ }).click()
  await page.waitForURL((url) => url.pathname === '/')
  await expect(page.getByText('Ventas netas')).toBeVisible()
  await say(page, t(
    'La dueña ve el día: ventas, margen bruto con el costo real de cada lote, IVA y medios de pago.',
    "The owner sees the day: sales, gross margin from each batch's real cost, VAT and payment methods."))

  const before = await page.locator('[data-slot=card-content]').filter({ hasText: 'Ticket promedio' }).innerText()
  await say(page, t(
    'Ahora otra caja vende. Mire el número de ventas…',
    'Now another register makes a sale. Watch the number of sales…'))
  await sellFromAnotherRegister(playwright.request, baseURL!)
  await expect(page.locator('[data-slot=card-content]').filter({ hasText: 'Ticket promedio' })).not.toHaveText(before, { timeout: 10_000 })
  await say(page, t(
    '…se actualizó solo, en menos de un segundo: SignalR avisa a las pantallas de esa farmacia.',
    "…it updated by itself, in under a second: SignalR notifies that pharmacy's screens."))

  await page.getByRole('link', { name: /Inconsistencias/ }).first().click()
  await expect(page.getByRole('button', { name: 'Marcar como revisada' }).first()).toBeVisible()
  await say(page, t(
    'Una venta hecha sin internet con el precio de antes. No se rechaza: se registra como pasó y queda para revisar.',
    'A sale made offline at the old price. It is not rejected: it is recorded as it happened and flagged for review.'))
  await page.getByRole('button', { name: 'Marcar como revisada' }).first().click()
  await typeSlowly(page.getByLabel('Qué se hizo'), t('Se habló con el cajero.', 'Talked to the cashier.'))
  await page.getByRole('dialog').getByRole('button', { name: 'Marcar como revisada' }).click()
  await pause(page, 1500)

  await page.getByRole('link', { name: /Alertas/ }).first().click()
  await expect(page.getByText('Bajo el mínimo')).toBeVisible()
  await say(page, t(
    'Alertas: productos bajo su mínimo, lotes vencidos con unidades y los que vencen en 90 días.',
    'Alerts: products below their minimum, expired batches still on the shelf, and those expiring within 90 days.'))

  await page.getByRole('link', { name: /Clientes/ }).first().click()
  await page.getByRole('tab', { name: 'Quién debe' }).click()
  await say(page, t(
    'Fiado a clientes de confianza, con cupo y abonos, como un kardex de la cuenta.',
    'Store credit for trusted customers, with a limit and payments, kept like a ledger.'))

  await page.getByRole('link', { name: /Compras/ }).first().click()
  await expect(page.getByText('Por pagar')).toBeVisible()
  await say(page, t(
    'Compras con lote y vencimiento por línea, y cuentas por pagar: esta factura ya está vencida.',
    'Purchases with batch and expiration per line, and accounts payable: this invoice is overdue.'))
  await say(page, '', { wait: false })

  // ---- Closing ---------------------------------------------------------------------------------------------------
  await card(page, 'Farmacia SaaS', [
    '.NET 10 · Clean Architecture · CQRS · EF Core · SQL Server Row-Level Security',
    'React 19 · TypeScript · PWA · SignalR · Docker · GitHub Actions · Azure',
    t('Más de 580 tests, incluidos e2e con Playwright', '580+ tests, including end-to-end with Playwright'),
    'github.com/99JAAQ/farmacia-saas',
  ], 7000)

  await context.close()
})

async function addToCart(page: Page, search: string, product: RegExp) {
  const box = page.locator('#pos-search')
  await box.fill('')
  await typeSlowly(box, search)
  await page.getByRole('list', { name: 'Productos' }).getByRole('button', { name: product }).click()
  await pause(page, 700)
}

/** A sale at "another register", through the API: the demo cashier's own shift, paid in cash. */
async function sellFromAnotherRegister(request: { newContext: (options: { baseURL: string }) => Promise<APIRequestContext> }, baseURL: string) {
  const api = await request.newContext({ baseURL })
  const session = await (await api.post('/api/auth/demo', { data: { role: 'Cashier' } })).json()
  const headers = { Authorization: `Bearer ${session.accessToken}` }
  const [product] = await (await api.get('/api/products?search=Ibuprofeno', { headers })).json()
  const unit = product.saleUnits[0]
  const response = await api.post('/api/sales', {
    headers,
    data: { lines: [{ productId: product.id, saleUnitId: unit.id, quantity: 1 }], payments: [{ method: 'Cash', amount: unit.price }], prescriptionChecked: false },
  })
  expect(response.status()).toBe(201)
  await api.dispose()
}
