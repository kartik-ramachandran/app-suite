import { useCallback, useEffect, useRef, useState, type FormEvent } from 'react'
import PhosphorIcon from '../components/PhosphorIcon'
import Sheet from '../components/Sheet'
import { errorMessage, errorStatus } from '../utils/errors'
import {
  browserTimeZone, getBriefing, getBriefingSettings, requestSummary, saveBriefingSettings,
  type Briefing, type BriefingItem, type BriefingSection, type BriefingSettings, type SectionKey,
} from '../features/briefing/briefingApi'
import { greeting, headline, localToday, longDate, splitSections } from '../features/briefing/briefingFormat'
import {
  askNotificationPermission, notificationPermission, useMorningNotification,
} from '../features/briefing/useMorningNotification'
import './TodayPage.css'

const ICONS: Record<SectionKey, string> = {
  due: 'bi-receipt', calendar: 'bi-calendar-event', plants: 'bi-flower1',
  followups: 'bi-list-check', people: 'bi-people', activity: 'bi-bell',
}
const AI_MISSING = "AI isn't set up, so there's no summary. Add an AI provider in Atrium's settings; everything else here works without it."

export default function TodayPage() {
  const [settingsOpen, setSettingsOpen] = useState(false)
  const [data, setData] = useState<Briefing | null>(null)
  const [error, setError] = useState('')
  const [summary, setSummary] = useState<string | null>(null)
  const [summaryBusy, setSummaryBusy] = useState(false)
  const [summaryError, setSummaryError] = useState('')
  const autoAsked = useRef(false)
  const { pending, dismiss } = useMorningNotification()

  const [reloads, setReloads] = useState(0)
  const load = useCallback(() => setReloads(n => n + 1), [])
  useEffect(() => {
    let live = true
    getBriefing()
      .then(b => { if (live) { setData(b); setSummary(b.summary); setError('') } })
      .catch(e => { if (live) setError(errorMessage(e, 'Could not load your briefing.')) })
    return () => { live = false }
  }, [reloads])

  const summarise = useCallback(async (refresh: boolean) => {
    setSummaryBusy(true); setSummaryError('')
    try { setSummary((await requestSummary(refresh)).summary) }
    catch (e) { setSummaryError(errorStatus(e) === 503 ? AI_MISSING : errorMessage(e, 'Could not write a summary right now.')) }
    finally { setSummaryBusy(false) }
  }, [])

  // With "show the summary" on, ask once per visit; the server caches it for the day.
  useEffect(() => {
    if (data?.showSummary && data.aiAvailable && !data.summary && !autoAsked.current) { autoAsked.current = true; void summarise(false) }
  }, [data, summarise])

  const hour = new Date().getHours()
  const parts = data ? splitSections(data.sections) : null

  return (
    <div className="bf-page">
      {pending && (
        <div className="bf-banner" role="status">
          <PhosphorIcon className="bi bi-bell" aria-hidden="true" />
          <span><strong>Your morning notification:</strong> {pending.headline}.</span>
          <button type="button" className="mod-btn" onClick={() => void dismiss()}>Dismiss</button>
        </div>
      )}

      <header className="bf-hero">
        <div>
          <p className="bf-date">{longDate(data?.date ?? localToday())}</p>
          <h1>{greeting(hour)}</h1>
          {data && <p className="bf-headline">{headline(data.sections)}</p>}
        </div>
        <div className="bf-hero-actions">
          <button type="button" className="mod-btn" onClick={load} aria-label="Refresh the briefing">
            <PhosphorIcon className="bi bi-arrow-clockwise" aria-hidden="true" /> Refresh
          </button>
          <button type="button" className="mod-btn" onClick={() => setSettingsOpen(true)}>
            <PhosphorIcon className="bi bi-bell" aria-hidden="true" /> Morning notification
          </button>
        </div>
      </header>

      {error ? (
        <div className="mod-alert mod-alert-error" role="alert">
          <PhosphorIcon className="bi bi-exclamation-triangle" aria-hidden="true" /> {error}
          <button type="button" className="mod-btn" onClick={load}>Try again</button>
        </div>
      ) : !data || !parts ? (
        <div className="bf-loading" aria-busy="true"><span className="mod-spin" aria-hidden="true" /> Gathering your day…</div>
      ) : (
        <>
          <section className="bf-summary" aria-labelledby="bf-summary-title">
            <h2 id="bf-summary-title" className="mod-visually-hidden">Summary</h2>
            {summary ? (
              <>
                <p className="bf-summary-text">{summary}</p>
                <button type="button" className="mod-btn" onClick={() => void summarise(true)} disabled={summaryBusy}>
                  <PhosphorIcon className="bi bi-arrow-clockwise" aria-hidden="true" /> {summaryBusy ? 'Rewriting…' : 'Rewrite'}
                </button>
              </>
            ) : summaryBusy ? (
              <p className="bf-muted" aria-live="polite"><span className="mod-spin" aria-hidden="true" /> Writing a summary…</p>
            ) : data.aiAvailable ? (
              <button type="button" className="mod-btn" onClick={() => void summarise(false)}>
                <PhosphorIcon className="bi bi-stars" aria-hidden="true" /> Summarise my day
              </button>
            ) : (
              <p className="bf-muted"><PhosphorIcon className="bi bi-info-circle" aria-hidden="true" /> {AI_MISSING}</p>
            )}
            {summaryError && <p className="bf-muted" role="status">{summaryError}</p>}
          </section>

          {parts.busy.length === 0 && parts.unavailable.length === 0 && parts.missing.length < data.sections.length ? (
            <div className="bf-clear">
              <PhosphorIcon className="bi bi-sun" aria-hidden="true" />
              <h2>All clear</h2>
              <p>Nothing is due, no meetings today, the plants are fine and no one is waiting on you. Enjoy it.</p>
            </div>
          ) : (
            <div className="bf-grid">
              {parts.busy.map(s => <SectionCard key={s.key} section={s} />)}
              {parts.unavailable.map(s => (
                <section key={s.key} className="bf-card bf-card-muted" aria-labelledby={`bf-${s.key}`}>
                  <h2 id={`bf-${s.key}`}><PhosphorIcon className={`bi ${ICONS[s.key]}`} aria-hidden="true" /> {s.title}</h2>
                  <p className="bf-muted">This part couldn't be loaded just now. The rest of your briefing is up to date.</p>
                </section>
              ))}
            </div>
          )}

          {parts.missing.length > 0 && (
            <section className="bf-setup" aria-labelledby="bf-setup-title">
              <h2 id="bf-setup-title">Not set up yet</h2>
              <ul>
                {parts.missing.map(s => (
                  <li key={s.key}><PhosphorIcon className={`bi ${ICONS[s.key]}`} aria-hidden="true" /> <span><strong>{s.title}.</strong> {s.notes.join(' ')}</span></li>
                ))}
              </ul>
            </section>
          )}

          {parts.clear.length > 0 && parts.busy.length > 0 && (
            <p className="bf-also-clear">
              <PhosphorIcon className="bi bi-check-circle" aria-hidden="true" /> Nothing for: {parts.clear.map(s => s.title.toLowerCase()).join(', ')}.
            </p>
          )}
        </>
      )}

      <SettingsSheet open={settingsOpen} onClose={() => setSettingsOpen(false)} onSaved={load} />
    </div>
  )
}

function ItemBody({ item }: { item: BriefingItem }) {
  return (
    <>
      <span className="bf-item-main">
        <span className="bf-item-title">{item.title}</span>
        <span className="bf-item-detail">{[item.detail, item.appTitle].filter(Boolean).join(' · ')}</span>
      </span>
      {item.when && <span className={`bf-when${item.tone ? ` ${item.tone}` : ''}`}>{item.when}</span>}
      {item.url && <PhosphorIcon className="bi bi-box-arrow-up-right bf-out" aria-hidden="true" />}
    </>
  )
}

function SectionCard({ section: s }: { section: BriefingSection }) {
  const more = s.count - s.items.length
  return (
    <section className="bf-card" aria-labelledby={`bf-${s.key}`}>
      <h2 id={`bf-${s.key}`}>
        <PhosphorIcon className={`bi ${ICONS[s.key]}`} aria-hidden="true" /> {s.title}
        <span className="bf-count" aria-label={`${s.count} ${s.count === 1 ? 'item' : 'items'}`}>{s.count}</span>
      </h2>
      <ul className="bf-items">
        {s.items.map((i, n) => (
          <li key={`${i.app}-${i.title}-${n}`}>
            {i.url
              ? <a className="bf-item" href={i.url} target="_blank" rel="noopener noreferrer" aria-label={`${i.title}${i.when ? `, ${i.when}` : ''} — open in ${i.appTitle}`}><ItemBody item={i} /></a>
              : <div className="bf-item"><ItemBody item={i} /></div>}
          </li>
        ))}
      </ul>
      {more > 0 && <p className="bf-muted">and {more} more in the apps.</p>}
      {s.notes.length > 0 && <p className="bf-note">{s.notes.join(' ')}</p>}
    </section>
  )
}

function zoneList(current: string): string[] {
  const intl = Intl as unknown as { supportedValuesOf?: (key: string) => string[] }
  let zones: string[] = []
  try { zones = intl.supportedValuesOf?.('timeZone') ?? [] } catch { zones = [] }
  return Array.from(new Set([current, 'UTC', ...zones]))
}

function SettingsSheet({ open, onClose, onSaved }: { open: boolean; onClose: () => void; onSaved: () => void }) {
  const [form, setForm] = useState<BriefingSettings | null>(null)
  const [error, setError] = useState('')
  const [saved, setSaved] = useState('')
  const [busy, setBusy] = useState(false)
  const [permission, setPermission] = useState(notificationPermission)

  useEffect(() => {
    if (!open) return
    let live = true
    getBriefingSettings()
      .then(s => { if (live) { setForm({ ...s, timeZone: s.enabled ? s.timeZone : browserTimeZone() }); setError(''); setSaved('') } })
      .catch(e => { if (live) setError(errorMessage(e, 'Could not load your settings.')) })
    return () => { live = false; setForm(null) }
  }, [open])

  const submit = async (e: FormEvent) => {
    e.preventDefault()
    if (!form) return
    setBusy(true); setError(''); setSaved('')
    try {
      const s = await saveBriefingSettings(form)
      setForm(f => f ? { ...f, ...s } : f)
      setSaved(s.enabled ? `Saved. Each day at ${s.sendAt} (${s.timeZone.replace(/_/g, ' ')}) Today shows a notification.` : 'Saved. The morning notification is off.')
      onSaved()
    } catch (err) { setError(errorMessage(err, 'Could not save.')) }
    finally { setBusy(false) }
  }

  const allow = async () => setPermission(await askNotificationPermission())
  const set = <K extends keyof BriefingSettings>(k: K, v: BriefingSettings[K]) => setForm(f => f ? { ...f, [k]: v } : f)
  const formId = 'bf-settings-form'
  return (
    <Sheet
      open={open}
      title="Morning notification"
      onClose={onClose}
      footer={<>
        <button type="button" className="mod-btn" onClick={onClose}>Close</button>
        <button type="submit" form={formId} className="mod-btn mod-btn-primary" disabled={busy || !form}>{busy ? 'Saving…' : 'Save'}</button>
      </>}
    >
      {error && <div className="mod-alert mod-alert-error" role="alert">{error}</div>}
      <div aria-live="polite">{saved && <div className="mod-alert mod-alert-ok">{saved}</div>}</div>
      {!form ? (!error && <p className="bf-muted"><span className="mod-spin" aria-hidden="true" /> Loading…</p>) : (
        <form id={formId} onSubmit={submit} className="bf-settings">
          <p className="bf-muted">
            At the time you choose, Today files a short notification. If Today is open (in Atrium or a browser tab) it pops up
            as a system notification; otherwise it waits as a banner here.
          </p>
          <label className="mod-check">
            <input type="checkbox" checked={form.enabled} onChange={e => set('enabled', e.target.checked)} />
            Send me a morning notification
          </label>
          <label className="mod-field"><span>Time</span>
            <input type="time" value={form.sendAt} onChange={e => set('sendAt', e.target.value)} required />
          </label>
          <label className="mod-field"><span>Time zone</span>
            <select value={form.timeZone} onChange={e => set('timeZone', e.target.value)}>
              {zoneList(form.timeZone).map(z => <option key={z} value={z}>{z.replace(/_/g, ' ')}</option>)}
            </select>
          </label>
          <label className="mod-check">
            <input type="checkbox" checked={form.showSummary} onChange={e => set('showSummary', e.target.checked)} />
            Write an AI summary at the top of Today (when AI is set up)
          </label>
          <div className="bf-permission">
            {permission === 'granted' && <p className="bf-muted"><PhosphorIcon className="bi bi-check-circle" aria-hidden="true" /> System notifications are allowed.</p>}
            {permission === 'denied' && <p className="bf-muted">System notifications are blocked for this page, so you'll see the banner only.</p>}
            {permission === 'unsupported' && <p className="bf-muted">This window can't show system notifications, so you'll see the banner only.</p>}
            {permission === 'default' && (
              <button type="button" className="mod-btn" onClick={() => void allow()}>
                <PhosphorIcon className="bi bi-bell" aria-hidden="true" /> Allow system notifications
              </button>
            )}
          </div>
        </form>
      )}
    </Sheet>
  )
}
