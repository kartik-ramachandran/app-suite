import { useCallback, useEffect, useLayoutEffect, useRef, useState } from 'react'
import PhosphorIcon from '../components/PhosphorIcon'
import { useLayoutControls } from '../components/layoutContext'
import axios from 'axios'
import { useNavigate, useParams } from 'react-router-dom'
import api from '../services/api'
import { APP } from '../app'
import { errorMessage } from '../utils/errors'
import { localDay } from '../utils/dates'
import ContractView from '../features/ContractView'
import type { ContractResult, ContractSummary } from '../features/types'
import '../features/contracts.css'

const DISCLAIMER = 'This explains the document in plain language. It is not legal advice.'

export default function ContractsPage() {
  const { setBreadcrumbs } = useLayoutControls()
  const { id: routeId } = useParams()
  const navigate = useNavigate()

  const [list, setList] = useState<ContractSummary[]>([])
  const [loading, setLoading] = useState(true)
  const [current, setCurrent] = useState<ContractResult | null>(null)
  const [keep, setKeep] = useState(true)
  const [file, setFile] = useState<File | null>(null)
  const [busy, setBusy] = useState('')
  const [error, setError] = useState('')
  const fileRef = useRef<HTMLInputElement>(null)

  const [attempt, setAttempt] = useState(0)
  const [ai, setAi] = useState<{ ai: boolean; aiMessage: string } | null>(null)
  useEffect(() => {
    let live = true
    api.get<{ ai: boolean; aiMessage: string }>('/contracts/status').then(({ data }) => { if (live) setAi(data) }).catch(() => {})
    return () => { live = false }
  }, [])
  const load = useCallback(async () => {
    try { const { data } = await api.get<ContractSummary[]>('/contracts'); setList(data) }
    catch (e) { setError(errorMessage(e, 'Could not load your contracts.')) }
  }, [])
  useEffect(() => {
    let live = true
    api.get<ContractSummary[]>('/contracts')
      .then(({ data }) => { if (live) { setList(data); setError('') } })
      .catch(e => { if (live) setError(errorMessage(e, 'Could not load your contracts.')) })
      .finally(() => { if (live) setLoading(false) })
    return () => { live = false }
  }, [attempt])

  // A kept contract opened by its address (/contracts/12, e.g. from Today's list).
  const wanted = routeId && /^\d+$/.test(routeId) ? Number(routeId) : null
  useEffect(() => {
    if (wanted == null) return
    let live = true
    api.get<ContractResult>(`/contracts/${wanted}`)
      .then(({ data }) => { if (live) setCurrent(data) })
      .catch(e => { if (live) setError(errorMessage(e, 'Could not open that contract.')) })
    return () => { live = false }
  }, [wanted])

  useLayoutEffect(() => {
    const crumbs = [{ label: APP.title, path: '/contracts' }]
    setBreadcrumbs(current?.kept && current.id ? [...crumbs, { label: current.title }] : [{ label: APP.title }])
    document.title = current?.title ? `${current.title} · ${APP.title}` : APP.title
  }, [setBreadcrumbs, current])

  const analyse = async (e: React.FormEvent) => {
    e.preventDefault()
    if (!file) return
    if (file.size > 10 * 1024 * 1024) { setError('That file is over 10 MB.'); return }
    setBusy('analyse'); setError('')
    try {
      const form = new FormData()
      form.append('file', file)
      form.append('keep', String(keep))
      const { data } = await api.post<ContractResult>('/contracts/analyze', form, { headers: { 'Content-Type': 'multipart/form-data' }, timeout: 600000 })
      setCurrent(data); setFile(null)
      if (fileRef.current) fileRef.current.value = ''
      if (data.kept && data.id) { await load(); navigate(`/contracts/${data.id}`, { replace: false }) }
      else if (wanted != null) navigate('/contracts')
    } catch (err) { setError(errorMessage(err, 'Could not analyse that contract.')) } finally { setBusy('') }
  }

  const open = (id: number) => { setError(''); navigate(`/contracts/${id}`) }

  const reanalyse = async () => {
    if (!current?.id) return
    setBusy('reanalyse'); setError('')
    try { const { data } = await api.post<ContractResult>(`/contracts/${current.id}/analyze`, null, { timeout: 600000 }); setCurrent(data); await load() }
    catch (e) { setError(errorMessage(e, 'The analysis failed.')) } finally { setBusy('') }
  }

  const remove = async (c: ContractSummary) => {
    if (!window.confirm(`Delete “${c.title}”? The file, its text, the analysis and its reminders are all removed.`)) return
    try {
      await api.delete(`/contracts/${c.id}`)
      setList(l => l.filter(x => x.id !== c.id))
      if (current?.id === c.id) { setCurrent(null); navigate('/contracts') }
    } catch (e) { setError(errorMessage(e, 'Could not delete.')) }
  }

  const download = async (c: ContractSummary) => {
    setError('')
    try {
      const res = await api.get<Blob>(`/contracts/${c.id}/file`, { responseType: 'blob' })
      const url = URL.createObjectURL(res.data)
      const link = document.createElement('a')
      link.href = url; link.download = c.fileName
      document.body.appendChild(link); link.click(); link.remove()
      setTimeout(() => URL.revokeObjectURL(url), 1000)
    } catch (e) { setError(axios.isAxiosError(e) && e.response?.status === 404 ? 'That contract is gone.' : errorMessage(e, 'The download failed.')) }
  }

  return (
    <div className="ce-page">
      <div className="ce-hero">
        <h1><PhosphorIcon className={`bi ${APP.icon}`} /> {APP.title}</h1>
        <p>Upload a lease, employment contract, membership or any agreement. Get the terms in plain language, the key dates — including when you'd have to give notice — and the points worth asking about, each linked to the exact words in the contract.</p>
      </div>
      <p className="ce-disclaimer" role="note"><PhosphorIcon className="bi bi-info-circle" /> {DISCLAIMER}</p>
      {error && (
        <div className="ce-error" role="alert">
          <PhosphorIcon className="bi bi-exclamation-triangle" /> {error}
          <button type="button" className="ce-btn" style={{ marginLeft: 'auto' }} onClick={() => { setError(''); setLoading(true); setAttempt(n => n + 1) }}>Try again</button>
        </div>
      )}

      <div className="ce-top">
        <form className="ce-card" onSubmit={analyse} aria-label="Upload a contract">
          <h2>Upload a contract</h2>
          <label className="ce-field"><span>PDF or Word (.docx), up to 10 MB</span>
            <input ref={fileRef} type="file" className="ce-input" accept=".pdf,.docx,application/pdf,application/vnd.openxmlformats-officedocument.wordprocessingml.document"
              onChange={e => setFile(e.target.files?.[0] ?? null)} />
          </label>
          <fieldset className="ce-choice">
            <legend>After the analysis</legend>
            <label><input type="radio" name="ce-keep" checked={keep} onChange={() => setKeep(true)} /> Keep the contract and its analysis, so I can come back and get reminders. You can delete it at any time.</label>
            <label><input type="radio" name="ce-keep" checked={!keep} onChange={() => setKeep(false)} disabled={ai?.ai === false} /> Analyse without keeping. Nothing is stored after you see the result.{ai?.ai === false ? ' (Needs AI.)' : ''}</label>
          </fieldset>
          {ai && !ai.ai && <div className="ce-warn" role="note"><PhosphorIcon className="bi bi-info-circle" /> <span className="ce-grow">{ai.aiMessage}</span></div>}
          <button type="submit" className="ce-btn ce-btn-primary" disabled={!file || busy === 'analyse' || (ai?.ai === false && !keep)}>
            <PhosphorIcon className="bi bi-file-earmark-text" /> {busy === 'analyse' ? 'Reading and explaining… (long contracts take a few minutes)' : 'Explain this contract'}
          </button>
        </form>

        <div className="ce-card">
          <h2>Kept contracts</h2>
          {loading ? <p className="ce-muted">Loading…</p> : list.length === 0 ? <p className="ce-muted">None kept yet.</p> : (
            <ul className="ce-saved">
              {list.map(c => (
                <li key={c.id}>
                  <button type="button" className="ce-item" aria-current={current?.id === c.id} onClick={() => open(c.id)}>
                    <strong>{c.title}</strong>
                    <small>{[c.contractType, localDay(c.createdAt), c.analysed ? null : 'not analysed yet'].filter(Boolean).join(' · ')}</small>
                  </button>
                  <button type="button" className="ce-btn ce-btn-icon" aria-label={`Download ${c.fileName}`} onClick={() => void download(c)}><PhosphorIcon className="bi bi-download" /></button>
                  <button type="button" className="ce-btn ce-btn-icon ce-danger" aria-label={`Delete ${c.title}`} onClick={() => void remove(c)}><PhosphorIcon className="bi bi-trash" /></button>
                </li>
              ))}
            </ul>
          )}
        </div>
      </div>

      {current ? (
        <ContractView key={current.id ?? current.createdAt} result={current} onChange={setCurrent} onReanalyse={() => void reanalyse()} busy={busy === 'reanalyse'} />
      ) : (
        <div className="ce-card ce-empty"><PhosphorIcon className="bi bi-file-earmark-text" /><p>Upload a contract, or open one you kept, to see it explained here.</p></div>
      )}
      {current && <p className="ce-disclaimer" role="note"><PhosphorIcon className="bi bi-info-circle" /> {current.disclaimer || DISCLAIMER}</p>}
    </div>
  )
}
