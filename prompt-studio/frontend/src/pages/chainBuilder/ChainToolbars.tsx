import type { ReactNode } from 'react'
import PhosphorIcon from '../../components/PhosphorIcon'
import type { CanvasView } from './useCanvasView'
import type { ChainCommands } from './useChainCommands'
import type { ChainDocument } from './useChainDocument'

interface ChainTopbarProps {
  doc: ChainDocument
  /** False while the chain has never been saved. */
  isSaved: boolean
  canUndo: boolean
  onUndo: () => void
  onToggleRunPanel: () => void
  onShare: () => void
}

/** The bar above the canvas: name, save state, undo / save / test / share. */
export function ChainTopbar({ doc, isSaved, canUndo, onUndo, onToggleRunPanel, onShare }: ChainTopbarProps) {
  const { saving } = doc
  return (
    <div className="cb-builder-topbar">
      <div className="cb-builder-identity">
        <div className="cb-builder-name-wrap">
          <input
            className="cb-builder-name"
            type="text"
            value={doc.name}
            onChange={(e) => doc.setName(e.target.value)}
            placeholder="My Workflow"
          />
          <button type="button" className="cb-topbar-icon-btn" title="Rename workflow">
            <PhosphorIcon className="bi bi-pencil"></PhosphorIcon>
          </button>
        </div>
        <span className="cb-status-pill">{isSaved ? 'Saved' : 'Draft'}</span>
        <span className="cb-save-status">{saving ? 'Saving changes...' : 'All changes saved'}</span>
      </div>

      <div className="cb-builder-actions">
        <button type="button" className="cb-topbar-icon-btn" onClick={onUndo} disabled={!canUndo} title="Undo">
          <PhosphorIcon className="bi bi-arrow-counterclockwise"></PhosphorIcon>
        </button>
        <button type="button" className="cb-topbar-primary-btn" onClick={doc.save} disabled={saving}>
          <PhosphorIcon className="bi bi-floppy"></PhosphorIcon>
          <span>{saving ? 'Saving...' : 'Save'}</span>
        </button>
        <button type="button" className="cb-topbar-secondary-btn" onClick={onToggleRunPanel}>
          <PhosphorIcon className="bi bi-beaker"></PhosphorIcon>
          <span>Test</span>
        </button>
        <button type="button" className="cb-topbar-secondary-btn" onClick={onShare}>
          <PhosphorIcon className="bi bi-share"></PhosphorIcon>
          <span>Share</span>
        </button>
      </div>
    </div>
  )
}

/** An icon that turns into a spinner while the AI is working. */
function BusyIcon({ busy, spinnerClass, children }: { busy: boolean; spinnerClass: string; children: ReactNode }) {
  return busy ? <div className={`btn-spinner ${spinnerClass}`}></div> : <>{children}</>
}

interface CanvasTopToolsProps {
  commands: ChainCommands
  zoom: number
  onZoomChange: CanvasView['setZoom']
  onToggleRunPanel: () => void
  onFit: () => void
  onCentre: () => void
  onExport: () => void
}

/** Command bar with its quick actions, and the zoom panel. */
export function CanvasTopTools({ commands, zoom, onZoomChange, onToggleRunPanel, onFit, onCentre, onExport }: CanvasTopToolsProps) {
  const { aiLoading } = commands
  return (
    <div className="cb-canvas-top-tools">
      <div className="cb-command-stack">
        <div className="cb-command-bar">
          <PhosphorIcon className="bi bi-stars"></PhosphorIcon>
          <input
            type="text"
            value={commands.prompt}
            onChange={(e) => commands.setPrompt(e.target.value)}
            onKeyDown={(e) => { if (e.key === 'Enter') void commands.submit() }}
            placeholder="Type / to add nodes, ask AI, or automate..."
          />
          <span className="cb-command-hint">Ctrl+K</span>
          <button type="button" className="cb-command-submit" onClick={commands.submit} disabled={aiLoading}>
            <BusyIcon busy={aiLoading} spinnerClass="cb-spinner-14"><PhosphorIcon className="bi bi-arrow-right"></PhosphorIcon></BusyIcon>
          </button>
        </div>

        <div className="cb-quick-actions">
          <button type="button" className="cb-quick-action" onClick={commands.autoConnect} disabled={aiLoading}>
            <BusyIcon busy={aiLoading} spinnerClass="cb-spinner-12"><PhosphorIcon className="bi bi-magic"></PhosphorIcon></BusyIcon> Auto-connect
          </button>
          <button type="button" className="cb-quick-action" onClick={commands.optimizeLayout} disabled={aiLoading}>
            <BusyIcon busy={aiLoading} spinnerClass="cb-spinner-12"><PhosphorIcon className="bi bi-stars"></PhosphorIcon></BusyIcon> Optimize
          </button>
          <button type="button" className="cb-quick-action" onClick={commands.explain}><PhosphorIcon className="bi bi-lightbulb"></PhosphorIcon> Explain</button>
          <button type="button" className="cb-quick-action cb-quick-action-primary" onClick={onToggleRunPanel}><PhosphorIcon className="bi bi-play-circle"></PhosphorIcon> Run test</button>
        </div>
      </div>

      <div className="cb-zoom-panel">
        <PhosphorIcon className="bi bi-search"></PhosphorIcon>
        <input type="range" min="50" max="150" value={zoom} onChange={(e) => onZoomChange(parseInt(e.target.value))} />
        <span>{zoom}%</span>
        <button type="button" className="cb-topbar-icon-btn" onClick={onFit} title="Fit workflow to canvas"><PhosphorIcon className="bi bi-bounding-box"></PhosphorIcon></button>
        <button type="button" className="cb-topbar-icon-btn" onClick={onCentre} title="Center canvas"><PhosphorIcon className="bi bi-aspect-ratio"></PhosphorIcon></button>
        <button type="button" className="cb-topbar-icon-btn" onClick={onExport} title="Download workflow snapshot"><PhosphorIcon className="bi bi-camera"></PhosphorIcon></button>
      </div>
    </div>
  )
}
