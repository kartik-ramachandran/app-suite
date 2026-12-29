import PhosphorIcon from '../components/PhosphorIcon'
import { useState, useEffect, useLayoutEffect, useMemo } from 'react'
import { useTranslation } from 'react-i18next'
import api from '../services/api'
import ConfirmDialog from '../components/ConfirmDialog'
import { useLayoutControls } from '../components/layoutContext'
import { AgentStage, useFieldView, bubble } from '../gamefield'
import type { FieldModel } from '../gamefield'
import { usePageMeta } from '../utils/usePageMeta'
import { groupByProvider, useAvailableModels } from '../data/models'
import '../App.css'
import { tint } from '../utils/color'
import './Evaluations.css'

interface Evaluation {
  id: string
  name: string
  promptA: string
  promptB: string
  testInput?: string
  resultA?: string
  resultB?: string
  model: string
  tokensA: number
  tokensB: number
  latencyAMs: number
  latencyBMs: number
  winner?: string
  notes?: string
  status: string
  createdAt: string
}


export default function Evaluations() {
  const { t } = useTranslation()
  usePageMeta('Prompt Evaluations – A/B Testing | GenPrompt', 'Compare two prompts side-by-side and vote on which performs better.')

  const { setBreadcrumbs, setHeaderActions } = useLayoutControls()
  const { stageProps } = useFieldView('evaluations')
  useLayoutEffect(() => {
    setBreadcrumbs([{ label: 'Dashboard', path: '/dashboard' }, { label: 'Evaluations' }])
    setHeaderActions(
      <button className="btn btn-primary btn-sm" onClick={() => setShowNew(true)}>
        <PhosphorIcon className="bi bi-plus-lg"></PhosphorIcon> {t('evaluations.createNew')}
      </button>
    )
    return () => { setBreadcrumbs([]); setHeaderActions(null) }
  }, [setBreadcrumbs, setHeaderActions, t])

  const [evals, setEvals] = useState<Evaluation[]>([])
  const [loading, setLoading] = useState(true)
  const [showNew, setShowNew] = useState(false)
  const [selected, setSelected] = useState<Evaluation | null>(null)

  // New eval form
  const [name, setName] = useState('')
  const [promptA, setPromptA] = useState('')
  const [promptB, setPromptB] = useState('')
  const [testInput, setTestInput] = useState('')
  const availableModels = useAvailableModels()
  // Empty until the user picks one: the server then uses its preferred provider.
  const [pickedModel, setModel] = useState('')
  const model = pickedModel || availableModels[0]?.model || ''
  const [creating, setCreating] = useState(false)
  const [error, setError] = useState<string | null>(null)
  const [deleteTarget, setDeleteTarget] = useState<Evaluation | null>(null)

  // Vote
  const [voting, setVoting] = useState(false)
  const [voteNote, setVoteNote] = useState('')

  useEffect(() => {
    loadEvals()
  }, [])

  const loadEvals = async () => {
    try {
      setLoading(true)
      const res = await api.get('/evaluations')
      setEvals(res.data.evaluations)
    } catch { setError('Failed to load evaluations') }
    finally { setLoading(false) }
  }

  const handleCreate = async () => {
    if (!name.trim() || !promptA.trim() || !promptB.trim()) {
      setError('Name, Prompt A, and Prompt B are required')
      return
    }
    try {
      setCreating(true)
      setError(null)
      const res = await api.post('/evaluations', { name, promptA, promptB, testInput: testInput || undefined, model })
      setEvals(prev => [res.data, ...prev])
      setSelected(res.data)
      setShowNew(false)
      setName(''); setPromptA(''); setPromptB(''); setTestInput('')
    } catch { setError('Failed to create evaluation') }
    finally { setCreating(false) }
  }

  const handleVote = async (winner: string) => {
    if (!selected) return
    try {
      setVoting(true)
      const res = await api.post(`/evaluations/${selected.id}/vote`, { winner, notes: voteNote || undefined })
      setSelected(res.data)
      setEvals(prev => prev.map(e => e.id === res.data.id ? res.data : e))
      setVoteNote('')
    } catch { setError('Failed to submit vote') }
    finally { setVoting(false) }
  }

  const handleDelete = async () => {
    if (!deleteTarget) return
    await api.delete(`/evaluations/${deleteTarget.id}`)
    setEvals(prev => prev.filter(e => e.id !== deleteTarget.id))
    if (selected?.id === deleteTarget.id) setSelected(null)
    setDeleteTarget(null)
  }

  const handleRerun = async (e: React.MouseEvent, ev: Evaluation) => {
    e.stopPropagation()
    try {
      const res = await api.post('/evaluations', { name: ev.name, promptA: ev.promptA, promptB: ev.promptB, testInput: ev.testInput, model: ev.model })
      setEvals(prev => [res.data, ...prev])
      setSelected(res.data)
    } catch { setError('Failed to re-run evaluation') }
  }

  const formatTriggered = (dateStr: string) => {
    const d = new Date(dateStr)
    return d.toLocaleString(undefined, { month: 'short', day: 'numeric', hour: '2-digit', minute: '2-digit' })
  }

  const winnerBadge = (winner?: string) => {
    if (!winner) return null
    const colors: Record<string, string> = { A: 'var(--color-accent, #126f78)', B: 'var(--color-accent-2, #0f565e)', Tie: '#f59e0b' }
    return <span style={{ background: tint(colors[winner], 13), color: colors[winner], border: `1px solid ${tint(colors[winner], 27)}`, borderRadius: '12px', padding: '0.15rem 0.6rem', fontSize: '0.75rem', fontWeight: 600 }}>{winner === 'Tie' ? '🤝 Tie' : `Winner: ${winner}`}</span>
  }

  // Gamefield: prompt A and prompt B run the same brief; the judge calls it.
  const field = useMemo<FieldModel>(() => {
    const e = selected
    const side = (key: 'A' | 'B') => {
      const prompt = key === 'A' ? e?.promptA : e?.promptB
      const out = key === 'A' ? e?.resultA : e?.resultB
      const tokens = key === 'A' ? e?.tokensA : e?.tokensB
      const ms = key === 'A' ? e?.latencyAMs : e?.latencyBMs
      return {
        id: `prompt-${key}`,
        name: `Prompt ${key}`,
        role: e ? `${tokens ?? 0} tokens · ${((ms ?? 0) / 1000).toFixed(1)}s` : 'not run yet',
        status: (creating ? 'working' : out ? 'done' : 'idle') as 'working' | 'done' | 'idle',
        detail: creating ? 'Running the test input…' : bubble(out || prompt),
        output: out || prompt || undefined,
      }
    }

    return {
      title: 'Evaluations',
      subtitle: selected ? selected.name : `${evals.length} evaluation${evals.length === 1 ? '' : 's'} on file`,
      running: creating || voting,
      agents: [
        side('A'),
        side('B'),
        {
          id: 'judge',
          name: 'Judge',
          role: selected?.model || model,
          status: (error ? 'failed' : creating ? 'working' : selected?.winner ? 'done' : selected ? 'blocked' : 'idle') as 'failed' | 'working' | 'done' | 'blocked' | 'idle',
          detail: error ? bubble(error)
            : selected?.winner ? `Winner: prompt ${selected.winner}.`
            : selected ? 'Both sides in — pick a winner.'
            : undefined,
          output: selected?.notes || undefined,
          boss: true,
        },
      ],
      messages: selected?.resultA || selected?.resultB
        ? [
            { id: 'a-in', from: 'prompt-A', to: 'judge' },
            { id: 'b-in', from: 'prompt-B', to: 'judge' },
          ]
        : [],
      events: [
        ...(selected?.winner ? [{ id: 'win', text: `Prompt ${selected.winner} won this round.`, tone: 'good' as const }] : []),
        ...(error ? [{ id: 'err', text: error, tone: 'bad' as const }] : []),
      ],
    }
  }, [selected, evals, creating, voting, error, model])

  return (
    <>
      <ConfirmDialog
        open={!!deleteTarget}
        title="Delete evaluation?"
        message={`This will permanently delete "${deleteTarget?.name ?? 'this evaluation'}".`}
        confirmLabel="Delete"
        onConfirm={handleDelete}
        onCancel={() => setDeleteTarget(null)}
      />
      <AgentStage {...stageProps} model={field} />

      <div style={{ display: 'grid', gridTemplateColumns: selected ? '360px 1fr' : '1fr', gap: '1.5rem', height: 'calc(100vh - 120px)', padding: '24px' }}>

        {/* List */}
        <div className="evals-block">
          {error && <div className="error-message evals-block-2">{error}<button onClick={() => setError(null)} aria-label="Dismiss" className="evals-button"><PhosphorIcon className="bi bi-x" /></button></div>}

          {loading ? (
            <div className="loading-spinner evals-block-3"><div className="spinner"></div></div>
          ) : evals.length === 0 ? (
            <div className="empty-state evals-block-4">
              <PhosphorIcon className="bi bi-columns-gap" style={{ fontSize: '3rem', color: 'var(--text-muted)', display: 'block', marginBottom: '1rem' }}></PhosphorIcon>
              <h3>{t('evaluations.noEvaluations')}</h3>
              <p style={{ color: 'var(--text-muted)', marginBottom: '1.5rem' }}>Create an A/B test to compare two prompt variants.</p>
              <button className="btn btn-primary" onClick={() => setShowNew(true)}><PhosphorIcon className="bi bi-plus-lg"></PhosphorIcon> {t('evaluations.createNew')}</button>
            </div>
          ) : (
            evals.map(ev => (
              <div key={ev.id} onClick={() => setSelected(ev)} style={{ padding: '1rem', border: `1.5px solid ${selected?.id === ev.id ? 'var(--accent)' : 'var(--border)'}`, borderRadius: '10px', marginBottom: '0.75rem', cursor: 'pointer', background: selected?.id === ev.id ? 'var(--accent-light, rgba(26, 120, 132,0.06))' : 'var(--card-bg)' }}>
                <div className="evals-row">
                  <strong className="evals-note">{ev.name}</strong>
                  <div className="evals-row-2">
                    <button onClick={e => handleRerun(e, ev)} className="evals-button-2" title="Re-run"><PhosphorIcon className="bi bi-arrow-repeat"></PhosphorIcon></button>
                    <button onClick={e => { e.stopPropagation(); setDeleteTarget(ev) }} className="evals-button-2"><PhosphorIcon className="bi bi-trash"></PhosphorIcon></button>
                  </div>
                </div>
                <div className="evals-row-3">
                  <span className="evals-note-2">{ev.model}</span>
                  <span style={{ fontSize: '0.72rem', color: ev.status === 'Completed' ? '#16a34a' : ev.status === 'Failed' ? '#dc2626' : '#f59e0b' }}><PhosphorIcon className="bi bi-circle-fill" /> {ev.status}</span>
                  {winnerBadge(ev.winner)}
                </div>
                <div className="evals-note-3">
                  <PhosphorIcon className="bi bi-clock evals-icon"></PhosphorIcon>Triggered {formatTriggered(ev.createdAt)}
                </div>
              </div>
            ))
          )}
        </div>

        {/* Detail */}
        {selected && (
          <div className="evals-block-5">
            <div className="evals-row-4">
              <h2 className="evals-heading">{selected.name}</h2>
              <div className="evals-row-5">
                {winnerBadge(selected.winner)}
                <button onClick={() => setSelected(null)} aria-label="Close" className="evals-button-3"><PhosphorIcon className="bi bi-x" /></button>
              </div>
            </div>

            {/* Stats row */}
            <div className="evals-grid">
              {(['A','B'] as const).map(side => {
                const tokens = side === 'A' ? selected.tokensA : selected.tokensB
                const latency = side === 'A' ? selected.latencyAMs : selected.latencyBMs
                const isWinner = selected.winner === side
                return (
                  <div key={side} style={{ padding: '0.75rem', background: isWinner ? tint('var(--color-accent, #126f78)', 8) : 'var(--bg-secondary)', border: `1.5px solid ${isWinner ? 'var(--color-accent, #126f78)' : 'var(--border)'}`, borderRadius: '8px', textAlign: 'center' }}>
                    <div className="evals-block-6">Prompt {side} {isWinner && '🏆'}</div>
                    <div className="evals-note-2">{tokens} tokens · {latency}ms</div>
                  </div>
                )
              })}
            </div>

            {/* Side-by-side results */}
            {selected.status === 'Completed' && (
              <div className="evals-grid">
                {(['A','B'] as const).map(side => {
                  const result = side === 'A' ? selected.resultA : selected.resultB
                  const prompt = side === 'A' ? selected.promptA : selected.promptB
                  const isWinner = selected.winner === side
                  return (
                    <div key={side}>
                      <div className="evals-row-6">
                        Prompt {side} {isWinner && <span className="evals-note-4"><PhosphorIcon className="bi bi-check" /> Winner</span>}
                      </div>
                      <div className="evals-note-5">{prompt}</div>
                      <div style={{ background: 'var(--bg-secondary)', borderRadius: '8px', padding: '0.75rem', fontSize: '0.85rem', lineHeight: '1.6', whiteSpace: 'pre-wrap', maxHeight: '300px', overflowY: 'auto', border: `1.5px solid ${isWinner ? 'var(--color-accent, #126f78)' : 'var(--border)'}` }}>
                        {result || '—'}
                      </div>
                    </div>
                  )
                })}
              </div>
            )}

            {/* Vote */}
            {selected.status === 'Completed' && !selected.winner && (
              <div className="evals-panel">
                <h4 className="evals-heading-2">Which prompt performed better?</h4>
                <div className="evals-row-7">
                  {(['A','B','Tie'] as const).map(w => (
                    <button key={w} className="btn btn-secondary btn-sm evals-button-4" onClick={() => handleVote(w)} disabled={voting}>
                      {voting ? '…' : w === 'Tie' ? '🤝 Tie' : `Prompt ${w} wins`}
                    </button>
                  ))}
                </div>
                <input type="text" placeholder="Notes (optional)" value={voteNote} onChange={e => setVoteNote(e.target.value)} style={{ width: '100%', padding: '0.4rem 0.6rem', border: '1px solid var(--border)', borderRadius: '6px', fontSize: '0.85rem', background: 'var(--bg-secondary)', color: 'var(--text)' }} />
              </div>
            )}

            {selected.winner && selected.notes && (
              <div className="evals-note-6">
                <strong>Notes:</strong> {selected.notes}
              </div>
            )}
          </div>
        )}
      </div>

      {/* New Evaluation Modal */}
      {showNew && (
        <div className="modal-overlay" onClick={() => setShowNew(false)}>
          <div className="modal-content evals-card" onClick={e => e.stopPropagation()}>
            <div className="modal-header">
              <h2><PhosphorIcon className="bi bi-columns-gap"></PhosphorIcon> {t('evaluations.createNew')}</h2>
              <button className="modal-close" onClick={() => setShowNew(false)}>&times;</button>
            </div>
            <div className="modal-body">
              {error && <div className="error-message evals-block-2">{error}</div>}
              <div className="form-group evals-block-2">
                <label className="form-label">Name</label>
                <input type="text" className="form-control" value={name} onChange={e => setName(e.target.value)} placeholder="e.g., Formal vs Friendly tone test" />
              </div>
              <div className="evals-grid-2">
                <div className="form-group">
                  <label className="form-label">Prompt A</label>
                  <textarea className="form-control evals-field" value={promptA} onChange={e => setPromptA(e.target.value)} rows={14} placeholder="You are a formal customer support agent..." />
                </div>
                <div className="form-group">
                  <label className="form-label">Prompt B</label>
                  <textarea className="form-control evals-field" value={promptB} onChange={e => setPromptB(e.target.value)} rows={14} placeholder="You are a friendly, casual support assistant..." />
                </div>
              </div>
              <div className="form-group evals-block-2">
                <label className="form-label">Test Input (user message)</label>
                <textarea className="form-control evals-field" value={testInput} onChange={e => setTestInput(e.target.value)} rows={5} placeholder="I need help with my order..." />
              </div>
              <div className="form-group">
                <label className="form-label">Model</label>
                <select className="form-control evals-field-2" value={model} onChange={e => setModel(e.target.value)}>
                  {groupByProvider(availableModels).map(([provider, models]) => (
                    <optgroup key={provider} label={provider}>
                      {models.map(m => <option key={m} value={m}>{m}</option>)}
                    </optgroup>
                  ))}
                </select>
              </div>
            </div>
            <div className="modal-footer">
              <button className="btn btn-secondary" onClick={() => setShowNew(false)}>{t('common.cancel')}</button>
              <button className="btn btn-primary" onClick={handleCreate} disabled={creating}>
                {creating ? <><div className="btn-spinner"></div> {t('evaluations.running')}</> : <><PhosphorIcon className="bi bi-play-fill"></PhosphorIcon> {t('evaluations.run')}</>}
              </button>
            </div>
          </div>
        </div>
      )}
    </>
  )
}
