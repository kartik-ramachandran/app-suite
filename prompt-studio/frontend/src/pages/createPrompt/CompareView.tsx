import PhosphorIcon from '../../components/PhosphorIcon'
import './CreatePrompt.css'

/** Side-by-side view of a history version and the current prompt. */
export default function CompareView({ selected, current, onClose }: {
  selected: string
  current: string
  onClose: () => void
}) {
  return (
    <div className="pg-compare-view cp-flush cp-flush-top">
      <div className="pg-compare-header">
        <h4><PhosphorIcon className="bi bi-columns-gap"></PhosphorIcon> Compare Versions</h4>
        <button type="button" className="pg-btn pg-btn-secondary pg-btn-sm" onClick={onClose}>
          <PhosphorIcon className="bi bi-x"></PhosphorIcon> Close
        </button>
      </div>
      <div className="pg-compare-panels">
        <div className="pg-compare-panel"><h5>Selected Version</h5><div className="pg-compare-content">{selected}</div></div>
        <div className="pg-compare-panel"><h5>Current Version</h5><div className="pg-compare-content">{current}</div></div>
      </div>
    </div>
  )
}
