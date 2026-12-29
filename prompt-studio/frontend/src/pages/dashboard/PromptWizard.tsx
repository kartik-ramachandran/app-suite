import { useEffect, useRef, useState } from 'react'
import PhosphorIcon from '../../components/PhosphorIcon'
import { STYLES, SUGGESTION_MODE_COPY, estimateTokens, styleHint } from './constants'
import type { SuggestionMode, WizardStep } from './types'
import type { PromptWizard } from './usePromptWizard'

const STEPS: { n: WizardStep; label: string; sub: string }[] = [
  { n: 1, label: 'Describe', sub: 'What do you want to create?' },
  { n: 2, label: 'Goals', sub: 'What should it achieve?' },
  { n: 3, label: 'Prompt', sub: 'Review and generate' },
]

/** "Prompt Builder" / "Edit Prompt" heading with the reset / cancel button. */
export function WizardHeader({ wizard, isMobile }: { wizard: PromptWizard; isMobile: boolean }) {
  const editing = wizard.isEditing
  return (
    <div className={`gpd-wizard-head${isMobile ? ' is-mobile' : ''}`}>
      <div className="gpd-row-10">
        <div className="gpd-wizard-badge"><PhosphorIcon className="bi bi-stars" /></div>
        <div>
          <h2 className="gpd-wizard-title">{editing ? 'Edit Prompt' : 'Prompt Builder'}</h2>
          <p className="gpd-wizard-sub">{editing ? 'Update this prompt without leaving the dashboard' : 'Use the guided editor to build and refine prompts'}</p>
        </div>
      </div>
      <button type="button" onClick={wizard.reset} className="gpd-btn-outline gpd-reset-btn">
        <PhosphorIcon className={`bi ${editing ? 'bi-x-lg' : 'bi-arrow-counterclockwise'}`} /> {editing ? 'Cancel Edit' : 'Reset'}
      </button>
    </div>
  )
}

/** Three-step progress indicator; steps are clickable while editing. */
export function WizardStepper({ wizard, isMobile }: { wizard: PromptWizard; isMobile: boolean }) {
  const { step, isEditing } = wizard
  return (
    <div className={`gpd-stepper${isMobile ? ' is-mobile' : ''}`}>
      {STEPS.map((s, i) => (
        <div
          key={s.n}
          className={`gpd-step${isEditing ? ' is-clickable' : ''}${step >= s.n ? ' is-reached' : ''}${step === s.n ? ' is-current' : ''}`}
          onClick={() => { if (isEditing) wizard.setStep(s.n) }}
        >
          <div className="gpd-step-inner">
            <div className="gpd-step-dot">
              {step > s.n ? <PhosphorIcon className="bi bi-check-lg" /> : s.n}
            </div>
            <span className="gpd-step-label">{s.label}</span>
            <span className="gpd-step-sub">{s.sub}</span>
          </div>
          {!isMobile && i < 2 && <div className={`gpd-step-line${step > s.n ? ' is-done' : ''}`} />}
        </div>
      ))}
    </div>
  )
}

function pickFiles(onPick: (files: File[]) => void) {
  const inp = document.createElement('input')
  inp.type = 'file'
  inp.multiple = true
  inp.accept = '.txt,.md,.csv,.json,.pdf'
  inp.onchange = e => onPick(Array.from((e.target as HTMLInputElement).files || []))
  inp.click()
}

function StepDescribe({ wizard, isMobile }: { wizard: PromptWizard; isMobile: boolean }) {
  const [isDragOver, setIsDragOver] = useState(false)
  const intentRef = useRef<HTMLTextAreaElement>(null)
  const { generateSuggestions } = wizard

  // Ctrl/Cmd+Enter in the intent box generates suggestions.
  useEffect(() => {
    const handler = (e: KeyboardEvent) => {
      if ((e.ctrlKey || e.metaKey) && e.key === 'Enter' && document.activeElement === intentRef.current) {
        void generateSuggestions()
      }
    }
    document.addEventListener('keydown', handler)
    return () => document.removeEventListener('keydown', handler)
  }, [generateSuggestions])

  const canGenerate = !!wizard.intent.trim() && !wizard.loadingSuggestions

  return (
    <>
      {/* Section 1: Describe Your Request */}
      <div className="gpd-card gpd-card-lg">
        <div className="gpd-section-head gpd-mb-16">
          <div className="gpd-num">1</div>
          <span className="gpd-section-title">Describe Your Request</span>
        </div>
        {/* Prompt Name */}
        <div className="gpd-mb-14">
          <label className="gpd-label">Prompt Name</label>
          <input
            type="text"
            value={wizard.name}
            onChange={e => wizard.setName(e.target.value)}
            placeholder="e.g. support/customer-bot or My Prompt"
            className="gpd-input"
          />
          <p className="gpd-hint gpd-hint-accent">Tip: use folder/name (e.g. marketing/email-reply) to organise into folders</p>
        </div>

        {/* Category + Style side by side */}
        <div className={`gpd-grid-2 gpd-mt-14${isMobile ? ' is-mobile' : ''}`}>
          <div>
            <label className="gpd-label">Category</label>
            <input
              type="text"
              value={wizard.category}
              onChange={e => wizard.setCategory(e.target.value)}
              placeholder="e.g. Support"
              className="gpd-input gpd-input-sm"
            />
          </div>
          <div>
            <label className="gpd-label">Style</label>
            <div className="gpd-relative">
              <select value={wizard.style} onChange={e => wizard.setStyle(e.target.value)} className="gpd-select">
                {STYLES.map(s => <option key={s} value={s}>{s}</option>)}
              </select>
              <PhosphorIcon className="bi bi-chevron-down gpd-select-chevron" />
            </div>
            <p className="gpd-hint">{styleHint(wizard.style)}</p>
          </div>
        </div>
        <p className="gpd-hint gpd-hint-accent gpd-mt-8">
          <PhosphorIcon className="bi bi-stars" /> AI will suggest personas when you generate suggestions
        </p>
      </div>

      {/* Context Files */}
      <div className="gpd-card gpd-card-md">
        <div className="gpd-section-head gpd-mb-10">
          <PhosphorIcon className="bi bi-paperclip gpd-muted-icon" />
          <span className="gpd-files-title">Context Files</span>
          <span className="gpd-files-count">{wizard.files.length}/5 • Optional</span>
        </div>
        <div
          onDragOver={e => { e.preventDefault(); setIsDragOver(true) }}
          onDragLeave={() => setIsDragOver(false)}
          onDrop={e => {
            e.preventDefault(); setIsDragOver(false)
            wizard.addFiles(Array.from(e.dataTransfer.files))
          }}
          onClick={() => pickFiles(wizard.addFiles)}
          className={`gpd-dropzone${isDragOver ? ' is-over' : ''}${wizard.files.length ? ' has-files' : ''}`}
        >
          {wizard.files.length === 0 ? (
            <>
              <PhosphorIcon className="bi bi-file-earmark-plus gpd-dropzone-icon" />
              <p className="gpd-dropzone-title">Drag & drop files here</p>
              <p className="gpd-dropzone-sub">or <span className="gpd-accent-text">click to browse</span></p>
              <p className="gpd-dropzone-note">TXT, MD, CSV, JSON, PDF — max 5MB • Read in browser, not uploaded</p>
            </>
          ) : (
            <div className="gpd-chip-row">
              {wizard.files.map((f, i) => (
                <div key={i} className="gpd-file-chip">
                  <PhosphorIcon className="bi bi-file-earmark-text gpd-accent-text" />
                  <span className="gpd-ellipsis gpd-file-name">{f.name}</span>
                  <button onClick={e => { e.stopPropagation(); wizard.removeFile(i) }} className="gpd-file-remove">
                    <PhosphorIcon className="bi bi-x" />
                  </button>
                </div>
              ))}
              <span className="gpd-add-more">+ Add more</span>
            </div>
          )}
        </div>
      </div>

      {/* Describe Your Intent */}
      <div className="gpd-card gpd-card-md gpd-card-mb-18">
        <div className={`gpd-intent-head${isMobile ? ' is-mobile' : ''}`}>
          <div className="gpd-section-head">
            <div className="gpd-num gpd-num-outline">2</div>
            <span className="gpd-section-title gpd-section-title-sm">Describe Your Intent</span>
          </div>
          <div className={`gpd-mode${isMobile ? ' is-mobile' : ''}`}>
            <span className="gpd-mode-label">Suggestion mode:</span>
            <div className={`gpd-mode-control${isMobile ? ' is-mobile' : ''}`}>
              <div className="gpd-relative">
                <select
                  value={wizard.suggestionMode}
                  onChange={e => wizard.setSuggestionMode(e.target.value as SuggestionMode)}
                  className={`gpd-mode-select${isMobile ? ' is-mobile' : ''}`}
                >
                  <option value="Intent">{SUGGESTION_MODE_COPY.Intent.optionLabel}</option>
                  <option value="Goals">{SUGGESTION_MODE_COPY.Goals.optionLabel}</option>
                </select>
                <PhosphorIcon className="bi bi-chevron-down gpd-mode-chevron" />
              </div>
            </div>
          </div>
        </div>
        <div className="gpd-relative">
          <textarea
            ref={intentRef}
            value={wizard.intent}
            onChange={e => wizard.setIntent(e.target.value)}
            placeholder={SUGGESTION_MODE_COPY[wizard.suggestionMode].placeholder}
            rows={4}
            className="gpd-intent-input"
          />
          <button className="gpd-mic" title="Voice input (coming soon)">
            <PhosphorIcon className="bi bi-mic" />
          </button>
        </div>
      </div>

      {/* Generate button */}
      <button
        onClick={() => void generateSuggestions()}
        disabled={!canGenerate}
        className={`gpd-generate${canGenerate ? '' : ' is-disabled'}`}
      >
        {wizard.loadingSuggestions
          ? <><span className="pg-pill-spinner" /> Generating Suggestions…</>
          : <><PhosphorIcon className="bi bi-stars" /> Generate AI Suggestions</>}
      </button>
      <p className="gpd-kbd-hint">
        Press <kbd className="gpd-kbd">Ctrl</kbd> + <kbd className="gpd-kbd">Enter</kbd> to generate
      </p>
      {wizard.isEditing && (
        <div className="gpd-continue-row">
          <button type="button" onClick={() => wizard.setStep(2)} className="gpd-btn-outline gpd-btn-step">
            Continue to Goals <PhosphorIcon className="bi bi-arrow-right" />
          </button>
        </div>
      )}
    </>
  )
}

function StepGoals({ wizard, isMobile }: { wizard: PromptWizard; isMobile: boolean }) {
  const canGenerate = wizard.selectedGoals.length > 0
  const personaCard = (id: string, category: string, title: string, description: string) => (
    <button
      key={id}
      type="button"
      className={`pg-persona-card gpd-btn-outline gpd-persona${wizard.selectedPersonaId === id ? ' is-selected' : ''}`}
      data-selected={wizard.selectedPersonaId === id}
      onClick={() => wizard.setSelectedPersonaId(id)}
    >
      <div className="gpd-center">
        <div className="gpd-persona-category">{category}</div>
        <div className="gpd-persona-title">{title}</div>
      </div>
      <div className="gpd-persona-desc">{description}</div>
    </button>
  )

  return (
    <>
      {/* Persona selection box */}
      {wizard.personaLenses.length > 0 && (
        <div className="gpd-card gpd-card-persona">
          <div className="gpd-section-head gpd-mb-10">
            <PhosphorIcon className="bi bi-person-bounding-box gpd-persona-icon" />
            <span className="gpd-card-title">Choose a Persona</span>
            <span className="gpd-persona-note">AI-suggested for your intent</span>
          </div>
          <div className={`gpd-persona-grid${isMobile ? ' is-mobile' : ''}`}>
            {personaCard('default', 'Default', 'Balanced AI', 'Let the AI infer the best approach from your intent.')}
            {wizard.personaLenses.map(lens => personaCard(lens.id, lens.category, lens.title, lens.description))}
          </div>
        </div>
      )}
      <div className="gpd-card gpd-card-lg gpd-card-mb-0">
        <div className="gpd-section-head gpd-mb-14">
          <div className="gpd-num">2</div>
          <span className="gpd-section-title">Select Your Goals</span>
          <span className="gpd-selected-count">{wizard.selectedGoals.length} selected</span>
        </div>
        <p className="gpd-goals-intro">Select the goals that best match what you want to achieve.</p>
        <div className="gpd-goal-list">
          {wizard.goals.map((goal, i) => {
            const sel = wizard.selectedGoals.includes(goal)
            return (
              <label key={i} className={`gpd-goal${sel ? ' is-selected' : ''}`}>
                <input type="checkbox" checked={sel} onChange={() => wizard.toggleGoal(goal)} className="gpd-goal-check" />
                <span className="gpd-goal-text">
                  <span className="gpd-goal-num">{i + 1}.</span>{goal}
                </span>
              </label>
            )
          })}
        </div>
        <div className="gpd-mb-16">
          <label className="gpd-label">Additional Context (optional)</label>
          <input
            type="text"
            value={wizard.additionalContext}
            onChange={e => wizard.setAdditionalContext(e.target.value)}
            placeholder="Any extra context or constraints..."
            className="gpd-input"
          />
        </div>
        <div className={`gpd-actions${isMobile ? ' is-mobile' : ''}`}>
          <button onClick={() => wizard.setStep(1)} className="gpd-btn-outline gpd-btn-step">
            <PhosphorIcon className="bi bi-arrow-left" /> Back
          </button>
          <button
            onClick={() => void wizard.generatePrompt()}
            disabled={!canGenerate || wizard.generatingPrompt}
            className={`gpd-primary-action${canGenerate ? '' : ' is-disabled'}${wizard.generatingPrompt ? ' is-busy' : ''}`}
          >
            {wizard.generatingPrompt ? <><span className="pg-pill-spinner" /> Generating Prompt…</> : <><PhosphorIcon className="bi bi-magic" /> Generate Prompt →</>}
          </button>
        </div>
      </div>
    </>
  )
}

function StepReview({ wizard, isMobile, showToast }: { wizard: PromptWizard; isMobile: boolean; showToast: (m: string) => void }) {
  const canSave = !!wizard.name.trim() && !!wizard.generatedContent.trim()
  return (
    <>
      {/* Name + Category */}
      <div className="gpd-card gpd-card-review">
        <div className={`gpd-grid-2${isMobile ? ' is-mobile' : ''}`}>
          <div>
            <label className="gpd-label">Prompt Name *</label>
            <input
              type="text"
              value={wizard.name}
              onChange={e => wizard.setName(e.target.value)}
              placeholder="e.g. support/customer-bot"
              className={`gpd-input${!wizard.name.trim() ? ' is-invalid' : ''}`}
            />
          </div>
          <div>
            <label className="gpd-label">Category</label>
            <input
              type="text"
              value={wizard.category}
              onChange={e => wizard.setCategory(e.target.value)}
              placeholder="e.g. Support"
              className="gpd-input"
            />
          </div>
        </div>
      </div>

      {/* Generated prompt */}
      <div className="gpd-card gpd-card-review">
        <div className="gpd-section-head gpd-mb-10">
          <div className="gpd-num">3</div>
          <span className="gpd-section-title">{wizard.isEditing ? 'Edit Your Prompt' : 'Your Generated Prompt'}</span>
          <button
            onClick={async () => { try { await navigator.clipboard.writeText(wizard.generatedContent); showToast('Copied!') } catch { showToast('Failed to copy') } }}
            className="gpd-copy-btn"
          >
            <PhosphorIcon className="bi bi-clipboard" /> Copy
          </button>
        </div>
        <textarea
          value={wizard.generatedContent}
          onChange={e => wizard.setGeneratedContent(e.target.value)}
          rows={12}
          className="gpd-output"
        />
        <p className="gpd-output-stats">
          {wizard.generatedContent.length} chars · ~{estimateTokens(wizard.generatedContent)} tokens
        </p>
      </div>

      {/* Actions */}
      <div className={`gpd-actions${isMobile ? ' is-mobile' : ''}`}>
        <button onClick={() => wizard.setStep(2)} className="gpd-btn-outline gpd-btn-step">
          <PhosphorIcon className="bi bi-arrow-left" /> Back
        </button>
        <button onClick={wizard.reset} className="gpd-btn-outline gpd-btn-step gpd-btn-plain">
          {wizard.isEditing ? 'Cancel Edit' : 'Start Over'}
        </button>
        <button
          onClick={() => void wizard.save()}
          disabled={!canSave}
          className={`gpd-primary-action gpd-primary-save${canSave ? '' : ' is-disabled'}`}
        >
          <PhosphorIcon className="bi bi-floppy" /> {wizard.isEditing ? 'Update Prompt' : 'Save Prompt'}
        </button>
      </div>
    </>
  )
}

/** The quick-generate form: whichever wizard step is current. */
export default function QuickGenerateForm({ wizard, isMobile, showToast }: { wizard: PromptWizard; isMobile: boolean; showToast: (m: string) => void }) {
  if (wizard.step === 1) return <StepDescribe wizard={wizard} isMobile={isMobile} />
  if (wizard.step === 2) return <StepGoals wizard={wizard} isMobile={isMobile} />
  return <StepReview wizard={wizard} isMobile={isMobile} showToast={showToast} />
}
