import { useState } from 'react'
import api from '../../services/api'
import type { ImagePromptSettings, VideoScriptSettings } from './options'
import { useGoalPicker } from './useGoalPicker'
import type { LensChoice } from './useLensChoice'

type ShowToast = (message: string) => void

/** What every bench has: its draft, whether it is being written, its goals and a refinement note. */
function useBench(showToast: ShowToast) {
  const [output, setOutput] = useState('')
  const [generating, setGenerating] = useState(false)
  const [customRefinement, setCustomRefinement] = useState('')
  const goals = useGoalPicker(showToast)

  /** Run one generation request, reporting the outcome in a toast. */
  const generateWith = async (request: () => Promise<string>, done: string, failed: string) => {
    setGenerating(true)
    try {
      setOutput(await request())
      showToast(done)
    } catch (error) {
      showToast(failed)
      console.error(error)
    } finally {
      setGenerating(false)
    }
  }

  return { output, setOutput, generating, generateWith, goals, customRefinement, setCustomRefinement }
}

/** Image prompts: settings → persona → goals → prompt. */
export function useImageBench(lens: LensChoice, showToast: ShowToast) {
  const bench = useBench(showToast)
  const { goals } = bench
  const [settings, setSettings] = useState<ImagePromptSettings>({
    platform: 'dalle3', subject: '', style: 'photorealistic',
    aspectRatio: '1:1', lighting: '', cameraAngle: '', mood: '', details: ''
  })
  const request = { intent: `Create an image: ${settings.subject}`, style: 'creative', category: 'image generation' }

  /** Run the action if there is a subject to work from. */
  const withSubject = async (action: () => Promise<void>) => {
    if (settings.subject.trim()) await action()
    else showToast('Please describe what you want to generate')
  }

  return {
    ...bench,
    settings,
    update: (patch: Partial<ImagePromptSettings>) => setSettings({ ...settings, ...patch }),
    choosePersona: () => withSubject(() => lens.suggest(request)),
    suggestGoals: () => withSubject(() => goals.suggest({ ...request, personaInstruction: lens.instruction })),
    generate: () => withSubject(() => bench.generateWith(async () => {
      const response = await api.post<{ prompt: string }>('/media/image-prompt', {
        ...settings, selectedGoals: goals.selected, additionalContext: goals.additionalContext, personaInstruction: lens.instruction,
      })
      return response.data.prompt
    }, 'Image prompt generated!', 'Failed to generate image prompt')),
  }
}

export type ImageBench = ReturnType<typeof useImageBench>

/** Video scripts: settings → persona → goals → script. */
export function useVideoBench(lens: LensChoice, showToast: ShowToast) {
  const bench = useBench(showToast)
  const { goals } = bench
  const [settings, setSettings] = useState<VideoScriptSettings>({
    videoType: 'explainer', topic: '', duration: '60',
    targetAudience: '', tone: 'professional', keyPoints: ''
  })
  const request = { intent: `Create a ${settings.videoType} video: ${settings.topic}`, style: settings.tone, category: 'video script' }

  /** Run the action if there is a topic to work from. */
  const withTopic = async (action: () => Promise<void>) => {
    if (settings.topic.trim()) await action()
    else showToast('Please enter a video topic')
  }

  return {
    ...bench,
    settings,
    update: (patch: Partial<VideoScriptSettings>) => setSettings({ ...settings, ...patch }),
    choosePersona: () => withTopic(() => lens.suggest(request)),
    suggestGoals: () => withTopic(() => goals.suggest({ ...request, personaInstruction: lens.instruction })),
    generate: () => withTopic(() => bench.generateWith(async () => {
      const response = await api.post<{ script: string }>('/media/video-script', {
        ...settings, selectedGoals: goals.selected, additionalContext: goals.additionalContext, personaInstruction: lens.instruction,
      })
      return response.data.script
    }, 'Video script generated!', 'Failed to generate video script')),
  }
}

export type VideoBench = ReturnType<typeof useVideoBench>

/** Voice: a recording's transcript → goals → structured prompt. */
export function useVoiceBench(showToast: ShowToast) {
  const bench = useBench(showToast)
  const { goals } = bench
  const [transcript, setTranscript] = useState('')

  return {
    ...bench,
    transcript,
    setTranscript,
    /** A new recording came in: suggest goals for turning it into a prompt. */
    receiveTranscript: async (text: string) => {
      setTranscript(text)
      bench.setOutput('')
      await goals.suggest({ intent: text, style: 'structured', category: 'voice prompt enhancement' })
    },
    generate: () => bench.generateWith(async () => {
      const response = await api.post<{ enhancedPrompt: string }>('/media/enhance-transcript', {
        transcript, selectedGoals: goals.selected, additionalContext: goals.additionalContext,
      })
      return response.data.enhancedPrompt
    }, 'Voice converted to prompt!', 'Failed to enhance transcript'),
  }
}

export type VoiceBench = ReturnType<typeof useVoiceBench>
