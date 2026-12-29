import { useState, type FormEvent } from 'react'
import api from '../services/api'
import Dialog from '../home/Dialog'
import PhotoField from '../home/PhotoField'
import { apiError, intOrNull, numOrNull, textOrNull } from '../home/homeUtils'
import { CATEGORIES, categoryLabel, type Item, type Room } from './types'

interface Props { item?: Item; rooms: Room[]; roomId: number | null; currency: string; onClose: () => void; onSaved: () => void }

type Fields = Record<'name' | 'category' | 'brand' | 'model' | 'serialNumber' | 'quantity' | 'purchaseDate' | 'purchasePrice' | 'purchaseCurrency'
  | 'estimatedValue' | 'estimatedCurrency' | 'notes' | 'roomId', string>
const s = (v: string | number | null | undefined) => (v == null ? '' : String(v))

export default function ItemForm({ item, rooms, roomId, currency, onClose, onSaved }: Props) {
  const [f, setF] = useState<Fields>({
    name: s(item?.name), category: item?.category ?? 'other', brand: s(item?.brand), model: s(item?.model), serialNumber: s(item?.serialNumber),
    quantity: s(item?.quantity ?? 1), purchaseDate: s(item?.purchaseDate), purchasePrice: s(item?.purchasePrice), purchaseCurrency: item?.purchaseCurrency ?? currency,
    estimatedValue: s(item?.estimatedValue), estimatedCurrency: item?.estimatedCurrency ?? currency, notes: s(item?.notes), roomId: s(item ? item.roomId : roomId),
  })
  // An AI estimate stays labelled as one until the user types their own value.
  const [isEstimate, setIsEstimate] = useState(item?.valueIsEstimate ?? false)
  const [photo, setPhoto] = useState<string | null>(null)
  const [removePhoto, setRemovePhoto] = useState(false)
  const [saving, setSaving] = useState(false)
  const [error, setError] = useState('')
  const set = (k: keyof Fields) => (e: { target: { value: string } }) => {
    if (k === 'estimatedValue') setIsEstimate(false)
    setF(x => ({ ...x, [k]: e.target.value }))
  }

  const submit = async (e: FormEvent) => {
    e.preventDefault()
    setSaving(true); setError('')
    const body = {
      roomId: intOrNull(f.roomId), name: f.name.trim(), category: f.category, brand: textOrNull(f.brand), model: textOrNull(f.model),
      serialNumber: textOrNull(f.serialNumber), quantity: intOrNull(f.quantity) ?? 1, purchaseDate: textOrNull(f.purchaseDate),
      purchasePrice: numOrNull(f.purchasePrice), purchaseCurrency: textOrNull(f.purchaseCurrency)?.toUpperCase() ?? null,
      estimatedValue: numOrNull(f.estimatedValue), estimatedCurrency: textOrNull(f.estimatedCurrency)?.toUpperCase() ?? null,
      valueIsEstimate: isEstimate, notes: textOrNull(f.notes), imageData: photo, removeImage: removePhoto,
    }
    try {
      if (item) await api.put(`/inventory/items/${item.id}`, body)
      else await api.post('/inventory/items', body)
      onSaved()
    } catch (err) { setError(apiError(err, "Couldn't save the item.")) }
    finally { setSaving(false) }
  }

  return (
    <Dialog title={item ? `Edit ${item.name}` : 'Add an item'} onClose={onClose}>
      {error && <div className="hx-alert hx-alert-error" role="alert">{error}</div>}
      <form className="hx-form" onSubmit={submit}>
        <div className="hx-field wide"><label htmlFor="if-name">Item</label><input id="if-name" required value={f.name} onChange={set('name')} maxLength={120} /></div>
        <div className="hx-field"><label htmlFor="if-room">Room</label>
          <select id="if-room" value={f.roomId} onChange={set('roomId')}>
            <option value="">Unassigned</option>
            {rooms.map(r => <option key={r.id} value={r.id}>{r.name}</option>)}
          </select>
        </div>
        <div className="hx-field"><label htmlFor="if-cat">Category</label>
          <select id="if-cat" value={f.category} onChange={set('category')}>{CATEGORIES.map(c => <option key={c} value={c}>{categoryLabel(c)}</option>)}</select>
        </div>
        <div className="hx-field"><label htmlFor="if-brand">Brand</label><input id="if-brand" value={f.brand} onChange={set('brand')} maxLength={60} /></div>
        <div className="hx-field"><label htmlFor="if-model">Model</label><input id="if-model" value={f.model} onChange={set('model')} maxLength={80} /></div>
        <div className="hx-field"><label htmlFor="if-serial">Serial number</label><input id="if-serial" value={f.serialNumber} onChange={set('serialNumber')} maxLength={80} /></div>
        <div className="hx-field"><label htmlFor="if-qty">Quantity</label><input id="if-qty" inputMode="numeric" value={f.quantity} onChange={set('quantity')} /></div>
        <div className="hx-field"><label htmlFor="if-date">Purchase date</label><input id="if-date" type="date" value={f.purchaseDate} onChange={set('purchaseDate')} /></div>
        <div className="hx-field"><label htmlFor="if-price">Purchase price (each)</label><input id="if-price" inputMode="decimal" value={f.purchasePrice} onChange={set('purchasePrice')} /></div>
        <div className="hx-field"><label htmlFor="if-pcur">Purchase currency</label><input id="if-pcur" value={f.purchaseCurrency} onChange={set('purchaseCurrency')} maxLength={3} /></div>
        <div className="hx-field">
          <label htmlFor="if-est">{isEstimate ? 'Estimated value (each) · AI estimate' : 'Estimated value (each)'}</label>
          <input id="if-est" inputMode="decimal" value={f.estimatedValue} onChange={set('estimatedValue')} />
          <span className="hx-hint">{isEstimate ? 'Suggested from a photo. Type your own value to replace it.' : 'Today’s replacement value, if different from the price paid.'}</span>
        </div>
        <div className="hx-field"><label htmlFor="if-ecur">Estimate currency</label><input id="if-ecur" value={f.estimatedCurrency} onChange={set('estimatedCurrency')} maxLength={3} /></div>
        <div className="hx-field wide"><label htmlFor="if-notes">Notes</label><textarea id="if-notes" value={f.notes} onChange={set('notes')} maxLength={2000} /></div>
        <PhotoField label="Photo" value={photo} existingUrl={item && !removePhoto ? item.imageUrl : null} onChange={setPhoto} onRemoveExisting={() => setRemovePhoto(true)} />
        <div className="hx-form-actions">
          <button type="button" className="hx-btn" onClick={onClose}>Cancel</button>
          <button type="submit" className="hx-btn hx-btn-primary" disabled={saving}>{saving ? 'Saving…' : 'Save item'}</button>
        </div>
      </form>
    </Dialog>
  )
}
