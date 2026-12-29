import { useCallback, useEffect, useMemo, useState, type FormEvent } from 'react'
import { useSearchParams } from 'react-router-dom'
import PhosphorIcon from '../components/PhosphorIcon'
import ConfirmDialog from '../components/ConfirmDialog'
import { errorMessage } from '../utils/errors'
import PersonForm from '../features/people/PersonForm'
import MergeSheet from '../features/people/MergeSheet'
import AddFromCardSheet from '../features/people/AddFromCardSheet'
import {
  createPerson, deleteInteraction, deletePerson, getPerson, importLifeManager, importMeetings, listPeople, logInteraction,
  mergePeople, updatePerson, type InteractionKind, type PeopleList, type Person, type PersonDetail, type PersonInput,
} from '../features/people/peopleApi'
import { daysBetween, formatBirthday, importSummary, initials, localToday, matches, nudgeLabel, relativeDay } from '../features/people/peopleFormat'
import './PeoplePage.css'

type Filter = 'all' | 'reconnect' | 'birthdays'
const KINDS: { value: InteractionKind; label: string }[] = [
  { value: 'met', label: 'Met in person' }, { value: 'call', label: 'Call' }, { value: 'message', label: 'Message' },
  { value: 'email', label: 'Email' }, { value: 'other', label: 'Other' },
]
const SOURCES: Record<string, string> = {
  manual: 'added by hand', vcard: 'a vCard', 'card-scan': 'a card photo', 'life-manager': 'Life Manager', meetings: 'Meeting Manager',
}

export default function PeoplePage() {
  const [params, setParams] = useSearchParams()
  const selectedId = Number(params.get('id')) || null

  const [list, setList] = useState<PeopleList | null>(null)
  const [loadError, setLoadError] = useState('')
  const [reloads, setReloads] = useState(0)
  const [term, setTerm] = useState('')
  const [filter, setFilter] = useState<Filter>('all')
  const [tag, setTag] = useState('')
  const [notice, setNotice] = useState('')
  const [error, setError] = useState('')
  const [importing, setImporting] = useState<'' | 'life' | 'meetings'>('')
  const [formFor, setFormFor] = useState<Person | 'new' | null>(null)
  const [cardOpen, setCardOpen] = useState(false)
  const [mergeOpen, setMergeOpen] = useState(false)
  const [confirmDelete, setConfirmDelete] = useState(false)

  const reload = useCallback(() => setReloads(n => n + 1), [])
  useEffect(() => {
    let live = true
    listPeople()
      .then(l => { if (live) { setList(l); setLoadError('') } })
      .catch(e => { if (live) setLoadError(errorMessage(e, 'Could not load your people.')) })
    return () => { live = false }
  }, [reloads])

  const select = useCallback((id: number | null) => {
    setParams(prev => {
      const next = new URLSearchParams(prev)
      if (id) next.set('id', String(id)); else next.delete('id')
      return next
    })
  }, [setParams])

  const visible = useMemo(() => {
    if (!list) return []
    let items = list.items.filter(p => matches(p, term))
    if (filter === 'reconnect') items = items.filter(p => p.reconnectDue)
    if (filter === 'birthdays') items = items.filter(p => p.daysToBirthday !== null && p.daysToBirthday <= 14).sort((a, b) => (a.daysToBirthday ?? 0) - (b.daysToBirthday ?? 0))
    if (tag) items = items.filter(p => p.tags.includes(tag))
    return items
  }, [list, term, filter, tag])

  const runImport = async (which: 'life' | 'meetings') => {
    setImporting(which); setError(''); setNotice('')
    try {
      const r = which === 'life' ? await importLifeManager() : await importMeetings()
      setNotice(importSummary(r, which === 'life' ? 'Life Manager' : 'Meeting Manager'))
      reload()
    } catch (e) { setError(errorMessage(e, 'The import failed.')) }
    finally { setImporting('') }
  }

  const save = async (input: PersonInput) => {
    const saved = formFor === 'new' || formFor === null ? await createPerson(input) : await updatePerson(formFor.id, input)
    setFormFor(null)
    setNotice(`Saved ${saved.name}.`)
    reload()
    select(saved.id)
  }

  const selected = list?.items.find(p => p.id === selectedId) ?? null

  return (
    <div className="pp-page">
      <header className="pp-hero">
        <div>
          <h1><PhosphorIcon className="bi bi-people" aria-hidden="true" /> People</h1>
          <p>Everyone you know from cards, Life Manager and your meetings in one place, with a nudge when it's been a while.</p>
        </div>
        <div className="pp-hero-actions">
          <button type="button" className="mod-btn" onClick={() => void runImport('life')} disabled={!!importing}>
            {importing === 'life' ? <span className="mod-spin" aria-hidden="true" /> : <PhosphorIcon className="bi bi-activity" aria-hidden="true" />}
            From Life Manager
          </button>
          <button type="button" className="mod-btn" onClick={() => void runImport('meetings')} disabled={!!importing}>
            {importing === 'meetings' ? <span className="mod-spin" aria-hidden="true" /> : <PhosphorIcon className="bi bi-calendar-event" aria-hidden="true" />}
            From meetings
          </button>
          <button type="button" className="mod-btn" onClick={() => setCardOpen(true)}>
            <PhosphorIcon className="bi bi-person-vcard" aria-hidden="true" /> From a card
          </button>
          <button type="button" className="mod-btn mod-btn-primary" onClick={() => setFormFor('new')}>
            <PhosphorIcon className="bi bi-person-plus" aria-hidden="true" /> Add person
          </button>
        </div>
      </header>

      <div aria-live="polite">
        {notice && <div className="mod-alert mod-alert-ok pp-gap"><PhosphorIcon className="bi bi-check-circle" aria-hidden="true" /> {notice}</div>}
      </div>
      {error && <div className="mod-alert mod-alert-error pp-gap" role="alert"><PhosphorIcon className="bi bi-exclamation-triangle" aria-hidden="true" /> {error}</div>}

      {loadError ? (
        <div className="mod-alert mod-alert-error" role="alert">
          {loadError} <button type="button" className="mod-btn" onClick={reload}>Try again</button>
        </div>
      ) : !list ? (
        <div className="pp-empty" aria-busy="true"><span className="mod-spin" aria-hidden="true" /> Loading people…</div>
      ) : list.counts.total === 0 ? (
        <div className="pp-empty">
          <PhosphorIcon className="bi bi-people" aria-hidden="true" />
          <p>No one here yet. Add someone, paste a vCard or scan a business card, or bring in the people from Life Manager and your meetings.</p>
        </div>
      ) : (
        <div className={`pp-layout${selected ? ' has-selection' : ''}`}>
          <section className="pp-list-pane" aria-label="People list">
            <div className="pp-toolbar">
              <label className="mod-field pp-search"><span className="mod-visually-hidden">Search people</span>
                <input type="search" value={term} onChange={e => setTerm(e.target.value)} placeholder="Search name, email, company, tag" />
              </label>
              <div className="pp-chips" role="group" aria-label="Filter">
                {([['all', `All ${list.counts.total}`], ['reconnect', `Due to reconnect ${list.counts.reconnect}`], ['birthdays', `Birthdays soon ${list.counts.birthdays}`]] as const).map(([key, label]) => (
                  <button key={key} type="button" className={`pp-chip${filter === key ? ' active' : ''}`} aria-pressed={filter === key} onClick={() => setFilter(key)}>{label}</button>
                ))}
              </div>
              {list.tags.length > 0 && (
                <label className="mod-field pp-tag"><span className="mod-visually-hidden">Tag</span>
                  <select value={tag} onChange={e => setTag(e.target.value)}>
                    <option value="">All tags</option>
                    {list.tags.map(t => <option key={t} value={t}>{t}</option>)}
                  </select>
                </label>
              )}
            </div>
            {visible.length === 0 ? (
              <p className="pp-muted pp-none">No one matches. Try another search or filter.</p>
            ) : (
              <ul className="pp-list">
                {visible.map(p => {
                  const nudge = nudgeLabel(p)
                  return (
                    <li key={p.id}>
                      <button type="button" className={`pp-row${p.id === selectedId ? ' active' : ''}`} onClick={() => select(p.id)} aria-current={p.id === selectedId ? 'true' : undefined}>
                        <span className="pp-avatar" aria-hidden="true">{initials(p.name)}</span>
                        <span className="pp-row-main">
                          <strong>{p.name}</strong>
                          <small>{[p.role, p.company].filter(Boolean).join(' · ') || p.emails[0] || ' '}</small>
                        </span>
                        {nudge && <span className={`pp-badge${p.daysToBirthday !== null && p.daysToBirthday <= 14 ? ' bday' : ''}`}>{nudge}</span>}
                      </button>
                    </li>
                  )
                })}
              </ul>
            )}
          </section>

          <section className="pp-detail-pane" aria-label="Person details">
            {selected
              ? <PersonPanel
                  key={selected.id}
                  person={selected}
                  onBack={() => select(null)}
                  onEdit={() => setFormFor(selected)}
                  onMerge={() => setMergeOpen(true)}
                  onDelete={() => setConfirmDelete(true)}
                  onChanged={reload}
                />
              : selectedId
                ? <div className="pp-empty pp-pick"><PhosphorIcon className="bi bi-person" aria-hidden="true" /><p>That person isn't here any more.</p></div>
                : <div className="pp-empty pp-pick"><PhosphorIcon className="bi bi-person" aria-hidden="true" /><p>Pick someone to see their timeline.</p></div>}
          </section>
        </div>
      )}

      <PersonForm open={formFor !== null} person={formFor === 'new' ? null : formFor} onClose={() => setFormFor(null)} onSave={save} />
      <AddFromCardSheet
        open={cardOpen}
        scanAvailable={list?.scanAvailable ?? false}
        onClose={() => setCardOpen(false)}
        onDone={async (line, person) => {
          setCardOpen(false)
          setNotice(line)
          reload()
          if (person) select(person.id)
        }}
      />
      <MergeSheet
        open={mergeOpen}
        keep={selected}
        people={list?.items ?? []}
        onClose={() => setMergeOpen(false)}
        onMerge={async ids => {
          if (!selected) return
          const merged = await mergePeople(selected.id, ids)
          setMergeOpen(false)
          setNotice(`Merged ${ids.length} into ${merged.name}.`)
          reload()
        }}
      />
      <ConfirmDialog
        open={confirmDelete && !!selected}
        title="Remove this person?"
        message={`${selected?.name ?? 'They'} and their logged conversations will be removed. Meetings stay in Meeting Manager.`}
        confirmLabel="Remove"
        onCancel={() => setConfirmDelete(false)}
        onConfirm={async () => {
          if (!selected) return
          try {
            await deletePerson(selected.id)
            setNotice(`Removed ${selected.name}.`)
            select(null)
            reload()
          } catch (e) { setError(errorMessage(e, 'Could not remove.')) }
          finally { setConfirmDelete(false) }
        }}
      />
    </div>
  )
}

interface PanelProps {
  person: Person
  onBack: () => void
  onEdit: () => void
  onMerge: () => void
  onDelete: () => void
  onChanged: () => void
}

function PersonPanel({ person, onBack, onEdit, onMerge, onDelete, onChanged }: PanelProps) {
  const [detail, setDetail] = useState<PersonDetail | null>(null)
  const [error, setError] = useState('')
  const [reloads, setReloads] = useState(0)
  const today = localToday()
  const [kind, setKind] = useState<InteractionKind>('call')
  const [date, setDate] = useState(today)
  const [note, setNote] = useState('')
  const [saving, setSaving] = useState(false)
  const [logError, setLogError] = useState('')

  useEffect(() => {
    let live = true
    getPerson(person.id)
      .then(d => { if (live) { setDetail(d); setError('') } })
      .catch(e => { if (live) setError(errorMessage(e, 'Could not load this person.')) })
    return () => { live = false }
  }, [person.id, person.updatedAt, reloads])

  const log = async (e: FormEvent) => {
    e.preventDefault()
    setSaving(true); setLogError('')
    try {
      await logInteraction(person.id, { date, kind, note })
      setNote('')
      setReloads(n => n + 1)
      onChanged()
    } catch (err) { setLogError(errorMessage(err, 'Could not log that.')) }
    finally { setSaving(false) }
  }

  const removeEntry = async (id: number) => {
    try { await deleteInteraction(person.id, id); setReloads(n => n + 1) }
    catch (e) { setError(errorMessage(e, 'Could not remove that entry.')) }
  }

  const p = detail?.person ?? person
  const soonBirthday = p.daysToBirthday !== null && p.daysToBirthday <= 14
  return (
    <article className="pp-panel">
      <button type="button" className="mod-btn pp-back" onClick={onBack}><PhosphorIcon className="bi bi-arrow-left" aria-hidden="true" /> All people</button>
      <div className="pp-panel-head">
        <span className="pp-avatar lg" aria-hidden="true">{initials(p.name)}</span>
        <div className="pp-panel-title">
          <h2>{p.name}</h2>
          {(p.role || p.company) && <p>{[p.role, p.company].filter(Boolean).join(' · ')}</p>}
        </div>
        <div className="pp-panel-actions">
          <button type="button" className="mod-icon-btn" onClick={onEdit} aria-label={`Edit ${p.name}`} title="Edit"><PhosphorIcon className="bi bi-pencil" aria-hidden="true" /></button>
          <button type="button" className="mod-icon-btn" onClick={onMerge} aria-label={`Merge duplicates into ${p.name}`} title="Merge duplicates"><PhosphorIcon className="bi bi-intersect" aria-hidden="true" /></button>
          <button type="button" className="mod-icon-btn" onClick={onDelete} aria-label={`Remove ${p.name}`} title="Remove"><PhosphorIcon className="bi bi-trash" aria-hidden="true" /></button>
        </div>
      </div>

      {(p.reconnectDue || soonBirthday) && (
        <div className="mod-alert mod-alert-info">
          <PhosphorIcon className={`bi ${soonBirthday ? 'bi-gift' : 'bi-chat'}`} aria-hidden="true" />
          {nudgeLabel(p)}{p.reconnectDue && p.lastContactedAt ? ` — last in touch ${relativeDay(daysBetween(today, p.lastContactedAt))}` : ''}
        </div>
      )}

      <dl className="pp-facts">
        {p.emails.length > 0 && <><dt>Email</dt><dd>{p.emails.map(e => <a key={e} href={`mailto:${e}`}>{e}</a>)}</dd></>}
        {p.phones.length > 0 && <><dt>Phone</dt><dd>{p.phones.map(x => <a key={x} href={`tel:${x.replace(/[^\d+]/g, '')}`}>{x}</a>)}</dd></>}
        {p.birthday && <><dt>Birthday</dt><dd>{formatBirthday(p.birthday)}{p.daysToBirthday !== null ? ` · ${relativeDay(p.daysToBirthday)}` : ''}</dd></>}
        <dt>Last in touch</dt><dd>{p.lastContactedAt ? `${p.lastContactedAt} (${relativeDay(daysBetween(today, p.lastContactedAt))})` : 'Not logged yet'}</dd>
        {p.contactEveryDays && <><dt>Catch up</dt><dd>every {p.contactEveryDays} days{p.reconnectDueDate ? ` · next ${p.reconnectDueDate}` : ''}</dd></>}
        {p.tags.length > 0 && <><dt>Tags</dt><dd className="pp-tags">{p.tags.map(t => <span key={t} className="pp-tagpill">{t}</span>)}</dd></>}
        <dt>From</dt><dd>{SOURCES[p.source] ?? p.source}</dd>
      </dl>
      {p.notes && <p className="pp-notes">{p.notes}</p>}

      <form className="pp-log" onSubmit={log} aria-labelledby={`pp-log-${p.id}`}>
        <h3 id={`pp-log-${p.id}`}>Log a conversation</h3>
        {logError && <div className="mod-alert mod-alert-error" role="alert">{logError}</div>}
        <div className="pp-form-row">
          <label className="mod-field"><span>How</span>
            <select value={kind} onChange={e => setKind(e.target.value as InteractionKind)}>
              {KINDS.map(k => <option key={k.value} value={k.value}>{k.label}</option>)}
            </select>
          </label>
          <label className="mod-field"><span>When</span>
            <input type="date" value={date} max={today} onChange={e => setDate(e.target.value)} required />
          </label>
        </div>
        <label className="mod-field"><span>Note (optional)</span>
          <input value={note} onChange={e => setNote(e.target.value)} maxLength={2000} placeholder="What you talked about" />
        </label>
        <button type="submit" className="mod-btn mod-btn-primary" disabled={saving}>{saving ? 'Saving…' : 'Log it'}</button>
      </form>

      <h3 className="pp-timeline-title">Timeline</h3>
      {error && <div className="mod-alert mod-alert-error" role="alert">{error}</div>}
      {!detail ? <p className="pp-muted"><span className="mod-spin" aria-hidden="true" /> Loading…</p>
        : detail.timeline.length === 0 ? <p className="pp-muted">Nothing yet. Log a conversation; meetings you shared in Meeting Manager show up here too.</p>
        : (
          <ol className="pp-timeline">
            {detail.timeline.map(t => (
              <li key={`${t.type}-${t.id}-${t.date}`}>
                <span className="pp-tl-icon" aria-hidden="true">
                  <PhosphorIcon className={`bi ${t.type === 'meeting' ? 'bi-calendar-event' : t.kind === 'call' ? 'bi-phone' : t.kind === 'email' ? 'bi-envelope' : 'bi-chat'}`} />
                </span>
                <div className="pp-tl-main">
                  <strong>{t.url ? <a href={t.url} target="_blank" rel="noopener noreferrer">{t.title} <PhosphorIcon className="bi bi-box-arrow-up-right" aria-label="opens Meeting Manager" /></a> : t.title}</strong>
                  <small>{t.date}{t.type === 'meeting' ? (t.kind === 'calendar' ? ' · calendar' : ' · meeting notes') : ''}</small>
                  {t.note && <p>{t.note}</p>}
                </div>
                {t.type === 'interaction' && t.id !== null && (
                  <button type="button" className="mod-icon-btn" onClick={() => void removeEntry(t.id as number)} aria-label={`Remove ${t.title} on ${t.date}`}>
                    <PhosphorIcon className="bi bi-trash" aria-hidden="true" />
                  </button>
                )}
              </li>
            ))}
          </ol>
        )}
    </article>
  )
}
