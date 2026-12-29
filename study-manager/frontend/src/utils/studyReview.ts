import { studyStyleById } from '../data/studyStyles'
import type { StudyDoc } from '../components/StudyRender'
import { toRecords } from './looseJson'

export interface ReviewItemState { e: number; i: number; r: number; due: string }
export interface ReviewState { items: Record<string, ReviewItemState> }

export interface ReviewItem { key: string; front: string; options?: string[]; back: string }

const S = (v: unknown): string => (typeof v === 'string' ? v : v == null ? '' : String(v))

// Spaced-repetition review for flashcard and quiz docs; the component is components/StudyReview.tsx.

/** Extract the reviewable Q/A pairs from a doc (flashcards + all worksheet styles). */
export const reviewableItems = (doc: StudyDoc): ReviewItem[] => {
  const arch = studyStyleById(doc.styleId)?.archetype
  const data = doc.data ?? {}
  if (arch === 'cards') {
    return (Array.isArray(data.cards) ? data.cards : [])
      .map((raw: unknown, i: number): ReviewItem => {
        const c = toRecords([raw])[0] ?? {}
        return { key: String(i), front: S(c.front), back: S(c.back) }
      })
      .filter(c => c.front && c.back)
  }
  if (arch === 'worksheet') {
    return (Array.isArray(data.questions) ? data.questions : [])
      .map((raw: unknown, i: number): ReviewItem => {
        const q = toRecords([raw])[0] ?? {}
        return {
          key: String(i),
          front: S(q.q),
          options: Array.isArray(q.options) ? q.options.map(S).filter(Boolean) : undefined,
          back: S(q.answer) + (q.explain ? ` — ${S(q.explain)}` : ''),
        }
      })
      .filter(c => c.front && c.back)
  }
  return []
}

export const dueCount = (items: ReviewItem[], state: ReviewState | undefined): number => {
  const now = Date.now()
  return items.filter(it => {
    const s = state?.items?.[it.key]
    return !s || Date.parse(s.due) <= now
  }).length
}

