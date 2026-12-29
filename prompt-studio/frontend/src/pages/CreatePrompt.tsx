import PhosphorIcon from '../components/PhosphorIcon'
import { useState, useEffect, useLayoutEffect } from 'react'
import { useSearchParams, useLocation } from 'react-router-dom'
import { useTranslation } from 'react-i18next'
import { useLayoutControls } from '../components/layoutContext'
import ExecutionModal from '../components/ExecutionModal'
import SharePromptModal from '../components/SharePromptModal'
import VariableFillModal from '../components/VariableFillModal'
import VariantsModal from '../components/VariantsModal'
import type { Skill } from '../data/skills'
import { useToast } from '../hooks/useToast'
import type { MarkdownTemplate } from '../services/markdownTemplates'
import { consumeCosmosHandoff } from '../utils/cosmosHandoff'
import DescribeStep from './createPrompt/DescribeStep'
import GoalsStep from './createPrompt/GoalsStep'
import PersonaStep from './createPrompt/PersonaStep'
import PromptStep from './createPrompt/PromptStep'
import StepIndicator from './createPrompt/StepIndicator'
import TemplatesModal from './createPrompt/TemplatesModal'
import type { PromptDialog, WizardStep } from './createPrompt/types'
import { usePersonaChoice } from './createPrompt/usePersonaChoice'
import { usePromptDraft, usePromptForm } from './createPrompt/usePromptForm'
import { usePromptGeneration } from './createPrompt/usePromptGeneration'
import { usePromptHistory } from './createPrompt/usePromptHistory'
import { useQuickRefine } from './createPrompt/useQuickRefine'
import '../App.css'

function CreatePrompt() {
  const { t } = useTranslation()
  const { setBreadcrumbs } = useLayoutControls()
  const location = useLocation()
  const [searchParams] = useSearchParams()
  const editId = searchParams.get('edit')
  const sampleParam = searchParams.get('sample')

  const [step, setStep] = useState<WizardStep>(editId ? 4 : 1)
  const [error, setError] = useState<string | null>(null)
  const [activeSkill, setActiveSkill] = useState<Skill | null>((location.state as { skill?: Skill } | null)?.skill ?? null)
  const [dialog, setDialog] = useState<PromptDialog | null>(null)
  const [showPreview, setShowPreview] = useState(false)
  const { toast, showToast } = useToast()

  const form = usePromptForm({ editId, sampleParam, isFork: !!searchParams.get('fork'), setStep, setError, showToast })
  const persona = usePersonaChoice(form)
  const history = usePromptHistory(form.setContent)
  const generation = usePromptGeneration({ form, persona, history, skill: activeSkill, setStep, setError })
  const refine = useQuickRefine(form, history, setError)

  const { name, content, intent, category, style, setIntent } = form
  usePromptDraft(
    { intent, content, name, category, promptStyle: style, selectedPersonaId: persona.personaId, selectedPersonaLensId: persona.lensId },
    editId,
    sampleParam,
  )

  useLayoutEffect(() => {
    setBreadcrumbs([
      { label: t('nav.dashboard'), path: '/dashboard' },
      { label: editId ? t('createPrompt.editTitle') : t('createPrompt.title') }
    ])
    return () => setBreadcrumbs([])
  }, [editId, setBreadcrumbs, t])

  // Consume a pending Cosmos handoff (AI-routed from the knowledge graph)
  useEffect(() => {
    const handoff = consumeCosmosHandoff('/create-prompt')
    if (handoff?.input) setIntent(handoff.input)
  }, [setIntent])

  const reviewPersonas = async () => {
    if (!intent.trim()) {
      setError('Please describe your intent first')
      return
    }
    await persona.suggestLenses()
    setError(null)
    setStep(2)
  }

  // Keyboard shortcuts, re-subscribed on every render so they act on the current state.
  useEffect(() => {
    const onKey = (e: KeyboardEvent) => {
      if (!e.ctrlKey && !e.metaKey) return
      const tag = document.activeElement?.tagName
      const typing = tag === 'TEXTAREA' || tag === 'INPUT'
      if (e.key === 's') {
        e.preventDefault()
        if (content.trim() && name.trim()) void form.save()
      } else if (e.key === 'z' && !e.shiftKey) {
        if (!typing) { e.preventDefault(); history.undo() }
      } else if (e.key === 'y' || e.key === 'z') {
        if (!typing) { e.preventDefault(); history.redo() }
      } else if (e.key === 'Enter') {
        e.preventDefault()
        if (!intent.trim() || generation.loadingSuggestions) return
        if (step === 1) void reviewPersonas()
        else if (step === 2) void generation.suggestGoals()
      }
    }
    window.addEventListener('keydown', onKey)
    return () => window.removeEventListener('keydown', onKey)
  })

  const canOpenStep = (target: WizardStep) =>
    target === 1 || (target === 2 && !!intent.trim()) || (target === 3 && generation.suggestions.length > 0) || (target === 4 && !!content.trim())

  const handleInsertTemplate = (template: MarkdownTemplate) => {
    form.setContent(template.template)
    setDialog(null)
    showToast(`Template "${template.name}" inserted`)
    history.add({ content: template.template, type: 'generated', style, intent: intent || undefined })
  }

  const closeDialog = () => setDialog(null)

  return (
    <>
      <div className="playground-scope">
        {error && (
          <div className="pg-error">
            {error}
            <button onClick={() => setError(null)}><PhosphorIcon className="bi bi-x"></PhosphorIcon></button>
          </div>
        )}

        <StepIndicator step={step} canOpen={canOpenStep} onStep={setStep} />

        {step === 1 && (
          <DescribeStep
            form={form}
            persona={persona}
            skill={activeSkill}
            onRemoveSkill={() => setActiveSkill(null)}
            mode={generation.mode}
            onModeChange={generation.setMode}
            busy={generation.loadingSuggestions || persona.loading}
            onContinue={reviewPersonas}
            onSkipToPrompt={() => setStep(4)}
            onError={setError}
          />
        )}
        {step === 2 && (
          <PersonaStep
            persona={persona}
            loadingGoals={generation.loadingSuggestions}
            onBack={() => setStep(1)}
            onContinue={() => generation.suggestGoals()}
          />
        )}
        {step === 3 && <GoalsStep generation={generation} onBack={() => setStep(generation.isRefining ? 4 : 2)} />}
        {step === 4 && (
          <PromptStep
            form={form}
            generation={generation}
            history={history}
            refine={refine}
            editId={editId}
            showPreview={showPreview}
            onShowPreview={setShowPreview}
            onOpenDialog={setDialog}
            onStep={setStep}
          />
        )}

        {dialog === 'templates' && <TemplatesModal onInsert={handleInsertTemplate} onClose={closeDialog} />}

        {toast && <div className="pg-toast">{toast}</div>}

        {dialog === 'run' && (
          <ExecutionModal
            isOpen
            onClose={closeDialog}
            prompt={{
              id: editId || 'unsaved',
              name: name || 'Untitled Prompt',
              content: content,
              isTemplate: content.includes('{{'),
            }}
          />
        )}
      </div>
      <VariantsModal
        isOpen={dialog === 'variants'}
        onClose={closeDialog}
        onUseVariant={form.setContent}
        request={{
          intent,
          selectedGoals: generation.selectedGoals,
          additionalContext: generation.additionalContext,
          style,
          personaId: persona.personaId ?? undefined,
        }}
      />
      <VariableFillModal
        isOpen={dialog === 'variables'}
        content={content}
        onClose={closeDialog}
        onApply={form.setContent}
      />
      <SharePromptModal
        isOpen={dialog === 'share'}
        content={content}
        onClose={closeDialog}
      />
    </>
  )
}

export default CreatePrompt
