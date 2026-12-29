import axios, { type AxiosError, type InternalAxiosRequestConfig } from 'axios'
import { isLocalMode, startLocalSession } from './localMode'

/**
 * The app's API client: bearer token, CSRF token for anonymous calls, and a
 * session refresh near expiry. In local mode a stale session is renewed
 * instead of sending anyone to a sign-in page.
 */
type RetryConfig = InternalAxiosRequestConfig & { _retry?: boolean; _csrfRetried?: boolean }

const baseURL: string = import.meta.env.VITE_API_BASE_URL || '/api'

function goToSignIn() {
  if (isLocalMode()) {
    void startLocalSession().then(ok => { if (ok) window.location.reload() })
    return
  }
  window.location.href = '/signin'
}

const api = axios.create({ baseURL, headers: { 'Content-Type': 'application/json' } })

let csrfToken: string | null = null
let csrfFetch: Promise<string | null> | null = null

async function fetchCsrfToken(): Promise<string | null> {
  try {
    const { data } = await axios.get<{ token: string }>(`${baseURL}/auth/csrf-token`)
    csrfToken = data.token
    return csrfToken
  } catch {
    return null
  }
}

function ensureCsrfToken(): Promise<string | null> {
  if (csrfToken) return Promise.resolve(csrfToken)
  csrfFetch ??= fetchCsrfToken().finally(() => { csrfFetch = null })
  return csrfFetch
}

function tokenExpiry(token: string): number | null {
  try {
    const payload = JSON.parse(atob(token.split('.')[1].replace(/-/g, '+').replace(/_/g, '/'))) as { exp?: number }
    return payload.exp ? payload.exp * 1000 : null
  } catch {
    return null
  }
}

interface SessionResponse { token: string; user: unknown }

let refreshing = false
async function refreshSession(token: string): Promise<string | null> {
  const { data } = await axios.post<SessionResponse>(`${baseURL}/auth/refresh-token`, {}, { headers: { Authorization: `Bearer ${token}` } })
  if (!data?.token) return null
  localStorage.setItem('authToken', data.token)
  localStorage.setItem('user', JSON.stringify(data.user))
  return data.token
}

api.interceptors.request.use(async config => {
  // A file upload: let the browser set multipart/form-data with its boundary.
  if (config.data instanceof FormData) config.headers.delete('Content-Type')
  if (!config.url?.includes('/auth/')) {
    const token = await ensureCsrfToken()
    if (token) config.headers['X-CSRF-Token'] = token
  }
  const authToken = localStorage.getItem('authToken')
  if (authToken) {
    config.headers.Authorization = `Bearer ${authToken}`
    const exp = tokenExpiry(authToken)
    if (exp && exp - Date.now() < 7 * 86_400_000 && !refreshing) {
      refreshing = true
      try {
        const fresh = await refreshSession(authToken)
        if (fresh) config.headers.Authorization = `Bearer ${fresh}`
      } catch { /* keep the current token */ } finally { refreshing = false }
    }
  }
  return config
})

api.interceptors.response.use(
  response => response,
  async (error: AxiosError) => {
    const original = error.config as RetryConfig | undefined
    if (!original) return Promise.reject(error)

    if (error.response?.status === 401 && !original._retry && !original.url?.includes('/auth/')) {
      original._retry = true
      const authToken = localStorage.getItem('authToken')
      if (authToken) {
        try {
          const fresh = await refreshSession(authToken)
          if (fresh) {
            original.headers.Authorization = `Bearer ${fresh}`
            return api.request(original)
          }
        } catch { /* fall through to sign-in */ }
      }
      localStorage.removeItem('authToken')
      localStorage.removeItem('user')
      goToSignIn()
      return Promise.reject(error)
    }

    if (error.response?.status === 403 && !original._csrfRetried) {
      original._csrfRetried = true
      csrfToken = null
      const fresh = await fetchCsrfToken()
      if (fresh) {
        original.headers['X-CSRF-Token'] = fresh
        return api.request(original)
      }
    }
    return Promise.reject(error)
  },
)

void ensureCsrfToken()

export default api
