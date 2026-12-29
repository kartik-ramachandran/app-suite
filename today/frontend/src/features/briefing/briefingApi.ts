import api from '../../services/api'

export type Tone = 'overdue' | 'today' | 'soon' | 'later'

export interface BriefingItem {
  title: string
  detail: string | null
  when: string | null
  tone: Tone | null
  /** The app that owns the item (its slug) and its name. */
  app: string
  appTitle: string
  /** A page of that app, http://localhost:<port>/…; null when its address isn't known. */
  url: string | null
}

export type SectionKey = 'due' | 'calendar' | 'followups' | 'plants' | 'people' | 'activity'

export interface BriefingSection {
  key: SectionKey
  title: string
  status: 'ok' | 'missing' | 'unavailable'
  count: number
  items: BriefingItem[]
  notes: string[]
}

export interface Briefing {
  date: string
  timeZone: string
  total: number
  headline: string
  sections: BriefingSection[]
  summary: string | null
  showSummary: boolean
  aiAvailable: boolean
}

export interface BriefingSettings {
  enabled: boolean
  sendAt: string
  timeZone: string
  showSummary: boolean
  lastSentDate?: string | null
}

export interface PendingNotification { id: number; day: string; headline: string; createdAt: string }

/** The browser's IANA zone, e.g. "Pacific/Auckland"; UTC if the browser won't say. */
export function browserTimeZone(): string {
  try { return Intl.DateTimeFormat().resolvedOptions().timeZone || 'UTC' } catch { return 'UTC' }
}

export const getBriefing = (tz = browserTimeZone()) => api.get<Briefing>('/briefing', { params: { tz } }).then(r => r.data)
export const requestSummary = (refresh = false, tz = browserTimeZone()) =>
  api.post<{ summary: string; cached: boolean }>('/briefing/summary', { tz, refresh }).then(r => r.data)
export const getBriefingSettings = () => api.get<BriefingSettings>('/briefing/settings').then(r => r.data)
export const saveBriefingSettings = (s: BriefingSettings) => api.put<BriefingSettings>('/briefing/settings', s).then(r => r.data)
export const getPendingNotification = () =>
  api.get<PendingNotification | ''>('/briefing/notifications/pending').then(r => (r.status === 204 || !r.data ? null : r.data))
export const markNotificationSeen = (id: number) => api.post(`/briefing/notifications/${id}/seen`)
