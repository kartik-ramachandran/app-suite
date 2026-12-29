/** The user's unit setting: kg pairs with km, lb with miles. Storage is always kg and km. */
export type Unit = 'kg' | 'lb'

export const KG_PER_LB = 0.45359237
export const KM_PER_MI = 1.609344

const round = (n: number, dp: number) => Math.round(n * 10 ** dp) / 10 ** dp

export const weightLabel = (u: Unit) => u
export const distanceLabel = (u: Unit) => (u === 'kg' ? 'km' : 'mi')

export function toDisplayWeight(kg: number, u: Unit, dp = 1): number {
  return round(u === 'kg' ? kg : kg / KG_PER_LB, dp)
}

export function fromDisplayWeight(value: number, u: Unit): number {
  return u === 'kg' ? value : value * KG_PER_LB
}

export function toDisplayDistance(km: number, u: Unit, dp = 2): number {
  return round(u === 'kg' ? km : km / KM_PER_MI, dp)
}

export function fromDisplayDistance(value: number, u: Unit): number {
  return u === 'kg' ? value : value * KM_PER_MI
}

/** Minutes per km, or null without both a distance and a time. */
export function paceMinPerKm(distanceKm: number | null | undefined, minutes: number | null | undefined): number | null {
  return distanceKm && distanceKm > 0 && minutes && minutes > 0 ? minutes / distanceKm : null
}

/** "5:30 /km" (or per mile), from minutes per km. */
export function formatPace(minPerKm: number | null | undefined, u: Unit): string {
  if (minPerKm == null || !isFinite(minPerKm) || minPerKm <= 0) return '—'
  const perUnit = u === 'kg' ? minPerKm : minPerKm * KM_PER_MI
  let mins = Math.floor(perUnit)
  let secs = Math.round((perUnit - mins) * 60)
  if (secs === 60) { mins += 1; secs = 0 }
  return `${mins}:${String(secs).padStart(2, '0')} /${distanceLabel(u)}`
}

/** Epley's estimated one-rep max: w × (1 + reps / 30); a single is the weight itself. */
export function epley(weight: number, reps: number): number {
  if (weight <= 0 || reps <= 0) return 0
  return reps === 1 ? weight : weight * (1 + reps / 30)
}

/** "1h 05m" or "45m". */
export function formatMinutes(min: number | null | undefined): string {
  if (!min || min <= 0) return '0m'
  const h = Math.floor(min / 60)
  const m = Math.round(min % 60)
  return h > 0 ? `${h}h ${String(m).padStart(2, '0')}m` : `${m}m`
}

/** Today as yyyy-MM-dd in the viewer's time zone. */
export function today(): string {
  const d = new Date()
  return `${d.getFullYear()}-${String(d.getMonth() + 1).padStart(2, '0')}-${String(d.getDate()).padStart(2, '0')}`
}
