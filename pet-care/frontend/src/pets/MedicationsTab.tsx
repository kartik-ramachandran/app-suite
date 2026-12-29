import { useEffect, useState, type FormEvent } from 'react'
import PhosphorIcon from '../components/PhosphorIcon'
import api from '../services/api'
import Dialog from '../home/Dialog'
import { apiError, intOrNull, textOrNull, todayIso } from '../home/homeUtils'
import { doseTimes, localStamp, nextDose, scheduleLabel } from './petLogic'
import type { MedSchedule, Medication, PetDetail } from './types'

interface TabProps { detail: PetDetail; onChanged: () => Promise<void>; onError: (m: string) => void }

function MedicationForm({ petId, med, onClose, onSaved }: { petId: number; med?: Medication; onClose: () => void; onSaved: () => void }) {
  const [name, setName] = useState(med?.name ?? '')
  const [dose, setDose] = useState(med?.dose ?? '')
  const [schedule, setSchedule] = useState<MedSchedule>(med?.schedule ?? 'daily')
  const [everyDays, setEveryDays] = useState(med?.everyDays != null ? String(med.everyDays) : '2')
  const [times, setTimes] = useState<string[]>(med ? doseTimes(med) : ['08:00'])
  const [start, setStart] = useState(med?.startDate ?? todayIso())
  const [end, setEnd] = useState(med?.endDate ?? '')
  const [notes, setNotes] = useState(med?.notes ?? '')
  const [saving, setSaving] = useState(false)
  const [error, setError] = useState('')

  const pickSchedule = (s: MedSchedule) => {
    setSchedule(s)
    if (s === 'twice-daily' && times.length < 2) setTimes(['08:00', '20:00'])
    if ((s === 'daily' || s === 'every-n-days') && times.length > 1) setTimes([times[0]])
  }
  const slots = schedule === 'twice-daily' ? 2 : schedule === 'custom' ? times.length : 1

  const submit = async (e: FormEvent) => {
    e.preventDefault()
    setSaving(true); setError('')
    const body = { name: name.trim(), dose: textOrNull(dose), schedule, everyDays: schedule === 'every-n-days' ? intOrNull(everyDays) : null, times: times.slice(0, slots), startDate: start, endDate: textOrNull(end), notes: textOrNull(notes) }
    try {
      if (med) await api.put(`/pets/medications/${med.id}`, body)
      else await api.post(`/pets/${petId}/medications`, body)
      onSaved()
    } catch (err) { setError(apiError(err, "Couldn't save the medication.")) }
    finally { setSaving(false) }
  }

  return (
    <Dialog title={med ? 'Edit medication' : 'Add a medication'} onClose={onClose}>
      {error && <div className="hx-alert hx-alert-error" role="alert">{error}</div>}
      <form className="hx-form" onSubmit={submit}>
        <div className="hx-field"><label htmlFor="md-name">Medication</label><input id="md-name" required value={name} onChange={e => setName(e.target.value)} maxLength={120} /></div>
        <div className="hx-field"><label htmlFor="md-dose">Dose</label><input id="md-dose" value={dose} onChange={e => setDose(e.target.value)} maxLength={120} placeholder="As prescribed, e.g. 1 tablet" /></div>
        <div className="hx-field"><label htmlFor="md-sched">How often</label>
          <select id="md-sched" value={schedule} onChange={e => pickSchedule(e.target.value as MedSchedule)}>
            <option value="daily">Once a day</option><option value="twice-daily">Twice a day</option><option value="every-n-days">Every few days</option><option value="custom">At set times</option>
          </select>
        </div>
        {schedule === 'every-n-days' && <div className="hx-field"><label htmlFor="md-every">Every (days)</label><input id="md-every" inputMode="numeric" value={everyDays} onChange={e => setEveryDays(e.target.value)} /></div>}
        <div className="hx-field wide">
          <span className="hx-label">Time{slots > 1 ? 's' : ''} of day</span>
          <div className="hx-inline">
            {times.slice(0, slots).map((t, i) => (
              <span key={i} className="hx-inline" style={{ alignItems: 'center' }}>
                <input type="time" aria-label={`Dose time ${i + 1}`} value={t} onChange={e => setTimes(list => list.map((x, j) => (j === i ? e.target.value : x)))} style={{ width: 130 }} />
                {schedule === 'custom' && times.length > 1 && (
                  <button type="button" className="hx-icon-btn danger" aria-label={`Remove time ${i + 1}`} onClick={() => setTimes(list => list.filter((_, j) => j !== i))}><PhosphorIcon className="bi bi-x-lg" /></button>
                )}
              </span>
            ))}
            {schedule === 'custom' && times.length < 12 && <button type="button" className="hx-btn" onClick={() => setTimes(list => [...list, '12:00'])}><PhosphorIcon className="bi bi-plus-lg" /> Add time</button>}
          </div>
        </div>
        <div className="hx-field"><label htmlFor="md-start">Start</label><input id="md-start" type="date" required value={start} onChange={e => setStart(e.target.value)} /></div>
        <div className="hx-field"><label htmlFor="md-end">End (leave empty if ongoing)</label><input id="md-end" type="date" value={end} onChange={e => setEnd(e.target.value)} /></div>
        <div className="hx-field wide"><label htmlFor="md-notes">Notes</label><input id="md-notes" value={notes} onChange={e => setNotes(e.target.value)} maxLength={1000} placeholder="e.g. with food" /></div>
        <div className="hx-form-actions">
          <button type="button" className="hx-btn" onClick={onClose}>Cancel</button>
          <button type="submit" className="hx-btn hx-btn-primary" disabled={saving}>{saving ? 'Saving…' : 'Save'}</button>
        </div>
      </form>
    </Dialog>
  )
}

const pretty = (stamp: string) => stamp.replace('T', ' ')

export default function MedicationsTab({ detail, onChanged, onError }: TabProps) {
  const [form, setForm] = useState<{ med?: Medication } | null>(null)
  const [now, setNow] = useState(() => localStamp())
  useEffect(() => { const t = window.setInterval(() => setNow(localStamp()), 60_000); return () => window.clearInterval(t) }, [])

  const give = async (m: Medication) => {
    try { await api.post(`/pets/medications/${m.id}/doses`, { givenAt: localStamp() }); setNow(localStamp()); await onChanged() }
    catch (e) { onError(apiError(e, "Couldn't log the dose.")) }
  }
  const undo = async (doseId: number) => {
    try { await api.delete(`/pets/doses/${doseId}`); await onChanged() }
    catch (e) { onError(apiError(e, "Couldn't remove the dose.")) }
  }
  const remove = async (m: Medication) => {
    if (!window.confirm(`Delete ${m.name} and its dose log?`)) return
    try { await api.delete(`/pets/medications/${m.id}`); await onChanged() }
    catch (e) { onError(apiError(e, "Couldn't delete.")) }
  }

  const today = todayIso()
  const active = detail.medications.filter(m => !m.endDate || m.endDate >= today)
  const finished = detail.medications.filter(m => m.endDate && m.endDate < today)

  const card = (m: Medication) => {
    const last = m.doses[0]?.givenAt ?? null
    const next = nextDose(m, last, now)
    return (
      <li key={m.id} className={`hx-row ${next?.overdue ? 'overdue' : ''}`}>
        <div className="hx-row-main">
          <strong>{m.name}{m.dose ? ` · ${m.dose}` : ''}</strong>
          <span className="hx-muted">{scheduleLabel(m)} · from {m.startDate}{m.endDate ? ` to ${m.endDate}` : ', ongoing'}{m.notes ? ` · ${m.notes}` : ''}</span>
          <span className="hx-muted">
            {next ? <>Next dose <strong>{pretty(next.at)}</strong>{next.overdue ? ' (due now)' : ''}</> : 'Course finished'}
            {last ? ` · last given ${pretty(last)}` : ''}
          </span>
          {m.doses.length > 0 && (
            <details>
              <summary className="hx-muted hx-small" style={{ cursor: 'pointer', minHeight: 32 }}>Dose log ({m.doses.length})</summary>
              <ul className="hx-list" style={{ marginTop: 6 }}>
                {m.doses.map(d => (
                  <li key={d.id} className="hx-inline" style={{ alignItems: 'center' }}>
                    <span className="hx-small">{d.givenAt ? pretty(d.givenAt) : ''}</span>
                    <button type="button" className="hx-btn hx-btn-small" aria-label={`Remove dose at ${d.givenAt}`} onClick={() => undo(d.id)}>Undo</button>
                  </li>
                ))}
              </ul>
            </details>
          )}
        </div>
        <div className="hx-row-actions">
          {next && <button type="button" className="hx-btn hx-btn-primary hx-btn-small" onClick={() => give(m)}><PhosphorIcon className="bi bi-check2-circle" /> Given</button>}
          <button type="button" className="hx-icon-btn" aria-label={`Edit ${m.name}`} onClick={() => setForm({ med: m })}><PhosphorIcon className="bi bi-pencil" /></button>
          <button type="button" className="hx-icon-btn danger" aria-label={`Delete ${m.name}`} onClick={() => remove(m)}><PhosphorIcon className="bi bi-trash" /></button>
        </div>
      </li>
    )
  }

  return (
    <>
      <div className="hx-section-title">
        <h2>Medications</h2>
        <button type="button" className="hx-btn hx-btn-primary" onClick={() => setForm({})}><PhosphorIcon className="bi bi-plus-lg" /> Add medication</button>
      </div>
      <p className="hx-muted hx-small">Give medicines only as your vet prescribed. This tracks the schedule; it doesn't advise on doses.</p>
      {detail.medications.length === 0 ? <p className="hx-muted">No medications.</p> : (
        <>
          {active.length > 0 && <ul className="hx-list">{active.map(card)}</ul>}
          {finished.length > 0 && <><h3 className="hx-section-title" style={{ fontSize: '0.95rem' }}>Finished courses</h3><ul className="hx-list">{finished.map(card)}</ul></>}
        </>
      )}
      {form && <MedicationForm petId={detail.pet.id} med={form.med} onClose={() => setForm(null)} onSaved={() => { setForm(null); void onChanged() }} />}
    </>
  )
}
