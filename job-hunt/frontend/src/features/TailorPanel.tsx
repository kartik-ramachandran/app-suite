import { useMemo, useState } from 'react'
import PhosphorIcon from '../components/PhosphorIcon'
import api from '../services/api'
import { errorMessage } from '../utils/errors'
import { localDay } from '../utils/dates'
import { wordDiff } from './diff'
import { downloadFile, markTerms } from './download'
import type { Capabilities, Cv, JobAd, Tailoring, TailoringSummary } from './types'

interface Props {
  cvs: Cv[]
  ads: JobAd[]
  tailorings: TailoringSummary[]
  onTailorings: (t: TailoringSummary[]) => void
  caps: Capabilities
}

function Marked({ text, terms }: { text: string; terms: string[] }) {
  return <>{markTerms(text, terms).map((p, i) => p.marked ? <mark key={i}>{p.text}</mark> : <span key={i}>{p.text}</span>)}</>
}

export default function TailorPanel({ cvs, ads, tailorings, onTailorings, caps }: Props) {
  const [cvId, setCvId] = useState<number | ''>(cvs[0]?.id ?? '')
  const [adId, setAdId] = useState<number | ''>(ads[0]?.id ?? '')
  const [result, setResult] = useState<Tailoring | null>(null)
  const [busy, setBusy] = useState('')
  const [error, setError] = useState('')
  const [view, setView] = useState<'side' | 'diff'>('side')

  const tailor = async () => {
    setBusy('tailor'); setError('')
    try {
      const { data } = await api.post<Tailoring>('/job-hunt/tailor', { cvId, adId }, { timeout: 180000 })
      setResult(data)
      onTailorings([{ id: data.id, cvId: data.cvId, adId: data.adId, title: data.title, createdAt: data.createdAt, flagCount: data.flags.length + data.unsupportedClaims.length }, ...tailorings])
    } catch (err) { setError(errorMessage(err, 'Tailoring failed.')) } finally { setBusy('') }
  }

  const open = async (id: number) => {
    setBusy(`open-${id}`); setError('')
    try { const { data } = await api.get<Tailoring>(`/job-hunt/tailorings/${id}`); setResult(data) }
    catch (err) { setError(errorMessage(err, 'Could not open that version.')) } finally { setBusy('') }
  }

  const remove = async (t: TailoringSummary) => {
    if (!window.confirm(`Delete the tailored CV “${t.title}”?`)) return
    try {
      await api.delete(`/job-hunt/tailorings/${t.id}`)
      onTailorings(tailorings.filter(x => x.id !== t.id))
      if (result?.id === t.id) setResult(null)
    } catch (err) { setError(errorMessage(err, 'Could not delete.')) }
  }

  const exportAs = async (part: 'cv' | 'letter', format: 'docx' | 'pdf') => {
    if (!result) return
    setBusy(`${part}-${format}`); setError('')
    try { await downloadFile(`/job-hunt/tailorings/${result.id}/export?part=${part}&format=${format}`, `${part}.${format}`) }
    catch (err) { setError(errorMessage(err, 'The export failed.')) } finally { setBusy('') }
  }

  const diff = useMemo(() => result ? wordDiff(result.originalText, result.tailoredText) : [], [result])
  const cvTerms = result?.flags.filter(f => f.where === 'cv').map(f => f.text) ?? []
  const letterTerms = result?.flags.filter(f => f.where === 'letter').map(f => f.text) ?? []
  const problems = result ? result.flags.length + result.unsupportedClaims.length : 0

  if (cvs.length === 0 || ads.length === 0) {
    return (
      <div className="jh-card jh-empty">
        <PhosphorIcon className="bi bi-magic" />
        <p>To tailor a CV you need {cvs.length === 0 ? 'a CV' : ''}{cvs.length === 0 && ads.length === 0 ? ' and ' : ''}{ads.length === 0 ? 'a job ad' : ''}. Add {cvs.length === 0 && ads.length === 0 ? 'them' : 'it'} under CVs and Job ads first.</p>
      </div>
    )
  }

  return (
    <>
      {error && <div className="jh-error" role="alert"><PhosphorIcon className="bi bi-exclamation-triangle" /> {error}</div>}
      <div className="jh-side">
        <div>
          <div className="jh-card">
            <h2>Tailor a CV</h2>
            <label className="jh-field"><span>CV</span>
              <select className="jh-input" value={cvId} onChange={e => setCvId(Number(e.target.value))}>
                {cvs.map(c => <option key={c.id} value={c.id}>{c.title}</option>)}
              </select>
            </label>
            <label className="jh-field" style={{ marginTop: 10 }}><span>Job ad</span>
              <select className="jh-input" value={adId} onChange={e => setAdId(Number(e.target.value))}>
                {ads.map(a => <option key={a.id} value={a.id}>{a.title}{a.company ? ` — ${a.company}` : ''}</option>)}
              </select>
            </label>
            {!caps.ai && <div className="jh-warn" role="note" style={{ marginTop: 10 }}><PhosphorIcon className="bi bi-info-circle" /> {caps.aiMessage}</div>}
            <button type="button" className="jh-btn jh-btn-primary" style={{ marginTop: 12, width: '100%' }} disabled={!cvId || !adId || busy === 'tailor' || !caps.ai} onClick={() => void tailor()}>
              <PhosphorIcon className="bi bi-magic" /> {busy === 'tailor' ? 'Tailoring… (up to a minute)' : 'Tailor CV and write a letter'}
            </button>
            <p className="jh-muted" style={{ marginTop: 10 }}>The AI is told to use only what's in your CV. We then check its output ourselves and flag any employer, date or number that isn't in your original.</p>
          </div>
          <div className="jh-card">
            <h3>Earlier versions</h3>
            {tailorings.length === 0 ? <p className="jh-muted">None yet.</p> : (
              <ul className="jh-list">
                {tailorings.map(t => (
                  <li key={t.id} className="jh-row" style={{ flexWrap: 'nowrap' }}>
                    <button type="button" className="jh-item" aria-current={result?.id === t.id} onClick={() => void open(t.id)}>
                      <strong>{t.title}</strong>
                      <small>{localDay(t.createdAt)}{t.flagCount > 0 ? ` · ${t.flagCount} to check` : ''}</small>
                    </button>
                    <button type="button" className="jh-btn jh-btn-icon jh-btn-danger" aria-label={`Delete ${t.title}`} onClick={() => void remove(t)}><PhosphorIcon className="bi bi-trash" /></button>
                  </li>
                ))}
              </ul>
            )}
          </div>
        </div>

        <div>
          {!result ? (
            <div className="jh-card jh-empty"><PhosphorIcon className="bi bi-file-diff" /><p>Choose a CV and an ad, then tailor. The result shows here beside your original.</p></div>
          ) : (
            <>
              {problems > 0 ? (
                <section className="jh-flags" aria-label="Claims to check">
                  <h3><PhosphorIcon className="bi bi-shield-exclamation" /> Check {problems === 1 ? 'this' : `these ${problems}`} before you send anything</h3>
                  <ul>
                    {result.flags.map((f, i) => <li key={`f${i}`}><strong>{f.where === 'cv' ? 'CV' : 'Letter'} · {f.kind}:</strong> {f.message}</li>)}
                    {result.unsupportedClaims.map((c, i) => <li key={`u${i}`}><strong>The AI says this isn't supported by your CV:</strong> {c}</li>)}
                  </ul>
                  <p className="jh-muted" style={{ margin: '8px 0 0' }}>Flagged text is highlighted below. Remove it, or correct it, unless it's true and simply missing from your CV.</p>
                </section>
              ) : (
                <div className="jh-ok" role="status"><PhosphorIcon className="bi bi-check-circle" /> No employer, date or number was found that isn't in your original CV. Read it through anyway.</div>
              )}

              <div className="jh-card">
                <div className="jh-row jh-spread" style={{ marginBottom: 10 }}>
                  <h2 style={{ margin: 0 }}>{result.title}</h2>
                  <div className="jh-row" role="group" aria-label="Comparison view">
                    <button type="button" className="jh-chip" aria-pressed={view === 'side'} onClick={() => setView('side')}>Side by side</button>
                    <button type="button" className="jh-chip" aria-pressed={view === 'diff'} onClick={() => setView('diff')}>Changes</button>
                  </div>
                </div>
                {view === 'side' ? (
                  <div className="jh-grid2">
                    <div><h3>Original</h3><pre className="jh-pre">{result.originalText}</pre></div>
                    <div><h3>Tailored</h3><pre className="jh-pre"><Marked text={result.tailoredText} terms={cvTerms} /></pre></div>
                  </div>
                ) : (
                  <pre className="jh-pre jh-diff" aria-label="Changes from the original: insertions and deletions">
                    {diff.map((p, i) => p.kind === 'same' ? <span key={i}>{p.text}</span> : p.kind === 'added' ? <ins key={i}>{p.text}</ins> : <del key={i}>{p.text}</del>)}
                  </pre>
                )}
                <div className="jh-row" style={{ marginTop: 12 }}>
                  <button type="button" className="jh-btn" disabled={!!busy} onClick={() => void exportAs('cv', 'docx')}><PhosphorIcon className="bi bi-file-earmark-word" /> CV as Word</button>
                  <button type="button" className="jh-btn" disabled={!!busy || !caps.pdf} title={caps.pdf ? undefined : 'PDF export needs Chrome or Edge on this computer'} onClick={() => void exportAs('cv', 'pdf')}><PhosphorIcon className="bi bi-file-earmark-pdf" /> {busy === 'cv-pdf' ? 'Making PDF…' : 'CV as PDF'}</button>
                </div>
              </div>

              {result.changes.length > 0 && (
                <div className="jh-card">
                  <h3>What changed and why</h3>
                  <ul className="jh-list">
                    {result.changes.map((c, i) => <li key={i}><strong>{c.what}</strong> <span className="jh-muted">— {c.why}</span></li>)}
                  </ul>
                </div>
              )}

              <div className="jh-card">
                <h3>Cover letter</h3>
                <pre className="jh-pre"><Marked text={result.coverLetter} terms={letterTerms} /></pre>
                <div className="jh-row" style={{ marginTop: 12 }}>
                  <button type="button" className="jh-btn" disabled={!!busy} onClick={() => void exportAs('letter', 'docx')}><PhosphorIcon className="bi bi-file-earmark-word" /> Letter as Word</button>
                  <button type="button" className="jh-btn" disabled={!!busy || !caps.pdf} title={caps.pdf ? undefined : 'PDF export needs Chrome or Edge on this computer'} onClick={() => void exportAs('letter', 'pdf')}><PhosphorIcon className="bi bi-file-earmark-pdf" /> {busy === 'letter-pdf' ? 'Making PDF…' : 'Letter as PDF'}</button>
                  <button type="button" className="jh-btn" onClick={() => void navigator.clipboard?.writeText(result.coverLetter)}><PhosphorIcon className="bi bi-clipboard" /> Copy</button>
                </div>
              </div>
            </>
          )}
        </div>
      </div>
    </>
  )
}
