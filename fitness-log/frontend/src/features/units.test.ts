import { describe, expect, it } from 'vitest'
import { epley, formatMinutes, formatPace, fromDisplayDistance, fromDisplayWeight, paceMinPerKm, toDisplayDistance, toDisplayWeight } from './units'

describe('fitness units', () => {
  it('converts weight both ways', () => {
    expect(toDisplayWeight(100, 'kg')).toBe(100)
    expect(toDisplayWeight(100, 'lb')).toBe(220.5)
    expect(fromDisplayWeight(225, 'lb')).toBeCloseTo(102.06, 2)
    expect(toDisplayWeight(fromDisplayWeight(135, 'lb'), 'lb')).toBe(135)
  })

  it('converts distance with the paired unit', () => {
    expect(toDisplayDistance(10, 'kg')).toBe(10)
    expect(toDisplayDistance(10, 'lb')).toBe(6.21)
    expect(fromDisplayDistance(3.1, 'lb')).toBeCloseTo(4.989, 3)
  })

  it('computes and formats pace', () => {
    expect(paceMinPerKm(5, 27.5)).toBe(5.5)
    expect(paceMinPerKm(0, 30)).toBeNull()
    expect(formatPace(5.5, 'kg')).toBe('5:30 /km')
    expect(formatPace(5, 'lb')).toBe('8:03 /mi')
    expect(formatPace(4.9999, 'kg')).toBe('5:00 /km')
    expect(formatPace(null, 'kg')).toBe('—')
  })

  it('estimates one-rep max with Epley', () => {
    expect(epley(100, 1)).toBe(100)
    expect(epley(100, 10)).toBeCloseTo(133.33, 2)
    expect(epley(0, 5)).toBe(0)
  })

  it('formats durations', () => {
    expect(formatMinutes(45)).toBe('45m')
    expect(formatMinutes(65)).toBe('1h 05m')
    expect(formatMinutes(0)).toBe('0m')
  })
})
