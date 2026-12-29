import { useState, type FormEvent } from 'react'
import api from '../services/api'
import Dialog from '../home/Dialog'
import { apiError, intOrNull, textOrNull } from '../home/homeUtils'
import type { MaintenanceTask } from './types'

interface Props {
  task?: MaintenanceTask
  onClose: () => void
  onSaved: () => void
}

export default function TaskForm({ task, onClose, onSaved }: Props) {
  const [name, setName] = useState(task?.name ?? '')
  const [every, setEvery] = useState(task?.everyMonths != null ? String(task.everyMonths) : '6')
  const [lastDone, setLastDone] = useState(task?.lastDone ?? '')
  const [nextDue, setNextDue] = useState(task?.nextDue ?? '')
  const [notes, setNotes] = useState(task?.notes ?? '')
  const [saving, setSaving] = useState(false)
  const [error, setError] = useState('')

  const submit = async (e: FormEvent) => {
    e.preventDefault()
    setSaving(true); setError('')
    const body = { name: name.trim(), everyMonths: intOrNull(every), lastDone: textOrNull(lastDone), nextDue: textOrNull(nextDue), notes: textOrNull(notes) }
    try {
      if (task) await api.put(`/home-log/tasks/${task.id}`, body)
      else await api.post('/home-log/tasks', body)
      onSaved()
    } catch (err) { setError(apiError(err, "Couldn't save the task.")) }
    finally { setSaving(false) }
  }

  return (
    <Dialog title={task ? 'Edit task' : 'Add a maintenance task'} onClose={onClose}>
      {error && <div className="hx-alert hx-alert-error" role="alert">{error}</div>}
      <form className="hx-form" onSubmit={submit}>
        <div className="hx-field wide"><label htmlFor="tf-name">Task</label><input id="tf-name" required value={name} onChange={e => setName(e.target.value)} maxLength={120} /></div>
        <div className="hx-field"><label htmlFor="tf-every">Repeat every (months)</label><input id="tf-every" inputMode="numeric" value={every} onChange={e => setEvery(e.target.value)} /></div>
        <div className="hx-field"><label htmlFor="tf-last">Last done</label><input id="tf-last" type="date" value={lastDone} onChange={e => setLastDone(e.target.value)} /></div>
        <div className="hx-field">
          <label htmlFor="tf-next">Next due</label><input id="tf-next" type="date" value={nextDue} onChange={e => setNextDue(e.target.value)} />
          <span className="hx-hint">Leave empty to work it out from the last time it was done.</span>
        </div>
        <div className="hx-field wide"><label htmlFor="tf-notes">Notes</label><textarea id="tf-notes" value={notes} onChange={e => setNotes(e.target.value)} maxLength={2000} /></div>
        <div className="hx-form-actions">
          <button type="button" className="hx-btn" onClick={onClose}>Cancel</button>
          <button type="submit" className="hx-btn hx-btn-primary" disabled={saving}>{saving ? 'Saving…' : 'Save task'}</button>
        </div>
      </form>
    </Dialog>
  )
}
