import type { BriefingSection } from './briefingApi'

/** "Good morning" before noon, "Good afternoon" until six, then "Good evening". */
export function greeting(hour: number): string {
  if (hour < 5) return 'Good evening'
  if (hour < 12) return 'Good morning'
  if (hour < 18) return 'Good afternoon'
  return 'Good evening'
}

/** "2026-12-27" → "Sunday 27 December", read as a calendar date (no time-zone shift). */
export function longDate(isoDay: string, locale?: string): string {
  const [y, m, d] = isoDay.split('-').map(Number)
  if (!y || !m || !d) return isoDay
  return new Date(Date.UTC(y, m - 1, d)).toLocaleDateString(locale, { weekday: 'long', day: 'numeric', month: 'long', timeZone: 'UTC' })
}

/** Today in the browser's own time zone, as yyyy-MM-dd. */
export function localToday(now = new Date()): string {
  return `${now.getFullYear()}-${String(now.getMonth() + 1).padStart(2, '0')}-${String(now.getDate()).padStart(2, '0')}`
}

/** Sections with something in them first (in their usual order), then the clear ones, the ones not set up, and the failed. */
export function splitSections(sections: BriefingSection[]): {
  busy: BriefingSection[]; clear: BriefingSection[]; missing: BriefingSection[]; unavailable: BriefingSection[]
} {
  return {
    busy: sections.filter(s => s.status === 'ok' && s.count > 0),
    clear: sections.filter(s => s.status === 'ok' && s.count === 0),
    missing: sections.filter(s => s.status === 'missing'),
    unavailable: sections.filter(s => s.status === 'unavailable'),
  }
}

/** The line under the greeting. Activity is news, not a to-do, so it isn't counted. */
export function headline(sections: BriefingSection[]): string {
  const todo = sections.filter(s => s.status === 'ok' && s.key !== 'activity').reduce((n, s) => n + s.count, 0)
  if (todo === 0) return 'Everything is clear today.'
  return todo === 1 ? 'One thing could use your attention today.' : `${todo} things could use your attention today.`
}
