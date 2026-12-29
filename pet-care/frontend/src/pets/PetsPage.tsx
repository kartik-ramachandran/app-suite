import { useCallback, useEffect, useState } from 'react'
import { useSearchParams } from 'react-router-dom'
import PhosphorIcon from '../components/PhosphorIcon'
import api from '../services/api'
import AuthImage from '../components/AuthImage'
import { apiError, urgencyOf, whenLabel } from '../home/homeUtils'
import PetDetailView from './PetDetail'
import PetForm from './PetForm'
import type { Pet } from './types'
import '../home/home.css'

function ageLabel(p: Pet): string | null {
  if (!p.age) return null
  const { years, months } = p.age
  return years > 0 ? `${years} yr${years === 1 ? '' : 's'}${months ? ` ${months} mo` : ''}` : `${months} mo`
}

/** Pet Care: vaccinations, vet visits, medications and weight for each pet. */
export default function PetsPage() {
  const [params, setParams] = useSearchParams()
  const petId = Number(params.get('pet')) || null


  const [pets, setPets] = useState<Pet[]>([])
  const [loading, setLoading] = useState(true)
  const [error, setError] = useState('')
  const [adding, setAdding] = useState(false)

  const load = useCallback(async () => {
    try { const { data } = await api.get('/pets'); setPets(data as Pet[]); setError('') }
    catch (e) { setError(apiError(e, "Couldn't load your pets.")) }
    finally { setLoading(false) }
  }, [])
  useEffect(() => { void Promise.resolve().then(load) }, [load])

  const open = (id: number | null) => setParams(id ? { pet: String(id) } : {})

  return (
    <div className="hx-page">
      <div className="hx-hero">
        <h1><PhosphorIcon className="bi bi-heart-pulse" /> Pet Care</h1>
        <p>Vaccinations, flea and worming treatments, vet visits, medications and weight, with reminders when something's due. This keeps records; it doesn't give veterinary advice.</p>
      </div>

      {petId ? <PetDetailView id={petId} onBack={() => open(null)} onChanged={load} /> : (
        <section aria-label="Your pets">
          <div className="hx-toolbar">
            <span className="hx-muted">{pets.length} pet{pets.length === 1 ? '' : 's'}</span>
            <button type="button" className="hx-btn hx-btn-primary" onClick={() => setAdding(true)}><PhosphorIcon className="bi bi-plus-lg" /> Add pet</button>
          </div>
          {error && <div className="hx-alert hx-alert-error" role="alert">{error}</div>}
          {loading ? <div className="hx-loading"><span className="hx-spin" /> Loading…</div>
            : pets.length === 0 ? (
              <div className="hx-empty"><PhosphorIcon className="bi bi-heart-pulse" /><p>No pets yet. Add one to keep track of vaccinations, vet visits and medicines.</p></div>
            ) : (
              <ul className="hx-grid hx-list" style={{ display: 'grid' }}>
                {pets.map(p => {
                  const next = p.dueItems[0]
                  const u = next ? urgencyOf(next.daysAway) : 'ok'
                  return (
                    <li key={p.id}>
                      <button type="button" className="hx-card-btn" onClick={() => open(p.id)} aria-label={`Open ${p.name}`}>
                        <div className="hx-card-photo">{p.imageUrl ? <AuthImage src={p.imageUrl} alt={`Photo of ${p.name}`} /> : <PhosphorIcon className="bi bi-heart" />}</div>
                        <div className="hx-card-body">
                          <strong>{p.name}</strong>
                          <span className="hx-muted">{[p.species, p.breed, ageLabel(p)].filter(Boolean).join(' · ') || 'No details yet'}</span>
                          {next ? (
                            <span className="hx-due"><span className={`hx-badge ${u}`}>{whenLabel(next.daysAway)}</span> {next.title}</span>
                          ) : <span className="hx-muted">Nothing due</span>}
                        </div>
                      </button>
                    </li>
                  )
                })}
              </ul>
            )}
        </section>
      )}

      {adding && <PetForm onClose={() => setAdding(false)} onSaved={d => { setAdding(false); void load(); open(d.pet.id) }} />}
    </div>
  )
}
