import { useTranslation } from 'react-i18next'
import PhosphorIcon from '../../components/PhosphorIcon'
import type { PromptStyle } from '../createPrompt/types'
import { DraftActions, LensPicker, QuickRefinements, StyleSelect } from './BenchParts'
import { VIDEO_TYPES } from './options'
import type { VideoBench } from './useBenches'
import type { DraftTools } from './useDraftTools'
import type { LensChoice } from './useLensChoice'

interface VideoPanelProps {
  bench: VideoBench
  lens: LensChoice
  tools: DraftTools
  style: PromptStyle
  onStyleChange: (style: PromptStyle) => void
}

/** Video tab: type, topic, audience and the resulting script. */
export default function VideoPanel({ bench, lens, tools, style, onStyleChange }: VideoPanelProps) {
  const { t } = useTranslation()
  const { settings, update, goals, generating } = bench

  return (
    <div className="ms-panel">
      <div className="ms-panel-header">
        <div className="ms-panel-icon ms-panel-icon--video">
          <PhosphorIcon className="bi bi-camera-video" />
        </div>
        <div>
          <div className="ms-panel-title">Video Script Generator</div>
          <div className="ms-panel-sub">Create structured, engaging scripts for any video format</div>
        </div>
        <span className="ms-badge">Free</span>
      </div>

      <div className="ms-panel-body">
        {/* Video type */}
        <div>
          <div className="ms-label">Video Type</div>
          <div className="ms-vtype-grid">
            {VIDEO_TYPES.map(type => (
              <button
                key={type.value}
                className={`ms-vtype-card${settings.videoType === type.value ? ' selected' : ''}`}
                onClick={() => update({ videoType: type.value })}
              >
                <PhosphorIcon className={`bi ${type.icon} ms-vtype-icon`} />
                <span>{type.label}</span>
              </button>
            ))}
          </div>
        </div>

        {/* Topic */}
        <div>
          <div className="ms-label">{t('mediaStudio.videoTopic')} <span className="ms-required">*</span></div>
          <input className="ms-input" type="text" value={settings.topic}
            onChange={(e) => update({ topic: e.target.value })}
            placeholder={t('mediaStudio.videoTopicPlaceholder')} />
          <button
            type="button"
            className="ms-generate-btn ms-generate-btn--video mstudio-button"
            onClick={bench.choosePersona}
            disabled={lens.loading || !settings.topic.trim()}
          >
            {lens.loading
              ? <><div className="btn-spinner" /> Suggesting personas...</>
              : <><PhosphorIcon className="bi bi-person-bounding-box" /> Choose Persona →</>}
          </button>
          {goals.selected.length > 0 && (
            <div className="mstudio-row-2">
              {goals.selected.map((g, i) => (
                <span key={i} className="ms-goal-tag">
                  <PhosphorIcon className="bi bi-check2" /> {g}
                  <button type="button" onClick={() => goals.removeAt(i)} aria-label="Remove goal"><PhosphorIcon className="bi bi-x" /></button>
                </span>
              ))}
            </div>
          )}
        </div>

        {/* Duration + Tone */}
        <div className="ms-row-2">
          <div>
            <div className="ms-label">{t('mediaStudio.duration')}</div>
            <input className="ms-input" type="number" value={settings.duration}
              onChange={(e) => update({ duration: e.target.value })}
              placeholder="60" />
          </div>
          <div>
            <div className="ms-label">{t('mediaStudio.tone')}</div>
            <select className="ms-select" value={settings.tone}
              onChange={(e) => update({ tone: e.target.value })}>
              <option value="professional">Professional</option>
              <option value="casual">Casual</option>
              <option value="enthusiastic">Enthusiastic</option>
              <option value="educational">Educational</option>
              <option value="humorous">Humorous</option>
              <option value="inspirational">Inspirational</option>
            </select>
          </div>
        </div>

        {/* Audience */}
        <div>
          <div className="ms-label">{t('mediaStudio.targetAudience')}</div>
          <input className="ms-input" type="text" value={settings.targetAudience}
            onChange={(e) => update({ targetAudience: e.target.value })}
            placeholder={t('mediaStudio.targetAudiencePlaceholder')} />
        </div>

        <StyleSelect value={style} onChange={onStyleChange} />

        <LensPicker lens={lens} loadingGoals={goals.loading} onSuggestGoals={bench.suggestGoals} buttonClass="ms-generate-btn--video" />

        {/* Key points */}
        <div>
          <div className="ms-label">{t('mediaStudio.keyPoints')} <span className="ms-optional">(optional)</span></div>
          <textarea className="ms-textarea" value={settings.keyPoints}
            onChange={(e) => update({ keyPoints: e.target.value })}
            placeholder={t('mediaStudio.keyPointsPlaceholder')}
            rows={4} />
        </div>

        {goals.selected.length > 0 && (
          <button
            className="ms-generate-btn ms-generate-btn--video"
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
                <span className="ms-result-title"><PhosphorIcon className="bi bi-camera-video" /> Your Video Script</span>
                <DraftActions tools={tools} text={bench.output} category="Video Script" name={settings.topic || 'Video Script'} copyLabel={t('mediaStudio.copyPrompt')} />
              </div>
              <div className="ms-result-body ms-result-body--prose">{bench.output}</div>
            </div>
            <QuickRefinements tools={tools} bench={bench} />
          </>
        )}
      </div>
    </div>
  )
}
