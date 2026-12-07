import { describe, expect, it } from 'vitest'
import type { DiscrepancyType } from './api'
import { describePending, discrepancyAdvice, discrepancyTypeLabels } from './labels'

describe('discrepancies for the owner', () => {
  it('says how many wait for review', () => {
    expect(describePending(0)).toBe('No hay inconsistencias por revisar.')
    expect(describePending(1)).toBe('1 inconsistencia por revisar')
    expect(describePending(4)).toBe('4 inconsistencias por revisar')
  })

  it('names every kind the server records, and says what to do about it', () => {
    const types: DiscrepancyType[] = ['PriceDifference', 'StockShortage', 'InactiveProduct', 'ClosedShift']
    for (const type of types) {
      expect(discrepancyTypeLabels[type]).toBeTruthy()
      expect(discrepancyAdvice[type]).toBeTruthy()
    }
  })
})
