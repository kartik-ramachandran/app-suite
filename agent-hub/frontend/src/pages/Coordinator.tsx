import PhosphorIcon from '../components/PhosphorIcon'
import { useState, useEffect, useLayoutEffect, useRef, useMemo } from 'react'
import ReactMarkdown from 'react-markdown'
import { useLayoutControls } from '../components/layoutContext'
import { AgentStage, useFieldView, bubble } from '../gamefield'
import type { FieldModel } from '../gamefield'
import PromptPicker from '../components/PromptPicker'
import { BRAND, tint } from '../utils/color'
import UnsavedOutputNotice from '../components/UnsavedOutputNotice'
import { useUnsavedOutputWarning } from '../hooks/useUnsavedOutputWarning'
import ExportButtons from '../components/ExportButtons'
import { consumeCosmosHandoff } from '../utils/cosmosHandoff'
import { apiFetch } from '../services/api'
import '../App.css'
import './AITools.css'
import './Coordinator.css'

type PermissionMode = 'auto' | 'none' | 'custom'
interface Step { type: string; content?: string; toolName?: string; toolInput?: string; toolOutput?: string }

function ToolStep({ step }: { step: Step }) {
  const [open, setOpen] = useState(false)
  let inputPretty = ''
  try { inputPretty = step.toolInput ? JSON.stringify(JSON.parse(step.toolInput), null, 2) : '' } catch { inputPretty = step.toolInput || '' }

  return (
    <div className="crd-ov-hidden" style={{ border: '1px solid rgba(var(--ig-purple-rgb), 0.145)', borderRadius: 8, background: 'var(--card-bg)' }}>
      <button className="crd-bg-rgba-ig-purple-cur-pointer-p-8p"
        onClick={() => setOpen(o => !o)}
        style={{ width: '100%', border: 'none' }}
      >
        <span className="crd-items-center-justify-center-flexsh" style={{ width: 20, height: 20, borderRadius: 4, background: 'rgba(var(--ig-purple-rgb), 0.094)', display: 'flex' }}>
          <PhosphorIcon className="bi bi-tools crd-c-ig-purple" style={{ fontSize: 10 }} />
        </span>
        <span style={{ fontSize: 12, fontWeight: 600, color: 'var(--ig-purple)', fontFamily: 'monospace' }}>{step.toolName}</span>
        {inputPretty && (
          <span className="crd-flex1-ov-hidden-textoverflow-ellip" style={{ fontSize: 11, color: 'var(--text-secondary)' }}>
            {step.toolInput?.slice(0, 80)}
          </span>
        )}
        <PhosphorIcon className={`bi bi-chevron-${open ? 'up' : 'down'} crd-ml-auto-flexshrink0`} style={{ fontSize: 10, color: 'var(--text-secondary)' }} />
      </button>
      {open && (
        <div className="crd-flex-column-gap8" style={{ padding: '10px 12px', borderTop: '1px solid rgba(var(--ig-purple-rgb), 0.082)' }}>
          {inputPretty && (
            <div>
              <div className="crd-fs10-fw700-c-text-secondary" style={{ letterSpacing: 1 }}>INPUT</div>
              <pre className="crd-fs12-lh1_5-ws-pre-wrap" style={{ margin: 0, background: 'var(--bg-secondary)', padding: '8px', borderRadius: 6 }}>{inputPretty}</pre>
            </div>
          )}
          {step.toolOutput && (
            <div>
              <div className="crd-fs10-fw700-c-text-secondary" style={{ letterSpacing: 1 }}>OUTPUT</div>
              <pre className="crd-fs12-lh1_5-ws-pre-wrap-2" style={{ margin: 0, background: 'var(--bg-secondary)', padding: '8px', borderRadius: 6, overflowY: 'auto' }}>{step.toolOutput}</pre>
            </div>
          )}
        </div>
      )}
    </div>
  )
}

function ThinkingStep({ step }: { step: Step }) {
  const [open, setOpen] = useState(false)
  return (
    <div className="crd-flex-column-gap4">
      <button className="crd-bg-none-cur-pointer-flex"
        onClick={() => setOpen(o => !o)}
        style={{ border: 'none', width: 'fit-content' }}
      >
        <PhosphorIcon className="bi bi-lightbulb crd-c-f59e0b" style={{ fontSize: 12 }} />
        <span style={{ fontSize: 12, color: 'var(--text-secondary)', fontStyle: 'italic' }}>Thinking…</span>
        <PhosphorIcon className={`bi bi-chevron-${open ? 'up' : 'down'}`} style={{ fontSize: 10, color: 'var(--text-secondary)' }} />
      </button>
      {open && (
        <pre className="crd-fs12-lh1_5-ws-pre-wrap-3" style={{ margin: '4px 0 0 24px', background: 'var(--bg-secondary)', padding: '8px 12px', borderRadius: 6, borderLeft: '2px solid #f59e0b40' }}>
          {step.content}
        </pre>
      )}
    </div>
  )
}

function StepBadge({ type }: { type: string }) {
  const map: Record<string, { icon: string; color: string; label: string }> = {
    step:    { icon: 'bi-arrow-right-circle', color: BRAND.accent2, label: 'Step' },
    message: { icon: 'bi-chat-text',          color: BRAND.accent, label: 'Message' },
    info:    { icon: 'bi-info-circle',         color: '#64748b', label: 'Info' },
  }
  const s = map[type] || map.info
  return (
    <span className="crd-items-center-justify-center-flexsh" style={{ width: 20, height: 20, borderRadius: 10, background: tint(s.color, 9), border: `1px solid ${tint(s.color, 20)}`, display: 'flex', marginTop: 2 }}>
      <PhosphorIcon className={`bi ${s.icon}`} style={{ fontSize: 10, color: s.color }} />
    </span>
  )
}

export default function Coordinator() {
  const { setBreadcrumbs } = useLayoutControls()
  const { stageProps } = useFieldView('coordinator')
  useLayoutEffect(() => {
    setBreadcrumbs([{ label: 'Coordinator' }])
    return () => setBreadcrumbs([])
  }, [setBreadcrumbs])

  const [question, setQuestion] = useState('')
  const [permissionMode, setPermissionMode] = useState<PermissionMode>('auto')
  const [workerCount, setWorkerCount] = useState(3)
  const [perspectives, setPerspectives] = useState('')
  const [running, setRunning] = useState(false)
  const [steps, setSteps] = useState<Step[]>([])
  const [error, setError] = useState('')
  const abortRef = useRef<AbortController | null>(null)
  const logEndRef = useRef<HTMLDivElement | null>(null)
  const answerRef = useRef<HTMLDivElement | null>(null)
  const exportRef = useRef<HTMLDivElement>(null)

  // Consume a pending Cosmos handoff (AI-routed from the knowledge graph). Prefill only.
  useEffect(() => {
    const handoff = consumeCosmosHandoff('/coordinator')
    if (handoff?.input) setQuestion(handoff.input)
  }, [])

  const handleRun = async () => {
    if (!question.trim() || running) return
    abortRef.current?.abort()
    const ctrl = new AbortController()
    abortRef.current = ctrl
    setRunning(true)
    setSteps([])
    setError('')

    try {
      const resp = await apiFetch('/coordinator/run', {
        method: 'POST',
        headers: { 'Content-Type': 'application/json' },
        body: JSON.stringify({
          question,
          permissionMode,
          workerCount,
          perspectives: perspectives.split(',').map(s => s.trim()).filter(Boolean)
        }),
        signal: ctrl.signal
      })
      if (!resp.ok) { setError('Failed to start coordinator'); setRunning(false); return }

      const reader = resp.body!.getReader()
      const decoder = new TextDecoder()
      let buf = ''
      while (true) {
        const { done, value } = await reader.read()
        if (done) break
        buf += decoder.decode(value, { stream: true })
        const lines = buf.split('\n')
        buf = lines.pop() || ''
        for (const line of lines) {
          if (!line.startsWith('data: ')) continue
          try {
            const data = JSON.parse(line.slice(6))
            if (data.type === 'done') { setRunning(false); setTimeout(() => answerRef.current?.scrollIntoView({ behavior: 'smooth', block: 'start' }), 100); return }
            if (data.type === 'error') { setError(data.content); setRunning(false); return }
            setSteps(prev => [...prev, data])
            setTimeout(() => logEndRef.current?.scrollIntoView({ behavior: 'smooth', block: 'nearest' }), 50)
          } catch { /* skip */ }
        }
      }
    } catch (e) {
      if ((e as Error).name !== 'AbortError') setError('Connection failed. Is the backend running?')
    } finally {
      setRunning(false)
    }
  }

  const handleStop = () => { abortRef.current?.abort(); setRunning(false) }

  const finalAnswer = steps.find(s => s.type === 'output')
  const logSteps = steps.filter(s => s.type !== 'output')

  const toolCallCount = logSteps.filter(s => s.type === 'tool_call').length
  // Gamefield: the coordinator keeps the corner office and dispatches a
  // researcher desk for every tool call it makes; a desk lights up on the call
  // and files its findings when the result comes back.
  const field = useMemo<FieldModel>(() => {
    type Call = { id: string; name: string; role: string; detail?: string; output?: string; done: boolean }
    const calls: Call[] = []
    let pending: Call | null = null

    for (const step of logSteps) {
      if (step.type === 'tool_call') {
        pending = {
          id: `call-${calls.length}`,
          name: `Researcher ${calls.length + 1}`,
          role: step.toolName || 'tool',
          detail: bubble(step.toolInput),
          done: false,
        }
        calls.push(pending)
      } else if (step.type === 'tool_result') {
        const target = pending || calls[calls.length - 1]
        if (target) {
          target.output = step.toolOutput || step.content
          target.detail = bubble(step.toolOutput || step.content) || target.detail
          target.done = true
          pending = null
        }
      } else if (step.type === 'thinking' && pending) {
        pending.detail = bubble(step.content) || pending.detail
      }
    }

    const desks = calls.map(c => ({
      id: c.id,
      name: c.name,
      role: c.role,
      status: (c.done ? 'done' : running ? 'working' : 'idle') as 'done' | 'working' | 'idle',
      detail: c.detail,
      output: c.output,
    }))

    const lastThought = [...logSteps].reverse().find(st => st.type === 'thinking')

    return {
      title: 'Coordinator',
      subtitle: question ? bubble(question, 70) : 'Ask something worth splitting up.',
      running,
      agents: [
        ...desks,
        {
          id: 'master',
          name: 'Coordinator',
          role: `${workerCount} workers · ${permissionMode === 'none' ? 'no tools' : 'web search'}`,
          status: (finalAnswer ? 'done' : running ? 'working' : error ? 'failed' : 'idle') as 'done' | 'working' | 'failed' | 'idle',
          detail: error ? bubble(error) : finalAnswer ? bubble(finalAnswer.content) : bubble(lastThought?.content),
          output: finalAnswer?.content,
          boss: true,
        },
      ],
      messages: calls.flatMap(c => [
        { id: `out-${c.id}`, from: 'master', to: c.id },
        ...(c.done ? [{ id: `back-${c.id}`, from: c.id, to: 'master' }] : []),
      ]),
      events: [
        ...calls.map(c => ({
          id: `ev-${c.id}`,
          text: c.done ? `${c.name} reported back.` : `${c.name} dispatched (${c.role}).`,
          tone: (c.done ? 'good' : 'info') as 'good' | 'info',
        })),
        ...(finalAnswer ? [{ id: 'final', text: 'Findings synthesised into the final answer.', tone: 'good' as const }] : []),
        ...(error ? [{ id: 'err', text: error, tone: 'bad' as const }] : []),
      ],
    }
  }, [logSteps, running, finalAnswer, error, question, workerCount, permissionMode])

  const hasGeneratedContent = running || steps.length > 0
  useUnsavedOutputWarning(hasGeneratedContent)

  return (
    <div className="ai-tool-page ai-tool-page-coordinator crd-flex-column-gap20" style={{ padding: '24px' }}>

      {/* Header */}
      <div className="ai-tool-hero">
        <div>
        <span className="ai-tool-kicker"><PhosphorIcon className="bi bi-diagram-3" /> Worker orchestration</span>
        <h1 style={{ fontSize: 24, fontWeight: 700, margin: '0 0 6px', display: 'flex', alignItems: 'center', gap: 10 }}>
          <span className="ai-tool-hero-icon" style={{ width: 36, height: 36, borderRadius: 10, background: 'linear-gradient(135deg,var(--ig-purple),var(--ig-purple))', display: 'inline-flex', alignItems: 'center', justifyContent: 'center' }}>
            <PhosphorIcon className="bi bi-diagram-3 crd-c-fff" style={{ fontSize: 16 }} />
          </span>
          Coordinator
        </h1>
        <p className="crd-c-text-secondary-fs14" style={{ margin: 0 }}>
          A master LLM spawns isolated worker agents, collects their findings, and synthesises a structured final answer.
        </p>
        </div>
        <div className="ai-tool-hero-stats">
          <div><strong>{workerCount}</strong><span>Workers</span></div>
          <div><strong>{permissionMode === 'none' ? 'Off' : 'Auto'}</strong><span>Tools</span></div>
        </div>
      </div>

      {/* Input card */}
      <div className="card ai-tool-input-card" style={{ padding: '20px 24px' }}>
        <div className="crd-flex-items-center-justify-between">
          <label className="crd-fs12-fw600-c-text-secondary" style={{ letterSpacing: 0.5 }}>QUESTION</label>
          <PromptPicker onSelect={p => setQuestion(p.content)} />
        </div>
        <textarea
          rows={4}
          className="form-textarea crd-lh1_6-mb14-resize-vertical"
          placeholder="Ask a complex question — the coordinator will research it with multiple parallel workers…"
          value={question}
          onChange={e => setQuestion(e.target.value)}
          onKeyDown={e => { if (e.key === 'Enter' && (e.ctrlKey || e.metaKey)) handleRun() }}
          disabled={running}
          style={{ fontSize: 14 }}
        />
        <div className="ai-tool-controls crd-flex-items-center-gap16">
          {/* Workers */}
          <div className="crd-flex-column-gap4">
            <span style={{ fontSize: 10, fontWeight: 700, color: 'var(--text-secondary)', letterSpacing: 0.8 }}>WORKERS (1–10)</span>
            <input
              type="number"
              min={1} max={10}
              value={workerCount}
              onChange={e => setWorkerCount(Math.max(1, Math.min(10, +e.target.value)))}
              disabled={running}
              className="form-input crd-h34-text-center"
              style={{ width: 70, fontSize: 14 }}
            />
          </div>
          {/* Perspectives */}
          <div className="crd-flex-column-gap4-2">
            <span style={{ fontSize: 10, fontWeight: 700, color: 'var(--text-secondary)', letterSpacing: 0.8 }}>PERSPECTIVES (comma-separated, optional)</span>
            <input
              type="text"
              placeholder="Technical, Business, Risk, Creative…"
              value={perspectives}
              onChange={e => setPerspectives(e.target.value)}
              disabled={running}
              className="form-input crd-h34"
              style={{ fontSize: 13 }}
            />
          </div>
          {/* Tools */}
          <div className="crd-flex-column-gap4">
            <span style={{ fontSize: 10, fontWeight: 700, color: 'var(--text-secondary)', letterSpacing: 0.8 }}>TOOLS</span>
            <select
              className="form-input crd-h34"
              value={permissionMode}
              onChange={e => setPermissionMode(e.target.value as PermissionMode)}
              disabled={running}
              style={{ fontSize: 13, width: 'auto' }}
            >
              <option value="auto">Auto (web search)</option>
              <option value="none">No tools</option>
            </select>
          </div>
          {/* Run/Stop */}
          <div className="crd-flex-items-end-gap8" style={{ paddingBottom: 0 }}>
            {running ? (
              <button className="btn btn-danger crd-h34-flex-items-center" onClick={handleStop} style={{ fontSize: 13 }}>
                <PhosphorIcon className="bi bi-stop-fill" /> Stop
              </button>
            ) : (
              <button
                className="btn btn-primary crd-h34-flex-items-center"
                onClick={handleRun}
                disabled={!question.trim()}
                style={{ fontSize: 13 }}
              >
                <PhosphorIcon className="bi bi-play-fill" /> Run
              </button>
            )}
          </div>
        </div>
      </div>

      {error && (
        <div className="crd-c-ef4444-fs13-flex" style={{ padding: '10px 14px', background: '#ef444410', borderRadius: 8, border: '1px solid #ef444430' }}>
          <PhosphorIcon className="bi bi-exclamation-triangle-fill crd-flexshrink0" />
          {error}
        </div>
      )}

      {hasGeneratedContent && <UnsavedOutputNotice />}

      {/* Running status bar */}
      {running && (
        <div className="card ai-tool-status-card" style={{ padding: '14px 20px', border: '1px solid rgba(var(--ig-purple-rgb), 0.145)', background: 'linear-gradient(135deg, rgba(var(--ig-purple-rgb), 0.02), rgba(var(--ig-purple-rgb), 0.02))' }}>
          <div className="crd-flex-items-center-gap12">
            <div className="spinner crd-flexshrink0" style={{ width: 18, height: 18 }} />
            <div className="crd-flex1">
              <div className="crd-fs13-fw600-c-text-primary">Coordinator working…</div>
              <div className="crd-fs12-c-text-secondary-mt2">
                {logSteps.length} steps completed
                {toolCallCount > 0 && ` · ${toolCallCount} tool call${toolCallCount > 1 ? 's' : ''}`}
              </div>
            </div>
            <div className="crd-flex-gap6">
              {['Spawning workers', 'Researching', 'Synthesising'].map((label, i) => (
                <span className="crd-p-3px-8px" key={i} style={{ fontSize: 11, borderRadius: 12, background: 'rgba(var(--ig-purple-rgb), 0.071)', color: 'var(--ig-purple)', border: '1px solid rgba(var(--ig-purple-rgb), 0.145)' }}>{label}</span>
              ))}
            </div>
          </div>
          {logSteps.length > 0 && (
            <div className="crd-mt10-fs12-c-text-secondary" style={{ padding: '8px 10px', background: 'var(--bg-secondary)', borderRadius: 6 }}>
              {logSteps.slice(-1)[0]?.content?.slice(0, 120) || logSteps.slice(-1)[0]?.toolName || '…'}
            </div>
          )}
        </div>
      )}

      <AgentStage
        {...stageProps}
        model={field}
        actions={running
          ? [{ id: 'stop', label: 'Stop', icon: 'bi-stop-circle', tone: 'danger', onClick: handleStop }]
          : [{ id: 'run', label: 'Run', icon: 'bi-play-fill', tone: 'primary', disabled: !question.trim(), onClick: handleRun }]}
      />

      {/* Coordinator log */}
      {logSteps.length > 0 && (
        <div className="card ai-tool-result-card coordinator-log-card" style={{ padding: '20px 24px' }}>
          <div className="crd-flex-items-center-justify-between-2">
            <h4 className="crd-c-text-secondary" style={{ fontSize: 11, fontWeight: 700, letterSpacing: 1, margin: 0 }}>COORDINATOR LOG</h4>
            <span className="crd-p-2px-8px" style={{ fontSize: 11, color: 'var(--text-secondary)', background: 'var(--bg-secondary)', borderRadius: 10 }}>
              {logSteps.length} steps
              {toolCallCount > 0 && ` · ${toolCallCount} tool calls`}
            </span>
          </div>
          <div className="crd-flex-column-gap8">
            {logSteps.map((step, i) => {
              if (step.type === 'tool_call' || step.type === 'tool_result') {
                return <ToolStep key={i} step={step} />
              }
              if (step.type === 'thinking') {
                return <ThinkingStep key={i} step={step} />
              }
              return (
                <div className="crd-flex-gap10-items-start" key={i}>
                  <StepBadge type={step.type} />
                  <p className="crd-fs13-c-text-secondary-ws-pre-wrap" style={{ margin: 0, lineHeight: 1.6 }}>
                    {step.content}
                  </p>
                </div>
              )
            })}
            <div ref={logEndRef} />
          </div>
        </div>
      )}

      {/* Final answer */}
      {finalAnswer && (
        <div ref={answerRef} className="card ai-tool-result-card coordinator-answer-card" style={{ padding: '24px 28px', border: '1px solid #22c55e30', background: 'var(--card-bg)' }}>
          <div className="crd-flex-items-center-gap10" style={{ paddingBottom: 14, borderBottom: '1px solid var(--border-color)' }}>
            <div className="crd-h28-flex-items-center" style={{ width: 28, borderRadius: 14, background: '#22c55e15', border: '1.5px solid #22c55e50' }}>
              <PhosphorIcon className="bi bi-check2 crd-c-22c55e" style={{ fontSize: 13 }} />
            </div>
            <span style={{ fontSize: 13, fontWeight: 700, color: '#22c55e', letterSpacing: 0.5 }}>FINAL ANSWER</span>
            <span style={{ marginLeft: 'auto', fontSize: 12, color: 'var(--text-secondary)' }}>
              {logSteps.length} steps · {toolCallCount} tool calls
            </span>
          </div>
          <div className="crd-flex-justify-end-mb10">
            <ExportButtons
              title={question.trim() || 'Coordinator'}
              filenameBase="coordinator"
              subtitle="GenPrompt Coordinator"
              getBodyHtml={() => exportRef.current?.innerHTML}
              size="sm"
            />
          </div>
          <div ref={exportRef} className="markdown-body crd-fs14-lh1_8">
            <ReactMarkdown>{finalAnswer.content || ''}</ReactMarkdown>
          </div>
        </div>
      )}

    </div>
  )
}
