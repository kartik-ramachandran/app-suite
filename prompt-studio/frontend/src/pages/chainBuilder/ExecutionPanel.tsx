import { useTranslation } from 'react-i18next'
import PhosphorIcon from '../../components/PhosphorIcon'
import { NODE_COLORS, NODE_ICONS } from './nodeCategories'
import type { ExecutionResult } from './types'

interface ExecutionPanelProps {
  input: string
  onInputChange: (value: string) => void
  executing: boolean
  /** False until the workflow has been saved (execution runs server-side by id). */
  canRun: boolean
  result: ExecutionResult | null
  onRun: () => void
  onClose: () => void
}

/** Floating "Execute Workflow" panel: input box, run button and per-step results. */
export default function ExecutionPanel({ input, onInputChange, executing, canRun, result, onRun, onClose }: ExecutionPanelProps) {
  const { t } = useTranslation()
  return (
    <div className="cb-exec-panel cb-exec-panel-floating">
      <div className="cb-exec-header">
        <h4><PhosphorIcon className="bi bi-play-fill"></PhosphorIcon> Execute Workflow</h4>
        <button className="cb-exec-close" onClick={() => onClose()}><PhosphorIcon className="bi bi-x-lg"></PhosphorIcon></button>
      </div>

      <div className="cb-exec-body">
        <div className="cb-form-group">
          <label>Input</label>
          <textarea value={input} onChange={(e) => onInputChange(e.target.value)} rows={4} placeholder="Enter text to process through the workflow..." />
        </div>
        <button className="btn btn-primary cb-exec-run-btn" onClick={onRun} disabled={executing || !canRun}>
          {executing ? <><div className="btn-spinner"></div> {t('chains.running')}</> : <><PhosphorIcon className="bi bi-play-fill"></PhosphorIcon> {t('chains.run')}</>}
        </button>

        {!canRun && <p className="cb-exec-hint">Save the workflow first to enable execution.</p>}

        {result && (
          <div className="cb-exec-results">
            <div className="cb-exec-result-card cb-exec-final">
              <h5>Final Output</h5>
              <pre>{result.finalOutput}</pre>
            </div>
            <div className="cb-exec-meta">
              <span><PhosphorIcon className="bi bi-coin"></PhosphorIcon> {result.totalTokens} tokens</span>
              <span><PhosphorIcon className="bi bi-stopwatch"></PhosphorIcon> {Math.round(result.executionTimeMs)}ms</span>
            </div>

            <h5 className="cb-exec-steps-title">Steps ({result.stepResults.length})</h5>
            {result.stepResults.map((step, i) => (
              <div key={i} className={`cb-exec-step ${step.error ? 'error' : ''}`}>
                <div className="cb-exec-step-header">
                  <span className="cb-exec-step-badge" style={{ background: NODE_COLORS[step.nodeType] || '#64748b' }}>
                    <PhosphorIcon className={`bi ${NODE_ICONS[step.nodeType] || 'bi-circle'}`}></PhosphorIcon> {step.label}
                  </span>
                  {step.tokensUsed > 0 && <span className="cb-exec-step-tokens">{step.tokensUsed} tokens</span>}
                </div>
                <div className="cb-exec-step-output">
                  {step.output.substring(0, 300)}{step.output.length > 300 ? '...' : ''}
                </div>
                {step.error && <div className="cb-exec-step-error"><PhosphorIcon className="bi bi-exclamation-triangle"></PhosphorIcon> {step.error}</div>}
              </div>
            ))}
          </div>
        )}
      </div>
    </div>
  )
}
