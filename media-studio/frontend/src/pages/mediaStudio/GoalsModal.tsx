import { useTranslation } from 'react-i18next'
import PhosphorIcon from '../../components/PhosphorIcon'
import type { GoalPicker } from './useGoalPicker'

interface GoalsModalProps {
  goals: GoalPicker
  /** The bench is generating: the dialog is locked meanwhile. */
  busy: boolean
  title: string
  /** What the goals are for, shown after the count. */
  purpose: string
  contextPlaceholder: string
  onGenerate: () => void
}

/** Tick the suggested goals, add context, and generate. Renders nothing while closed. */
export default function GoalsModal({ goals, busy, title, purpose, contextPlaceholder, onGenerate }: GoalsModalProps) {
  const { t } = useTranslation()
  if (!goals.isOpen) return null

  const { selected } = goals
  const close = () => goals.setIsOpen(false)
  return (
    <div className="modal-overlay" onClick={() => { if (!busy) close() }}>
      <div className="modal-content mstudio-card" onClick={(e) => e.stopPropagation()}>
        <div className="modal-header">
          <h2><PhosphorIcon className="bi bi-list-check"></PhosphorIcon> {title}</h2>
          <button className="modal-close" onClick={close} disabled={busy}><PhosphorIcon className="bi bi-x"></PhosphorIcon></button>
        </div>
        <div className="modal-body">
          <p style={{ marginBottom: '1rem', color: 'var(--pg-text-light)' }}>
            {selected.length} goal{selected.length !== 1 ? 's' : ''} selected — {purpose}
          </p>
          <div className="pg-goals-list mstudio-block-2">
            {goals.suggestions.map((goal, i) => (
              <label key={i} className={`pg-goal-item ${selected.includes(goal) ? 'selected' : ''}`}>
                <input type="checkbox" checked={selected.includes(goal)} onChange={() => goals.toggle(goal)} disabled={busy} />
                <span className="pg-goal-number">{i + 1}.</span>
                <span className="pg-goal-text">{goal}</span>
              </label>
            ))}
          </div>
          <div className="pg-form-group">
            <label className="pg-label">Additional Context <span className="mstudio-note-5">(optional)</span></label>
            <input type="text" className="pg-input" value={goals.additionalContext}
              onChange={(e) => goals.setAdditionalContext(e.target.value)}
              placeholder={contextPlaceholder}
              disabled={busy} />
          </div>
        </div>
        <div className="modal-footer mstudio-row-3">
          <button type="button" className="btn btn-secondary" onClick={close} disabled={busy}>{t('common.cancel')}</button>
          <button
            type="button"
            className="btn btn-primary"
            disabled={selected.length === 0 || busy}
            onClick={() => { close(); onGenerate() }}
          >
            {busy
              ? <><span className="pg-pill-spinner"></span> {t('mediaStudio.generating')}</>
              : <><PhosphorIcon className="bi bi-magic"></PhosphorIcon> {t('mediaStudio.generate')}</>}
          </button>
        </div>
      </div>
    </div>
  )
}
