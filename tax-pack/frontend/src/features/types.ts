export interface TaxCategory { name: string; deductible: boolean }
export interface Preset { key: string; label: string; month: number; day: number; country: string }
export interface MappingRow { source: string; sourceCategory: string; category: string }
export interface YearOption { startYear: number; label: string; start: string; end: string }

export interface TaxSettings {
  preset: string
  startMonth: number
  startDay: number
  presets: Preset[]
  categories: TaxCategory[]
  mapping: MappingRow[]
  currentStartYear: number
  years: YearOption[]
  disclaimer: string
  aiAvailable: boolean
}

export interface PackItem {
  source: 'receipt' | 'bill' | 'subscription' | 'manual'
  sourceId: number
  date: string
  merchant: string
  amount: number
  currency: string
  sourceCategory: string | null
  category: string
  deductible: boolean
  overridden: boolean
}

export interface CategoryTotal { category: string; deductible: boolean; count: number; total: number }
export interface CurrencyTotal { currency: string; count: number; total: number; deductibleTotal: number; byCategory: CategoryTotal[] }
export interface SourceCount { source: string; found: number; included: number }

export interface SourceStatus { source: string; app: string; appTitle: string; state: 'ok' | 'not-set-up' | 'not-shared'; note: string | null }

export interface TaxPack {
  year: YearOption
  sourceStatus: SourceStatus[]
  sources: SourceCount[]
  duplicatesSkipped: number
  items: PackItem[]
  totals: CurrencyTotal[]
  disclaimer: string
}

export const SOURCE_LABELS: Record<string, string> = { receipt: 'Receipts', bill: 'Bills', subscription: 'Subscription charges', manual: 'Entered here' }
export const SOURCE_APPS: Record<string, string> = { receipt: 'Money Manager', bill: 'Money Manager', subscription: 'Subscriptions', manual: 'Tax Pack' }

export interface ManualItem { id: number; date: string; merchant: string; amount: number; currency: string; category: string; notes: string | null }

/** An empty currency reads as unspecified. */
export function currencyLabel(c: string): string { return c === '' ? 'No currency' : c }

/** Format money; falls back for symbols like "$" that Intl rejects. */
export function amount(v: number, currency: string): string {
  if (/^[A-Z]{3}$/.test(currency)) {
    try { return new Intl.NumberFormat(undefined, { style: 'currency', currency }).format(v) } catch { /* fall through */ }
  }
  return `${currency} ${v.toFixed(2)}`.trim()
}

/** Months for the custom start date picker; day limits avoid 29 February. */
export function daysIn(month: number): number { return month === 2 ? 28 : new Date(2025, month, 0).getDate() }
