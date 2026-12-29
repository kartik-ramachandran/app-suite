import { useTranslation } from 'react-i18next'
import PhosphorIcon from '../../components/PhosphorIcon'
import type { PromptGeneration } from './usePromptGeneration'

/** Step 3: tick the suggested goals (or refinements) and generate the prompt. */
export default function GoalsStep({ generation, onBack }: { generation: PromptGeneration; onBack: () => void }) {
  const { t } = useTranslation()
  const { mode, isRefining, suggestions, newCount, selectedGoals, loadingSuggestions, generating } = generation
  return (
    <div className="mobile-prompt-builder-shell" style={{ maxWidth: '820px', margin: '0 auto', width: '100%', padding: '0 1.5rem' }}>
      <div className="pg-card">
        <h3 className="pg-card-title">
          <PhosphorIcon className="bi bi-list-check"></PhosphorIcon> {isRefining ? 'Select Refinement Options' : mode === 'intent' ? 'Select Your Intents' : 'Select Your Goals'}
        </h3>
        <p style={{ marginBottom: '1rem', color: 'var(--pg-text-light)', fontSize: '0.875rem' }}>
          {t('goalsModal.selectedCount', { count: selectedGoals.length })}
          {newCount > 0 && !loadingSuggestions && (
            <span style={{ marginLeft: '0.5rem', color: 'var(--pg-accent)', fontWeight: 600 }}>+{newCount} new</span>
          )}
        </p>
        <div className="pg-goals-list">
          {suggestions.map((goal, index) => (
            <label key={goal} className={`pg-goal-item ${selectedGoals.includes(goal) ? 'selected' : ''}`}>
              <input type="checkbox" checked={selectedGoals.includes(goal)} onChange={() => generation.toggleGoal(goal)} disabled={generating} />
              <span className="pg-goal-number">{index + 1}.</span>
              <span className="pg-goal-text">{goal}</span>
            </label>
          ))}
        </div>
        <div className="pg-form-group" style={{ marginTop: '1rem' }}>
          <label className="pg-label">{t('goalsModal.additionalContext')}</label>
          <input
            type="text"
            className="pg-input"
            value={generation.additionalContext}
            onChange={(e) => generation.setAdditionalContext(e.target.value)}
            placeholder={t('createPrompt.additionalContextPlaceholder')}
            disabled={generating}
          />
        </div>
        <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center', marginTop: '1.25rem', flexWrap: 'wrap', gap: '0.5rem' }}>
          <div style={{ display: 'flex', gap: '0.5rem' }}>
            <button type="button" className="pg-btn pg-btn-secondary" onClick={onBack}>
              <PhosphorIcon className="bi bi-arrow-left"></PhosphorIcon> Back
            </button>
            <button type="button" className="btn btn-secondary" onClick={generation.suggestMore} disabled={loadingSuggestions || generating}>
              {loadingSuggestions
                ? <><span className="pg-pill-spinner"></span> Generating...</>
                : <><PhosphorIcon className="bi bi-arrow-repeat"></PhosphorIcon> More</>}
            </button>
          </div>
          <button type="button" className="pg-btn pg-btn-generate" onClick={generation.generate} disabled={selectedGoals.length === 0 || generating}>
            {generating
              ? <><span className="pg-pill-spinner"></span> Generating...</>
              : <><PhosphorIcon className="bi bi-magic"></PhosphorIcon> {isRefining ? 'Apply Refinements' : 'Generate Prompt'} &rarr;</>}
          </button>
        </div>
      </div>
    </div>
  )
}
