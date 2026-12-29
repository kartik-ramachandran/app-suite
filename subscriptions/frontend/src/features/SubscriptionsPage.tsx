import { useCallback, useEffect, useState } from 'react'
import { ClockCounterClockwiseIcon, PencilSimpleIcon, PlusIcon, RepeatIcon, TrashIcon } from '@phosphor-icons/react'
import api from '../services/api'
import StatementImport from './StatementImport'
import { apiError, daysFromToday, money, shortDate } from '../lib/format'
import { CADENCE_LABELS, CATEGORY_LABELS, CURRENCIES, FLAG_LABELS } from './labels'
import type { Subscription, SubscriptionList } from './types'

interface Draft { name: string; category: string; cadence: string; amount: string; currency: string; nextExpected: string; status: string; notes: string }
const EMPTY: Draft = { name: '', category: 'other', cadence: 'monthly', amount: '', currency: 'USD', nextExpected: '', status: 'active', notes: '' }

function toDraft(s: Subscription): Draft {
  return { name: s.name, category: s.category, cadence: s.cadence, amount: String(s.amount), currency: s.currency, nextExpected: s.nextExpected ?? '', status: s.status, notes: s.notes ?? '' }
}

type Filter = 'active' | 'review' | 'all'

function dueIn(iso: string): string {
  const d = daysFromToday(iso)
  return d === 0 ? 'today' : d === 1 ? 'tomorrow' : d > 0 ? `in ${d} days` : `${-d} days ago`
}

export default function SubscriptionsPage() {
  const [data, setData] = useState<SubscriptionList | null>(null)
  const [loading, setLoading] = useState(true)
  const [error, setError] = useState('')
  const [notice, setNotice] = useState('')
  const [filter, setFilter] = useState<Filter>('active')
  const [editing, setEditing] = useState<number | 'new' | null>(null)
  const [draft, setDraft] = useState<Draft>(EMPTY)
  const [saving, setSaving] = useState(false)
  const [history, setHistory] = useState<Subscription | null>(null)

  const fetchList = useCallback(() => api.get<SubscriptionList>('/subscriptions').then(r => r.data), [])
  const load = useCallback(async () => {
    try { setData(await fetchList()); setError('') }
    catch (e) { setError(apiError(e, 'Could not load your subscriptions.')) }
    finally { setLoading(false) }
  }, [fetchList])
  useEffect(() => {
    let live = true
    fetchList()
      .then(d => { if (live) { setData(d); setError('') } })
      .catch(e => { if (live) setError(apiError(e, 'Could not load your subscriptions.')) })
      .finally(() => { if (live) setLoading(false) })
    return () => { live = false }
  }, [fetchList])

  const categories = data?.categories ?? Object.keys(CATEGORY_LABELS)
  const cadences = data?.cadences ?? Object.keys(CADENCE_LABELS)

  const startNew = () => { setDraft(EMPTY); setEditing('new'); setNotice('') }
  const startEdit = (s: Subscription) => { setDraft(toDraft(s)); setEditing(s.id); setNotice('') }

  const save = async () => {
    const amount = Number(draft.amount)
    if (!draft.name.trim()) { setError('Give the subscription a name.'); return }
    if (!Number.isFinite(amount) || amount < 0) { setError('Enter the amount as a number.'); return }
    setSaving(true); setError('')
    const body = { name: draft.name.trim(), category: draft.category, cadence: draft.cadence, amount, currency: draft.currency, nextExpected: draft.nextExpected, status: draft.status, notes: draft.notes }
    try {
      if (editing === 'new') await api.post('/subscriptions', body)
      else await api.put(`/subscriptions/${editing}`, body)
      setEditing(null)
      setNotice(editing === 'new' ? 'Subscription added.' : 'Changes saved.')
      await load()
    } catch (e) { setError(apiError(e, 'Could not save that subscription.')) }
    finally { setSaving(false) }
  }

  const remove = async (s: Subscription) => {
    if (!window.confirm(`Delete ${s.name} and its charge history?`)) return
    try { await api.delete(`/subscriptions/${s.id}`); setNotice(`${s.name} deleted.`); await load() }
    catch (e) { setError(apiError(e, 'Could not delete that subscription.')) }
  }

  const review = async (s: Subscription, decision: 'keep' | 'cancel' | 'later') => {
    try {
      await api.post(`/subscriptions/${s.id}/review`, { decision })
      setNotice(decision === 'keep' ? `Keeping ${s.name}.` : decision === 'cancel' ? `${s.name} marked cancelled. Its history is kept.` : `We'll ask about ${s.name} again in 30 days.`)
      await load()
    } catch (e) { setError(apiError(e, 'Could not save that.')) }
  }

  const showHistory = async (s: Subscription) => {
    try { const { data } = await api.get<Subscription>(`/subscriptions/${s.id}`); setHistory(data) }
    catch (e) { setError(apiError(e, 'Could not load the charge history.')) }
  }

  const items = (data?.items ?? []).filter(s => filter === 'all' ? true : filter === 'review' ? s.flags.length > 0 && s.status === 'active' : s.status !== 'cancelled')
  const reviewCount = (data?.items ?? []).filter(s => s.flags.length > 0 && s.status === 'active').length

  const form = (
    <div className="ldg-dialog" role="group" aria-label={editing === 'new' ? 'Add a subscription' : 'Edit subscription'}>
      <div className="ldg-form">
        <label className="ldg-field" style={{ flex: '2 1 220px' }}><span>Name</span>
          <input className="ldg-input" value={draft.name} maxLength={120} onChange={e => setDraft({ ...draft, name: e.target.value })} autoFocus /></label>
        <label className="ldg-field"><span>Category</span>
          <select className="ldg-select" value={draft.category} onChange={e => setDraft({ ...draft, category: e.target.value })}>
            {categories.map(c => <option key={c} value={c}>{CATEGORY_LABELS[c] ?? c}</option>)}</select></label>
        <label className="ldg-field"><span>Charged</span>
          <select className="ldg-select" value={draft.cadence} onChange={e => setDraft({ ...draft, cadence: e.target.value })}>
            {cadences.map(c => <option key={c} value={c}>{CADENCE_LABELS[c] ?? c}</option>)}</select></label>
        <label className="ldg-field"><span>Amount</span>
          <input className="ldg-input" inputMode="decimal" value={draft.amount} onChange={e => setDraft({ ...draft, amount: e.target.value })} /></label>
        <label className="ldg-field"><span>Currency</span>
          <select className="ldg-select" value={draft.currency} onChange={e => setDraft({ ...draft, currency: e.target.value })}>
            {Array.from(new Set([draft.currency, ...CURRENCIES])).map(c => <option key={c} value={c}>{c}</option>)}</select></label>
        <label className="ldg-field"><span>Next charge</span>
          <input className="ldg-input" type="date" value={draft.nextExpected} onChange={e => setDraft({ ...draft, nextExpected: e.target.value })} /></label>
        {editing !== 'new' && (
          <label className="ldg-field"><span>Status</span>
            <select className="ldg-select" value={draft.status} onChange={e => setDraft({ ...draft, status: e.target.value })}>
              <option value="active">Active</option><option value="paused">Paused</option><option value="cancelled">Cancelled</option></select></label>
        )}
        <label className="ldg-field" style={{ flex: '1 1 100%' }}><span>Notes</span>
          <input className="ldg-input" value={draft.notes} maxLength={1000} onChange={e => setDraft({ ...draft, notes: e.target.value })} /></label>
      </div>
      <div className="ldg-row" style={{ marginTop: 12 }}>
        <button className="ldg-btn primary" type="button" onClick={save} disabled={saving}>{saving ? 'Saving…' : 'Save'}</button>
        <button className="ldg-btn" type="button" onClick={() => setEditing(null)}>Cancel</button>
      </div>
    </div>
  )

  return (
    <div className="ldg-page">
      <h1>Subscriptions</h1>
      <p className="ldg-lede">Find the recurring charges in your bank statements, see what they cost a month and a year, and decide which you still use.</p>

      {notice && <div className="ldg-note" role="status">{notice}</div>}
      {error && <div className="ldg-error" role="alert">{error}</div>}

      {data && data.totals.length > 0 && (
        <section className="ldg-section" aria-labelledby="tot-h">
          <h2 id="tot-h">What you spend</h2>
          {data.totals.map(t => {
            const max = Math.max(...t.byCategory.map(c => c.monthly), 0.01)
            return (
              <div key={t.currency} style={{ marginBottom: 14 }}>
                <div className="ldg-cards">
                  <div className="ldg-stat"><div className="label">Monthly ({t.currency})</div><div className="value">{money(t.monthly, t.currency)}</div><div className="sub">{t.count} active</div></div>
                  <div className="ldg-stat"><div className="label">Yearly ({t.currency})</div><div className="value">{money(t.yearly, t.currency)}</div></div>
                </div>
                <h3>By category</h3>
                <div className="ldg-bars">
                  {t.byCategory.map(c => (
                    <div key={c.category} className="ldg-bar">
                      <span className="name">{CATEGORY_LABELS[c.category] ?? c.category}</span>
                      <span className="track" aria-hidden="true"><span className="fill" style={{ width: `${(c.monthly / max) * 100}%`, display: 'block' }} /></span>
                      <span className="amt">{money(c.monthly, t.currency)}/mo</span>
                    </div>
                  ))}
                </div>
              </div>
            )
          })}
        </section>
      )}

      <section className="ldg-section" aria-labelledby="list-h">
        <div className="ldg-spread">
          <h2 id="list-h">Your subscriptions</h2>
          <button className="ldg-btn" type="button" onClick={startNew}><PlusIcon aria-hidden="true" /> Add manually</button>
        </div>
        {editing === 'new' && form}
        <div className="ldg-tabs" role="group" aria-label="Show">
          <button type="button" className="ldg-tab" aria-pressed={filter === 'active'} onClick={() => setFilter('active')}>Current</button>
          <button type="button" className="ldg-tab" aria-pressed={filter === 'review'} onClick={() => setFilter('review')}>Needs a look ({reviewCount})</button>
          <button type="button" className="ldg-tab" aria-pressed={filter === 'all'} onClick={() => setFilter('all')}>All, including cancelled</button>
        </div>

        {loading && <p className="ldg-muted" role="status">Loading…</p>}
        {!loading && !error && items.length === 0 && (
          <div className="ldg-empty"><RepeatIcon aria-hidden="true" />
            {data?.items.length ? 'Nothing here with this filter.' : 'No subscriptions yet. Upload a bank statement below, or add one manually.'}</div>
        )}
        <ul className="ldg-list">
          {items.map(s => (
            <li key={s.id} className={`ldg-item${s.status !== 'active' ? ' dim' : ''}`}>
              {editing === s.id ? form : (
                <>
                  <div className="ldg-spread">
                    <div>
                      <div className="ldg-item-title">{s.name}</div>
                      <div className="ldg-muted ldg-small">
                        {CATEGORY_LABELS[s.category] ?? s.category} · {CADENCE_LABELS[s.cadence] ?? s.cadence} {money(s.amount, s.currency)}
                        {' '}· {money(s.monthlyCost, s.currency)}/mo · {money(s.yearlyCost, s.currency)}/yr
                      </div>
                      <div className="ldg-muted ldg-small">
                        {s.firstSeen ? <>Seen {shortDate(s.firstSeen)} – {shortDate(s.lastSeen)} · </> : null}
                        {s.status === 'active' ? <>Next charge {shortDate(s.nextExpected)}{s.nextExpected ? ` (${dueIn(s.nextExpected)})` : ''}</> : <>Status: {s.status}</>}
                      </div>
                    </div>
                    <div className="ldg-row">
                      <button className="ldg-btn small" type="button" onClick={() => startEdit(s)} aria-label={`Edit ${s.name}`}><PencilSimpleIcon aria-hidden="true" /> Edit</button>
                      {s.chargeCount > 0 && <button className="ldg-btn small" type="button" onClick={() => showHistory(s)} aria-label={`Charge history for ${s.name}`}><ClockCounterClockwiseIcon aria-hidden="true" /> {s.chargeCount}</button>}
                      <button className="ldg-btn small danger" type="button" onClick={() => remove(s)} aria-label={`Delete ${s.name}`}><TrashIcon aria-hidden="true" /></button>
                    </div>
                  </div>
                  <div className="ldg-chips">
                    {s.status !== 'active' && <span className="ldg-chip">{s.status}</span>}
                    {s.amountVaries && <span className="ldg-chip warn">Amount changes</span>}
                    {s.flags.map(f => <span key={f} className={`ldg-chip ${FLAG_LABELS[f]?.tone ?? ''}`}>{FLAG_LABELS[f]?.label ?? f}</span>)}
                    {s.reviewDecision === 'keep' && s.reviewedAt && <span className="ldg-chip ok">Kept {shortDate(s.reviewedAt)}</span>}
                  </div>
                  {s.status === 'active' && (
                    <div className="ldg-row" style={{ marginTop: 8 }} role="group" aria-label={`Still using ${s.name}?`}>
                      <span className="ldg-muted ldg-small">Still using it?</span>
                      <button className="ldg-btn small" type="button" onClick={() => review(s, 'keep')}>Keep</button>
                      <button className="ldg-btn small" type="button" onClick={() => review(s, 'cancel')}>Cancelled it</button>
                      <button className="ldg-btn small" type="button" onClick={() => review(s, 'later')}>Remind me later</button>
                    </div>
                  )}
                  {history?.id === s.id && history.charges && (
                    <div className="ldg-dialog">
                      <div className="ldg-spread"><h3 style={{ margin: 0 }}>Charge history</h3><button className="ldg-btn small" type="button" onClick={() => setHistory(null)}>Close</button></div>
                      <div className="ldg-table-wrap">
                        <table className="ldg-table">
                          <thead><tr><th scope="col">Date</th><th scope="col" className="num">Amount</th></tr></thead>
                          <tbody>{[...history.charges].reverse().map(c => <tr key={c.date + c.amount}><td>{shortDate(c.date)}</td><td className="num">{money(c.amount, s.currency)}</td></tr>)}</tbody>
                        </table>
                      </div>
                    </div>
                  )}
                </>
              )}
            </li>
          ))}
        </ul>
      </section>

      <StatementImport categories={categories} aiAvailable={data?.aiAvailable ?? false} onImported={msg => { setNotice(msg); void load() }} />
    </div>
  )
}
