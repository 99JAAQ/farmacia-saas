import { call, createPharmacy, createProductWithStock, createUser } from './api'
import { expect, loginInBrowser, test } from './fixtures'

interface Discrepancy {
  type: string
  saleNumber: number
}

/**
 * ADR 0021, end to end against the real container: the POS sells without internet, the sale reaches the server by
 * itself when the connection returns, and what no longer matched is left for the owner.
 */
test('sin internet se sigue vendiendo; al volver la conexión la venta llega y la dueña revisa la diferencia', async ({ page, browser }) => {
  const pharmacy = await createPharmacy()
  const { name } = await createProductWithStock(pharmacy, 1) // one box: the offline sale will find none left
  const cashier = await createUser(pharmacy, 'Cashier')
  await call('POST', '/api/cash-sessions', cashier.token, { openingFloat: 0 })

  await loginInBrowser(page, cashier.email, 'Propia2026x')
  await expect(page.getByRole('heading', { name: /Hola/ })).toBeVisible()
  await page.goto('/vender')
  // The service worker must control the page before the network goes away: it is what opens the app offline.
  await page.waitForFunction(() => navigator.serviceWorker.controller !== null, undefined, { timeout: 30_000 })

  const sell = async () => {
    await page.locator('#pos-search').fill(name.slice(0, 15))
    await page.getByRole('list', { name: 'Productos' }).getByRole('button', { name: new RegExp(name) }).click()
    await page.getByRole('button', { name: 'Exacto' }).click()
    await page.getByRole('button', { name: /Cobrar/ }).click()
    const ticket = page.getByRole('dialog')
    await expect(ticket).toContainText('Tiquete N.º')
    const number = Number((await ticket.getByText(/Tiquete N\.º \d+/).textContent())?.match(/\d+/)?.[0])
    await page.getByRole('button', { name: 'Nueva venta' }).click()
    return number
  }

  // With internet: the last box, sent at once.
  const first = await sell()
  await expect(page.getByText('Pendiente de enviar')).toHaveCount(0, { timeout: 10_000 })

  // The internet goes down, and the page is even reloaded: the cashier keeps selling.
  await page.context().setOffline(true)
  await page.reload()
  await expect(page.getByText('Sin conexión a internet.')).toBeVisible()
  const second = await sell()
  expect(second).toBe(first + 1) // the next number of the device's block, printed without the server
  await expect(page.getByText('1 venta pendiente de enviar')).toBeVisible()

  // The internet comes back: the queue sends the sale by itself.
  await page.context().setOffline(false)
  await expect(page.getByText('Pendiente de enviar')).toHaveCount(0, { timeout: 30_000 })
  await expect(page.getByText('Sin conexión a internet.')).toBeHidden()

  // The box was already gone: the sale is recorded as it happened, and the owner gets the discrepancy.
  const flags = await call<Discrepancy[]>('GET', '/api/sale-discrepancies', pharmacy.ownerToken)
  expect(flags).toEqual([expect.objectContaining({ type: 'StockShortage', saleNumber: second })])

  const ownerContext = await browser.newContext()
  const owner = await ownerContext.newPage()
  await loginInBrowser(owner, pharmacy.ownerEmail, pharmacy.ownerPassword)
  await expect(owner.getByRole('link', { name: /Inconsistencias/ }).first()).toContainText('1')
  await owner.getByRole('link', { name: /Inconsistencias/ }).first().click()
  await expect(owner.getByText(`Tiquete N.º ${second}`)).toBeVisible()
  await owner.getByRole('button', { name: 'Marcar como revisada' }).click()
  await owner.getByLabel('Qué se hizo').fill('Se contó el estante y se ajustó el lote.')
  await owner.getByRole('dialog').getByRole('button', { name: 'Marcar como revisada' }).click()
  await expect(owner.getByText('No hay inconsistencias por revisar.')).toBeVisible()
  await ownerContext.close()
})
