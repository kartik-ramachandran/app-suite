import { useState } from 'react'
import api from '../../services/api'
import { REFINEMENT_CATEGORIES } from '../../data/refinementCategories'
import { getApiErrorMessage } from './promptTools'
import type { PromptForm } from './usePromptForm'
import type { PromptHistory } from './usePromptHistory'

/** One-click and custom refinements of the prompt, reviewed as a diff. */
export function useQuickRefine(form: PromptForm, history: PromptHistory, setError: (error: string | null) => void) {
  const { content, style, intent } = form
  /** The preset id being applied, 'custom', or null. */
  const [refining, setRefining] = useState<string | null>(null)
  const [customInstruction, setCustomInstruction] = useState('')
  const [showDiff, setShowDiff] = useState(false)
  const [previousContent, setPreviousContent] = useState('')

  const refine = async (type: string, instruction: string, failure: string) => {
    try {
      setRefining(type)
      setPreviousContent(content)
      const response = await api.post<{ prompt: string }>('/prompts/quick-refine', {
        currentPrompt: content, refinementType: type, instruction, style
      })
      form.setContent(response.data.prompt)
      history.add({ content: response.data.prompt, type: 'refined', style, intent: intent || undefined })
      setShowDiff(true)
      setError(null)
      return true
    } catch (err) {
      setError(getApiErrorMessage(err, failure))
      return false
    } finally {
      setRefining(null)
    }
  }

  const applyPreset = async (presetId: string) => {
    const preset = REFINEMENT_CATEGORIES.flatMap(c => c.presets).find(p => p.id === presetId)
    if (!content.trim() || !preset) return
    await refine(presetId, preset.instruction, `Failed to apply "${preset.label}" refinement`)
  }

  const applyCustom = async () => {
    if (!content.trim() || !customInstruction.trim()) return
    if (await refine('custom', customInstruction, 'Failed to apply custom refinement')) setCustomInstruction('')
  }

  const closeDiff = () => {
    setShowDiff(false)
    setPreviousContent('')
  }

  /** Put back the prompt from before the last refinement. */
  const revert = () => {
    if (previousContent) {
      form.setContent(previousContent)
      history.dropLast()
    }
    closeDiff()
  }

  return { refining, customInstruction, setCustomInstruction, applyPreset, applyCustom, showDiff, previousContent, closeDiff, revert }
}

export type QuickRefine = ReturnType<typeof useQuickRefine>
