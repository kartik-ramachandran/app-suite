/** Display names for the API's keys. */

export const FLAG_LABELS: Record<string, { label: string; tone: 'warn' | 'danger' | 'info' }> = {
  'price-up': { label: 'Price went up', tone: 'danger' },
  review: { label: 'Not reviewed in 90 days', tone: 'info' },
  missing: { label: 'Charge missing — cancelled?', tone: 'warn' },
  duplicate: { label: 'Similar service', tone: 'warn' },
}

export const CATEGORY_LABELS: Record<string, string> = {
  video: 'Video streaming', music: 'Music & audio', 'cloud-storage': 'Cloud storage', software: 'Software & apps',
  news: 'News & reading', gaming: 'Gaming', fitness: 'Fitness & wellbeing', phone: 'Phone', internet: 'Internet',
  utilities: 'Utilities', insurance: 'Insurance', food: 'Food & meal kits', shopping: 'Shopping & memberships',
  transport: 'Transport', other: 'Other',
}

export const CADENCE_LABELS: Record<string, string> = {
  weekly: 'Weekly', fortnightly: 'Fortnightly', monthly: 'Monthly', quarterly: 'Quarterly', yearly: 'Yearly',
}

export const CURRENCIES = ['NZD', 'AUD', 'USD', 'GBP', 'EUR', 'CAD', 'SGD', 'INR', 'JPY', 'HKD', 'ZAR', 'CHF', 'SEK']
