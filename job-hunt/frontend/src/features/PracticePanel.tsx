import { useEffect, useState } from 'react'
import PhosphorIcon from '../components/PhosphorIcon'
import VoiceAnswer from './VoiceAnswer'
import type { Capabilities } from './types'
import api from '../services/api'
import { errorMessage } from '../utils/errors'
import { localDay, localDateTime } from '../utils/dates'
import type { AnswerFeedback, Application, Cv, PracticeQuestion, PracticeSession } from './types'

const PARTS: { key: 'situation' | 'task' | 'action' | 'result'; label: string }[] = [
  { key: 'situation', label: 'Situation' }, { key: 'task', label: 'Task' }, { key: 'action', label: 'Action' }, { key: 'result', label: 'Result' },
]

function Feedback({ f }: { f: AnswerFeedback }) {
  return (
    <div className="jh-feedback">
      <div className="jh-star" aria-label="Situation, task, action, result">
        {PARTS.map(p => (
          <div key={p.key} className={f[p.key].present ? 'yes' : 'no'}>
            <strong>{p.label} {f[p.key].present ? '✓' : '— missing'}</strong>
            {f[p.key].note}
          </div>
        ))}
      </div>
      <dl>
        {f.specifics && <><dt>Specifics</dt><dd>{f.specifics}</dd></>}
        {f.length && <><dt>Length</dt><dd>{f.length}</dd></>}
        {f.relevance && <><dt>Relevance</dt><dd>{f.relevance}</dd></>}
        {f.overall && <><dt>Overall</dt><dd>{f.overall}</dd></>}
      </dl>
      {f.strongerAnswer && (
        <>
          <h4 style={{ margin: '0 0 6px' }}>A stronger answer, from what you said</h4>
          <pre className="jh-pre">{f.strongerAnswer}</pre>
        </>
      )}
    </div>
  )
}

function QuestionCard({ q, index, busy, caps, onAnswer }: { q: PracticeQuestion; index: number; busy: boolean; caps: Capabilities; onAnswer: (index: number, answer: string) => Promise<boolean> }) {
  const [answer, setAnswer] = useState('')
  const [voiceError, setVoiceError] = useState('')
  const [showHistory, setShowHistory] = useState(false)
  const latest = q.attempts[q.attempts.length - 1]
  const id = `jh-answer-${index}`
  return (
    <article className="jh-q">
      <div className="jh-q-head">
        <p>{index + 1}. {q.question}</p>
        <span className="jh-badge">{q.category}</span>
      </div>
      {q.why && <p className="jh-muted" style={{ margin: '4px 0 10px' }}>{q.why}</p>}
      <label className="jh-field" htmlFor={id}><span>Your answer — type it, or record it</span></label>
      <textarea id={id} className="jh-input" maxLength={8000} value={answer} onChange={e => setAnswer(e.target.value)} placeholder="Speak or type as you would in the interview." />
      {voiceError && <div className="jh-error" role="alert" style={{ marginTop: 8 }}>{voiceError}</div>}
      <div className="jh-row" style={{ marginTop: 8 }}>
        <VoiceAnswer available={caps.voice} unavailableMessage={caps.voiceMessage}
          onText={text => { setVoiceError(''); setAnswer(a => (a ? a + ' ' : '') + text) }} onError={setVoiceError} />
        <button type="button" className="jh-btn jh-btn-primary" disabled={busy || !caps.ai || answer.trim().length < 10}
          title={caps.ai ? undefined : caps.aiMessage}
          onClick={async () => { if (await onAnswer(index, answer)) setAnswer('') }}>
          {busy ? 'Reviewing…' : 'Get feedback'}
        </button>
        <span className="jh-muted">{answer.trim() ? `${answer.trim().split(/\s+/).length} words` : ''}</span>
      </div>
      {latest && (
        <div style={{ marginTop: 12 }}>
          <h4 style={{ margin: '0 0 6px' }}>Feedback on your last answer ({latest.words} words)</h4>
          <Feedback f={latest.feedback} />
          {q.attempts.length > 0 && (
            <button type="button" className="jh-btn" style={{ marginTop: 8 }} aria-expanded={showHistory} onClick={() => setShowHistory(s => !s)}>
              {showHistory ? 'Hide' : 'Show'} your answers ({q.attempts.length})
            </button>
          )}
          {showHistory && (
            <ol>
              {q.attempts.map((a, i) => <li key={i} className="jh-muted" style={{ marginTop: 6 }}>{localDateTime(a.at)} — {a.answer}</li>)}
            </ol>
          )}
        </div>
      )}
    </article>
  )
}

export default function PracticePanel({ apps, cvs, caps }: { apps: Application[]; cvs: Cv[]; caps: Capabilities }) {
  const [appId, setAppId] = useState<number | ''>(apps[0]?.id ?? '')
  const [cvId, setCvId] = useState<number | ''>('')
  const [sessions, setSessions] = useState<PracticeSession[]>([])
  const [active, setActive] = useState<number | null>(null)
  const [busy, setBusy] = useState('')
  const [error, setError] = useState('')
  // Which application's sessions are on screen; until it matches appId they are loading.
  const [loadedFor, setLoadedFor] = useState<number | ''>('')
  const loading = !!appId && loadedFor !== appId

  useEffect(() => {
    if (!appId) return
    let live = true
    api.get<PracticeSession[]>(`/job-hunt/applications/${appId}/practice`)
      .then(({ data }) => { if (live) { setSessions(data); setActive(data[0]?.id ?? null); setError('') } })
      .catch(err => { if (live) setError(errorMessage(err, 'Could not load practice sessions.')) })
      .finally(() => { if (live) setLoadedFor(appId) })
    return () => { live = false }
  }, [appId])

  const app = apps.find(a => a.id === appId)

  const start = async () => {
    if (!appId) return
    setBusy('start'); setError('')
    try {
      const { data } = await api.post<PracticeSession>(`/job-hunt/applications/${appId}/practice`, { cvId: cvId || null }, { timeout: 120000 })
      setSessions(s => [data, ...s]); setActive(data.id)
    } catch (err) { setError(errorMessage(err, 'Could not write questions.')) } finally { setBusy('') }
  }

  const answer = async (index: number, text: string) => {
    if (!active) return false
    setBusy(`q${index}`); setError('')
    try {
      const { data } = await api.post<PracticeSession>(`/job-hunt/practice/${active}/answer`, { index, answer: text }, { timeout: 120000 })
      setSessions(s => s.map(x => x.id === data.id ? data : x))
      return true
    } catch (err) { setError(errorMessage(err, 'Could not review that answer.')); return false } finally { setBusy('') }
  }

  const remove = async (s: PracticeSession) => {
    if (!window.confirm('Delete this practice session?')) return
    try {
      await api.delete(`/job-hunt/practice/${s.id}`)
      const rest = sessions.filter(x => x.id !== s.id)
      setSessions(rest); setActive(rest[0]?.id ?? null)
    } catch (err) { setError(errorMessage(err, 'Could not delete.')) }
  }

  if (apps.length === 0) {
    return <div className="jh-card jh-empty"><PhosphorIcon className="bi bi-mic" /><p>Practice is per application. Add an application first, ideally with its job ad saved.</p></div>
  }

  const session = sessions.find(s => s.id === active)
  return (
    <>
      {error && <div className="jh-error" role="alert"><PhosphorIcon className="bi bi-exclamation-triangle" /> {error}</div>}
      <div className="jh-side">
        <div>
          <div className="jh-card">
            <h2>Practise for</h2>
            <label className="jh-field"><span>Application</span>
              <select className="jh-input" value={appId} onChange={e => setAppId(Number(e.target.value))}>
                {apps.map(a => <option key={a.id} value={a.id}>{a.role} — {a.company}</option>)}
              </select>
            </label>
            <label className="jh-field" style={{ marginTop: 10 }}><span>CV to draw on</span>
              <select className="jh-input" value={cvId} onChange={e => setCvId(e.target.value ? Number(e.target.value) : '')}>
                <option value="">{app?.cvId ? 'The one sent with the application' : 'None'}</option>
                {cvs.map(c => <option key={c.id} value={c.id}>{c.title}</option>)}
              </select>
            </label>
            {app && !app.adId && <p className="jh-muted" style={{ marginTop: 8 }}>No job ad is linked to this application, so questions are based on the role title. Link a saved ad for better ones.</p>}
            {!caps.ai && <div className="jh-warn" role="note" style={{ marginTop: 10 }}><PhosphorIcon className="bi bi-info-circle" /> {caps.aiMessage}</div>}
            <button type="button" className="jh-btn jh-btn-primary" style={{ marginTop: 12, width: '100%' }} disabled={busy === 'start' || !caps.ai} onClick={() => void start()}>
              {busy === 'start' ? 'Writing questions…' : 'New practice session'}
            </button>
          </div>
          <div className="jh-card">
            <h3>Sessions</h3>
            {loading ? <p className="jh-muted">Loading…</p> : sessions.length === 0 ? <p className="jh-muted">None yet for this application.</p> : (
              <ul className="jh-list">
                {sessions.map(s => (
                  <li key={s.id} className="jh-row" style={{ flexWrap: 'nowrap' }}>
                    <button type="button" className="jh-item" aria-current={s.id === active} onClick={() => setActive(s.id)}>
                      <strong>{localDay(s.createdAt)}</strong>
                      <small>{s.questions.filter(q => q.attempts.length > 0).length} of {s.questions.length} answered</small>
                    </button>
                    <button type="button" className="jh-btn jh-btn-icon jh-btn-danger" aria-label={`Delete the session from ${localDay(s.createdAt)}`} onClick={() => void remove(s)}><PhosphorIcon className="bi bi-trash" /></button>
                  </li>
                ))}
              </ul>
            )}
          </div>
        </div>
        <div>
          {!session ? (
            <div className="jh-card jh-empty"><PhosphorIcon className="bi bi-chat-quote" /><p>Start a session to get likely questions for this role. Answer out loud or in writing, and get feedback on structure, specifics, length and relevance.</p></div>
          ) : session.questions.map((q, i) => (
            <QuestionCard key={`${session.id}-${i}`} q={q} index={i} busy={busy === `q${i}`} caps={caps} onAnswer={answer} />
          ))}
        </div>
      </div>
    </>
  )
}
