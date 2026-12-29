import { useMemo } from 'react'
import PhosphorIcon from '../../components/PhosphorIcon'
import { computeDiff } from './computeDiff'
import './CreatePrompt.css'

/** Inline word diff of the last refinement, with Revert / Accept. Replaces the editor while open. */
export default function DiffView({ previous, current, onRevert, onAccept }: {
  previous: string
  current: string
  onRevert: () => void
  onAccept: () => void
}) {
  const parts = useMemo(() => computeDiff(previous, current), [previous, current])
  return (
    <div className="pg-diff-view cp-flush">
      <div className="pg-diff-header">
        <h4><PhosphorIcon className="bi bi-file-diff"></PhosphorIcon> Changes Made</h4>
        <div className="pg-diff-actions">
          <button type="button" className="pg-btn pg-btn-secondary pg-btn-sm" onClick={onRevert}>
            <PhosphorIcon className="bi bi-arrow-counterclockwise"></PhosphorIcon> Revert
          </button>
          <button type="button" className="pg-btn pg-btn-accent pg-btn-sm" onClick={onAccept}>
            <PhosphorIcon className="bi bi-check"></PhosphorIcon> Accept
          </button>
        </div>
      </div>
      <div className="pg-diff-content">
        {parts.map((part, i) => (
          <span key={i} className={`pg-diff-${part.type}`}>{part.text}</span>
        ))}
      </div>
    </div>
  )
}
