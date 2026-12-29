import { useState } from 'react'
import api from '../../services/api'
import type { Skill } from '../../data/skills'
import { composeContext, getApiErrorMessage } from './promptTools'
import type { PromptStyle, PromptingMode, WizardStep } from './types'
import type { PersonaChoice } from './usePersonaChoice'
import type { PromptForm } from './usePromptForm'
import type { PromptHistory } from './usePromptHistory'

interface GenerationOptions {
  form: PromptForm
  persona: PersonaChoice
  history: PromptHistory
  skill: Skill | null
  setStep: (step: WizardStep) => void
  setError: (error: string | null) => void
}

/** The goals step: AI-suggested goals (or refinements), the selection, and generating the prompt from them. */
export function usePromptGeneration({ form, persona, history, skill, setStep, setError }: GenerationOptions) {
  const { intent, content, style, category } = form
  const [mode, setMode] = useState<PromptingMode>('intent')
  const [suggestions, setSuggestions] = useState<string[]>([])
  const [newCount, setNewCount] = useState(0)
  const [selectedGoals, setSelectedGoals] = useState<string[]>([])
  const [additionalContext, setAdditionalContext] = useState('')
  const [loadingSuggestions, setLoadingSuggestions] = useState(false)
  const [generating, setGenerating] = useState(false)
  /** True while the suggestions are refinements of an existing prompt. */
  const [isRefining, setIsRefining] = useState(false)

  const clearSelection = () => {
    setSelectedGoals([])
    setAdditionalContext('')
  }

  const toggleGoal = (goal: string) =>
    setSelectedGoals(prev => prev.includes(goal) ? prev.filter(g => g !== goal) : [...prev, goal])

  /** Suggest goals for the intent; `keep` adds to the list instead of starting over. */
  const suggestGoals = async (keep = false) => {
    if (!intent.trim()) {
      setError('Please describe your intent first')
      return
    }
    try {
      setIsRefining(false)
      setLoadingSuggestions(true)
      if (!keep) {
        setSuggestions([])
        clearSelection()
        setNewCount(0)
      }
      const response = await api.post<{ goals: string[]; suggestedStyle: string }>('/prompts/generate-suggestions', {
        intent,
        style,
        category: category || undefined,
        mode,
        personaId: persona.personaId,
        personaInstruction: persona.instruction
      })
      const goals = response.data.goals ?? []
      if (keep) {
        const added = goals.filter(g => !suggestions.includes(g))
        setNewCount(added.length)
        setSuggestions(prev => [...prev, ...added])
      } else {
        setSuggestions(goals)
        if (response.data.suggestedStyle) form.suggestStyle(response.data.suggestedStyle as PromptStyle)
      }
      setStep(3)
      setError(null)
    } catch (err) {
      setError(getApiErrorMessage(err, 'Failed to generate suggestions'))
    } finally {
      setLoadingSuggestions(false)
    }
  }

  /** Suggest refinements of the current prompt. */
  const suggestRefinements = async () => {
    if (!content.trim()) {
      setError('Please generate a prompt first before refining')
      return
    }
    try {
      setIsRefining(true)
      setLoadingSuggestions(true)
      setSuggestions([])
      clearSelection()
      const response = await api.post<string[]>('/prompts/generate-refinements', { currentPrompt: content })
      setSuggestions(response.data)
      setStep(3)
      setError(null)
    } catch (err) {
      setError(getApiErrorMessage(err, 'Failed to generate refinements'))
    } finally {
      setLoadingSuggestions(false)
    }
  }

  const suggestMore = () => isRefining ? suggestRefinements() : suggestGoals(true)

  /** Write (or refine) the prompt from the selected goals. */
  const generate = async () => {
    if (selectedGoals.length === 0) {
      setError('Please select at least one goal')
      return
    }
    try {
      setGenerating(true)
      const through = { style, personaId: persona.personaId, personaInstruction: persona.instruction }
      const response = isRefining
        ? await api.post<{ prompt: string }>('/prompts/refine-prompt', {
            currentPrompt: content,
            selectedRefinements: selectedGoals,
            additionalContext: composeContext(additionalContext, null),
            ...through
          })
        : await api.post<{ prompt: string }>('/prompts/generate-prompt', {
            intent,
            selectedGoals,
            additionalContext: composeContext(additionalContext, skill),
            ...through
          })
      form.setContent(response.data.prompt)
      history.add({
        content: response.data.prompt,
        type: isRefining ? 'refined' : 'generated',
        style,
        intent: intent || undefined,
        selectedGoals: [...selectedGoals],
      })
      clearSelection()
      setError(null)
      setStep(4)
    } catch (err) {
      setError(getApiErrorMessage(err, isRefining ? 'Failed to refine prompt' : 'Failed to generate prompt'))
    } finally {
      setGenerating(false)
    }
  }

  return {
    mode, setMode, suggestions, newCount, selectedGoals, toggleGoal, additionalContext, setAdditionalContext,
    loadingSuggestions, generating, isRefining, suggestGoals, suggestRefinements, suggestMore, generate,
  }
}

export type PromptGeneration = ReturnType<typeof usePromptGeneration>
