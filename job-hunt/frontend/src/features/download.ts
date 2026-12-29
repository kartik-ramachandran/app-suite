import axios from 'axios'
import api from '../services/api'

/** Download an authenticated API file. Throws with the server's message on failure. */
export async function downloadFile(path: string, fallbackName: string): Promise<void> {
  let res
  try {
    res = await api.get<Blob>(path, { responseType: 'blob', timeout: 120000 })
  } catch (e) {
    // The error body is a Blob too: read the server's message out of it.
    if (axios.isAxiosError(e) && e.response?.data instanceof Blob) {
      let message = 'The download failed.'
      try {
        const body: unknown = JSON.parse(await e.response.data.text())
        if (body && typeof body === 'object' && 'message' in body && typeof body.message === 'string') message = body.message
      } catch { /* not JSON */ }
      throw new Error(message)
    }
    throw e
  }
  const disposition = String(res.headers['content-disposition'] ?? '')
  const name = /filename\*?=(?:UTF-8'')?"?([^";]+)"?/i.exec(disposition)?.[1] ?? fallbackName
  const url = URL.createObjectURL(res.data)
  const a = document.createElement('a')
  a.href = url
  a.download = decodeURIComponent(name)
  document.body.appendChild(a)
  a.click()
  a.remove()
  setTimeout(() => URL.revokeObjectURL(url), 1000)
}

/** Split text into plain and marked parts for each occurrence of any term (case-insensitive). */
export function markTerms(text: string, terms: string[]): { text: string; marked: boolean }[] {
  const wanted = [...new Set(terms.map(t => t.trim()).filter(t => t.length > 0))].sort((a, b) => b.length - a.length)
  if (wanted.length === 0) return [{ text, marked: false }]
  const escaped = wanted.map(t => t.replace(/[.*+?^${}()|[\]\\]/g, '\\$&'))
  const re = new RegExp(`(${escaped.join('|')})`, 'gi')
  const parts: { text: string; marked: boolean }[] = []
  let last = 0
  for (const m of text.matchAll(re)) {
    const start = m.index ?? 0
    if (start > last) parts.push({ text: text.slice(last, start), marked: false })
    parts.push({ text: m[0], marked: true })
    last = start + m[0].length
  }
  if (last < text.length) parts.push({ text: text.slice(last), marked: false })
  return parts
}
