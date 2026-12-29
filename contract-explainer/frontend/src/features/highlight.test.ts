import { describe, expect, it } from 'vitest'
import { daysUntil, splitAround } from './highlight'

describe('splitAround', () => {
  it('splits around a valid span', () => {
    expect(splitAround('The tenant must pay rent.', 4, 10)).toEqual({ before: 'The ', mark: 'tenant', after: ' must pay rent.' })
  })
  it('returns the whole text for a missing or bad span', () => {
    expect(splitAround('abc', null, null)).toEqual({ before: 'abc', mark: '', after: '' })
    expect(splitAround('abc', 2, 9)).toEqual({ before: 'abc', mark: '', after: '' })
  })
})

describe('daysUntil', () => {
  it('counts calendar days', () => {
    const now = new Date(2026, 11, 27, 23, 30)
    expect(daysUntil('2026-12-28', now)).toBe(1)
    expect(daysUntil('2026-12-27', now)).toBe(0)
    expect(daysUntil('2026-12-01', now)).toBe(-26)
  })
})
