import { Link } from 'react-router-dom'
import { useTranslation } from 'react-i18next'
import FileUpload from '../../components/FileUpload'
import PhosphorIcon from '../../components/PhosphorIcon'
import HistoryPanel from './HistoryPanel'
import PromptEditor from './PromptEditor'
import QuickRefinements from './QuickRefinements'
import type { PromptDialog, WizardStep } from './types'
import type { PromptForm } from './usePromptForm'
import type { PromptGeneration } from './usePromptGeneration'
import type { PromptHistory } from './usePromptHistory'
import type { QuickRefine } from './useQuickRefine'

interface PromptStepProps {
  form: PromptForm
  generation: PromptGeneration
  history: PromptHistory
  refine: QuickRefine
  /** Id of the prompt being edited, or null when creating. */
  editId: string | null
  showPreview: boolean
  onShowPreview: (show: boolean) => void
  onOpenDialog: (dialog: PromptDialog) => void
  onStep: (step: WizardStep) => void
}

/** Step 4: the finished prompt — edit, refine, run and save. */
export default function PromptStep({
  form, generation, history, refine, editId, showPreview, onShowPreview, onOpenDialog, onStep,
}: PromptStepProps) {
  const { t } = useTranslation()
  const hasContent = !!form.content.trim()
  return (
    <div className="mobile-prompt-builder-shell" style={{ maxWidth: '1100px', margin: '0 auto', width: '100%', padding: '0 1.5rem', display: 'flex', flexDirection: 'column', gap: '1rem' }}>
      <div className="pg-card">
        <PromptEditor
          form={form}
          history={history}
          refine={refine}
          generating={generation.generating}
          showPreview={showPreview}
          onShowPreview={onShowPreview}
          onOpenDialog={onOpenDialog}
        />
        {hasContent && <QuickRefinements refine={refine} />}
      </div>

      {/* Action bar */}
      <div className="pg-panel-actions">
        <button type="button" className="pg-btn pg-btn-secondary" onClick={() => onStep(3)}>
          <PhosphorIcon className="bi bi-arrow-left"></PhosphorIcon> Back
        </button>
        <button type="button" className="pg-btn pg-btn-secondary" onClick={() => onStep(1)}>
          Start Over
        </button>
        {hasContent && (
          <>
            <button type="button" className="pg-btn pg-btn-secondary" onClick={generation.suggestRefinements} disabled={generation.loadingSuggestions}>
              <PhosphorIcon className="bi bi-lightbulb"></PhosphorIcon> Refine
            </button>
            <button type="button" className="pg-btn pg-btn-run" onClick={() => onOpenDialog('run')}>
              <PhosphorIcon className="bi bi-play-fill"></PhosphorIcon> Run
            </button>
          </>
        )}
        <div style={{ flex: 1 }}></div>
        <Link to="/dashboard" className="pg-btn pg-btn-secondary">
          {t('common.cancel')}
        </Link>
        <button type="button" className="pg-btn pg-btn-accent" onClick={form.save} disabled={!hasContent || !form.name.trim()}>
          <PhosphorIcon className="bi bi-floppy"></PhosphorIcon> {editId ? t('common.update') : t('common.save')}
        </button>
      </div>

      {/* Context Files */}
      {editId && <FileUpload entityType="prompt" entityId={editId} />}

      {history.showPanel && history.items.length > 0 && <HistoryPanel history={history} />}
    </div>
  )
}
