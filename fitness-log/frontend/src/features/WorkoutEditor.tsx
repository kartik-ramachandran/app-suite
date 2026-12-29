import { useState } from 'react'
import PhosphorIcon from '../components/PhosphorIcon'
import { emptyEntry, emptySet, type Draft, type DraftEntry } from './draft'
import { WORKOUT_TYPES, type Exercise } from './types'
import { distanceLabel, epley, formatPace, fromDisplayDistance, paceMinPerKm, type Unit } from './units'

interface Props {
  initial: Draft
  unit: Unit
  library: Exercise[]
  title: string
  saving: boolean
  onSave: (d: Draft) => void
  onSaveRoutine: (d: Draft, name: string) => void
  onCancel: () => void
}

export default function WorkoutEditor({ initial, unit, library, title, saving, onSave, onSaveRoutine, onCancel }: Props) {
  const [d, setD] = useState<Draft>(initial)
  const set = <K extends keyof Draft>(k: K, v: Draft[K]) => setD(x => ({ ...x, [k]: v }))
  const setEntry = (i: number, patch: Partial<DraftEntry>) => setD(x => ({ ...x, entries: x.entries.map((e, j) => j === i ? { ...e, ...patch } : e) }))

  const pickExercise = (i: number, name: string) => {
    const known = library.find(l => l.name.toLowerCase() === name.trim().toLowerCase())
    const entry = d.entries[i]
    if (known && known.kind !== entry.kind) setEntry(i, { exercise: name, kind: known.kind, sets: known.kind === 'strength' ? [emptySet()] : [] })
    else setEntry(i, { exercise: name })
  }

  const listId = 'fl-exercise-library'
  return (
    <form className="fl-card" aria-label={title} onSubmit={e => { e.preventDefault(); onSave(d) }}>
      <h2>{title}</h2>
      <datalist id={listId}>{library.map(l => <option key={`${l.name}-${l.id ?? 'c'}`} value={l.name} />)}</datalist>
      <div className="fl-grid4">
        <label className="fl-field"><span>Date</span><input type="date" className="fl-input" required value={d.date} onChange={e => set('date', e.target.value)} /></label>
        <label className="fl-field"><span>Type</span>
          <select className="fl-input" value={d.type} onChange={e => set('type', e.target.value as Draft['type'])}>
            {WORKOUT_TYPES.map(t => <option key={t} value={t}>{t[0].toUpperCase() + t.slice(1)}</option>)}
          </select>
        </label>
        <label className="fl-field"><span>Duration (min)</span><input type="number" inputMode="decimal" min={0} max={1440} className="fl-input" value={d.duration} onChange={e => set('duration', e.target.value)} /></label>
        <label className="fl-field"><span>Effort (1–10)</span><input type="number" min={1} max={10} className="fl-input" value={d.effort} onChange={e => set('effort', e.target.value)} /></label>
      </div>

      {d.entries.map((e, i) => {
        const pace = e.kind === 'cardio' ? paceMinPerKm(fromDisplayDistance(Number(e.distance) || 0, unit), Number(e.minutes) || 0) : null
        const best = e.kind === 'strength' ? Math.max(0, ...e.sets.map(s => epley(Number(s.weight) || 0, Number(s.reps) || 0))) : 0
        return (
          <fieldset key={i} className="fl-entry">
            <legend className="fl-sr">Exercise {i + 1}</legend>
            <div className="fl-row">
              <label className="fl-field fl-grow"><span>Exercise {i + 1}</span>
                <input className="fl-input" list={listId} maxLength={80} value={e.exercise} placeholder="e.g. Squat or Run" onChange={ev => pickExercise(i, ev.target.value)} />
              </label>
              <label className="fl-field"><span>Kind</span>
                <select className="fl-input" value={e.kind} onChange={ev => {
                  const kind = ev.target.value as DraftEntry['kind']
                  setEntry(i, { kind, sets: kind === 'strength' ? [emptySet()] : [] })
                }}>
                  <option value="strength">Sets &amp; reps</option>
                  <option value="cardio">Distance &amp; time</option>
                </select>
              </label>
              <button type="button" className="fl-btn fl-btn-icon fl-btn-danger" aria-label={`Remove exercise ${i + 1}`}
                onClick={() => setD(x => ({ ...x, entries: x.entries.filter((_, j) => j !== i) }))}><PhosphorIcon className="bi bi-trash" /></button>
            </div>

            {e.kind === 'strength' ? (
              <>
                <table className="fl-sets">
                  <thead><tr><th>Set</th><th>Reps</th><th>Weight ({unit})</th><th><span className="fl-sr">Remove</span></th></tr></thead>
                  <tbody>
                    {e.sets.map((s, k) => (
                      <tr key={k}>
                        <td>{k + 1}</td>
                        <td><input type="number" inputMode="numeric" min={0} max={1000} className="fl-input" aria-label={`Set ${k + 1} reps`} value={s.reps}
                          onChange={ev => setEntry(i, { sets: e.sets.map((x, m) => m === k ? { ...x, reps: ev.target.value } : x) })} /></td>
                        <td><input type="number" inputMode="decimal" min={0} step="0.5" className="fl-input" aria-label={`Set ${k + 1} weight in ${unit}`} value={s.weight}
                          onChange={ev => setEntry(i, { sets: e.sets.map((x, m) => m === k ? { ...x, weight: ev.target.value } : x) })} /></td>
                        <td><button type="button" className="fl-btn fl-btn-icon" aria-label={`Remove set ${k + 1}`} onClick={() => setEntry(i, { sets: e.sets.filter((_, m) => m !== k) })}><PhosphorIcon className="bi bi-x" /></button></td>
                      </tr>
                    ))}
                  </tbody>
                </table>
                <div className="fl-row">
                  <button type="button" className="fl-btn" onClick={() => setEntry(i, { sets: [...e.sets, e.sets.length ? { ...e.sets[e.sets.length - 1] } : emptySet()] })}><PhosphorIcon className="bi bi-plus-lg" /> Add set</button>
                  {best > 0 && <span className="fl-muted">Best estimated 1RM: {Math.round(best * 10) / 10} {unit}</span>}
                </div>
              </>
            ) : (
              <div className="fl-row">
                <label className="fl-field"><span>Distance ({distanceLabel(unit)})</span><input type="number" inputMode="decimal" min={0} step="0.01" className="fl-input" value={e.distance} onChange={ev => setEntry(i, { distance: ev.target.value })} /></label>
                <label className="fl-field"><span>Time (min)</span><input type="number" inputMode="decimal" min={0} step="0.1" className="fl-input" value={e.minutes} onChange={ev => setEntry(i, { minutes: ev.target.value })} /></label>
                <span className="fl-muted" aria-live="polite">Pace: {formatPace(pace, unit)}</span>
              </div>
            )}
          </fieldset>
        )
      })}

      <div className="fl-row" style={{ marginTop: 10 }}>
        <button type="button" className="fl-btn" onClick={() => setD(x => ({ ...x, entries: [...x.entries, emptyEntry()] }))}><PhosphorIcon className="bi bi-plus-lg" /> Strength exercise</button>
        <button type="button" className="fl-btn" onClick={() => setD(x => ({ ...x, entries: [...x.entries, emptyEntry('cardio')] }))}><PhosphorIcon className="bi bi-plus-lg" /> Cardio</button>
      </div>
      <label className="fl-field" style={{ marginTop: 12 }}><span>Notes</span><textarea className="fl-input" maxLength={2000} value={d.notes} onChange={e => set('notes', e.target.value)} /></label>
      <div className="fl-row" style={{ marginTop: 12 }}>
        <button type="submit" className="fl-btn fl-btn-primary" disabled={saving}>{saving ? 'Saving…' : 'Save workout'}</button>
        <button type="button" className="fl-btn" onClick={onCancel}>Cancel</button>
        <button type="button" className="fl-btn" onClick={() => { const name = window.prompt('Name this routine', ''); if (name?.trim()) onSaveRoutine(d, name.trim()) }}>Save as routine</button>
      </div>
    </form>
  )
}
