import { useCallback, useEffect, useState } from 'react'
import { PencilSimpleIcon, PlusIcon, TrashIcon } from '@phosphor-icons/react'
import api from '../services/api'
import { apiError } from '../lib/format'
import type { OwnPrice, PriceList } from './types'

interface Draft { model: string; input: string; output: string; notes: string }
const EMPTY: Draft = { model: '', input: '', output: '', notes: '' }

/** The price table estimates come from, and the user's own prices per model (which win). */
export default function PricesPage() {
  const [list, setList] = useState<PriceList | null>(null)
  const [error, setError] = useState('')
  const [notice, setNotice] = useState('')
  const [editing, setEditing] = useState<number | 'new' | null>(null)
  const [draft, setDraft] = useState<Draft>(EMPTY)
  const [saving, setSaving] = useState(false)
  const [filter, setFilter] = useState('')

  const fetchList = useCallback(() => api.get<PriceList>('/usage/prices').then(r => r.data), [])
  useEffect(() => {
    let live = true
    fetchList().then(d => { if (live) setList(d) }).catch(e => { if (live) setError(apiError(e, 'Could not load the prices.')) })
    return () => { live = false }
  }, [fetchList])

  const save = async () => {
    const input = Number(draft.input), output = Number(draft.output)
    if (!draft.model.trim()) { setError('Name the model, as the app records it (for example your Azure deployment name).'); return }
    if (!Number.isFinite(input) || !Number.isFinite(output) || input < 0 || output < 0 || draft.input === '' || draft.output === '') { setError('Enter both prices as numbers, per million tokens.'); return }
    setSaving(true); setError('')
    const body = { model: draft.model.trim(), inputPerMillion: input, outputPerMillion: output, notes: draft.notes }
    try {
      if (editing === 'new') await api.post('/usage/prices', body)
      else await api.put(`/usage/prices/${editing}`, body)
      setNotice(editing === 'new' ? 'Price added.' : 'Price saved.')
      setEditing(null)
      setList(await fetchList())
    } catch (e) { setError(apiError(e, 'Could not save that price.')) }
    finally { setSaving(false) }
  }

  const remove = async (p: OwnPrice) => {
    if (!window.confirm(`Remove your price for ${p.model}? The built-in price is used again.`)) return
    try { await api.delete(`/usage/prices/${p.id}`); setNotice(`Your price for ${p.model} was removed.`); setList(await fetchList()) }
    catch (e) { setError(apiError(e, 'Could not remove that price.')) }
  }

  const form = (
    <div className="ldg-dialog" role="group" aria-label={editing === 'new' ? 'Add a price' : 'Edit price'}>
      <div className="ldg-form">
        <label className="ldg-field" style={{ flex: '2 1 220px' }}><span>Model (or part of its name)</span><input className="ldg-input" value={draft.model} maxLength={100} onChange={e => setDraft({ ...draft, model: e.target.value })} /></label>
        <label className="ldg-field"><span>Input, USD per million</span><input className="ldg-input" inputMode="decimal" value={draft.input} onChange={e => setDraft({ ...draft, input: e.target.value })} /></label>
        <label className="ldg-field"><span>Output, USD per million</span><input className="ldg-input" inputMode="decimal" value={draft.output} onChange={e => setDraft({ ...draft, output: e.target.value })} /></label>
        <label className="ldg-field" style={{ flex: '1 1 100%' }}><span>Notes</span><input className="ldg-input" value={draft.notes} maxLength={300} onChange={e => setDraft({ ...draft, notes: e.target.value })} /></label>
      </div>
      <div className="ldg-row" style={{ marginTop: 12 }}>
        <button className="ldg-btn primary" type="button" onClick={save} disabled={saving}>{saving ? 'Saving…' : 'Save'}</button>
        <button className="ldg-btn" type="button" onClick={() => setEditing(null)}>Cancel</button>
      </div>
    </div>
  )

  const builtIn = (list?.builtIn ?? []).filter(p => !filter || p.model.toLowerCase().includes(filter.toLowerCase()) || (p.provider ?? '').toLowerCase().includes(filter.toLowerCase()))

  return (
    <div className="ldg-page">
      <h1>Prices</h1>
      <p className="ldg-lede">What each model costs per million tokens. Estimates use your own prices first, then the built-in list prices{list ? ` (reviewed ${list.reviewed})` : ''}.</p>
      {notice && <div className="ldg-note" role="status">{notice}</div>}
      {error && <div className="ldg-error" role="alert">{error}</div>}

      <section className="ldg-section" aria-labelledby="own-h">
        <div className="ldg-spread">
          <h2 id="own-h">Your prices</h2>
          <button className="ldg-btn" type="button" onClick={() => { setDraft(EMPTY); setEditing('new'); setNotice('') }}><PlusIcon aria-hidden="true" /> Add a price</button>
        </div>
        <p className="ldg-muted">For a deployment name the built-in table doesn't know, a negotiated rate, or a provider's regional price.</p>
        {editing === 'new' && form}
        {!list && !error && <p className="ldg-muted" role="status">Loading…</p>}
        {list?.own.length === 0 && editing !== 'new' && <p className="ldg-muted">None yet: the built-in prices are used.</p>}
        <ul className="ldg-list">
          {list?.own.map(p => (
            <li key={p.id} className="ldg-item">
              {editing === p.id ? form : (
                <div className="ldg-spread">
                  <div>
                    <div className="ldg-item-title">{p.model}</div>
                    <div className="ldg-muted ldg-small">${p.inputPerMillion} in · ${p.outputPerMillion} out per million{p.notes ? ` · ${p.notes}` : ''}</div>
                  </div>
                  <div className="ldg-row">
                    <button className="ldg-btn small" type="button" aria-label={`Edit the price for ${p.model}`}
                      onClick={() => { setDraft({ model: p.model, input: String(p.inputPerMillion), output: String(p.outputPerMillion), notes: p.notes ?? '' }); setEditing(p.id); setNotice('') }}>
                      <PencilSimpleIcon aria-hidden="true" /> Edit
                    </button>
                    <button className="ldg-btn small danger" type="button" aria-label={`Remove the price for ${p.model}`} onClick={() => remove(p)}><TrashIcon aria-hidden="true" /></button>
                  </div>
                </div>
              )}
            </li>
          ))}
        </ul>
      </section>

      <section className="ldg-section" aria-labelledby="built-h">
        <div className="ldg-spread">
          <h2 id="built-h">Built-in list prices</h2>
          <label className="ldg-field" style={{ flex: '0 1 260px' }}><span>Filter</span><input className="ldg-input" value={filter} onChange={e => setFilter(e.target.value)} /></label>
        </div>
        <div className="ldg-table-wrap">
          <table className="ldg-table">
            <thead><tr><th scope="col">Model</th><th scope="col">Provider</th><th scope="col" className="num">Input / M</th><th scope="col" className="num">Output / M</th></tr></thead>
            <tbody>{builtIn.map(p => (
              <tr key={p.model}><td>{p.model}</td><td>{p.provider ?? ''}</td><td className="num">${p.inputPerMillion}</td><td className="num">${p.outputPerMillion}</td></tr>
            ))}</tbody>
          </table>
        </div>
        <p className="ldg-muted ldg-small">A model id matches the longest name here that it contains, so dated or prefixed ids price too. Local models (Ollama) count as free.</p>
      </section>
    </div>
  )
}
