import CustomSelect from '../../components/CustomSelect'
import PhosphorIcon from '../../components/PhosphorIcon'
import type { PersonaChoice } from './usePersonaChoice'

interface PersonaStepProps {
  persona: PersonaChoice
  loadingGoals: boolean
  onBack: () => void
  onContinue: () => void
}

/** Step 2: pick a saved persona or a lens before the goals are generated. */
export default function PersonaStep({ persona, loadingGoals, onBack, onContinue }: PersonaStepProps) {
  const { personas, personaId, lenses, lens, lensId, chooseLens } = persona
  const lensClass = (id: string) => `pg-persona-lens ${!personaId && lensId === id ? 'selected' : ''}`

  return (
    <div className="mobile-prompt-builder-shell" style={{ maxWidth: '920px', margin: '0 auto', width: '100%', padding: '0 1.5rem', display: 'flex', flexDirection: 'column', gap: '1rem' }}>
      <div className="pg-card">
        <div className="pg-persona-gate-head">
          <div>
            <span className="pg-persona-gate-kicker">Choose the working lens</span>
            <h3 className="pg-card-title" style={{ marginTop: '0.25rem' }}>
              <PhosphorIcon className="bi bi-person-bounding-box"></PhosphorIcon> How should AI approach this?
            </h3>
          </div>
          <button type="button" className="pg-btn pg-btn-secondary" onClick={() => chooseLens('default')}>
            Default AI
          </button>
        </div>
        <p style={{ margin: '0 0 1rem', color: 'var(--pg-text-light)', fontSize: '0.875rem', lineHeight: 1.55 }}>
          Pick a persona before goals are generated. These options are suggested by AI from your exact intent, with local fallbacks if the service is unavailable.
        </p>

        {personas.length > 0 && (
          <div className="pg-form-group" style={{ marginBottom: '1rem' }}>
            <label className="pg-label" htmlFor="persona-review">Use one of your saved personas</label>
            <CustomSelect
              id="persona-review"
              value={personaId?.toString() || ''}
              onChange={(v) => persona.choosePersona(v ? parseInt(v) : null)}
              options={[
                { value: '', label: 'No saved persona' },
                ...personas.map(p => ({ value: p.id.toString(), label: `${p.icon || ''} ${p.name}`.trim(), description: p.description || p.expertise || undefined }))
              ]}
            />
          </div>
        )}

        <div className="pg-persona-lens-grid">
          <button type="button" className={lensClass('default')} onClick={() => chooseLens('default')}>
            <span>Default AI</span>
            <strong>Balanced assistant</strong>
            <p>Let the goal generator infer the right style and depth from your intent.</p>
          </button>
          {lenses.map(option => (
            <button type="button" key={option.id} className={lensClass(option.id)} onClick={() => chooseLens(option.id)}>
              <span>{option.category}</span>
              <strong>{option.title}</strong>
              <p>{option.description}</p>
            </button>
          ))}
        </div>

        {(personaId || lens) && (
          <div className="pg-persona-selection-note">
            <PhosphorIcon className="bi bi-stars"></PhosphorIcon>
            {personaId
              ? `Goals will be generated through "${persona.persona?.name ?? 'selected persona'}".`
              : `Goals will be generated through a ${lens?.title} lens.`}
          </div>
        )}

        <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center', marginTop: '1.25rem', flexWrap: 'wrap', gap: '0.5rem' }}>
          <button type="button" className="pg-btn pg-btn-secondary" onClick={onBack}>
            <PhosphorIcon className="bi bi-arrow-left"></PhosphorIcon> Back
          </button>
          <button type="button" className="pg-btn pg-btn-generate" onClick={onContinue} disabled={loadingGoals}>
            {loadingGoals
              ? <><span className="pg-pill-spinner"></span> Generating goals...</>
              : <><PhosphorIcon className="bi bi-list-check"></PhosphorIcon> Generate Goals &rarr;</>}
          </button>
        </div>
      </div>
    </div>
  )
}
