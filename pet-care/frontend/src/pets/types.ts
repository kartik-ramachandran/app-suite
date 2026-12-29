export interface PetDue { kind: 'treatment' | 'medication' | 'checkup'; id: number; title: string; date: string; daysAway: number }

export interface Pet {
  id: number
  name: string | null
  species: string | null
  breed: string | null
  sex: string | null
  birthDate: string | null
  microchip: string | null
  vetClinic: string | null
  vetPhone: string | null
  insurancePolicy: string | null
  notes: string | null
  age: { years: number; months: number } | null
  imageUrl: string | null
  dueItems: PetDue[]
}

export type TreatmentKind = 'vaccine' | 'flea' | 'worming' | 'other'
export type IntervalUnit = 'days' | 'weeks' | 'months' | 'years'

export interface Treatment {
  id: number
  petId: number
  kind: TreatmentKind
  name: string | null
  dateGiven: string | null
  intervalValue: number | null
  intervalUnit: IntervalUnit | null
  nextDue: string | null
  notes: string | null
}

export interface Visit {
  id: number
  petId: number
  visitDate: string | null
  reason: string | null
  diagnosis: string | null
  cost: number | null
  currency: string | null
  notes: string | null
  imageUrl: string | null
}

export type MedSchedule = 'daily' | 'twice-daily' | 'every-n-days' | 'custom'

export interface Medication {
  id: number
  petId: number
  name: string | null
  dose: string | null
  schedule: MedSchedule
  everyDays: number | null
  times: string | null
  startDate: string | null
  endDate: string | null
  notes: string | null
  doses: { id: number; medicationId: number; givenAt: string | null }[]
}

export interface Weight { id: number; petId: number; weighedOn: string | null; weight: number | null; unit: 'kg' | 'lb' | null }

export interface PetDetail { pet: Pet; treatments: Treatment[]; visits: Visit[]; medications: Medication[]; weights: Weight[] }

export interface VetRecordScan {
  visitDate: string | null
  reason: string | null
  diagnosis: string | null
  cost: number | null
  currency: string | null
  clinic: string | null
  notes: string | null
  treatments: { name: string; kind: TreatmentKind; dateGiven: string | null; nextDue: string | null }[]
}

export const KIND_LABEL: Record<TreatmentKind, string> = { vaccine: 'Vaccination', flea: 'Flea treatment', worming: 'Worming', other: 'Other treatment' }
