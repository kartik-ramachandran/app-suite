export interface Quote { text: string; verified: boolean; start: number | null; end: number | null }
export interface Term { category: string; title: string; explanation: string; quote: Quote | null }
export interface KeyDate { label: string; kind: string; date: string | null; computed: boolean; rule: string | null; quote: Quote | null }
export interface Obligation { party: string; items: { text: string; quote: Quote | null }[] }
export interface Question { text: string; reason: string; quote: Quote | null }

export interface Analysis {
  summary: string
  contractType: string
  parties: { name: string; role: string }[]
  keyTerms: Term[]
  keyDates: KeyDate[]
  obligations: Obligation[]
  questions: Question[]
  chunks: number
  truncated: boolean
  unverifiedQuotes: number
}

export interface StoredDate { id: number | null; label: string; kind: string; date: string; confirmed: boolean; computed: boolean; manual?: boolean; rule: string | null }

export interface ContractResult {
  id: number | null
  kept: boolean
  title: string
  fileName: string
  contractType: string | null
  textFromImages: boolean
  pagesSkipped: number
  text: string
  analysis: Analysis | null
  analysisError: string | null
  dates: StoredDate[]
  createdAt: string
  disclaimer: string
}

export interface ContractSummary { id: number; title: string; fileName: string; contractType: string | null; textFromImages: number; analysed: number; createdAt: string }

export const TERM_LABELS: Record<string, string> = {
  price: 'Price and how it changes', term: 'Length of the contract', renewal: 'Renewal', autoRenewal: 'Automatic renewal',
  notice: 'Notice periods', termination: 'Ending the contract', deposit: 'Deposits', penalty: 'Penalties and fees',
  liability: 'Liability', other: 'Other terms',
}
