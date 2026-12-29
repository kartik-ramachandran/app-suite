import PhosphorIcon from '../../components/PhosphorIcon'
import type { HistoryItem } from './summary'
import type { InteractionMode } from './types'

interface CanvasOverlayProps {
  history: HistoryItem[]
  hasRun: boolean
  insight: string
  onRefreshInsight: () => void
  mode: InteractionMode
  onModeChange: (mode: InteractionMode) => void
  showGrid: boolean
  onToggleGrid: () => void
  onZoomIn: () => void
  canUndo: boolean
  onUndo: () => void
  onOptimizeLayout: () => void
}

/** Cards floating over the canvas: run history, workflow insight and the bottom toolbar. */
export default function CanvasOverlay({
  history, hasRun, insight, onRefreshInsight, mode, onModeChange, showGrid, onToggleGrid, onZoomIn, canUndo, onUndo, onOptimizeLayout,
}: CanvasOverlayProps) {
  return (
    <div className="cb-canvas-overlay">
      <div className="cb-history-card">
        <div className="cb-history-header">
          <h4>Run History</h4>
          <span className="cb-history-status">{hasRun ? 'All systems go' : 'Awaiting run'}</span>
        </div>
        <div className="cb-history-list">
          {history.map(item => (
            <div key={item.label} className="cb-history-item">
              <span className={`cb-history-dot ${item.status}`}></span>
              <div>
                <strong>{item.label}</strong>
                <span>{item.time}</span>
              </div>
            </div>
          ))}
        </div>
      </div>

      <div className="cb-insight-card">
        <div className="cb-insight-header">
          <h4>Workflow Insight</h4>
          <button type="button" className="cb-insight-refresh" onClick={onRefreshInsight} title="Refresh explanation">
            <PhosphorIcon className="bi bi-arrow-repeat"></PhosphorIcon>
          </button>
        </div>
        <p>{insight}</p>
      </div>

      <div className="cb-bottom-toolbar">
        <button type="button" className={mode === 'select' ? 'active' : ''} onClick={() => onModeChange('select')} title="Select mode"><PhosphorIcon className="bi bi-cursor"></PhosphorIcon></button>
        <button type="button" className={mode === 'pan' ? 'active' : ''} onClick={() => onModeChange('pan')} title="Pan mode"><PhosphorIcon className="bi bi-hand-index"></PhosphorIcon></button>
        <button type="button" onClick={onZoomIn} title="Zoom in"><PhosphorIcon className="bi bi-zoom-in"></PhosphorIcon></button>
        <button type="button" className={showGrid ? 'active' : ''} onClick={onToggleGrid} title="Toggle grid"><PhosphorIcon className="bi bi-grid-3x3-gap"></PhosphorIcon></button>
        <button type="button" onClick={onUndo} disabled={!canUndo}><PhosphorIcon className="bi bi-arrow-counterclockwise"></PhosphorIcon></button>
        <button type="button" onClick={onOptimizeLayout}><PhosphorIcon className="bi bi-arrow-repeat"></PhosphorIcon></button>
      </div>
    </div>
  )
}
