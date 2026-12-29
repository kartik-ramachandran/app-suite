import { useEffect } from 'react'
import api from '../../services/api'
import type { WizardStep } from './types'
import type { PromptFields } from './usePromptForm'

export interface StartingPoint {
  /** Id of the prompt being edited, or null when creating. */
  editId: string | null
  /** URI-encoded JSON of a sample prompt to start from. */
  sampleParam: string | null
  /** True when forking: the source prompt waits in localStorage. */
  isFork: boolean
}

interface StartingValues { name: string; content: string; category?: string }

/** The prompt in a `?sample=` link; throws when it is not valid. */
export function parseSample(param: string): StartingValues {
  const sample = JSON.parse(decodeURIComponent(param))
  return { name: sample.name || '', content: sample.content || '', category: sample.category || '' }
}

/** The prompt a "Fork" button left behind (single use), or null. */
export function takeFork(): StartingValues | null {
  const raw = localStorage.getItem('forkData')
  if (!raw) return null
  const fork = JSON.parse(raw)
  localStorage.removeItem('forkData')
  return { name: fork.name ? `${fork.name} (fork)` : '', content: fork.content || '' }
}

/** Fill the form from what the page was opened with: a prompt to edit, a sample or a fork. */
export function useStartingPrompt(
  fields: PromptFields,
  { editId, sampleParam, isFork }: StartingPoint,
  setStep: (step: WizardStep) => void,
  setError: (error: string | null) => void,
) {
  const { setName, setContent, setIntent, setCategory, setDifficulty } = fields

  useEffect(() => {
    if (!editId) return
    const load = async () => {
      try {
        const { data: prompt } = await api.get(`/prompts/${editId}`)
        setName(prompt.name)
        setContent(prompt.content)
        setIntent(prompt.content)
        setCategory(prompt.category || '')
        setDifficulty(prompt.difficulty || '')
        setStep(4)
      } catch {
        setError('Failed to load prompt for editing')
      }
    }
    void load()
  }, [editId, setName, setContent, setIntent, setCategory, setDifficulty, setStep, setError])

  useEffect(() => {
    if (!sampleParam) return
    try {
      const sample = parseSample(sampleParam)
      setName(sample.name)
      setContent(sample.content)
      setCategory(sample.category ?? '')
    } catch (err) {
      console.error('Failed to parse sample data', err)
    }
  }, [sampleParam, setName, setContent, setCategory])

  useEffect(() => {
    if (!isFork) return
    try {
      const fork = takeFork()
      if (!fork) return
      setName(fork.name)
      setContent(fork.content)
      setStep(3)
    } catch (err) {
      console.error('Failed to parse fork data', err)
    }
  }, [isFork, setName, setContent, setStep])
}
