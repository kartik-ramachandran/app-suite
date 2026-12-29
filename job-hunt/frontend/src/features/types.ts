export const STATUSES = ['saved', 'applied', 'interviewing', 'offer', 'rejected', 'withdrawn'] as const
export type JobStatus = typeof STATUSES[number]

export const STATUS_LABEL: Record<JobStatus, string> = {
  saved: 'Saved', applied: 'Applied', interviewing: 'Interviewing', offer: 'Offer', rejected: 'Rejected', withdrawn: 'Withdrawn',
}

export interface Cv { id: number; title: string; body: string; sourceName?: string | null; createdAt: string; updatedAt: string }
export interface JobAd { id: number; title: string; company?: string | null; url?: string | null; body: string; createdAt: string }

export interface Application {
  id: number
  company: string
  role: string
  adUrl?: string | null
  adId?: number | null
  status: JobStatus
  appliedDate?: string | null
  followUpDate?: string | null
  interviewDate?: string | null
  contacts?: string | null
  notes?: string | null
  cvId?: number | null
  tailoringId?: number | null
  createdAt: string
  updatedAt: string
}

export type ApplicationDraft = Omit<Application, 'id' | 'createdAt' | 'updatedAt'>

export interface CvSection { heading: string; body: string }
export interface ClaimFlag { where: 'cv' | 'letter'; kind: 'name' | 'date' | 'number'; text: string; message: string }

export interface Tailoring {
  id: number
  cvId?: number | null
  adId?: number | null
  title: string
  createdAt: string
  originalText: string
  sections: CvSection[]
  changes: { what: string; why: string }[]
  unsupportedClaims: string[]
  coverLetter: string
  flags: ClaimFlag[]
  tailoredText: string
}

export interface TailoringSummary { id: number; cvId?: number | null; adId?: number | null; title: string; createdAt: string; flagCount: number }

export interface StarPart { present: boolean; note: string }
export interface AnswerFeedback {
  situation: StarPart; task: StarPart; action: StarPart; result: StarPart
  specifics: string; length: string; relevance: string; overall: string; strongerAnswer: string
}
export interface PracticeAttempt { answer: string; words: number; feedback: AnswerFeedback; at: string }
export interface PracticeQuestion { category: 'behavioural' | 'technical' | 'motivation'; question: string; why: string; attempts: PracticeAttempt[] }
export interface PracticeSession { id: number; applicationId: number; createdAt: string; updatedAt: string; questions: PracticeQuestion[] }

/** What works on this computer (GET /job-hunt/status). */
export interface Capabilities { ai: boolean; voice: boolean; pdf: boolean; aiMessage: string; voiceMessage: string }
