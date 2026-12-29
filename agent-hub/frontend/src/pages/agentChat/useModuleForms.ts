import { useState } from 'react'
import type { PersonaLens } from '../../data/personaLenses'
import api from '../../services/api'
import { moduleFormMessage } from './chatText'

/** What the AI endpoints are told about the module a brief is for. */
interface GuideContext {
  personas: { style?: string; category?: string }
  goals: { style: string; category: string }
}

const PROMPT_CONTEXT: GuideContext = { personas: {}, goals: { style: 'professional', category: 'prompt' } }
const MEDIA_CONTEXT: GuideContext = {
  personas: { style: 'creative', category: 'media' },
  goals: { style: 'creative', category: 'media' },
}

/** The guided part of a module form: pick a persona lens, then goals, both suggested by the AI. */
function useGuide(context: GuideContext) {
  const [lenses, setLenses] = useState<PersonaLens[]>([])
  const [lensId, setLensId] = useState('default')
  const [loadingLenses, setLoadingLenses] = useState(false)
  const [goals, setGoals] = useState<string[]>([])
  const [selectedGoals, setSelectedGoals] = useState<string[]>([])
  const [loadingGoals, setLoadingGoals] = useState(false)

  const lens = lenses.find(l => l.id === lensId) ?? null

  const clearLenses = () => {
    setLenses([])
    setLensId('default')
  }
  const clearGoals = () => {
    setGoals([])
    setSelectedGoals([])
  }

  const suggestLenses = async (intent: string) => {
    if (!intent.trim()) return
    setLoadingLenses(true)
    clearLenses()
    try {
      const res = await api.post<{ personas: PersonaLens[] }>('/prompts/suggest-personas', { intent, ...context.personas })
      setLenses(res.data.personas ?? [])
    } catch { /* silently fall through */ }
    finally { setLoadingLenses(false) }
  }

  const suggestGoals = async (intent: string) => {
    setLoadingGoals(true)
    clearGoals()
    try {
      const res = await api.post<{ goals: string[] }>('/prompts/generate-suggestions', {
        intent, ...context.goals, personaInstruction: lens?.systemPrompt ?? null,
      })
      setGoals(res.data.goals ?? [])
    } catch { /* silently fall through */ }
    finally { setLoadingGoals(false) }
  }

  return {
    lenses, lensId, setLensId, lens, loadingLenses, suggestLenses, clearLenses,
    goals, selectedGoals, loadingGoals, suggestGoals, clearGoals,
    toggleGoal: (goal: string) => setSelectedGoals(prev => prev.includes(goal) ? prev.filter(g => g !== goal) : [...prev, goal]),
    reset: () => { clearLenses(); clearGoals() },
  }
}

export type Guide = ReturnType<typeof useGuide>

/** The starter forms shown in the chat: their text, and the guides of the Prompt and Media Studio ones. */
export function useModuleForms(send: (message: string) => Promise<void>) {
  const [texts, setTexts] = useState<Record<string, string>>({})
  const prompt = useGuide(PROMPT_CONTEXT)
  const media = useGuide(MEDIA_CONTEXT)

  const guideFor = (title: string): Guide | null =>
    title === 'Prompt' ? prompt : title === 'Media Studio' ? media : null

  /** Edit a form. Suggestions made for the old text no longer apply. */
  const setText = (title: string, value: string) => {
    setTexts(prev => ({ ...prev, [title]: value }))
    if (title === 'Prompt') prompt.clearLenses()
    if (title === 'Media Studio') media.reset()
  }

  const submit = (title: string) => {
    const value = texts[title]?.trim()
    if (!value) return
    const guide = guideFor(title)
    void send(moduleFormMessage(title, value, guide ? { lens: guide.lens, goals: guide.selectedGoals } : undefined))
    setTexts(prev => ({ ...prev, [title]: '' }))
    prompt.reset()
    media.reset()
  }

  /** Forget the suggestions of a form that was cancelled. */
  const cancel = (title: string) => {
    const guide = guideFor(title)
    if (guide) guide.reset()
    else prompt.clearLenses()
  }

  return { textOf: (title: string) => texts[title] ?? '', setText, guideFor, submit, cancel }
}

export type ModuleForms = ReturnType<typeof useModuleForms>
