import api from '../../services/api'

/** The browser's IANA zone, so "today" and "birthday in 2 days" are the user's own. */
const tz = (): string => { try { return Intl.DateTimeFormat().resolvedOptions().timeZone || 'UTC' } catch { return 'UTC' } }

export interface Person {
  id: number
  name: string
  emails: string[]
  phones: string[]
  company: string | null
  role: string | null
  notes: string | null
  tags: string[]
  birthday: string | null
  contactEveryDays: number | null
  lastContactedAt: string | null
  source: string
  createdAt: string
  updatedAt: string
  reconnectDue: boolean
  reconnectDueDate: string | null
  nextBirthday: string | null
  daysToBirthday: number | null
  turningAge: number | null
}

export interface PeopleList {
  items: Person[]
  tags: string[]
  counts: { total: number; reconnect: number; birthdays: number }
  /** Whether a photo of a card can be read (an AI provider is set up). */
  scanAvailable: boolean
}

export interface TimelineEntry {
  type: 'interaction' | 'meeting'
  id: number | null
  date: string
  kind: string
  title: string
  note: string | null
  /** A shared meeting's page in Meeting Manager, http://localhost:<port>/…, or null. */
  url: string | null
}

export interface PersonDetail { person: Person; timeline: TimelineEntry[] }

export interface PersonInput {
  name: string
  emails: string[]
  phones: string[]
  company: string | null
  role: string | null
  notes: string | null
  tags: string[]
  birthday: string | null
  contactEveryDays: number | null
  lastContactedAt: string | null
}

export interface ImportResult { created: number; linked: number; skipped: number; note: string | null }

/** What a business card says, from a photo scan (checked by the person before saving). */
export interface CardContact {
  name: string | null
  title: string | null
  company: string | null
  phone: string | null
  mobile: string | null
  email: string | null
  website: string | null
  address: string | null
}

export type InteractionKind = 'met' | 'call' | 'message' | 'email' | 'other'

export const listPeople = () => api.get<PeopleList>('/people', { params: { tz: tz() } }).then(r => r.data)
export const getPerson = (id: number) => api.get<PersonDetail>(`/people/${id}`, { params: { tz: tz() } }).then(r => r.data)
export const createPerson = (p: PersonInput) => api.post<Person>('/people', p, { params: { tz: tz() } }).then(r => r.data)
export const updatePerson = (id: number, p: PersonInput) => api.put<Person>(`/people/${id}`, p, { params: { tz: tz() } }).then(r => r.data)
export const deletePerson = (id: number) => api.delete(`/people/${id}`)
export const logInteraction = (id: number, body: { date: string; kind: InteractionKind; note: string }) =>
  api.post(`/people/${id}/interactions`, body, { params: { tz: tz() } })
export const deleteInteraction = (id: number, interactionId: number) => api.delete(`/people/${id}/interactions/${interactionId}`)
export const mergePeople = (keepId: number, ids: number[]) => api.post<Person>(`/people/${keepId}/merge`, { ids }).then(r => r.data)
export const importLifeManager = () => api.post<ImportResult>('/people/import/life-manager').then(r => r.data)
export const importVCard = (text: string) => api.post<ImportResult>('/people/import/vcard', { text }).then(r => r.data)
export const scanCard = (imageData: string) => api.post<CardContact>('/people/scan', { imageData }).then(r => r.data)
export const saveCard = (card: CardContact) =>
  api.post<{ status: 'created' | 'linked'; person: Person }>('/people/from-card', card, { params: { tz: tz() } }).then(r => r.data)
export const importMeetings = () => api.post<ImportResult>('/people/import/meetings', null, { params: { tz: tz() } }).then(r => r.data)
