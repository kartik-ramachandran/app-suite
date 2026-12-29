// Small helpers shared by the Home & everyday modules (Home log, Inventory, Pets).

/** Today's local date as yyyy-MM-dd. */
export function todayIso(now: Date = new Date()): string {
  const y = now.getFullYear()
  const m = String(now.getMonth() + 1).padStart(2, '0')
  const d = String(now.getDate()).padStart(2, '0')
  return `${y}-${m}-${d}`
}

/** Whole days from today to a yyyy-MM-dd date (negative when past), or null. */
export function daysUntil(date: string | null | undefined, today: string = todayIso()): number | null {
  if (!date || !/^\d{4}-\d{2}-\d{2}/.test(date)) return null
  const a = Date.UTC(+today.slice(0, 4), +today.slice(5, 7) - 1, +today.slice(8, 10))
  const b = Date.UTC(+date.slice(0, 4), +date.slice(5, 7) - 1, +date.slice(8, 10))
  return Math.round((b - a) / 86_400_000)
}

export type Urgency = 'overdue' | 'soon' | 'ok'

/** Overdue when past, soon within 30 days. */
export function urgencyOf(days: number | null): Urgency {
  if (days == null) return 'ok'
  if (days < 0) return 'overdue'
  if (days <= 30) return 'soon'
  return 'ok'
}

/** "today", "in 3 days", "5 days overdue". */
export function whenLabel(days: number | null): string {
  if (days == null) return ''
  if (days < -1) return `${-days} days overdue`
  if (days === -1) return '1 day overdue'
  if (days === 0) return 'today'
  if (days === 1) return 'tomorrow'
  if (days <= 60) return `in ${days} days`
  const months = Math.round(days / 30.44)
  return `in ${months} month${months === 1 ? '' : 's'}`
}

/** An amount in its currency, e.g. "NZD 1,234.50"; no currency gives the bare number. */
export function formatMoney(amount: number | null | undefined, currency?: string | null): string {
  if (amount == null || !Number.isFinite(amount)) return ''
  const n = amount.toLocaleString(undefined, { minimumFractionDigits: 2, maximumFractionDigits: 2 })
  return currency ? `${currency} ${n}` : n
}

/** The message from an API error response, or the fallback. */
export function apiError(e: unknown, fallback: string): string {
  const r = (e as { response?: { status?: number; data?: { message?: string; error?: string } } })?.response
  if (r?.status === 503) return r.data?.error || r.data?.message || "AI isn't set up on this server, so photos can't be read. You can still fill the form in by hand."
  return r?.data?.message || r?.data?.error || fallback
}

/** A number from a form field, or null when blank or not a number. */
export function numOrNull(value: string): number | null {
  const t = value.trim()
  if (t === '') return null
  const n = Number(t)
  return Number.isFinite(n) ? n : null
}

/** An integer from a form field, or null. */
export function intOrNull(value: string): number | null {
  const n = numOrNull(value)
  return n == null ? null : Math.round(n)
}

/** Blank becomes null so the API stores nothing rather than "". */
export function textOrNull(value: string): string | null {
  const t = value.trim()
  return t === '' ? null : t
}
