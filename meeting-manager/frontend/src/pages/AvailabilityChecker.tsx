import PhosphorIcon from '../components/PhosphorIcon'
import { useState, useLayoutEffect } from 'react'
import { useLayoutControls } from '../components/layoutContext'
import api from '../services/api'
import '../App.css'
import { responseField } from '../utils/errors'
import './AvailabilityChecker.css'

interface Slot {
  start: string; end: string; decision: string; score: number; reason: string
}

interface SlotCheck {
  decision: string; score: number; reason: string
  alternatives?: Slot[]
  suggestedReply?: string
}

const DECISION_COLOR: Record<string, string> = {
  Available: '#22c55e',
  TentativelyAvailable: '#f59e0b',
  NotRecommended: '#f97316',
  Unavailable: '#ef4444',
}

const DECISION_ICON: Record<string, string> = {
  Available: 'bi-check-circle-fill',
  TentativelyAvailable: 'bi-exclamation-circle-fill',
  NotRecommended: 'bi-x-octagon',
  Unavailable: 'bi-x-circle-fill',
}

const DECISION_LABEL: Record<string, string> = {
  Available: 'Available',
  TentativelyAvailable: 'Tentatively Available',
  NotRecommended: 'Not Recommended',
  Unavailable: 'Unavailable',
}

export default function AvailabilityChecker() {
  const { setBreadcrumbs } = useLayoutControls()
  useLayoutEffect(() => {
    setBreadcrumbs([{ label: 'Calendar', path: '/calendar' }, { label: 'Availability Checker' }])
    return () => setBreadcrumbs([])
  }, [setBreadcrumbs])

  const [mode, setMode] = useState<'check' | 'suggest'>('suggest')
  const [loading, setLoading] = useState(false)
  const [error, setError] = useState('')
  const [suggestedSlots, setSuggestedSlots] = useState<Slot[] | null>(null)
  const [checkResult, setCheckResult] = useState<SlotCheck | null>(null)
  const [copied, setCopied] = useState(false)

  // Check specific slot
  const [checkStart, setCheckStart] = useState('')
  const [checkEnd, setCheckEnd] = useState('')
  const [meetingType, setMeetingType] = useState('')
  const [requiresPrep, setRequiresPrep] = useState(false)
  const [bufferMins, setBufferMins] = useState(15)

  // Suggest slots
  const [duration, setDuration] = useState(30)
  const [dateFrom, setDateFrom] = useState(() => new Date().toISOString().slice(0, 10))
  const [dateTo, setDateTo] = useState(() => {
    const d = new Date(); d.setDate(d.getDate() + 5); return d.toISOString().slice(0, 10)
  })

  const checkSlot = async () => {
    if (!checkStart || !checkEnd) { setError('Select a start and end time'); return }
    setLoading(true)
    setError('')
    setCheckResult(null)
    try {
      const tz = Intl.DateTimeFormat().resolvedOptions().timeZone
      const res = await api.post<SlotCheck>('/availability/check', {
        start: new Date(checkStart).toISOString(),
        end: new Date(checkEnd).toISOString(),
        timezone: tz, meetingType, requiresPrep, minimumBufferMinutes: bufferMins,
      })
      setCheckResult(res.data)
    } catch (e) { setError(responseField(e, 'message') ?? 'Check failed') }
    finally { setLoading(false) }
  }

  const suggestSlots = async () => {
    setLoading(true)
    setError('')
    setSuggestedSlots(null)
    try {
      const tz = Intl.DateTimeFormat().resolvedOptions().timeZone
      const res = await api.post('/availability/suggest-slots', {
        durationMinutes: duration, dateFrom, dateTo,
        timezone: tz, meetingType, requiresPrep, minimumBufferMinutes: bufferMins, maxResults: 5,
      })
      setSuggestedSlots(res.data.recommendedSlots)
    } catch (e) { setError(responseField(e, 'message') ?? 'Suggestion failed') }
    finally { setLoading(false) }
  }

  const copyReply = (text: string) => {
    navigator.clipboard.writeText(text)
    setCopied(true)
    setTimeout(() => setCopied(false), 2000)
  }


  return (
    <div className="avail-block">

      {/* Header */}
      <div className="avail-block-2">
        <h1 className="avail-heading">
          <PhosphorIcon className="bi bi-clock avail-icon" />Availability Checker
        </h1>
        <p className="avail-text">
          Smart slot checking that considers your meetings, buffer time, and working patterns.
        </p>
      </div>

      {/* Mode switch */}
      <div className="avail-row">
        {(['suggest', 'check'] as const).map(m => (
          <button key={m} onClick={() => setMode(m)} style={{
            padding: '7px 18px', fontSize: 13, fontWeight: 600, borderRadius: 7, border: 'none', cursor: 'pointer',
            background: mode === m ? 'var(--bg-primary)' : 'transparent',
            color: mode === m ? 'var(--text-primary)' : 'var(--text-muted)',
            boxShadow: mode === m ? '0 1px 4px rgba(0,0,0,0.1)' : 'none',
          }}>
            {m === 'suggest' ? 'Find Best Slots' : 'Check Specific Slot'}
          </button>
        ))}
      </div>

      <div className="card avail-card">

        {/* Shared options */}
        <div className="avail-grid">
          <div>
            <label className="avail-label">MEETING TYPE</label>
            <input className="form-input avail-field" placeholder="e.g. Architecture Review, 1:1, Sprint Planning" value={meetingType} onChange={e => setMeetingType(e.target.value)} />
          </div>
          <div>
            <label className="avail-label">BUFFER TIME (minutes)</label>
            <select className="form-select avail-field" value={bufferMins} onChange={e => setBufferMins(+e.target.value)}>
              {[0, 5, 10, 15, 20, 30].map(v => <option key={v} value={v}>{v} min</option>)}
            </select>
          </div>
        </div>

        <label className="avail-label-2">
          <input type="checkbox" checked={requiresPrep} onChange={e => setRequiresPrep(e.target.checked)} className="avail-field-2" />
          <span className="avail-note">This meeting requires preparation time</span>
        </label>

        {mode === 'check' && (
          <div className="avail-grid">
            <div>
              <label className="avail-label">START</label>
              <input type="datetime-local" className="form-input avail-field" value={checkStart} onChange={e => setCheckStart(e.target.value)} />
            </div>
            <div>
              <label className="avail-label">END</label>
              <input type="datetime-local" className="form-input avail-field" value={checkEnd} onChange={e => setCheckEnd(e.target.value)} />
            </div>
          </div>
        )}

        {mode === 'suggest' && (
          <div className="avail-grid-2">
            <div>
              <label className="avail-label">DURATION</label>
              <select className="form-select avail-field" value={duration} onChange={e => setDuration(+e.target.value)}>
                {[15, 30, 45, 60, 90, 120].map(v => <option key={v} value={v}>{v} min</option>)}
              </select>
            </div>
            <div>
              <label className="avail-label">FROM</label>
              <input type="date" className="form-input avail-field" value={dateFrom} onChange={e => setDateFrom(e.target.value)} />
            </div>
            <div>
              <label className="avail-label">TO</label>
              <input type="date" className="form-input avail-field" value={dateTo} onChange={e => setDateTo(e.target.value)} />
            </div>
          </div>
        )}

        {error && (
          <div className="avail-note-2">
            <PhosphorIcon className="bi bi-exclamation-circle avail-icon-2" />{error}
          </div>
        )}

        <button className="btn btn-primary avail-button" onClick={mode === 'check' ? checkSlot : suggestSlots} disabled={loading}>
          {loading
            ? <><div className="spinner" />Analysing your calendar…</>
            : mode === 'check' ? <><PhosphorIcon className="bi bi-search" />Check This Slot</> : <><PhosphorIcon className="bi bi-stars" />Find Best Slots</>
          }
        </button>
      </div>

      {/* Check result */}
      {checkResult && (
        <div className="avail-stack">
          <div className="card" style={{ padding: '18px 20px', borderLeft: `4px solid ${DECISION_COLOR[checkResult.decision] ?? '#888'}` }}>
            <div className="avail-row-2">
              <PhosphorIcon className={`bi ${DECISION_ICON[checkResult.decision] ?? 'bi-info-circle'}`} style={{ color: DECISION_COLOR[checkResult.decision], fontSize: 18 }} />
              <span style={{ fontSize: 16, fontWeight: 700, color: DECISION_COLOR[checkResult.decision] }}>{DECISION_LABEL[checkResult.decision]}</span>
              <span className="avail-note-3">Score: {checkResult.score}/100</span>
            </div>
            <div className="avail-note-4">{checkResult.reason}</div>
          </div>

          {(checkResult.alternatives?.length ?? 0) > 0 && (
            <div>
              <div className="avail-note-5">BETTER ALTERNATIVES</div>
              <div className="avail-stack-2">
                {checkResult.alternatives?.map((a: Slot, i: number) => (
                  <SlotCard key={i} slot={a} rank={i + 1} />
                ))}
              </div>
            </div>
          )}

          {checkResult.suggestedReply && (
            <div className="card avail-card-2">
              <div className="avail-row-3">
                <div className="avail-note-6">SUGGESTED REPLY</div>
                <button className="btn btn-secondary avail-button-2" onClick={() => copyReply(checkResult.suggestedReply ?? '')}>
                  {copied ? <><PhosphorIcon className="bi bi-check" />Copied!</> : <><PhosphorIcon className="bi bi-clipboard" />Copy</>}
                </button>
              </div>
              <p className="avail-text-2">"{checkResult.suggestedReply}"</p>
            </div>
          )}
        </div>
      )}

      {/* Suggested slots */}
      {suggestedSlots && (
        <div>
          <div className="avail-note-7">
            {suggestedSlots.length > 0
              ? `${suggestedSlots.length} best slot${suggestedSlots.length !== 1 ? 's' : ''} found`
              : 'No suitable slots found in this range'
            }
          </div>
          <div className="avail-stack-3">
            {suggestedSlots.map((slot, i) => <SlotCard key={i} slot={slot} rank={i + 1} showCopy onCopy={copyReply} copied={copied && i === 0} />)}
          </div>
        </div>
      )}
    </div>
  )
}

function SlotCard({ slot, rank, showCopy, onCopy, copied }: { slot: Slot; rank: number; showCopy?: boolean; onCopy?: (t: string) => void; copied?: boolean }) {
  const color = DECISION_COLOR[slot.decision] ?? '#888'
  const icon = DECISION_ICON[slot.decision] ?? 'bi-circle'
  const d = new Date(slot.start)
  const end = new Date(slot.end)

  return (
    <div className="card avail-card-3">
      <div style={{ width: 28, height: 28, borderRadius: 8, background: `${color}15`, border: `1px solid ${color}40`, display: 'flex', alignItems: 'center', justifyContent: 'center', flexShrink: 0, color, fontWeight: 700, fontSize: 13 }}>
        {rank}
      </div>
      <div className="avail-block-3">
        <div className="avail-note-8">
          {d.toLocaleDateString('en-US', { weekday: 'short', month: 'short', day: 'numeric' })}
          {' '}
          {d.toLocaleTimeString('en-US', { hour: 'numeric', minute: '2-digit' })}
          {' — '}
          {end.toLocaleTimeString('en-US', { hour: 'numeric', minute: '2-digit' })}
        </div>
        <div className="avail-row-4">
          <PhosphorIcon className={`bi ${icon}`} style={{ color, fontSize: 12 }} />
          <span style={{ fontSize: 11, fontWeight: 600, color }}>{DECISION_LABEL[slot.decision]}</span>
          <span className="avail-note-9">· Score: {slot.score}</span>
        </div>
        <div className="avail-note-10">{slot.reason}</div>
      </div>
      {showCopy && onCopy && (
        <button className="btn btn-secondary avail-button-3" onClick={() => onCopy(`${d.toLocaleDateString('en-US', { weekday: 'long', month: 'long', day: 'numeric' })} at ${d.toLocaleTimeString('en-US', { hour: 'numeric', minute: '2-digit' })} works well — ${slot.reason}`)}>
          {copied ? <><PhosphorIcon className="bi bi-check" />Copied</> : <><PhosphorIcon className="bi bi-clipboard" />Copy reply</>}
        </button>
      )}
    </div>
  )
}
