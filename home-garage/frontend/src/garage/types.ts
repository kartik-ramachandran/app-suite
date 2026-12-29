export interface DueItem { kind: 'registration' | 'inspection' | 'insurance' | 'service'; label: string; date: string; daysAway: number }

export interface Vehicle {
  id: number
  name: string | null
  make: string | null
  model: string | null
  year: number | null
  plate: string | null
  vin: string | null
  distanceUnit: 'km' | 'mi'
  registrationExpiry: string | null
  inspectionExpiry: string | null
  insuranceRenewal: string | null
  insurer: string | null
  serviceEveryMonths: number | null
  serviceEveryDistance: number | null
  notes: string | null
  latestOdometer: number | null
  lastServiceDate: string | null
  nextService: { dueDate: string | null; dueOdometer: number | null; by: 'time' | 'distance' | null; estimated: boolean }
  dueItems: DueItem[]
}

export interface ServiceRecord {
  id: number
  vehicleId: number
  serviceDate: string | null
  odometer: number | null
  workDone: string | null
  cost: number | null
  currency: string | null
  garage: string | null
  imageUrl: string | null
}

export interface OdometerReading { id: number; vehicleId: number; readingDate: string | null; odometer: number | null }

export interface VehicleDetail { vehicle: Vehicle; services: ServiceRecord[]; readings: OdometerReading[] }

export interface MaintenanceTask {
  id: number
  name: string | null
  everyMonths: number | null
  lastDone: string | null
  nextDue: string | null
  notes: string | null
  daysAway: number | null
  overdue: boolean
  history: { id: number; taskId: number; doneOn: string | null; notes: string | null }[]
}

export interface TaskSuggestion { name: string; everyMonths: number; notes: string }

/** What a photographed document says; only a suggestion until the user saves. */
export interface DocumentScan {
  documentType: 'registration' | 'inspection' | 'insurance' | 'service' | 'other'
  plate: string | null
  make: string | null
  model: string | null
  year: number | null
  vin: string | null
  registrationExpiry: string | null
  inspectionExpiry: string | null
  insuranceRenewal: string | null
  insurer: string | null
  serviceDate: string | null
  odometer: number | null
  workDone: string | null
  cost: number | null
  currency: string | null
  garage: string | null
}

export function vehicleName(v: Pick<Vehicle, 'name' | 'make' | 'model' | 'year'>): string {
  return v.name || [v.year, v.make, v.model].filter(Boolean).join(' ') || 'Vehicle'
}
