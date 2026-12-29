import type { WorkoutEntry, WorkoutType } from './types'
import { fromDisplayDistance, fromDisplayWeight, toDisplayDistance, toDisplayWeight, today, type Unit } from './units'

/** Form state for a workout, in the user's units, as typed. */
export interface DraftSet { reps: string; weight: string }
export interface DraftEntry { exercise: string; kind: 'strength' | 'cardio'; sets: DraftSet[]; distance: string; minutes: string; notes: string }
export interface Draft { date: string; type: WorkoutType; duration: string; effort: string; notes: string; entries: DraftEntry[] }

export const emptySet = (): DraftSet => ({ reps: '', weight: '' })
export const emptyEntry = (kind: 'strength' | 'cardio' = 'strength'): DraftEntry =>
  ({ exercise: '', kind, sets: kind === 'strength' ? [emptySet()] : [], distance: '', minutes: '', notes: '' })
export const emptyDraft = (): Draft => ({ date: today(), type: 'strength', duration: '', effort: '', notes: '', entries: [emptyEntry()] })

const str = (n: number | null | undefined) => (n == null || n === 0 ? '' : String(n))
const num = (s: string) => { const n = Number(s.replace(',', '.')); return s.trim() === '' || !isFinite(n) ? null : n }

export function entriesToDraft(entries: WorkoutEntry[], u: Unit): DraftEntry[] {
  return entries.map(e => ({
    exercise: e.exercise,
    kind: e.kind,
    sets: e.kind === 'strength' ? (e.sets.length ? e.sets : [{ reps: 0, weightKg: 0 }]).map(s => ({ reps: str(s.reps), weight: str(s.weightKg ? toDisplayWeight(s.weightKg, u, 2) : 0) })) : [],
    distance: str(e.distanceKm ? toDisplayDistance(e.distanceKm, u) : 0),
    minutes: str(e.durationMin),
    notes: e.notes ?? '',
  }))
}

export function entriesFromDraft(entries: DraftEntry[], u: Unit): WorkoutEntry[] {
  return entries.filter(e => e.exercise.trim()).map(e => ({
    exercise: e.exercise.trim(),
    kind: e.kind,
    sets: e.kind === 'strength'
      ? e.sets.map(s => ({ reps: Math.round(num(s.reps) ?? 0), weightKg: fromDisplayWeight(num(s.weight) ?? 0, u) })).filter(s => s.reps > 0 || s.weightKg > 0)
      : [],
    distanceKm: e.kind === 'cardio' && num(e.distance) != null ? fromDisplayDistance(num(e.distance)!, u) : null,
    durationMin: e.kind === 'cardio' ? num(e.minutes) : null,
    notes: e.notes.trim() || null,
  }))
}

export function draftToInput(d: Draft, u: Unit) {
  return {
    date: d.date,
    type: d.type,
    durationMin: num(d.duration),
    effort: num(d.effort),
    notes: d.notes.trim() || null,
    entries: entriesFromDraft(d.entries, u),
  }
}
