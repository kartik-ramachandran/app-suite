import { useState } from 'react'
import type { PersonaLens } from '../../data/personaLenses'
import api from '../../services/api'

/** Persona lenses suggested for what is being made. Shared by the image and video benches. */
export function useLensChoice() {
  const [lenses, setLenses] = useState<PersonaLens[]>([])
  const [selectedId, setSelectedId] = useState('default')
  const [loading, setLoading] = useState(false)

  const suggest = async (request: { intent: string; style: string; category: string }) => {
    setLoading(true)
    setLenses([])
    setSelectedId('default')
    try {
      const res = await api.post<{ personas: PersonaLens[] }>('/prompts/suggest-personas', request)
      setLenses(res.data.personas ?? [])
    } catch { /* silently fall through — user can still generate goals */ }
    finally { setLoading(false) }
  }

  return {
    lenses, selectedId, setSelectedId, loading, suggest,
    /** The chosen lens's system prompt, or null for the default assistant. */
    instruction: lenses.find(l => l.id === selectedId)?.systemPrompt ?? null,
  }
}

export type LensChoice = ReturnType<typeof useLensChoice>
