import api from './api'

// Whether this app has an AI provider, asked once per page load. Photo reading
// checks it first, so "AI isn't set up" is shown without sending the photo.
let status: Promise<{ available: boolean; message: string | null }> | null = null

function aiStatus() {
  status ??= api.get<{ available: boolean; message: string | null }>('/ai/status').then(r => r.data, () => ({ available: true, message: null }))
  return status
}

/** Send a photo to be read, or fail the way the API does (503 { error }) when no AI is set up. */
export async function postPhoto<T>(url: string, body: object): Promise<T> {
  const s = await aiStatus()
  if (!s.available) throw { response: { status: 503, data: { error: s.message ?? "AI isn't set up for this app." } } }
  const { data } = await api.post<T>(url, body)
  return data
}
