export const WORKOUT_TYPES = ['strength', 'run', 'ride', 'walk', 'swim', 'class', 'other'] as const
export type WorkoutType = typeof WORKOUT_TYPES[number]

export interface SetEntry { reps: number; weightKg: number }
export interface WorkoutEntry {
  exercise: string
  kind: 'strength' | 'cardio'
  sets: SetEntry[]
  distanceKm?: number | null
  durationMin?: number | null
  notes?: string | null
  paceMinPerKm?: number | null
  volumeKg?: number
  e1rmKg?: number | null
}
export interface Workout {
  id: number
  date: string
  type: WorkoutType
  durationMin?: number | null
  effort?: number | null
  notes?: string | null
  entries: WorkoutEntry[]
  createdAt: string
  updatedAt: string
}
export interface Exercise { id: number | null; name: string; kind: 'strength' | 'cardio'; muscle?: string | null; custom: boolean }
export interface Routine { id: number; name: string; type: WorkoutType; entries: WorkoutEntry[]; createdAt: string }

export interface StrengthPoint { date: string; workoutId: number; bestReps: number; bestWeightKg: number; e1rmKg: number; volumeKg: number }
export interface CardioPoint { date: string; workoutId: number; distanceKm: number; durationMin: number; paceMinPerKm: number | null }
export interface WeekTotals { weekStart: string; sessions: number; minutes: number; volumeKg: number; distanceKm: number }
export interface PersonalRecord { date: string; workoutId: number; exercise: string; kind: 'e1rm' | 'weight' | 'distance' | 'pace'; value: number; previous: number | null }
export interface Progress {
  exercises: { name: string; points: StrengthPoint[]; bestE1rmKg: number; heaviestKg: number }[]
  cardio: { name: string; points: CardioPoint[]; longestKm: number; fastestPace: number | null }[]
  weekly: WeekTotals[]
  records: PersonalRecord[]
}
export interface WeekSummary { thisWeek: WeekTotals; lastWeek: WeekTotals; records: PersonalRecord[]; weekEnd: string }
export interface BodyWeight { id: number; date: string; weightKg: number; trendKg: number }
export interface FoodDay { date: string; meals: number; calories: number; protein: number; carbs: number; fat: number; sessions: number; minutes: number }
