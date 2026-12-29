import { useEffect, useMemo, useRef, useState, type KeyboardEvent } from 'react'
import PhosphorIcon from './PhosphorIcon'
import './DateRangePicker.css'

// A trip's dates: two fields that open one calendar, two months side by side,
// with the days between highlighted. Dates are 'YYYY-MM-DD', in local time.

type Side = 'start' | 'end'

const pad = (n: number) => n.toString().padStart(2, '0')
const iso = (d: Date) => `${d.getFullYear()}-${pad(d.getMonth() + 1)}-${pad(d.getDate())}`
const parse = (s: string) => { const [y, m, d] = s.split('-').map(Number); return new Date(y, (m || 1) - 1, d || 1) }
const addDays = (s: string, n: number) => { const d = parse(s); d.setDate(d.getDate() + n); return iso(d) }
const daysBetween = (a: string, b: string) => Math.round((parse(b).getTime() - parse(a).getTime()) / 86400000)
const monthStart = (s: string) => { const d = parse(s); return new Date(d.getFullYear(), d.getMonth(), 1) }
const addMonths = (d: Date, n: number) => new Date(d.getFullYear(), d.getMonth() + n, 1)

const WEEKDAYS = ['Mo', 'Tu', 'We', 'Th', 'Fr', 'Sa', 'Su']
const fieldDate = (s: string) => s ? parse(s).toLocaleDateString(undefined, { weekday: 'short', day: 'numeric', month: 'short' }) : 'Pick a date'
const longDate = (s: string) => parse(s).toLocaleDateString(undefined, { weekday: 'long', day: 'numeric', month: 'long', year: 'numeric' })

function monthDays(first: Date) {
  // Monday-first grid: blanks before the 1st, then every day of the month.
  const lead = (first.getDay() + 6) % 7
  const count = new Date(first.getFullYear(), first.getMonth() + 1, 0).getDate()
  return [...Array(lead).fill(null), ...Array.from({ length: count }, (_, i) => iso(new Date(first.getFullYear(), first.getMonth(), i + 1)))] as (string | null)[]
}

interface Props {
  start: string
  end: string
  onChange: (start: string, end: string) => void
  className?: string
}

export default function DateRangePicker({ start, end, onChange, className = '' }: Props) {
  const today = useMemo(() => iso(new Date()), [])
  const [open, setOpen] = useState(false)
  const [side, setSide] = useState<Side>('start')
  const [view, setView] = useState(() => monthStart(start || today))
  const [hover, setHover] = useState<string | null>(null)
  const [focus, setFocus] = useState(start || today)
  const root = useRef<HTMLDivElement>(null)
  const grid = useRef<HTMLDivElement>(null)

  const nights = start && end ? Math.max(0, daysBetween(start, end)) : 0
  const minView = monthStart(today)

  const show = (s: Side) => {
    const at = (s === 'end' ? end : start) || start || today
    setSide(s); setFocus(at); setView(v => (open && inView(at, v)) ? v : monthStart(at)); setOpen(true)
  }
  const inView = (d: string, v: Date) => { const m = monthStart(d); return m >= v && m <= addMonths(v, 1) }

  useEffect(() => {
    if (!open) return
    const away = (e: PointerEvent) => { if (!root.current?.contains(e.target as Node)) setOpen(false) }
    document.addEventListener('pointerdown', away)
    return () => document.removeEventListener('pointerdown', away)
  }, [open])

  // Keep the keyboard focus on the day it points at.
  useEffect(() => {
    if (!open) return
    grid.current?.querySelector<HTMLButtonElement>(`[data-day="${focus}"]`)?.focus({ preventScroll: true })
  }, [open, focus, view])

  const pick = (d: string) => {
    if (d < today) return
    if (side === 'start') {
      // Keep the trip's length when the start moves past the end.
      const length = start && end ? Math.max(1, daysBetween(start, end)) : 4
      onChange(d, end && end > d ? end : addDays(d, length))
      setSide('end'); setFocus(end && end > d ? end : addDays(d, length))
    } else if (d <= start) {
      onChange(d, end && end > d ? end : addDays(d, 1))
    } else {
      onChange(start, d); setOpen(false)
    }
  }

  const preset = (days: number, weekend = false) => {
    let from = start && start >= today ? start : addDays(today, 1)
    if (weekend) { const wd = parse(from).getDay(); from = addDays(from, (5 - wd + 7) % 7) }
    const to = addDays(from, days)
    onChange(from, to); setView(monthStart(from)); setFocus(to); setOpen(false)
  }

  const move = (d: string) => {
    if (d < today) d = today
    setFocus(d)
    if (!inView(d, view)) setView(d < iso(view) ? monthStart(d) : addMonths(monthStart(d), -1))
  }

  const onKey = (e: KeyboardEvent) => {
    const step: Record<string, number> = { ArrowLeft: -1, ArrowRight: 1, ArrowUp: -7, ArrowDown: 7, PageUp: -30, PageDown: 30 }
    if (e.key in step) { e.preventDefault(); move(addDays(focus, step[e.key])) }
    else if (e.key === 'Enter' || e.key === ' ') { e.preventDefault(); pick(focus) }
    else if (e.key === 'Escape') { e.preventDefault(); setOpen(false); root.current?.querySelector<HTMLButtonElement>(`.drp-field.${side}`)?.focus() }
  }

  // While choosing the end, the hovered day previews the range.
  const rangeEnd = side === 'end' && hover && start && hover > start ? hover : end

  const month = (first: Date) => (
    <div className="drp-month" key={iso(first)}>
      <div className="drp-month-name">{first.toLocaleDateString(undefined, { month: 'long', year: 'numeric' })}</div>
      <div className="drp-weekdays">{WEEKDAYS.map(w => <span key={w}>{w}</span>)}</div>
      <div className="drp-days">
        {monthDays(first).map((d, i) => {
          if (!d) return <span key={`b${i}`} />
          const past = d < today
          const isStart = d === start, isEnd = d === rangeEnd
          const inside = start && rangeEnd && d > start && d < rangeEnd
          const cls = ['drp-day',
            past && 'past', d === today && 'today', inside && 'in',
            isStart && 'start', isEnd && 'end', isStart && rangeEnd && start !== rangeEnd && 'has-end',
            isEnd && start && start !== rangeEnd && 'has-start', side === 'end' && hover === d && d > start && 'preview',
          ].filter(Boolean).join(' ')
          return (
            <button key={d} type="button" className={cls} data-day={d} disabled={past}
              tabIndex={d === focus ? 0 : -1} aria-pressed={isStart || isEnd}
              aria-label={`${longDate(d)}${isStart ? ', trip starts' : isEnd ? ', trip ends' : ''}`}
              onClick={() => pick(d)} onMouseEnter={() => setHover(d)} onFocus={() => setFocus(d)}>
              <span>{parse(d).getDate()}</span>
            </button>
          )
        })}
      </div>
    </div>
  )

  return (
    <div className={`drp ${open ? 'open' : ''} ${className}`} ref={root}>
      <div className="drp-fields">
        <button type="button" className={`drp-field start ${open && side === 'start' ? 'on' : ''}`} onClick={() => show('start')} aria-expanded={open} aria-haspopup="dialog">
          <small>From</small>
          <strong>{fieldDate(start)}</strong>
        </button>
        <span className="drp-nights" aria-hidden="true">
          <PhosphorIcon className="bi bi-moon" />{nights}
        </span>
        <button type="button" className={`drp-field end ${open && side === 'end' ? 'on' : ''}`} onClick={() => show('end')} aria-expanded={open} aria-haspopup="dialog">
          <small>To</small>
          <strong>{fieldDate(end)}</strong>
        </button>
      </div>

      {open && (
        <div className="drp-pop" role="dialog" aria-label={side === 'start' ? 'Choose the day you leave' : 'Choose the day you come back'}>
          <div className="drp-top">
            <span className="drp-prompt">{side === 'start' ? 'When do you leave?' : 'When do you come back?'}</span>
            <div className="drp-presets">
              <button type="button" onClick={() => preset(2, true)}>A weekend</button>
              <button type="button" onClick={() => preset(7)}>A week</button>
              <button type="button" onClick={() => preset(14)}>Two weeks</button>
            </div>
          </div>
          <div className="drp-body">
            <button type="button" className="drp-nav prev" aria-label="Previous month" disabled={view <= minView} onClick={() => setView(v => addMonths(v, -1))}>
              <PhosphorIcon className="bi bi-chevron-left" />
            </button>
            <div className="drp-months" ref={grid} onKeyDown={onKey} onMouseLeave={() => setHover(null)}>
              {month(view)}
              {month(addMonths(view, 1))}
            </div>
            <button type="button" className="drp-nav next" aria-label="Next month" onClick={() => setView(v => addMonths(v, 1))}>
              <PhosphorIcon className="bi bi-chevron-right" />
            </button>
          </div>
          <div className="drp-foot">
            <span>{start && end ? <><b>{nights} {nights === 1 ? 'night' : 'nights'}</b> · {fieldDate(start)} → {fieldDate(end)}</> : 'Pick your dates'}</span>
            <button type="button" className="drp-done" onClick={() => setOpen(false)}>Done</button>
          </div>
        </div>
      )}
    </div>
  )
}
