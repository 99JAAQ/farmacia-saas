import { describe, expect, it } from 'vitest'
import { uuidv7 } from './uuid'

describe('uuidv7 (Ids made by the POS without internet)', () => {
  it('has the shape and the version the server expects', () => {
    expect(uuidv7()).toMatch(/^[0-9a-f]{8}-[0-9a-f]{4}-7[0-9a-f]{3}-[89ab][0-9a-f]{3}-[0-9a-f]{12}$/)
  })

  it('starts with the time, so later sales sort later', () => {
    const earlier = uuidv7(Date.UTC(2026, 11, 7, 10, 0, 0))
    const later = uuidv7(Date.UTC(2026, 11, 7, 10, 0, 1))
    expect(earlier.slice(0, 13) < later.slice(0, 13)).toBe(true)
  })

  it('never repeats', () => {
    const ids = new Set(Array.from({ length: 1000 }, () => uuidv7(1_800_000_000_000)))
    expect(ids.size).toBe(1000)
  })
})
