import { useTranslation } from 'react-i18next'
import PhosphorIcon from '../../components/PhosphorIcon'
import type { PromptStyle } from '../createPrompt/types'
import { DraftActions, LensPicker, QuickRefinements, StyleSelect } from './BenchParts'
import { PLATFORMS, RATIOS, STYLES } from './options'
import type { ImageBench } from './useBenches'
import type { DraftTools } from './useDraftTools'
import type { LensChoice } from './useLensChoice'

interface ImagePanelProps {
  bench: ImageBench
  lens: LensChoice
  tools: DraftTools
  style: PromptStyle
  onStyleChange: (style: PromptStyle) => void
}

/** Image tab: platform, subject, look and the resulting prompt. */
export default function ImagePanel({ bench, lens, tools, style, onStyleChange }: ImagePanelProps) {
  const { t } = useTranslation()
  const { settings, update, goals, generating } = bench
  const platformLabel = PLATFORMS.find(p => p.value === settings.platform)?.label ?? ''

  return (
    <div className="ms-panel">
      <div className="ms-panel-header">
        <div className="ms-panel-icon ms-panel-icon--image">
          <PhosphorIcon className="bi bi-image" />
        </div>
        <div>
          <div className="ms-panel-title">Image Prompt Generator</div>
          <div className="ms-panel-sub">Craft the perfect prompt for any AI image platform</div>
        </div>
        <span className="ms-badge">Free</span>
      </div>

      <div className="ms-panel-body">
        {/* Platform */}
        <div>
          <div className="ms-label">{t('mediaStudio.platform')}</div>
          <div className="ms-platform-grid">
            {PLATFORMS.map(p => (
              <button
                key={p.value}
                data-platform={p.value}
                className={`ms-platform-card${settings.platform === p.value ? ' selected' : ''}`}
                onClick={() => update({ platform: p.value })}
              >
                <PhosphorIcon className={`bi ${p.icon} ms-platform-icon`} />
                <div className="ms-platform-name">{p.label}</div>
                <div className="ms-platform-desc">{p.desc}</div>
              </button>
            ))}
          </div>
        </div>

        {/* Subject */}
        <div>
          <div className="ms-label">What do you want to create? <span className="ms-required">*</span></div>
          <textarea
            className="ms-textarea ms-textarea-lg"
            value={settings.subject}
            onChange={(e) => update({ subject: e.target.value })}
            placeholder="E.g., A majestic dragon soaring over ancient snow-capped mountains at golden hour..."
            rows={3}
          />
          <button
            type="button"
            className="ms-generate-btn mstudio-button"
            onClick={bench.choosePersona}
            disabled={lens.loading || !settings.subject.trim()}
          >
            {lens.loading
              ? <><div className="btn-spinner" /> Suggesting personas...</>
              : <><PhosphorIcon className="bi bi-person-bounding-box" /> Choose Persona →</>}
          </button>
        </div>

        {/* Style chips */}
        <div>
          <div className="ms-label">{t('mediaStudio.style')}</div>
          <div className="ms-chip-row">
            {STYLES.map(s => (
              <button
                key={s.value}
                className={`ms-chip${settings.style === s.value ? ' selected' : ''}`}
                onClick={() => update({ style: s.value })}
              >
                <PhosphorIcon className={`bi ${s.icon}`} />
                {s.label}
              </button>
            ))}
          </div>
        </div>

        {/* Aspect ratio */}
        <div>
          <div className="ms-label">{t('mediaStudio.aspectRatio')}</div>
          <div className="ms-ratio-grid">
            {RATIOS.map(r => (
              <button
                key={r.value}
                className={`ms-ratio-btn${settings.aspectRatio === r.value ? ' selected' : ''}`}
                onClick={() => update({ aspectRatio: r.value })}
              >
                <div className="ms-ratio-preview" style={{ width: r.w, height: r.h }} />
                <span className="ms-ratio-label">{r.value}</span>
              </button>
            ))}
          </div>
        </div>

        {/* Advanced row */}
        <div className="ms-row-3">
          <div>
            <div className="ms-label">{t('mediaStudio.lighting')}</div>
            <input className="ms-input" type="text" value={settings.lighting}
              onChange={(e) => update({ lighting: e.target.value })}
              placeholder={t('mediaStudio.lightingPlaceholder')} />
          </div>
          <div>
            <div className="ms-label">{t('mediaStudio.cameraAngle')}</div>
            <input className="ms-input" type="text" value={settings.cameraAngle}
              onChange={(e) => update({ cameraAngle: e.target.value })}
              placeholder={t('mediaStudio.cameraAnglePlaceholder')} />
          </div>
          <div>
            <div className="ms-label">{t('mediaStudio.mood')}</div>
            <input className="ms-input" type="text" value={settings.mood}
              onChange={(e) => update({ mood: e.target.value })}
              placeholder={t('mediaStudio.moodPlaceholder')} />
          </div>
        </div>

        <div className="ms-row-2">
          <StyleSelect value={style} onChange={onStyleChange} />
        </div>

        <LensPicker lens={lens} loadingGoals={goals.loading} onSuggestGoals={bench.suggestGoals} />

        {/* Additional details */}
        <div>
          <div className="ms-label">{t('mediaStudio.additionalDetails')} <span className="ms-optional">(optional)</span></div>
          <textarea
            className="ms-textarea"
            value={settings.details}
            onChange={(e) => update({ details: e.target.value })}
            placeholder={t('mediaStudio.additionalDetailsPlaceholder')}
            rows={2}
          />
        </div>

        {goals.selected.length > 0 && (
          <button
            className="ms-generate-btn"
            onClick={bench.generate}
            disabled={generating}
          >
            {generating
              ? <><div className="btn-spinner" /> {t('mediaStudio.generating')}</>
              : <><PhosphorIcon className="bi bi-magic" /> {t('mediaStudio.generate')}</>}
          </button>
        )}

        {bench.output && (
          <>
            <div className="ms-result">
              <div className="ms-result-header">
                <span className="ms-result-title"><PhosphorIcon className="bi bi-stars" /> Optimised for {platformLabel}</span>
                <DraftActions tools={tools} text={bench.output} category="Image Generation" name={settings.subject || 'Image Prompt'} copyLabel={t('mediaStudio.copyPrompt')} />
              </div>
              <pre className="ms-result-body">{bench.output}</pre>
            </div>
            <QuickRefinements tools={tools} bench={bench} />
          </>
        )}
      </div>
    </div>
  )
}
