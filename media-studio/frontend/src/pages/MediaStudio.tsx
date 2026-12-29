import PhosphorIcon from '../components/PhosphorIcon'
import type { PersonaSummary } from '../types/persona'
import { useState, useEffect, useLayoutEffect, useMemo } from 'react'
import { useSearchParams } from 'react-router-dom'
import { useTranslation } from 'react-i18next'
import api from '../services/api'
import { useLayoutControls } from '../components/layoutContext'
import { AgentStage, useFieldView } from '../gamefield'
import { useToast } from '../hooks/useToast'
import type { PromptStyle } from './createPrompt/types'
import GoalsModal from './mediaStudio/GoalsModal'
import ImagePanel from './mediaStudio/ImagePanel'
import VideoPanel from './mediaStudio/VideoPanel'
import VoicePanel from './mediaStudio/VoicePanel'
import { mediaField } from './mediaStudio/mediaField'
import { categoryToTab, type MediaTab } from './mediaStudio/options'
import { useImageBench, useVideoBench, useVoiceBench } from './mediaStudio/useBenches'
import { useDraftTools } from './mediaStudio/useDraftTools'
import { useLensChoice } from './mediaStudio/useLensChoice'
import '../App.css'
import './MediaStudio.css'

function MediaStudio() {
  const { t } = useTranslation()
  const [searchParams] = useSearchParams()
  const { setBreadcrumbs } = useLayoutControls()
  const { stageProps } = useFieldView('media-studio')
  const { toast, showToast } = useToast()

  const [activeTab, setActiveTab] = useState<MediaTab>(() => categoryToTab(searchParams.get('category') ?? ''))
  const [style, setStyle] = useState<PromptStyle>('professional')
  const [personas, setPersonas] = useState<PersonaSummary[]>([])
  const [selectedPersonaId, setSelectedPersonaId] = useState<number | null>(null)

  const lens = useLensChoice()
  const image = useImageBench(lens, showToast)
  const video = useVideoBench(lens, showToast)
  const voice = useVoiceBench(showToast)
  const tools = useDraftTools(style, showToast)

  const { setOutput: setImageOutput } = image
  const { setOutput: setVideoOutput } = video
  const { setOutput: setVoiceOutput, setTranscript } = voice
  const { setIsOpen: setImageGoalsOpen } = image.goals
  const { setIsOpen: setVideoGoalsOpen } = video.goals
  const { setIsOpen: setVoiceGoalsOpen } = voice.goals

  useLayoutEffect(() => {
    setBreadcrumbs([{ label: 'Dashboard', path: '/dashboard' }, { label: 'Media Studio' }])
    return () => setBreadcrumbs([])
  }, [setBreadcrumbs])

  useEffect(() => {
    api.get<PersonaSummary[]>('/personas').then(r => setPersonas(r.data)).catch(() => {})
  }, [])

  useEffect(() => {
    const onKey = (e: KeyboardEvent) => {
      if (e.key !== 'Escape') return
      setImageGoalsOpen(false)
      setVideoGoalsOpen(false)
      setVoiceGoalsOpen(false)
    }
    window.addEventListener('keydown', onKey)
    return () => window.removeEventListener('keydown', onKey)
  }, [setImageGoalsOpen, setVideoGoalsOpen, setVoiceGoalsOpen])

  // Open a saved prompt (?load=id) on the bench it came from.
  useEffect(() => {
    const loadId = searchParams.get('load')
    if (!loadId) return
    api.get<{ content: string; category: string }>(`/prompts/${loadId}`)
      .then(res => {
        const { content, category } = res.data
        const tab = categoryToTab(category)
        setActiveTab(tab)
        if (tab === 'image') setImageOutput(content)
        else if (tab === 'video') setVideoOutput(content)
        else { setVoiceOutput(content); setTranscript(content) }
        setTimeout(() => document.querySelector('.ms-result')?.scrollIntoView({ behavior: 'smooth', block: 'start' }), 150)
      })
      .catch(() => {})
  }, [searchParams, setImageOutput, setVideoOutput, setVoiceOutput, setTranscript])

  const field = useMemo(() => mediaField([
    { id: 'image', name: 'Stills', role: image.settings.platform, busy: image.generating, output: image.output },
    { id: 'video', name: 'Motion', role: video.settings.videoType, busy: video.generating, output: video.output },
    { id: 'voice', name: 'Voice', role: 'transcript to prompt', busy: voice.generating, output: voice.transcript },
  ], activeTab, style), [
    image.settings.platform, image.generating, image.output, video.settings.videoType, video.generating, video.output,
    voice.generating, voice.transcript, activeTab, style,
  ])

  const tabs: { key: MediaTab; icon: string; label: string }[] = [
    { key: 'image', icon: 'bi-image', label: t('mediaStudio.imageTab') },
    { key: 'video', icon: 'bi-camera-video', label: t('mediaStudio.videoTab') },
    { key: 'voice', icon: 'bi-mic', label: t('mediaStudio.voiceTab') },
  ]

  return (
    <>
      <div className="ms-root">
        <div className="ms-hero">
          <div className="ms-hero-icon">
            <PhosphorIcon className="bi bi-collection-play" />
          </div>
          <div>
            <h1 className="ms-hero-title">{t('mediaStudio.title')}</h1>
            <p className="ms-hero-sub">Generate optimised prompts for images, craft video scripts, and convert voice ideas into structured prompts</p>
          </div>
        </div>

        <AgentStage {...stageProps} model={field} />

        <div className="ms-tabs">
          {tabs.map(tab => (
            <button
              key={tab.key}
              className={`ms-tab-btn${activeTab === tab.key ? ' active' : ''}`}
              onClick={() => setActiveTab(tab.key)}
            >
              <PhosphorIcon className={`bi ${tab.icon}`} />
              {tab.label}
            </button>
          ))}
        </div>

        {activeTab === 'image' && <ImagePanel bench={image} lens={lens} tools={tools} style={style} onStyleChange={setStyle} />}
        {activeTab === 'video' && <VideoPanel bench={video} lens={lens} tools={tools} style={style} onStyleChange={setStyle} />}
        {activeTab === 'voice' && (
          <VoicePanel
            bench={voice}
            tools={tools}
            style={style}
            onStyleChange={setStyle}
            personas={personas}
            personaId={selectedPersonaId}
            onPersonaChange={setSelectedPersonaId}
          />
        )}

        {toast && (
          <div className="ms-toast">
            <PhosphorIcon className="bi bi-check-circle" /> {toast}
          </div>
        )}
      </div>

      <GoalsModal
        goals={image.goals}
        busy={image.generating}
        title="Select Style & Composition Goals"
        purpose="these will guide your optimised prompt"
        contextPlaceholder="Any extra style details or constraints..."
        onGenerate={image.generate}
      />
      <GoalsModal
        goals={voice.goals}
        busy={voice.generating}
        title="Select Enhancement Goals"
        purpose="these will shape how your voice is structured into a prompt"
        contextPlaceholder="Any extra instructions or context..."
        onGenerate={voice.generate}
      />
      <GoalsModal
        goals={video.goals}
        busy={video.generating}
        title="Select Script Goals"
        purpose="these will shape your video script"
        contextPlaceholder="Any extra instructions or context..."
        onGenerate={video.generate}
      />
    </>
  )
}

export default MediaStudio
