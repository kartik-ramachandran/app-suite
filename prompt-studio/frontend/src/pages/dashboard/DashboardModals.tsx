import { useState } from 'react'
import { useTranslation } from 'react-i18next'
import PhosphorIcon from '../../components/PhosphorIcon'
import type { ImportedPrompt, Prompt, PromptCollection } from './types'

export function CollectionPickerModal({ collections, onPick, onClose }: {
  collections: PromptCollection[]
  onPick: (collectionId: string) => void
  onClose: () => void
}) {
  return (
    <div className="modal-overlay" onClick={onClose}>
      <div className="modal-content gpd-modal gpd-modal-narrow" onClick={e => e.stopPropagation()}>
        <div className="modal-header">
          <h2>Add to Collection</h2>
          <button className="modal-close" onClick={onClose} aria-label="Close"><PhosphorIcon className="bi bi-x" /></button>
        </div>
        <div className="modal-body">
          {collections.length === 0 ? (
            <p className="gpd-modal-empty">No collections yet. <a href="/collections" className="gpd-modal-link">Create one first.</a></p>
          ) : (
            <div className="gpd-collection-list">
              {collections.map(c => (
                <button key={c.id} onClick={() => onPick(c.id)} className="gpd-collection-btn">
                  <span className="gpd-collection-emoji">{c.emoji || '📁'}</span>
                  {c.name}
                </button>
              ))}
            </div>
          )}
        </div>
      </div>
    </div>
  )
}

export function ConfirmModal({ message, confirmText, onConfirm, onCancel }: {
  message: string
  confirmText: string
  onConfirm: () => void
  onCancel: () => void
}) {
  const { t } = useTranslation()
  return (
    <div className="modal-overlay" onClick={onCancel}>
      <div className="modal-content confirm-modal" onClick={e => e.stopPropagation()}>
        <div className="modal-header"><h2><PhosphorIcon className="bi bi-exclamation-triangle" /> {t('common.confirm')}</h2></div>
        <div className="modal-body"><p className="confirm-message">{message}</p></div>
        <div className="modal-footer">
          <button className="btn btn-secondary" onClick={onCancel}>{t('common.cancel')}</button>
          <button className={`btn ${confirmText === 'Delete' ? 'btn-danger' : 'btn-primary'}`} onClick={onConfirm}>{confirmText}</button>
        </div>
      </div>
    </div>
  )
}

export function RecyclerModal({ deletedPrompts, onRestore, onPermanentDelete, onClose }: {
  deletedPrompts: Prompt[]
  onRestore: (id: number) => void
  onPermanentDelete: (id: number) => void
  onClose: () => void
}) {
  return (
    <div className="modal-overlay" onClick={onClose}>
      <div className="modal-content gpd-modal" onClick={e => e.stopPropagation()}>
        <div className="modal-header"><h2><PhosphorIcon className="bi bi-recycle" /> Recycler</h2>
          <button className="modal-close" onClick={onClose}><PhosphorIcon className="bi bi-x-lg" /></button>
        </div>
        <div className="modal-body">
          {deletedPrompts.length === 0
            ? <p className="gpd-recycler-empty">No deleted prompts</p>
            : <div className="recycler-list">{deletedPrompts.map(p => (
              <div key={p.id} className="recycler-item">
                <div className="recycler-info">
                  <h3>{p.name}</h3>
                  {p.category && <span className="prompt-category">{p.category}</span>}
                  <p className="gpd-recycler-date">Deleted: {new Date(p.updatedAt).toLocaleString()}</p>
                </div>
                <div className="recycler-actions">
                  <button className="btn btn-success gpd-recycler-btn" onClick={() => onRestore(p.id)}><PhosphorIcon className="bi bi-arrow-counterclockwise" /> Restore</button>
                  <button className="btn btn-danger gpd-recycler-btn" onClick={() => onPermanentDelete(p.id)}><PhosphorIcon className="bi bi-trash" /> Delete Forever</button>
                </div>
              </div>
            ))}</div>}
        </div>
      </div>
    </div>
  )
}

export function ImportModal({ file, preview, importing, onFile, onClear, onConfirm, onHide, onCancel }: {
  file: File | null
  preview: ImportedPrompt[]
  importing: boolean
  onFile: (file: File) => void
  onClear: () => void
  onConfirm: () => void
  /** Hide the modal, keeping any picked file. */
  onHide: () => void
  /** Close and discard any picked file. */
  onCancel: () => void
}) {
  const { t } = useTranslation()
  const [dragOver, setDragOver] = useState(false)
  const browse = () => {
    const i = document.createElement('input')
    i.type = 'file'
    i.accept = '.json,.csv'
    i.onchange = e => { const f = (e.target as HTMLInputElement).files?.[0]; if (f) onFile(f) }
    i.click()
  }

  return (
    <div className="modal-overlay" onClick={() => { if (!importing) onHide() }}>
      <div className="modal-content modal-wide gpd-modal" onClick={e => e.stopPropagation()}>
        <div className="modal-header">
          <h2><PhosphorIcon className="bi bi-upload" /> {t('common.upload')}</h2>
          <button type="button" className="btn-close" onClick={onHide} disabled={importing}><PhosphorIcon className="bi bi-x-lg" /></button>
        </div>
        <div className="modal-body">
          {!file ? (
            <div className="gpd-import-pad">
              <div
                className={`gpd-import-drop${dragOver ? ' is-over' : ''}`}
                onDragOver={e => { e.preventDefault(); setDragOver(true) }}
                onDragLeave={() => setDragOver(false)}
                onDrop={e => { e.preventDefault(); setDragOver(false); const f = e.dataTransfer.files[0]; if (f) onFile(f) }}
                onClick={browse}
              >
                <PhosphorIcon className="bi bi-cloud-upload gpd-import-icon" />
                <h3 className="gpd-import-title">Drop your file here or click to browse</h3>
                <p className="gpd-import-sub">Supports JSON and CSV formats</p>
              </div>
            </div>
          ) : (
            <div>
              <div className="gpd-import-file">
                <div>
                  <PhosphorIcon className="bi bi-file-earmark-text gpd-import-file-icon" />
                  <strong>{file.name}</strong>
                  <span className="gpd-import-found">{preview.length} prompt(s) found</span>
                </div>
                <button type="button" className="btn btn-secondary btn-sm" onClick={onClear} disabled={importing}><PhosphorIcon className="bi bi-x" /> Remove</button>
              </div>
              <div className="gpd-import-preview">
                {preview.map((p, i) => (
                  <div key={i} className="gpd-import-item">
                    <div className="gpd-import-item-head">
                      <strong>{p.name}</strong>
                      {p.category && <span className="gpd-import-category">{p.category}</span>}
                    </div>
                    <p className="gpd-import-content">{p.content}</p>
                  </div>
                ))}
              </div>
            </div>
          )}
        </div>
        <div className="modal-footer">
          <button className="btn btn-secondary" onClick={onCancel} disabled={importing}>{t('common.cancel')}</button>
          {file && (
            <button className="btn btn-primary" onClick={onConfirm} disabled={importing || !preview.length}>
              {importing ? <><span className="pg-pill-spinner" /> Importing…</> : <><PhosphorIcon className="bi bi-check-lg" /> Import {preview.length} Prompt{preview.length !== 1 ? 's' : ''}</>}
            </button>
          )}
        </div>
      </div>
    </div>
  )
}
