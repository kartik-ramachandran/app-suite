import { useCallback, useEffect, useId, useState } from 'react'
import type { FormEvent } from 'react'
import {
  ArrowCounterClockwise, CalendarCheck, CheckCircle, ClockCounterClockwise, DownloadSimple, Eye, EyeSlash, FolderOpen,
  Info, Play, ShieldCheck, Trash, UploadSimple, Vault, Warning, WarningCircle,
} from '@phosphor-icons/react'
import { ApiError, apiFetch, apiJson, ensureOk, errorMessage, jsonBody } from '../services/api'
import {
  RESTORE_CONFIRM_WORD, STALE_AFTER_DAYS, ageLabel, fileNameFromDisposition, formatBytes, isBackupStale, listNames, passphraseStrength,
} from '../logic/backupLogic'
import './BackupPage.css'

interface AppRow { slug: string; title: string; sizeBytes: number; fileCount: number; running: boolean; lastBackupAt: string | null }
interface Schedule {
  enabled: boolean; folder: string | null; hour: number; retentionCount: number; passphraseSet: boolean; apps: string[]
  nextRunAt: string | null; lastRunAt: string | null; lastRunStatus: string | null; lastRunError: string | null
}
interface Overview { dataRootFound: boolean; dataRoot: string | null; apps: AppRow[]; lastBackupAt: string | null; minPassphraseLength: number; schedule: Schedule }
interface StagedApp { slug: string; title: string; fileCount: number; bytes: number; existsHere: boolean; running: boolean; runningReason: string | null }
interface Staged { id: string; stagedAt: string; backupCreatedAt: string; backupMachine: string; appVersion: string; apps: StagedApp[]; notes: string[] }
interface RestoreResult { slug: string; title: string; restored: boolean; message: string | null }
interface Rollback { name: string; createdAt: string; reason: string; apps: string[]; bytes: number }
interface Run { id: number; createdAt: string; kind: string; fileName: string | null; sizeBytes: number; status: string; error: string | null; apps: string[] }
interface ScheduledFile { name: string; sizeBytes: number; createdAt: string }
interface RunningInfo { slug: string; title: string; reason: string | null }

const when = (iso: string | null | undefined) => (iso ? new Date(iso).toLocaleString() : 'never')
const titleOf = (apps: AppRow[], slug: string) => apps.find(a => a.slug === slug)?.title ?? slug

export default function BackupPage() {
  const [overview, setOverview] = useState<Overview | null>(null)
  const [loading, setLoading] = useState(true)
  const [loadError, setLoadError] = useState<string | null>(null)
  const [selected, setSelected] = useState<Set<string> | null>(null)
  const [refreshKey, setRefreshKey] = useState(0)

  const load = useCallback(() => apiJson<Overview>('/backup/overview', {}, 'Could not load the apps.').then(
    data => { setOverview(data); setLoadError(null) },
    e => setLoadError(errorMessage(e, 'Could not load the apps.')),
  ).finally(() => setLoading(false)), [])
  useEffect(() => { void load() }, [load])
  const reloadAll = useCallback(() => { void load(); setRefreshKey(k => k + 1) }, [load])

  const apps = overview?.apps ?? []
  const chosen = selected ?? new Set(apps.map(a => a.slug))

  return (
    <div className="bk-page">
      <header className="bk-hero">
        <h1><Vault weight="duotone" aria-hidden="true" /> Backup &amp; Restore</h1>
        <p>One encrypted file holds every Atrium app’s data: their databases, copied safely even while they run, and the files they saved. Restore all of it or just the apps you choose.</p>
      </header>

      {loading && (
        <section className="ui-card" aria-busy="true" aria-label="Loading">
          <p className="ui-muted" role="status">Looking at your apps’ data…</p>
          <div className="ui-skeleton" /><div className="ui-skeleton" style={{ width: '70%' }} />
        </section>
      )}

      {loadError && (
        <div className="ui-alert ui-alert-error" role="alert">
          <WarningCircle aria-hidden="true" /><div>{loadError}</div>
          <button type="button" className="ui-btn ui-btn-sm" onClick={() => { setLoading(true); void load() }}>Try again</button>
        </div>
      )}

      {overview && !overview.dataRootFound && (
        <div className="ui-alert ui-alert-warn" role="status">
          <Warning aria-hidden="true" />
          <div><strong>Atrium’s data folder wasn’t found.</strong> Open Backup &amp; Restore from Atrium: it backs up the folder Atrium keeps every app’s data in.</div>
        </div>
      )}

      {overview && overview.dataRootFound && (
        <>
          <AppsCard apps={apps} chosen={chosen} onChange={setSelected} onRefresh={() => void load()} />
          <CreateCard apps={apps} chosen={chosen} minLength={overview.minPassphraseLength} lastBackupAt={overview.lastBackupAt} onCreated={reloadAll} />
          <RestoreCard onChanged={reloadAll} />
          <ScheduleCard schedule={overview.schedule} apps={apps} minLength={overview.minPassphraseLength} onSaved={reloadAll} />
          <RollbacksCard key={`rb-${refreshKey}`} apps={apps} onChanged={reloadAll} />
          <HistoryCard key={`h-${refreshKey}`} apps={apps} />
          <ExplainCard dataRoot={overview.dataRoot} />
        </>
      )}
    </div>
  )
}

// ── Apps ───────────────────────────────────────────────────────────────────

function AppsCard({ apps, chosen, onChange, onRefresh }: { apps: AppRow[]; chosen: Set<string>; onChange: (s: Set<string>) => void; onRefresh: () => void }) {
  const all = apps.length > 0 && chosen.size === apps.length
  const toggle = (slug: string) => {
    const next = new Set(chosen)
    if (next.has(slug)) next.delete(slug); else next.add(slug)
    onChange(next)
  }
  return (
    <section className="ui-card" aria-labelledby="bk-apps-t">
      <div className="ui-card-head">
        <h2 id="bk-apps-t"><FolderOpen aria-hidden="true" /> Your apps’ data</h2>
        <button type="button" className="ui-btn ui-btn-sm ui-btn-ghost" onClick={onRefresh}>Refresh</button>
      </div>
      {apps.length === 0 ? (
        <div className="ui-empty"><FolderOpen aria-hidden="true" /><p>No app has saved anything yet. Once you use an app in Atrium, its data appears here.</p></div>
      ) : (
        <>
          <p className="ui-muted">Tick the apps to put in the next backup. All are ticked to start with.</p>
          <div className="ui-table-wrap">
            <table className="ui-table bk-apps">
              <thead>
                <tr>
                  <th scope="col"><label className="ui-check"><input type="checkbox" checked={all} onChange={() => onChange(new Set(all ? [] : apps.map(a => a.slug)))} aria-label="Choose all apps" /></label></th>
                  <th scope="col">App</th><th scope="col">Size</th><th scope="col">Last backup</th><th scope="col">Now</th>
                </tr>
              </thead>
              <tbody>
                {apps.map(a => {
                  const stale = isBackupStale(a.lastBackupAt)
                  return (
                    <tr key={a.slug}>
                      <td data-label="Include"><label className="ui-check"><input type="checkbox" checked={chosen.has(a.slug)} onChange={() => toggle(a.slug)} aria-label={`Include ${a.title}`} /></label></td>
                      <td data-label="App"><strong>{a.title}</strong><div className="ui-hint">{a.fileCount} file{a.fileCount === 1 ? '' : 's'}</div></td>
                      <td data-label="Size">{formatBytes(a.sizeBytes)}</td>
                      <td data-label="Last backup">
                        <span className={stale ? 'bk-stale' : ''} title={a.lastBackupAt ? when(a.lastBackupAt) : undefined}>{ageLabel(a.lastBackupAt)}</span>
                      </td>
                      <td data-label="Now">{a.running ? <span className="ui-pill ui-pill-ok">Running</span> : <span className="ui-pill">Stopped</span>}</td>
                    </tr>
                  )
                })}
              </tbody>
            </table>
          </div>
        </>
      )}
    </section>
  )
}

// ── Create ─────────────────────────────────────────────────────────────────

function PassphraseFields({ id, minLength, value, onChange, confirm, onConfirm }: {
  id: string; minLength: number; value: string; onChange: (v: string) => void; confirm: string; onConfirm: (v: string) => void
}) {
  const [show, setShow] = useState(false)
  const strength = passphraseStrength(value, minLength)
  const mismatch = confirm.length > 0 && confirm !== value
  return (
    <>
      <div className="ui-field">
        <label htmlFor={`${id}-pass`}>Passphrase</label>
        <div className="bk-input-row">
          <input id={`${id}-pass`} type={show ? 'text' : 'password'} autoComplete="new-password" value={value} onChange={e => onChange(e.target.value)} aria-describedby={`${id}-strength`} />
          <button type="button" className="ui-btn ui-btn-ghost" onClick={() => setShow(v => !v)} aria-pressed={show}>
            {show ? <EyeSlash aria-hidden="true" /> : <Eye aria-hidden="true" />} {show ? 'Hide' : 'Show'}
          </button>
        </div>
      </div>
      <div id={`${id}-strength`} className="bk-strength" aria-live="polite">
        <div className="bk-meter" aria-hidden="true">
          {[1, 2, 3, 4].map(i => <span key={i} className={i <= strength.score ? `bk-meter-on bk-meter-${strength.score}` : ''} />)}
        </div>
        <span><strong>{strength.label}.</strong> {strength.hint}</span>
      </div>
      <label className="ui-field">
        <span>Type it again</span>
        <input type={show ? 'text' : 'password'} autoComplete="new-password" value={confirm} onChange={e => onConfirm(e.target.value)} aria-invalid={mismatch} />
      </label>
      {mismatch && <span className="bk-error-text" role="alert">The two passphrases differ.</span>}
    </>
  )
}

function CreateCard({ apps, chosen, minLength, lastBackupAt, onCreated }: { apps: AppRow[]; chosen: Set<string>; minLength: number; lastBackupAt: string | null; onCreated: () => void }) {
  const id = useId()
  const [passphrase, setPassphrase] = useState('')
  const [confirm, setConfirm] = useState('')
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState<string | null>(null)
  const [done, setDone] = useState<string | null>(null)
  const list = apps.filter(a => chosen.has(a.slug))
  const canCreate = passphraseStrength(passphrase, minLength).score > 0 && confirm === passphrase && list.length > 0 && !busy
  const everything = list.length === apps.length

  const create = async (e: FormEvent) => {
    e.preventDefault()
    if (!canCreate) return
    setBusy(true); setError(null); setDone(null)
    try {
      const res = await ensureOk(await apiFetch('/backup', { method: 'POST', body: jsonBody({ passphrase, apps: everything ? [] : list.map(a => a.slug) }) }), 'The backup could not be made.')
      const name = fileNameFromDisposition(res.headers.get('Content-Disposition'), 'atrium-backup.atbackup')
      const skipped = Number(res.headers.get('X-Backup-Skipped') ?? '0')
      const blob = await res.blob()
      const url = URL.createObjectURL(blob)
      const a = document.createElement('a')
      a.href = url
      a.download = name
      document.body.appendChild(a)
      a.click()
      a.remove()
      setTimeout(() => URL.revokeObjectURL(url), 10_000)
      setDone(`Downloaded ${name} (${formatBytes(blob.size)}) with ${list.length} app${list.length === 1 ? '' : 's'}.${skipped > 0 ? ` ${skipped} file(s) were in use and left out.` : ''} Keep it somewhere other than this computer.`)
      setPassphrase(''); setConfirm('')
      onCreated()
    } catch (err) {
      setError(errorMessage(err, 'The backup could not be made.'))
    } finally {
      setBusy(false)
    }
  }

  const stale = isBackupStale(lastBackupAt)
  return (
    <section className="ui-card" aria-labelledby={`${id}-t`}>
      <div className="ui-card-head">
        <h2 id={`${id}-t`}><DownloadSimple aria-hidden="true" /> Create a backup</h2>
        <span className={`ui-pill ${stale ? 'ui-pill-warn' : 'ui-pill-ok'}`}>Last: {ageLabel(lastBackupAt)}</span>
      </div>
      {stale && <p className="ui-muted">{lastBackupAt ? `Your last backup is more than ${STALE_AFTER_DAYS} days old.` : 'You haven’t made a backup yet.'}</p>}
      <p className="ui-muted">The file is encrypted with a passphrase you choose (AES-256-GCM). It isn’t stored anywhere: lose it and the backup can’t be opened.</p>
      <form className="bk-form" onSubmit={e => void create(e)}>
        <PassphraseFields id={id} minLength={minLength} value={passphrase} onChange={setPassphrase} confirm={confirm} onConfirm={setConfirm} />
        <div className="ui-actions">
          <button type="submit" className="ui-btn ui-btn-primary" disabled={!canCreate}>
            {busy ? <><span className="ui-spin" aria-hidden="true" /> Backing up…</> : <><DownloadSimple aria-hidden="true" /> {everything ? `Back up all ${list.length} apps` : `Back up ${list.length} app${list.length === 1 ? '' : 's'}`}</>}
          </button>
          {list.length === 0 && <span className="ui-hint">Tick at least one app above.</span>}
        </div>
      </form>
      {error && <div className="ui-alert ui-alert-error" role="alert"><WarningCircle aria-hidden="true" /><div>{error}</div></div>}
      {done && <div className="ui-alert ui-alert-ok" role="status"><CheckCircle aria-hidden="true" /><div>{done}</div></div>}
    </section>
  )
}

// ── Restore ────────────────────────────────────────────────────────────────

type Step = 'choose' | 'pick' | 'confirm' | 'done'

function RestoreCard({ onChanged }: { onChanged: () => void }) {
  const id = useId()
  const [step, setStep] = useState<Step>('choose')
  const [source, setSource] = useState<'upload' | 'folder'>('upload')
  const [file, setFile] = useState<File | null>(null)
  const [folderFiles, setFolderFiles] = useState<ScheduledFile[]>([])
  const [folderFile, setFolderFile] = useState('')
  const [passphrase, setPassphrase] = useState('')
  const [staged, setStaged] = useState<Staged | null>(null)
  const [picked, setPicked] = useState<Set<string>>(new Set())
  const [typed, setTyped] = useState('')
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState<string | null>(null)
  const [running, setRunning] = useState<RunningInfo[]>([])
  const [results, setResults] = useState<RestoreResult[] | null>(null)

  useEffect(() => {
    let live = true
    void (async () => {
      try {
        const [current, files] = await Promise.all([
          apiJson<Staged | null>('/restore/stage'),
          apiJson<ScheduledFile[]>('/backup/schedule/files'),
        ])
        if (!live) return
        setFolderFiles(files)
        if (current) { setStaged(current); setPicked(new Set(current.apps.map(a => a.slug))); setStep('pick') }
      } catch { /* the overview already reports a backend that's down */ }
    })()
    return () => { live = false }
  }, [])

  const reset = () => { setStep('choose'); setStaged(null); setTyped(''); setRunning([]); setError(null); setPassphrase(''); setFile(null) }

  const check = async (e: FormEvent) => {
    e.preventDefault()
    setBusy(true); setError(null); setResults(null)
    try {
      let s: Staged
      if (source === 'upload') {
        if (!file) return
        const form = new FormData()
        form.append('file', file)
        form.append('passphrase', passphrase)
        s = await apiJson<Staged>('/restore/stage', { method: 'POST', body: form }, 'The backup could not be checked.')
      } else {
        s = await apiJson<Staged>('/restore/stage-from-folder', { method: 'POST', body: jsonBody({ name: folderFile, passphrase }) }, 'The backup could not be checked.')
      }
      setStaged(s)
      setPicked(new Set(s.apps.map(a => a.slug)))
      setPassphrase('')
      setStep('pick')
    } catch (err) {
      setError(errorMessage(err, 'The backup could not be checked.'))
    } finally {
      setBusy(false)
    }
  }

  const recheck = async () => {
    setBusy(true); setError(null)
    try {
      const s = await apiJson<Staged | null>('/restore/stage')
      if (!s) { reset(); setError('The checked backup expired. Check it again.'); return }
      setStaged(s)
      setRunning(s.apps.filter(a => picked.has(a.slug) && a.running).map(a => ({ slug: a.slug, title: a.title, reason: a.runningReason })))
    } catch (err) { setError(errorMessage(err, 'Could not check the apps.')) } finally { setBusy(false) }
  }

  const cancel = async () => {
    setBusy(true)
    try { await apiJson('/restore/stage', { method: 'DELETE' }) } catch { /* nothing to cancel */ } finally { setBusy(false); reset() }
  }

  const apply = async () => {
    if (!staged) return
    setBusy(true); setError(null); setRunning([])
    try {
      const r = await apiJson<{ results: RestoreResult[] }>('/restore/apply', { method: 'POST', body: jsonBody({ stageId: staged.id, apps: [...picked], confirm: typed }) }, 'The restore failed.')
      setResults(r.results)
      setStep('done')
      setTyped('')
      onChanged()
    } catch (err) {
      const list: unknown = err instanceof ApiError && err.status === 409 ? err.body?.running : undefined
      if (Array.isArray(list)) setRunning((list as RunningInfo[]).filter(x => typeof x?.title === 'string'))
      setError(errorMessage(err, 'The restore failed.'))
    } finally {
      setBusy(false)
    }
  }

  const pickedApps = staged?.apps.filter(a => picked.has(a.slug)) ?? []
  const pickedRunning = pickedApps.filter(a => a.running)

  return (
    <section className="ui-card" aria-labelledby={`${id}-t`}>
      <h2 id={`${id}-t`}><ArrowCounterClockwise aria-hidden="true" /> Restore</h2>
      <ol className="bk-steps" aria-label="Restore steps">
        {(['choose', 'pick', 'confirm'] as const).map((s, i) => (
          <li key={s} className={step === s ? 'bk-step-on' : ''} aria-current={step === s ? 'step' : undefined}>{i + 1}. {s === 'choose' ? 'Check the backup' : s === 'pick' ? 'Choose apps' : 'Confirm'}</li>
        ))}
      </ol>

      {step === 'choose' && (
        <form className="bk-form" onSubmit={e => void check(e)}>
          <p className="ui-muted">The backup is checked first — passphrase, every file’s checksum, every database — before anything is replaced.</p>
          {folderFiles.length > 0 && (
            <fieldset className="bk-radios">
              <legend className="ui-sr">Where the backup is</legend>
              <label className="ui-check"><input type="radio" name={`${id}-src`} checked={source === 'upload'} onChange={() => setSource('upload')} /> A file on this computer</label>
              <label className="ui-check"><input type="radio" name={`${id}-src`} checked={source === 'folder'} onChange={() => { setSource('folder'); setFolderFile(f => f || folderFiles[0].name) }} /> A scheduled backup</label>
            </fieldset>
          )}
          {source === 'upload' ? (
            <label className="ui-field">
              <span>Backup file (.atbackup, up to 4 GB)</span>
              <input type="file" accept=".atbackup,application/octet-stream" onChange={e => setFile(e.target.files?.[0] ?? null)} />
            </label>
          ) : (
            <label className="ui-field">
              <span>Scheduled backup</span>
              <select value={folderFile} onChange={e => setFolderFile(e.target.value)}>
                {folderFiles.map(f => <option key={f.name} value={f.name}>{f.name} · {formatBytes(f.sizeBytes)}</option>)}
              </select>
            </label>
          )}
          <label className="ui-field">
            <span>Its passphrase</span>
            <input type="password" autoComplete="off" value={passphrase} onChange={e => setPassphrase(e.target.value)} />
          </label>
          <div className="ui-actions">
            <button type="submit" className="ui-btn ui-btn-primary" disabled={busy || !passphrase || (source === 'upload' ? !file : !folderFile)}>
              {busy ? <><span className="ui-spin" aria-hidden="true" /> Checking…</> : <><UploadSimple aria-hidden="true" /> Check backup</>}
            </button>
          </div>
        </form>
      )}

      {(step === 'pick' || step === 'confirm') && staged && (
        <div className="ui-alert ui-alert-ok" role="status">
          <ShieldCheck aria-hidden="true" />
          <div>Backup checked: made {when(staged.backupCreatedAt)}{staged.backupMachine ? ` on ${staged.backupMachine}` : ''}, {staged.apps.length} app{staged.apps.length === 1 ? '' : 's'}. Every file matched its checksum.</div>
        </div>
      )}

      {step === 'pick' && staged && (
        <div className="bk-form">
          <p className="ui-muted">Choose the apps to restore. Apps you leave unticked keep their current data.</p>
          <ul className="bk-pick">
            {staged.apps.map(a => (
              <li key={a.slug}>
                <label className="ui-check">
                  <input type="checkbox" checked={picked.has(a.slug)} onChange={() => setPicked(p => { const n = new Set(p); if (n.has(a.slug)) n.delete(a.slug); else n.add(a.slug); return n })} />
                  <span><strong>{a.title}</strong> <span className="ui-hint">{formatBytes(a.bytes)} · {a.fileCount} files{a.existsHere ? '' : ' · new on this computer'}</span></span>
                </label>
                {a.running && <span className="ui-pill ui-pill-warn" title={a.runningReason ?? undefined}>Running — stop it first</span>}
              </li>
            ))}
          </ul>
          {pickedRunning.length > 0 && (
            <div className="ui-alert ui-alert-warn" role="status">
              <Warning aria-hidden="true" />
              <div>Stop {listNames(pickedRunning.map(a => a.title))} in Atrium before restoring: a running app’s data can’t be replaced under it.</div>
              <button type="button" className="ui-btn ui-btn-sm" onClick={() => void recheck()} disabled={busy}>Check again</button>
            </div>
          )}
          <div className="ui-actions">
            <button type="button" className="ui-btn ui-btn-ghost" onClick={() => void cancel()} disabled={busy}>Cancel</button>
            <button type="button" className="ui-btn ui-btn-primary" disabled={picked.size === 0} onClick={() => { setError(null); setStep('confirm') }}>Continue</button>
          </div>
        </div>
      )}

      {step === 'confirm' && staged && (
        <div className="bk-confirm" role="group" aria-labelledby={`${id}-ct`}>
          <h3 id={`${id}-ct`}><Warning aria-hidden="true" /> Replace the data of {pickedApps.length} app{pickedApps.length === 1 ? '' : 's'}</h3>
          <ul>
            {pickedApps.map(a => <li key={a.slug}><strong>{a.title}</strong>: everything it holds now is replaced with the copy from {new Date(staged.backupCreatedAt).toLocaleDateString()}.</li>)}
          </ul>
          <p className="ui-muted">The current data isn’t deleted: it is kept as a rollback copy you can put back below.</p>
          <label className="ui-field">
            <span>Type <strong>{RESTORE_CONFIRM_WORD}</strong> to confirm</span>
            <input value={typed} onChange={e => setTyped(e.target.value)} autoComplete="off" />
          </label>
          {running.length > 0 && (
            <div className="ui-alert ui-alert-warn" role="status">
              <Warning aria-hidden="true" />
              <div>Still running: {running.map(r => r.title).join(', ')}. Stop {running.length === 1 ? 'it' : 'them'} in Atrium, then press Restore again.</div>
            </div>
          )}
          <div className="ui-actions">
            <button type="button" className="ui-btn ui-btn-ghost" onClick={() => setStep('pick')} disabled={busy}>Back</button>
            <button type="button" className="ui-btn ui-btn-danger" disabled={busy || typed !== RESTORE_CONFIRM_WORD} onClick={() => void apply()}>
              {busy ? <><span className="ui-spin" aria-hidden="true" /> Restoring…</> : `Restore ${listNames(pickedApps.map(a => a.title))}`}
            </button>
          </div>
        </div>
      )}

      {step === 'done' && results && (
        <>
          <ul className="bk-results" aria-live="polite">
            {results.map(r => (
              <li key={r.slug} className={r.restored ? 'bk-ok' : 'bk-fail'}>
                {r.restored ? <CheckCircle aria-hidden="true" /> : <WarningCircle aria-hidden="true" />}
                <strong>{r.title}</strong> {r.restored ? 'restored. Start it in Atrium to use it.' : r.message}
              </li>
            ))}
          </ul>
          {staged?.notes.map(n => <p key={n} className="ui-muted"><Info aria-hidden="true" /> {n}</p>)}
          <div className="ui-actions"><button type="button" className="ui-btn" onClick={reset}>Restore another backup</button></div>
        </>
      )}

      {error && <div className="ui-alert ui-alert-error" role="alert"><WarningCircle aria-hidden="true" /><div>{error}</div></div>}
    </section>
  )
}

// ── Schedule ───────────────────────────────────────────────────────────────

function ScheduleCard({ schedule, apps, minLength, onSaved }: { schedule: Schedule; apps: AppRow[]; minLength: number; onSaved: () => void }) {
  const id = useId()
  const [enabled, setEnabled] = useState(schedule.enabled)
  const [folder, setFolder] = useState(schedule.folder ?? '')
  const [hour, setHour] = useState(schedule.hour)
  const [keep, setKeep] = useState(schedule.retentionCount)
  const [onlySome, setOnlySome] = useState(schedule.apps.length > 0)
  const [some, setSome] = useState<Set<string>>(new Set(schedule.apps))
  const [changePass, setChangePass] = useState(!schedule.passphraseSet)
  const [passphrase, setPassphrase] = useState('')
  const [confirm, setConfirm] = useState('')
  const [busy, setBusy] = useState<'save' | 'run' | null>(null)
  const [error, setError] = useState<string | null>(null)
  const [message, setMessage] = useState<string | null>(null)

  const passOk = !changePass || (passphraseStrength(passphrase, minLength).score > 0 && passphrase === confirm)
  const save = async (e: FormEvent) => {
    e.preventDefault()
    setBusy('save'); setError(null); setMessage(null)
    try {
      await apiJson<Schedule>('/backup/schedule', {
        method: 'PUT',
        body: jsonBody({ enabled, folder, hour, retentionCount: keep, passphrase: changePass ? passphrase : null, apps: onlySome ? [...some] : [] }),
      }, 'Could not save the schedule.')
      setMessage(enabled ? `Saved. A backup runs every day at ${String(hour).padStart(2, '0')}:00.` : 'Saved. Scheduled backups are off.')
      setPassphrase(''); setConfirm(''); setChangePass(false)
      onSaved()
    } catch (err) { setError(errorMessage(err, 'Could not save the schedule.')) } finally { setBusy(null) }
  }
  const runNow = async () => {
    setBusy('run'); setError(null); setMessage(null)
    try {
      const r = await apiJson<{ fileName: string; sizeBytes: number }>('/backup/schedule/run', { method: 'POST' }, 'The backup could not be made.')
      setMessage(`Wrote ${r.fileName} (${formatBytes(r.sizeBytes)}) to the folder.`)
      onSaved()
    } catch (err) { setError(errorMessage(err, 'The backup could not be made.')) } finally { setBusy(null) }
  }

  return (
    <section className="ui-card" aria-labelledby={`${id}-t`}>
      <div className="ui-card-head">
        <h2 id={`${id}-t`}><CalendarCheck aria-hidden="true" /> Daily backup</h2>
        <span className={`ui-pill ${schedule.enabled ? (schedule.lastRunStatus === 'failed' ? 'ui-pill-bad' : 'ui-pill-ok') : ''}`}>
          {schedule.enabled ? (schedule.lastRunStatus === 'failed' ? 'Last run failed' : 'On') : 'Off'}
        </span>
      </div>
      <p className="ui-muted">
        {schedule.enabled
          ? `Next: ${when(schedule.nextRunAt)}. Last: ${when(schedule.lastRunAt)}${schedule.lastRunError ? ` — ${schedule.lastRunError}` : ''}.`
          : 'Off. Turn it on to write an encrypted backup to a folder every day — ideally a folder that is synced or on another drive.'}
      </p>
      <form className="bk-form" onSubmit={e => void save(e)}>
        <label className="ui-check"><input type="checkbox" checked={enabled} onChange={e => setEnabled(e.target.checked)} /> Back up every day</label>
        <label className="ui-field">
          <span>Folder</span>
          <input value={folder} onChange={e => setFolder(e.target.value)} placeholder="D:\Backups\Atrium" spellCheck={false} />
          <span className="ui-hint">A full path outside Atrium’s data folder. It is created if it doesn’t exist.</span>
        </label>
        <div className="bk-row">
          <label className="ui-field">
            <span>At</span>
            <select value={hour} onChange={e => setHour(Number(e.target.value))}>
              {Array.from({ length: 24 }, (_, h) => <option key={h} value={h}>{String(h).padStart(2, '0')}:00</option>)}
            </select>
          </label>
          <label className="ui-field">
            <span>Keep the newest</span>
            <input type="number" min={1} max={365} value={keep} onChange={e => setKeep(Math.max(1, Math.min(365, Number(e.target.value) || 1)))} />
          </label>
        </div>
        <fieldset className="bk-radios">
          <legend className="ui-field">Apps</legend>
          <label className="ui-check"><input type="radio" name={`${id}-apps`} checked={!onlySome} onChange={() => setOnlySome(false)} /> All apps, including ones added later</label>
          <label className="ui-check"><input type="radio" name={`${id}-apps`} checked={onlySome} onChange={() => setOnlySome(true)} /> Only these:</label>
          {onlySome && (
            <div className="bk-chips">
              {apps.map(a => (
                <label key={a.slug} className="ui-check bk-chip">
                  <input type="checkbox" checked={some.has(a.slug)} onChange={() => setSome(s => { const n = new Set(s); if (n.has(a.slug)) n.delete(a.slug); else n.add(a.slug); return n })} />
                  {a.title}
                </label>
              ))}
            </div>
          )}
        </fieldset>
        {schedule.passphraseSet && !changePass ? (
          <p className="ui-muted">A passphrase is saved for these backups (encrypted to this Windows account). <button type="button" className="bk-link" onClick={() => setChangePass(true)}>Change it</button></p>
        ) : (
          <PassphraseFields id={`${id}-p`} minLength={minLength} value={passphrase} onChange={setPassphrase} confirm={confirm} onConfirm={setConfirm} />
        )}
        <div className="ui-actions">
          <button type="submit" className="ui-btn ui-btn-primary" disabled={busy !== null || !passOk || (onlySome && some.size === 0)}>{busy === 'save' ? 'Saving…' : 'Save schedule'}</button>
          <button type="button" className="ui-btn" onClick={() => void runNow()} disabled={busy !== null || !schedule.folder || !schedule.passphraseSet}>
            {busy === 'run' ? <><span className="ui-spin" aria-hidden="true" /> Backing up…</> : <><Play aria-hidden="true" /> Run now</>}
          </button>
        </div>
      </form>
      {error && <div className="ui-alert ui-alert-error" role="alert"><WarningCircle aria-hidden="true" /><div>{error}</div></div>}
      {message && <div className="ui-alert ui-alert-ok" role="status"><CheckCircle aria-hidden="true" /><div>{message}</div></div>}
    </section>
  )
}

// ── Rollback copies ────────────────────────────────────────────────────────

function RollbacksCard({ apps, onChanged }: { apps: AppRow[]; onChanged: () => void }) {
  const [list, setList] = useState<Rollback[] | null>(null)
  const [error, setError] = useState<string | null>(null)
  const [undoing, setUndoing] = useState<string | null>(null)
  const [typed, setTyped] = useState('')
  const [busy, setBusy] = useState(false)
  const [message, setMessage] = useState<string | null>(null)

  const load = useCallback(() => apiJson<Rollback[]>('/restore/rollbacks').then(
    data => { setList(data); setError(null) },
    err => setError(errorMessage(err, 'Could not list the rollback copies.')),
  ), [])
  useEffect(() => { void load() }, [load])

  const remove = async (name: string) => {
    setBusy(true); setError(null); setMessage(null)
    try { await apiJson(`/restore/rollbacks/${encodeURIComponent(name)}`, { method: 'DELETE' }, 'Could not delete it.'); await load() } catch (err) { setError(errorMessage(err, 'Could not delete it.')) } finally { setBusy(false) }
  }
  const undo = async (name: string) => {
    setBusy(true); setError(null); setMessage(null)
    try {
      const r = await apiJson<{ results: RestoreResult[] }>(`/restore/rollbacks/${encodeURIComponent(name)}/undo`, { method: 'POST', body: jsonBody({ confirm: typed }) }, 'Putting it back failed.')
      setMessage(r.results.map(x => `${x.title}: ${x.restored ? 'put back' : x.message}`).join(' · '))
      setUndoing(null); setTyped('')
      await load()
      onChanged()
    } catch (err) { setError(errorMessage(err, 'Putting it back failed.')) } finally { setBusy(false) }
  }

  return (
    <section className="ui-card" aria-labelledby="bk-rb-t">
      <h2 id="bk-rb-t"><ClockCounterClockwise aria-hidden="true" /> Rollback copies</h2>
      <p className="ui-muted">Each restore keeps the data it replaced. Put a copy back if a restore wasn’t what you wanted, or delete it to free space.</p>
      {list === null && !error && <div className="ui-skeleton" aria-hidden="true" />}
      {list?.length === 0 && <div className="ui-empty"><ClockCounterClockwise aria-hidden="true" /><p>No rollback copies. They appear here after a restore.</p></div>}
      {list && list.length > 0 && (
        <ul className="bk-rollbacks">
          {list.map(r => {
            const names = listNames(r.apps.map(s => titleOf(apps, s)))
            return (
              <li key={r.name}>
                <div className="bk-rb-head">
                  <div><strong>{names}</strong><div className="ui-hint">Kept {when(r.createdAt)} · {formatBytes(r.bytes)} · {r.reason}</div></div>
                  <div className="bk-rb-actions">
                    <button type="button" className="ui-btn ui-btn-sm" onClick={() => { setUndoing(r.name); setTyped('') }} disabled={busy}>Put back</button>
                    <button type="button" className="ui-btn ui-btn-sm ui-btn-ghost" onClick={() => void remove(r.name)} disabled={busy} aria-label={`Delete the rollback copy of ${names}`}><Trash aria-hidden="true" /></button>
                  </div>
                </div>
                {undoing === r.name && (
                  <div className="bk-confirm">
                    <p>This replaces the current data of <strong>{names}</strong> with this copy. The current data becomes a new rollback copy. Stop {r.apps.length === 1 ? 'the app' : 'these apps'} in Atrium first.</p>
                    <label className="ui-field"><span>Type <strong>{RESTORE_CONFIRM_WORD}</strong> to confirm</span><input value={typed} onChange={e => setTyped(e.target.value)} autoComplete="off" /></label>
                    <div className="ui-actions">
                      <button type="button" className="ui-btn ui-btn-ghost" onClick={() => setUndoing(null)}>Cancel</button>
                      <button type="button" className="ui-btn ui-btn-danger" disabled={busy || typed !== RESTORE_CONFIRM_WORD} onClick={() => void undo(r.name)}>Put back {names}</button>
                    </div>
                  </div>
                )}
              </li>
            )
          })}
        </ul>
      )}
      {error && <div className="ui-alert ui-alert-error" role="alert"><WarningCircle aria-hidden="true" /><div>{error}</div></div>}
      {message && <div className="ui-alert ui-alert-ok" role="status"><CheckCircle aria-hidden="true" /><div>{message}</div></div>}
    </section>
  )
}

// ── History and explanation ────────────────────────────────────────────────

function HistoryCard({ apps }: { apps: AppRow[] }) {
  const [runs, setRuns] = useState<Run[] | null>(null)
  const [error, setError] = useState<string | null>(null)
  useEffect(() => {
    let live = true
    apiJson<Run[]>('/backup/history').then(r => { if (live) setRuns(r) }, e => { if (live) setError(errorMessage(e, 'Could not load the history.')) })
    return () => { live = false }
  }, [])
  return (
    <section className="ui-card" aria-labelledby="bk-h-t">
      <h2 id="bk-h-t"><ClockCounterClockwise aria-hidden="true" /> History</h2>
      {error && <div className="ui-alert ui-alert-error" role="alert"><WarningCircle aria-hidden="true" /><div>{error}</div></div>}
      {runs === null && !error && <div className="ui-skeleton" aria-hidden="true" />}
      {runs?.length === 0 && <p className="ui-muted">No backups yet.</p>}
      {runs && runs.length > 0 && (
        <div className="ui-table-wrap">
          <table className="ui-table bk-history">
            <thead><tr><th scope="col">When</th><th scope="col">How</th><th scope="col">Apps</th><th scope="col">Size</th><th scope="col">Result</th></tr></thead>
            <tbody>
              {runs.map(r => (
                <tr key={r.id}>
                  <td data-label="When">{when(r.createdAt)}</td>
                  <td data-label="How">{r.kind === 'scheduled' ? 'Scheduled' : 'Downloaded'}</td>
                  <td data-label="Apps">{r.apps.length === apps.length ? 'All' : r.apps.map(s => titleOf(apps, s)).join(', ')}</td>
                  <td data-label="Size">{r.sizeBytes ? formatBytes(r.sizeBytes) : '—'}</td>
                  <td data-label="Result">{r.status === 'ok' ? <span className="ui-pill ui-pill-ok">OK</span> : <span className="bk-error-text">{r.error ?? 'Failed'}</span>}</td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      )}
    </section>
  )
}

function ExplainCard({ dataRoot }: { dataRoot: string | null }) {
  return (
    <section className="ui-card" aria-labelledby="bk-x-t">
      <h2 id="bk-x-t"><Info aria-hidden="true" /> What a backup holds</h2>
      <div className="bk-columns">
        <div>
          <h3>Included</h3>
          <ul>
            <li>Each chosen app’s folder: its database (copied with SQLite’s online backup, so it is consistent while the app runs) and the files it saved.</li>
            <li>A manifest listing the apps and every file with its SHA-256 checksum.</li>
          </ul>
        </div>
        <div>
          <h3>Not included</h3>
          <ul>
            <li>Atrium’s own settings and your AI keys. Atrium keeps them outside the data folder, sealed to this Windows account, so they would only work here. After restoring onto another computer, enter the AI keys again in Atrium’s Settings.</li>
            <li>Ollama models, temporary files, and this app’s own folder (its schedule, rollback copies and keys).</li>
          </ul>
        </div>
      </div>
      {dataRoot && <p className="ui-muted">Atrium’s data folder: <span className="ui-mono">{dataRoot}</span></p>}
    </section>
  )
}
