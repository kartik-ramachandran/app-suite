import { useCallback, useEffect, useState, type FormEvent } from 'react'
import PhosphorIcon from '../components/PhosphorIcon'
import api from '../services/api'
import AuthImage from '../components/AuthImage'
import { apiError, formatMoney, intOrNull, todayIso, urgencyOf, whenLabel } from '../home/homeUtils'
import ScanButton from './ScanButton'
import ServiceForm from './ServiceForm'
import VehicleForm from './VehicleForm'
import { vehicleName, type DocumentScan, type ServiceRecord, type VehicleDetail } from './types'

interface Props { id: number; onBack: () => void; onChanged: () => void }

export default function VehicleDetailView({ id, onBack, onChanged }: Props) {
  const [detail, setDetail] = useState<VehicleDetail | null>(null)
  const [loading, setLoading] = useState(true)
  const [error, setError] = useState('')
  const [notFound, setNotFound] = useState(false)
  const [editing, setEditing] = useState<{ scan: DocumentScan | null } | null>(null)
  const [service, setService] = useState<{ record?: ServiceRecord; scan?: { scan: DocumentScan; imageData: string } } | null>(null)
  const [odo, setOdo] = useState('')
  const [odoDate, setOdoDate] = useState(todayIso())

  const load = useCallback(async () => {
    try { const { data } = await api.get(`/home-log/vehicles/${id}`); setDetail(data as VehicleDetail); setError('') }
    catch (e) {
      if ((e as { response?: { status?: number } })?.response?.status === 404) setNotFound(true)
      else setError(apiError(e, "Couldn't load this vehicle."))
    } finally { setLoading(false) }
  }, [id])
  useEffect(() => { void Promise.resolve().then(load) }, [load])

  const refresh = async () => { await load(); onChanged() }

  const remove = async () => {
    if (!detail || !window.confirm(`Delete ${vehicleName(detail.vehicle)} and its service history?`)) return
    try { await api.delete(`/home-log/vehicles/${id}`); onChanged(); onBack() }
    catch (e) { setError(apiError(e, "Couldn't delete the vehicle.")) }
  }

  const removeService = async (r: ServiceRecord) => {
    if (!window.confirm(`Delete the service record from ${r.serviceDate}?`)) return
    try { await api.delete(`/home-log/services/${r.id}`); await refresh() }
    catch (e) { setError(apiError(e, "Couldn't delete the record.")) }
  }

  const removeReading = async (readingId: number) => {
    try { await api.delete(`/home-log/odometer/${readingId}`); await refresh() }
    catch (e) { setError(apiError(e, "Couldn't delete the reading.")) }
  }

  const addReading = async (e: FormEvent) => {
    e.preventDefault()
    const value = intOrNull(odo)
    if (value == null) { setError('Enter the odometer reading.'); return }
    try { await api.post(`/home-log/vehicles/${id}/odometer`, { readingDate: odoDate, odometer: value }); setOdo(''); await refresh() }
    catch (err) { setError(apiError(err, "Couldn't save the reading.")) }
  }

  const onScan = (scan: DocumentScan, imageData: string) => {
    if (scan.documentType === 'service') setService({ scan: { scan, imageData } })
    else setEditing({ scan })
  }

  if (loading) return <div className="hx-loading"><span className="hx-spin" /> Loading…</div>
  if (notFound || !detail) return (
    <div className="hx-empty">
      <PhosphorIcon className="bi bi-exclamation-circle" />
      <p>{notFound ? "This vehicle isn't in your logbook." : error}</p>
      <button type="button" className="hx-btn" onClick={onBack}><PhosphorIcon className="bi bi-arrow-left" /> All vehicles</button>
    </div>
  )

  const v = detail.vehicle
  const ns = v.nextService
  return (
    <section aria-label={vehicleName(v)}>
      <button type="button" className="hx-btn hx-back" onClick={onBack}><PhosphorIcon className="bi bi-arrow-left" /> All vehicles</button>
      {error && <div className="hx-alert hx-alert-error" role="alert">{error}<button type="button" className="hx-btn hx-btn-small" onClick={() => setError('')}>Dismiss</button></div>}

      <div className="hx-card">
        <div className="hx-toolbar">
          <h2 style={{ margin: 0 }}><PhosphorIcon className="bi bi-fuel-pump" /> {vehicleName(v)}</h2>
          <div className="hx-toolbar-actions">
            <ScanButton label="Snap a document" onResult={onScan} onError={setError} />
            <button type="button" className="hx-btn" onClick={() => setEditing({ scan: null })}><PhosphorIcon className="bi bi-pencil" /> Edit</button>
            <button type="button" className="hx-btn hx-btn-danger" onClick={remove}><PhosphorIcon className="bi bi-trash" /> Delete</button>
          </div>
        </div>
        <dl className="hx-facts">
          <div><dt>Make and model</dt><dd>{[v.year, v.make, v.model].filter(Boolean).join(' ') || '—'}</dd></div>
          <div><dt>Plate</dt><dd>{v.plate || '—'}</dd></div>
          {v.vin && <div><dt>VIN</dt><dd>{v.vin}</dd></div>}
          <div><dt>Odometer</dt><dd>{v.latestOdometer != null ? `${v.latestOdometer.toLocaleString()} ${v.distanceUnit}` : '—'}</dd></div>
          <div><dt>Service interval</dt><dd>{[v.serviceEveryMonths && `${v.serviceEveryMonths} months`, v.serviceEveryDistance && `${v.serviceEveryDistance.toLocaleString()} ${v.distanceUnit}`].filter(Boolean).join(' or ') || '—'}</dd></div>
          {v.insurer && <div><dt>Insurer</dt><dd>{v.insurer}</dd></div>}
        </dl>
        {v.notes && <p className="hx-muted">{v.notes}</p>}
      </div>

      <div className="hx-card">
        <h3><PhosphorIcon className="bi bi-calendar-event" /> Coming up</h3>
        {v.dueItems.length === 0 ? <p className="hx-muted">No dates yet. Edit the vehicle to add registration, inspection and insurance dates, or log a service.</p> : (
          <ul className="hx-list">
            {v.dueItems.map(d => {
              const u = urgencyOf(d.daysAway)
              return (
                <li key={d.kind} className={`hx-row ${u === 'ok' ? '' : u}`}>
                  <div className="hx-row-main">
                    <strong>{d.kind === 'inspection' ? 'Inspection (WOF, MOT…)' : d.label}</strong>
                    <span className="hx-muted">{d.date}{d.kind === 'service' && ns.by === 'distance' && ns.dueOdometer != null ? ` · or at ${ns.dueOdometer.toLocaleString()} ${v.distanceUnit}${ns.estimated ? ' (date estimated from your driving)' : ''}` : ''}</span>
                  </div>
                  <span className={`hx-badge ${u}`}>{whenLabel(d.daysAway)}</span>
                </li>
              )
            })}
          </ul>
        )}
        {!ns.dueDate && (v.serviceEveryMonths || v.serviceEveryDistance) ? (
          <p className="hx-muted">{v.lastServiceDate ? `Next service at ${ns.dueOdometer?.toLocaleString() ?? '—'} ${v.distanceUnit}. Add odometer readings to estimate when.` : 'Log the last service to work out when the next one is due.'}</p>
        ) : null}
      </div>

      <div className="hx-section-title">
        <h2><PhosphorIcon className="bi bi-wrench" /> Service history</h2>
        <button type="button" className="hx-btn hx-btn-primary" onClick={() => setService({})}><PhosphorIcon className="bi bi-plus-lg" /> Log a service</button>
      </div>
      {detail.services.length === 0 ? <p className="hx-muted">No services logged yet.</p> : (
        <ul className="hx-list">
          {detail.services.map(r => (
            <li key={r.id} className="hx-row">
              {r.imageUrl ? <AuthImage className="hx-thumb" src={r.imageUrl} alt={`Receipt from ${r.serviceDate}`} link /> : null}
              <div className="hx-row-main">
                <strong>{r.serviceDate}{r.garage ? ` · ${r.garage}` : ''}</strong>
                <span className="hx-muted">{[r.odometer != null && `${r.odometer.toLocaleString()} ${v.distanceUnit}`, formatMoney(r.cost, r.currency)].filter(Boolean).join(' · ')}</span>
                {r.workDone && <span className="hx-muted">{r.workDone}</span>}
              </div>
              <div className="hx-row-actions">
                <button type="button" className="hx-icon-btn" aria-label={`Edit service on ${r.serviceDate}`} onClick={() => setService({ record: r })}><PhosphorIcon className="bi bi-pencil" /></button>
                <button type="button" className="hx-icon-btn danger" aria-label={`Delete service on ${r.serviceDate}`} onClick={() => removeService(r)}><PhosphorIcon className="bi bi-trash" /></button>
              </div>
            </li>
          ))}
        </ul>
      )}

      <div className="hx-section-title"><h2><PhosphorIcon className="bi bi-speedometer2" /> Odometer readings</h2></div>
      <form className="hx-inline hx-card" onSubmit={addReading}>
        <div className="hx-field"><label htmlFor="odo-date">Date</label><input id="odo-date" type="date" value={odoDate} onChange={e => setOdoDate(e.target.value)} required /></div>
        <div className="hx-field"><label htmlFor="odo-value">Reading ({v.distanceUnit})</label><input id="odo-value" inputMode="numeric" value={odo} onChange={e => setOdo(e.target.value)} required /></div>
        <button type="submit" className="hx-btn">Add reading</button>
      </form>
      {detail.readings.length > 0 && (
        <ul className="hx-list">
          {detail.readings.map(r => (
            <li key={r.id} className="hx-row">
              <div className="hx-row-main"><strong>{r.odometer?.toLocaleString()} {v.distanceUnit}</strong><span className="hx-muted">{r.readingDate}</span></div>
              <button type="button" className="hx-icon-btn danger" aria-label={`Delete reading from ${r.readingDate}`} onClick={() => removeReading(r.id)}><PhosphorIcon className="bi bi-trash" /></button>
            </li>
          ))}
        </ul>
      )}

      {editing && <VehicleForm vehicle={v} scan={editing.scan} onClose={() => setEditing(null)} onSaved={d => { setEditing(null); setDetail(d); onChanged() }} />}
      {service && (
        <ServiceForm vehicleId={v.id} unit={v.distanceUnit} record={service.record} scan={service.scan}
          onClose={() => setService(null)} onSaved={() => { setService(null); void refresh() }} />
      )}
    </section>
  )
}
