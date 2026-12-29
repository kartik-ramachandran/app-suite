import { useState, type FormEvent } from 'react'
import api from '../services/api'
import Dialog from '../home/Dialog'
import { apiError, intOrNull, textOrNull } from '../home/homeUtils'
import ScanButton from './ScanButton'
import type { DocumentScan, Vehicle, VehicleDetail } from './types'

interface Props {
  vehicle?: Vehicle
  /** Values read from a photo, shown highlighted for the user to check. */
  scan?: DocumentScan | null
  onClose: () => void
  onSaved: (detail: VehicleDetail) => void
}

type Fields = Record<'name' | 'make' | 'model' | 'year' | 'plate' | 'vin' | 'distanceUnit' | 'registrationExpiry' | 'inspectionExpiry'
  | 'insuranceRenewal' | 'insurer' | 'serviceEveryMonths' | 'serviceEveryDistance' | 'notes' | 'odometer', string>

const s = (v: string | number | null | undefined) => (v == null ? '' : String(v))

function fromVehicle(v?: Vehicle): Fields {
  return {
    name: s(v?.name), make: s(v?.make), model: s(v?.model), year: s(v?.year), plate: s(v?.plate), vin: s(v?.vin),
    distanceUnit: v?.distanceUnit ?? 'km', registrationExpiry: s(v?.registrationExpiry), inspectionExpiry: s(v?.inspectionExpiry),
    insuranceRenewal: s(v?.insuranceRenewal), insurer: s(v?.insurer), serviceEveryMonths: s(v?.serviceEveryMonths ?? (v ? null : 12)),
    serviceEveryDistance: s(v?.serviceEveryDistance ?? (v ? null : 10000)), notes: s(v?.notes), odometer: '',
  }
}

/** Overlay the non-empty scanned values; return which fields changed. */
function applyScan(f: Fields, scan: DocumentScan | null | undefined): [Fields, Set<string>] {
  const changed = new Set<string>()
  if (!scan) return [f, changed]
  const next = { ...f }
  const put = (k: keyof Fields, v: string | number | null) => { if (v != null && String(v) !== '' && next[k] !== String(v)) { next[k] = String(v); changed.add(k) } }
  put('plate', scan.plate); put('make', scan.make); put('model', scan.model); put('year', scan.year); put('vin', scan.vin)
  put('registrationExpiry', scan.registrationExpiry); put('inspectionExpiry', scan.inspectionExpiry)
  put('insuranceRenewal', scan.insuranceRenewal); put('insurer', scan.insurer)
  return [next, changed]
}

export default function VehicleForm({ vehicle, scan, onClose, onSaved }: Props) {
  const [initial] = useState(() => applyScan(fromVehicle(vehicle), scan))
  const [f, setF] = useState<Fields>(initial[0])
  const [suggested, setSuggested] = useState<Set<string>>(initial[1])
  const [saving, setSaving] = useState(false)
  const [error, setError] = useState('')

  const set = (k: keyof Fields) => (e: { target: { value: string } }) => setF(x => ({ ...x, [k]: e.target.value }))
  const cls = (k: keyof Fields, extra = '') => `hx-field ${extra} ${suggested.has(k) ? 'suggested' : ''}`.trim()

  const onScan = (result: DocumentScan) => {
    const [next, changed] = applyScan(f, result)
    setF(next); setSuggested(changed)
  }

  const submit = async (e: FormEvent) => {
    e.preventDefault()
    setSaving(true); setError('')
    const body = {
      name: textOrNull(f.name), make: textOrNull(f.make), model: textOrNull(f.model), year: intOrNull(f.year), plate: textOrNull(f.plate),
      vin: textOrNull(f.vin), distanceUnit: f.distanceUnit, registrationExpiry: textOrNull(f.registrationExpiry),
      inspectionExpiry: textOrNull(f.inspectionExpiry), insuranceRenewal: textOrNull(f.insuranceRenewal), insurer: textOrNull(f.insurer),
      serviceEveryMonths: intOrNull(f.serviceEveryMonths), serviceEveryDistance: intOrNull(f.serviceEveryDistance), notes: textOrNull(f.notes),
      odometer: vehicle ? null : intOrNull(f.odometer),
    }
    try {
      const { data } = vehicle ? await api.put(`/home-log/vehicles/${vehicle.id}`, body) : await api.post('/home-log/vehicles', body)
      onSaved(data as VehicleDetail)
    } catch (err) { setError(apiError(err, "Couldn't save the vehicle.")) }
    finally { setSaving(false) }
  }

  const unit = f.distanceUnit === 'mi' ? 'miles' : 'km'
  return (
    <Dialog title={vehicle ? `Edit ${vehicle.name || 'vehicle'}` : 'Add a vehicle'} onClose={onClose}>
      <div className="hx-inline" style={{ marginBottom: 12 }}>
        <ScanButton onResult={onScan} label="Fill from a document photo" />
      </div>
      {suggested.size > 0 && <div className="hx-alert hx-alert-info" role="status">Highlighted fields were read from your photo. Check them before saving.</div>}
      {error && <div className="hx-alert hx-alert-error" role="alert">{error}</div>}
      <form className="hx-form" onSubmit={submit}>
        <div className={cls('name')}><label htmlFor="vf-name">Name</label><input id="vf-name" value={f.name} onChange={set('name')} placeholder="Family car" maxLength={80} /></div>
        <div className={cls('make')}><label htmlFor="vf-make">Make</label><input id="vf-make" value={f.make} onChange={set('make')} maxLength={60} /></div>
        <div className={cls('model')}><label htmlFor="vf-model">Model</label><input id="vf-model" value={f.model} onChange={set('model')} maxLength={60} /></div>
        <div className={cls('year')}><label htmlFor="vf-year">Year</label><input id="vf-year" inputMode="numeric" value={f.year} onChange={set('year')} /></div>
        <div className={cls('plate')}><label htmlFor="vf-plate">Plate</label><input id="vf-plate" value={f.plate} onChange={set('plate')} maxLength={20} /></div>
        <div className={cls('vin')}><label htmlFor="vf-vin">VIN (optional)</label><input id="vf-vin" value={f.vin} onChange={set('vin')} maxLength={30} /></div>
        <div className={cls('registrationExpiry')}><label htmlFor="vf-rego">Registration expiry</label><input id="vf-rego" type="date" value={f.registrationExpiry} onChange={set('registrationExpiry')} /></div>
        <div className={cls('inspectionExpiry')}><label htmlFor="vf-insp">Inspection (WOF, MOT…) expiry</label><input id="vf-insp" type="date" value={f.inspectionExpiry} onChange={set('inspectionExpiry')} /></div>
        <div className={cls('insuranceRenewal')}><label htmlFor="vf-ins">Insurance renewal</label><input id="vf-ins" type="date" value={f.insuranceRenewal} onChange={set('insuranceRenewal')} /></div>
        <div className={cls('insurer')}><label htmlFor="vf-insurer">Insurer</label><input id="vf-insurer" value={f.insurer} onChange={set('insurer')} maxLength={100} /></div>
        <div className="hx-field">
          <label htmlFor="vf-unit">Distance unit</label>
          <select id="vf-unit" value={f.distanceUnit} onChange={set('distanceUnit')}><option value="km">Kilometres</option><option value="mi">Miles</option></select>
        </div>
        {!vehicle && <div className="hx-field"><label htmlFor="vf-odo">Current odometer ({unit})</label><input id="vf-odo" inputMode="numeric" value={f.odometer} onChange={set('odometer')} /></div>}
        <div className="hx-field"><label htmlFor="vf-svc-m">Service every (months)</label><input id="vf-svc-m" inputMode="numeric" value={f.serviceEveryMonths} onChange={set('serviceEveryMonths')} /></div>
        <div className="hx-field">
          <label htmlFor="vf-svc-d">Service every ({unit})</label><input id="vf-svc-d" inputMode="numeric" value={f.serviceEveryDistance} onChange={set('serviceEveryDistance')} />
          <span className="hx-hint">Whichever comes first.</span>
        </div>
        <div className="hx-field wide"><label htmlFor="vf-notes">Notes</label><textarea id="vf-notes" value={f.notes} onChange={set('notes')} maxLength={2000} /></div>
        <div className="hx-form-actions">
          <button type="button" className="hx-btn" onClick={onClose}>Cancel</button>
          <button type="submit" className="hx-btn hx-btn-primary" disabled={saving}>{saving ? 'Saving…' : 'Save vehicle'}</button>
        </div>
      </form>
    </Dialog>
  )
}
