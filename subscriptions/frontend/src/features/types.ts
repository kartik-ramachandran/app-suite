export interface Charge { date: string; amount: number }

export interface Subscription {
  id: number
  name: string
  category: string
  cadence: string
  amount: number
  currency: string
  status: 'active' | 'paused' | 'cancelled'
  monthlyCost: number
  yearlyCost: number
  firstSeen: string | null
  lastSeen: string | null
  nextExpected: string | null
  amountVaries: boolean
  reviewedAt: string | null
  remindAfter: string | null
  reviewDecision: string | null
  notes: string | null
  flags: string[]
  chargeCount: number
  charges: Charge[] | null
}

export interface CategoryTotal { category: string; count: number; monthly: number; yearly: number }
export interface CurrencyTotal { currency: string; count: number; monthly: number; yearly: number; byCategory: CategoryTotal[] }

export interface SubscriptionList {
  items: Subscription[]
  totals: CurrencyTotal[]
  categories: string[]
  cadences: string[]
  aiAvailable: boolean
}

export interface ColumnMapping {
  headerRow: number
  date: number | null
  description: number | null
  amount: number | null
  debit: number | null
  credit: number | null
  currency: number | null
  type: number | null
  dateOrder: 'dmy' | 'mdy' | null
  spendingSign: 'negative' | 'positive' | null
  defaultCurrency: string | null
}

export interface Candidate {
  merchantKey: string
  name: string
  category: string
  currency: string
  cadence: string
  amount: number
  amountVaries: boolean
  nextExpected: string
  monthlyCost: number
  charges: Charge[]
  existingId: number | null
}

export interface StatementResult {
  headers: string[]
  preview: string[][]
  mapping: ColumnMapping
  needsMapping: boolean
  issues: string[]
  transactionCount: number
  skippedRows: number
  from: string | null
  to: string | null
  candidates: Candidate[]
}
