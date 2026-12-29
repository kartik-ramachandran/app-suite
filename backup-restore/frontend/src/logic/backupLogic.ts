/** Pure helpers for the Backup page (kept apart so they can be unit-tested). */

export interface PassphraseStrength {
  /** 0 (unusable) to 4 (strong). */
  score: 0 | 1 | 2 | 3 | 4
  label: string
  hint: string
}

/**
 * A rough strength estimate. Length matters most; character variety and
 * several words help. It guides, it doesn't enforce: the server's only rule is
 * the minimum length.
 */
export function passphraseStrength(passphrase: string, minLength: number): PassphraseStrength {
  const length = passphrase.length
  if (length === 0) return { score: 0, label: 'Empty', hint: `Use at least ${minLength} characters. Several unrelated words work well.` }
  if (length < minLength) return { score: 0, label: 'Too short', hint: `${minLength - length} more character${minLength - length === 1 ? '' : 's'} needed.` }

  const classes = [/[a-z]/, /[A-Z]/, /[0-9]/, /[^A-Za-z0-9\s]/].filter(r => r.test(passphrase)).length
  const words = passphrase.trim().split(/\s+/).filter(w => w.length >= 3).length
  const repeated = /(.)\1{3,}/.test(passphrase) || new Set(passphrase).size < 6

  let score = 1
  if (length >= 16) score++
  if (length >= 24 || words >= 4) score++
  if (classes >= 3 || words >= 3) score++
  if (repeated) score = Math.max(1, score - 2)
  const clamped = Math.min(4, score) as 1 | 2 | 3 | 4

  const labels = { 1: 'Weak', 2: 'Fair', 3: 'Good', 4: 'Strong' } as const
  const hints = {
    1: 'Make it longer, or use four or more unrelated words.',
    2: 'Better. A few more words or characters make it much harder to guess.',
    3: 'Good. Store it in a password manager: without it the backup cannot be opened.',
    4: 'Strong. Store it in a password manager: without it the backup cannot be opened.',
  } as const
  return { score: clamped, label: labels[clamped], hint: repeated ? 'Avoid repeated characters.' : hints[clamped] }
}

export const STALE_AFTER_DAYS = 7

/** Whole days since `iso`, or null when there has been no backup. */
export function daysSince(iso: string | null | undefined, now: Date = new Date()): number | null {
  if (!iso) return null
  const t = Date.parse(iso)
  if (Number.isNaN(t)) return null
  return Math.max(0, Math.floor((now.getTime() - t) / 86_400_000))
}

/** True when there is no backup or the last one is older than {@link STALE_AFTER_DAYS}. */
export function isBackupStale(iso: string | null | undefined, now: Date = new Date()): boolean {
  const days = daysSince(iso, now)
  return days === null || days > STALE_AFTER_DAYS
}

/** The word typed to confirm a restore. */
export const RESTORE_CONFIRM_WORD = 'REPLACE'

/** File name from a Content-Disposition header, or a fallback. */
export function fileNameFromDisposition(header: string | null, fallback: string): string {
  if (!header) return fallback
  const star = /filename\*=UTF-8''([^;]+)/i.exec(header)
  if (star) {
    try { return decodeURIComponent(star[1].trim()) } catch { /* fall through */ }
  }
  const plain = /filename="?([^";]+)"?/i.exec(header)
  return plain ? plain[1].trim() : fallback
}

/** Bytes for people: 0 B, 12.3 KB, 4.5 MB, 1.2 GB. */
export function formatBytes(bytes: number): string {
  if (!Number.isFinite(bytes) || bytes <= 0) return '0 B'
  const units = ['B', 'KB', 'MB', 'GB', 'TB']
  const i = Math.min(units.length - 1, Math.floor(Math.log(bytes) / Math.log(1024)))
  const v = bytes / 1024 ** i
  return `${i === 0 ? v : v.toFixed(v < 10 ? 1 : 0)} ${units[i]}`
}

/** "Kitchen Manager", "Kitchen Manager and Money Manager", "A, B and C". */
export function listNames(names: string[]): string {
  if (names.length <= 1) return names[0] ?? ''
  return `${names.slice(0, -1).join(', ')} and ${names[names.length - 1]}`
}

/** "Today", "Yesterday", "3 days ago", or "Never". */
export function ageLabel(iso: string | null | undefined, now: Date = new Date()): string {
  const d = daysSince(iso, now)
  if (d === null) return 'Never'
  return d === 0 ? 'Today' : d === 1 ? 'Yesterday' : `${d} days ago`
}
