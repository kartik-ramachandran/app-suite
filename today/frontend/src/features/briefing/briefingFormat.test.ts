import { describe, expect, it } from 'vitest'
import { greeting, headline, localToday, longDate, splitSections } from './briefingFormat'
import type { BriefingSection } from './briefingApi'

const section = (key: BriefingSection['key'], count: number, status: BriefingSection['status'] = 'ok'): BriefingSection =>
  ({ key, title: key, status, count, items: [], notes: [] })

describe('briefingFormat', () => {
  it('greets by the hour', () => {
    expect(greeting(3)).toBe('Good evening')
    expect(greeting(8)).toBe('Good morning')
    expect(greeting(13)).toBe('Good afternoon')
    expect(greeting(20)).toBe('Good evening')
  })

  it('reads an ISO day without shifting it', () => {
    expect(longDate('2026-12-27', 'en-GB')).toBe('Sunday 27 December')
    expect(longDate('nonsense')).toBe('nonsense')
  })

  it('formats today as yyyy-MM-dd', () => {
    expect(localToday(new Date(2026, 0, 5))).toBe('2026-01-05')
  })

  it('splits busy, clear, missing and failed sections', () => {
    const parts = splitSections([section('due', 2), section('calendar', 0), section('plants', 0, 'missing'), section('people', 0, 'unavailable')])
    expect(parts.busy.map(s => s.key)).toEqual(['due'])
    expect(parts.clear.map(s => s.key)).toEqual(['calendar'])
    expect(parts.missing.map(s => s.key)).toEqual(['plants'])
    expect(parts.unavailable.map(s => s.key)).toEqual(['people'])
  })

  it('counts to-dos but not activity in the headline', () => {
    expect(headline([section('activity', 5)])).toBe('Everything is clear today.')
    expect(headline([section('due', 1)])).toBe('One thing could use your attention today.')
    expect(headline([section('due', 2), section('calendar', 1), section('missing' as BriefingSection['key'], 4, 'missing')])).toBe('3 things could use your attention today.')
  })
})
