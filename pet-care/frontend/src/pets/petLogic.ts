import type { IntervalUnit, MedSchedule, Treatment } from './types'

/** Local wall-clock time as yyyy-MM-ddTHH:mm. */
export function localStamp(d: Date = new Date()): string {
  const p = (n: number) => String(n).padStart(2, '0')
  return `${d.getFullYear()}-${p(d.getMonth() + 1)}-${p(d.getDate())}T${p(d.getHours())}:${p(d.getMinutes())}`
}

// Wall-clock stamps are handled as if they were UTC, so arithmetic never
// crosses a daylight-saving jump.
const toMs = (stamp: string) => Date.UTC(+stamp.slice(0, 4), +stamp.slice(5, 7) - 1, +stamp.slice(8, 10), +(stamp.slice(11, 13) || 0), +(stamp.slice(14, 16) || 0))
const fromMs = (ms: number) => new Date(ms).toISOString().slice(0, 16)
const DAY = 86_400_000
const HOUR = 3_600_000

export interface DoseSchedule { schedule: MedSchedule; everyDays: number | null; times: string | null; startDate: string | null; endDate: string | null }

/** The times of day a medication is given. */
export function doseTimes(m: Pick<DoseSchedule, 'schedule' | 'times'>): string[] {
  const given = (m.times ?? '').split(',').map(t => t.trim()).filter(t => /^\d{2}:\d{2}$/.test(t)).sort()
  if (m.schedule === 'twice-daily') return given.length >= 2 ? given.slice(0, 2) : ['08:00', '20:00']
  if (m.schedule === 'custom') return given.length > 0 ? given : ['08:00']
  return given.length > 0 ? [given[0]] : ['08:00']
}

/**
 * The next dose after the last one given, or null when the course has ended.
 * A dose counts for a slot it was given up to two hours early (or half the gap
 * between slots, if that's shorter), so giving the 8:00 dose at 7:45 moves on
 * to the next slot. `overdue` is true when the slot is already in the past.
 */
export function nextDose(m: DoseSchedule, lastGivenAt: string | null, now: string): { at: string; overdue: boolean } | null {
  const start = m.startDate && /^\d{4}-\d{2}-\d{2}$/.test(m.startDate) ? m.startDate : now.slice(0, 10)
  const times = doseTimes(m)
  const every = m.schedule === 'every-n-days' ? Math.max(1, m.everyDays ?? 1) : 1
  const minGap = times.length > 1
    ? Math.min(...times.map((t, i) => (i === 0 ? toMs(`2000-01-02T${t}`) - toMs(`2000-01-01T${times[times.length - 1]}`) : toMs(`2000-01-01T${t}`) - toMs(`2000-01-01T${times[i - 1]}`))))
    : every * DAY
  const early = Math.min(2 * HOUR, minGap / 2)
  const covered = lastGivenAt ? toMs(lastGivenAt) + early : -Infinity
  const endMs = m.endDate ? toMs(`${m.endDate}T23:59`) : Infinity
  const startMs = toMs(`${start}T00:00`)

  for (let day = 0; day < 3660; day += every) {
    const dayStamp = fromMs(startMs + day * DAY).slice(0, 10)
    for (const t of times) {
      const slot = toMs(`${dayStamp}T${t}`)
      if (slot > endMs) return null
      if (slot > covered) return { at: fromMs(slot), overdue: fromMs(slot) < now }
    }
  }
  return null
}

/** "Twice daily at 08:00 and 20:00". */
export function scheduleLabel(m: Pick<DoseSchedule, 'schedule' | 'times' | 'everyDays'>): string {
  const times = doseTimes(m)
  const at = times.length > 1 ? `${times.slice(0, -1).join(', ')} and ${times[times.length - 1]}` : times[0]
  switch (m.schedule) {
    case 'daily': return `Daily at ${at}`
    case 'twice-daily': return `Twice daily at ${at}`
    case 'every-n-days': return `Every ${m.everyDays ?? 1} day${(m.everyDays ?? 1) === 1 ? '' : 's'} at ${at}`
    default: return `At ${at}`
  }
}

/** Next due from the date given and an interval; month ends clamp (31 Jan + 1 month = 28/29 Feb). */
export function treatmentNextDue(dateGiven: string, value: number | null, unit: IntervalUnit): string | null {
  if (!/^\d{4}-\d{2}-\d{2}$/.test(dateGiven) || !value || value < 1) return null
  const y = +dateGiven.slice(0, 4), mo = +dateGiven.slice(5, 7) - 1, d = +dateGiven.slice(8, 10)
  if (unit === 'days' || unit === 'weeks') return new Date(Date.UTC(y, mo, d + value * (unit === 'weeks' ? 7 : 1))).toISOString().slice(0, 10)
  const months = unit === 'years' ? value * 12 : value
  const targetMonth = mo + months
  const lastDay = new Date(Date.UTC(y, targetMonth + 1, 0)).getUTCDate()
  return new Date(Date.UTC(y, targetMonth, Math.min(d, lastDay))).toISOString().slice(0, 10)
}

/** The latest record of each treatment (by name), newest first: older doses are history. */
export function latestTreatments(list: Treatment[]): Treatment[] {
  const seen = new Map<string, Treatment>()
  for (const t of [...list].sort((a, b) => (b.dateGiven ?? '').localeCompare(a.dateGiven ?? '') || b.id - a.id)) {
    const key = (t.name ?? '').trim().toLowerCase()
    if (!seen.has(key)) seen.set(key, t)
  }
  return [...seen.values()]
}
