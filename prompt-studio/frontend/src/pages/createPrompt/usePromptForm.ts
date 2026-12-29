import { useEffect, useState } from 'react'
import { useNavigate } from 'react-router-dom'
import { useTranslation } from 'react-i18next'
import api from '../../services/api'
import type { PromptStyle, WizardStep } from './types'
import { useStartingPrompt, type StartingPoint } from './useStartingPrompt'

const DRAFT_KEY = 'genprompt-draft'

interface PromptFormOptions extends StartingPoint {
  setStep: (step: WizardStep) => void
  setError: (error: string | null) => void
  showToast: (message: string) => void
}

function usePromptFields() {
  const [name, setName] = useState('')
  const [content, setContent] = useState('')
  const [category, setCategory] = useState('')
  const [difficulty, setDifficulty] = useState('')
  const [intent, setIntent] = useState('')
  return { name, setName, content, setContent, category, setCategory, difficulty, setDifficulty, intent, setIntent }
}

export type PromptFields = ReturnType<typeof usePromptFields>

/** The prompt being written: its fields and style, and saving it. */
export function usePromptForm({ setStep, setError, showToast, ...start }: PromptFormOptions) {
  const { t } = useTranslation()
  const navigate = useNavigate()
  const fields = usePromptFields()
  const { name, content, category, difficulty } = fields
  const [style, setStyleState] = useState<PromptStyle>('professional')
  /** True while `style` is the AI's pick rather than the user's. */
  const [styleIsSuggested, setStyleIsSuggested] = useState(false)
  const { editId } = start

  useStartingPrompt(fields, start, setStep, setError)

  const setStyle = (value: PromptStyle) => {
    setStyleState(value)
    setStyleIsSuggested(false)
  }
  const suggestStyle = (value: PromptStyle) => {
    setStyleState(value)
    setStyleIsSuggested(true)
  }

  const save = async () => {
    if (!name.trim() || !content.trim()) {
      setError('Name and content are required')
      return
    }
    try {
      const body = { name, content, category, difficulty: difficulty || null }
      if (editId) {
        await api.put(`/prompts/${editId}`, { id: editId, ...body })
        showToast(t('createPrompt.successUpdated'))
      } else {
        await api.post('/prompts', body)
        showToast(t('createPrompt.successSaved'))
        localStorage.removeItem(DRAFT_KEY)
      }
      setTimeout(() => navigate('/dashboard'), 500)
    } catch {
      setError('Failed to save prompt')
    }
  }

  return { ...fields, style, setStyle, suggestStyle, styleIsSuggested, save }
}

export type PromptForm = ReturnType<typeof usePromptForm>

/** Keep a draft of a new prompt in localStorage, starting each create session clean. */
export function usePromptDraft(draft: Record<string, unknown>, editId: string | null, sampleParam: string | null) {
  const json = JSON.stringify(draft)

  useEffect(() => {
    if (editId) return
    const timer = setTimeout(() => localStorage.setItem(DRAFT_KEY, json), 1000)
    return () => clearTimeout(timer)
  }, [json, editId])

  useEffect(() => {
    if (!editId && !sampleParam) localStorage.removeItem(DRAFT_KEY)
  }, [editId, sampleParam])
}
