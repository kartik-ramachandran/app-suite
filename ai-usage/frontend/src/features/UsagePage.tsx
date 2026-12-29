import { useEffect, useMemo, useState } from 'react'
import { ChartBarIcon, DownloadSimpleIcon } from '@phosphor-icons/react'
import { Link } from 'react-router-dom'
import api from '../services/api'
import { apiError, blobError, downloadBlob, isoDay, shortDate } from '../lib/format'
import Bars from './Bars'
import { compactNumber, usd, type AppStatus, type UsageReport } from './types'

type Preset = 7 | 30 | 90 | 'custom'

const STATE_TEXT: Record<AppStatus['state'], string> = {
  ok: 'Records usage', 'no-usage-table': "Doesn't record usage", 'not-set-up': 'Not opened yet', unreadable: "Couldn't be read",
}

export default function UsagePage() {
  const [preset, setPreset] = useState<Preset>(30)
  const [from, setFrom] = useState(() => isoDay(new Date(Date.now() - 29 * 86_400_000)))
  const [to, setTo] = useState(() => isoDay(new Date()))
  const [report, setReport] = useState<UsageReport | null>(null)
  const [loading, setLoading] = useState(true)
  const [error, setError] = useState('')

  const params = useMemo(() => (preset === 'custom' ? { from, to } : { days: preset }), [preset, from, to])

  useEffect(() => {
    let live = true
    api.get<UsageReport>('/usage', { params })
      .then(({ data }) => { if (live) { setReport(data); setError('') } })
      .catch(e => { if (live) setError(apiError(e, 'Could not load usage.')) })
      .finally(() => { if (live) setLoading(false) })
    return () => { live = false }
  }, [params])

  const choose = (p: Preset) => { setLoading(true); setPreset(p) }

  const exportCsv = async () => {
    try {
      const { data } = await api.get<Blob>('/usage/csv', { params, responseType: 'blob' })
      downloadBlob(data, `ai-usage-${report?.from ?? from}-to-${report?.to ?? to}.csv`)
    } catch (e) { setError(await blobError(e, 'Could not export the CSV.')) }
  }

  const t = report?.totals
  const maxDay = Math.max(...(report?.byDay.map(d => d.totalTokens) ?? [0]), 1)
  const recording = report?.apps.filter(a => a.state === 'ok') ?? []
  const silent = report?.apps.filter(a => a.state !== 'ok') ?? []

  return (
    <div className="ldg-page">
      <h1>AI usage</h1>
      <p className="ldg-lede">Tokens used by the AI calls your Atrium apps made, and what they would cost at list prices.</p>
      <p className="ldg-note warn"><strong>Costs are estimates</strong> from the price table in this app{report ? ` (reviewed ${report.pricesReviewed})` : ''} and any prices you set, not a bill.</p>

      <section className="ldg-section" aria-label="Range">
        <div className="ldg-spread">
          <div className="ldg-tabs" role="group" aria-label="Date range" style={{ marginBottom: 0 }}>
            {([7, 30, 90] as const).map(n => (
              <button key={n} type="button" className="ldg-tab" aria-pressed={preset === n} onClick={() => choose(n)}>{n} days</button>
            ))}
            <button type="button" className="ldg-tab" aria-pressed={preset === 'custom'} onClick={() => choose('custom')}>Custom</button>
          </div>
          <button type="button" className="ldg-btn" onClick={exportCsv} disabled={!report || report.totals.calls === 0}><DownloadSimpleIcon aria-hidden="true" /> CSV</button>
        </div>
        {preset === 'custom' && (
          <div className="ldg-form" style={{ marginTop: 12 }}>
            <label className="ldg-field"><span>From</span><input className="ldg-input" type="date" value={from} max={to} onChange={e => { setLoading(true); setFrom(e.target.value) }} /></label>
            <label className="ldg-field"><span>To</span><input className="ldg-input" type="date" value={to} min={from} onChange={e => { setLoading(true); setTo(e.target.value) }} /></label>
          </div>
        )}
      </section>

      {error && <div className="ldg-error" role="alert">{error}</div>}
      {loading && <p className="ldg-muted" role="status">Loading…</p>}

      {report && !report.sharesOtherApps && (
        <div className="ldg-note warn">Usage from the other Atrium apps is shown only when this app runs in Atrium (local mode), for its owner.</div>
      )}

      {report && t && (
        <>
          <section className="ldg-section" aria-label="Totals">
            <p className="ldg-muted ldg-small" style={{ marginTop: 0 }}>{shortDate(report.from)} – {shortDate(report.to)}</p>
            <div className="ldg-cards">
              <div className="ldg-stat"><div className="label">AI calls</div><div className="value">{t.calls.toLocaleString()}</div></div>
              <div className="ldg-stat"><div className="label">Total tokens</div><div className="value">{compactNumber(t.totalTokens)}</div></div>
              <div className="ldg-stat"><div className="label">Tokens in / out</div><div className="value">{compactNumber(t.inputTokens)} / {compactNumber(t.outputTokens)}</div><div className="sub">only where the app recorded the split</div></div>
              <div className="ldg-stat"><div className="label">Estimated cost</div><div className="value">{usd(t.costUsd)}</div><div className="sub">estimate, USD</div></div>
            </div>
            {t.unpricedCalls > 0 && (
              <p className="ldg-note warn">{t.unpricedCalls} call{t.unpricedCalls === 1 ? '' : 's'} used a model with no known price ({report.unpricedModels.join(', ')}) and {t.unpricedCalls === 1 ? 'is' : 'are'} counted at $0. <Link to="/prices">Set a price for it</Link>.</p>
            )}
            {t.calls === 0 && <div className="ldg-empty"><ChartBarIcon aria-hidden="true" />No AI calls in this range.</div>}
          </section>

          {t.calls > 0 && (
            <>
              <section className="ldg-section" aria-labelledby="day-h">
                <h2 id="day-h">Tokens by day</h2>
                <div className="ldg-columns" role="img" aria-label={`Daily tokens from ${report.from} to ${report.to}; the table below has the numbers`}>
                  {report.byDay.map(d => (
                    <span key={d.key} className={`col${d.totalTokens === 0 ? ' zero' : ''}`} title={`${d.key}: ${d.totalTokens.toLocaleString()} tokens, ${usd(d.costUsd)}`}
                      style={{ height: `${Math.max((d.totalTokens / maxDay) * 100, d.totalTokens > 0 ? 2 : 0)}%` }} />
                  ))}
                </div>
                <div className="ldg-spread ldg-muted ldg-small"><span>{shortDate(report.from)}</span><span>{shortDate(report.to)}</span></div>
                <details style={{ marginTop: 8 }}>
                  <summary>Show as a table</summary>
                  <div className="ldg-table-wrap">
                    <table className="ldg-table">
                      <thead><tr><th scope="col">Day</th><th scope="col" className="num">Calls</th><th scope="col" className="num">Tokens</th><th scope="col" className="num">Est. cost</th></tr></thead>
                      <tbody>{report.byDay.filter(d => d.calls > 0).map(d => (
                        <tr key={d.key}><td>{shortDate(d.key)}</td><td className="num">{d.calls}</td><td className="num">{d.totalTokens.toLocaleString()}</td><td className="num">{usd(d.costUsd)}</td></tr>
                      ))}</tbody>
                    </table>
                  </div>
                </details>
              </section>

              <Bars title="By app" slices={report.byApp} name={s => s.label ?? s.key} />
              <Bars title="By provider and model" slices={report.byModel} name={s => s.key} />
              <Bars title="By provider" slices={report.byProvider} name={s => s.key} />

              <section className="ldg-section" aria-labelledby="feat-h">
                <h2 id="feat-h">Features in detail</h2>
                <div className="ldg-table-wrap">
                  <table className="ldg-table">
                    <thead><tr><th scope="col">App · feature</th><th scope="col" className="num">Calls</th><th scope="col" className="num">Tokens in</th><th scope="col" className="num">Tokens out</th><th scope="col" className="num">Total</th><th scope="col" className="num">Est. cost</th></tr></thead>
                    <tbody>{report.byFeature.map(s => (
                      <tr key={s.key}><td>{s.label ?? s.key}</td><td className="num">{s.calls}</td><td className="num">{s.inputTokens.toLocaleString()}</td><td className="num">{s.outputTokens.toLocaleString()}</td><td className="num">{s.totalTokens.toLocaleString()}</td><td className="num">{usd(s.costUsd)}</td></tr>
                    ))}</tbody>
                  </table>
                </div>
              </section>
            </>
          )}

          {report.apps.length > 0 && (
            <section className="ldg-section" aria-labelledby="apps-h">
              <h2 id="apps-h">Apps</h2>
              <p className="ldg-muted">{recording.length} of {report.apps.length} apps record their AI usage.</p>
              <div className="ldg-table-wrap">
                <table className="ldg-table">
                  <thead><tr><th scope="col">App</th><th scope="col">Usage records</th><th scope="col" className="num">Calls in range</th></tr></thead>
                  <tbody>{[...recording, ...silent].map(a => (
                    <tr key={a.slug}>
                      <td>{a.title}</td>
                      <td><span className={`ldg-chip${a.state === 'ok' ? ' ok' : a.state === 'unreadable' ? ' warn' : ''}`}>{STATE_TEXT[a.state]}</span></td>
                      <td className="num">{a.state === 'ok' ? a.calls : '—'}</td>
                    </tr>
                  ))}</tbody>
                </table>
              </div>
            </section>
          )}
        </>
      )}
    </div>
  )
}
