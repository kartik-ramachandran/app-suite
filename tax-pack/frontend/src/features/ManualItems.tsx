import { useCallback, useEffect, useState } from 'react'
import { PencilSimpleIcon, PlusIcon, TrashIcon } from '@phosphor-icons/react'
import api from '../services/api'
import { apiError, isoDay, shortDate } from '../lib/format'
import { amount as fmt, type ManualItem } from './types'

interface Props { categories: string[]; onChanged: () => void }
interface Draft { date: string; merchant: string; amount: string; currency: string; category: string; notes: string }

const CURRENCY_KEY = 'taxpack.currency'
function lastCurrency(): string { try { return localStorage.getItem(CURRENCY_KEY) || 'NZD' } catch { return 'NZD' } }
const blank = (category: string): Draft => ({ date: isoDay(new Date()), merchant: '', amount: '', currency: lastCurrency(), category, notes: '' })

/** Spending not recorded in another app (cash, a one-off invoice): entered, edited and removed here. */
export default function ManualItems({ categories, onChanged }: Props) {
  const [items, setItems] = useState<ManualItem[] | null>(null)
  const [error, setError] = useState('')
  const [notice, setNotice] = useState('')
  const [editing, setEditing] = useState<number | 'new' | null>(null)
  const [draft, setDraft] = useState<Draft>(() => blank('Other'))
  const [saving, setSaving] = useState(false)

  const fetchItems = useCallback(() => api.get<ManualItem[]>('/tax-pack/manual').then(r => r.data), [])
  useEffect(() => {
    let live = true
    fetchItems().then(d => { if (live) setItems(d) }).catch(e => { if (live) setError(apiError(e, 'Could not load the items you entered.')) })
    return () => { live = false }
  }, [fetchItems])
  const reload = async () => { setItems(await fetchItems()); onChanged() }

  const save = async () => {
    const value = Number(draft.amount)
    if (!draft.merchant.trim()) { setError('Say who you paid.'); return }
    if (!Number.isFinite(value) || value <= 0) { setError('Enter the amount as a number above 0.'); return }
    setSaving(true); setError('')
    try { localStorage.setItem(CURRENCY_KEY, draft.currency) } catch { /* private mode */ }
    const body = { date: draft.date, merchant: draft.merchant.trim(), amount: value, currency: draft.currency, category: draft.category, notes: draft.notes }
    try {
      if (editing === 'new') await api.post('/tax-pack/manual', body)
      else await api.put(`/tax-pack/manual/${editing}`, body)
      setNotice(editing === 'new' ? 'Expense added.' : 'Changes saved.')
      setEditing(null)
      await reload()
    } catch (e) { setError(apiError(e, 'Could not save that expense.')) }
    finally { setSaving(false) }
  }

  const remove = async (i: ManualItem) => {
    if (!window.confirm(`Delete ${i.merchant} (${shortDate(i.date)})?`)) return
    try { await api.delete(`/tax-pack/manual/${i.id}`); setNotice(`${i.merchant} deleted.`); await reload() }
    catch (e) { setError(apiError(e, 'Could not delete that expense.')) }
  }

  const form = (
    <div className="ldg-dialog" role="group" aria-label={editing === 'new' ? 'Add an expense' : 'Edit expense'}>
      <div className="ldg-form">
        <label className="ldg-field"><span>Date</span><input className="ldg-input" type="date" value={draft.date} onChange={e => setDraft({ ...draft, date: e.target.value })} /></label>
        <label className="ldg-field" style={{ flex: '2 1 220px' }}><span>Paid to</span><input className="ldg-input" value={draft.merchant} maxLength={120} onChange={e => setDraft({ ...draft, merchant: e.target.value })} /></label>
        <label className="ldg-field"><span>Amount</span><input className="ldg-input" inputMode="decimal" value={draft.amount} onChange={e => setDraft({ ...draft, amount: e.target.value })} /></label>
        <label className="ldg-field"><span>Currency</span><input className="ldg-input" value={draft.currency} maxLength={3} onChange={e => setDraft({ ...draft, currency: e.target.value.toUpperCase() })} /></label>
        <label className="ldg-field"><span>Category</span>
          <select className="ldg-select" value={draft.category} onChange={e => setDraft({ ...draft, category: e.target.value })}>
            {categories.map(c => <option key={c} value={c}>{c}</option>)}
          </select></label>
        <label className="ldg-field" style={{ flex: '1 1 100%' }}><span>Notes</span><input className="ldg-input" value={draft.notes} maxLength={500} onChange={e => setDraft({ ...draft, notes: e.target.value })} /></label>
      </div>
      <div className="ldg-row" style={{ marginTop: 12 }}>
        <button className="ldg-btn primary" type="button" onClick={save} disabled={saving}>{saving ? 'Saving…' : 'Save'}</button>
        <button className="ldg-btn" type="button" onClick={() => setEditing(null)}>Cancel</button>
      </div>
    </div>
  )

  return (
    <section className="ldg-section no-print" aria-labelledby="man-h">
      <div className="ldg-spread">
        <h2 id="man-h">Expenses you add here</h2>
        <button className="ldg-btn" type="button" onClick={() => { setDraft(blank(categories.includes('Other') ? 'Other' : categories[0])); setEditing('new'); setNotice('') }}>
          <PlusIcon aria-hidden="true" /> Add an expense
        </button>
      </div>
      <p className="ldg-muted">For spending no other app recorded: cash, a one-off invoice. They count in the tax pack like everything else.</p>
      {notice && <div className="ldg-note" role="status">{notice}</div>}
      {error && <div className="ldg-error" role="alert">{error}</div>}
      {editing === 'new' && form}
      {items === null && !error && <p className="ldg-muted" role="status">Loading…</p>}
      {items?.length === 0 && editing !== 'new' && <p className="ldg-muted">Nothing added here yet.</p>}
      <ul className="ldg-list">
        {items?.map(i => (
          <li key={i.id} className="ldg-item">
            {editing === i.id ? form : (
              <div className="ldg-spread">
                <div>
                  <div className="ldg-item-title">{i.merchant}</div>
                  <div className="ldg-muted ldg-small">{shortDate(i.date)} · {fmt(i.amount, i.currency)} · {i.category}{i.notes ? ` · ${i.notes}` : ''}</div>
                </div>
                <div className="ldg-row">
                  <button className="ldg-btn small" type="button" aria-label={`Edit ${i.merchant}`}
                    onClick={() => { setDraft({ date: i.date, merchant: i.merchant, amount: String(i.amount), currency: i.currency, category: i.category, notes: i.notes ?? '' }); setEditing(i.id); setNotice('') }}>
                    <PencilSimpleIcon aria-hidden="true" /> Edit
                  </button>
                  <button className="ldg-btn small danger" type="button" aria-label={`Delete ${i.merchant}`} onClick={() => remove(i)}><TrashIcon aria-hidden="true" /></button>
                </div>
              </div>
            )}
          </li>
        ))}
      </ul>
    </section>
  )
}
