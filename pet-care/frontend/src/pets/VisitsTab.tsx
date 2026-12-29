import { useState, type FormEvent } from 'react'
import PhosphorIcon from '../components/PhosphorIcon'
import SnapButton from '../components/SnapButton'
import api from '../services/api'
import { compressImage } from '../utils/imageCompress'
import AuthImage from '../components/AuthImage'
import Dialog from '../home/Dialog'
import PhotoField from '../home/PhotoField'
import { apiError, formatMoney, numOrNull, textOrNull, todayIso } from '../home/homeUtils'
import { KIND_LABEL, type PetDetail, type VetRecordScan, type Visit } from './types'
import { postPhoto } from '../services/aiStatus'

interface TabProps { detail: PetDetail; onChanged: () => Promise<void>; onError: (m: string) => void }

type Fields = Record<'visitDate' | 'reason' | 'diagnosis' | 'cost' | 'currency' | 'notes', string>
const s = (v: string | number | null | undefined) => (v == null ? '' : String(v))

function VisitForm({ petId, visit, onClose, onSaved }: { petId: number; visit?: Visit; onClose: () => void; onSaved: () => void }) {
  const [f, setF] = useState<Fields>({
    visitDate: s(visit?.visitDate) || todayIso(), reason: s(visit?.reason), diagnosis: s(visit?.diagnosis),
    cost: s(visit?.cost), currency: s(visit?.currency), notes: s(visit?.notes),
  })
  const [suggested, setSuggested] = useState<Set<string>>(new Set())
  const [found, setFound] = useState<(VetRecordScan['treatments'][number] & { add: boolean })[]>([])
  const [photo, setPhoto] = useState<string | null>(null)
  const [removePhoto, setRemovePhoto] = useState(false)
  const [scanning, setScanning] = useState(false)
  const [saving, setSaving] = useState(false)
  const [error, setError] = useState('')
  const set = (k: keyof Fields) => (e: { target: { value: string } }) => setF(x => ({ ...x, [k]: e.target.value }))
  const cls = (k: keyof Fields, extra = '') => `hx-field ${extra} ${suggested.has(k) ? 'suggested' : ''}`.trim()

  const scan = async (files: FileList | null) => {
    const file = files?.[0]
    if (!file) return
    setScanning(true); setError('')
    try {
      const imageData = await compressImage(file)
      const data = await postPhoto<unknown>('/pets/scan', { imageData })
      const r = data as VetRecordScan
      const next = { ...f }
      const changed = new Set<string>()
      const put = (k: keyof Fields, v: string | number | null) => { if (v != null && String(v) !== '') { next[k] = String(v); changed.add(k) } }
      put('visitDate', r.visitDate); put('reason', r.reason); put('diagnosis', r.diagnosis); put('cost', r.cost); put('currency', r.currency)
      put('notes', [r.clinic, r.notes].filter(Boolean).join(' · ') || null)
      setF(next); setSuggested(changed); setPhoto(imageData)
      setFound(r.treatments.map(t => ({ ...t, add: !!t.dateGiven })))
    } catch (e) { setError(apiError(e, "Couldn't read that record.")) }
    finally { setScanning(false) }
  }

  const submit = async (e: FormEvent) => {
    e.preventDefault()
    setSaving(true); setError('')
    const body = {
      visitDate: f.visitDate, reason: textOrNull(f.reason), diagnosis: textOrNull(f.diagnosis), cost: numOrNull(f.cost),
      currency: textOrNull(f.currency)?.toUpperCase() ?? null, notes: textOrNull(f.notes), imageData: photo, removeImage: removePhoto,
    }
    try {
      if (visit) await api.put(`/pets/visits/${visit.id}`, body)
      else await api.post(`/pets/${petId}/visits`, body)
      for (const t of found.filter(t => t.add && t.dateGiven))
        await api.post(`/pets/${petId}/treatments`, { kind: t.kind, name: t.name, dateGiven: t.dateGiven, nextDue: t.nextDue, intervalValue: null, intervalUnit: 'months' })
      onSaved()
    } catch (err) { setError(apiError(err, "Couldn't save the visit.")) }
    finally { setSaving(false) }
  }

  return (
    <Dialog title={visit ? 'Edit vet visit' : 'Log a vet visit'} onClose={onClose}>
      <div className="hx-inline" style={{ marginBottom: 12 }}>
        <SnapButton onPick={scan} busy={scanning} label="Fill from a vet record" icon="bi-upc-scan"
          hint="An invoice, visit summary or vaccination certificate. The AI only copies what's written; check everything before saving." />
      </div>
      {suggested.size > 0 && <div className="hx-alert hx-alert-info" role="status">Highlighted fields were copied from your photo. Check them before saving.</div>}
      {error && <div className="hx-alert hx-alert-error" role="alert">{error}</div>}
      <form className="hx-form" onSubmit={submit}>
        <div className={cls('visitDate')}><label htmlFor="vv-date">Date</label><input id="vv-date" type="date" required value={f.visitDate} onChange={set('visitDate')} /></div>
        <div className={cls('cost')}><label htmlFor="vv-cost">Cost</label><input id="vv-cost" inputMode="decimal" value={f.cost} onChange={set('cost')} /></div>
        <div className={cls('currency')}><label htmlFor="vv-cur">Currency</label><input id="vv-cur" value={f.currency} onChange={set('currency')} maxLength={3} placeholder="NZD" /></div>
        <div className={cls('reason', 'wide')}><label htmlFor="vv-reason">Reason</label><input id="vv-reason" value={f.reason} onChange={set('reason')} maxLength={300} /></div>
        <div className={cls('diagnosis', 'wide')}><label htmlFor="vv-diag">Diagnosis (as the vet wrote it)</label><textarea id="vv-diag" value={f.diagnosis} onChange={set('diagnosis')} maxLength={1000} /></div>
        <div className={cls('notes', 'wide')}><label htmlFor="vv-notes">Notes</label><textarea id="vv-notes" value={f.notes} onChange={set('notes')} maxLength={2000} /></div>
        {found.length > 0 && (
          <fieldset className="hx-field wide" style={{ border: 0, padding: 0, margin: 0 }}>
            <legend className="hx-label">Treatments on this record: tick to add them to Health</legend>
            {found.map((t, i) => (
              <label key={i} className="hx-check">
                <input type="checkbox" checked={t.add} disabled={!t.dateGiven} onChange={e => setFound(list => list.map((x, j) => (j === i ? { ...x, add: e.target.checked } : x)))} />
                {t.name} · {KIND_LABEL[t.kind]} · {t.dateGiven ? `given ${t.dateGiven}` : 'no date shown'}{t.nextDue ? ` · next ${t.nextDue}` : ''}
              </label>
            ))}
          </fieldset>
        )}
        <PhotoField label="Document photo" value={photo} existingUrl={visit && !removePhoto ? visit.imageUrl : null} onChange={setPhoto} onRemoveExisting={() => setRemovePhoto(true)} />
        <div className="hx-form-actions">
          <button type="button" className="hx-btn" onClick={onClose}>Cancel</button>
          <button type="submit" className="hx-btn hx-btn-primary" disabled={saving}>{saving ? 'Saving…' : 'Save visit'}</button>
        </div>
      </form>
    </Dialog>
  )
}

export default function VisitsTab({ detail, onChanged, onError }: TabProps) {
  const [form, setForm] = useState<{ visit?: Visit } | null>(null)

  const remove = async (v: Visit) => {
    if (!window.confirm(`Delete the visit on ${v.visitDate}?`)) return
    try { await api.delete(`/pets/visits/${v.id}`); await onChanged() }
    catch (e) { onError(apiError(e, "Couldn't delete.")) }
  }

  return (
    <>
      <div className="hx-section-title">
        <h2>Vet visits</h2>
        <button type="button" className="hx-btn hx-btn-primary" onClick={() => setForm({})}><PhosphorIcon className="bi bi-plus-lg" /> Log a visit</button>
      </div>
      {detail.visits.length === 0 ? <p className="hx-muted">No visits logged yet. After a year without one you'll get a checkup reminder.</p> : (
        <ul className="hx-list">
          {detail.visits.map(v => (
            <li key={v.id} className="hx-row">
              {v.imageUrl && <AuthImage className="hx-thumb" src={v.imageUrl} alt={`Document from ${v.visitDate}`} link />}
              <div className="hx-row-main">
                <strong>{v.visitDate}{v.reason ? ` · ${v.reason}` : ''}</strong>
                {v.diagnosis && <span className="hx-muted">{v.diagnosis}</span>}
                <span className="hx-muted">{[formatMoney(v.cost, v.currency), v.notes].filter(Boolean).join(' · ')}</span>
              </div>
              <div className="hx-row-actions">
                <button type="button" className="hx-icon-btn" aria-label={`Edit visit on ${v.visitDate}`} onClick={() => setForm({ visit: v })}><PhosphorIcon className="bi bi-pencil" /></button>
                <button type="button" className="hx-icon-btn danger" aria-label={`Delete visit on ${v.visitDate}`} onClick={() => remove(v)}><PhosphorIcon className="bi bi-trash" /></button>
              </div>
            </li>
          ))}
        </ul>
      )}
      {form && <VisitForm petId={detail.pet.id} visit={form.visit} onClose={() => setForm(null)} onSaved={() => { setForm(null); void onChanged() }} />}
    </>
  )
}
