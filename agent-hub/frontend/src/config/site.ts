// Where this install of the app lives. Self-hosted, so nothing is hardcoded:
// set VITE_SITE_URL at build time for canonical/og URLs that must be absolute
// even when prerendered, otherwise the page's own origin is used.

const fromEnv = (import.meta.env.VITE_SITE_URL as string | undefined)?.replace(/\/+$/, '')

/** Public origin of the app, e.g. https://prompts.example.com (no trailing slash). */
export const SITE_URL: string =
  fromEnv || (typeof window !== 'undefined' ? window.location.origin : '')

/** Display name used in titles and copy. */
export const SITE_NAME: string = (import.meta.env.VITE_SITE_NAME as string | undefined) || 'GenPrompt'

/** Absolute URL for an in-app path ('/pricing' → 'https://host/pricing'). */
export function siteUrl(path = '/'): string {
  if (/^https?:\/\//.test(path)) return path
  return `${SITE_URL}${path.startsWith('/') ? '' : '/'}${path}`
}

/** Who runs this install — shown where users are asked to get in touch. Empty hides it. */
export const SITE_CONTACT_EMAIL: string = (import.meta.env.VITE_CONTACT_EMAIL as string | undefined) || ''
