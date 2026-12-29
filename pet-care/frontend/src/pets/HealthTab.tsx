import { useState, type FormEvent } from 'react'
import PhosphorIcon from '../components/PhosphorIcon'
import api from '../services/api'
import Dialog from '../home/Dialog'
import { apiError, daysUntil, intOrNull, textOrNull, todayIso, urgencyOf, whenLabel } from '../home/homeUtils'
import { latestTreatments, treatmentNextDue } from './petLogic'
import { KIND_LABEL, type IntervalUnit, type PetDetail, type Treatment, type TreatmentKind } from './types'

interface TabProps { detail: PetDetail; onChanged: () => Promise<void>; onError: (m: string) => void }

/** Common intervals, as a starting point the user can change. */
const DEFAULTS: Record<TreatmentKind, [number, IntervalUnit]> = { vaccine: [1, 'years'], flea: [1, 'months'], worming: [3, 'months'], other: [6, 'months'] }

export function TreatmentForm({ petId, treatment, preset, onClose, onSaved }: {
  petId: number; treatment?: Treatment; preset?: Partial<Treatment>; onClose: () => void; onSaved: () => void
}) {
  const start = { ...preset, ...treatment }
  const [kind, setKind] = useState<TreatmentKind>(start.kind ?? 'vaccine')
  const [name, setName] = useState(start.name ?? '')
  const [given, setGiven] = useState(start.dateGiven ?? todayIso())
  const [value, setValue] = useState(String(start.intervalValue ?? DEFAULTS[start.kind ?? 'vaccine'][0]))
  const [unit, setUnit] = useState<IntervalUnit>(start.intervalUnit ?? DEFAULTS[start.kind ?? 'vaccine'][1])
  const [override, setOverride] = useState(treatment ? (treatment.nextDue ?? '') : (preset?.nextDue ?? ''))
  const [notes, setNotes] = useState(start.notes ?? '')
  const [saving, setSaving] = useState(false)
  const [error, setError] = useState('')
  const computed = treatmentNextDue(given, intOrNull(value), unit)

  const pickKind = (k: TreatmentKind) => {
    setKind(k)
    if (!treatment) { setValue(String(DEFAULTS[k][0])); setUnit(DEFAULTS[k][1]) }
  }

  const submit = async (e: FormEvent) => {
    e.preventDefault()
    setSaving(true); setError('')
    const body = { kind, name: name.trim(), dateGiven: given, intervalValue: intOrNull(value), intervalUnit: unit, nextDue: textOrNull(override), notes: textOrNull(notes) }
    try {
      if (treatment) await api.put(`/pets/treatments/${treatment.id}`, body)
      else await api.post(`/pets/${petId}/treatments`, body)
      onSaved()
    } catch (err) { setError(apiError(err, "Couldn't save.")) }
    finally { setSaving(false) }
  }

  return (
    <Dialog title={treatment ? 'Edit treatment' : 'Log a vaccination or treatment'} onClose={onClose}>
      {error && <div className="hx-alert hx-alert-error" role="alert">{error}</div>}
      <form className="hx-form" onSubmit={submit}>
        <div className="hx-field"><label htmlFor="tr-kind">Type</label>
          <select id="tr-kind" value={kind} onChange={e => pickKind(e.target.value as TreatmentKind)}>
            {(Object.keys(KIND_LABEL) as TreatmentKind[]).map(k => <option key={k} value={k}>{KIND_LABEL[k]}</option>)}
          </select>
        </div>
        <div className="hx-field"><label htmlFor="tr-name">Name</label><input id="tr-name" required value={name} onChange={e => setName(e.target.value)} maxLength={120} placeholder="e.g. C5 vaccine" /></div>
        <div className="hx-field"><label htmlFor="tr-given">Date given</label><input id="tr-given" type="date" required value={given} onChange={e => setGiven(e.target.value)} /></div>
        <div className="hx-field"><label htmlFor="tr-every">Repeat every</label>
          <div className="hx-inline">
            <input id="tr-every" inputMode="numeric" value={value} onChange={e => setValue(e.target.value)} style={{ width: 80 }} />
            <select aria-label="Interval unit" value={unit} onChange={e => setUnit(e.target.value as IntervalUnit)} style={{ width: 'auto', flex: 1 }}>
              <option value="days">days</option><option value="weeks">weeks</option><option value="months">months</option><option value="years">years</option>
            </select>
          </div>
          <span className="hx-hint">Use what your vet recommends.</span>
        </div>
        <div className="hx-field"><label htmlFor="tr-next">Next due</label><input id="tr-next" type="date" value={override} onChange={e => setOverride(e.target.value)} />
          <span className="hx-hint">{override ? 'Set by you.' : computed ? `Works out as ${computed}.` : 'Set an interval to work it out.'}</span>
        </div>
        <div className="hx-field wide"><label htmlFor="tr-notes">Batch number or notes</label><input id="tr-notes" value={notes} onChange={e => setNotes(e.target.value)} maxLength={1000} /></div>
        <div className="hx-form-actions">
          <button type="button" className="hx-btn" onClick={onClose}>Cancel</button>
          <button type="submit" className="hx-btn hx-btn-primary" disabled={saving}>{saving ? 'Saving…' : 'Save'}</button>
        </div>
      </form>
    </Dialog>
  )
}

export default function HealthTab({ detail, onChanged, onError }: TabProps) {
  const [form, setForm] = useState<{ treatment?: Treatment; preset?: Partial<Treatment> } | null>(null)
  const latest = latestTreatments(detail.treatments)
  const history = detail.treatments.filter(t => !latest.includes(t))

  const remove = async (t: Treatment) => {
    if (!window.confirm(`Delete the ${t.name} record from ${t.dateGiven}?`)) return
    try { await api.delete(`/pets/treatments/${t.id}`); await onChanged() }
    catch (e) { onError(apiError(e, "Couldn't delete.")) }
  }

  const row = (t: Treatment, current: boolean) => {
    const days = current ? daysUntil(t.nextDue) : null
    const u = urgencyOf(days)
    return (
      <li key={t.id} className={`hx-row ${current && u !== 'ok' ? u : ''}`}>
        <div className="hx-row-main">
          <strong>{t.name} <span className="hx-muted hx-small">{KIND_LABEL[t.kind] ?? t.kind}</span></strong>
          <span className="hx-muted">Given {t.dateGiven}{t.nextDue ? ` · next due ${t.nextDue}` : ''}{t.notes ? ` · ${t.notes}` : ''}</span>
        </div>
        {current && days != null && <span className={`hx-badge ${u}`}>{whenLabel(days)}</span>}
        <div className="hx-row-actions">
          {current && <button type="button" className="hx-btn hx-btn-small" onClick={() => setForm({ preset: { kind: t.kind, name: t.name, intervalValue: t.intervalValue, intervalUnit: t.intervalUnit, dateGiven: todayIso() } })}>
            <PhosphorIcon className="bi bi-check2-circle" /> Given again</button>}
          <button type="button" className="hx-icon-btn" aria-label={`Edit ${t.name} from ${t.dateGiven}`} onClick={() => setForm({ treatment: t })}><PhosphorIcon className="bi bi-pencil" /></button>
          <button type="button" className="hx-icon-btn danger" aria-label={`Delete ${t.name} from ${t.dateGiven}`} onClick={() => remove(t)}><PhosphorIcon className="bi bi-trash" /></button>
        </div>
      </li>
    )
  }

  return (
    <>
      <div className="hx-section-title">
        <h2>Vaccinations and treatments</h2>
        <button type="button" className="hx-btn hx-btn-primary" onClick={() => setForm({})}><PhosphorIcon className="bi bi-plus-lg" /> Log one</button>
      </div>
      {latest.length === 0 ? <p className="hx-muted">Nothing logged yet. Add vaccinations, flea and worming treatments to get reminders when they're due.</p>
        : <ul className="hx-list">{latest.map(t => row(t, true))}</ul>}
      {history.length > 0 && (
        <>
          <h3 className="hx-section-title" style={{ fontSize: '0.95rem' }}>Earlier doses</h3>
          <ul className="hx-list">{history.map(t => row(t, false))}</ul>
        </>
      )}
      {form && <TreatmentForm petId={detail.pet.id} treatment={form.treatment} preset={form.preset} onClose={() => setForm(null)} onSaved={() => { setForm(null); void onChanged() }} />}
    </>
  )
}
