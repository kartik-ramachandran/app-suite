import { isLocalMode } from './localMode'

/**
 * fetch() against this app's API with the stored session. Authenticated calls
 * need no CSRF token (the frontend guard only checks anonymous ones). In local
 * mode a 401 renews the owner session once and retries (localMode.ts); otherwise
 * the session is cleared and the page goes back to sign-in.
 */
export const API_BASE: string = import.meta.env.VITE_API_BASE_URL || '/api'

export class ApiError extends Error {
  readonly status: number
  readonly body: Record<string, unknown> | null
  constructor(status: number, message: string, body: Record<string, unknown> | null) {
    super(message)
    this.status = status
    this.body = body
  }
}

export async function apiFetch(path: string, init: RequestInit = {}): Promise<Response> {
  const headers = new Headers(init.headers)
  const token = localStorage.getItem('authToken')
  if (token) headers.set('Authorization', `Bearer ${token}`)
  if (init.body && typeof init.body === 'string' && !headers.has('Content-Type')) headers.set('Content-Type', 'application/json')
  const res = await fetch(`${API_BASE}${path}`, { ...init, headers })
  if (res.status === 401 && !isLocalMode()) {
    localStorage.removeItem('authToken')
    localStorage.removeItem('user')
    window.dispatchEvent(new Event('session-ended'))
  }
  return res
}

async function readBody(res: Response): Promise<Record<string, unknown> | null> {
  const text = await res.text()
  if (!text) return null
  try {
    const parsed: unknown = JSON.parse(text)
    return parsed && typeof parsed === 'object' ? (parsed as Record<string, unknown>) : null
  } catch {
    return null
  }
}

/** Throws an ApiError carrying the server's own message (always written for people) when the call fails. */
export async function ensureOk(res: Response, fallback: string): Promise<Response> {
  if (res.ok) return res
  const body = await readBody(res)
  const message = typeof body?.error === 'string' ? body.error
    : typeof body?.message === 'string' ? body.message
    : res.status === 429 ? 'Too many requests just now. Wait a minute and try again.'
    : fallback
  throw new ApiError(res.status, message, body)
}

export async function apiJson<T>(path: string, init: RequestInit = {}, fallback = 'Something went wrong. Try again.'): Promise<T> {
  let res: Response
  try {
    res = await apiFetch(path, init)
  } catch {
    throw new ApiError(0, 'This app’s service isn’t answering. Is it running in Atrium?', null)
  }
  await ensureOk(res, fallback)
  if (res.status === 204) return null as T
  return (await res.json()) as T
}

export const jsonBody = (value: unknown): RequestInit['body'] => JSON.stringify(value)

export function errorMessage(e: unknown, fallback: string): string {
  if (e instanceof ApiError) return e.message
  if (e instanceof DOMException && e.name === 'AbortError') return 'Cancelled.'
  return fallback
}

export function isAbortError(e: unknown): boolean {
  return e instanceof DOMException && e.name === 'AbortError'
}

