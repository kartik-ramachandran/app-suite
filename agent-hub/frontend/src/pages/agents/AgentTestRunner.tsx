import PhosphorIcon from '../../components/PhosphorIcon'
import PromptPicker from '../../components/PromptPicker'
import type { StreamStep } from './types'
import type { AgentRun } from './useAgentRun'

/** One step of the run trace: a thought, a tool call or its result. */
function TraceStep({ step }: { step: StreamStep }) {
  return (
    <div className="agt-fs12-p-8px-12px-r8" style={{ background: step.type === 'thinking' ? 'var(--bg-secondary)' : step.type === 'tool_call' ? 'rgba(var(--ig-pink-rgb), 0.07)' : step.type === 'tool_result' ? 'rgba(34,197,94,0.07)' : 'var(--bg-secondary)' }}>
      <div className="agt-flex-items-center-gap6" style={{ marginBottom: step.type === 'tool_call' || step.type === 'tool_result' ? 4 : 0 }}>
        <PhosphorIcon className={`bi ${step.type === 'thinking' ? 'bi-lightbulb' : step.type === 'tool_call' ? 'bi-wrench' : step.type === 'tool_result' ? 'bi-check2-circle' : 'bi-chat'}`}
          style={{ color: step.type === 'tool_call' ? '#3b82f6' : step.type === 'tool_result' ? '#16a34a' : 'var(--text-muted)', fontSize: 11 }} />
        <span className="agt-tt-uppercase-ls-0_05em" style={{ fontWeight: 600, color: 'var(--text-secondary)', fontSize: 10 }}>
          {step.type === 'tool_call' ? `${step.toolName}` : step.type}
        </span>
      </div>
      {step.type === 'tool_call' && step.toolInput && <div className="agt-c-text-muted-fontfamily-monospace">{step.toolInput}</div>}
      {step.type === 'tool_result' && step.toolOutput && <div className="agt-c-text-secondary-lh1_5">{step.toolOutput.slice(0, 300)}{step.toolOutput.length > 300 ? '…' : ''}</div>}
      {step.type === 'thinking' && step.content && <div className="agt-c-text-secondary-fontstyle-italic">{step.content}</div>}
      {step.type === 'done' && step.content && <div className="agt-c-text-secondary">{step.content}</div>}
    </div>
  )
}

/** The inline tester under an agent: input, step-by-step trace and final output. */
export default function AgentTestRunner({ agentId, run }: { agentId: number; run: AgentRun }) {
  const { input, setInput, output, steps } = run
  const running = run.runningId === agentId
  return (
    <div className="agt-mt16-bordertop-1px-solid-bord-pt16" style={{ flexDirection: 'column' }}>
      <div className="agt-flex-justify-end">
        <PromptPicker onSelect={p => setInput(p.content)} />
      </div>
      <textarea className="form-textarea" rows={2} placeholder="Enter a task for this agent…" value={input} onChange={e => setInput(e.target.value)} style={{ fontSize: 13 }} />
      <button className="btn btn-primary agt-alignself-start" onClick={run.run} disabled={!input.trim() || !!run.runningId} style={{ fontSize: 13 }}>
        {running ? <><div className="spinner" />Running…</> : <><PhosphorIcon className="bi bi-play-fill" />Run</>}
      </button>
      {/* Step-by-step trace */}
      {steps.length > 0 && (
        <div className="agt-flex-gap6" style={{ flexDirection: 'column' }}>
          {steps.map((step, i) => <TraceStep key={i} step={step} />)}
          {running && <div className="agt-flex-items-center-gap8"><div className="spinner" style={{ width: 12, height: 12 }} />Agent is thinking…</div>}
        </div>
      )}
      {output && (
        <div className="agt-bg-bg-secondary-r8-p14">
          <div className="agt-fs10-fw700-c-primary">Final Output</div>
          {output}
        </div>
      )}
    </div>
  )
}
