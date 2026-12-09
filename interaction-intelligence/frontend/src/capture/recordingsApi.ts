import api from '../services/api'

export interface Segment { start: number; end: number; speaker: number; text: string }
export interface Chapter { at: number; title: string }
export interface Moment { at: number; label: string }
export interface Insights {
  title?: string
  summary?: string
  chapters?: Chapter[]
  actionItems?: string[]
  keyMoments?: Moment[]
  tags?: string[]
}
export interface Comment { id: string; at: number; text: string; createdAt: string }

export interface Recording {
  id: string
  title: string
  notes: string | null
  kind: 'video' | 'screenshot'
  source: string
  contentType: string
  sizeBytes: number
  durationSeconds: number
  width: number
  height: number
  hasPoster: boolean
  trimStart: number | null
  trimEnd: number | null
  transcriptStatus: 'none' | 'working' | 'ready' | 'failed'
  transcriptError: string | null
  transcriptEngine: string | null
  segments: Segment[] | null
  insights: Insights
  comments: Comment[] | null
  commentCount: number
  views: number
  createdAt: string
  updatedAt: string
}

export interface Capabilities {
  mediaTools: boolean
  transcription: string | null
  transcriptionHelp: string | null
  mp4: boolean
  folder: string
}

const errorOf = (e: unknown, fallback: string) => {
  const err = e as { response?: { data?: { error?: string } }; message?: string }
  return err?.response?.data?.error || (err?.message && !/status code/i.test(err.message) ? err.message : fallback)
}

async function call<T>(p: Promise<{ data: T }>, fallback: string): Promise<T> {
  try { return (await p).data } catch (e) { throw new Error(errorOf(e, fallback)) }
}

/** &lt;video src&gt; and download links can't send headers, so they carry the token. */
export const mediaUrl = (id: string, part: 'media' | 'poster' | 'download' | 'export/mp4' | 'export/page') =>
  `/api/recordings/${id}/${part}?access_token=${encodeURIComponent(localStorage.getItem('authToken') || '')}`

export const recordingsApi = {
  capabilities: () => call<Capabilities>(api.get('/recordings/capabilities'), 'Could not reach Signal.'),
  list: () => call<Recording[]>(api.get('/recordings'), 'Could not load your recordings.'),
  get: (id: string) => call<Recording>(api.get(`/recordings/${id}`), 'Could not open this recording.'),
  upload: (blob: Blob, meta: { title?: string; notes?: string; source: string; durationSeconds?: number; width?: number; height?: number; fileName?: string },
    onProgress?: (fraction: number) => void) => {
    const form = new FormData()
    const ext = blob.type.includes('png') ? 'png' : blob.type.includes('jpeg') ? 'jpg' : blob.type.includes('mp4') ? 'mp4' : 'webm'
    form.append('file', blob, meta.fileName || `recording.${ext}`)
    if (meta.title) form.append('title', meta.title)
    if (meta.notes) form.append('notes', meta.notes)
    form.append('source', meta.source)
    form.append('durationSeconds', String(meta.durationSeconds || 0))
    form.append('width', String(meta.width || 0))
    form.append('height', String(meta.height || 0))
    return call<Recording>(api.post('/recordings', form, {
      headers: { 'Content-Type': 'multipart/form-data' },
      timeout: 0,
      onUploadProgress: e => { if (onProgress && e.total) onProgress(e.loaded / e.total) },
    }), 'The recording could not be saved.')
  },
  update: (id: string, body: { title?: string; notes?: string; trimStart?: number; trimEnd?: number; clearTrim?: boolean }) =>
    call<Recording>(api.patch(`/recordings/${id}`, body), 'Could not save that change.'),
  remove: (id: string) => call<void>(api.delete(`/recordings/${id}`), 'Could not delete it.'),
  transcribe: (id: string) => call<Recording>(api.post(`/recordings/${id}/transcribe`, null, { timeout: 0 }), 'The transcript could not be made.'),
  insights: (id: string) => call<Recording>(api.post(`/recordings/${id}/insights`, null, { timeout: 0 }), 'The summary could not be written.'),
  ask: (id: string, question: string) => call<{ answer: string }>(api.post(`/recordings/${id}/ask`, { question }, { timeout: 0 }), 'No answer came back.'),
  addComment: (id: string, at: number, text: string) => call<Recording>(api.post(`/recordings/${id}/comments`, { at, text }), 'Could not add the comment.'),
  deleteComment: (id: string, commentId: string) => call<Recording>(api.delete(`/recordings/${id}/comments/${commentId}`), 'Could not delete the comment.'),
  prepareMp4: (id: string) => call<{ ready: boolean; sizeBytes: number }>(api.post(`/recordings/${id}/export/mp4`, null, { timeout: 0 }), 'The MP4 could not be made.'),
  analyse: (id: string) => call<{ sessionId: string }>(api.post(`/recordings/${id}/analyse`), 'Could not open the analysis tools.'),
  view: (id: string) => api.post(`/recordings/${id}/view`).catch(() => undefined),
}

export const clock = (s: number) => {
  const t = Math.max(0, Math.floor(s || 0))
  const h = Math.floor(t / 3600), m = Math.floor((t % 3600) / 60), sec = t % 60
  return h ? `${h}:${String(m).padStart(2, '0')}:${String(sec).padStart(2, '0')}` : `${m}:${String(sec).padStart(2, '0')}`
}

export const fileSize = (b: number) =>
  b < 1024 * 1024 ? `${Math.max(1, Math.round(b / 1024))} KB` : b < 1024 ** 3 ? `${(b / 1024 / 1024).toFixed(1)} MB` : `${(b / 1024 ** 3).toFixed(2)} GB`

/** Trigger a browser download of a same-origin URL. */
export function download(url: string, name?: string) {
  const a = document.createElement('a')
  a.href = url
  if (name) a.download = name
  document.body.append(a)
  a.click()
  a.remove()
}
