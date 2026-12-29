import { useMemo, useState } from 'react'
import PhosphorIcon from '../../components/PhosphorIcon'
import { getTemplatesByCategory, type MarkdownTemplate } from '../../services/markdownTemplates'
import './CreatePrompt.css'

/** Markdown template browser: pick a template, preview it, insert it into the editor. */
export default function TemplatesModal({ onInsert, onClose }: {
  onInsert: (template: MarkdownTemplate) => void
  onClose: () => void
}) {
  const [preview, setPreview] = useState<MarkdownTemplate | null>(null)
  const templatesByCategory = useMemo(() => getTemplatesByCategory(), [])

  return (
    <div className="modal-overlay" onClick={onClose}>
      <div className="modal-content modal-wide" onClick={(e) => e.stopPropagation()}>
        <div className="modal-header">
          <h3><PhosphorIcon className="bi bi-file-earmark-text"></PhosphorIcon> Markdown Templates</h3>
          <button type="button" className="btn-close" onClick={onClose}>
            <PhosphorIcon className="bi bi-x-lg"></PhosphorIcon>
          </button>
        </div>
        <div className="modal-body cp-tpl-body">
          {!preview ? (
            <div className="cp-tpl-categories">
              {Object.entries(templatesByCategory).map(([category, templates]) => (
                <div key={category}>
                  <h4 className="cp-tpl-category">{category}</h4>
                  <div className="cp-tpl-grid">
                    {templates.map((template) => (
                      <div key={template.id} className="cp-tpl-card" onClick={() => setPreview(template)}>
                        <div className="cp-tpl-icon">{template.icon}</div>
                        <h5 className="cp-tpl-name">{template.name}</h5>
                        <p className="cp-tpl-desc">{template.description}</p>
                      </div>
                    ))}
                  </div>
                </div>
              ))}
            </div>
          ) : (
            <div className="cp-tpl-preview">
              <button type="button" className="pg-btn pg-btn-outline pg-btn-sm cp-self-start" onClick={() => setPreview(null)}>
                <PhosphorIcon className="bi bi-arrow-left"></PhosphorIcon> Back to Templates
              </button>
              <div className="cp-tpl-preview-head">
                <div className="cp-tpl-preview-title-row">
                  <span className="cp-tpl-preview-icon">{preview.icon}</span>
                  <div>
                    <h4 className="cp-tpl-preview-name">{preview.name}</h4>
                    <p className="cp-tpl-preview-desc">{preview.description}</p>
                  </div>
                </div>
              </div>
              <div className="cp-tpl-source">
                <pre>{preview.template}</pre>
              </div>
              <button type="button" className="pg-btn pg-btn-primary cp-self-end" onClick={() => onInsert(preview)}>
                <PhosphorIcon className="bi bi-plus-circle"></PhosphorIcon> Insert Template
              </button>
            </div>
          )}
        </div>
      </div>
    </div>
  )
}
