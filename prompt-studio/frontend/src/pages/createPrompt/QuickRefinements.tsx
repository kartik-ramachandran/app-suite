import { useTranslation } from 'react-i18next'
import PhosphorIcon from '../../components/PhosphorIcon'
import Tooltip from '../../components/Tooltip'
import { REFINEMENT_CATEGORIES } from '../../data/refinementCategories'
import type { QuickRefine } from './useQuickRefine'

/** Preset refinement pills and the custom instruction box. */
export default function QuickRefinements({ refine }: { refine: QuickRefine }) {
  const { t } = useTranslation()
  const { refining, customInstruction } = refine
  return (
    <div className="pg-refine-section">
      <label className="pg-refinements-label"><PhosphorIcon className="bi bi-sliders"></PhosphorIcon> {t('createPrompt.quickRefine')}</label>
      {REFINEMENT_CATEGORIES.map(cat => (
        <div key={cat.category} className="pg-refinement-category">
          <span className="pg-refinement-category-label">
            <PhosphorIcon className={`bi ${cat.icon}`}></PhosphorIcon> {cat.category}
            {cat.category === 'Techniques' && (
              <span style={{ fontSize: '0.65rem', color: 'var(--pg-text-light)', fontWeight: 400, marginLeft: '0.4rem', opacity: 0.7 }}>
                · hover for details
              </span>
            )}
          </span>
          <div className="pg-refinement-pills">
            {cat.presets.map(preset => (
              <Tooltip key={preset.id} text={preset.tooltip ?? ''}>
                <button
                  type="button"
                  className={`pg-refinement-pill ${refining === preset.id ? 'loading' : ''}`}
                  onClick={() => refine.applyPreset(preset.id)}
                  disabled={refining !== null}
                >
                  <PhosphorIcon className={`bi ${preset.icon}`}></PhosphorIcon> {preset.label}
                  {refining === preset.id && <span className="pg-pill-spinner"></span>}
                </button>
              </Tooltip>
            ))}
          </div>
        </div>
      ))}
      <div className="pg-custom-refine">
        <div className="pg-custom-refine-row">
          <input
            type="text"
            className="pg-custom-refine-input"
            value={customInstruction}
            onChange={(e) => refine.setCustomInstruction(e.target.value)}
            placeholder="Custom refinement instruction..."
            onKeyDown={(e) => { if (e.key === 'Enter') { e.preventDefault(); void refine.applyCustom() } }}
          />
          <button
            type="button"
            className="pg-btn pg-btn-accent pg-btn-sm"
            onClick={refine.applyCustom}
            disabled={!customInstruction.trim() || refining !== null}
          >
            <PhosphorIcon className="bi bi-send"></PhosphorIcon> Apply
          </button>
        </div>
      </div>
    </div>
  )
}
