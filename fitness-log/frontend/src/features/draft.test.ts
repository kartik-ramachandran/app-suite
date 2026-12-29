import { describe, expect, it } from 'vitest'
import { draftToInput, emptyDraft, entriesToDraft } from './draft'

describe('workout drafts', () => {
  it('converts typed pounds and miles to kg and km, and drops blank rows', () => {
    const d = emptyDraft()
    d.entries = [
      { exercise: 'Squat', kind: 'strength', sets: [{ reps: '5', weight: '225' }, { reps: '', weight: '' }], distance: '', minutes: '', notes: '' },
      { exercise: 'Run', kind: 'cardio', sets: [], distance: '3.1', minutes: '25', notes: '' },
      { exercise: '  ', kind: 'strength', sets: [], distance: '', minutes: '', notes: '' },
    ]
    const input = draftToInput(d, 'lb')
    expect(input.entries).toHaveLength(2)
    expect(input.entries[0].sets).toHaveLength(1)
    expect(input.entries[0].sets[0].weightKg).toBeCloseTo(102.06, 2)
    expect(input.entries[1].distanceKm).toBeCloseTo(4.989, 3)
    expect(input.entries[1].durationMin).toBe(25)
  })

  it('round-trips stored entries back to the form in the user unit', () => {
    const draft = entriesToDraft([{ exercise: 'Bench press', kind: 'strength', sets: [{ reps: 8, weightKg: 60 }] }], 'kg')
    expect(draft[0].sets[0]).toEqual({ reps: '8', weight: '60' })
  })
})
