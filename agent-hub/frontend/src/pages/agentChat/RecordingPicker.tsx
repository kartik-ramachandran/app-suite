import PhosphorIcon from '../../components/PhosphorIcon'
import type { Recording } from './types'

/** Choose a Signal recording for the agent to answer from. */
export default function RecordingPicker({ recordings, onPick, onClose }: {
  recordings: Recording[]
  onPick: (recording: Recording) => void
  onClose: () => void
}) {
  return (
    <div className="ac-modal-overlay" onClick={onClose}>
      <div className="ac-modal" onClick={e => e.stopPropagation()}>
        <div className="ac-modal-head">
          <h3><PhosphorIcon className="bi bi-soundwave" /> Talk to a recording</h3>
          <button onClick={onClose}><PhosphorIcon className="bi bi-x-lg" /></button>
        </div>
        <p className="ac-modal-sub">Pick a Signal recording. The agent will answer using its transcript and analyses.</p>
        <div className="ac-modal-list">
          {recordings.length === 0 ? (
            <div className="ac-modal-empty">No recordings yet. Process one in Signal first.</div>
          ) : recordings.map(s => (
            <button
              key={s.sessionId}
              className="ac-modal-item"
              onClick={() => onPick(s)}
            >
              <PhosphorIcon className="bi bi-soundwave" />
              <div>
                <div className="ac-modal-item-title">{s.sourceLabel || 'Recording'}</div>
                <div className="ac-modal-item-meta">{s.tools.length} {s.tools.length === 1 ? 'analysis' : 'analyses'}</div>
              </div>
            </button>
          ))}
        </div>
      </div>
    </div>
  )
}
