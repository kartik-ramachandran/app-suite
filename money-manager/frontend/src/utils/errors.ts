import axios from 'axios'

/**
 * A readable message from anything thrown: an axios error (preferring the
 * server's `message`/`error`/`title` field), an Error, or a string.
 */
export function errorMessage(e: unknown, fallback = 'Something went wrong'): string {
  if (axios.isAxiosError(e)) {
    const data: unknown = e.response?.data
    if (typeof data === 'string' && data.trim()) return data
    if (data && typeof data === 'object') {
      const d = data as Record<string, unknown>
      for (const key of ['message', 'error', 'title', 'detail']) {
        const v = d[key]
        if (typeof v === 'string' && v.trim()) return v
      }
    }
    return e.message || fallback
  }
  if (e instanceof Error) return e.message || fallback
  if (typeof e === 'string' && e.trim()) return e
  return fallback
}

/**
 * The first non-empty string among the given fields of an axios error's
 * response body — only what the server said, never axios's generic text.
 * `responseField(e, 'message') ?? 'Could not save.'`
 */
export function responseField(e: unknown, ...keys: string[]): string | undefined {
  if (!axios.isAxiosError(e)) return undefined
  const data: unknown = e.response?.data
  if (!data || typeof data !== 'object') return undefined
  const d = data as Record<string, unknown>
  for (const key of keys) {
    const v = d[key]
    if (typeof v === 'string' && v.trim()) return v
  }
  return undefined
}

/** The response body of an axios error when the server sent plain text. */
export function responseText(e: unknown): string | undefined {
  if (!axios.isAxiosError(e)) return undefined
  const data: unknown = e.response?.data
  return typeof data === 'string' && data.trim() ? data : undefined
}

/** True for an aborted fetch / cancelled request (AbortController). */
export function isAbortError(e: unknown): boolean {
  return typeof e === 'object' && e !== null && (e as { name?: unknown }).name === 'AbortError'
}

/** HTTP status of an axios error, if there is one. */
export function errorStatus(e: unknown): number | undefined {
  return axios.isAxiosError(e) ? e.response?.status : undefined
}
