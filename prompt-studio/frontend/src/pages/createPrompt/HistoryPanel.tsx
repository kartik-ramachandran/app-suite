import PhosphorIcon from '../../components/PhosphorIcon'
import type { PromptHistory } from './usePromptHistory'

/** Slide-over list of this session's versions, each with Use and Compare. */
export default function HistoryPanel({ history }: { history: PromptHistory }) {
  const close = () => history.setShowPanel(false)
  return (
    <>
      <div className="pg-overlay" onClick={close}></div>
      <div className="pg-slide-over">
        <div className="pg-history-header">
          <h3><PhosphorIcon className="bi bi-clock-history"></PhosphorIcon> History</h3>
          <button type="button" className="pg-btn-icon" onClick={close}>
            <PhosphorIcon className="bi bi-x"></PhosphorIcon>
          </button>
        </div>
        <div className="pg-history-list">
          {history.items.map((item, index) => {
            const comparing = history.compareIndex === index
            return (
              <div key={item.id} className={`pg-history-item ${index === history.index ? 'active' : ''} ${comparing ? 'comparing' : ''}`}>
                <div className="pg-history-item-header">
                  <span className="pg-history-type">
                    <PhosphorIcon className={`bi ${item.type === 'generated' ? 'bi-lightning' : 'bi-pencil'}`}></PhosphorIcon>
                    {item.type === 'generated' ? 'Generated' : 'Refined'}
                  </span>
                  <span className="pg-history-time">{new Date(item.timestamp).toLocaleTimeString()}</span>
                </div>
                <div className="pg-history-preview">{item.content.substring(0, 120)}...</div>
                <div className="pg-history-actions">
                  <button type="button" className="pg-btn pg-btn-secondary pg-btn-sm" onClick={() => history.jumpTo(index)}>
                    <PhosphorIcon className="bi bi-check"></PhosphorIcon> Use
                  </button>
                  <button type="button" className={`pg-btn pg-btn-sm ${comparing ? 'pg-btn-accent' : 'pg-btn-secondary'}`} onClick={() => history.toggleCompare(index)}>
                    <PhosphorIcon className="bi bi-columns-gap"></PhosphorIcon> Compare
                  </button>
                </div>
              </div>
            )
          })}
        </div>
      </div>
    </>
  )
}
