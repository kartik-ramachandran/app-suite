/**
 * A translucent version of any CSS colour — hex or `var(--token, #fallback)` —
 * so theme tokens can be tinted without string-appending hex alpha digits.
 * `tint('var(--color-accent, #126f78)', 10)` → 10% of the accent over transparent.
 */
export function tint(color: string, percent: number): string {
  return `color-mix(in srgb, ${color} ${percent}%, transparent)`
}

/**
 * The current value of a CSS custom property on <html>, for consumers that
 * cannot take `var()` (canvas, Mermaid, d3 scales). Falls back when unset.
 */
export function cssVar(name: string, fallback: string): string {
  if (typeof document === 'undefined') return fallback
  const v = getComputedStyle(document.documentElement).getPropertyValue(name).trim()
  return v || fallback
}

/** Theme-aware brand colours for inline styles (each with its Classic fallback). */
export const BRAND = {
  accent: 'var(--color-accent, #126f78)',
  accentStrong: 'var(--color-accent-strong, #126f78)',
  accent2: 'var(--color-accent-2, #0f565e)',
  orange: 'var(--ig-orange, #158a92)',
  yellow: 'var(--ig-yellow, #74cbcd)',
} as const
