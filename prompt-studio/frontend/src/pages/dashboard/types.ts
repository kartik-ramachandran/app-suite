// Shapes the dashboard reads from /api/prompts, /api/collections and the prompt-ops endpoints.

export interface Prompt {
  id: number
  name: string
  content: string
  category: string
  createdAt: string
  updatedAt: string
  description?: string
  isActive?: boolean
  isPublic?: boolean
  isTemplate?: boolean
  approvalStatus?: string
  requiresApproval?: boolean
  currentVersion?: number
  approvedAt?: string
}

export interface PromptVersion {
  versionNumber: number
  status?: string
  createdAt: string
  changeNote?: string
}

export interface PromptAuditEvent {
  eventType: string
  createdAt: string
  detailsJson?: string
}

export interface TopPromptPerformer {
  id: string
  name: string
  category?: string
  executionCount?: number
  averageScore?: number
}

export interface PromptCollection {
  id: string
  name: string
  emoji?: string
}

/** An AI-suggested persona "lens" for the quick-generate wizard. */
export interface PersonaLens {
  id: string
  title: string
  category: string
  description: string
  systemPrompt: string
}

/** A prompt parsed from an import file, before it is saved. */
export interface ImportedPrompt {
  name: string
  content: string
  category?: string
}

export type QuickFilter = 'all' | 'favorites' | 'recent' | 'shared'
export type SuggestionMode = 'Intent' | 'Goals'
export type WizardStep = 1 | 2 | 3
