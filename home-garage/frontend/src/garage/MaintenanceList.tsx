import { useCallback, useEffect, useState } from 'react'
import PhosphorIcon from '../components/PhosphorIcon'
import api from '../services/api'
import { apiError, urgencyOf, whenLabel } from '../home/homeUtils'
import TaskForm from './TaskForm'
import type { MaintenanceTask, TaskSuggestion } from './types'

/** Repeating home jobs, soonest first, with one-click suggestions and "mark done". */
export default function MaintenanceList() {
  const [tasks, setTasks] = useState<MaintenanceTask[]>([])
  const [suggestions, setSuggestions] = useState<TaskSuggestion[]>([])
  const [loading, setLoading] = useState(true)
  const [error, setError] = useState('')
  const [notice, setNotice] = useState('')
  const [editing, setEditing] = useState<MaintenanceTask | 'new' | null>(null)

  const load = useCallback(async () => {
    try {
      const [t, s] = await Promise.all([api.get('/home-log/tasks'), api.get('/home-log/tasks/suggestions')])
      setTasks(t.data as MaintenanceTask[]); setSuggestions(s.data as TaskSuggestion[]); setError('')
    } catch (e) { setError(apiError(e, "Couldn't load your maintenance tasks.")) }
    finally { setLoading(false) }
  }, [])
  useEffect(() => { void Promise.resolve().then(load) }, [load])

  const addSuggestion = async (s: TaskSuggestion) => {
    try { await api.post('/home-log/tasks', { name: s.name, everyMonths: s.everyMonths, notes: s.notes || null }); setNotice(`Added "${s.name}".`); await load() }
    catch (e) { setError(apiError(e, "Couldn't add that task.")) }
  }

  const markDone = async (t: MaintenanceTask) => {
    try {
      const { data } = await api.post(`/home-log/tasks/${t.id}/done`, {})
      const next = (data as MaintenanceTask | null)?.nextDue
      setNotice(`Marked "${t.name}" done${next ? `. Next due ${next}.` : '.'}`)
      await load()
    } catch (e) { setError(apiError(e, "Couldn't mark it done.")) }
  }

  const remove = async (t: MaintenanceTask) => {
    if (!window.confirm(`Delete "${t.name}"?`)) return
    try { await api.delete(`/home-log/tasks/${t.id}`); await load() }
    catch (e) { setError(apiError(e, "Couldn't delete the task.")) }
  }

  return (
    <section aria-label="Home maintenance">
      <div className="hx-toolbar">
        <span className="hx-muted">{tasks.filter(t => t.overdue).length} overdue · {tasks.length} task{tasks.length === 1 ? '' : 's'}</span>
        <button type="button" className="hx-btn hx-btn-primary" onClick={() => setEditing('new')}><PhosphorIcon className="bi bi-plus-lg" /> Add task</button>
      </div>
      {error && <div className="hx-alert hx-alert-error" role="alert">{error}<button type="button" className="hx-btn hx-btn-small" onClick={() => setError('')}>Dismiss</button></div>}
      {notice && <div className="hx-alert hx-alert-ok" role="status">{notice}<button type="button" className="hx-btn hx-btn-small" onClick={() => setNotice('')}>Dismiss</button></div>}

      {suggestions.length > 0 && (
        <div className="hx-card">
          <h3><PhosphorIcon className="bi bi-lightbulb" /> Common jobs</h3>
          <div className="hx-chips">
            {suggestions.map(s => (
              <button type="button" key={s.name} className="hx-chip" onClick={() => addSuggestion(s)}>
                <PhosphorIcon className="bi bi-plus-lg" /> {s.name} <span className="hx-muted">every {s.everyMonths} mo</span>
              </button>
            ))}
          </div>
        </div>
      )}

      {loading ? <div className="hx-loading"><span className="hx-spin" /> Loading…</div>
        : tasks.length === 0 ? (
          <div className="hx-empty"><PhosphorIcon className="bi bi-tools" /><p>No maintenance tasks yet. Add one of the common jobs above or your own.</p></div>
        ) : (
          <ul className="hx-list">
            {tasks.map(t => {
              const u = urgencyOf(t.daysAway)
              return (
                <li key={t.id} className={`hx-row ${u === 'ok' ? '' : u}`}>
                  <div className="hx-row-main">
                    <strong>{t.name}</strong>
                    <span className="hx-muted">
                      {[t.everyMonths ? `Every ${t.everyMonths} month${t.everyMonths === 1 ? '' : 's'}` : 'One-off', t.lastDone && `last done ${t.lastDone}`, t.nextDue && `next due ${t.nextDue}`].filter(Boolean).join(' · ')}
                    </span>
                    {t.notes && <span className="hx-muted hx-small">{t.notes}</span>}
                  </div>
                  {t.daysAway != null && <span className={`hx-badge ${u}`}>{whenLabel(t.daysAway)}</span>}
                  <div className="hx-row-actions">
                    <button type="button" className="hx-btn hx-btn-small" onClick={() => markDone(t)}><PhosphorIcon className="bi bi-check2-circle" /> Mark done</button>
                    <button type="button" className="hx-icon-btn" aria-label={`Edit ${t.name}`} onClick={() => setEditing(t)}><PhosphorIcon className="bi bi-pencil" /></button>
                    <button type="button" className="hx-icon-btn danger" aria-label={`Delete ${t.name}`} onClick={() => remove(t)}><PhosphorIcon className="bi bi-trash" /></button>
                  </div>
                </li>
              )
            })}
          </ul>
        )}

      {editing && <TaskForm task={editing === 'new' ? undefined : editing} onClose={() => setEditing(null)} onSaved={() => { setEditing(null); void load() }} />}
    </section>
  )
}
