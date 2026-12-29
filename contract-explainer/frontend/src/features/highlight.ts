/** The text split around [start, end) for highlighting; the whole text when the span is missing or out of range. */
export function splitAround(text: string, start: number | null | undefined, end: number | null | undefined): { before: string; mark: string; after: string } {
  if (start == null || end == null || start < 0 || end > text.length || end <= start) return { before: text, mark: '', after: '' }
  return { before: text.slice(0, start), mark: text.slice(start, end), after: text.slice(end) }
}

/** Days from today (viewer's time zone) to a yyyy-MM-dd date; negative when past. */
export function daysUntil(date: string, now: Date = new Date()): number {
  const [y, m, d] = date.split('-').map(Number)
  const target = Date.UTC(y, m - 1, d)
  const today = Date.UTC(now.getFullYear(), now.getMonth(), now.getDate())
  return Math.round((target - today) / 86_400_000)
}
