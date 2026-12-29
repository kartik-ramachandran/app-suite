export interface UsageSlice { key: string; label: string | null; calls: number; inputTokens: number; outputTokens: number; totalTokens: number; costUsd: number }
export interface UsageTotals { calls: number; inputTokens: number; outputTokens: number; totalTokens: number; costUsd: number; unpricedCalls: number }
export interface AppStatus { slug: string; title: string; state: 'ok' | 'no-usage-table' | 'not-set-up' | 'unreadable'; note: string | null; calls: number }

export interface UsageReport {
  from: string
  to: string
  sharesOtherApps: boolean
  note: string
  pricesReviewed: string
  apps: AppStatus[]
  totals: UsageTotals
  byDay: UsageSlice[]
  byApp: UsageSlice[]
  byFeature: UsageSlice[]
  byProvider: UsageSlice[]
  byModel: UsageSlice[]
  unpricedModels: string[]
}

export interface OwnPrice { id: number; model: string; inputPerMillion: number; outputPerMillion: number; notes: string | null }
export interface BuiltInPrice { model: string; provider: string | null; inputPerMillion: number; outputPerMillion: number }
export interface PriceList { reviewed: string; note: string; own: OwnPrice[]; builtIn: BuiltInPrice[] }

/** 1234 → "1.2k", 2_500_000 → "2.5M". */
export function compactNumber(n: number): string {
  if (n < 1000) return String(n)
  if (n < 1_000_000) return `${(n / 1000).toFixed(n < 10_000 ? 1 : 0)}k`
  return `${(n / 1_000_000).toFixed(n < 10_000_000 ? 1 : 0)}M`
}

/** Estimates are small: four places below a cent. */
export function usd(n: number): string {
  if (n === 0) return '$0.00'
  if (n < 0.01) return `$${n.toFixed(4)}`
  return `$${n.toFixed(2)}`
}
