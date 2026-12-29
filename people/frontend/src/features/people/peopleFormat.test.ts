import { describe, expect, it } from 'vitest'
import { daysBetween, formatBirthday, importSummary, initials, localToday, matches, nudgeLabel, relativeDay, splitList } from './peopleFormat'
import type { Person } from './peopleApi'

describe('importSummary', () => {
  it('prefers the server note, otherwise counts', () => {
    expect(importSummary({ created: 0, linked: 0, skipped: 0, note: "Life Manager isn't set up yet." }, 'Life Manager')).toBe("Life Manager isn't set up yet.")
    expect(importSummary({ created: 2, linked: 1, skipped: 0, note: null }, 'vCards')).toBe('vCards: 2 added, 1 matched to someone already here, 0 skipped.')
  })
})

const person = (over: Partial<Person> = {}): Person => ({
  id: 1, name: 'Ana Lopez', emails: ['ana@example.com'], phones: [], company: 'Acme', role: null, notes: null, tags: ['work'],
  birthday: null, contactEveryDays: null, lastContactedAt: null, source: 'manual', createdAt: '', updatedAt: '',
  reconnectDue: false, reconnectDueDate: null, nextBirthday: null, daysToBirthday: null, turningAge: null, ...over,
})

describe('peopleFormat', () => {
  it('splits comma, semicolon and newline lists without blanks or repeats', () => {
    expect(splitList(' a@x.io, b@x.io;\nA@x.io ,, ')).toEqual(['a@x.io', 'b@x.io'])
  })

  it('counts whole days between calendar dates', () => {
    expect(daysBetween('2026-12-27', '2027-01-03')).toBe(7)
    expect(daysBetween('2026-03-01', '2026-02-28')).toBe(-1)
    expect(relativeDay(0)).toBe('today')
    expect(relativeDay(-12)).toBe('12 days ago')
  })

  it('formats birthdays with and without a year', () => {
    expect(formatBirthday('02-29')).toMatch(/^29 /)
    expect(formatBirthday('1990-02-14')).toMatch(/^14 .* 1990$/)
    expect(formatBirthday('odd')).toBe('odd')
  })

  it('puts a coming birthday ahead of a due catch-up', () => {
    expect(nudgeLabel(person({ daysToBirthday: 0, turningAge: 40, reconnectDue: true }))).toBe('Birthday today (turns 40)')
    expect(nudgeLabel(person({ reconnectDue: true, lastContactedAt: '2026-01-01' }))).toBe('Due a catch-up')
    expect(nudgeLabel(person({ daysToBirthday: 30 }))).toBeNull()
  })

  it('searches names, emails, companies and tags', () => {
    expect(matches(person(), 'acme')).toBe(true)
    expect(matches(person(), 'EXAMPLE.com')).toBe(true)
    expect(matches(person(), 'work')).toBe(true)
    expect(matches(person(), 'zzz')).toBe(false)
    expect(initials('Ana María López')).toBe('AL')
    expect(initials('  ')).toBe('?')
  })

  it('reads today in local time', () => {
    expect(localToday(new Date(2026, 0, 5, 23, 30))).toBe('2026-01-05')
  })
})
