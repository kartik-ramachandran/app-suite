import { useState } from 'react'
import PhosphorIcon from '../components/PhosphorIcon'
import SnapButton from '../components/SnapButton'
import api from '../services/api'
import { compressImage } from '../utils/imageCompress'
import Dialog from '../home/Dialog'
import { apiError, intOrNull, numOrNull } from '../home/homeUtils'
import { midpoint } from './inventoryLogic'
import { CATEGORIES, categoryLabel, type Room, type SeenItem } from './types'
import { postPhoto } from '../services/aiStatus'

interface Props { room: Room; currency: string; onClose: () => void; onSaved: (added: number) => void }

interface Row { pick: boolean; name: string; category: string; brand: string; quantity: string; value: string; range: string; edited: boolean }

/** Photograph a room, tick the items to keep, edit them, then save. Nothing is saved from the photo alone. */
export default function RoomScanDialog({ room, currency: initialCurrency, onClose, onSaved }: Props) {
  const [currency, setCurrency] = useState(initialCurrency)
  const [photo, setPhoto] = useState<string | null>(null)
  const [rows, setRows] = useState<Row[]>([])
  const [scanning, setScanning] = useState(false)
  const [saving, setSaving] = useState(false)
  const [error, setError] = useState('')

  const scan = async (files: FileList | null) => {
    const file = files?.[0]
    if (!file) return
    setScanning(true); setError('')
    try {
      const imageData = await compressImage(file)
      const data = await postPhoto<unknown>(`/inventory/rooms/${room.id}/scan`, { imageData, currency })
      const items = (data as { items: SeenItem[] }).items
      setPhoto(imageData)
      setRows(items.map(i => ({
        pick: true, name: i.name, category: i.category, brand: i.brand ?? '', quantity: String(i.quantity),
        value: midpoint(i)?.toString() ?? '', edited: false,
        range: i.estimatedLow != null ? `${i.currency} ${i.estimatedLow.toLocaleString()}${i.estimatedHigh != null && i.estimatedHigh !== i.estimatedLow ? `–${i.estimatedHigh.toLocaleString()}` : ''}` : '',
      })))
    } catch (e) { setError(apiError(e, "Couldn't read that photo.")) }
    finally { setScanning(false) }
  }

  const update = (i: number, patch: Partial<Row>) => setRows(list => list.map((r, j) => (j === i ? { ...r, ...patch } : r)))
  const picked = rows.filter(r => r.pick && r.name.trim())

  const save = async () => {
    setSaving(true); setError('')
    try {
      const items = picked.map(r => ({
        name: r.name.trim(), category: r.category, brand: r.brand.trim() || null, quantity: intOrNull(r.quantity) ?? 1,
        estimatedValue: numOrNull(r.value), estimatedCurrency: currency, valueIsEstimate: !r.edited && numOrNull(r.value) != null,
      }))
      const { data } = await api.post('/inventory/items/bulk', { roomId: room.id, items, roomImage: photo })
      onSaved((data as { added: number }).added)
    } catch (e) { setError(apiError(e, "Couldn't add those items.")) }
    finally { setSaving(false) }
  }

  return (
    <Dialog title={`Photograph ${room.name}`} onClose={onClose}>
      <div className="hx-inline" style={{ marginBottom: 12 }}>
        <div className="hx-field" style={{ width: 110 }}>
          <label htmlFor="rs-cur">Currency</label>
          <input id="rs-cur" value={currency} maxLength={3} onChange={e => setCurrency(e.target.value.toUpperCase())} />
        </div>
        <SnapButton onPick={scan} busy={scanning} busyLabel="Looking…" label={rows.length ? 'Try another photo' : 'Take or upload a photo'}
          hint="Stand in a corner so most of the room is in view. You'll choose which items to keep." />
      </div>
      {error && <div className="hx-alert hx-alert-error" role="alert">{error}</div>}
      {photo && <img className="hx-preview" src={photo} alt={`${room.name} photo`} style={{ marginBottom: 12 }} />}
      {rows.length > 0 && (
        <>
          <p className="hx-muted">Values are AI estimates of new replacement cost and will be labelled as estimates. Untick anything you don't want, and correct what's wrong.</p>
          <div className="hx-table-wrap">
            <table className="hx-table">
              <thead><tr><th scope="col">Add</th><th scope="col">Item</th><th scope="col">Category</th><th scope="col">Brand</th><th scope="col">Qty</th><th scope="col">Estimate ({currency})</th></tr></thead>
              <tbody>
                {rows.map((r, i) => (
                  <tr key={i}>
                    <td><input type="checkbox" className="hx-check" style={{ width: 22, height: 22 }} aria-label={`Add ${r.name}`} checked={r.pick} onChange={e => update(i, { pick: e.target.checked })} /></td>
                    <td><div className="hx-field"><input aria-label={`Name of item ${i + 1}`} value={r.name} onChange={e => update(i, { name: e.target.value })} maxLength={120} /></div></td>
                    <td><div className="hx-field">
                      <select aria-label={`Category of ${r.name}`} value={r.category} onChange={e => update(i, { category: e.target.value })}>
                        {CATEGORIES.map(c => <option key={c} value={c}>{categoryLabel(c)}</option>)}
                      </select>
                    </div></td>
                    <td><div className="hx-field"><input aria-label={`Brand of ${r.name}`} value={r.brand} onChange={e => update(i, { brand: e.target.value })} maxLength={60} /></div></td>
                    <td><div className="hx-field" style={{ width: 70 }}><input aria-label={`Quantity of ${r.name}`} inputMode="numeric" value={r.quantity} onChange={e => update(i, { quantity: e.target.value })} /></div></td>
                    <td><div className="hx-field" style={{ width: 120 }}>
                      <input aria-label={`Estimated value of ${r.name}`} inputMode="decimal" value={r.value} onChange={e => update(i, { value: e.target.value, edited: true })} />
                      {r.range && <span className="hx-hint">{r.edited ? 'Your value' : `AI range ${r.range}`}</span>}
                    </div></td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        </>
      )}
      <div className="hx-form-actions" style={{ display: 'flex', marginTop: 14 }}>
        <button type="button" className="hx-btn" onClick={onClose}>Cancel</button>
        <button type="button" className="hx-btn hx-btn-primary" disabled={saving || picked.length === 0} onClick={save}>
          <PhosphorIcon className="bi bi-plus-lg" /> {saving ? 'Adding…' : `Add ${picked.length} item${picked.length === 1 ? '' : 's'}`}
        </button>
      </div>
    </Dialog>
  )
}
