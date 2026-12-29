import axios from 'axios'

/**
 * Local mode (no sign-in). When the backend runs with LocalMode:Enabled, it
 * answers /auth/mode with localMode=true and hands out a session for its single
 * owner account at /auth/local-session — so the app opens straight into it.
 * When local mode is off this does nothing and the normal sign-in page is used.
 *
 * Raw axios, not the api instance: these run before any session exists, and a
 * failure here must not trigger the api interceptor's redirect to /signin.
 *
 * The backend only hands out a session to a request carrying X-Local-Session: 1
 * (a cross-site form can't send it), from its own localhost origin.
 */
const baseUrl = import.meta.env.VITE_API_BASE_URL || '/api'

let localMode: boolean | null = null

export function isLocalMode(): boolean {
  return localMode === true
}

/** Ask the backend once at startup. A backend that is down counts as "not local". */
export async function detectLocalMode(): Promise<boolean> {
  if (localMode !== null) return localMode
  try {
    const { data } = await axios.get(`${baseUrl}/auth/mode`, { timeout: 5000 })
    localMode = data?.localMode === true
  } catch {
    localMode = false
  }
  return localMode
}

/** Store a fresh owner session. Returns false if the backend refused. */
export async function startLocalSession(): Promise<boolean> {
  try {
    const { data } = await axios.post(`${baseUrl}/auth/local-session`, null, {
      timeout: 10000,
      headers: { 'X-Local-Session': '1' },
    })
    if (!data?.token) return false
    localStorage.setItem('authToken', data.token)
    localStorage.setItem('user', JSON.stringify(data.user))
    return true
  } catch {
    return false
  }
}

/** Seconds-since-epoch expiry of a JWT, or null if it can't be read. */
function tokenExpiry(token: string): number | null {
  try {
    const part = token.split('.')[1]
    if (!part) return null
    const json = JSON.parse(atob(part.replace(/-/g, '+').replace(/_/g, '/')))
    return typeof json?.exp === 'number' ? json.exp : null
  } catch {
    return null
  }
}

/**
 * Is the stored token still accepted by this backend? The signing key can change
 * between runs (no Jwt__Key set → a random key per start), which leaves an old
 * token in localStorage that every call would 401 with. A cheap authenticated
 * probe tells us; anything but a 401/403 counts as "fine" so a slow or missing
 * endpoint never throws the user out.
 */
async function storedTokenWorks(token: string): Promise<boolean> {
  const exp = tokenExpiry(token)
  if (exp !== null && exp * 1000 < Date.now() + 60_000) return false
  try {
    await axios.get(`${baseUrl}/auth/me`, {
      timeout: 5000,
      headers: { Authorization: `Bearer ${token}` },
    })
    return true
  } catch (e: unknown) {
    const status = (e as { response?: { status?: number } })?.response?.status
    return status !== 401 && status !== 403
  }
}

/**
 * Startup: in local mode, make sure a WORKING owner session is stored before the
 * first render — a missing, expired or no-longer-valid token is replaced.
 */
export async function bootstrapLocalMode(): Promise<void> {
  if (!(await detectLocalMode())) return
  const token = localStorage.getItem('authToken')
  if (!token || !(await storedTokenWorks(token))) await startLocalSession()
  installFetchRenewal()
}

/**
 * Pages that call fetch() directly (not the api instance) would otherwise 401
 * forever once the stored token goes stale. In local mode, the first 401 from
 * our own API renews the owner session once and retries the call with it.
 */
let fetchPatched = false
function installFetchRenewal() {
  if (fetchPatched || typeof window === 'undefined' || !window.fetch) return
  fetchPatched = true
  const original = window.fetch.bind(window)
  let renewing: Promise<boolean> | null = null
  window.fetch = async (input: RequestInfo | URL, init?: RequestInit) => {
    const res = await original(input, init)
    if (res.status !== 401) return res
    const url = typeof input === 'string' ? input : input instanceof URL ? input.href : input.url
    const path = new URL(url, window.location.href)
    const apiRoot = new URL(baseUrl, window.location.href)
    if (path.origin !== apiRoot.origin || !path.pathname.startsWith(apiRoot.pathname)) return res
    if (path.pathname.endsWith('/auth/local-session')) return res
    renewing ??= startLocalSession().finally(() => { renewing = null })
    if (!(await renewing)) return res
    const token = localStorage.getItem('authToken')
    const headers = new Headers(init?.headers ?? (input instanceof Request ? input.headers : undefined))
    if (!headers.has('Authorization')) return res   // the call wasn't authenticated; nothing to retry with
    headers.set('Authorization', `Bearer ${token}`)
    return original(input instanceof Request ? new Request(input, { headers }) : input, { ...init, headers })
  }
}
