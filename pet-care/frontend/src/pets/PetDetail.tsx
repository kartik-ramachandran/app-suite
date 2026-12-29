import { useCallback, useEffect, useState } from 'react'
import PhosphorIcon from '../components/PhosphorIcon'
import api from '../services/api'
import AuthImage from '../components/AuthImage'
import { apiError, urgencyOf, whenLabel } from '../home/homeUtils'
import HealthTab from './HealthTab'
import MedicationsTab from './MedicationsTab'
import PetForm from './PetForm'
import VisitsTab from './VisitsTab'
import WeightTab from './WeightTab'
import type { PetDetail } from './types'

interface Props { id: number; onBack: () => void; onChanged: () => void }
type Tab = 'health' | 'visits' | 'medications' | 'weight'
const TABS: { id: Tab; label: string; icon: string }[] = [
  { id: 'health', label: 'Health', icon: 'bi-shield-check' },
  { id: 'visits', label: 'Vet visits', icon: 'bi-clipboard-heart' },
  { id: 'medications', label: 'Medications', icon: 'bi-capsule' },
  { id: 'weight', label: 'Weight', icon: 'bi-graph-up' },
]

export default function PetDetailView({ id, onBack, onChanged }: Props) {
  const [detail, setDetail] = useState<PetDetail | null>(null)
  const [loading, setLoading] = useState(true)
  const [notFound, setNotFound] = useState(false)
  const [error, setError] = useState('')
  const [tab, setTab] = useState<Tab>('health')
  const [editing, setEditing] = useState(false)

  const load = useCallback(async () => {
    try { const { data } = await api.get(`/pets/${id}`); setDetail(data as PetDetail); setError('') }
    catch (e) {
      if ((e as { response?: { status?: number } })?.response?.status === 404) setNotFound(true)
      else setError(apiError(e, "Couldn't load this pet."))
    } finally { setLoading(false) }
  }, [id])
  useEffect(() => { void Promise.resolve().then(load) }, [load])
  const reload = useCallback(async () => { await load(); onChanged() }, [load, onChanged])

  const remove = async () => {
    if (!detail || !window.confirm(`Delete ${detail.pet.name} and all their records?`)) return
    try { await api.delete(`/pets/${id}`); onChanged(); onBack() }
    catch (e) { setError(apiError(e, "Couldn't delete.")) }
  }

  if (loading) return <div className="hx-loading"><span className="hx-spin" /> Loading…</div>
  if (notFound || !detail) return (
    <div className="hx-empty">
      <PhosphorIcon className="bi bi-exclamation-circle" />
      <p>{notFound ? "This pet isn't in your records." : error}</p>
      <button type="button" className="hx-btn" onClick={onBack}><PhosphorIcon className="bi bi-arrow-left" /> All pets</button>
    </div>
  )

  const p = detail.pet
  return (
    <section aria-label={p.name ?? 'Pet'}>
      <button type="button" className="hx-btn hx-back" onClick={onBack}><PhosphorIcon className="bi bi-arrow-left" /> All pets</button>
      {error && <div className="hx-alert hx-alert-error" role="alert">{error}<button type="button" className="hx-btn hx-btn-small" onClick={() => setError('')}>Dismiss</button></div>}

      <div className="hx-card">
        <div className="hx-toolbar">
          <div className="hx-inline" style={{ alignItems: 'center' }}>
            {p.imageUrl && <AuthImage className="hx-thumb hx-thumb-lg" src={p.imageUrl} alt={`${p.name}`} />}
            <h2 style={{ margin: 0 }}>{p.name}</h2>
          </div>
          <div className="hx-toolbar-actions">
            <button type="button" className="hx-btn" onClick={() => setEditing(true)}><PhosphorIcon className="bi bi-pencil" /> Edit</button>
            <button type="button" className="hx-btn hx-btn-danger" onClick={remove}><PhosphorIcon className="bi bi-trash" /> Delete</button>
          </div>
        </div>
        <dl className="hx-facts">
          <div><dt>Species and breed</dt><dd>{[p.species, p.breed].filter(Boolean).join(', ') || '—'}</dd></div>
          <div><dt>Sex</dt><dd>{p.sex || '—'}</dd></div>
          <div><dt>Born</dt><dd>{p.birthDate ? `${p.birthDate}${p.age ? ` (${p.age.years} y ${p.age.months} m)` : ''}` : '—'}</dd></div>
          <div><dt>Microchip</dt><dd>{p.microchip || '—'}</dd></div>
          <div><dt>Vet</dt><dd>{p.vetClinic || '—'}{p.vetPhone && <> · <a href={`tel:${p.vetPhone}`}>{p.vetPhone}</a></>}</dd></div>
          <div><dt>Insurance</dt><dd>{p.insurancePolicy || '—'}</dd></div>
        </dl>
        {p.notes && <p className="hx-muted">{p.notes}</p>}
        {p.dueItems.length > 0 && (
          <ul className="hx-list" style={{ marginTop: 12 }}>
            {p.dueItems.slice(0, 4).map(d => {
              const u = urgencyOf(d.daysAway)
              return (
                <li key={`${d.kind}-${d.id}`} className={`hx-row ${u === 'ok' ? '' : u}`}>
                  <div className="hx-row-main"><strong>{d.title}</strong><span className="hx-muted">{d.date}</span></div>
                  <span className={`hx-badge ${u}`}>{whenLabel(d.daysAway)}</span>
                </li>
              )
            })}
          </ul>
        )}
      </div>

      <div className="hx-tabs" role="tablist" aria-label={`${p.name} records`}>
        {TABS.map(t => (
          <button key={t.id} type="button" role="tab" id={`pet-tab-${t.id}`} aria-controls={`pet-panel-${t.id}`} className="hx-tab" aria-selected={tab === t.id} onClick={() => setTab(t.id)}>
            <PhosphorIcon className={`bi ${t.icon}`} /> {t.label}
          </button>
        ))}
      </div>
      <div role="tabpanel" id={`pet-panel-${tab}`} aria-labelledby={`pet-tab-${tab}`}>
        {tab === 'health' && <HealthTab detail={detail} onChanged={reload} onError={setError} />}
        {tab === 'visits' && <VisitsTab detail={detail} onChanged={reload} onError={setError} />}
        {tab === 'medications' && <MedicationsTab detail={detail} onChanged={reload} onError={setError} />}
        {tab === 'weight' && <WeightTab detail={detail} onChanged={reload} onError={setError} />}
      </div>

      {editing && <PetForm pet={p} onClose={() => setEditing(false)} onSaved={d => { setEditing(false); setDetail(d); onChanged() }} />}
    </section>
  )
}
