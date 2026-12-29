import PhosphorIcon from '../components/PhosphorIcon'
import { useState, useEffect, useLayoutEffect, useCallback } from 'react'
import { useParams, useNavigate } from 'react-router-dom'
import { useLayoutControls } from '../components/layoutContext'
import api from '../services/api'
import { responseField } from '../utils/errors'
import '../App.css'
import './MeetingWorkspacePage.css'

interface Attendee { name: string; email: string; responseStatus: string }
interface ActionItem { title: string; owner: string; dueDate?: string; priority: string }
interface MeetingTask extends ActionItem { id: number; status: string }
interface PrepPack {
  objective: string; agenda: string
  talkingPoints: string[]; questions: string[]; risks: string[]; decisionsNeeded: string[]
  followUpItems: string[]; openingStatement: string; closingStatement: string
}
interface FollowUpPack {
  summary: string; decisions: string[]
  actions: ActionItem[]; openQuestions: string[]; risks: string[]
  followUpEmail: string; nextMeetingAgenda: string
}
interface Workspace {
  id: number; providerEventId?: string; eventTitle: string
  eventStart?: string; eventEnd?: string; attendees: Attendee[]
  objective?: string; notes?: string; summary?: string; followUpDraft?: string
  prepPack?: PrepPack; decisions: string[]; risks: string[]; actions: ActionItem[]
  createdAt: string; updatedAt: string
}

type Tab = 'prep' | 'notes' | 'follow-up' | 'tasks'

const PRIORITY_COLOR: Record<string, string> = { high: '#ef4444', medium: '#f59e0b', low: '#22c55e' }

export default function MeetingWorkspacePage() {
  const { id } = useParams<{ id: string }>()
  const navigate = useNavigate()
  const { setBreadcrumbs } = useLayoutControls()

  const [workspace, setWorkspace] = useState<Workspace | null>(null)
  const [activeTab, setActiveTab] = useState<Tab>('prep')
  const [loading, setLoading] = useState(true)
  const [generatingPrep, setGeneratingPrep] = useState(false)
  const [generatingFollowUp, setGeneratingFollowUp] = useState(false)
  const [extractingTasks, setExtractingTasks] = useState(false)
  const [notes, setNotes] = useState('')
  const [notesDirty, setNotesDirty] = useState(false)
  const [savingNotes, setSavingNotes] = useState(false)
  const [followUpDraft, setFollowUpDraft] = useState<FollowUpPack | null>(null)
  const [tasks, setTasks] = useState<MeetingTask[]>([])
  const [copied, setCopied] = useState(false)
  const [error, setError] = useState('')

  useLayoutEffect(() => {
    setBreadcrumbs([
      { label: 'Calendar', path: '/calendar' },
      { label: 'Meeting Workspace' }
    ])
    return () => setBreadcrumbs([])
  }, [setBreadcrumbs])

  const loadWorkspace = useCallback(async () => {
    setLoading(true)
    try {
      const res = await api.get<Workspace & { notes?: string }>(`/meetings/workspaces/${id}`)
      setWorkspace(res.data)
      setNotes(res.data.notes ?? '')
    } catch { setError('Workspace not found') }
    finally { setLoading(false) }
  }, [id])

  const loadTasks = useCallback(async () => {
    try {
      const res = await api.get<MeetingTask[]>(`/meetings/tasks?workspaceId=${id}`)
      setTasks(res.data)
    } catch { /* non-fatal */ }
  }, [id])

  useEffect(() => { if (id) loadWorkspace() }, [id, loadWorkspace])
  useEffect(() => { if (id) loadTasks() }, [id, loadTasks])

  const generatePrep = async () => {
    if (!workspace) return
    setGeneratingPrep(true)
    setError('')
    try {
      const res = await api.post(`/meetings/workspaces/${id}/generate-prep`, {
        description: workspace.eventTitle,
        previousNotes: workspace.notes
      })
      setWorkspace(w => w ? { ...w, prepPack: res.data.prep, objective: res.data.prep.objective } : w)
    } catch (e: unknown) { setError(responseField(e, 'message') ?? 'Generation failed') }
    finally { setGeneratingPrep(false) }
  }

  const generateFollowUp = async () => {
    if (!notes.trim()) { setError('Add meeting notes before generating follow-up'); return }
    setGeneratingFollowUp(true)
    setError('')
    try {
      const res = await api.post(`/meetings/workspaces/${id}/generate-follow-up`, { notes })
      setFollowUpDraft(res.data.followUp)
      setWorkspace(w => w ? { ...w, followUpDraft: res.data.followUp.followUpEmail, summary: res.data.followUp.summary } : w)
      setActiveTab('follow-up')
    } catch (e: unknown) { setError(responseField(e, 'message') ?? 'Generation failed') }
    finally { setGeneratingFollowUp(false) }
  }

  const extractTasks = async () => {
    if (!notes.trim()) { setError('Add meeting notes before extracting tasks'); return }
    setExtractingTasks(true)
    setError('')
    try {
      await api.post(`/meetings/workspaces/${id}/extract-tasks`, { notes })
      await loadTasks()
      setActiveTab('tasks')
    } catch (e: unknown) { setError(responseField(e, 'message') ?? 'Extraction failed') }
    finally { setExtractingTasks(false) }
  }

  const saveNotes = async () => {
    setSavingNotes(true)
    await api.patch(`/meetings/workspaces/${id}/notes`, { notes })
    setSavingNotes(false)
    setNotesDirty(false)
  }

  const copyEmail = () => {
    const text = followUpDraft?.followUpEmail ?? workspace?.followUpDraft ?? ''
    navigator.clipboard.writeText(text)
    setCopied(true)
    setTimeout(() => setCopied(false), 2000)
  }

  const updateTaskStatus = async (taskId: number, status: string) => {
    await api.patch(`/meetings/tasks/${taskId}/status`, { status })
    setTasks(t => t.map(x => x.id === taskId ? { ...x, status } : x))
  }

  if (loading) return (
    <div className="mw-p32-flex-items-center">
      <div className="spinner" /><span>Loading workspace…</span>
    </div>
  )

  if (!workspace) return (
    <div className="mw-p32-text-center">
      <div className="mw-c-ef4444-mb12">{error || 'Workspace not found'}</div>
      <button className="btn btn-secondary" onClick={() => navigate('/calendar')}>← Back to Calendar</button>
    </div>
  )

  const prep = workspace.prepPack
  const displayFollowUp = followUpDraft ?? (workspace.followUpDraft ? { followUpEmail: workspace.followUpDraft, summary: workspace.summary ?? '', decisions: workspace.decisions, actions: workspace.actions, openQuestions: [], risks: workspace.risks, nextMeetingAgenda: '' } : null)

  return (
    <div className="mw-p-24px-maxw1000-m-0-auto">

      {/* Meeting header */}
      <div className="card mw-p-18px-22px-mb20">
        <div className="mw-flex-items-start-justify-between">
          <div className="mw-flex1">
            <h1 className="mw-m-0-0-6px" style={{ fontSize: 20, fontWeight: 700 }}>{workspace.eventTitle}</h1>
            <div className="mw-flex-gap14-fs13">
              {workspace.eventStart && (
                <span><PhosphorIcon className="bi bi-calendar3 mw-mr4" />
                  {new Date(workspace.eventStart).toLocaleDateString('en-US', { weekday: 'long', month: 'long', day: 'numeric' })}
                </span>
              )}
              {workspace.eventStart && workspace.eventEnd && (
                <span><PhosphorIcon className="bi bi-clock mw-mr4" />
                  {new Date(workspace.eventStart).toLocaleTimeString('en-US', { hour: 'numeric', minute: '2-digit' })}
                  {' — '}
                  {new Date(workspace.eventEnd).toLocaleTimeString('en-US', { hour: 'numeric', minute: '2-digit' })}
                </span>
              )}
              {workspace.attendees.length > 0 && (
                <span><PhosphorIcon className="bi bi-people mw-mr4" />{workspace.attendees.length} attendee{workspace.attendees.length !== 1 ? 's' : ''}</span>
              )}
            </div>
            {workspace.attendees.length > 0 && (
              <div className="mw-mt8-flex-wrap">
                {workspace.attendees.map((a, i) => (
                  <span className="mw-p-2px-8px" key={i} style={{ fontSize: 11, background: 'var(--bg-secondary)', border: '1px solid var(--border)', borderRadius: 12, color: 'var(--text-secondary)' }}>
                    {a.name || a.email}
                  </span>
                ))}
              </div>
            )}
          </div>
          {workspace.objective && (
            <div className="mw-fs12-c-text-muted-maxw260">
              <strong className="mw-c-text-secondary">Objective:</strong> {workspace.objective}
            </div>
          )}
        </div>
      </div>

      {error && (
        <div className="mw-p-10px-14px-bg-ef444410-bd-1px-sol">
          <PhosphorIcon className="bi bi-exclamation-circle" />{error}
          <button className="mw-ml-auto-bg-none-cur-pointer" onClick={() => setError('')} style={{ border: 'none' }}><PhosphorIcon className="bi bi-x" /></button>
        </div>
      )}

      {/* Action buttons */}
      <div className="mw-flex-gap8-mb16">
        <button className="btn btn-primary" style={{ fontSize: 12 }} onClick={generatePrep} disabled={generatingPrep}>
          {generatingPrep ? <><div className="spinner" style={{ width: 14, height: 14 }} />Generating…</> : <><PhosphorIcon className="bi bi-stars" />Generate Prep Pack</>}
        </button>
        <button className="btn btn-secondary" style={{ fontSize: 12 }} onClick={generateFollowUp} disabled={generatingFollowUp}>
          {generatingFollowUp ? <><div className="spinner" style={{ width: 14, height: 14 }} />Generating…</> : <><PhosphorIcon className="bi bi-envelope" />Generate Follow-up</>}
        </button>
        <button className="btn btn-secondary" style={{ fontSize: 12 }} onClick={extractTasks} disabled={extractingTasks}>
          {extractingTasks ? <><div className="spinner" style={{ width: 14, height: 14 }} />Extracting…</> : <><PhosphorIcon className="bi bi-check2-square" />Extract Tasks</>}
        </button>
      </div>

      {/* Tabs */}
      <div className="mw-flex-gap0-borderbottom-1px-solid-b">
        {([
          { key: 'prep', icon: 'bi-journal-text', label: 'Preparation' },
          { key: 'notes', icon: 'bi-pencil', label: 'Notes' },
          { key: 'follow-up', icon: 'bi-envelope', label: 'Follow-up' },
          { key: 'tasks', icon: 'bi-check2-square', label: `Tasks${tasks.length > 0 ? ` (${tasks.length})` : ''}` },
        ] as const).map(t => (
          <button className="mw-p-8px-16px-cur-pointer-bg-none" key={t.key} onClick={() => setActiveTab(t.key)} style={{ fontSize: 13, fontWeight: 600, border: 'none', borderBottom: activeTab === t.key ? '2px solid var(--primary)' : '2px solid transparent', color: activeTab === t.key ? 'var(--primary)' : 'var(--text-secondary)' }}>
            <PhosphorIcon className={`bi ${t.icon} mw-mr5`} />{t.label}
          </button>
        ))}
      </div>

      {/* ── Prep tab ── */}
      {activeTab === 'prep' && (
        <div className="mw-flex-column-gap16">
          {!prep && (
            <div className="card mw-p-32px-24px-text-center">
              <PhosphorIcon className="bi bi-journal-text mw-c-primary-mb12" style={{ fontSize: 36, display: 'block' }} />
              <div className="mw-fs15-fw600-mb8">No preparation pack yet</div>
              <div className="mw-fs13-c-text-secondary-mb16">Generate a prep pack to get talking points, questions, risks, and decisions needed.</div>
              <button className="btn btn-primary" onClick={generatePrep} disabled={generatingPrep}>
                {generatingPrep ? <><div className="spinner" />Generating…</> : <><PhosphorIcon className="bi bi-stars" />Generate Prep Pack</>}
              </button>
            </div>
          )}
          {prep && (
            <>
              {prep.objective && <PrepSection title="Meeting Objective" icon="bi-bullseye" content={prep.objective} />}
              {prep.agenda && <PrepSection title="Suggested Agenda" icon="bi-list-ol" content={prep.agenda} />}
              {prep.openingStatement && <PrepSection title="Opening Statement" icon="bi-chat-quote" content={prep.openingStatement} />}
              {prep.talkingPoints.length > 0 && <PrepList title="Talking Points" icon="bi-megaphone" items={prep.talkingPoints} />}
              {prep.questions.length > 0 && <PrepList title="Questions to Ask" icon="bi-question-circle" items={prep.questions} />}
              {prep.risks.length > 0 && <PrepList title="Risks to Raise" icon="bi-exclamation-triangle" items={prep.risks} color="#f59e0b" />}
              {prep.decisionsNeeded.length > 0 && <PrepList title="Decisions Needed" icon="bi-check-circle" items={prep.decisionsNeeded} color="var(--ig-purple)" />}
              {prep.closingStatement && <PrepSection title="Closing Statement" icon="bi-chat-right-quote" content={prep.closingStatement} />}
            </>
          )}
        </div>
      )}

      {/* ── Notes tab ── */}
      {activeTab === 'notes' && (
        <div className="mw-flex-column-gap12">
          <div className="mw-fs13-c-text-secondary">
            Enter rough notes, bullet points, or a transcript. The AI will generate a follow-up email and extract action items.
          </div>
          <textarea
            className="form-textarea mw-minheight280-lh1_7"
            style={{ fontSize: 14, fontFamily: 'inherit' }}
            placeholder="e.g. Kevin agreed API changes needed. Lee wants revised timeline by Friday. Need to confirm metadata JSON impact. Firm filtering should happen in Core."
            value={notes}
            onChange={e => { setNotes(e.target.value); setNotesDirty(true) }}
          />
          <div className="mw-flex-gap8-justify-end">
            {notesDirty && (
              <button className="btn btn-secondary" style={{ fontSize: 12 }} onClick={saveNotes} disabled={savingNotes}>
                {savingNotes ? <><div className="spinner" style={{ width: 14, height: 14 }} />Saving…</> : <><PhosphorIcon className="bi bi-floppy" />Save Notes</>}
              </button>
            )}
            <button className="btn btn-primary" style={{ fontSize: 12 }} onClick={generateFollowUp} disabled={generatingFollowUp || !notes.trim()}>
              {generatingFollowUp ? <><div className="spinner" style={{ width: 14, height: 14 }} />Generating…</> : <><PhosphorIcon className="bi bi-envelope" />Generate Follow-up</>}
            </button>
            <button className="btn btn-secondary" style={{ fontSize: 12 }} onClick={extractTasks} disabled={extractingTasks || !notes.trim()}>
              {extractingTasks ? <><div className="spinner" style={{ width: 14, height: 14 }} />Extracting…</> : <><PhosphorIcon className="bi bi-check2-square" />Extract Tasks</>}
            </button>
          </div>
        </div>
      )}

      {/* ── Follow-up tab ── */}
      {activeTab === 'follow-up' && (
        <div className="mw-flex-column-gap16">
          {!displayFollowUp && (
            <div className="card mw-p-32px-24px-text-center">
              <PhosphorIcon className="bi bi-envelope mw-c-primary-mb12" style={{ fontSize: 36, display: 'block' }} />
              <div className="mw-fs15-fw600-mb8">No follow-up generated yet</div>
              <div className="mw-fs13-c-text-secondary-mb16">Add meeting notes in the Notes tab, then generate a follow-up email and action items.</div>
              <button className="btn btn-secondary" onClick={() => setActiveTab('notes')}>Go to Notes →</button>
            </div>
          )}
          {displayFollowUp && (
            <>
              {displayFollowUp.summary && (
                <div className="card mw-p-14px-16px">
                  <div className="mw-fs12-fw700-c-text-muted">SUMMARY</div>
                  <p className="mw-fs13-c-text-secondary-m0">{displayFollowUp.summary}</p>
                </div>
              )}
              {displayFollowUp.decisions.length > 0 && <PrepList title="Decisions Made" icon="bi-check-all" items={displayFollowUp.decisions} color="#22c55e" />}
              {displayFollowUp.actions.length > 0 && (
                <div className="card mw-p-14px-16px">
                  <div className="mw-fs12-fw700-c-text-muted-2">ACTION ITEMS</div>
                  {displayFollowUp.actions.map((a, i) => (
                    <div className="mw-flex-items-start-gap8" key={i} style={{ borderBottom: i < displayFollowUp.actions.length - 1 ? '1px solid var(--border)' : 'none' }}>
                      <div className="mw-h6-r-50-mt6" style={{ width: 6, background: PRIORITY_COLOR[a.priority] ?? '#888' }} />
                      <div className="mw-flex1">
                        <div className="mw-fs13-fw600">{a.title}</div>
                        <div className="mw-fs11-c-text-muted">
                          {a.owner && <><PhosphorIcon className="bi bi-person mw-mr3" />{a.owner}</>}
                          {a.dueDate && <><PhosphorIcon className="bi bi-calendar3 mw-ml8-mr3" />Due: {a.dueDate}</>}
                        </div>
                      </div>
                      <span className="mw-p-2px-6px" style={{ fontSize: 10, background: `${PRIORITY_COLOR[a.priority] ?? '#888'}20`, color: PRIORITY_COLOR[a.priority] ?? '#888', borderRadius: 8, fontWeight: 600 }}>{a.priority}</span>
                    </div>
                  ))}
                </div>
              )}
              {displayFollowUp.openQuestions.length > 0 && <PrepList title="Open Questions" icon="bi-question-lg" items={displayFollowUp.openQuestions} />}
              {/* Follow-up email */}
              <div className="card mw-p-14px-16px">
                <div className="mw-flex-items-center-justify-between">
                  <div className="mw-fs12-fw700-c-text-muted-3">FOLLOW-UP EMAIL DRAFT</div>
                  <button className="btn btn-secondary mw-h26" style={{ fontSize: 11 }} onClick={copyEmail}>
                    {copied ? <><PhosphorIcon className="bi bi-check" />Copied!</> : <><PhosphorIcon className="bi bi-clipboard" />Copy</>}
                  </button>
                </div>
                <pre className="mw-fs12-lh1_7-ws-pre-wrap">
                  {displayFollowUp.followUpEmail}
                </pre>
              </div>
            </>
          )}
        </div>
      )}

      {/* ── Tasks tab ── */}
      {activeTab === 'tasks' && (
        <div className="mw-flex-column-gap10">
          {tasks.length === 0
            ? (
              <div className="card mw-p-32px-24px-text-center">
                <PhosphorIcon className="bi bi-check2-square mw-c-primary-mb12" style={{ fontSize: 36, display: 'block' }} />
                <div className="mw-fs14-fw600-mb8">No tasks yet</div>
                <div className="mw-fs13-c-text-secondary-mb16">Add meeting notes, then extract tasks automatically.</div>
                <button className="btn btn-secondary" onClick={() => setActiveTab('notes')}>Go to Notes →</button>
              </div>
            )
            : tasks.map(t => (
              <div key={t.id} className="card mw-p-12px-14px-flex-items-start">
                <button className="mw-h18-cur-pointer-flex" onClick={() => updateTaskStatus(t.id, t.status === 'done' ? 'open' : 'done')} style={{ width: 18, borderRadius: 4, border: '2px solid var(--border)', background: t.status === 'done' ? 'var(--primary)' : 'transparent' }}>
                  {t.status === 'done' && <PhosphorIcon className="bi bi-check mw-c-fff" style={{ fontSize: 11 }} />}
                </button>
                <div className="mw-flex1" style={{ textDecoration: t.status === 'done' ? 'line-through' : 'none', opacity: t.status === 'done' ? 0.55 : 1 }}>
                  <div className="mw-fs13-fw600-mb2">{t.title}</div>
                  <div className="mw-fs11-c-text-muted-flex">
                    {t.owner && <span><PhosphorIcon className="bi bi-person mw-mr2" />{t.owner}</span>}
                    {t.dueDate && <span><PhosphorIcon className="bi bi-calendar3 mw-mr2" />{t.dueDate}</span>}
                  </div>
                </div>
                <span className="mw-p-2px-6px" style={{ fontSize: 10, background: `${PRIORITY_COLOR[t.priority] ?? '#888'}20`, color: PRIORITY_COLOR[t.priority] ?? '#888', borderRadius: 8, fontWeight: 600 }}>{t.priority}</span>
              </div>
            ))
          }
        </div>
      )}
    </div>
  )
}

function PrepSection({ title, icon, content }: { title: string; icon: string; content: string }) {
  return (
    <div className="card mw-p-14px-16px">
      <div className="mw-fs12-fw700-c-text-muted-4">
        <PhosphorIcon className={`bi ${icon}`} />{title.toUpperCase()}
      </div>
      <p className="mw-fs13-c-text-secondary-m0-2">{content}</p>
    </div>
  )
}

function PrepList({ title, icon, items, color }: { title: string; icon: string; items: string[]; color?: string }) {
  return (
    <div className="card mw-p-14px-16px">
      <div className="mw-fs12-fw700-mb8" style={{ color: color ?? 'var(--text-muted)' }}>
        <PhosphorIcon className={`bi ${icon}`} />{title.toUpperCase()}
      </div>
      {items.map((item, i) => (
        <div className="mw-flex-gap8-fs13" key={i} style={{ marginBottom: i < items.length - 1 ? 8 : 0 }}>
          <span className="mw-flexshrink0" style={{ color: color ?? 'var(--primary)' }}>•</span>
          <span>{item}</span>
        </div>
      ))}
    </div>
  )
}
