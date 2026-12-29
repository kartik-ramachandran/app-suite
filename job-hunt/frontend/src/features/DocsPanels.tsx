import { useRef, useState } from 'react'
import PhosphorIcon from '../components/PhosphorIcon'
import api from '../services/api'
import { errorMessage } from '../utils/errors'
import { localDay } from '../utils/dates'
import type { Cv, JobAd } from './types'

// ═══════════════════════════ CVs ═══════════════════════════

export function CvsPanel({ cvs, onChange }: { cvs: Cv[]; onChange: (cvs: Cv[]) => void }) {
  const [selected, setSelected] = useState<number | 'new' | null>(cvs[0]?.id ?? 'new')
  const current = typeof selected === 'number' ? cvs.find(c => c.id === selected) : undefined
  const [title, setTitle] = useState(current?.title ?? '')
  const [body, setBody] = useState(current?.body ?? '')
  const [busy, setBusy] = useState('')
  const [error, setError] = useState('')
  const [notice, setNotice] = useState('')
  const fileRef = useRef<HTMLInputElement>(null)

  const pick = (id: number | 'new') => {
    const c = typeof id === 'number' ? cvs.find(x => x.id === id) : undefined
    setSelected(id); setTitle(c?.title ?? ''); setBody(c?.body ?? ''); setError(''); setNotice('')
  }

  const save = async (e: React.FormEvent) => {
    e.preventDefault()
    setBusy('save'); setError(''); setNotice('')
    try {
      if (selected === 'new' || selected === null) {
        const { data } = await api.post<Cv>('/job-hunt/cvs', { title, body })
        onChange([data, ...cvs]); setSelected(data.id); setNotice('Saved as a new version.')
      } else {
        const { data } = await api.put<Cv>(`/job-hunt/cvs/${selected}`, { title, body })
        onChange([data, ...cvs.filter(c => c.id !== data.id)]); setNotice('Saved.')
      }
    } catch (err) { setError(errorMessage(err, 'Could not save the CV.')) } finally { setBusy('') }
  }

  const duplicate = async () => {
    if (!current) return
    setBusy('copy'); setError('')
    try {
      const { data } = await api.post<Cv>('/job-hunt/cvs', { title: `${current.title} (copy)`, body: current.body })
      onChange([data, ...cvs]); pick(data.id)
      setTitle(data.title); setBody(data.body)
    } catch (err) { setError(errorMessage(err, 'Could not copy the CV.')) } finally { setBusy('') }
  }

  const upload = async (files: FileList | null) => {
    const file = files?.[0]
    if (!file) return
    if (file.size > 10 * 1024 * 1024) { setError('That file is over 10 MB.'); return }
    setBusy('upload'); setError(''); setNotice('')
    try {
      const form = new FormData()
      form.append('file', file)
      const { data } = await api.post<Cv>('/job-hunt/cvs/upload', form, { headers: { 'Content-Type': 'multipart/form-data' } })
      onChange([data, ...cvs]); setSelected(data.id); setTitle(data.title); setBody(data.body)
      setNotice(`Read ${file.name}. Check the text below — layouts don't always come through cleanly.`)
    } catch (err) { setError(errorMessage(err, 'Could not read that file.')) } finally {
      setBusy('')
      if (fileRef.current) fileRef.current.value = ''
    }
  }

  const remove = async () => {
    if (!current || !window.confirm(`Delete “${current.title}”?`)) return
    try {
      await api.delete(`/job-hunt/cvs/${current.id}`)
      const rest = cvs.filter(c => c.id !== current.id)
      onChange(rest)
      pick(rest[0]?.id ?? 'new')
    } catch (err) { setError(errorMessage(err, 'Could not delete.')) }
  }

  return (
    <div className="jh-side">
      <div className="jh-card">
        <h2>Your CVs</h2>
        <div className="jh-row" style={{ marginBottom: 10 }}>
          <button type="button" className="jh-btn" onClick={() => pick('new')}><PhosphorIcon className="bi bi-plus-lg" /> Paste</button>
          <button type="button" className="jh-btn" disabled={busy === 'upload'} onClick={() => fileRef.current?.click()}>
            <PhosphorIcon className="bi bi-upload" /> {busy === 'upload' ? 'Reading…' : 'Upload'}
          </button>
          <input ref={fileRef} type="file" hidden accept=".pdf,.docx,.txt,.md,application/pdf,application/vnd.openxmlformats-officedocument.wordprocessingml.document,text/plain"
            aria-label="Upload a CV file" onChange={e => void upload(e.target.files)} />
        </div>
        {cvs.length === 0 ? <p className="jh-muted">No CVs yet. Upload a PDF or Word file, or paste the text.</p> : (
          <ul className="jh-list">
            {cvs.map(c => (
              <li key={c.id}>
                <button type="button" className="jh-item" aria-current={selected === c.id} onClick={() => pick(c.id)}>
                  <strong>{c.title}</strong>
                  <small>{c.sourceName ? `${c.sourceName} · ` : ''}updated {localDay(c.updatedAt)}</small>
                </button>
              </li>
            ))}
          </ul>
        )}
      </div>

      <form className="jh-card" onSubmit={save} aria-label="CV editor">
        <h2>{selected === 'new' || selected === null ? 'New CV' : 'Edit CV'}</h2>
        {error && <div className="jh-error" role="alert">{error}</div>}
        {notice && <div className="jh-ok" role="status">{notice}</div>}
        <label className="jh-field"><span>Name of this version</span>
          <input className="jh-input" maxLength={120} placeholder="e.g. Product roles" value={title} onChange={e => setTitle(e.target.value)} />
        </label>
        <label className="jh-field" style={{ marginTop: 12 }}><span>CV text</span>
          <textarea className="jh-input jh-tall" required maxLength={40000} value={body} onChange={e => setBody(e.target.value)}
            placeholder="Paste your CV here. Plain text is best: one line per role, bullets starting with '- '." />
        </label>
        <div className="jh-row" style={{ marginTop: 12 }}>
          <button type="submit" className="jh-btn jh-btn-primary" disabled={busy === 'save'}>{busy === 'save' ? 'Saving…' : 'Save'}</button>
          {current && <button type="button" className="jh-btn" disabled={busy === 'copy'} onClick={() => void duplicate()}>Save as a new version</button>}
          {current && <button type="button" className="jh-btn jh-btn-danger" onClick={() => void remove()}><PhosphorIcon className="bi bi-trash" /> Delete</button>}
        </div>
      </form>
    </div>
  )
}

// ═══════════════════════════ Job ads ═══════════════════════════

export function AdsPanel({ ads, onChange }: { ads: JobAd[]; onChange: (ads: JobAd[]) => void }) {
  const [url, setUrl] = useState('')
  const [title, setTitle] = useState('')
  const [company, setCompany] = useState('')
  const [body, setBody] = useState('')
  const [editing, setEditing] = useState<number | null>(null)
  const [busy, setBusy] = useState('')
  const [error, setError] = useState('')
  const [open, setOpen] = useState<number | null>(null)

  const reset = () => { setUrl(''); setTitle(''); setCompany(''); setBody(''); setEditing(null) }

  const fetchAd = async () => {
    setBusy('fetch'); setError('')
    try {
      const { data } = await api.post<{ title: string; text: string; url: string }>('/job-hunt/ads/fetch', { url })
      setBody(data.text)
      if (!title && data.title) setTitle(data.title)
    } catch (err) { setError(errorMessage(err, 'Could not read that page.')) } finally { setBusy('') }
  }

  const save = async (e: React.FormEvent) => {
    e.preventDefault()
    setBusy('save'); setError('')
    try {
      const payload = { title, company, url: url || null, body }
      if (editing) {
        const { data } = await api.put<JobAd>(`/job-hunt/ads/${editing}`, payload)
        onChange(ads.map(a => a.id === data.id ? data : a))
      } else {
        const { data } = await api.post<JobAd>('/job-hunt/ads', payload)
        onChange([data, ...ads])
      }
      reset()
    } catch (err) { setError(errorMessage(err, 'Could not save the ad.')) } finally { setBusy('') }
  }

  const edit = (a: JobAd) => { setEditing(a.id); setUrl(a.url ?? ''); setTitle(a.title); setCompany(a.company ?? ''); setBody(a.body); setError('') }

  const remove = async (a: JobAd) => {
    if (!window.confirm(`Delete the ad “${a.title}”?`)) return
    try { await api.delete(`/job-hunt/ads/${a.id}`); onChange(ads.filter(x => x.id !== a.id)); if (editing === a.id) reset() }
    catch (err) { setError(errorMessage(err, 'Could not delete.')) }
  }

  return (
    <div className="jh-grid2">
      <form className="jh-card" onSubmit={save} aria-label={editing ? 'Edit job ad' : 'Add a job ad'}>
        <h2>{editing ? 'Edit job ad' : 'Add a job ad'}</h2>
        {error && <div className="jh-error" role="alert">{error}</div>}
        <label className="jh-field"><span>Link to the ad (optional)</span>
          <div className="jh-row" style={{ flexWrap: 'nowrap' }}>
            <input type="url" className="jh-input" placeholder="https://…" value={url} onChange={e => setUrl(e.target.value)} />
            <button type="button" className="jh-btn" disabled={!url || busy === 'fetch'} onClick={() => void fetchAd()}>
              <PhosphorIcon className="bi bi-link-45deg" /> {busy === 'fetch' ? 'Reading…' : 'Read page'}
            </button>
          </div>
        </label>
        <div className="jh-grid2" style={{ marginTop: 12 }}>
          <label className="jh-field"><span>Job title</span><input className="jh-input" maxLength={160} value={title} onChange={e => setTitle(e.target.value)} /></label>
          <label className="jh-field"><span>Company</span><input className="jh-input" maxLength={120} value={company} onChange={e => setCompany(e.target.value)} /></label>
        </div>
        <label className="jh-field" style={{ marginTop: 12 }}><span>Ad text</span>
          <textarea className="jh-input jh-tall" maxLength={20000} value={body} onChange={e => setBody(e.target.value)} placeholder="Paste the ad, or read it from the link above." />
        </label>
        <div className="jh-row" style={{ marginTop: 12 }}>
          <button type="submit" className="jh-btn jh-btn-primary" disabled={busy === 'save' || (body.trim().length < 20 && !url)}>{busy === 'save' ? 'Saving…' : 'Save ad'}</button>
          {editing && <button type="button" className="jh-btn" onClick={reset}>Cancel</button>}
        </div>
      </form>

      <div className="jh-card">
        <h2>Saved ads</h2>
        {ads.length === 0 ? <p className="jh-muted">No ads saved yet.</p> : (
          <ul className="jh-list">
            {ads.map(a => (
              <li key={a.id} className="jh-q">
                <div className="jh-q-head">
                  <div>
                    <p>{a.title}</p>
                    <span className="jh-muted">{[a.company, localDay(a.createdAt)].filter(Boolean).join(' · ')}</span>
                    {a.url && <> · <a href={a.url} target="_blank" rel="noopener noreferrer">open ad</a></>}
                  </div>
                  <div className="jh-row" style={{ flexWrap: 'nowrap' }}>
                    <button type="button" className="jh-btn jh-btn-icon" aria-expanded={open === a.id} aria-label={`Show the text of ${a.title}`} onClick={() => setOpen(open === a.id ? null : a.id)}><PhosphorIcon className="bi bi-eye" /></button>
                    <button type="button" className="jh-btn jh-btn-icon" aria-label={`Edit ${a.title}`} onClick={() => edit(a)}><PhosphorIcon className="bi bi-pencil" /></button>
                    <button type="button" className="jh-btn jh-btn-icon jh-btn-danger" aria-label={`Delete ${a.title}`} onClick={() => void remove(a)}><PhosphorIcon className="bi bi-trash" /></button>
                  </div>
                </div>
                {open === a.id && <pre className="jh-pre" style={{ marginTop: 10 }}>{a.body}</pre>}
              </li>
            ))}
          </ul>
        )}
      </div>
    </div>
  )
}
