import { describe, expect, it } from 'vitest'
import type { Product } from '@/features/products/api'
import { normalize, searchCatalog } from './posCatalog'

const product = (name: string, activeIngredient: string | null, barcodes: (string | null)[]): Product => ({
  id: name,
  name,
  baseUnitName: 'Tableta',
  requiresPrescription: false,
  vatRate: 'Exempt',
  activeIngredient,
  concentration: null,
  pharmaceuticalForm: null,
  sanitaryRegistration: null,
  categoryId: null,
  isActive: true,
  minimumStock: null,
  saleUnits: barcodes.map((barcode, i) => ({ id: `${name}-${i}`, name: `U${i}`, conversionFactor: 1, price: 1000, barcode })),
})

const catalog = [
  product('Acetaminofén 500 mg', 'Acetaminofén', ['7702057000024', null]),
  product('Dolex Forte', 'Acetaminofén', ['7702057000031']),
  product('Ibuprofeno 400 mg', 'Ibuprofeno', [null]),
]

describe('searching the catalog kept in the browser (same rules as the server)', () => {
  it('finds by name or active ingredient, without accents or case', () => {
    expect(searchCatalog(catalog, 'acetaminofen').map((m) => m.product.name)).toEqual(['Acetaminofén 500 mg', 'Dolex Forte'])
    expect(searchCatalog(catalog, 'IBUPRO').map((m) => m.product.name)).toEqual(['Ibuprofeno 400 mg'])
  })

  it('with a scanned barcode, returns that exact presentation', () => {
    const [match] = searchCatalog(catalog, ' 7702057000031 ')
    expect(match.product.name).toBe('Dolex Forte')
    expect(match.scannedUnit?.barcode).toBe('7702057000031')
  })

  it('does not match a barcode by its middle (only names do)', () => {
    expect(searchCatalog(catalog, '0570000')).toEqual([])
  })

  it('normalizes like the database collation used by the server', () => {
    expect(normalize('  Ñandú ÁCIDO  ')).toBe('nandu acido')
  })
})
