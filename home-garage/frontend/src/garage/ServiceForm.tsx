import { useState, type FormEvent } from 'react'
import api from '../services/api'
import Dialog from '../home/Dialog'
import PhotoField from '../home/PhotoField'
import { apiError, intOrNull, numOrNull, textOrNull, todayIso } from '../home/homeUtils'
import ScanButton from './ScanButton'
import type { DocumentScan, ServiceRecord } from './types'

interface Props {
  vehicleId: number
  unit: string
  record?: ServiceRecord
  scan?: { scan: DocumentScan; imageData: string } | null
  onClose: () => void
  onSaved: () => void
}

type Fields = Record<'serviceDate' | 'odometer' | 'workDone' | 'cost' | 'currency' | 'garage', string>
const s = (v: string | number | null | undefined) => (v == null ? '' : String(v))

function applyScan(f: Fields, scan?: DocumentScan | null): [Fields, Set<string>] {
  const changed = new Set<string>()
  if (!scan) return [f, changed]
  const next = { ...f }
  const put = (k: keyof Fields, v: string | number | null) => { if (v != null && String(v) !== '') { next[k] = String(v); changed.add(k) } }
  put('serviceDate', scan.serviceDate); put('odometer', scan.odometer); put('workDone', scan.workDone)
  put('cost', scan.cost); put('currency', scan.currency); put('garage', scan.garage)
  return [next, changed]
}

export default function ServiceForm({ vehicleId, unit, record, scan, onClose, onSaved }: Props) {
  const [initial] = useState(() => applyScan({
    serviceDate: s(record?.serviceDate) || todayIso(), odometer: s(record?.odometer), workDone: s(record?.workDone),
    cost: s(record?.cost), currency: s(record?.currency), garage: s(record?.garage),
  }, scan?.scan))
  const [f, setF] = useState<Fields>(initial[0])
  const [suggested, setSuggested] = useState(initial[1])
  const [photo, setPhoto] = useState<string | null>(scan?.imageData ?? null)
  const [removePhoto, setRemovePhoto] = useState(false)
  const [saving, setSaving] = useState(false)
  const [error, setError] = useState('')

  const set = (k: keyof Fields) => (e: { target: { value: string } }) => setF(x => ({ ...x, [k]: e.target.value }))
  const cls = (k: keyof Fields, extra = '') => `hx-field ${extra} ${suggested.has(k) ? 'suggested' : ''}`.trim()
  const existing = record && !removePhoto ? record.imageUrl : null

  const submit = async (e: FormEvent) => {
    e.preventDefault()
    setSaving(true); setError('')
    const body = {
      serviceDate: f.serviceDate, odometer: intOrNull(f.odometer), workDone: textOrNull(f.workDone), cost: numOrNull(f.cost),
      currency: textOrNull(f.currency)?.toUpperCase() ?? null, garage: textOrNull(f.garage), imageData: photo, removeImage: removePhoto,
    }
    try {
      if (record) await api.put(`/home-log/services/${record.id}`, body)
      else await api.post(`/home-log/vehicles/${vehicleId}/services`, body)
      onSaved()
    } catch (err) { setError(apiError(err, "Couldn't save the service record.")) }
    finally { setSaving(false) }
  }

  return (
    <Dialog title={record ? 'Edit service record' : 'Log a service'} onClose={onClose}>
      <div className="hx-inline" style={{ marginBottom: 12 }}>
        <ScanButton label="Fill from the invoice" onResult={(r, img) => { const [n, c] = applyScan(f, r); setF(n); setSuggested(c); setPhoto(img) }} />
      </div>
      {suggested.size > 0 && <div className="hx-alert hx-alert-info" role="status">Highlighted fields were read from your photo. Check them before saving.</div>}
      {error && <div className="hx-alert hx-alert-error" role="alert">{error}</div>}
      <form className="hx-form" onSubmit={submit}>
        <div className={cls('serviceDate')}><label htmlFor="sf-date">Date</label><input id="sf-date" type="date" required value={f.serviceDate} onChange={set('serviceDate')} /></div>
        <div className={cls('odometer')}><label htmlFor="sf-odo">Odometer ({unit})</label><input id="sf-odo" inputMode="numeric" value={f.odometer} onChange={set('odometer')} /></div>
        <div className={cls('cost')}><label htmlFor="sf-cost">Cost</label><input id="sf-cost" inputMode="decimal" value={f.cost} onChange={set('cost')} /></div>
        <div className={cls('currency')}><label htmlFor="sf-cur">Currency</label><input id="sf-cur" value={f.currency} onChange={set('currency')} placeholder="NZD" maxLength={3} /></div>
        <div className={cls('garage', 'wide')}><label htmlFor="sf-garage">Garage</label><input id="sf-garage" value={f.garage} onChange={set('garage')} maxLength={120} /></div>
        <div className={cls('workDone', 'wide')}><label htmlFor="sf-work">Work done</label><textarea id="sf-work" value={f.workDone} onChange={set('workDone')} maxLength={2000} /></div>
        <PhotoField label="Receipt photo" value={photo} existingUrl={existing} onChange={setPhoto} onRemoveExisting={() => setRemovePhoto(true)} />
        <div className="hx-form-actions">
          <button type="button" className="hx-btn" onClick={onClose}>Cancel</button>
          <button type="submit" className="hx-btn hx-btn-primary" disabled={saving}>{saving ? 'Saving…' : 'Save record'}</button>
        </div>
      </form>
    </Dialog>
  )
}
