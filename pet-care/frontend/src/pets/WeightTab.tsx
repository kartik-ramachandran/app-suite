import { useState, type FormEvent } from 'react'
import PhosphorIcon from '../components/PhosphorIcon'
import api from '../services/api'
import { apiError, numOrNull, todayIso } from '../home/homeUtils'
import type { PetDetail, Weight } from './types'

interface TabProps { detail: PetDetail; onChanged: () => Promise<void>; onError: (m: string) => void }

const toKg = (w: Weight) => (w.unit === 'lb' ? (w.weight ?? 0) * 0.453592 : (w.weight ?? 0))

/** A small line chart of weight over time, in the unit of the latest entry. */
function TrendChart({ weights }: { weights: Weight[] }) {
  const points = weights.filter(w => w.weighedOn && w.weight != null)
  if (points.length < 2) return <p className="hx-muted">Add two or more weights to see a trend.</p>
  const unit = points[points.length - 1].unit ?? 'kg'
  const value = (w: Weight) => (unit === 'lb' ? toKg(w) / 0.453592 : toKg(w))
  const t = points.map(w => Date.parse(w.weighedOn!))
  const v = points.map(value)
  const [t0, t1] = [Math.min(...t), Math.max(...t)]
  const [lo, hi] = [Math.min(...v), Math.max(...v)]
  const pad = (hi - lo) * 0.15 || 1
  const W = 600, H = 180, L = 44, R = 12, T = 12, B = 26
  const x = (ms: number) => L + (t1 === t0 ? 0.5 : (ms - t0) / (t1 - t0)) * (W - L - R)
  const y = (val: number) => T + (1 - (val - (lo - pad)) / (hi - lo + 2 * pad)) * (H - T - B)
  const path = points.map((_, i) => `${i ? 'L' : 'M'}${x(t[i]).toFixed(1)},${y(v[i]).toFixed(1)}`).join(' ')
  const first = v[0], last = v[v.length - 1]
  const change = last - first

  return (
    <figure style={{ margin: 0 }}>
      <svg viewBox={`0 0 ${W} ${H}`} width="100%" role="img" aria-label={`Weight from ${first.toFixed(1)} to ${last.toFixed(1)} ${unit}`} style={{ maxHeight: 220 }}>
        <line x1={L} x2={W - R} y1={H - B} y2={H - B} stroke="var(--color-border)" />
        {[lo, hi].map((val, i) => (
          <g key={i}>
            <line x1={L} x2={W - R} y1={y(val)} y2={y(val)} stroke="var(--color-border)" strokeDasharray="3 4" />
            <text x={L - 6} y={y(val) + 4} textAnchor="end" fontSize="11" fill="var(--color-text-muted)">{val.toFixed(1)}</text>
          </g>
        ))}
        <path d={path} fill="none" stroke="var(--color-accent)" strokeWidth="2.5" strokeLinejoin="round" strokeLinecap="round" />
        {points.map((w, i) => <circle key={w.id} cx={x(t[i])} cy={y(v[i])} r="4" fill="var(--color-surface)" stroke="var(--color-accent)" strokeWidth="2"><title>{`${w.weighedOn}: ${v[i].toFixed(1)} ${unit}`}</title></circle>)}
        <text x={L} y={H - 6} fontSize="11" fill="var(--color-text-muted)">{points[0].weighedOn}</text>
        <text x={W - R} y={H - 6} textAnchor="end" fontSize="11" fill="var(--color-text-muted)">{points[points.length - 1].weighedOn}</text>
      </svg>
      <figcaption className="hx-muted hx-small">{change === 0 ? 'No change' : `${change > 0 ? 'Up' : 'Down'} ${Math.abs(change).toFixed(1)} ${unit}`} since {points[0].weighedOn}.</figcaption>
    </figure>
  )
}

export default function WeightTab({ detail, onChanged, onError }: TabProps) {
  const lastUnit = detail.weights[detail.weights.length - 1]?.unit ?? 'kg'
  const [date, setDate] = useState(todayIso())
  const [weight, setWeight] = useState('')
  const [unit, setUnit] = useState<'kg' | 'lb'>(lastUnit)
  const [saving, setSaving] = useState(false)

  const add = async (e: FormEvent) => {
    e.preventDefault()
    const w = numOrNull(weight)
    if (w == null || w <= 0) { onError('Enter a weight.'); return }
    setSaving(true)
    try { await api.post(`/pets/${detail.pet.id}/weights`, { weighedOn: date, weight: w, unit }); setWeight(''); await onChanged() }
    catch (err) { onError(apiError(err, "Couldn't save the weight.")) }
    finally { setSaving(false) }
  }
  const remove = async (w: Weight) => {
    try { await api.delete(`/pets/weights/${w.id}`); await onChanged() }
    catch (err) { onError(apiError(err, "Couldn't delete.")) }
  }

  return (
    <>
      <div className="hx-section-title"><h2>Weight</h2></div>
      <div className="hx-card"><TrendChart weights={detail.weights} /></div>
      <form className="hx-inline hx-card" onSubmit={add}>
        <div className="hx-field"><label htmlFor="wt-date">Date</label><input id="wt-date" type="date" required value={date} onChange={e => setDate(e.target.value)} /></div>
        <div className="hx-field"><label htmlFor="wt-value">Weight</label><input id="wt-value" inputMode="decimal" required value={weight} onChange={e => setWeight(e.target.value)} /></div>
        <div className="hx-field"><label htmlFor="wt-unit">Unit</label>
          <select id="wt-unit" value={unit} onChange={e => setUnit(e.target.value as 'kg' | 'lb')}><option value="kg">kg</option><option value="lb">lb</option></select>
        </div>
        <button type="submit" className="hx-btn hx-btn-primary" disabled={saving}><PhosphorIcon className="bi bi-plus-lg" /> Add weight</button>
      </form>
      {detail.weights.length > 0 && (
        <ul className="hx-list">
          {[...detail.weights].reverse().map(w => (
            <li key={w.id} className="hx-row">
              <div className="hx-row-main"><strong>{w.weight} {w.unit}</strong><span className="hx-muted">{w.weighedOn}</span></div>
              <button type="button" className="hx-icon-btn danger" aria-label={`Delete weight from ${w.weighedOn}`} onClick={() => remove(w)}><PhosphorIcon className="bi bi-trash" /></button>
            </li>
          ))}
        </ul>
      )}
    </>
  )
}
