import { useCallback, useEffect, useState } from 'react'
import { useSearchParams } from 'react-router-dom'
import PhosphorIcon from '../components/PhosphorIcon'
import api from '../services/api'
import { apiError } from '../home/homeUtils'
import MaintenanceList from './MaintenanceList'
import VehicleDetailView from './VehicleDetail'
import VehicleForm from './VehicleForm'
import VehicleCards from './VehicleCards'
import type { Vehicle } from './types'
import '../home/home.css'

/** Home & Garage: vehicles with their renewals and service history, and repeating home jobs. */
export default function HomeLogPage() {
  const [params, setParams] = useSearchParams()
  const vehicleId = Number(params.get('vehicle')) || null
  const tab = params.get('tab') === 'home' ? 'home' : 'vehicles'


  const [vehicles, setVehicles] = useState<Vehicle[]>([])
  const [loading, setLoading] = useState(true)
  const [error, setError] = useState('')
  const [adding, setAdding] = useState(false)

  const load = useCallback(async () => {
    try { const { data } = await api.get('/home-log/vehicles'); setVehicles(data as Vehicle[]); setError('') }
    catch (e) { setError(apiError(e, "Couldn't load your vehicles.")) }
    finally { setLoading(false) }
  }, [])
  useEffect(() => { void Promise.resolve().then(load) }, [load])

  const openVehicle = (id: number | null) => {
    const next = new URLSearchParams(params)
    if (id) next.set('vehicle', String(id)); else next.delete('vehicle')
    next.delete('tab')
    setParams(next)
  }
  const setTab = (t: 'vehicles' | 'home') => setParams(t === 'home' ? { tab: 'home' } : {})

  return (
    <div className="hx-page">
      <div className="hx-hero">
        <h1><PhosphorIcon className="bi bi-house-door" /> Home &amp; Garage</h1>
        <p>Your vehicles' registration, inspection, insurance and service dates, and the jobs around the house that come round again. Snap a document to fill in the dates.</p>
      </div>

      {vehicleId ? (
        <VehicleDetailView id={vehicleId} onBack={() => openVehicle(null)} onChanged={load} />
      ) : (
        <>
          <div className="hx-tabs" role="tablist" aria-label="Home & Garage sections">
            <button type="button" role="tab" className="hx-tab" aria-selected={tab === 'vehicles'} onClick={() => setTab('vehicles')}>
              <PhosphorIcon className="bi bi-fuel-pump" /> Vehicles
            </button>
            <button type="button" role="tab" className="hx-tab" aria-selected={tab === 'home'} onClick={() => setTab('home')}>
              <PhosphorIcon className="bi bi-tools" /> Home maintenance
            </button>
          </div>

          {tab === 'vehicles' ? (
            <section aria-label="Vehicles">
              <div className="hx-toolbar">
                <span className="hx-muted">{vehicles.length} vehicle{vehicles.length === 1 ? '' : 's'}</span>
                <button type="button" className="hx-btn hx-btn-primary" onClick={() => setAdding(true)}><PhosphorIcon className="bi bi-plus-lg" /> Add vehicle</button>
              </div>
              {error && <div className="hx-alert hx-alert-error" role="alert">{error}</div>}
              {loading ? <div className="hx-loading"><span className="hx-spin" /> Loading…</div>
                : vehicles.length === 0 ? (
                  <div className="hx-empty">
                    <PhosphorIcon className="bi bi-fuel-pump" />
                    <p>No vehicles yet. Add one to keep its registration, inspection, insurance and services on schedule.</p>
                  </div>
                ) : <VehicleCards vehicles={vehicles} onOpen={openVehicle} />}
            </section>
          ) : <MaintenanceList />}
        </>
      )}

      {adding && (
        <VehicleForm onClose={() => setAdding(false)} onSaved={d => { setAdding(false); void load(); openVehicle(d.vehicle.id) }} />
      )}
    </div>
  )
}
