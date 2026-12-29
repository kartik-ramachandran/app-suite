/** A persona as returned by GET /api/personas (fields beyond id/name are optional in list views). */
export interface Persona {
  id: number
  name: string
  systemPrompt: string
  description?: string
  tone?: string
  expertise?: string
  constraints?: string
  icon?: string
  category?: string
  exampleResponses?: string
  personalityTraits?: string
  communicationStyle?: string
  industryFocus?: string
  targetAudience?: string
  isTemplate?: boolean
  templateType?: string
  version?: number
  isPublic?: boolean
  usageCount?: number
  likeCount?: number
  createdAt?: string
  updatedAt?: string
}

/** The slim shape pickers need. */
export type PersonaSummary = Pick<Persona, 'id' | 'name' | 'icon'>
