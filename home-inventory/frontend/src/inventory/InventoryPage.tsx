import { useCallback, useEffect, useState } from 'react'
import { useSearchParams } from 'react-router-dom'
import PhosphorIcon from '../components/PhosphorIcon'
import api from '../services/api'
import AuthImage from '../components/AuthImage'
import Dialog from '../home/Dialog'
import { apiError, formatMoney } from '../home/homeUtils'
import { mainCurrency, totalsText } from './inventoryLogic'
import ItemForm from './ItemForm'
import LinkDialog from './LinkDialog'
import RoomScanDialog from './RoomScanDialog'
import { categoryLabel, type Item, type Room, type Summary } from './types'
import '../home/home.css'

/** Save a blob response as a file. */
function saveBlob(blob: Blob, name: string) {
  const url = URL.createObjectURL(blob)
  const a = document.createElement('a')
  a.href = url; a.download = name
  document.body.appendChild(a); a.click(); a.remove()
  window.setTimeout(() => URL.revokeObjectURL(url), 1000)
}

/** The message inside an error response that was requested as a blob. */
async function blobError(e: unknown, fallback: string): Promise<string> {
  const data = (e as { response?: { data?: unknown } })?.response?.data
  if (data instanceof Blob) {
    try { const j = JSON.parse(await data.text()) as { message?: string; error?: string }; return j.message || j.error || fallback } catch { return fallback }
  }
  return apiError(e, fallback)
}

/** Home Inventory: rooms and belongings for insurance, linked to receipts and warranties. */
export default function InventoryPage() {
  const [params, setParams] = useSearchParams()
  const roomParam = params.get('room')
  const selected: number | 'all' | 'none' = roomParam === 'none' ? 'none' : Number(roomParam) || 'all'


  const [rooms, setRooms] = useState<Room[]>([])
  const [items, setItems] = useState<Item[]>([])
  const [summary, setSummary] = useState<Summary | null>(null)
  const [loading, setLoading] = useState(true)
  const [error, setError] = useState('')
  const [notice, setNotice] = useState('')
  const [itemForm, setItemForm] = useState<{ item?: Item } | null>(null)
  const [roomForm, setRoomForm] = useState<{ room?: Room } | null>(null)
  const [roomName, setRoomName] = useState('')
  const [scanRoom, setScanRoom] = useState<Room | null>(null)
  const [linking, setLinking] = useState<Item | null>(null)
  const [exporting, setExporting] = useState<'' | 'csv' | 'pdf' | 'html'>('')

  const load = useCallback(async () => {
    try {
      const [r, i, s] = await Promise.all([api.get('/inventory/rooms'), api.get('/inventory/items'), api.get('/inventory/summary')])
      setRooms(r.data as Room[]); setItems(i.data as Item[]); setSummary(s.data as Summary); setError('')
    } catch (e) { setError(apiError(e, "Couldn't load your inventory.")) }
    finally { setLoading(false) }
  }, [])
  useEffect(() => { void Promise.resolve().then(load) }, [load])

  const currency = mainCurrency(summary?.totals ?? [])
  const room = typeof selected === 'number' ? rooms.find(r => r.id === selected) ?? null : null
  const shown = items.filter(i => selected === 'all' || (selected === 'none' ? i.roomId == null : i.roomId === selected))
  const roomNames = new Map(rooms.map(r => [r.id, r.name ?? 'Room']))
  const select = (v: number | 'all' | 'none') => setParams(v === 'all' ? {} : { room: String(v) })

  const exportFile = async (kind: 'csv' | 'pdf' | 'html') => {
    setExporting(kind); setError('')
    try {
      const url = kind === 'csv' ? '/inventory/export/csv' : `/inventory/export/report?format=${kind}`
      const { data } = await api.get(url, { responseType: 'blob' })
      const date = new Date().toISOString().slice(0, 10)
      saveBlob(data as Blob, `home-inventory-${date}.${kind}`)
    } catch (e) { setError(await blobError(e, "Couldn't export.")) }
    finally { setExporting('') }
  }

  const saveRoom = async () => {
    const name = roomName.trim()
    if (!name) return
    try {
      if (roomForm?.room) await api.put(`/inventory/rooms/${roomForm.room.id}`, { name, notes: roomForm.room.notes })
      else { const { data } = await api.post('/inventory/rooms', { name }); select((data as Room).id) }
      setRoomForm(null); setRoomName(''); await load()
    } catch (e) { setError(apiError(e, "Couldn't save the room.")) }
  }

  const deleteRoom = async (r: Room) => {
    if (!window.confirm(`Delete ${r.name}? Its items are kept as unassigned.`)) return
    try { await api.delete(`/inventory/rooms/${r.id}`); select('all'); await load() }
    catch (e) { setError(apiError(e, "Couldn't delete the room.")) }
  }

  const deleteItem = async (i: Item) => {
    if (!window.confirm(`Delete ${i.name}?`)) return
    try { await api.delete(`/inventory/items/${i.id}`); await load() }
    catch (e) { setError(apiError(e, "Couldn't delete the item.")) }
  }

  return (
    <div className="hx-page">
      <div className="hx-hero">
        <h1><PhosphorIcon className="bi bi-box-seam" /> Home Inventory</h1>
        <p>A list of what you own, room by room, for your contents insurance. Photograph a room to list what's in it, link items to receipts and warranties you've saved, and export a report for your insurer.</p>
      </div>

      {error && <div className="hx-alert hx-alert-error" role="alert">{error}<button type="button" className="hx-btn hx-btn-small" onClick={() => setError('')}>Dismiss</button></div>}
      {notice && <div className="hx-alert hx-alert-ok" role="status">{notice}<button type="button" className="hx-btn hx-btn-small" onClick={() => setNotice('')}>Dismiss</button></div>}

      {summary && summary.itemCount > 0 && (
        <div className="hx-card">
          <dl className="hx-facts">
            <div><dt>Total value</dt><dd><strong>{totalsText(summary.totals)}</strong></dd></div>
            <div><dt>Items</dt><dd>{summary.itemCount}</dd></div>
            <div><dt>AI estimates</dt><dd>{summary.estimatedCount}</dd></div>
            {summary.unvaluedCount > 0 && <div><dt>Without a value</dt><dd>{summary.unvaluedCount}</dd></div>}
          </dl>
        </div>
      )}

      <div className="hx-toolbar">
        <div className="hx-toolbar-actions">
          <button type="button" className="hx-btn hx-btn-primary" onClick={() => { setRoomName(''); setRoomForm({}) }}><PhosphorIcon className="bi bi-plus-lg" /> Add room</button>
          <button type="button" className="hx-btn" onClick={() => setItemForm({})}><PhosphorIcon className="bi bi-plus-lg" /> Add item</button>
        </div>
        <div className="hx-toolbar-actions">
          <button type="button" className="hx-btn" disabled={!!exporting || items.length === 0} onClick={() => exportFile('csv')}><PhosphorIcon className="bi bi-filetype-csv" /> {exporting === 'csv' ? 'Exporting…' : 'CSV'}</button>
          <button type="button" className="hx-btn" disabled={!!exporting || items.length === 0 || summary?.pdfAvailable === false}
            title={summary?.pdfAvailable === false ? 'PDF needs Chrome, Chromium or Edge on this computer. Use the printable report and print it to PDF.' : undefined} onClick={() => exportFile('pdf')}><PhosphorIcon className="bi bi-file-earmark-pdf" /> {exporting === 'pdf' ? 'Preparing…' : 'Insurance report (PDF)'}</button>
          <button type="button" className="hx-btn" disabled={!!exporting || items.length === 0} onClick={() => exportFile('html')}><PhosphorIcon className="bi bi-printer" /> {exporting === 'html' ? 'Preparing…' : 'Printable HTML'}</button>
        </div>
      </div>

      {loading ? <div className="hx-loading"><span className="hx-spin" /> Loading…</div> : (
        <>
          <div className="hx-tabs" role="tablist" aria-label="Rooms">
            <button type="button" role="tab" className="hx-tab" aria-selected={selected === 'all'} onClick={() => select('all')}>All rooms</button>
            {rooms.map(r => (
              <button key={r.id} type="button" role="tab" className="hx-tab" aria-selected={selected === r.id} onClick={() => select(r.id)}>
                {r.name} <span className="hx-muted hx-small">{r.itemCount}</span>
              </button>
            ))}
            {(summary?.unassigned.count ?? 0) > 0 && <button type="button" role="tab" className="hx-tab" aria-selected={selected === 'none'} onClick={() => select('none')}>Unassigned</button>}
          </div>

          {selected === 'all' && rooms.length > 0 && (
            <ul className="hx-grid hx-list" style={{ display: 'grid', marginBottom: 18 }}>
              {rooms.map(r => (
                <li key={r.id}>
                  <button type="button" className="hx-card-btn" onClick={() => select(r.id)} aria-label={`Open ${r.name}`}>
                    <div className="hx-card-photo">{r.imageUrl ? <AuthImage src={r.imageUrl} alt={`Photo of ${r.name}`} /> : <PhosphorIcon className="bi bi-door-open" />}</div>
                    <div className="hx-card-body">
                      <strong>{r.name}</strong>
                      <span className="hx-muted">{r.itemCount} item{r.itemCount === 1 ? '' : 's'} · {totalsText(r.totals)}</span>
                    </div>
                  </button>
                </li>
              ))}
            </ul>
          )}

          {room && (
            <div className="hx-card">
              <div className="hx-toolbar" style={{ marginBottom: 0 }}>
                <div><h2 style={{ margin: 0 }}>{room.name}</h2><span className="hx-muted">{room.itemCount} items · {totalsText(room.totals)}</span></div>
                <div className="hx-toolbar-actions">
                  <button type="button" className="hx-btn hx-btn-primary" onClick={() => setScanRoom(room)}><PhosphorIcon className="bi bi-camera" /> Photograph this room</button>
                  <button type="button" className="hx-btn" onClick={() => { setRoomName(room.name ?? ''); setRoomForm({ room }) }}><PhosphorIcon className="bi bi-pencil" /> Rename</button>
                  <button type="button" className="hx-btn hx-btn-danger" onClick={() => deleteRoom(room)}><PhosphorIcon className="bi bi-trash" /> Delete room</button>
                </div>
              </div>
            </div>
          )}

          {rooms.length === 0 && items.length === 0 ? (
            <div className="hx-empty"><PhosphorIcon className="bi bi-box-seam" /><p>Nothing listed yet. Add a room, then photograph it to list what's there, or add items one by one.</p></div>
          ) : shown.length === 0 ? (
            <p className="hx-muted">{room ? 'No items in this room yet. Photograph it or add items.' : 'No items here yet.'}</p>
          ) : (
            <ul className="hx-list" aria-label="Items">
              {shown.map(i => (
                <li key={i.id} className="hx-row">
                  {i.imageUrl ? <AuthImage className="hx-thumb" src={i.imageUrl} alt={`Photo of ${i.name}`} /> : <span className="hx-thumb" aria-hidden="true" />}
                  <div className="hx-row-main">
                    <strong>{i.name}{i.quantity > 1 ? ` × ${i.quantity}` : ''}</strong>
                    <span className="hx-muted">
                      {[categoryLabel(i.category), [i.brand, i.model].filter(Boolean).join(' '), i.serialNumber && `S/N ${i.serialNumber}`, selected === 'all' && (i.roomId ? roomNames.get(i.roomId) : 'Unassigned')].filter(Boolean).join(' · ')}
                    </span>
                    <span className="hx-muted hx-small">
                      {i.purchasePrice != null && `Paid ${formatMoney(i.purchasePrice, i.purchaseCurrency)}${i.purchaseDate ? ` on ${i.purchaseDate}` : ''}`}
                      {i.receipt && <> · <PhosphorIcon className="bi bi-receipt" /> {i.receipt.merchant}</>}
                      {i.warranty && <> · <span className={`hx-badge ${i.warranty.status === 'active' ? 'ok' : 'neutral'}`}>Warranty {i.warranty.status === 'active' ? `to ${i.warranty.expiryDate}` : 'expired'}</span></>}
                    </span>
                  </div>
                  <span className="hx-due">
                    {i.value ? <><strong>{formatMoney(i.value.amount, i.value.currency)}</strong>{i.value.estimate && <span className="hx-badge soon" title="Suggested by AI from a photo">AI estimate</span>}</> : <span className="hx-muted">No value</span>}
                  </span>
                  <div className="hx-row-actions">
                    <button type="button" className="hx-icon-btn" aria-label={`Link a receipt or warranty to ${i.name}`} onClick={() => setLinking(i)}><PhosphorIcon className="bi bi-link-45deg" /></button>
                    <button type="button" className="hx-icon-btn" aria-label={`Edit ${i.name}`} onClick={() => setItemForm({ item: i })}><PhosphorIcon className="bi bi-pencil" /></button>
                    <button type="button" className="hx-icon-btn danger" aria-label={`Delete ${i.name}`} onClick={() => deleteItem(i)}><PhosphorIcon className="bi bi-trash" /></button>
                  </div>
                </li>
              ))}
            </ul>
          )}
        </>
      )}

      {roomForm && (
        <Dialog title={roomForm.room ? 'Rename room' : 'Add a room'} onClose={() => setRoomForm(null)}>
          <form className="hx-form" onSubmit={e => { e.preventDefault(); void saveRoom() }}>
            <div className="hx-field wide"><label htmlFor="room-name">Room name</label><input id="room-name" required value={roomName} onChange={e => setRoomName(e.target.value)} maxLength={80} placeholder="Lounge" /></div>
            <div className="hx-form-actions">
              <button type="button" className="hx-btn" onClick={() => setRoomForm(null)}>Cancel</button>
              <button type="submit" className="hx-btn hx-btn-primary">Save</button>
            </div>
          </form>
        </Dialog>
      )}
      {itemForm && <ItemForm item={itemForm.item} rooms={rooms} roomId={typeof selected === 'number' ? selected : null} currency={currency}
        onClose={() => setItemForm(null)} onSaved={() => { setItemForm(null); void load() }} />}
      {scanRoom && <RoomScanDialog room={scanRoom} currency={currency} onClose={() => setScanRoom(null)}
        onSaved={n => { setScanRoom(null); setNotice(`Added ${n} item${n === 1 ? '' : 's'} to ${scanRoom.name}.`); void load() }} />}
      {linking && <LinkDialog item={linking} onClose={() => setLinking(null)} onSaved={() => { void load() }} />}
    </div>
  )
}
