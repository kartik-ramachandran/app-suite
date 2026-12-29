import { useState } from 'react'
import PhosphorIcon from '../components/PhosphorIcon'
import api from '../services/api'
import { errorMessage } from '../utils/errors'
import { localDay } from '../utils/dates'
import { STATUSES, STATUS_LABEL, type Application, type ApplicationDraft, type Cv, type JobAd, type JobStatus, type TailoringSummary } from './types'

interface Props {
  apps: Application[]
  cvs: Cv[]
  ads: JobAd[]
  tailorings: TailoringSummary[]
  onChange: (apps: Application[]) => void
}

const EMPTY: ApplicationDraft = {
  company: '', role: '', adUrl: '', adId: null, status: 'saved', appliedDate: '', followUpDate: '', interviewDate: '',
  contacts: '', notes: '', cvId: null, tailoringId: null,
}

/** Today's date where the user is (yyyy-MM-dd), not UTC's. */
const localToday = () => { const d = new Date(); return `${d.getFullYear()}-${String(d.getMonth() + 1).padStart(2, '0')}-${String(d.getDate()).padStart(2, '0')}` }

const sortApps = (list: Application[]) => [...list].sort((a, b) => b.updatedAt.localeCompare(a.updatedAt) || b.id - a.id)

export default function ApplicationsPanel({ apps, cvs, ads, tailorings, onChange }: Props) {
  const [view, setView] = useState<'board' | 'list'>('board')
  const [editing, setEditing] = useState<number | 'new' | null>(null)
  const [draft, setDraft] = useState<ApplicationDraft>(EMPTY)
  const [saving, setSaving] = useState(false)
  const [error, setError] = useState('')
  const [dropTarget, setDropTarget] = useState<JobStatus | null>(null)

  const cvName = (id?: number | null) => cvs.find(c => c.id === id)?.title

  const openNew = () => { setDraft(EMPTY); setEditing('new'); setError('') }
  const openEdit = (a: Application) => {
    setDraft({ ...a, adUrl: a.adUrl ?? '', appliedDate: a.appliedDate ?? '', followUpDate: a.followUpDate ?? '', interviewDate: a.interviewDate ?? '', contacts: a.contacts ?? '', notes: a.notes ?? '' })
    setEditing(a.id); setError('')
  }
  const set = <K extends keyof ApplicationDraft>(k: K, v: ApplicationDraft[K]) => setDraft(d => ({ ...d, [k]: v }))

  const save = async (e: React.FormEvent) => {
    e.preventDefault()
    setSaving(true); setError('')
    try {
      const body = { ...draft, adUrl: draft.adUrl || null, today: localToday() }
      if (editing === 'new') {
        const { data } = await api.post<Application>('/job-hunt/applications', body)
        onChange(sortApps([data, ...apps]))
      } else if (typeof editing === 'number') {
        const { data } = await api.put<Application>(`/job-hunt/applications/${editing}`, body)
        onChange(sortApps(apps.map(a => a.id === data.id ? data : a)))
      }
      setEditing(null)
    } catch (err) {
      setError(errorMessage(err, 'Could not save the application.'))
    } finally {
      setSaving(false)
    }
  }

  const move = async (a: Application, status: JobStatus) => {
    if (a.status === status) return
    const before = apps
    onChange(apps.map(x => x.id === a.id ? { ...x, status } : x))
    try {
      const { data } = await api.put<Application>(`/job-hunt/applications/${a.id}/status`, { status, today: localToday() })
      onChange(sortApps(before.map(x => x.id === data.id ? data : x)))
    } catch (err) {
      onChange(before)
      setError(errorMessage(err, 'Could not move that application.'))
    }
  }

  const remove = async (a: Application) => {
    if (!window.confirm(`Delete the application for ${a.role} at ${a.company}? Its practice sessions go too.`)) return
    try {
      await api.delete(`/job-hunt/applications/${a.id}`)
      onChange(apps.filter(x => x.id !== a.id))
      if (editing === a.id) setEditing(null)
    } catch (err) { setError(errorMessage(err, 'Could not delete.')) }
  }

  const statusSelect = (a: Application) => (
    <select className="jh-input" aria-label={`Status of ${a.role} at ${a.company}`} value={a.status}
      onChange={e => void move(a, e.target.value as JobStatus)}>
      {STATUSES.map(s => <option key={s} value={s}>{STATUS_LABEL[s]}</option>)}
    </select>
  )

  const dates = (a: Application) => [
    a.appliedDate && `applied ${a.appliedDate}`,
    a.interviewDate && `interview ${a.interviewDate}`,
    a.followUpDate && `follow up ${a.followUpDate}`,
  ].filter(Boolean).join(' · ')

  return (
    <>
      {error && <div className="jh-error" role="alert"><PhosphorIcon className="bi bi-exclamation-triangle" /> {error}</div>}

      <div className="jh-row jh-spread" style={{ marginBottom: 14 }}>
        <div className="jh-row" role="group" aria-label="View">
          <button type="button" className="jh-chip" aria-pressed={view === 'board'} onClick={() => setView('board')}><PhosphorIcon className="bi bi-kanban" /> Board</button>
          <button type="button" className="jh-chip" aria-pressed={view === 'list'} onClick={() => setView('list')}><PhosphorIcon className="bi bi-list-ul" /> List</button>
        </div>
        <button type="button" className="jh-btn jh-btn-primary" onClick={openNew}><PhosphorIcon className="bi bi-plus-lg" /> Add application</button>
      </div>

      {editing !== null && (
        <form className="jh-card" onSubmit={save} aria-label={editing === 'new' ? 'New application' : 'Edit application'}>
          <h2>{editing === 'new' ? 'New application' : 'Edit application'}</h2>
          <div className="jh-grid3">
            <label className="jh-field"><span>Company</span><input className="jh-input" required maxLength={120} value={draft.company} onChange={e => set('company', e.target.value)} /></label>
            <label className="jh-field"><span>Role</span><input className="jh-input" required maxLength={160} value={draft.role} onChange={e => set('role', e.target.value)} /></label>
            <label className="jh-field"><span>Status</span>
              <select className="jh-input" value={draft.status} onChange={e => set('status', e.target.value as JobStatus)}>
                {STATUSES.map(s => <option key={s} value={s}>{STATUS_LABEL[s]}</option>)}
              </select>
            </label>
            <label className="jh-field"><span>Applied</span><input type="date" className="jh-input" value={draft.appliedDate ?? ''} onChange={e => set('appliedDate', e.target.value)} /></label>
            <label className="jh-field"><span>Interview</span><input type="date" className="jh-input" value={draft.interviewDate ?? ''} onChange={e => set('interviewDate', e.target.value)} /></label>
            <label className="jh-field"><span>Follow up on</span><input type="date" className="jh-input" value={draft.followUpDate ?? ''} onChange={e => set('followUpDate', e.target.value)} /></label>
            <label className="jh-field"><span>Ad link</span><input type="url" className="jh-input" placeholder="https://…" value={draft.adUrl ?? ''} onChange={e => set('adUrl', e.target.value)} /></label>
            <label className="jh-field"><span>Saved ad</span>
              <select className="jh-input" value={draft.adId ?? ''} onChange={e => set('adId', e.target.value ? Number(e.target.value) : null)}>
                <option value="">None</option>
                {ads.map(a => <option key={a.id} value={a.id}>{a.title}{a.company ? ` — ${a.company}` : ''}</option>)}
              </select>
            </label>
            <label className="jh-field"><span>CV version sent</span>
              <select className="jh-input" value={draft.cvId ?? ''} onChange={e => set('cvId', e.target.value ? Number(e.target.value) : null)}>
                <option value="">None</option>
                {cvs.map(c => <option key={c.id} value={c.id}>{c.title}</option>)}
              </select>
            </label>
            <label className="jh-field"><span>Tailored CV sent</span>
              <select className="jh-input" value={draft.tailoringId ?? ''} onChange={e => set('tailoringId', e.target.value ? Number(e.target.value) : null)}>
                <option value="">None</option>
                {tailorings.map(t => <option key={t.id} value={t.id}>{t.title} ({localDay(t.createdAt)})</option>)}
              </select>
            </label>
          </div>
          <div className="jh-grid2" style={{ marginTop: 12 }}>
            <label className="jh-field"><span>Contacts</span><textarea className="jh-input" maxLength={2000} placeholder="Recruiter, hiring manager, emails…" value={draft.contacts ?? ''} onChange={e => set('contacts', e.target.value)} /></label>
            <label className="jh-field"><span>Notes</span><textarea className="jh-input" maxLength={8000} value={draft.notes ?? ''} onChange={e => set('notes', e.target.value)} /></label>
          </div>
          <div className="jh-row" style={{ marginTop: 14 }}>
            <button type="submit" className="jh-btn jh-btn-primary" disabled={saving}>{saving ? 'Saving…' : 'Save'}</button>
            <button type="button" className="jh-btn" onClick={() => setEditing(null)}>Cancel</button>
            {typeof editing === 'number' && (() => {
              const current = apps.find(a => a.id === editing)
              return current && <button type="button" className="jh-btn jh-btn-danger" onClick={() => void remove(current)}><PhosphorIcon className="bi bi-trash" /> Delete</button>
            })()}
          </div>
        </form>
      )}

      {apps.length === 0 ? (
        <div className="jh-card jh-empty"><PhosphorIcon className="bi bi-briefcase" /><p>No applications yet. Add the jobs you're looking at and move them along as things happen.</p></div>
      ) : view === 'board' ? (
        <div className="jh-board">
          {STATUSES.map(s => {
            const inCol = apps.filter(a => a.status === s)
            return (
              <section key={s} className={`jh-col${dropTarget === s ? ' drop' : ''}`} aria-label={STATUS_LABEL[s]}
                onDragOver={e => { e.preventDefault(); setDropTarget(s) }}
                onDragLeave={() => setDropTarget(t => t === s ? null : t)}
                onDrop={e => {
                  e.preventDefault(); setDropTarget(null)
                  const a = apps.find(x => x.id === Number(e.dataTransfer.getData('text/plain')))
                  if (a) void move(a, s)
                }}>
                <h3><span>{STATUS_LABEL[s]}</span><span>{inCol.length}</span></h3>
                {inCol.map(a => (
                  <article key={a.id} className="jh-app" draggable onDragStart={e => e.dataTransfer.setData('text/plain', String(a.id))}>
                    <strong>{a.role}</strong>
                    <small>{a.company}</small>
                    {dates(a) && <small>{dates(a)}</small>}
                    <div className="jh-row">
                      {statusSelect(a)}
                      <button type="button" className="jh-btn jh-btn-icon" aria-label={`Edit ${a.role} at ${a.company}`} onClick={() => openEdit(a)}><PhosphorIcon className="bi bi-pencil" /></button>
                    </div>
                  </article>
                ))}
              </section>
            )
          })}
        </div>
      ) : (
        <div className="jh-card jh-table-wrap">
          <table className="jh-table">
            <thead><tr><th>Role</th><th>Company</th><th>Status</th><th>Applied</th><th>Interview</th><th>Follow up</th><th>CV</th><th><span className="jh-sr">Actions</span></th></tr></thead>
            <tbody>
              {apps.map(a => (
                <tr key={a.id}>
                  <td>{a.adUrl ? <a href={a.adUrl} target="_blank" rel="noopener noreferrer">{a.role}</a> : a.role}</td>
                  <td>{a.company}</td>
                  <td>{statusSelect(a)}</td>
                  <td>{a.appliedDate ?? '—'}</td>
                  <td>{a.interviewDate ?? '—'}</td>
                  <td>{a.followUpDate ?? '—'}</td>
                  <td>{cvName(a.cvId) ?? '—'}</td>
                  <td>
                    <div className="jh-row" style={{ flexWrap: 'nowrap' }}>
                      <button type="button" className="jh-btn jh-btn-icon" aria-label={`Edit ${a.role} at ${a.company}`} onClick={() => openEdit(a)}><PhosphorIcon className="bi bi-pencil" /></button>
                      <button type="button" className="jh-btn jh-btn-icon jh-btn-danger" aria-label={`Delete ${a.role} at ${a.company}`} onClick={() => void remove(a)}><PhosphorIcon className="bi bi-trash" /></button>
                    </div>
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      )}
      {view === 'board' && apps.length > 0 && <p className="jh-muted">Drag a card to another column, or change its status from the menu on the card. Delete from the list view.</p>}
    </>
  )
}
