/** Formatting and error helpers shared by the pages. */

/** Money in a currency; a symbol Intl doesn't know ("$") is shown as written. */
export function money(amount: number, currency: string): string {
  if (/^[A-Z]{3}$/.test(currency)) {
    try { return new Intl.NumberFormat(undefined, { style: 'currency', currency, maximumFractionDigits: 2 }).format(amount) } catch { /* fall through */ }
  }
  return `${currency} ${amount.toFixed(2)}`.trim()
}

interface ErrorShape { response?: { status?: number; data?: unknown } }

/** The server's own message for a failed call, or the fallback. 503 means AI isn't set up. */
export function apiError(e: unknown, fallback: string): string {
  const res = (e as ErrorShape)?.response
  const data = res?.data as { message?: string; error?: string } | undefined
  const message = typeof data === 'object' && data ? data.message || data.error : undefined
  if (res?.status === 503) return message || "AI isn't set up. Add an AI provider in Atrium's settings to use this."
  if (res?.status === 429) return 'Too many requests. Wait a minute and try again.'
  return message || fallback
}

/** The message inside a failed blob download (CSV/PDF), or the fallback. */
export async function blobError(e: unknown, fallback: string): Promise<string> {
  const data = (e as ErrorShape)?.response?.data
  if (data instanceof Blob) {
    try { return (JSON.parse(await data.text()) as { message?: string }).message || fallback } catch { return fallback }
  }
  return apiError(e, fallback)
}

export function shortDate(iso: string | null | undefined): string {
  if (!iso) return '—'
  const d = new Date(`${iso.slice(0, 10)}T00:00:00`)
  if (Number.isNaN(d.getTime())) return iso
  return d.toLocaleDateString(undefined, { day: 'numeric', month: 'short', year: 'numeric' })
}

export function daysFromToday(iso: string, today: Date = new Date()): number {
  const d = new Date(`${iso.slice(0, 10)}T00:00:00`)
  const t = new Date(today.getFullYear(), today.getMonth(), today.getDate())
  return Math.round((d.getTime() - t.getTime()) / 86_400_000)
}

export function isoDay(d: Date): string {
  const p = (n: number) => String(n).padStart(2, '0')
  return `${d.getFullYear()}-${p(d.getMonth() + 1)}-${p(d.getDate())}`
}

export function downloadBlob(blob: Blob, name: string): void {
  const url = URL.createObjectURL(blob)
  const a = document.createElement('a')
  a.href = url
  a.download = name
  document.body.appendChild(a)
  a.click()
  a.remove()
  setTimeout(() => URL.revokeObjectURL(url), 1000)
}
