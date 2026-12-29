import type { ImportResult, Person } from './peopleApi'

/** "a, b;c\nd" → ["a", "b", "c", "d"], trimmed and without blanks or repeats. */
export function splitList(text: string): string[] {
  const seen = new Set<string>()
  const out: string[] = []
  for (const raw of text.split(/[,;\n]/)) {
    const v = raw.trim()
    if (!v || seen.has(v.toLowerCase())) continue
    seen.add(v.toLowerCase())
    out.push(v)
  }
  return out
}

/** Whole days from `today` (yyyy-MM-dd) to `date`; negative when it has passed. */
export function daysBetween(today: string, date: string): number {
  const a = Date.UTC(+today.slice(0, 4), +today.slice(5, 7) - 1, +today.slice(8, 10))
  const b = Date.UTC(+date.slice(0, 4), +date.slice(5, 7) - 1, +date.slice(8, 10))
  return Math.round((b - a) / 86_400_000)
}

/** "in 3 days", "tomorrow", "today", "yesterday", "12 days ago". */
export function relativeDay(days: number): string {
  if (days === 0) return 'today'
  if (days === 1) return 'tomorrow'
  if (days === -1) return 'yesterday'
  return days > 1 ? `in ${days} days` : `${-days} days ago`
}

/** A stored birthday ("1990-02-14" or "02-14") as "14 Feb" (with the year when known). */
export function formatBirthday(birthday: string): string {
  const m = /^(?:(\d{4})-)?(\d{2})-(\d{2})$/.exec(birthday)
  if (!m) return birthday
  const month = new Date(Date.UTC(2024, +m[2] - 1, 1)).toLocaleString(undefined, { month: 'short', timeZone: 'UTC' })
  return m[1] ? `${+m[3]} ${month} ${m[1]}` : `${+m[3]} ${month}`
}

/** The short nudge line under a person's name in the list, or null. */
export function nudgeLabel(p: Person): string | null {
  if (p.daysToBirthday !== null && p.daysToBirthday <= 14) {
    const when = p.daysToBirthday === 0 ? 'today' : p.daysToBirthday === 1 ? 'tomorrow' : `in ${p.daysToBirthday} days`
    return `Birthday ${when}${p.turningAge ? ` (turns ${p.turningAge})` : ''}`
  }
  if (p.reconnectDue) return p.lastContactedAt ? 'Due a catch-up' : 'No contact logged yet'
  return null
}

/** Initials for the avatar circle: "Ana María López" → "AL". */
export function initials(name: string): string {
  const parts = name.trim().split(/\s+/).filter(Boolean)
  if (parts.length === 0) return '?'
  const first = parts[0][0] ?? ''
  const last = parts.length > 1 ? parts[parts.length - 1][0] ?? '' : ''
  return (first + last).toUpperCase()
}

/** Matches the server's list search, for instant filtering as you type. */
export function matches(p: Person, term: string): boolean {
  const t = term.trim().toLowerCase()
  if (!t) return true
  return [p.name, p.company, p.role, p.notes, ...p.emails, ...p.phones, ...p.tags]
    .some(v => v?.toLowerCase().includes(t))
}

/** Today in the browser's own time zone, as yyyy-MM-dd. */
export function localToday(now = new Date()): string {
  const y = now.getFullYear()
  const m = String(now.getMonth() + 1).padStart(2, '0')
  const d = String(now.getDate()).padStart(2, '0')
  return `${y}-${m}-${d}`
}

/** The line shown after an import: the server's note when there was nothing to bring in, otherwise the counts. */
export function importSummary(r: ImportResult, what: string): string {
  return r.note ?? `${what}: ${r.created} added, ${r.linked} matched to someone already here, ${r.skipped} skipped.`
}
