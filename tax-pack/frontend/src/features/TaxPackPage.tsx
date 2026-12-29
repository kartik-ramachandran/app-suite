import { useCallback, useEffect, useState } from 'react'
import { FileCsvIcon, FilePdfIcon, PrinterIcon, SparkleIcon, TrayIcon } from '@phosphor-icons/react'
import ReactMarkdown from 'react-markdown'
import api from '../services/api'
import { apiError, blobError, downloadBlob, shortDate } from '../lib/format'
import CategoryEditor from './CategoryEditor'
import ManualItems from './ManualItems'
import { amount, currencyLabel, daysIn, SOURCE_APPS, SOURCE_LABELS, type TaxPack, type TaxSettings } from './types'

const MONTHS = ['January', 'February', 'March', 'April', 'May', 'June', 'July', 'August', 'September', 'October', 'November', 'December']

export default function TaxPackPage() {
  const [settings, setSettings] = useState<TaxSettings | null>(null)
  const [year, setYear] = useState<number | null>(null)
  const [pack, setPack] = useState<TaxPack | null>(null)
  const [loading, setLoading] = useState(true)
  const [error, setError] = useState('')
  const [notice, setNotice] = useState('')
  const [customMonth, setCustomMonth] = useState(4)
  const [customDay, setCustomDay] = useState(1)
  const [note, setNote] = useState<string | null>(null)
  const [noting, setNoting] = useState(false)
  const [exporting, setExporting] = useState<'' | 'csv' | 'pdf'>('')
  const [filter, setFilter] = useState('')

  const applySettings = (s: TaxSettings) => {
    setSettings(s)
    setCustomMonth(s.startMonth); setCustomDay(s.startDay)
    setYear(y => (y != null && s.years.some(o => o.startYear === y)) ? y : s.currentStartYear)
  }

  useEffect(() => {
    api.get<TaxSettings>('/tax-pack/settings').then(({ data }) => applySettings(data))
      .catch(e => { setError(apiError(e, 'Could not load your tax pack settings.')); setLoading(false) })
  }, [])

  const loadPack = useCallback(async (y: number) => {
    setLoading(true)
    try { const { data } = await api.get<TaxPack>(`/tax-pack/years/${y}`); setPack(data); setError('') }
    catch (e) { setError(apiError(e, 'Could not build the tax pack.')) }
    finally { setLoading(false) }
  }, [])
  useEffect(() => {
    if (year == null) return
    let live = true
    api.get<TaxPack>(`/tax-pack/years/${year}`)
      .then(({ data }) => { if (live) { setPack(data); setError('') } })
      .catch(e => { if (live) setError(apiError(e, 'Could not build the tax pack.')) })
      .finally(() => { if (live) setLoading(false) })
    return () => { live = false }
  }, [year])

  const saveSettings = async (body: object, message: string) => {
    try {
      const { data } = await api.put<TaxSettings>('/tax-pack/settings', body)
      applySettings(data); setNotice(message)
      if (year != null) await loadPack(year)
    } catch (e) { setError(apiError(e, 'Could not save that.')) }
  }

  const choosePreset = (key: string) => {
    if (key === 'custom') { saveSettings({ preset: 'custom', startMonth: customMonth, startDay: customDay }, 'Tax year start saved.'); return }
    saveSettings({ preset: key }, 'Tax year start saved.')
  }

  const recategorise = async (source: string, id: number, category: string | null) => {
    try { await api.put(`/tax-pack/items/${source}/${id}`, { category }); if (year != null) await loadPack(year) }
    catch (e) { setError(apiError(e, 'Could not change that item.')) }
  }

  const toggleDeductible = (name: string) => {
    if (!settings) return
    saveSettings({ categories: settings.categories.map(c => c.name === name ? { ...c, deductible: !c.deductible } : c) }, 'Categories saved.')
  }

  const exportFile = async (kind: 'csv' | 'pdf') => {
    if (year == null || !pack) return
    setExporting(kind); setError('')
    try {
      const { data } = await api.get<Blob>(`/tax-pack/years/${year}/${kind}`, { responseType: 'blob' })
      downloadBlob(data, `tax-pack-${pack.year.label}.${kind}`)
    } catch (e) {
      setError(await blobError(e, kind === 'pdf' ? 'Could not make the PDF. Use Print, or download the CSV.' : 'Could not export the CSV.'))
    } finally { setExporting('') }
  }

  const askNote = async () => {
    setNoting(true); setError('')
    try { const { data } = await api.post<{ note: string }>('/tax-pack/note'); setNote(data.note) }
    catch (e) { setError(apiError(e, 'Could not get the note.')) }
    finally { setNoting(false) }
  }

  const items = (pack?.items ?? []).filter(i => !filter || i.category === filter)

  return (
    <div className="ldg-page">
      <h1>Tax pack</h1>
      <p className="ldg-lede">Your year's receipts and bills from Money Manager, charges from Subscriptions and anything you add here, as categorised totals to hand to your accountant.</p>
      <p className="ldg-note warn"><strong>{settings?.disclaimer ?? 'This is a summary of your records, not tax advice.'}</strong></p>

      {notice && <div className="ldg-note" role="status">{notice}</div>}
      {error && <div className="ldg-error" role="alert">{error}</div>}

      {settings && (
        <section className="ldg-section no-print" aria-labelledby="yr-h">
          <h2 id="yr-h">Tax year</h2>
          <div className="ldg-form">
            <label className="ldg-field"><span>Your tax year starts</span>
              <select className="ldg-select" value={settings.preset} onChange={e => choosePreset(e.target.value)}>
                {settings.presets.map(p => <option key={p.key} value={p.key}>{p.label}</option>)}
                <option value="custom">Another date…</option>
              </select></label>
            {settings.preset === 'custom' && (
              <>
                <label className="ldg-field"><span>Month</span>
                  <select className="ldg-select" value={customMonth} onChange={e => { const m = Number(e.target.value); setCustomMonth(m); setCustomDay(d => Math.min(d, daysIn(m))) }}>
                    {MONTHS.map((m, i) => <option key={m} value={i + 1}>{m}</option>)}</select></label>
                <label className="ldg-field"><span>Day</span>
                  <select className="ldg-select" value={customDay} onChange={e => setCustomDay(Number(e.target.value))}>
                    {Array.from({ length: daysIn(customMonth) }, (_, i) => <option key={i} value={i + 1}>{i + 1}</option>)}</select></label>
                <button className="ldg-btn" type="button" onClick={() => choosePreset('custom')}>Save start date</button>
              </>
            )}
            <label className="ldg-field"><span>Year</span>
              <select className="ldg-select" value={year ?? ''} onChange={e => { setLoading(true); setYear(Number(e.target.value)) }}>
                {settings.years.map(y => <option key={y.startYear} value={y.startYear}>{y.label} ({shortDate(y.start)} – {shortDate(y.end)})</option>)}
              </select></label>
          </div>
        </section>
      )}

      {loading && <p className="ldg-muted" role="status">Building your tax pack…</p>}

      {pack && (
        <>
          <section className="ldg-section" aria-labelledby="src-h">
            <div className="ldg-spread">
              <h2 id="src-h">{pack.year.label}: {shortDate(pack.year.start)} – {shortDate(pack.year.end)}</h2>
              <div className="ldg-row no-print">
                <button className="ldg-btn" type="button" onClick={() => exportFile('csv')} disabled={exporting !== '' || pack.items.length === 0}><FileCsvIcon aria-hidden="true" /> {exporting === 'csv' ? 'Exporting…' : 'CSV'}</button>
                <button className="ldg-btn no-print" type="button" onClick={() => window.print()}><PrinterIcon aria-hidden="true" /> Print</button>
                <button className="ldg-btn primary" type="button" onClick={() => exportFile('pdf')} disabled={exporting !== ''}><FilePdfIcon aria-hidden="true" /> {exporting === 'pdf' ? 'Making PDF…' : 'PDF summary'}</button>
              </div>
            </div>
            <div className="ldg-chips" aria-label="What was included">
              {pack.sources.map(s => (
                <span key={s.source} className="ldg-chip">
                  {SOURCE_LABELS[s.source] ?? s.source} <span className="ldg-muted">({SOURCE_APPS[s.source] ?? s.source})</span>: {s.included}{s.found !== s.included ? ` of ${s.found}` : ''}
                </span>
              ))}
              {pack.duplicatesSkipped > 0 && <span className="ldg-chip info">{pack.duplicatesSkipped} duplicate{pack.duplicatesSkipped === 1 ? '' : 's'} across sources skipped</span>}
            </div>
            {Array.from(new Set(pack.sourceStatus.filter(s => s.state !== 'ok' && s.note).map(s => s.note))).map(n => <p key={n} className="ldg-note warn">{n}</p>)}
            {pack.items.length === 0 && (
              <div className="ldg-empty"><TrayIcon aria-hidden="true" />Nothing recorded in this tax year. Snap receipts and add bills in Money Manager, upload a statement in Subscriptions, or add an expense below.</div>
            )}
          </section>

          {pack.totals.map(t => (
            <section key={t.currency} className="ldg-section" aria-label={`Totals in ${currencyLabel(t.currency)}`}>
              <h2>Totals in {currencyLabel(t.currency)}</h2>
              <div className="ldg-cards">
                <div className="ldg-stat"><div className="label">All spending</div><div className="value">{amount(t.total, t.currency)}</div><div className="sub">{t.count} items</div></div>
                <div className="ldg-stat"><div className="label">Deductible / business</div><div className="value">{amount(t.deductibleTotal, t.currency)}</div><div className="sub">categories you marked</div></div>
              </div>
              <div className="ldg-table-wrap" style={{ marginTop: 12 }}>
                <table className="ldg-table">
                  <thead><tr><th scope="col">Category</th><th scope="col">Deductible or business</th><th scope="col" className="num">Items</th><th scope="col" className="num">Total</th></tr></thead>
                  <tbody>{t.byCategory.map(c => (
                    <tr key={c.category}>
                      <td><button type="button" className="ldg-btn small" onClick={() => setFilter(f => f === c.category ? '' : c.category)} aria-pressed={filter === c.category}>{c.category}</button></td>
                      <td><label className="ldg-checklabel"><input className="ldg-check" type="checkbox" checked={c.deductible} onChange={() => toggleDeductible(c.category)} /><span>{c.deductible ? 'Yes' : 'No'}</span></label></td>
                      <td className="num">{c.count}</td>
                      <td className="num">{amount(c.total, t.currency)}</td>
                    </tr>
                  ))}</tbody>
                </table>
              </div>
            </section>
          ))}

          {pack.items.length > 0 && settings && (
            <section className="ldg-section" aria-labelledby="items-h">
              <div className="ldg-spread">
                <h2 id="items-h">Every item{filter ? `: ${filter}` : ''}</h2>
                {filter && <button className="ldg-btn small" type="button" onClick={() => setFilter('')}>Show all</button>}
              </div>
              <div className="ldg-table-wrap">
                <table className="ldg-table">
                  <thead><tr><th scope="col">Date</th><th scope="col">Merchant</th><th scope="col">From</th><th scope="col">Category</th><th scope="col" className="num">Amount</th></tr></thead>
                  <tbody>{items.map(i => (
                    <tr key={`${i.source}-${i.sourceId}`}>
                      <td>{shortDate(i.date)}</td>
                      <td>{i.merchant}</td>
                      <td className="ldg-muted">{SOURCE_LABELS[i.source] ?? i.source}{i.sourceCategory ? ` · ${i.sourceCategory}` : ''}</td>
                      <td>
                        <label className="sr-only" htmlFor={`cat-${i.source}-${i.sourceId}`}>Category for {i.merchant} on {i.date}</label>
                        <select id={`cat-${i.source}-${i.sourceId}`} className="ldg-select" value={i.category} onChange={e => recategorise(i.source, i.sourceId, e.target.value)}>
                          {settings.categories.map(c => <option key={c.name} value={c.name}>{c.name}</option>)}
                        </select>
                        {i.overridden && <button type="button" className="ldg-btn small" onClick={() => recategorise(i.source, i.sourceId, null)} aria-label={`Reset category for ${i.merchant}`}>Reset</button>}
                      </td>
                      <td className="num">{amount(i.amount, i.currency)}</td>
                    </tr>
                  ))}</tbody>
                </table>
              </div>
            </section>
          )}
        </>
      )}

      {settings && <ManualItems categories={settings.categories.map(c => c.name)} onChanged={() => { if (year != null) void loadPack(year) }} />}

      {settings && <CategoryEditor settings={settings} onSave={saveSettings} />}

      <section className="ldg-section no-print" aria-labelledby="note-h">
        <h2 id="note-h">What usually matters</h2>
        <p className="ldg-muted">A short note, written by AI, on which kinds of spending commonly matter for tax in {settings?.presets.find(p => p.key === settings.preset)?.country ?? 'your country'}. General information only.</p>
        {settings && !settings.aiAvailable && <p className="ldg-note warn">AI isn't set up, so this note can't be written. Everything else here works without AI.</p>}
        <button className="ldg-btn" type="button" onClick={askNote} disabled={noting || !settings?.aiAvailable}><SparkleIcon aria-hidden="true" /> {noting ? 'Writing…' : note ? 'Write it again' : 'Get the note'}</button>
        {note && (
          <div className="ldg-dialog">
            <p className="ldg-chip info" style={{ display: 'inline-block' }}>General information, not tax advice</p>
            <div className="ldg-markdown"><ReactMarkdown skipHtml>{note}</ReactMarkdown></div>
          </div>
        )}
      </section>
    </div>
  )
}
