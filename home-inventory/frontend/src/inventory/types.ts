export interface CurrencyTotal { currency: string; total: number }

export interface Room { id: number; name: string | null; notes: string | null; itemCount: number; totals: CurrencyTotal[]; imageUrl: string | null }

export interface Item {
  id: number
  roomId: number | null
  name: string | null
  category: string | null
  brand: string | null
  model: string | null
  serialNumber: string | null
  quantity: number
  purchaseDate: string | null
  purchasePrice: number | null
  purchaseCurrency: string | null
  estimatedValue: number | null
  estimatedCurrency: string | null
  valueIsEstimate: boolean
  notes: string | null
  value: { amount: number; currency: string; estimate: boolean } | null
  imageUrl: string | null
  receipt: { id: number; merchant: string | null; purchaseDate: string | null; total: number | null; currency: string | null } | null
  warranty: { id: number; product: string | null; brand: string | null; expiryDate: string | null; status: 'active' | 'expired' | null } | null
}

export interface Summary {
  itemCount: number
  totals: CurrencyTotal[]
  estimatedCount: number
  unvaluedCount: number
  unassigned: { count: number; totals: CurrencyTotal[] }
  moneyManager: MoneyManagerStatus
  /** False when there's no Chrome, Chromium or Edge to make the PDF; the printable report still works. */
  pdfAvailable: boolean
}

/** Whether Money Manager (the sibling app with receipts and warranties) could be read. */
export interface MoneyManagerStatus { available: boolean; note: string | null }

export interface LinkSuggestions { moneyManager: MoneyManagerStatus; receipts: LinkSuggestion[]; warranties: LinkSuggestion[] }

export interface SeenItem { name: string; category: string; brand: string | null; quantity: number; estimatedLow: number | null; estimatedHigh: number | null; currency: string }

export interface LinkSuggestion { id: number; label: string; date: string | null; score: number; reason: string }

export const CATEGORIES = ['furniture', 'electronics', 'appliances', 'kitchenware', 'clothing', 'jewellery', 'art', 'tools', 'sports', 'books-media', 'decor', 'other']

export const categoryLabel = (c: string | null) => (c ? (c === 'books-media' ? 'Books & media' : c[0].toUpperCase() + c.slice(1)) : '')
