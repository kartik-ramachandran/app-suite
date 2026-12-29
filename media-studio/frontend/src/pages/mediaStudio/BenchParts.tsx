// Pieces the image, video and voice panels share.
import { useTranslation } from 'react-i18next'
import PhosphorIcon from '../../components/PhosphorIcon'
import { PROMPT_STYLES, type PromptStyle } from '../createPrompt/types'
import { REFINEMENT_CATEGORIES } from './options'
import type { DraftTools } from './useDraftTools'
import type { LensChoice } from './useLensChoice'

/** The writing style used for refinements, common to all benches. */
export function StyleSelect({ value, onChange }: { value: PromptStyle; onChange: (style: PromptStyle) => void }) {
  return (
    <div className="pg-form-group">
      <label className="pg-label">Style</label>
      <select className="ms-select" value={value} onChange={e => onChange(e.target.value as PromptStyle)}>
        {PROMPT_STYLES.map(s => <option key={s.value} value={s.value}>{s.label}</option>)}
      </select>
    </div>
  )
}

const lensCardStyle = (selected: boolean) => ({
  padding: '9px 11px', borderRadius: 8, cursor: 'pointer',
  border: `1.5px solid ${selected ? 'var(--color-accent-2)' : '#d1d5db'}`,
  background: selected ? 'rgba(var(--ig-purple-rgb), 0.07)' : 'var(--color-surface)',
})

interface LensPickerProps {
  lens: LensChoice
  loadingGoals: boolean
  onSuggestGoals: () => void
  buttonClass?: string
}

/** Suggested persona lenses as cards, then on to the goals. Nothing until lenses have been fetched. */
export function LensPicker({ lens, loadingGoals, onSuggestGoals, buttonClass }: LensPickerProps) {
  const { lenses, selectedId, setSelectedId } = lens
  if (lenses.length === 0) return null
  return (
    <div className="pg-form-group">
      <label className="pg-label mstudio-label">
        <PhosphorIcon className="bi bi-person-bounding-box mstudio-icon" /> Choose a Persona
      </label>
      <div className="mstudio-grid">
        <button type="button" className="pg-persona-card" data-selected={selectedId === 'default'} onClick={() => setSelectedId('default')} style={lensCardStyle(selectedId === 'default')}>
          <div className="mstudio-block">
            <div className="mstudio-note">Default</div>
            <div className="mstudio-note-2">Balanced AI</div>
          </div>
        </button>
        {lenses.map(option => (
          <button key={option.id} type="button" className="pg-persona-card" data-selected={selectedId === option.id} onClick={() => setSelectedId(option.id)} style={lensCardStyle(selectedId === option.id)}>
            <div className="mstudio-block">
              <div className="mstudio-note">{option.category}</div>
              <div className="mstudio-note-3">{option.title}</div>
            </div>
            <div className="mstudio-note-4">{option.description}</div>
          </button>
        ))}
      </div>
      <button type="button" className={`ms-generate-btn${buttonClass ? ` ${buttonClass}` : ''}`} onClick={onSuggestGoals} disabled={loadingGoals}>
        {loadingGoals
          ? <><div className="btn-spinner" /> Getting goals...</>
          : <><PhosphorIcon className="bi bi-list-check" /> Generate Goals →</>}
      </button>
    </div>
  )
}

interface DraftActionsProps {
  tools: DraftTools
  text: string
  /** Library category and name the draft is saved under. */
  category: string
  name: string
  copyLabel: string
}

/** Copy and Save buttons of a result. */
export function DraftActions({ tools, text, category, name, copyLabel }: DraftActionsProps) {
  return (
    <div className="mstudio-row">
      <button className="ms-copy-btn" onClick={() => tools.copy(text)}>
        <PhosphorIcon className="bi bi-clipboard" /> {copyLabel}
      </button>
      <button className="ms-copy-btn" disabled={tools.saving} onClick={() => tools.save(text, category, name)}>
        <PhosphorIcon className="bi bi-bookmark" /> {tools.saving ? 'Saving…' : 'Save'}
      </button>
    </div>
  )
}

interface QuickRefinementsProps {
  tools: DraftTools
  bench: {
    output: string
    setOutput: (text: string) => void
    customRefinement: string
    setCustomRefinement: (instruction: string) => void
  }
}

/** Preset refinement pills and a custom instruction, applied to a bench's result. */
export function QuickRefinements({ tools, bench }: QuickRefinementsProps) {
  const { t } = useTranslation()
  const { refining } = tools
  const { customRefinement, setCustomRefinement } = bench
  const draft = { text: bench.output, setText: bench.setOutput }

  const applyCustom = async () => {
    if (await tools.applyCustom(draft, customRefinement)) setCustomRefinement('')
  }

  return (
    <div className="ms-refinements">
      <span className="ms-refinements-label"><PhosphorIcon className="bi bi-sliders" /> {t('mediaStudio.quickRefinements')}</span>
      {REFINEMENT_CATEGORIES.map(cat => (
        <div key={cat.category} className="ms-refinement-category">
          <span className="ms-refinement-category-label"><PhosphorIcon className={`bi ${cat.icon}`} /> {cat.category}</span>
          <div className="ms-refinement-pills">
            {cat.presets.map(p => (
              <button
                key={p.id}
                type="button"
                className={`ms-refinement-pill${refining === p.id ? ' loading' : ''}`}
                onClick={() => tools.applyPreset(draft, p.id)}
                disabled={refining !== null}
              >
                <PhosphorIcon className={`bi ${p.icon}`} />
                {p.label}
                {refining === p.id && <span className="pg-pill-spinner" />}
              </button>
            ))}
          </div>
        </div>
      ))}
      <div className="ms-custom-refine-row">
        <input
          type="text"
          className="ms-custom-refine-input"
          value={customRefinement}
          onChange={e => setCustomRefinement(e.target.value)}
          placeholder="Your own refinement instruction..."
          onKeyDown={e => { if (e.key === 'Enter') void applyCustom() }}
          disabled={refining !== null}
        />
        <button
          type="button"
          className="btn btn-primary btn-sm"
          onClick={applyCustom}
          disabled={!customRefinement.trim() || refining !== null}
        >
          {refining === 'custom' ? <span className="pg-pill-spinner" /> : <><PhosphorIcon className="bi bi-send" /> Apply</>}
        </button>
      </div>
    </div>
  )
}
