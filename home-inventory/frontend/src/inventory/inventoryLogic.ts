import type { CurrencyTotal, SeenItem } from './types'

/** "NZD 1,200.00 + USD 80.00", or a dash. */
export function totalsText(totals: CurrencyTotal[]): string {
  if (totals.length === 0) return '—'
  return totals.map(t => `${t.currency ? `${t.currency} ` : ''}${t.total.toLocaleString(undefined, { minimumFractionDigits: 2, maximumFractionDigits: 2 })}`).join(' + ')
}

/** The middle of an AI value range, rounded to a sensible step, as the starting estimate. */
export function midpoint(item: Pick<SeenItem, 'estimatedLow' | 'estimatedHigh'>): number | null {
  const { estimatedLow: lo, estimatedHigh: hi } = item
  if (lo == null && hi == null) return null
  const mid = lo != null && hi != null ? (lo + hi) / 2 : (lo ?? hi)!
  const step = mid >= 1000 ? 50 : mid >= 100 ? 5 : 1
  return Math.round(mid / step) * step
}

/** The currency most used across the inventory, for new items. */
export function mainCurrency(totals: CurrencyTotal[], fallback = 'NZD'): string {
  return totals.find(t => t.currency)?.currency ?? fallback
}
