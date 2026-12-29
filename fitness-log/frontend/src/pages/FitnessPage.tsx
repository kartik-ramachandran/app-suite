import { useCallback, useEffect, useLayoutEffect, useMemo, useRef, useState } from 'react'
import { useNavigate, useParams } from 'react-router-dom'
import { APP, SECTIONS as APP_SECTIONS } from '../app'
import PhosphorIcon from '../components/PhosphorIcon'
import { useLayoutControls } from '../components/layoutContext'
import api from '../services/api'
import { errorMessage } from '../utils/errors'
import { BarChart, LineChart } from '../features/Charts'
import WorkoutEditor from '../features/WorkoutEditor'
import { draftToInput, emptyDraft, entriesFromDraft, entriesToDraft, type Draft } from '../features/draft'
import type { BodyWeight, Exercise, FoodDay, PersonalRecord, Progress, Routine, WeekSummary, Workout } from '../features/types'
import { distanceLabel, formatMinutes, formatPace, fromDisplayWeight, toDisplayDistance, toDisplayWeight, today, type Unit } from '../features/units'
import '../features/fitness.css'

const SECTIONS = APP_SECTIONS
type TabId = typeof SECTIONS[number]

function recordText(r: PersonalRecord, u: Unit) {
  switch (r.kind) {
    case 'e1rm': return `${r.exercise}: estimated 1RM ${toDisplayWeight(r.value, u)} ${u}`
    case 'weight': return `${r.exercise}: heaviest set ${toDisplayWeight(r.value, u)} ${u}`
    case 'distance': return `${r.exercise}: longest ${toDisplayDistance(r.value, u)} ${distanceLabel(u)}`
    case 'pace': return `${r.exercise}: fastest pace ${formatPace(r.value, u)}`
  }
}

function Delta({ now, before, format }: { now: number; before: number; format: (n: number) => string }) {
  const diff = now - before
  if (before === 0 && now === 0) return <small className="fl-muted">—</small>
  return <small className={diff > 0 ? 'fl-up' : diff < 0 ? 'fl-down' : 'fl-muted'}>{diff > 0 ? '▲' : diff < 0 ? '▼' : '='} {format(Math.abs(diff))} vs last week</small>
}

interface FoodResponse { connected: boolean; note?: string | null; days: FoodDay[] }

// Dates are the user's own: the server's UTC day can be yesterday or tomorrow here.
const fetchStats = () => Promise.all([api.get<WeekSummary>(`/fitness/summary?date=${today()}`), api.get<Progress>('/fitness/progress'), api.get<FoodResponse>(`/fitness/food?days=14&today=${today()}`)])
type Stats = Awaited<ReturnType<typeof fetchStats>>

export default function FitnessPage() {
  const { setBreadcrumbs } = useLayoutControls()
  const { section } = useParams()
  const navigate = useNavigate()
  const tab: TabId = SECTIONS.find(x => x === section) ?? 'workouts'
  const current = APP.nav.find(n => n.to === `/${tab}`) ?? APP.nav[0]
  useLayoutEffect(() => {
    setBreadcrumbs([{ label: APP.title, path: '/workouts' }, { label: current.label }])
    document.title = `${current.label} · ${APP.title}`
  }, [setBreadcrumbs, current])

  const [unit, setUnit] = useState<Unit>('kg')
  const [workouts, setWorkouts] = useState<Workout[]>([])
  const [library, setLibrary] = useState<Exercise[]>([])
  const [routines, setRoutines] = useState<Routine[]>([])
  const [summary, setSummary] = useState<WeekSummary | null>(null)
  const [progress, setProgress] = useState<Progress | null>(null)
  const [weights, setWeights] = useState<BodyWeight[]>([])
  const [food, setFood] = useState<FoodDay[]>([])
  const [foodNote, setFoodNote] = useState<string | null>(null)
  const [attempt, setAttempt] = useState(0)
  const [loading, setLoading] = useState(true)
  const [error, setError] = useState('')
  const [notice, setNotice] = useState('')
  const [editing, setEditing] = useState<{ id: number | null; draft: Draft; key: number } | null>(null)
  const [saving, setSaving] = useState(false)

  const applyStats = useCallback(([s, p, f]: Stats) => {
    setSummary(s.data); setProgress(p.data); setFood(f.data.days); setFoodNote(f.data.note ?? null)
  }, [])
  const refreshStats = useCallback(async () => { applyStats(await fetchStats()) }, [applyStats])
  // Remounts the editor for each new draft.
  const editorKey = useRef(0)

  useEffect(() => {
    let live = true
    Promise.all([
      api.get<{ unit: Unit }>('/fitness/settings'), api.get<Workout[]>('/fitness/workouts'), api.get<Exercise[]>('/fitness/exercises'),
      api.get<Routine[]>('/fitness/routines'), api.get<BodyWeight[]>('/fitness/body-weight'), fetchStats(),
    ]).then(([st, w, ex, r, bw, stats]) => {
      if (!live) return
      setUnit(st.data.unit); setWorkouts(w.data); setLibrary(ex.data); setRoutines(r.data); setWeights(bw.data)
      applyStats(stats); setError('')
    }).catch(e => { if (live) setError(errorMessage(e, 'Could not load your fitness log.')) })
      .finally(() => { if (live) setLoading(false) })
    return () => { live = false }
  }, [attempt, applyStats])

  const changeUnit = async (u: Unit) => {
    setUnit(u)
    try { await api.put('/fitness/settings', { unit: u }) } catch (e) { setError(errorMessage(e, 'Could not save your unit.')) }
  }

  const startNew = (draft: Draft = emptyDraft()) => { setEditing({ id: null, draft, key: ++editorKey.current }); setNotice(''); if (tab !== 'workouts') navigate('/workouts') }
  const fromRoutine = (r: Routine) => startNew({ ...emptyDraft(), type: r.type, entries: entriesToDraft(r.entries, unit) })
  const edit = (w: Workout) => setEditing({
    id: w.id, key: ++editorKey.current,
    draft: { date: w.date, type: w.type, duration: w.durationMin ? String(w.durationMin) : '', effort: w.effort ? String(w.effort) : '', notes: w.notes ?? '', entries: entriesToDraft(w.entries, unit) },
  })

  const save = async (d: Draft) => {
    if (!editing) return
    setSaving(true); setError('')
    try {
      const body = draftToInput(d, unit)
      if (editing.id) {
        const { data } = await api.put<Workout>(`/fitness/workouts/${editing.id}`, body)
        setWorkouts(ws => ws.map(w => w.id === data.id ? data : w).sort((a, b) => b.date.localeCompare(a.date) || b.id - a.id))
      } else {
        const { data } = await api.post<Workout>('/fitness/workouts', body)
        setWorkouts(ws => [data, ...ws].sort((a, b) => b.date.localeCompare(a.date) || b.id - a.id))
      }
      setEditing(null); setNotice('Workout saved.')
      await refreshStats()
    } catch (e) { setError(errorMessage(e, 'Could not save the workout.')) } finally { setSaving(false) }
  }

  const repeatLast = async () => {
    setError('')
    try {
      const { data } = await api.post<Workout>(`/fitness/workouts/repeat-last?date=${today()}`)
      setWorkouts(ws => [data, ...ws]); setNotice(`Logged a copy of your last ${data.type} workout for today. Edit it if anything changed.`)
      await refreshStats()
    } catch (e) { setError(errorMessage(e, 'Could not repeat your last workout.')) }
  }

  const remove = async (w: Workout) => {
    if (!window.confirm(`Delete the ${w.type} workout on ${w.date}?`)) return
    try { await api.delete(`/fitness/workouts/${w.id}`); setWorkouts(ws => ws.filter(x => x.id !== w.id)); await refreshStats() }
    catch (e) { setError(errorMessage(e, 'Could not delete.')) }
  }

  const saveRoutine = async (d: Draft, name: string) => {
    try {
      const { data } = await api.post<Routine>('/fitness/routines', { name, type: d.type, entries: entriesFromDraft(d.entries, unit) })
      setRoutines(rs => [...rs, data].sort((a, b) => a.name.localeCompare(b.name))); setNotice(`Saved the routine “${data.name}”.`)
    } catch (e) { setError(errorMessage(e, 'Could not save the routine.')) }
  }

  const removeRoutine = async (r: Routine) => {
    if (!window.confirm(`Delete the routine “${r.name}”?`)) return
    try { await api.delete(`/fitness/routines/${r.id}`); setRoutines(rs => rs.filter(x => x.id !== r.id)) }
    catch (e) { setError(errorMessage(e, 'Could not delete.')) }
  }

  const [newExercise, setNewExercise] = useState('')
  const [newKind, setNewKind] = useState<'strength' | 'cardio'>('strength')
  const addExercise = async (ev: React.FormEvent) => {
    ev.preventDefault()
    const name = newExercise.trim()
    if (!name) return
    try {
      const { data } = await api.post<Exercise>('/fitness/exercises', { name, kind: newKind })
      setLibrary(l => [data, ...l]); setNewExercise(''); setNotice(`Added “${data.name}” to your library.`)
    } catch (e) { setError(errorMessage(e, 'Could not add the exercise.')) }
  }

  const removeExercise = async (x: Exercise) => {
    if (x.id == null || !window.confirm(`Remove “${x.name}” from your library? Logged workouts keep it.`)) return
    try { await api.delete(`/fitness/exercises/${x.id}`); setLibrary(l => l.filter(e => e.id !== x.id)) }
    catch (e) { setError(errorMessage(e, 'Could not remove.')) }
  }

  // ── Body weight ──
  const [wDate, setWDate] = useState(today())
  const [wValue, setWValue] = useState('')
  const addWeight = async (e: React.FormEvent) => {
    e.preventDefault()
    const v = Number(wValue)
    if (!v) return
    try {
      await api.post('/fitness/body-weight', { date: wDate, weightKg: fromDisplayWeight(v, unit) })
      const { data } = await api.get<BodyWeight[]>('/fitness/body-weight')
      setWeights(data); setWValue('')
    } catch (err) { setError(errorMessage(err, 'Could not save the weigh-in.')) }
  }
  const removeWeight = async (b: BodyWeight) => {
    try { await api.delete(`/fitness/body-weight/${b.id}`); const { data } = await api.get<BodyWeight[]>('/fitness/body-weight'); setWeights(data) }
    catch (err) { setError(errorMessage(err, 'Could not delete.')) }
  }

  // ── Progress selection ──
  const [exName, setExName] = useState('')
  const [cardioName, setCardioName] = useState('')
  const exercise = progress?.exercises.find(x => x.name === exName) ?? progress?.exercises[0]
  const cardio = progress?.cardio.find(x => x.name === cardioName) ?? progress?.cardio[0]
  const prIndexes = useMemo(() => {
    if (!exercise || !progress) return []
    const ids = new Set(progress.records.filter(r => r.exercise === exercise.name && r.kind === 'e1rm').map(r => r.workoutId))
    return exercise.points.map((p, i) => ids.has(p.workoutId) ? i : -1).filter(i => i >= 0)
  }, [exercise, progress])
  const recordIds = useMemo(() => new Set(progress?.records.map(r => r.workoutId) ?? []), [progress])

  const w = (kg: number) => `${toDisplayWeight(kg, unit, 0).toLocaleString()} ${unit}`

  return (
    <div className="fl-page">
      <div className="fl-hero fl-row" style={{ justifyContent: 'space-between' }}>
        <div>
          <h1><PhosphorIcon className={`bi ${current.icon}`} /> {current.label}</h1>
          <p>{APP.tagline}</p>
        </div>
        <div className="fl-row" role="group" aria-label="Units">
          <button type="button" className="fl-chip" aria-pressed={unit === 'kg'} onClick={() => void changeUnit('kg')}>kg · km</button>
          <button type="button" className="fl-chip" aria-pressed={unit === 'lb'} onClick={() => void changeUnit('lb')}>lb · mi</button>
        </div>
      </div>

      {error && (
        <div className="fl-error" role="alert">
          <PhosphorIcon className="bi bi-exclamation-triangle" /> {error}
          {loading || workouts.length === 0 ? <button type="button" className="fl-btn" style={{ marginLeft: 'auto' }} onClick={() => { setError(''); setLoading(true); setAttempt(n => n + 1) }}>Try again</button> : null}
        </div>
      )}
      {notice && <div className="fl-ok" role="status"><PhosphorIcon className="bi bi-check-circle" /> {notice}</div>}

      {summary && (
        <section className="fl-summary" aria-label="This week">
          <div><span>Sessions</span><strong>{summary.thisWeek.sessions}</strong><Delta now={summary.thisWeek.sessions} before={summary.lastWeek.sessions} format={n => String(n)} /></div>
          <div><span>Time</span><strong>{formatMinutes(summary.thisWeek.minutes)}</strong><Delta now={summary.thisWeek.minutes} before={summary.lastWeek.minutes} format={formatMinutes} /></div>
          <div><span>Volume</span><strong>{w(summary.thisWeek.volumeKg)}</strong><Delta now={summary.thisWeek.volumeKg} before={summary.lastWeek.volumeKg} format={n => w(n)} /></div>
          <div><span>Distance</span><strong>{toDisplayDistance(summary.thisWeek.distanceKm, unit, 1)} {distanceLabel(unit)}</strong><Delta now={summary.thisWeek.distanceKm} before={summary.lastWeek.distanceKm} format={n => `${toDisplayDistance(n, unit, 1)} ${distanceLabel(unit)}`} /></div>
          <div><span>Records</span><strong>{summary.records.length}</strong><small className="fl-muted">week of {summary.thisWeek.weekStart}</small></div>
        </section>
      )}

      <div>
        {loading ? <div className="fl-card fl-empty" aria-busy="true" role="status">Loading…</div> : tab === 'workouts' ? (
          <>
            {editing ? (
              <WorkoutEditor key={editing.key} initial={editing.draft} unit={unit} library={library} saving={saving}
                title={editing.id ? 'Edit workout' : 'Log a workout'} onSave={d => void save(d)} onSaveRoutine={(d, n) => void saveRoutine(d, n)} onCancel={() => setEditing(null)} />
            ) : (
              <div className="fl-card fl-row">
                <button type="button" className="fl-btn fl-btn-primary" onClick={() => startNew()}><PhosphorIcon className="bi bi-plus-lg" /> Log a workout</button>
                <button type="button" className="fl-btn" disabled={workouts.length === 0} onClick={() => void repeatLast()}><PhosphorIcon className="bi bi-arrow-repeat" /> Repeat last workout</button>
                {routines.map(r => (
                  <span key={r.id} className="fl-routine">
                    <button type="button" className="fl-btn" onClick={() => fromRoutine(r)}>Start “{r.name}”</button>
                    <button type="button" className="fl-btn fl-btn-icon fl-btn-danger" aria-label={`Delete the routine ${r.name}`} onClick={() => void removeRoutine(r)}><PhosphorIcon className="bi bi-trash" /></button>
                  </span>
                ))}
              </div>
            )}

            {workouts.length === 0 ? (
              <div className="fl-card fl-empty"><PhosphorIcon className="bi bi-activity" /><p>No workouts yet. Log your first one — sets and reps, or a run, ride, walk or swim.</p></div>
            ) : (
              <ul className="fl-list" aria-label="Workouts">
                {workouts.map(wk => (
                  <li key={wk.id} className="fl-card fl-workout">
                    <div className="fl-row" style={{ justifyContent: 'space-between' }}>
                      <div>
                        <strong>{wk.date} · {wk.type[0].toUpperCase() + wk.type.slice(1)}</strong>
                        {recordIds.has(wk.id) && <span className="fl-badge pr"><PhosphorIcon className="bi bi-award" /> Record</span>}
                        <div className="fl-muted">{[wk.durationMin ? formatMinutes(wk.durationMin) : null, wk.effort ? `effort ${wk.effort}/10` : null].filter(Boolean).join(' · ')}</div>
                      </div>
                      <div className="fl-row" style={{ flexWrap: 'nowrap' }}>
                        <button type="button" className="fl-btn fl-btn-icon" aria-label={`Edit the workout on ${wk.date}`} onClick={() => edit(wk)}><PhosphorIcon className="bi bi-pencil" /></button>
                        <button type="button" className="fl-btn fl-btn-icon fl-btn-danger" aria-label={`Delete the workout on ${wk.date}`} onClick={() => void remove(wk)}><PhosphorIcon className="bi bi-trash" /></button>
                      </div>
                    </div>
                    <ul className="fl-entries">
                      {wk.entries.map((e, i) => (
                        <li key={i}>
                          <strong>{e.exercise}</strong>{' '}
                          {e.kind === 'strength'
                            ? <span className="fl-muted">{e.sets.map(s => `${s.reps}×${toDisplayWeight(s.weightKg, unit)}`).join(', ')} {unit}{e.e1rmKg ? ` · e1RM ${toDisplayWeight(e.e1rmKg, unit)} ${unit}` : ''}</span>
                            : <span className="fl-muted">{e.distanceKm ? `${toDisplayDistance(e.distanceKm, unit)} ${distanceLabel(unit)}` : ''}{e.durationMin ? ` in ${formatMinutes(e.durationMin)}` : ''}{e.paceMinPerKm ? ` · ${formatPace(e.paceMinPerKm, unit)}` : ''}</span>}
                        </li>
                      ))}
                    </ul>
                    {wk.notes && <p className="fl-muted" style={{ margin: '6px 0 0' }}>{wk.notes}</p>}
                  </li>
                ))}
              </ul>
            )}

            <details className="fl-card">
              <summary>Exercise library ({library.length})</summary>
              <form className="fl-row" style={{ margin: '10px 0', alignItems: 'flex-end' }} onSubmit={e => void addExercise(e)} aria-label="Add your own exercise">
                <label className="fl-field"><span>Your own exercise</span>
                  <input className="fl-input" maxLength={80} value={newExercise} onChange={e => setNewExercise(e.target.value)} placeholder="e.g. Sled push" />
                </label>
                <label className="fl-field"><span>Measured by</span>
                  <select className="fl-input" value={newKind} onChange={e => setNewKind(e.target.value === 'cardio' ? 'cardio' : 'strength')}>
                    <option value="strength">Sets and reps</option>
                    <option value="cardio">Distance and time</option>
                  </select>
                </label>
                <button type="submit" className="fl-btn" disabled={!newExercise.trim()}><PhosphorIcon className="bi bi-plus-lg" /> Add</button>
              </form>
              <ul className="fl-tags">
                {library.map(x => (
                  <li key={`${x.name}-${x.id ?? 'c'}`}>
                    {x.name} <small className="fl-muted">{x.kind === 'cardio' ? 'distance' : 'sets'}</small>
                    {x.custom && <button type="button" className="fl-btn fl-btn-icon fl-btn-danger" aria-label={`Remove ${x.name}`} onClick={() => void removeExercise(x)}><PhosphorIcon className="bi bi-x" /></button>}
                  </li>
                ))}
              </ul>
            </details>
          </>
        ) : tab === 'progress' ? (
          !progress || (progress.exercises.length === 0 && progress.cardio.length === 0) ? (
            <div className="fl-card fl-empty"><PhosphorIcon className="bi bi-graph-up" /><p>Log a few workouts and your progress appears here.</p></div>
          ) : (
            <>
              {exercise && (
                <section className="fl-card">
                  <div className="fl-row" style={{ justifyContent: 'space-between' }}>
                    <h2>Strength</h2>
                    <label className="fl-field"><span>Exercise</span>
                      <select className="fl-input" value={exercise.name} onChange={e => setExName(e.target.value)}>
                        {progress.exercises.map(x => <option key={x.name}>{x.name}</option>)}
                      </select>
                    </label>
                  </div>
                  <p className="fl-muted">Best estimated one-rep max {toDisplayWeight(exercise.bestE1rmKg, unit)} {unit} (Epley) · heaviest set {toDisplayWeight(exercise.heaviestKg, unit)} {unit}. Larger dots are records.</p>
                  <LineChart title={`${exercise.name} estimated one-rep max`} labels={exercise.points.map(p => p.date)} highlight={prIndexes}
                    series={[{ label: 'Estimated 1RM', className: 'a', values: exercise.points.map(p => toDisplayWeight(p.e1rmKg, unit)) }]}
                    format={v => `${Math.round(v)}`} />
                  <div className="fl-table-wrap">
                    <table className="fl-table">
                      <thead><tr><th>Date</th><th>Best set</th><th>e1RM ({unit})</th><th>Volume ({unit})</th></tr></thead>
                      <tbody>{[...exercise.points].reverse().slice(0, 10).map(p => (
                        <tr key={p.workoutId}><td>{p.date}</td><td>{p.bestReps} × {toDisplayWeight(p.bestWeightKg, unit)}</td><td>{toDisplayWeight(p.e1rmKg, unit)}</td><td>{toDisplayWeight(p.volumeKg, unit, 0)}</td></tr>
                      ))}</tbody>
                    </table>
                  </div>
                </section>
              )}
              <section className="fl-card">
                <h2>Weekly volume</h2>
                <BarChart title="Weekly strength volume" labels={progress.weekly.slice(-12).map(x => x.weekStart)} values={progress.weekly.slice(-12).map(x => toDisplayWeight(x.volumeKg, unit, 0))} format={v => `${Math.round(v)}`} />
              </section>
              {cardio && (
                <section className="fl-card">
                  <div className="fl-row" style={{ justifyContent: 'space-between' }}>
                    <h2>Cardio</h2>
                    <label className="fl-field"><span>Activity</span>
                      <select className="fl-input" value={cardio.name} onChange={e => setCardioName(e.target.value)}>
                        {progress.cardio.map(x => <option key={x.name}>{x.name}</option>)}
                      </select>
                    </label>
                  </div>
                  <p className="fl-muted">Longest {toDisplayDistance(cardio.longestKm, unit)} {distanceLabel(unit)} · fastest pace {formatPace(cardio.fastestPace, unit)}.</p>
                  <h3>Pace (minutes per {distanceLabel(unit)} — lower is faster)</h3>
                  <LineChart title={`${cardio.name} pace`} labels={cardio.points.map(p => p.date)}
                    series={[{ label: 'Pace', className: 'b', values: cardio.points.map(p => p.paceMinPerKm == null ? null : unit === 'kg' ? p.paceMinPerKm : p.paceMinPerKm * 1.609344) }]}
                    format={v => `${Math.floor(v)}:${String(Math.round((v % 1) * 60)).padStart(2, '0')}`} />
                  <h3>Distance ({distanceLabel(unit)})</h3>
                  <BarChart title={`${cardio.name} distance`} className="b" labels={cardio.points.map(p => p.date)} values={cardio.points.map(p => toDisplayDistance(p.distanceKm, unit))} format={v => v.toFixed(1)} />
                </section>
              )}
              <section className="fl-card">
                <h2><PhosphorIcon className="bi bi-award" /> Personal records</h2>
                {progress.records.length === 0 ? <p className="fl-muted">No records yet — your first session of each exercise sets the baseline.</p> : (
                  <ul className="fl-list">{progress.records.slice(0, 20).map((r, i) => <li key={i}><strong>{r.date}</strong> — {recordText(r, unit)}</li>)}</ul>
                )}
              </section>
            </>
          )
        ) : tab === 'weight' ? (
          <>
            <form className="fl-card fl-row" onSubmit={addWeight} aria-label="Add a weigh-in">
              <label className="fl-field"><span>Date</span><input type="date" className="fl-input" required value={wDate} onChange={e => setWDate(e.target.value)} /></label>
              <label className="fl-field"><span>Weight ({unit})</span><input type="number" inputMode="decimal" step="0.1" min={unit === 'kg' ? 20 : 45} max={unit === 'kg' ? 400 : 880} required className="fl-input" value={wValue} onChange={e => setWValue(e.target.value)} /></label>
              <button type="submit" className="fl-btn fl-btn-primary" style={{ alignSelf: 'flex-end' }}>Add</button>
            </form>
            {weights.length === 0 ? <div className="fl-card fl-empty"><p>No weigh-ins yet.</p></div> : (
              <>
                <section className="fl-card">
                  <h2>Trend</h2>
                  <LineChart title="Body weight" labels={weights.map(b => b.date)} format={v => v.toFixed(1)}
                    series={[{ label: 'Weigh-in', className: 'a', values: weights.map(b => toDisplayWeight(b.weightKg, unit)) },
                      { label: '7-day average', className: 'b', dashed: true, values: weights.map(b => toDisplayWeight(b.trendKg, unit)) }]} />
                </section>
                <ul className="fl-list fl-card" aria-label="Weigh-ins">
                  {[...weights].reverse().map(b => (
                    <li key={b.id} className="fl-row" style={{ justifyContent: 'space-between' }}>
                      <span>{b.date} — <strong>{toDisplayWeight(b.weightKg, unit)} {unit}</strong> <span className="fl-muted">(7-day average {toDisplayWeight(b.trendKg, unit)})</span></span>
                      <button type="button" className="fl-btn fl-btn-icon fl-btn-danger" aria-label={`Delete the weigh-in on ${b.date}`} onClick={() => void removeWeight(b)}><PhosphorIcon className="bi bi-trash" /></button>
                    </li>
                  ))}
                </ul>
              </>
            )}
          </>
        ) : (
          <section className="fl-card">
            <div className="fl-row" style={{ justifyContent: 'space-between' }}>
              <h2>Last 14 days</h2>
            </div>
            <p className="fl-muted">Meals come from Kitchen Manager’s plate snap and food diary, read here without changing anything there. They are shown as logged, without targets or advice. Log meals in Kitchen Manager.</p>
            {foodNote && <div className="fl-note" role="note"><PhosphorIcon className="bi bi-info-circle" /> {foodNote}</div>}
            {food.every(f => f.meals === 0 && f.sessions === 0) ? <p className="fl-muted">No meals or workouts in the last two weeks.</p> : (
              <>
                <BarChart title="Calories per day" labels={[...food].reverse().map(f => f.date)} values={[...food].reverse().map(f => f.calories)} />
                <div className="fl-table-wrap">
                  <table className="fl-table">
                    <thead><tr><th>Date</th><th>Calories</th><th>Protein g</th><th>Carbs g</th><th>Fat g</th><th>Meals</th><th>Training</th></tr></thead>
                    <tbody>{food.map(f => (
                      <tr key={f.date}><td>{f.date}</td><td>{f.calories || '—'}</td><td>{f.protein || '—'}</td><td>{f.carbs || '—'}</td><td>{f.fat || '—'}</td><td>{f.meals}</td><td>{f.sessions ? `${f.sessions} · ${formatMinutes(f.minutes)}` : '—'}</td></tr>
                    ))}</tbody>
                  </table>
                </div>
              </>
            )}
          </section>
        )}
      </div>
    </div>
  )
}
