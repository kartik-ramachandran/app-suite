import PhosphorIcon from '../components/PhosphorIcon'
import { useState, useLayoutEffect, useEffect } from 'react'
import { Link } from 'react-router-dom'
import { useLayoutControls } from '../components/layoutContext'
import api from '../services/api'
import '../App.css'
import { tint } from '../utils/color'
import './History.css'

interface Execution {
  id: string; promptId?: string; promptName: string; model: string
  totalTokensUsed: number; rating?: number; createdAt: string; systemPrompt: string
}

export default function History() {
  const { setBreadcrumbs } = useLayoutControls()
  useLayoutEffect(() => {
    setBreadcrumbs([{ label: 'Dashboard', path: '/dashboard' }, { label: 'Run History' }])
    return () => setBreadcrumbs([])
  }, [setBreadcrumbs])

  const [executions, setExecutions] = useState<Execution[]>([])
  const [loading, setLoading] = useState(true)
  const [page, setPage] = useState(1)
  const [hasMore, setHasMore] = useState(false)
  const [search, setSearch] = useState('')
  const [selected, setSelected] = useState<Execution | null>(null)
  const [toast, setToast] = useState('')
  const PAGE_SIZE = 20

  useEffect(() => { fetchPage(1) }, [])

  const fetchPage = async (p: number) => {
    setLoading(true)
    try {
      const r = await api.get<{ executions: Execution[]; total: number }>('/executions', { params: { page: p, pageSize: PAGE_SIZE } })
      const rows = r.data.executions ?? []
      if (p === 1) setExecutions(rows)
      else setExecutions(prev => [...prev, ...rows])
      setHasMore(rows.length === PAGE_SIZE)
      setPage(p)
    } catch { setExecutions([]) }
    finally { setLoading(false) }
  }

  const handleDelete = async (id: string) => {
    try {
      await api.delete(`/executions/${id}`)
      setExecutions(prev => prev.filter(e => e.id !== id))
      setSelected(null)
      setToast('Deleted')
      setTimeout(() => setToast(''), 2000)
    } catch { setToast('Failed') }
  }

  const handleRate = async (id: string, rating: number) => {
    try {
      await api.post(`/executions/${id}/rate`, { rating })
      setExecutions(prev => prev.map(e => e.id === id ? { ...e, rating } : e))
    } catch { /* */ }
  }

  const filtered = executions.filter(e =>
    !search.trim() || e.promptName.toLowerCase().includes(search.toLowerCase())
  )

  const fmtDate = (s: string) => new Date(s).toLocaleString(undefined, {
    month: 'short', day: 'numeric', hour: '2-digit', minute: '2-digit'
  })

  const modelBadgeColor = (model: string) => {
    if (model.includes('gpt-5')) return '#10b981'
    if (model.includes('gpt-4')) return 'var(--color-accent-2, #0f565e)'
    if (model.includes('claude')) return '#f59e0b'
    return '#6b7280'
  }

  return (
    <div className="hist-block">
      <div className="hist-block-2">
        <h1 className="hist-heading">
          <PhosphorIcon className="bi bi-clock-history hist-icon" />
          Run History
        </h1>
        <p className="hist-text">Every prompt execution, chain run, and AI call in one place</p>
      </div>

      {toast && (
        <div className="card hist-card">{toast}</div>
      )}

      <div className="hist-row">
        <div className="hist-block-3">
          <PhosphorIcon className="bi bi-search hist-icon-2" />
          <input
            className="form-input hist-field"
            placeholder="Search by prompt name…"
            value={search}
            onChange={e => setSearch(e.target.value)}
          />
        </div>
        <button className="btn btn-secondary" onClick={() => fetchPage(1)}>
          <PhosphorIcon className="bi bi-arrow-clockwise" />
        </button>
      </div>

      <div className="hist-row-2">
        {/* List */}
        <div className="hist-block-4">
          {loading && page === 1 ? (
            <div className="card hist-card-2">
              <PhosphorIcon className="bi bi-hourglass-split hist-icon-3" /><p>Loading…</p>
            </div>
          ) : filtered.length === 0 ? (
            <div className="card hist-card-3">
              <PhosphorIcon className="bi bi-inbox hist-icon-4" />
              <p className="hist-text-2">No runs found</p>
              {/* An empty state should offer the next step, not just report absence. */}
              <Link to="/create-prompt" className="btn btn-primary hist-link">
                <PhosphorIcon className="bi bi-magic" /> Build your first prompt
              </Link>
            </div>
          ) : (
            <div className="hist-stack">
              {filtered.map(exec => (
                <div
                  key={exec.id}
                  className="card"
                  style={{
                    padding: '12px 16px', cursor: 'pointer',
                    border: selected?.id === exec.id ? '2px solid var(--primary)' : '1px solid var(--border)',
                    transition: 'border-color 0.15s'
                  }}
                  onClick={() => setSelected(exec)}
                >
                  <div className="hist-row-3">
                    <div className="hist-block-4">
                      <p className="hist-text-3">
                        {exec.promptName}
                      </p>
                      <div className="hist-row-4">
                        <span style={{ fontSize: 11, padding: '1px 6px', borderRadius: 8, background: tint(modelBadgeColor(exec.model), 13), color: modelBadgeColor(exec.model), fontWeight: 600 }}>
                          {exec.model}
                        </span>
                        <span className="hist-note">
                          {exec.totalTokensUsed} tokens
                        </span>
                        <span className="hist-note">
                          {fmtDate(exec.createdAt)}
                        </span>
                        {exec.rating != null && (
                          <span style={{ fontSize: 11, color: exec.rating === 1 ? '#22c55e' : '#ef4444' }}>
                            {exec.rating === 1 ? '👍' : '👎'}
                          </span>
                        )}
                      </div>
                    </div>
                  </div>
                </div>
              ))}
              {hasMore && (
                <button className="btn btn-secondary hist-button"
                  onClick={() => fetchPage(page + 1)} disabled={loading}>
                  {loading ? 'Loading…' : 'Load more'}
                </button>
              )}
            </div>
          )}
        </div>

        {/* Detail panel */}
        {selected && (
          <div className="card hist-card-4">
            <div className="hist-row-5">
              <h3 className="hist-heading-2">{selected.promptName}</h3>
              <button className="btn btn-secondary hist-button-2" onClick={() => setSelected(null)}>
                <PhosphorIcon className="bi bi-x" />
              </button>
            </div>
            <div className="hist-stack-2">
              <div>
                <span className="hist-note-2">Model</span>
                <p className="hist-text-4">{selected.model}</p>
              </div>
              <div>
                <span className="hist-note-2">Tokens Used</span>
                <p className="hist-text-4">{selected.totalTokensUsed.toLocaleString()}</p>
              </div>
              <div>
                <span className="hist-note-2">Run at</span>
                <p className="hist-text-5">{new Date(selected.createdAt).toLocaleString()}</p>
              </div>
              <div>
                <span className="hist-note-2">System Prompt (preview)</span>
                <pre className="hist-code">
                  {selected.systemPrompt?.slice(0, 300)}{(selected.systemPrompt?.length ?? 0) > 300 ? '…' : ''}
                </pre>
              </div>
              <div>
                <span className="hist-note-3">Rate this run:</span>
                <div className="hist-row-6">
                  <button className="btn btn-secondary" style={{ fontSize: 18, padding: '4px 12px', background: selected.rating === 1 ? '#22c55e22' : undefined }}
                    onClick={() => handleRate(selected.id, 1)}>👍</button>
                  <button className="btn btn-secondary" style={{ fontSize: 18, padding: '4px 12px', background: selected.rating === -1 ? '#ef444422' : undefined }}
                    onClick={() => handleRate(selected.id, -1)}>👎</button>
                </div>
              </div>
              <button className="btn btn-secondary" style={{ color: '#ef4444', marginTop: 4 }}
                onClick={() => handleDelete(selected.id)}>
                <PhosphorIcon className="bi bi-trash" style={{ marginRight: 6 }} />Delete run
              </button>
            </div>
          </div>
        )}
      </div>
    </div>
  )
}
