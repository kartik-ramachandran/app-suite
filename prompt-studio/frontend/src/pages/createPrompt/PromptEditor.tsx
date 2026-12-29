import { useState } from 'react'
import { useTranslation } from 'react-i18next'
import ReactMarkdown from 'react-markdown'
import OpenInAIButtons from '../../components/OpenInAIButtons'
import PhosphorIcon from '../../components/PhosphorIcon'
import CompareView from './CompareView'
import DiffView from './DiffView'
import { copyText, downloadPrompt, downloadSkill, hasVariables, textStats } from './promptTools'
import type { PromptDialog } from './types'
import type { PromptForm } from './usePromptForm'
import type { PromptHistory } from './usePromptHistory'
import type { QuickRefine } from './useQuickRefine'

interface PromptEditorProps {
  form: PromptForm
  history: PromptHistory
  refine: QuickRefine
  generating: boolean
  showPreview: boolean
  onShowPreview: (show: boolean) => void
  onOpenDialog: (dialog: PromptDialog) => void
}

/** The prompt text with its toolbar: edit or preview, version diff / compare, and export actions. */
export default function PromptEditor({ form, history, refine, generating, showPreview, onShowPreview, onOpenDialog }: PromptEditorProps) {
  const { t } = useTranslation()
  const [copied, setCopied] = useState(false)
  const { content } = form
  const hasContent = !!content.trim()
  const stats = textStats(content)

  const handleCopy = async () => {
    await copyText(content)
    setCopied(true)
    setTimeout(() => setCopied(false), 2000)
  }

  const compareView = history.compared && (
    <CompareView selected={history.compared.content} current={content} onClose={history.stopComparing} />
  )

  return (
    <>
      <div className="pg-content-toolbar">
        <label className="pg-label" style={{ margin: 0 }}>{t('createPrompt.promptContent')}</label>
        <div className="pg-content-actions">
          {history.items.length > 0 && (
            <div className="pg-toolbar-group">
              <button type="button" className="pg-btn-icon" onClick={history.undo} disabled={!history.canUndo} title="Undo (Ctrl+Z)">
                <PhosphorIcon className="bi bi-arrow-counterclockwise"></PhosphorIcon>
              </button>
              <button type="button" className="pg-btn-icon" onClick={history.redo} disabled={!history.canRedo} title="Redo (Ctrl+Y)">
                <PhosphorIcon className="bi bi-arrow-clockwise"></PhosphorIcon>
              </button>
            </div>
          )}

          <div className="pg-toggle-group">
            <button type="button" className={`pg-toggle-btn ${!showPreview ? 'active' : ''}`} onClick={() => onShowPreview(false)}>
              <PhosphorIcon className="bi bi-code"></PhosphorIcon> Edit
            </button>
            <button type="button" className={`pg-toggle-btn ${showPreview ? 'active' : ''}`} onClick={() => onShowPreview(true)}>
              <PhosphorIcon className="bi bi-eye"></PhosphorIcon> Preview
            </button>
          </div>

          {hasContent && (
            <>
              <div className="pg-action-bar-sep" />
              <button type="button" className="pg-btn pg-btn-outline pg-btn-sm" onClick={handleCopy}>
                <PhosphorIcon className={copied ? 'bi bi-check-lg' : 'bi bi-clipboard'}></PhosphorIcon> {copied ? 'Copied!' : 'Copy'}
              </button>
              <button type="button" className="pg-btn pg-btn-outline pg-btn-sm" onClick={() => onOpenDialog('share')}>
                <PhosphorIcon className="bi bi-share"></PhosphorIcon> Share
              </button>
            </>
          )}
        </div>
      </div>

      {/* Empty state */}
      {!hasContent && !generating && !refine.showDiff && (
        <div className="pg-empty-state">
          <PhosphorIcon className="bi bi-chat-square-text"></PhosphorIcon>
          <h3>Your prompt will appear here</h3>
          <p>Describe your intent, select goals, and generate.</p>
          <div className="pg-shortcuts-hints">
            <span><kbd>Ctrl</kbd>+<kbd>Enter</kbd> generate</span>
            <span><kbd>Ctrl</kbd>+<kbd>S</kbd> save</span>
          </div>
        </div>
      )}

      {/* Generating skeleton */}
      {generating && !hasContent && (
        <div className="pg-skeleton-block" style={{ marginTop: '0.5rem' }} />
      )}

      {/* The diff of the last refinement replaces the editor until it is accepted or reverted. */}
      {refine.showDiff && refine.previousContent ? (
        <>
          <DiffView previous={refine.previousContent} current={content} onRevert={refine.revert} onAccept={refine.closeDiff} />
          {compareView}
        </>
      ) : hasContent && (showPreview ? (
        <div className="pg-markdown-preview"><ReactMarkdown>{content}</ReactMarkdown></div>
      ) : (
        <>
          <textarea
            id="content"
            className="pg-textarea"
            value={content}
            onChange={(e) => form.setContent(e.target.value)}
            placeholder="Your AI-generated prompt will appear here, or write your own..."
            rows={10}
            style={{ borderRadius: 'var(--pg-radius-sm) var(--pg-radius-sm) 0 0', marginBottom: 0 }}
          />
          <div className="pg-editor-footer">
            <span>{stats.chars} chars</span>
            <span style={{ color: 'var(--pg-border)' }}>|</span>
            <span>{stats.words} words</span>
            <span style={{ color: 'var(--pg-border)' }}>|</span>
            <span>~{stats.tokens} tokens</span>
          </div>
        </>
      ))}

      {!refine.showDiff && compareView}

      {/* Contextual Action Bar */}
      {hasContent && !refine.showDiff && (
        <div className="pg-action-bar">
          <OpenInAIButtons content={content} size="sm" />
          <div className="pg-action-bar-sep" />
          <button type="button" className="pg-btn pg-btn-outline pg-btn-sm" onClick={() => onOpenDialog('variants')}>
            <PhosphorIcon className="bi bi-layout-three-columns"></PhosphorIcon> Variants
          </button>
          {hasVariables(content) && (
            <button type="button" className="pg-btn pg-btn-outline pg-btn-sm" onClick={() => onOpenDialog('variables')}>
              <PhosphorIcon className="bi bi-input-cursor-text"></PhosphorIcon> Fill Variables
            </button>
          )}
          <div className="pg-action-bar-sep" />
          <button type="button" className="pg-btn pg-btn-outline pg-btn-sm" onClick={() => downloadPrompt(form.name, content, 'txt')}>
            <PhosphorIcon className="bi bi-file-earmark-text"></PhosphorIcon> Export .txt
          </button>
          <button type="button" className="pg-btn pg-btn-outline pg-btn-sm" onClick={() => downloadPrompt(form.name, content, 'md')}>
            <PhosphorIcon className="bi bi-markdown"></PhosphorIcon> Export .md
          </button>
          <div className="pg-action-bar-sep" />
          <button type="button" className="pg-btn pg-btn-outline pg-btn-sm" onClick={() => onOpenDialog('templates')}>
            <PhosphorIcon className="bi bi-file-earmark-code"></PhosphorIcon> Templates
          </button>
          {history.items.length > 0 && (
            <button type="button" className="pg-btn pg-btn-outline pg-btn-sm" onClick={() => history.setShowPanel(true)}>
              <PhosphorIcon className="bi bi-clock-history"></PhosphorIcon> History ({history.items.length})
            </button>
          )}
          <div className="pg-action-bar-sep" />
          <button type="button" className="pg-btn pg-btn-outline pg-btn-sm" onClick={() => downloadSkill(form)}>
            <PhosphorIcon className="bi bi-lightning-charge"></PhosphorIcon> Download Skill
          </button>
        </div>
      )}
    </>
  )
}
