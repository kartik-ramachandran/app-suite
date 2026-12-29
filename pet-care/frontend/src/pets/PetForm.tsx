import { useState, type FormEvent } from 'react'
import api from '../services/api'
import Dialog from '../home/Dialog'
import PhotoField from '../home/PhotoField'
import { apiError, textOrNull } from '../home/homeUtils'
import type { Pet, PetDetail } from './types'

interface Props { pet?: Pet; onClose: () => void; onSaved: (d: PetDetail) => void }

const FIELDS = ['name', 'species', 'breed', 'sex', 'birthDate', 'microchip', 'vetClinic', 'vetPhone', 'insurancePolicy', 'notes'] as const
type Fields = Record<typeof FIELDS[number], string>

export default function PetForm({ pet, onClose, onSaved }: Props) {
  const [f, setF] = useState<Fields>(() => Object.fromEntries(FIELDS.map(k => [k, pet?.[k] ?? ''])) as Fields)
  const [photo, setPhoto] = useState<string | null>(null)
  const [removePhoto, setRemovePhoto] = useState(false)
  const [saving, setSaving] = useState(false)
  const [error, setError] = useState('')
  const set = (k: keyof Fields) => (e: { target: { value: string } }) => setF(x => ({ ...x, [k]: e.target.value }))

  const submit = async (e: FormEvent) => {
    e.preventDefault()
    setSaving(true); setError('')
    const body = { ...Object.fromEntries(FIELDS.map(k => [k, textOrNull(f[k])])), imageData: photo, removeImage: removePhoto }
    try {
      const { data } = pet ? await api.put(`/pets/${pet.id}`, body) : await api.post('/pets', body)
      onSaved(data as PetDetail)
    } catch (err) { setError(apiError(err, "Couldn't save your pet.")) }
    finally { setSaving(false) }
  }

  return (
    <Dialog title={pet ? `Edit ${pet.name}` : 'Add a pet'} onClose={onClose}>
      {error && <div className="hx-alert hx-alert-error" role="alert">{error}</div>}
      <form className="hx-form" onSubmit={submit}>
        <div className="hx-field"><label htmlFor="pf-name">Name</label><input id="pf-name" required value={f.name} onChange={set('name')} maxLength={80} /></div>
        <div className="hx-field"><label htmlFor="pf-species">Species</label><input id="pf-species" list="pf-species-list" value={f.species} onChange={set('species')} maxLength={60} />
          <datalist id="pf-species-list"><option value="Dog" /><option value="Cat" /><option value="Rabbit" /><option value="Bird" /><option value="Horse" /><option value="Guinea pig" /></datalist>
        </div>
        <div className="hx-field"><label htmlFor="pf-breed">Breed</label><input id="pf-breed" value={f.breed} onChange={set('breed')} maxLength={80} /></div>
        <div className="hx-field"><label htmlFor="pf-sex">Sex</label>
          <select id="pf-sex" value={f.sex} onChange={set('sex')}>
            <option value="">Not set</option><option>Female</option><option>Male</option><option>Female (spayed)</option><option>Male (neutered)</option>
          </select>
        </div>
        <div className="hx-field"><label htmlFor="pf-birth">Birth date</label><input id="pf-birth" type="date" value={f.birthDate} onChange={set('birthDate')} /></div>
        <div className="hx-field"><label htmlFor="pf-chip">Microchip number</label><input id="pf-chip" value={f.microchip} onChange={set('microchip')} maxLength={40} /></div>
        <div className="hx-field"><label htmlFor="pf-vet">Vet clinic</label><input id="pf-vet" value={f.vetClinic} onChange={set('vetClinic')} maxLength={120} /></div>
        <div className="hx-field"><label htmlFor="pf-phone">Vet phone</label><input id="pf-phone" type="tel" value={f.vetPhone} onChange={set('vetPhone')} maxLength={40} /></div>
        <div className="hx-field wide"><label htmlFor="pf-ins">Insurance policy</label><input id="pf-ins" value={f.insurancePolicy} onChange={set('insurancePolicy')} maxLength={200} placeholder="Insurer and policy number" /></div>
        <div className="hx-field wide"><label htmlFor="pf-notes">Notes</label><textarea id="pf-notes" value={f.notes} onChange={set('notes')} maxLength={2000} /></div>
        <PhotoField label="Photo" value={photo} existingUrl={pet && !removePhoto ? pet.imageUrl : null} onChange={setPhoto} onRemoveExisting={() => setRemovePhoto(true)} />
        <div className="hx-form-actions">
          <button type="button" className="hx-btn" onClick={onClose}>Cancel</button>
          <button type="submit" className="hx-btn hx-btn-primary" disabled={saving}>{saving ? 'Saving…' : 'Save'}</button>
        </div>
      </form>
    </Dialog>
  )
}
