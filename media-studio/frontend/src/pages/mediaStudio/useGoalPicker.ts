import { useState } from 'react'
import api from '../../services/api'

interface GoalRequest {
  intent: string
  style: string
  category: string
  personaInstruction?: string | null
}

/** AI-suggested goals for one bench: the list, the ticked ones, extra context and the dialog showing them. */
export function useGoalPicker(showToast: (message: string) => void) {
  const [suggestions, setSuggestions] = useState<string[]>([])
  const [selected, setSelected] = useState<string[]>([])
  const [additionalContext, setAdditionalContext] = useState('')
  const [loading, setLoading] = useState(false)
  const [isOpen, setIsOpen] = useState(false)

  /** Fetch fresh goals and open the dialog on them. */
  const suggest = async (request: GoalRequest) => {
    setLoading(true)
    setSuggestions([])
    setSelected([])
    try {
      const res = await api.post<{ goals: string[]; suggestedStyle: string }>('/prompts/generate-suggestions', request)
      setSuggestions(res.data.goals)
      setIsOpen(true)
    } catch {
      showToast('Failed to get suggestions')
    } finally {
      setLoading(false)
    }
  }

  return {
    suggestions, selected, additionalContext, setAdditionalContext, loading, isOpen, setIsOpen, suggest,
    toggle: (goal: string) => setSelected(prev => prev.includes(goal) ? prev.filter(g => g !== goal) : [...prev, goal]),
    removeAt: (index: number) => setSelected(prev => prev.filter((_, i) => i !== index)),
  }
}

export type GoalPicker = ReturnType<typeof useGoalPicker>
