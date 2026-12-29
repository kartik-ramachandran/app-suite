import axios from 'axios'

/** A readable message from anything thrown: the server's `message`/`error`, an Error, or a string. */
export function errorMessage(e: unknown, fallback = 'Something went wrong'): string {
  if (axios.isAxiosError(e)) {
    const data: unknown = e.response?.data
    if (data && typeof data === 'object') {
      const d = data as Record<string, unknown>
      for (const key of ['message', 'error', 'title']) {
        const v = d[key]
        if (typeof v === 'string' && v.trim() && v !== 'rate_limit_exceeded') return v
      }
    }
    if (!e.response) return 'The app’s service isn’t answering. Is it still running?'
    return fallback
  }
  if (e instanceof Error && e.message) return e.message
  if (typeof e === 'string' && e.trim()) return e
  return fallback
}

/** True when the server said the AI (or voice) step isn't set up. */
export function isUnavailable(e: unknown): boolean {
  if (!axios.isAxiosError(e) || e.response?.status !== 503) return false
  const data: unknown = e.response.data
  return !!data && typeof data === 'object' && ('aiUnavailable' in data || 'voiceUnavailable' in data)
}
