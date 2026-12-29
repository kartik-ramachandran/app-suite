import { useEffect, useMemo, useState } from 'react'
import api from '../../services/api'
import { getRecommendedPersonaLenses, type PersonaLens } from '../../data/personaLenses'
import type { Persona } from '../../types/persona'
import type { PromptForm } from './usePromptForm'

/** Who the prompt is written through: a saved persona, or a lens suggested for the intent. */
export function usePersonaChoice(form: PromptForm) {
  const { intent, style, category } = form
  const [personas, setPersonas] = useState<Persona[]>([])
  const [personaId, setPersonaId] = useState<number | null>(null)
  const [lensId, setLensId] = useState('default')
  const [aiLenses, setAiLenses] = useState<PersonaLens[]>([])
  const [loading, setLoading] = useState(false)

  useEffect(() => {
    api.get<Persona[]>('/personas')
      .then(r => setPersonas(r.data))
      .catch(err => console.error('Failed to fetch personas', err))
  }, [])

  // Local suggestions stand in until (or unless) the AI returns some.
  const localLenses = useMemo(() => getRecommendedPersonaLenses(intent), [intent])
  const lenses = aiLenses.length > 0 ? aiLenses : localLenses
  const lens = lenses.find(l => l.id === lensId) ?? localLenses.find(l => l.id === lensId) ?? null

  /** Use a saved persona; choosing none leaves the lens as it is. */
  const choosePersona = (id: number | null) => {
    setPersonaId(id)
    if (id) setLensId('default')
  }

  /** Use a lens ('default' for the plain assistant) instead of a saved persona. */
  const chooseLens = (id: string) => {
    setPersonaId(null)
    setLensId(id)
  }

  /** Forget the suggestions, which belonged to an intent that has since changed. */
  const resetLenses = () => {
    setAiLenses([])
    setLensId('default')
  }

  /** Ask the AI for lenses that fit the intent. Never fails: the local ones remain. */
  const suggestLenses = async () => {
    let offered: PersonaLens[]
    setLoading(true)
    try {
      const response = await api.post<{ personas: PersonaLens[] }>('/prompts/suggest-personas', {
        intent, style, category: category || undefined
      })
      offered = response.data.personas ?? []
      setAiLenses(offered)
    } catch (err) {
      console.warn('Falling back to local persona suggestions', err)
      offered = localLenses
      setAiLenses([])
    }
    if (lensId !== 'default' && !offered.some(l => l.id === lensId)) setLensId('default')
    setLoading(false)
  }

  return {
    personas,
    persona: personas.find(p => p.id === personaId) ?? null,
    personaId, choosePersona,
    lenses, lens, lensId, chooseLens, resetLenses, suggestLenses, loading,
    /** The lens's system prompt, sent only when no saved persona is chosen. */
    instruction: personaId ? null : lens?.systemPrompt ?? null,
  }
}

export type PersonaChoice = ReturnType<typeof usePersonaChoice>
