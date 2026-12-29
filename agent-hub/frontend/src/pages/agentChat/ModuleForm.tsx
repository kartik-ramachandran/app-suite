import PhosphorIcon from '../../components/PhosphorIcon'
import { MODULE_FORM_CONFIG } from './modules'
import type { Guide, ModuleForms } from './useModuleForms'

const lensCardStyle = (selected: boolean) => ({
  padding: '8px 10px', borderRadius: 8, cursor: 'pointer',
  border: selected ? '2px solid var(--color-accent-2)' : '1.5px solid #d1d5db',
  background: selected ? 'rgba(var(--ig-purple-rgb), 0.07)' : 'var(--color-surface)',
})

function LensCard({ category, title, description, selected, onSelect }: {
  category: string
  title: string
  description: string
  selected: boolean
  onSelect: () => void
}) {
  return (
    <button type="button" className="pg-persona-card" data-selected={selected} onClick={onSelect} style={lensCardStyle(selected)}>
      <div style={{ textAlign: 'center' }}>
        <div style={{ fontSize: '0.65rem', fontWeight: 700, color: 'var(--color-accent-2)', textTransform: 'uppercase', marginBottom: 2 }}>{category}</div>
        <div style={{ fontWeight: 700, fontSize: '0.78rem', color: 'var(--color-text)', marginBottom: 3 }}>{title}</div>
      </div>
      <div style={{ fontSize: '0.7rem', color: '#555', lineHeight: 1.3, textAlign: 'left' }}>{description}</div>
    </button>
  )
}

function StepHeading({ icon, text }: { icon: string; text: string }) {
  return (
    <div style={{ fontSize: '0.75rem', fontWeight: 600, color: '#555', marginBottom: 6 }}>
      <PhosphorIcon className={`bi ${icon}`} style={{ marginRight: 4, color: 'var(--color-accent-2)' }} />{text}
    </div>
  )
}

interface GuidedStepsProps {
  guide: Guide
  intent: string
  actionLabel: string
  sending: boolean
  onCancel: () => void
  onSubmit: () => void
}

/** The Prompt and Media Studio forms' three steps: describe, pick a persona, pick goals. */
function GuidedSteps({ guide, intent, actionLabel, sending, onCancel, onSubmit }: GuidedStepsProps) {
  const { lenses, lensId, setLensId, loadingLenses, goals, selectedGoals, loadingGoals } = guide

  if (lenses.length === 0) {
    return (
      <div className="ac-inline-form-actions">
        <button type="button" className="ac-inline-form-secondary" onClick={onCancel}>
          Cancel
        </button>
        <button type="button" className="ac-inline-form-primary" onClick={() => guide.suggestLenses(intent)} disabled={!intent.trim() || loadingLenses}>
          {loadingLenses ? <><span className="pg-pill-spinner" /> Suggesting…</> : <><PhosphorIcon className="bi bi-person-bounding-box" /> Choose Persona →</>}
        </button>
      </div>
    )
  }

  if (goals.length === 0) {
    return (
      <>
        <StepHeading icon="bi-person-bounding-box" text="Choose a Persona" />
        <div style={{ display: 'grid', gridTemplateColumns: 'repeat(auto-fill, minmax(148px, 1fr))', gap: 6, marginBottom: 10 }}>
          <LensCard category="Default" title="Balanced AI" description="Let AI infer the best approach." selected={lensId === 'default'} onSelect={() => setLensId('default')} />
          {lenses.map(lens => (
            <LensCard key={lens.id} category={lens.category} title={lens.title} description={lens.description} selected={lensId === lens.id} onSelect={() => setLensId(lens.id)} />
          ))}
        </div>
        <div className="ac-inline-form-actions">
          <button type="button" className="ac-inline-form-secondary" onClick={guide.clearLenses}>Back</button>
          <button type="button" className="ac-inline-form-primary" onClick={() => guide.suggestGoals(intent)} disabled={loadingGoals}>
            {loadingGoals ? <><span className="pg-pill-spinner" /> Getting goals…</> : <><PhosphorIcon className="bi bi-list-check" /> Generate Goals →</>}
          </button>
        </div>
      </>
    )
  }

  return (
    <>
      <StepHeading icon="bi-list-check" text="Select goals" />
      <div style={{ display: 'flex', flexDirection: 'column', gap: 4, marginBottom: 10 }}>
        {goals.map((goal, i) => {
          const selected = selectedGoals.includes(goal)
          return (
            <label key={i} style={{ display: 'flex', alignItems: 'flex-start', gap: 8, cursor: 'pointer', fontSize: '0.8rem', color: '#222', padding: '4px 6px', borderRadius: 6, background: selected ? 'rgba(12, 90, 99,0.07)' : 'transparent' }}>
              <input type="checkbox" checked={selected} onChange={() => guide.toggleGoal(goal)} style={{ marginTop: 2, accentColor: 'var(--color-accent-2)', flexShrink: 0 }} />
              {goal}
            </label>
          )
        })}
      </div>
      <div className="ac-inline-form-actions">
        <button type="button" className="ac-inline-form-secondary" onClick={guide.clearGoals}>Back</button>
        <button type="button" className="ac-inline-form-primary" onClick={onSubmit} disabled={selectedGoals.length === 0 || sending}>
          <PhosphorIcon className="bi bi-send" /> {actionLabel}
        </button>
      </div>
    </>
  )
}

interface ModuleFormProps {
  /** Module title, a key of MODULE_FORM_CONFIG. */
  title: string
  forms: ModuleForms
  sending: boolean
  /** Remove the form from the conversation. */
  onClose: () => void
}

/** A module's starter form, shown in the chat as an assistant message. */
export default function ModuleForm({ title, forms, sending, onClose }: ModuleFormProps) {
  const config = MODULE_FORM_CONFIG[title]
  const text = forms.textOf(title)
  const guide = forms.guideFor(title)
  const handleCancel = () => {
    onClose()
    forms.cancel(title)
  }
  const handleSubmit = () => forms.submit(title)

  return (
    <div className="ac-inline-form">
      <div className="ac-inline-form-icon">
        <PhosphorIcon className={`bi ${config.icon}`} />
      </div>
      <div className="ac-inline-form-body">
        <h3>{config.title}</h3>
        <p>{config.description}</p>
        <textarea
          value={text}
          onChange={e => forms.setText(title, e.target.value)}
          placeholder={config.placeholder}
          rows={3}
        />
        {guide ? (
          <div style={{ marginTop: 10 }}>
            <GuidedSteps guide={guide} intent={text} actionLabel={config.actionLabel} sending={sending} onCancel={handleCancel} onSubmit={handleSubmit} />
          </div>
        ) : (
          <div className="ac-inline-form-actions">
            <button type="button" className="ac-inline-form-secondary" onClick={handleCancel}>
              Cancel
            </button>
            <button type="button" className="ac-inline-form-primary" onClick={handleSubmit} disabled={!text.trim() || sending}>
              <PhosphorIcon className="bi bi-send" /> {config.actionLabel}
            </button>
          </div>
        )}
      </div>
    </div>
  )
}
