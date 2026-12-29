import { useCallback, useEffect, useId, useRef, useState } from 'react'
import type { FormEvent } from 'react'
import {
  ArrowClockwise, CheckCircle, Cpu, DownloadSimple, Eye, Lightning, Package, Play, Plug, StopCircle, Trash, UsersThree, Warning, WarningCircle,
} from '@phosphor-icons/react'
import { apiFetch, apiJson, ensureOk, errorMessage, isAbortError, jsonBody } from '../services/api'
import { SUGGESTED_MODELS, applyPullEvent, formatGb, initialPull, parseSseData, type PullState } from '../logic/pullProgress'
import { streamLines } from '../logic/streamLines'
import { sameModel } from '../logic/models'
import './ModelsPage.css'

interface Status {
  baseUrl: string; reachable: boolean; version: string | null; error: string | null
  appsUseOllama: boolean; appsModel: string | null; chosenDefault: string | null; chosenAt: string | null; chosenPending: boolean
}
interface Installed { name: string; sizeBytes: number; family: string | null; parameterSize: string | null; quantization: string | null; modifiedAt: string | null }
interface TryResult { reply: string; model: string; evalCount: number; tokensPerSecond: number; durationMs: number }

export default function ModelsPage() {
  const [status, setStatus] = useState<Status | null>(null)
  const [installed, setInstalled] = useState<Installed[] | null>(null)
  const [installedError, setInstalledError] = useState<string | null>(null)
  const [loadError, setLoadError] = useState<string | null>(null)
  const [loading, setLoading] = useState(true)
  const [tryModel, setTryModel] = useState('')

  const loadInstalled = useCallback(() => apiJson<Installed[]>('/models/installed', {}, 'Could not list the models.').then(
    list => { setInstalled(list); setInstalledError(null) },
    e => { setInstalled(null); setInstalledError(errorMessage(e, 'Could not list the models.')) },
  ), [])

  const loadAll = useCallback(() => apiJson<Status>('/models/status', {}, 'Could not reach this app’s service.').then(
    s => { setStatus(s); setLoadError(null); return s.reachable ? loadInstalled() : undefined },
    e => setLoadError(errorMessage(e, 'Could not reach this app’s service.')),
  ).finally(() => setLoading(false)), [loadInstalled])
  useEffect(() => { void loadAll() }, [loadAll])

  const models = installed ?? []
  return (
    <div className="lm-page">
      <header className="lm-hero">
        <h1><Cpu weight="duotone" aria-hidden="true" /> Local Models</h1>
        <p>The models your Atrium apps can run on this computer through <a href="https://ollama.com" target="_blank" rel="noreferrer">Ollama</a> — no cloud key, and nothing you type leaves this machine.</p>
      </header>

      {loading && (
        <section className="ui-card" aria-busy="true" aria-label="Loading">
          <p className="ui-muted" role="status">Asking Ollama…</p>
          <div className="ui-skeleton" /><div className="ui-skeleton" style={{ width: '60%' }} />
        </section>
      )}
      {loadError && (
        <div className="ui-alert ui-alert-error" role="alert">
          <WarningCircle aria-hidden="true" /><div>{loadError}</div>
          <button type="button" className="ui-btn ui-btn-sm" onClick={() => { setLoading(true); void loadAll() }}>Try again</button>
        </div>
      )}

      {status && <StatusCard status={status} onRefresh={() => void loadAll()} />}
      {status?.reachable && (
        <>
          <DefaultCard status={status} installed={models} onSaved={setStatus} />
          <InstalledCard installed={installed} error={installedError} status={status} onChanged={() => void loadAll()} onTry={setTryModel} />
          <PullCard onInstalled={() => void loadInstalled()} />
          <TryCard installed={models} model={tryModel} setModel={setTryModel} />
        </>
      )}
    </div>
  )
}

function StatusCard({ status, onRefresh }: { status: Status; onRefresh: () => void }) {
  const pill = status.reachable ? { cls: 'ui-pill-ok', text: `Running · Ollama ${status.version}` } : { cls: 'ui-pill-bad', text: 'Not reachable' }
  return (
    <section className="ui-card" aria-labelledby="lm-status-t">
      <div className="ui-card-head">
        <h2 id="lm-status-t"><Plug aria-hidden="true" /> Ollama on this computer</h2>
        <span className={`ui-pill ${pill.cls}`}>{pill.text}</span>
      </div>
      <dl className="lm-facts">
        <div><dt>Address</dt><dd className="ui-mono">{status.baseUrl}</dd></div>
        <div>
          <dt>Atrium’s apps</dt>
          <dd>{status.appsUseOllama
            ? <>use Ollama{status.appsModel ? <> with <strong className="ui-mono">{status.appsModel}</strong></> : ' with each app’s default model'}</>
            : 'don’t use Ollama yet (Atrium Settings → AI → Use a local model)'}</dd>
        </div>
      </dl>
      {!status.reachable && (
        <div className="ui-alert ui-alert-warn" role="status">
          <Warning aria-hidden="true" />
          <div>
            {status.error ?? 'Ollama didn’t answer.'}{' '}
            {status.error?.includes('this computer') ? 'Change the address in Atrium’s Settings.' : <>Install it from <a href="https://ollama.com/download" target="_blank" rel="noreferrer">ollama.com</a> and open it, then check again.</>}
          </div>
          <button type="button" className="ui-btn ui-btn-sm" onClick={onRefresh}><ArrowClockwise aria-hidden="true" /> Check again</button>
        </div>
      )}
      <p className="ui-muted">This is the address Atrium gives every app. To change it, use Atrium’s Settings.</p>
    </section>
  )
}

function DefaultCard({ status, installed, onSaved }: { status: Status; installed: Installed[]; onSaved: (s: Status) => void }) {
  const id = useId()
  const [model, setModel] = useState('')
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState<string | null>(null)
  const current = status.chosenDefault
  const chosen = model || (current && installed.some(m => sameModel(m.name, current)) ? installed.find(m => sameModel(m.name, current))?.name ?? '' : installed[0]?.name ?? '')

  const save = async (e: FormEvent) => {
    e.preventDefault()
    setBusy(true); setError(null)
    try { onSaved(await apiJson<Status>('/models/default', { method: 'PUT', body: jsonBody({ model: chosen }) }, 'Could not save the choice.')) }
    catch (err) { setError(errorMessage(err, 'Could not save the choice.')) } finally { setBusy(false) }
  }
  const clear = async () => {
    setBusy(true); setError(null)
    try { onSaved(await apiJson<Status>('/models/default', { method: 'DELETE' }, 'Could not clear the choice.')) }
    catch (err) { setError(errorMessage(err, 'Could not clear the choice.')) } finally { setBusy(false) }
  }

  return (
    <section className="ui-card lm-accent" aria-labelledby={`${id}-t`}>
      <h2 id={`${id}-t`}><UsersThree aria-hidden="true" /> Use for all apps</h2>
      <p className="ui-muted">Choose the model every Atrium app uses when it runs on Ollama.</p>
      {installed.length === 0 ? <p className="ui-muted">Pull a model first.</p> : (
        <form className="lm-form-row" onSubmit={e => void save(e)}>
          <label htmlFor={`${id}-m`} className="ui-sr">Model for all apps</label>
          <select id={`${id}-m`} className="ui-input" value={chosen} onChange={e => setModel(e.target.value)}>
            {installed.map(m => <option key={m.name} value={m.name}>{m.name}</option>)}
          </select>
          <button type="submit" className="ui-btn ui-btn-primary" disabled={busy || !chosen}>{busy ? 'Saving…' : 'Use for all apps'}</button>
          {current && <button type="button" className="ui-btn ui-btn-ghost" onClick={() => void clear()} disabled={busy}>Clear</button>}
        </form>
      )}
      {current && (
        <div className={`ui-alert ${status.chosenPending ? 'ui-alert-info' : 'ui-alert-ok'}`} role="status">
          {status.chosenPending ? <Warning aria-hidden="true" /> : <CheckCircle aria-hidden="true" />}
          <div>
            Chosen: <strong className="ui-mono">{current}</strong>.{' '}
            {status.chosenPending
              ? <>Atrium hasn’t passed it to the apps yet{status.appsModel ? <> (they use <span className="ui-mono">{status.appsModel}</span>)</> : ''}. It does when it next starts them; until your Atrium does this, set the same model in Atrium’s Settings → AI → Ollama model{status.appsUseOllama ? '' : ', and turn on Use a local model'}.</>
              : 'Atrium gives it to every app.'}
          </div>
        </div>
      )}
      {error && <div className="ui-alert ui-alert-error" role="alert"><WarningCircle aria-hidden="true" /><div>{error}</div></div>}
    </section>
  )
}

function InstalledCard({ installed, error, status, onChanged, onTry }: {
  installed: Installed[] | null; error: string | null; status: Status; onChanged: () => void; onTry: (m: string) => void
}) {
  const [deleting, setDeleting] = useState<string | null>(null)
  const [busy, setBusy] = useState(false)
  const [actionError, setActionError] = useState<string | null>(null)

  const remove = async (name: string) => {
    setBusy(true); setActionError(null)
    try {
      await apiJson(`/models/installed?name=${encodeURIComponent(name)}`, { method: 'DELETE' }, 'Could not delete the model.')
      setDeleting(null)
      onChanged()
    } catch (e) { setActionError(errorMessage(e, 'Could not delete the model.')) } finally { setBusy(false) }
  }

  return (
    <section className="ui-card" aria-labelledby="lm-installed-t">
      <h2 id="lm-installed-t"><Package aria-hidden="true" /> Installed models</h2>
      {error && <div className="ui-alert ui-alert-error" role="alert"><WarningCircle aria-hidden="true" /><div>{error}</div></div>}
      {actionError && <div className="ui-alert ui-alert-error" role="alert"><WarningCircle aria-hidden="true" /><div>{actionError}</div></div>}
      {installed === null && !error && <div className="ui-skeleton" aria-hidden="true" />}
      {installed?.length === 0 && <div className="ui-empty"><Package aria-hidden="true" /><p>No models yet. Pull one below — llama3.2 is a quick start.</p></div>}
      {installed && installed.length > 0 && (
        <div className="ui-table-wrap">
          <table className="ui-table lm-table">
            <thead><tr><th scope="col">Model</th><th scope="col">Size</th><th scope="col">Family</th><th scope="col">Parameters</th><th scope="col">Quantisation</th><th scope="col"><span className="ui-sr">Actions</span></th></tr></thead>
            <tbody>
              {installed.map(m => (
                <tr key={m.name}>
                  <td data-label="Model">
                    <span className="ui-mono">{m.name}</span>
                    {status.chosenDefault && sameModel(m.name, status.chosenDefault) && <span className="ui-pill ui-pill-brand lm-tag">All apps</span>}
                  </td>
                  <td data-label="Size">{formatGb(m.sizeBytes)}</td>
                  <td data-label="Family">{m.family ?? '—'}</td>
                  <td data-label="Parameters">{m.parameterSize ?? '—'}</td>
                  <td data-label="Quantisation">{m.quantization ?? '—'}</td>
                  <td className="lm-row-actions">
                    {deleting === m.name ? (
                      <span className="lm-confirm" role="group" aria-label={`Delete ${m.name}?`}>
                        <span>Delete?</span>
                        <button type="button" className="ui-btn ui-btn-sm ui-btn-danger" onClick={() => void remove(m.name)} disabled={busy}>{busy ? 'Deleting…' : 'Delete'}</button>
                        <button type="button" className="ui-btn ui-btn-sm ui-btn-ghost" onClick={() => setDeleting(null)} disabled={busy}>Cancel</button>
                      </span>
                    ) : (
                      <>
                        <button type="button" className="ui-btn ui-btn-sm ui-btn-ghost" onClick={() => { onTry(m.name); document.getElementById('lm-try')?.scrollIntoView({ behavior: 'smooth' }) }} aria-label={`Try ${m.name}`}><Play aria-hidden="true" /> Try</button>
                        <button type="button" className="ui-btn ui-btn-sm ui-btn-ghost" onClick={() => setDeleting(m.name)} aria-label={`Delete ${m.name}`}><Trash aria-hidden="true" /></button>
                      </>
                    )}
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      )}
    </section>
  )
}

function PullCard({ onInstalled }: { onInstalled: () => void }) {
  const id = useId()
  const [name, setName] = useState('')
  const [pull, setPull] = useState<PullState | null>(null)
  const [running, setRunning] = useState(false)
  const abort = useRef<AbortController | null>(null)
  useEffect(() => () => abort.current?.abort(), [])

  const start = async (e: FormEvent) => {
    e.preventDefault()
    const model = name.trim()
    if (!model) return
    const controller = new AbortController()
    abort.current = controller
    setRunning(true)
    let state: PullState = { ...initialPull }
    setPull(state)
    try {
      const res = await ensureOk(await apiFetch('/models/pull', { method: 'POST', body: jsonBody({ name: model }), signal: controller.signal }), 'The download could not start.')
      if (!res.body) throw new Error('no body')
      for await (const line of streamLines(res.body)) {
        const ev = parseSseData(line)
        if (!ev) continue
        state = applyPullEvent(state, ev)
        setPull(state)
      }
      if (state.done) { onInstalled(); setName('') }
      else if (controller.signal.aborted) setPull({ ...state, status: 'Cancelled', error: null })
      else if (!state.error) setPull({ ...state, status: 'Stopped', error: 'The download stopped before it finished.' })
    } catch (err) {
      const cancelled = isAbortError(err) || controller.signal.aborted
      setPull({ ...state, status: cancelled ? 'Cancelled' : 'Failed', error: cancelled ? null : errorMessage(err, 'The download failed.') })
    } finally {
      setRunning(false)
      abort.current = null
    }
  }

  return (
    <section className="ui-card" aria-labelledby={`${id}-t`}>
      <h2 id={`${id}-t`}><DownloadSimple aria-hidden="true" /> Pull a model</h2>
      <form className="lm-form-row" onSubmit={e => void start(e)}>
        <label htmlFor={`${id}-name`} className="ui-sr">Model name</label>
        <input id={`${id}-name`} className="ui-input" value={name} onChange={e => setName(e.target.value)} placeholder="llama3.2, qwen2.5:7b…" disabled={running} spellCheck={false} />
        {running
          ? <button type="button" className="ui-btn" onClick={() => abort.current?.abort()}><StopCircle aria-hidden="true" /> Cancel</button>
          : <button type="submit" className="ui-btn ui-btn-primary" disabled={!name.trim()}><DownloadSimple aria-hidden="true" /> Pull</button>}
      </form>
      <div className="lm-suggestions" role="group" aria-label="Suggested models">
        {SUGGESTED_MODELS.map(s => (
          <button key={s.name} type="button" className="lm-chip" disabled={running} onClick={() => setName(s.name)} title={s.note}>
            {s.vision && <Eye aria-hidden="true" />} {s.name} <span className="lm-chip-note">{s.note}</span>
          </button>
        ))}
      </div>
      {pull && (
        <div className="lm-progress" role="status" aria-live="polite">
          <div className="lm-progress-head"><span>{pull.status}</span>{pull.percent !== null && <span>{pull.percent}%</span>}</div>
          <div className="lm-bar" role="progressbar" aria-valuemin={0} aria-valuemax={100} aria-valuenow={pull.percent ?? undefined} aria-label="Download progress">
            <span style={{ width: `${pull.percent ?? 0}%` }} />
          </div>
          {pull.error && <p className="lm-error-text">{pull.error}</p>}
          {pull.done && <p className="lm-ok-text"><CheckCircle aria-hidden="true" /> Installed.</p>}
        </div>
      )}
    </section>
  )
}

function TryCard({ installed, model, setModel }: { installed: Installed[]; model: string; setModel: (m: string) => void }) {
  const id = useId()
  const [prompt, setPrompt] = useState('Say hello in one short sentence.')
  const [result, setResult] = useState<TryResult | null>(null)
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState<string | null>(null)
  const chosen = installed.some(m => m.name === model) ? model : installed[0]?.name ?? ''

  const run = async (e: FormEvent) => {
    e.preventDefault()
    setBusy(true); setError(null); setResult(null)
    try { setResult(await apiJson<TryResult>('/models/try', { method: 'POST', body: jsonBody({ model: chosen, prompt }) }, 'The model didn’t answer.')) }
    catch (err) { setError(errorMessage(err, 'The model didn’t answer.')) } finally { setBusy(false) }
  }

  return (
    <section className="ui-card" id="lm-try" aria-labelledby={`${id}-t`}>
      <h2 id={`${id}-t`}><Lightning aria-hidden="true" /> Try a model</h2>
      {installed.length === 0 ? <p className="ui-muted">Pull a model to try it.</p> : (
        <form className="lm-form-col" onSubmit={e => void run(e)}>
          <label className="ui-field">
            <span>Model</span>
            <select value={chosen} onChange={e => setModel(e.target.value)}>
              {installed.map(m => <option key={m.name} value={m.name}>{m.name}</option>)}
            </select>
          </label>
          <label className="ui-field">
            <span>Prompt</span>
            <textarea rows={3} value={prompt} onChange={e => setPrompt(e.target.value)} maxLength={2000} />
          </label>
          <div className="ui-actions">
            <button type="submit" className="ui-btn ui-btn-primary" disabled={busy || !chosen}>
              {busy ? <><span className="ui-spin" aria-hidden="true" /> Running… (the first run loads the model)</> : <><Play aria-hidden="true" /> Send</>}
            </button>
          </div>
        </form>
      )}
      {error && <div className="ui-alert ui-alert-error" role="alert"><WarningCircle aria-hidden="true" /><div>{error}</div></div>}
      {result && (
        <div className="lm-reply" role="status">
          <p>{result.reply || <em>(empty reply)</em>}</p>
          <div className="lm-stats">
            <span><strong>{result.tokensPerSecond}</strong> tokens/s</span>
            <span><strong>{result.evalCount}</strong> tokens</span>
            <span><strong>{(result.durationMs / 1000).toFixed(1)}</strong> s in all</span>
          </div>
        </div>
      )}
    </section>
  )
}
