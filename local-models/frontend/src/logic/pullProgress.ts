/** Ollama's /api/pull progress lines, as relayed by /api/models/pull (server-sent events). */
export interface PullEvent {
  status?: string
  digest?: string
  total?: number
  completed?: number
  error?: string
}

export interface PullState {
  status: string
  /** 0–100 across every layer seen so far, or null before any sizes are known. */
  percent: number | null
  error: string | null
  done: boolean
  layers: Record<string, { total: number; completed: number }>
}

export const initialPull: PullState = { status: 'Starting…', percent: null, error: null, done: false, layers: {} }

/** Parse one SSE `data:` line. Returns null for other lines and for malformed JSON. */
export function parseSseData(line: string): PullEvent | null {
  if (!line.startsWith('data:')) return null
  const json = line.slice(5).trim()
  if (!json || json === '{}') return null
  try {
    const value: unknown = JSON.parse(json)
    return value && typeof value === 'object' ? (value as PullEvent) : null
  } catch {
    return null
  }
}

/** Fold one event into the state. */
export function applyPullEvent(state: PullState, ev: PullEvent): PullState {
  if (ev.error) return { ...state, error: ev.error, status: 'Failed' }
  const layers = { ...state.layers }
  if (ev.digest && typeof ev.total === 'number') {
    layers[ev.digest] = { total: ev.total, completed: typeof ev.completed === 'number' ? ev.completed : layers[ev.digest]?.completed ?? 0 }
  }
  const total = Object.values(layers).reduce((s, l) => s + l.total, 0)
  const completed = Object.values(layers).reduce((s, l) => s + Math.min(l.completed, l.total), 0)
  const success = ev.status === 'success'
  return {
    status: ev.status ? humanStatus(ev.status) : state.status,
    percent: success ? 100 : total > 0 ? Math.floor((completed / total) * 100) : state.percent,
    error: null,
    done: success || state.done,
    layers,
  }
}

function humanStatus(status: string): string {
  if (status === 'success') return 'Installed'
  if (status.startsWith('pulling ') && status !== 'pulling manifest') return 'Downloading'
  return status.charAt(0).toUpperCase() + status.slice(1)
}

/** Suggested models for the pull form. */
export const SUGGESTED_MODELS: { name: string; note: string; vision?: boolean }[] = [
  { name: 'llama3.2', note: 'Meta, 3B: quick general chat' },
  { name: 'qwen2.5:7b', note: 'Alibaba, 7B: strong writing and reasoning' },
  { name: 'mistral', note: 'Mistral 7B: fast all-rounder' },
  { name: 'llama3.2-vision', note: 'Meta, 11B: reads photos', vision: true },
  { name: 'llava', note: 'LLaVA 7B: reads photos, smaller', vision: true },
]

/** Bytes as GB with one decimal (models are big). */
export function formatGb(bytes: number): string {
  return `${(bytes / 1_000_000_000).toFixed(1)} GB`
}
