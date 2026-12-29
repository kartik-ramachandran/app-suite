import { useState } from 'react'
import api from '../../services/api'
import type { PromptStyle } from '../createPrompt/types'
import { REFINEMENT_CATEGORIES } from './options'

/** What a refinement works on: the current text and where the refined one goes. */
export interface Draft {
  text: string
  setText: (text: string) => void
}

/** Things done to a finished draft on any bench: refine, copy and save to the library. */
export function useDraftTools(style: PromptStyle, showToast: (message: string) => void) {
  /** The preset id being applied, 'custom', or null. */
  const [refining, setRefining] = useState<string | null>(null)
  const [saving, setSaving] = useState(false)

  const refine = async (draft: Draft, type: string, instruction: string, done: string) => {
    if (!draft.text.trim() || !instruction.trim()) return false
    setRefining(type)
    try {
      const r = await api.post<{ prompt: string }>('/prompts/quick-refine', {
        currentPrompt: draft.text, refinementType: type, instruction, style
      })
      draft.setText(r.data.prompt)
      showToast(done)
      return true
    } catch {
      showToast('Refinement failed')
      return false
    } finally {
      setRefining(null)
    }
  }

  const applyPreset = async (draft: Draft, presetId: string) => {
    const preset = REFINEMENT_CATEGORIES.flatMap(c => c.presets).find(p => p.id === presetId)
    if (preset) await refine(draft, presetId, preset.instruction, `"${preset.label}" applied!`)
  }

  /** Apply a typed instruction; resolves to whether it worked. */
  const applyCustom = (draft: Draft, instruction: string) =>
    refine(draft, 'custom', instruction, 'Custom refinement applied!')

  const copy = (text: string) => {
    void navigator.clipboard.writeText(text)
    showToast('Copied to clipboard!')
  }

  const save = async (content: string, category: string, name: string) => {
    if (saving) return
    setSaving(true)
    try {
      await api.post('/prompts', { name: name.slice(0, 100), content, category, isPublic: false })
      showToast('Saved to your library!')
    } catch {
      showToast('Failed to save — please try again')
    } finally {
      setSaving(false)
    }
  }

  return { refining, applyPreset, applyCustom, copy, saving, save }
}

export type DraftTools = ReturnType<typeof useDraftTools>
