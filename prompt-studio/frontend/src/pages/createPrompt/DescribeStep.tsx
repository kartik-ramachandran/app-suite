import { useTranslation } from 'react-i18next'
import CustomSelect from '../../components/CustomSelect'
import PhosphorIcon from '../../components/PhosphorIcon'
import VoiceRecorder from '../../components/VoiceRecorder'
import type { Skill } from '../../data/skills'
import SavedPersonaCard from './SavedPersonaCard'
import { PROMPT_STYLES, type PromptStyle, type PromptingMode } from './types'
import type { PersonaChoice } from './usePersonaChoice'
import type { PromptForm } from './usePromptForm'

interface DescribeStepProps {
  form: PromptForm
  persona: PersonaChoice
  skill: Skill | null
  onRemoveSkill: () => void
  mode: PromptingMode
  onModeChange: (mode: PromptingMode) => void
  /** Personas or goals are being fetched. */
  busy: boolean
  onContinue: () => void
  onSkipToPrompt: () => void
  onError: (message: string) => void
}

/** Step 1: name, settings and what the prompt should do. */
export default function DescribeStep({
  form, persona, skill, onRemoveSkill, mode, onModeChange, busy, onContinue, onSkipToPrompt, onError,
}: DescribeStepProps) {
  const { t } = useTranslation()
  return (
    <div className="mobile-prompt-builder-shell" style={{ maxWidth: '820px', margin: '0 auto', width: '100%', padding: '0 1.5rem', display: 'flex', flexDirection: 'column', gap: '1rem' }}>

      {/* Active skill banner */}
      {skill && (
        <div className="pg-skill-banner">
          <div className="pg-skill-banner-info">
            <PhosphorIcon className={`bi ${skill.icon} pg-skill-banner-icon`}></PhosphorIcon>
            <div>
              <span className="pg-skill-banner-label">Skill active</span>
              <span className="pg-skill-banner-name">{skill.name}</span>
            </div>
          </div>
          <button className="pg-skill-banner-remove" onClick={onRemoveSkill} title="Remove skill">
            <PhosphorIcon className="bi bi-x"></PhosphorIcon>
          </button>
        </div>
      )}

      {/* Card 1: Name + Settings */}
      <div className="pg-card">
        <div className="pg-form-group">
          <label className="pg-label" htmlFor="name">{t('createPrompt.promptName')}</label>
          <input id="name" type="text" className="pg-input" value={form.name} onChange={(e) => form.setName(e.target.value)} placeholder={t('createPrompt.promptNamePlaceholder')} />
          <p className="pg-input-hint">{t('createPrompt.promptNameHint')}</p>
        </div>
        <div style={{ borderTop: '1px solid var(--pg-border-light)', marginTop: '0.5rem', paddingTop: '1rem' }}>
          <div>
            <div className="pg-form-row">
              <div className="pg-form-group">
                <label className="pg-label" htmlFor="category">{t('createPrompt.category')}</label>
                <input id="category" type="text" className="pg-input" value={form.category} onChange={(e) => form.setCategory(e.target.value)} placeholder={t('createPrompt.categoryPlaceholder')} />
              </div>
              <div className="pg-form-group">
                <label className="pg-label" htmlFor="difficulty">Difficulty Level</label>
                <select id="difficulty" className="pg-input" value={form.difficulty} onChange={(e) => form.setDifficulty(e.target.value)} style={{ cursor: 'pointer' }}>
                  <option value="">No level set</option>
                  <option value="beginner">Beginner</option>
                  <option value="intermediate">Intermediate</option>
                  <option value="advanced">Advanced</option>
                </select>
              </div>
              <div className="pg-form-group">
                <label className="pg-label" htmlFor="style" style={{ display: 'flex', alignItems: 'center', gap: '0.5rem' }}>
                  {t('createPrompt.style')}
                  {form.styleIsSuggested && (
                    <span style={{ fontSize: '0.7rem', background: 'var(--color-accent-soft)', color: 'var(--color-accent)', border: '1px solid rgba(var(--ig-pink-rgb), 0.4)', borderRadius: '10px', padding: '0.1rem 0.5rem', fontWeight: 600 }}>
                      ✦ AI suggested
                    </span>
                  )}
                </label>
                <CustomSelect
                  id="style"
                  value={form.style}
                  onChange={(v) => form.setStyle(v as PromptStyle)}
                  options={PROMPT_STYLES}
                />
              </div>
              <div className="pg-form-group">
                <label className="pg-label" htmlFor="persona">{t('createPrompt.persona')}</label>
                <CustomSelect
                  id="persona"
                  value={persona.personaId?.toString() || ''}
                  onChange={(v) => persona.choosePersona(v ? parseInt(v) : null)}
                  options={[
                    { value: '', label: t('createPrompt.defaultAI') },
                    ...persona.personas.map(p => ({ value: p.id.toString(), label: `${p.icon || ''} ${p.name}`.trim() }))
                  ]}
                />
              </div>
            </div>
            {persona.persona && <SavedPersonaCard persona={persona.persona} />}
          </div>
        </div>
      </div>

      {/* Card 2: Intent */}
      <div className="pg-card">
        <div style={{ display: 'flex', alignItems: 'center', justifyContent: 'space-between', marginBottom: '0.75rem' }}>
          <h3 className="pg-card-title" style={{ margin: 0 }}><PhosphorIcon className="bi bi-chat-text"></PhosphorIcon> {t('createPrompt.describeIntent')}</h3>
          <div style={{ display: 'flex', alignItems: 'center', gap: '0.5rem' }}>
            <label style={{ fontSize: '0.78rem', color: 'var(--pg-text-light)', whiteSpace: 'nowrap' }}>Suggestion mode:</label>
            <CustomSelect
              className="cs-auto"
              value={mode}
              onChange={(v) => onModeChange(v as PromptingMode)}
              options={[
                { value: 'intent', label: 'Intent', description: 'What the AI should do' },
                { value: 'goal', label: 'Goal', description: 'Outcomes to achieve' }
              ]}
            />
          </div>
        </div>
        <div className="pg-intent-wrapper">
          <textarea
            id="intent"
            className="pg-textarea"
            value={form.intent}
            onChange={(e) => { form.setIntent(e.target.value); persona.resetLenses() }}
            placeholder={t('createPrompt.intentPlaceholder')}
            rows={3}
          />
          <VoiceRecorder
            onTranscription={(text, refinedIntent) => form.setIntent(refinedIntent || text)}
            onError={onError}
          />
        </div>
        <button
          type="button"
          className="pg-btn pg-btn-generate"
          onClick={onContinue}
          disabled={!form.intent.trim() || busy}
          style={{ marginTop: '0.75rem', width: '100%' }}
        >
          {busy ? (
            <><span className="pg-pill-spinner"></span> Finding personas...</>
          ) : (
            <><PhosphorIcon className="bi bi-person-bounding-box"></PhosphorIcon> Choose Persona &rarr;</>
          )}
        </button>
        <p style={{ fontSize: '0.7rem', color: 'var(--pg-text-light)', marginTop: '0.375rem' }}>
          {t('createPrompt.pressToGenerate', { key: 'Ctrl+Enter' })}
        </p>
      </div>

      {form.content.trim() && (
        <div style={{ display: 'flex', justifyContent: 'flex-end' }}>
          <button type="button" className="pg-btn pg-btn-secondary" onClick={onSkipToPrompt} style={{ fontSize: '0.8rem' }}>
            Skip to Prompt &rarr;
          </button>
        </div>
      )}
    </div>
  )
}
