import { useEffect, useState, type ReactNode } from 'react'
import PhosphorIcon from '../components/PhosphorIcon'
import api from '../services/api'
import Dialog from '../home/Dialog'
import { apiError, formatMoney } from '../home/homeUtils'
import type { Item, LinkSuggestion, LinkSuggestions } from './types'

interface Props { item: Item; onClose: () => void; onSaved: () => void }

/** Suggested receipts and warranties for an item; the user confirms each link. Stays open so both can be linked. */
export default function LinkDialog({ item: initial, onClose, onSaved }: Props) {
  const [item, setItem] = useState<Item>(initial)
  const [data, setData] = useState<LinkSuggestions | null>(null)
  const [error, setError] = useState('')
  const [saving, setSaving] = useState(false)

  useEffect(() => {
    let live = true
    api.get(`/inventory/items/${item.id}/link-suggestions`)
      .then(r => { if (live) setData(r.data as LinkSuggestions) })
      .catch(e => { if (live) setError(apiError(e, "Couldn't look for matches.")) })
    return () => { live = false }
  }, [item.id])

  const link = async (receiptId: number | null, warrantyId: number | null) => {
    setSaving(true); setError('')
    try { const { data } = await api.put(`/inventory/items/${item.id}/links`, { receiptId, warrantyId }); setItem(data as Item); onSaved() }
    catch (e) { setError(apiError(e, "Couldn't save the link.")) }
    finally { setSaving(false) }
  }

  const section = (title: string, current: string | null, list: LinkSuggestion[], kind: 'receipt' | 'warranty', empty: ReactNode) => (
    <div className="hx-card">
      <h3>{title}</h3>
      {current && (
        <div className="hx-row" style={{ marginBottom: 10 }}>
          <div className="hx-row-main"><strong>Linked: {current}</strong></div>
          <button type="button" className="hx-btn hx-btn-small" disabled={saving}
            onClick={() => link(kind === 'receipt' ? null : item.receipt?.id ?? null, kind === 'warranty' ? null : item.warranty?.id ?? null)}>Unlink</button>
        </div>
      )}
      {!data ? <div className="hx-loading"><span className="hx-spin" /> Looking…</div> : list.length === 0 ? <p className="hx-muted">{empty}</p> : (
        <ul className="hx-list">
          {list.map(s => (
            <li key={s.id} className="hx-row">
              <div className="hx-row-main"><strong>{s.label}</strong><span className="hx-muted">{[s.date, s.reason].filter(Boolean).join(' · ')}</span></div>
              <button type="button" className="hx-btn hx-btn-small" disabled={saving}
                onClick={() => link(kind === 'receipt' ? s.id : item.receipt?.id ?? null, kind === 'warranty' ? s.id : item.warranty?.id ?? null)}>
                <PhosphorIcon className="bi bi-link-45deg" /> Link
              </button>
            </li>
          ))}
        </ul>
      )}
    </div>
  )

  const r = item.receipt
  const w = item.warranty
  return (
    <Dialog title={`Receipt and warranty for ${item.name}`} onClose={onClose}>
      {error && <div className="hx-alert hx-alert-error" role="alert">{error}</div>}
      {section('Receipt', r ? [r.merchant, r.purchaseDate, formatMoney(r.total, r.currency)].filter(Boolean).join(' · ') : null, data?.receipts ?? [], 'receipt',
        data && !data.moneyManager.available ? data.moneyManager.note : 'No matching receipts. Receipts you snap in Money Manager show up here.')}
      {section('Warranty', w ? [w.brand, w.product, w.expiryDate && `${w.status === 'expired' ? 'expired' : 'until'} ${w.expiryDate}`].filter(Boolean).join(' · ') : null, data?.warranties ?? [], 'warranty',
        data && !data.moneyManager.available ? data.moneyManager.note : 'No matching warranties. Warranties you save in Money Manager show up here.')}
      <div className="hx-form-actions" style={{ display: 'flex' }}><button type="button" className="hx-btn" onClick={onClose}>Done</button></div>
    </Dialog>
  )
}
