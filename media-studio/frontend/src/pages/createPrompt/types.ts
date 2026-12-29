// Shapes shared by the prompt builder's steps and hooks.

export type PromptStyle = 'professional' | 'creative' | 'technical' | 'conversational' | 'persuasive'
/** 1 describe, 2 persona, 3 goals, 4 prompt. */
export type WizardStep = 1 | 2 | 3 | 4
export type PromptingMode = 'intent' | 'goal'
/** The dialogs opened from the prompt step; one at a time. */
export type PromptDialog = 'variants' | 'variables' | 'share' | 'run' | 'templates'

export interface GenerationHistoryItem {
  id: string
  content: string
  timestamp: Date
  type: 'generated' | 'refined'
  style: string
  intent?: string
  selectedGoals?: string[]
}

export const PROMPT_STYLES: { value: PromptStyle; label: string; description: string }[] = [
  { value: 'professional', label: 'Professional', description: 'Formal, business-appropriate tone' },
  { value: 'creative', label: 'Creative', description: 'Imaginative, expressive language' },
  { value: 'technical', label: 'Technical', description: 'Precise, detailed, technical focus' },
  { value: 'conversational', label: 'Conversational', description: 'Friendly, natural dialogue style' },
  { value: 'persuasive', label: 'Persuasive', description: 'Compelling, action-oriented tone' }
]
