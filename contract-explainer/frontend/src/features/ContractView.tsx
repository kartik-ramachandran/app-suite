import { useEffect, useRef, useState } from 'react'
import PhosphorIcon from '../components/PhosphorIcon'
import api from '../services/api'
import { errorMessage } from '../utils/errors'
import { daysUntil, splitAround } from './highlight'
import { TERM_LABELS, type ContractResult, type Quote, type StoredDate } from './types'

interface Props {
  result: ContractResult
  onChange: (r: ContractResult) => void
  onReanalyse: () => void
  busy: boolean
}

function QuoteLink({ quote, onShow }: { quote: Quote | null; onShow: (q: Quote) => void }) {
  if (!quote || !quote.text) return null
  if (!quote.verified) {
    return <p className="ce-quote bad"><PhosphorIcon className="bi bi-exclamation-triangle" /> The AI quoted text that isn't in the document, so it's not shown. Check this point against the contract yourself.</p>
  }
  return (
    <button type="button" className="ce-quote" onClick={() => onShow(quote)} aria-label={`Show in the contract: ${quote.text}`}>
      <PhosphorIcon className="bi bi-chat-quote" /> “{quote.text}” <span className="ce-show">Show in contract</span>
    </button>
  )
}

export default function ContractView({ result, onChange, onReanalyse, busy }: Props) {
  const [highlight, setHighlight] = useState<Quote | null>(null)
  const [error, setError] = useState('')
  const [newLabel, setNewLabel] = useState('')
  const [newDate, setNewDate] = useState('')
  const markRef = useRef<HTMLElement>(null)
  const a = result.analysis

  useEffect(() => {
    if (highlight) markRef.current?.scrollIntoView({ block: 'center', behavior: 'smooth' })
  }, [highlight])

  const show = (q: Quote) => setHighlight(q)

  const updateDate = async (d: StoredDate, patch: { confirmed?: boolean; date?: string }) => {
    if (!result.id || d.id == null) return
    setError('')
    try { const { data } = await api.put<ContractResult>(`/contracts/${result.id}/dates/${d.id}`, patch); onChange(data) }
    catch (e) { setError(errorMessage(e, 'Could not update that date.')) }
  }
  const deleteDate = async (d: StoredDate) => {
    if (!result.id || d.id == null) return
    try { const { data } = await api.delete<ContractResult>(`/contracts/${result.id}/dates/${d.id}`); onChange(data) }
    catch (e) { setError(errorMessage(e, 'Could not delete that date.')) }
  }
  const addDate = async (e: React.FormEvent) => {
    e.preventDefault()
    if (!result.id) return
    try {
      const { data } = await api.post<ContractResult>(`/contracts/${result.id}/dates`, { label: newLabel, date: newDate, kind: 'other', confirmed: true })
      onChange(data); setNewLabel(''); setNewDate('')
    } catch (err) { setError(errorMessage(err, 'Could not add that date.')) }
  }

  const parts = splitAround(result.text, highlight?.start, highlight?.end)
  const termGroups = a ? Object.entries(a.keyTerms.reduce<Record<string, typeof a.keyTerms>>((acc, t) => { (acc[t.category] ??= []).push(t); return acc }, {})) : []

  return (
    <div className="ce-view">
      <div className="ce-main">
        {error && <div className="ce-error" role="alert">{error}</div>}
        {result.textFromImages && <div className="ce-warn"><PhosphorIcon className="bi bi-image" /> This PDF is a scan, so its text was read from the page images. Check quotes and figures against the original.{result.pagesSkipped > 0 ? ` ${result.pagesSkipped} more pages were not read.` : ''}</div>}
        {result.analysisError && (
          <div className="ce-warn" role="status">
            <PhosphorIcon className="bi bi-exclamation-triangle" /> {result.analysisError}
            {result.kept && <button type="button" className="ce-btn" disabled={busy} onClick={onReanalyse}>{busy ? 'Analysing…' : 'Try the analysis again'}</button>}
          </div>
        )}
        {!result.kept && <div className="ce-ok"><PhosphorIcon className="bi bi-shield-check" /> Not kept: nothing from this contract was stored. Leave the page and it's gone.</div>}

        {a && (
          <>
            <section className="ce-card">
              <h2>{result.title}</h2>
              <p className="ce-muted">{[a.contractType, a.parties.map(p => `${p.name}${p.role ? ` (${p.role})` : ''}`).join(' · ')].filter(Boolean).join(' — ')}</p>
              <p className="ce-summary">{a.summary}</p>
              {(a.truncated || a.unverifiedQuotes > 0 || a.chunks > 1) && (
                <p className="ce-muted">
                  {a.chunks > 1 && `Read in ${a.chunks} parts. `}
                  {a.truncated && 'The contract is very long; only its first part was analysed. '}
                  {a.unverifiedQuotes > 0 && `${a.unverifiedQuotes} quote${a.unverifiedQuotes === 1 ? '' : 's'} from the AI couldn't be found in the document and ${a.unverifiedQuotes === 1 ? 'is' : 'are'} marked below.`}
                </p>
              )}
              {result.kept && <button type="button" className="ce-btn" disabled={busy} onClick={onReanalyse}><PhosphorIcon className="bi bi-arrow-repeat" /> {busy ? 'Analysing…' : 'Analyse again'}</button>}
            </section>

            {a.questions.length > 0 && (
              <section className="ce-card ce-ask">
                <h2><PhosphorIcon className="bi bi-patch-question" /> Things to ask about</h2>
                <ul className="ce-list">
                  {a.questions.map((q, i) => (
                    <li key={i}><strong>{q.text}</strong><p>{q.reason}</p><QuoteLink quote={q.quote} onShow={show} /></li>
                  ))}
                </ul>
              </section>
            )}

            {termGroups.length > 0 && (
              <section className="ce-card">
                <h2>Key terms</h2>
                {termGroups.map(([cat, terms]) => (
                  <div key={cat} className="ce-group">
                    <h3>{TERM_LABELS[cat] ?? cat}</h3>
                    <ul className="ce-list">
                      {terms.map((t, i) => <li key={i}><strong>{t.title}</strong><p>{t.explanation}</p><QuoteLink quote={t.quote} onShow={show} /></li>)}
                    </ul>
                  </div>
                ))}
              </section>
            )}

            {a.obligations.length > 0 && (
              <section className="ce-card">
                <h2>Who has to do what</h2>
                <div className="ce-cols">
                  {a.obligations.map(o => (
                    <div key={o.party}>
                      <h3>{o.party}</h3>
                      <ul className="ce-list">{o.items.map((it, i) => <li key={i}>{it.text}<QuoteLink quote={it.quote} onShow={show} /></li>)}</ul>
                    </div>
                  ))}
                </div>
              </section>
            )}
          </>
        )}

        <section className="ce-card">
          <h2><PhosphorIcon className="bi bi-calendar-check" /> Key dates</h2>
          {result.kept
            ? <p className="ce-muted">Tick “Remind me” on the dates you've checked; they then appear in Atrium’s upcoming dates.</p>
            : <p className="ce-muted">Keep the contract to get reminders for these dates.</p>}
          {result.dates.length === 0 ? <p className="ce-muted">No dates found.</p> : (
            <ul className="ce-dates">
              {result.dates.map((d, i) => {
                const away = daysUntil(d.date)
                const source = a?.keyDates.find(k => k.label === d.label && k.date === d.date)
                return (
                  <li key={d.id ?? `n${i}`} className={d.kind === 'notice' ? 'notice' : ''}>
                    <div className="ce-date-main">
                      <strong>{d.label}</strong>
                      <span className="ce-muted">{d.computed ? `Worked out: ${d.rule}` : d.manual ? 'Added by you' : 'Stated in the contract'} · {away < 0 ? `${-away} days ago` : away === 0 ? 'today' : `in ${away} days`}</span>
                      {source?.quote && <QuoteLink quote={source.quote} onShow={show} />}
                    </div>
                    {result.kept && d.id != null ? (
                      <div className="ce-row">
                        <input type="date" className="ce-input" aria-label={`Date for ${d.label}`} value={d.date} onChange={e => e.target.value && void updateDate(d, { date: e.target.value })} />
                        <label className="ce-check"><input type="checkbox" checked={d.confirmed} onChange={e => void updateDate(d, { confirmed: e.target.checked })} /> Remind me</label>
                        <button type="button" className="ce-btn ce-btn-icon ce-danger" aria-label={`Delete ${d.label}`} onClick={() => void deleteDate(d)}><PhosphorIcon className="bi bi-trash" /></button>
                      </div>
                    ) : <strong>{d.date}</strong>}
                  </li>
                )
              })}
            </ul>
          )}
          {result.kept && (
            <form className="ce-row" onSubmit={addDate} aria-label="Add a date" style={{ marginTop: 10 }}>
              <label className="ce-field ce-grow"><span>Label</span><input className="ce-input" required maxLength={160} value={newLabel} onChange={e => setNewLabel(e.target.value)} placeholder="e.g. Rent review" /></label>
              <label className="ce-field"><span>Date</span><input type="date" className="ce-input" required value={newDate} onChange={e => setNewDate(e.target.value)} /></label>
              <button type="submit" className="ce-btn" style={{ alignSelf: 'flex-end' }}><PhosphorIcon className="bi bi-plus-lg" /> Add date</button>
            </form>
          )}
        </section>
      </div>

      <aside className="ce-text" aria-label="Contract text">
        <div className="ce-row" style={{ justifyContent: 'space-between' }}>
          <h2>The contract</h2>
          {highlight && <button type="button" className="ce-btn" onClick={() => setHighlight(null)}>Clear highlight</button>}
        </div>
        <pre className="ce-pre" tabIndex={0}>
          {parts.before}{parts.mark && <mark ref={markRef}>{parts.mark}</mark>}{parts.after}
        </pre>
      </aside>
    </div>
  )
}
