import { useState } from 'react'
import { CalendarXIcon, CheckIcon, MagicWandIcon, MagnifyingGlassIcon } from '@phosphor-icons/react'
import api from '../services/api'
import { apiError, money, shortDate } from '../lib/format'
import { CADENCE_LABELS, CATEGORY_LABELS, CURRENCIES } from './labels'
import type { Candidate, ColumnMapping, StatementResult } from './types'

interface Props { categories: string[]; aiAvailable: boolean; onImported: (message: string) => void }

type Role = 'date' | 'description' | 'amount' | 'debit' | 'credit' | 'currency' | 'type'
const ROLES: { key: Role; label: string; required?: boolean }[] = [
  { key: 'date', label: 'Date', required: true },
  { key: 'description', label: 'Description', required: true },
  { key: 'amount', label: 'Amount (one signed column)' },
  { key: 'debit', label: 'Debit / money out' },
  { key: 'credit', label: 'Credit / money in' },
  { key: 'currency', label: 'Currency' },
  { key: 'type', label: 'Debit/credit marker' },
]

const CURRENCY_KEY = 'subscriptions.currency'
function savedCurrency(): string {
  try { return localStorage.getItem(CURRENCY_KEY) || 'USD' } catch { return 'USD' }
}

interface Pick extends Candidate { keep: boolean }

export default function StatementImport({ categories, aiAvailable, onImported }: Props) {
  const [file, setFile] = useState<File | null>(null)
  const [currency, setCurrency] = useState(savedCurrency)
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState('')
  const [result, setResult] = useState<StatementResult | null>(null)
  const [mapping, setMapping] = useState<ColumnMapping | null>(null)
  const [picks, setPicks] = useState<Pick[]>([])
  const [tidying, setTidying] = useState(false)

  const analyse = async (withMapping?: ColumnMapping) => {
    if (!file) { setError('Choose a statement file first.'); return }
    setBusy(true); setError('')
    try { localStorage.setItem(CURRENCY_KEY, currency) } catch { /* private mode */ }
    const form = new FormData()
    form.append('file', file)
    form.append('currency', currency)
    if (withMapping) form.append('mapping', JSON.stringify({ ...withMapping, defaultCurrency: currency }))
    try {
      const { data } = await api.post<StatementResult>('/subscriptions/statement', form)
      setResult(data)
      setMapping(data.mapping)
      setPicks(data.candidates.map(c => ({ ...c, keep: !c.amountVaries })))
    } catch (e) {
      setError(apiError(e, 'That statement could not be read.'))
    } finally { setBusy(false) }
  }

  const reset = () => { setResult(null); setMapping(null); setPicks([]); setFile(null); setError('') }

  const keep = async () => {
    const chosen = picks.filter(p => p.keep)
    if (chosen.length === 0) { setError('Tick at least one subscription to keep.'); return }
    setBusy(true); setError('')
    try {
      const { data } = await api.post<{ created: number; merged: number; chargesAdded: number }>('/subscriptions/import', {
        items: chosen.map(p => ({ existingId: p.existingId, merchantKey: p.merchantKey, name: p.name, category: p.category, cadence: p.cadence, currency: p.currency, charges: p.charges })),
      })
      onImported(`Saved ${data.created} new and updated ${data.merged} existing subscription${data.created + data.merged === 1 ? '' : 's'} (${data.chargesAdded} new charge${data.chargesAdded === 1 ? '' : 's'}).`)
      reset()
    } catch (e) {
      setError(apiError(e, 'Could not save those subscriptions.'))
    } finally { setBusy(false) }
  }

  const tidy = async () => {
    setTidying(true); setError('')
    try {
      const { data } = await api.post<{ names: string[] }>('/subscriptions/tidy-names', { names: picks.map(p => p.name) })
      setPicks(list => list.map((p, i) => ({ ...p, name: data.names[i] || p.name })))
    } catch (e) {
      setError(apiError(e, 'Could not tidy the names.'))
    } finally { setTidying(false) }
  }

  const update = (i: number, patch: Partial<Pick>) => setPicks(list => list.map((p, j) => j === i ? { ...p, ...patch } : p))
  const setRole = (role: Role, value: string) => mapping && setMapping({ ...mapping, [role]: value === '' ? null : Number(value) })

  return (
    <section className="ldg-section" aria-labelledby="stmt-h">
      <h2 id="stmt-h">Find subscriptions in a bank statement</h2>
      <p className="ldg-note">
        Your statement is read in memory and thrown away. Only the subscriptions you choose to keep, with their charge dates and amounts, are saved.
      </p>
      {!result && (
        <div className="ldg-form">
          <label className="ldg-field" style={{ flex: '2 1 260px' }}>
            <span>Statement (CSV, XLSX or PDF, up to 10 MB)</span>
            <input className="ldg-input" type="file" accept=".csv,.txt,.xlsx,.pdf" onChange={e => setFile(e.target.files?.[0] ?? null)} />
          </label>
          <label className="ldg-field">
            <span>Currency, if the file doesn't say</span>
            <select className="ldg-select" value={currency} onChange={e => setCurrency(e.target.value)}>
              {CURRENCIES.map(c => <option key={c} value={c}>{c}</option>)}
            </select>
          </label>
          <button className="ldg-btn primary" type="button" onClick={() => analyse()} disabled={busy || !file}>
            <MagnifyingGlassIcon aria-hidden="true" /> {busy ? 'Reading…' : 'Find recurring charges'}
          </button>
        </div>
      )}
      {error && <div className="ldg-error" role="alert">{error}</div>}

      {result && mapping && (
        <>
          <p className="ldg-muted">
            Read {result.transactionCount} transaction{result.transactionCount === 1 ? '' : 's'}
            {result.from && <> from {shortDate(result.from)} to {shortDate(result.to)}</>}
            {result.skippedRows > 0 && <> · {result.skippedRows} row{result.skippedRows === 1 ? '' : 's'} skipped (no date or amount)</>}.
          </p>
          {result.issues.map(i => <div key={i} className="ldg-note warn">{i}</div>)}

          {(result.needsMapping || result.candidates.length === 0) && (
            <details className="ldg-dialog" open={result.needsMapping}>
              <summary>Check the columns</summary>
              <p className="ldg-muted ldg-small">Pick which column holds what, then read the file again.</p>
              <div className="ldg-form">
                {ROLES.map(r => (
                  <label key={r.key} className="ldg-field">
                    <span>{r.label}{r.required ? ' *' : ''}</span>
                    <select className="ldg-select" value={mapping[r.key] ?? ''} onChange={e => setRole(r.key, e.target.value)}>
                      <option value="">— none —</option>
                      {result.headers.map((h, i) => <option key={i} value={i}>{h}</option>)}
                    </select>
                  </label>
                ))}
                <label className="ldg-field">
                  <span>Dates are</span>
                  <select className="ldg-select" value={mapping.dateOrder ?? 'dmy'} onChange={e => setMapping({ ...mapping, dateOrder: e.target.value as 'dmy' | 'mdy' })}>
                    <option value="dmy">day/month/year</option>
                    <option value="mdy">month/day/year</option>
                  </select>
                </label>
                <label className="ldg-field">
                  <span>Spending is shown as</span>
                  <select className="ldg-select" value={mapping.spendingSign ?? 'negative'} onChange={e => setMapping({ ...mapping, spendingSign: e.target.value as 'negative' | 'positive' })}>
                    <option value="negative">negative amounts</option>
                    <option value="positive">positive amounts</option>
                  </select>
                </label>
              </div>
              {result.preview.length > 0 && (
                <div className="ldg-table-wrap" style={{ marginTop: 12 }}>
                  <table className="ldg-table">
                    <caption className="sr-only">First rows of the statement</caption>
                    <thead><tr>{result.headers.map((h, i) => <th key={i} scope="col">{h}</th>)}</tr></thead>
                    <tbody>{result.preview.slice(0, 5).map((row, i) => <tr key={i}>{result.headers.map((_, j) => <td key={j}>{row[j] ?? ''}</td>)}</tr>)}</tbody>
                  </table>
                </div>
              )}
              <div className="ldg-row" style={{ marginTop: 12 }}>
                <button className="ldg-btn primary" type="button" disabled={busy} onClick={() => analyse(mapping)}>{busy ? 'Reading…' : 'Read again with these columns'}</button>
              </div>
            </details>
          )}

          {!result.needsMapping && result.candidates.length === 0 && (
            <div className="ldg-empty"><CalendarXIcon aria-hidden="true" />No recurring charges found. A monthly charge needs at least three payments in the statement, a yearly one two.</div>
          )}

          {picks.length > 0 && (
            <>
              <div className="ldg-spread">
                <h3>{picks.length} recurring charge{picks.length === 1 ? '' : 's'} found</h3>
                <button className="ldg-btn small" type="button" onClick={tidy} disabled={tidying || !aiAvailable} aria-describedby={aiAvailable ? undefined : 'tidy-off'}>
                  <MagicWandIcon aria-hidden="true" /> {tidying ? 'Tidying…' : 'Tidy names with AI'}
                </button>
              </div>
              {!aiAvailable && <p id="tidy-off" className="ldg-muted ldg-small">AI isn't set up, so names can't be tidied automatically. Edit them below; finding subscriptions never needs AI.</p>}
              <ul className="ldg-list">
                {picks.map((p, i) => (
                  <li key={p.merchantKey + p.currency} className="ldg-item">
                    <div className="ldg-row">
                      <label className="ldg-checklabel">
                        <input className="ldg-check" type="checkbox" checked={p.keep} onChange={e => update(i, { keep: e.target.checked })} />
                        <span className="sr-only">Keep {p.name}</span>
                      </label>
                      <label className="ldg-field" style={{ flex: '2 1 200px' }}>
                        <span>Name</span>
                        <input className="ldg-input" value={p.name} maxLength={120} onChange={e => update(i, { name: e.target.value })} />
                      </label>
                      <label className="ldg-field">
                        <span>Category</span>
                        <select className="ldg-select" value={p.category} onChange={e => update(i, { category: e.target.value })}>
                          {categories.map(c => <option key={c} value={c}>{CATEGORY_LABELS[c] ?? c}</option>)}
                        </select>
                      </label>
                    </div>
                    <div className="ldg-chips">
                      <span className="ldg-chip">{CADENCE_LABELS[p.cadence] ?? p.cadence} · {money(p.amount, p.currency)}</span>
                      <span className="ldg-chip">{p.charges.length} charges, last {shortDate(p.charges[p.charges.length - 1]?.date)}</span>
                      <span className="ldg-chip">next {shortDate(p.nextExpected)}</span>
                      {p.amountVaries && <span className="ldg-chip warn">Amount changes</span>}
                      {p.existingId != null && <span className="ldg-chip info">Adds to a saved subscription</span>}
                    </div>
                  </li>
                ))}
              </ul>
              <div className="ldg-row" style={{ marginTop: 12 }}>
                <button className="ldg-btn primary" type="button" onClick={keep} disabled={busy}>
                  <CheckIcon aria-hidden="true" /> Keep {picks.filter(p => p.keep).length} selected
                </button>
                <button className="ldg-btn" type="button" onClick={reset}>Start over</button>
              </div>
            </>
          )}
          {picks.length === 0 && <div className="ldg-row" style={{ marginTop: 12 }}><button className="ldg-btn" type="button" onClick={reset}>Choose another file</button></div>}
        </>
      )}
    </section>
  )
}
