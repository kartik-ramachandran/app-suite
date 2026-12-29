import axios from 'axios'

/** A message fit to show: the server's own message when it sent one, otherwise the fallback. */
export function errorMessage(error: unknown, fallback: string): string {
  if (axios.isAxiosError(error)) {
    if (!error.response) return `${fallback} The app's service isn't answering; is it running?`
    const data: unknown = error.response.data
    if (data && typeof data === 'object') {
      const d = data as { message?: unknown; error?: unknown }
      if (typeof d.message === 'string' && d.message.trim()) return d.message
      if (typeof d.error === 'string' && d.error.trim() && error.response.status < 500) return d.error
    }
    if (error.response.status === 429) return 'Too many requests just now. Wait a moment and try again.'
  }
  return fallback
}

/** The HTTP status of a failed request, if it got that far. */
export function errorStatus(error: unknown): number | undefined {
  return axios.isAxiosError(error) ? error.response?.status : undefined
}
