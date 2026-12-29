import { useCallback, useState } from 'react'
import api from '../../services/api'
import type { PersonaLens, Prompt, SuggestionMode, WizardStep } from './types'

interface WizardOptions {
  prompts: Prompt[]
  showToast: (message: string) => void
  /** Called after a create/update succeeds. */
  onSaved: () => void
}

/** State and actions for the dashboard's 3-step quick-generate / edit wizard. */
export function usePromptWizard({ prompts, showToast, onSaved }: WizardOptions) {
  const [name, setName] = useState('')
  const [category, setCategory] = useState('')
  const [intent, setIntent] = useState('')
  const [style, setStyle] = useState('Professional')
  const [suggestionMode, setSuggestionMode] = useState<SuggestionMode>('Intent')
  const [files, setFiles] = useState<File[]>([])
  const [step, setStep] = useState<WizardStep>(1)
  const [personaLenses, setPersonaLenses] = useState<PersonaLens[]>([])
  const [selectedPersonaId, setSelectedPersonaId] = useState<string>('default')
  const [goals, setGoals] = useState<string[]>([])
  const [selectedGoals, setSelectedGoals] = useState<string[]>([])
  const [additionalContext, setAdditionalContext] = useState('')
  const [generatedContent, setGeneratedContent] = useState('')
  const [editingPromptId, setEditingPromptId] = useState<number | null>(null)
  const [loadingSuggestions, setLoadingSuggestions] = useState(false)
  const [generatingPrompt, setGeneratingPrompt] = useState(false)

  const reset = () => {
    setEditingPromptId(null)
    setStep(1)
    setName('')
    setCategory('')
    setIntent('')
    setStyle('Professional')
    setSuggestionMode('Intent')
    setFiles([])
    setPersonaLenses([])
    setSelectedPersonaId('default')
    setGoals([])
    setSelectedGoals([])
    setAdditionalContext('')
    setGeneratedContent('')
  }

  /** Load an existing prompt into the wizard for editing. */
  const startEditing = (prompt: Prompt) => {
    setEditingPromptId(prompt.id)
    setName(prompt.name)
    setCategory(prompt.category || '')
    setIntent(prompt.content)
    setGeneratedContent(prompt.content)
    setGoals([])
    setSelectedGoals([])
    setAdditionalContext('')
    setFiles([])
    setPersonaLenses([])
    setSelectedPersonaId('default')
    setStep(1)
  }

  const generateSuggestions = useCallback(async () => {
    if (!intent.trim() || loadingSuggestions) return
    try {
      setLoadingSuggestions(true)
      setPersonaLenses([])
      setSelectedPersonaId('default')
      const [goalsRes, personasRes] = await Promise.allSettled([
        api.post<{ goals: string[]; suggestedStyle: string }>('/prompts/generate-suggestions', {
          intent,
          style: style.toLowerCase(),
          category: category || undefined,
          mode: suggestionMode.toLowerCase()
        }),
        api.post<{ personas: PersonaLens[] }>('/prompts/suggest-personas', {
          intent,
          style: style.toLowerCase(),
          category: category || undefined
        })
      ])
      if (goalsRes.status === 'fulfilled') {
        setGoals(goalsRes.value.data.goals ?? [])
      } else {
        showToast('Failed to generate suggestions. Please try again.')
        return
      }
      if (personasRes.status === 'fulfilled') {
        setPersonaLenses(personasRes.value.data.personas ?? [])
      }
      setSelectedGoals([])
      setAdditionalContext('')
      setStep(2)
    } finally {
      setLoadingSuggestions(false)
    }
  }, [intent, style, category, suggestionMode, loadingSuggestions, showToast])

  const generatePrompt = async () => {
    if (!selectedGoals.length || generatingPrompt) return
    try {
      setGeneratingPrompt(true)
      const selectedLens = personaLenses.find(p => p.id === selectedPersonaId)
      const response = await api.post<{ prompt: string }>('/prompts/generate-prompt', {
        intent,
        selectedGoals,
        additionalContext: additionalContext.trim() || null,
        style: style.toLowerCase(),
        personaId: null,
        personaInstruction: selectedLens?.systemPrompt || null
      })
      setGeneratedContent(response.data.prompt)
      setStep(3)
    } catch {
      showToast('Failed to generate prompt. Please try again.')
    } finally {
      setGeneratingPrompt(false)
    }
  }

  const save = async () => {
    if (!name.trim() || !generatedContent.trim()) {
      showToast('Name and content are required')
      return
    }
    try {
      if (editingPromptId !== null) {
        const existingPrompt = prompts.find(prompt => prompt.id === editingPromptId)
        await api.put(`/prompts/${editingPromptId}`, {
          id: editingPromptId,
          name,
          content: generatedContent,
          category: category || undefined,
          description: existingPrompt?.description,
          isActive: existingPrompt?.isActive ?? true,
          isTemplate: existingPrompt?.isTemplate ?? false,
          isPublic: existingPrompt?.isPublic ?? false
        })
        showToast('Prompt updated!')
      } else {
        await api.post('/prompts', {
          name,
          content: generatedContent,
          category: category || undefined
        })
        showToast('Prompt saved!')
      }
      onSaved()
      reset()
    } catch {
      showToast('Failed to save prompt')
    }
  }

  const addFiles = (incoming: File[]) => {
    const room = 5 - files.length
    setFiles(prev => [...prev, ...incoming.slice(0, room)].slice(0, 5))
  }

  const toggleGoal = (goal: string) =>
    setSelectedGoals(prev => prev.includes(goal) ? prev.filter(g => g !== goal) : [...prev, goal])

  return {
    name, setName, category, setCategory, intent, setIntent, style, setStyle,
    suggestionMode, setSuggestionMode, files, addFiles, removeFile: (index: number) => setFiles(prev => prev.filter((_, i) => i !== index)),
    step, setStep, personaLenses, selectedPersonaId, setSelectedPersonaId,
    goals, selectedGoals, toggleGoal, additionalContext, setAdditionalContext,
    generatedContent, setGeneratedContent, editingPromptId, isEditing: editingPromptId !== null,
    loadingSuggestions, generatingPrompt,
    reset, startEditing, generateSuggestions, generatePrompt, save,
  }
}

export type PromptWizard = ReturnType<typeof usePromptWizard>
