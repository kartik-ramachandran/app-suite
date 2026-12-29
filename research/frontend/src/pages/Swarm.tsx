import PhosphorIcon from '../components/PhosphorIcon'
import { useState, useEffect, useLayoutEffect, useMemo, useRef, type ReactNode } from 'react'
import { useLayoutControls } from '../components/layoutContext'
import { AgentStage, useFieldView, bubble } from '../gamefield'
import type { FieldModel } from '../gamefield'
import PromptPicker from '../components/PromptPicker'
import AgentFileUpload from '../components/AgentFileUpload'
import ExportButtons from '../components/ExportButtons'
import UnsavedOutputNotice from '../components/UnsavedOutputNotice'
import { useUnsavedOutputWarning } from '../hooks/useUnsavedOutputWarning'
import ReactMarkdown from 'react-markdown'
import remarkGfm from 'remark-gfm'
import api from '../services/api'
import { consumeCosmosHandoff } from '../utils/cosmosHandoff'
import '../App.css'
import './AITools.css'
import './Swarm.css'

// Model output goes through react-markdown (no raw HTML, unsafe URLs dropped),
// never through innerHTML — the text is LLM-generated and can carry markup.
function renderMarkdown(text: string): ReactNode {
  return (
    <div className="markdown-body swarm-note">
      <ReactMarkdown remarkPlugins={[remarkGfm]}>{text}</ReactMarkdown>
    </div>
  )
}
interface SwarmAgent { perspective: string; prompt: string; confidenceScore: number }
interface SwarmResult { agents: SwarmAgent[]; consensusPrompt: string; averageConfidence: number }

const PERSPECTIVE_TEMPLATES = [
  { value: '', label: 'No template' },
  { value: 'devil,optimist,realist,critic,innovator', label: "Devil's Advocate Mix" },
  { value: 'technical,business,ux,security,performance', label: 'Product Team' },
  { value: 'expert,beginner,skeptic,enthusiast,pragmatist', label: 'Audience Spectrum' },
  { value: 'short-term,long-term,risk,opportunity,execution', label: 'Strategic Lenses' },
]

export default function Swarm() {
  const { setBreadcrumbs } = useLayoutControls()
  const { stageProps } = useFieldView('swarm')
  useLayoutEffect(() => {
    setBreadcrumbs([{ label: 'Dashboard', path: '/dashboard' }, { label: 'Swarm' }])
    return () => setBreadcrumbs([])
  }, [setBreadcrumbs])

  const [intent, setIntent] = useState('')
  const [agentCount, setAgentCount] = useState(5)
  const [perspectives, setPerspectives] = useState('')
  const [perspectiveTemplate, setPerspectiveTemplate] = useState('')

  const [fileContext, setFileContext] = useState('')
  const [tools, setTools] = useState('auto')
  const [loading, setLoading] = useState(false)
  const [result, setResult] = useState<SwarmResult | null>(null)
  const [error, setError] = useState('')
  const [selectedPrompt, setSelectedPrompt] = useState<string | null>(null)
  const [copied, setCopied] = useState(false)
  const exportRef = useRef<HTMLDivElement>(null)

  // Consume a pending Cosmos handoff (AI-routed from the knowledge graph)
  useEffect(() => {
    const handoff = consumeCosmosHandoff('/swarm')
    if (handoff?.input) setIntent(handoff.input)
  }, [])

  const handleTemplateChange = (val: string) => {
    setPerspectiveTemplate(val)
    if (val) setPerspectives(val)
  }

  const handleGenerate = async () => {
    if (!intent.trim()) return
    setLoading(true)
    setResult(null)
    setError('')
    setSelectedPrompt(null)
    const perspectiveList = perspectives.split(',').map(s => s.trim()).filter(Boolean)
    try {
      const res = await api.post<SwarmResult>('/swarm/generate', {
        intent,
        agentCount,
        perspectives: perspectiveList.length ? perspectiveList : undefined,
        useWebSearch: tools !== 'none',
        fileContext: fileContext || undefined,
      })
      setResult(res.data)
      setSelectedPrompt(res.data.consensusPrompt)
    } catch (e: unknown) {
      setError((e as { response?: { data?: { message?: string } } })?.response?.data?.message ?? 'Swarm generation failed')
    } finally {
      setLoading(false)
    }
  }

  const handleReset = () => {
    setIntent('')
    setAgentCount(5)
    setPerspectives('')
    setPerspectiveTemplate('')
    setTools('auto')
    setFileContext('')
    setResult(null)
    setError('')
    setSelectedPrompt(null)
  }

  const copyPrompt = async (text: string) => {
    await navigator.clipboard.writeText(text)
    setCopied(true)
    setTimeout(() => setCopied(false), 2000)
  }

  const confidenceColor = (score: number) =>
    score >= 0.8 ? '#22c55e' : score >= 0.6 ? '#f59e0b' : '#ef4444'
  const hasGeneratedContent = loading || Boolean(result)
  useUnsavedOutputWarning(hasGeneratedContent)

  // --- Gamefield: one desk per perspective agent, consensus in the corner office
  const field = useMemo<FieldModel>(() => {
    const named = perspectives.split(',').map(s => s.trim()).filter(Boolean)
    const roster = result
      ? result.agents.map((a, i) => ({
          id: `agent-${i}`,
          name: a.perspective || `Agent ${i + 1}`,
          role: `${Math.round(a.confidenceScore * 100)}% confident`,
          status: 'done' as const,
          output: a.prompt,
          detail: bubble(a.prompt),
        }))
      : Array.from({ length: agentCount }).map((_, i) => ({
          id: `agent-${i}`,
          name: named[i] || `Agent ${i + 1}`,
          role: tools === 'none' ? 'no tools' : 'web search',
          status: (loading ? 'working' : 'idle') as 'working' | 'idle',
          detail: loading ? 'Forming an angle…' : undefined,
        }))

    const consensus = {
      id: 'consensus',
      name: 'Consensus',
      role: result ? `${Math.round(result.averageConfidence * 100)}% average` : 'synthesiser',
      status: (result ? 'done' : loading ? 'blocked' : 'idle') as 'done' | 'blocked' | 'idle',
      detail: result ? bubble(result.consensusPrompt) : loading ? 'Waiting on the floor…' : undefined,
      output: result?.consensusPrompt,
      boss: true,
    }

    return {
      title: 'Swarm Intelligence',
      subtitle: intent ? bubble(intent, 70) : 'Give the room a question to work on.',
      running: loading,
      agents: [...roster, consensus],
      messages: result ? roster.map(a => ({ id: `msg-${a.id}`, from: a.id, to: 'consensus' })) : [],
      events: error
        ? [{ id: 'err', text: error, tone: 'bad' as const }]
        : result
          ? [{ id: 'done', text: `${result.agents.length} angles synthesised into one consensus prompt.`, tone: 'good' as const }]
          : loading
            ? [{ id: 'run', text: `${agentCount} agents briefed and working.`, tone: 'info' as const }]
            : [],
    }
  }, [result, loading, agentCount, perspectives, tools, intent, error])

  return (
    <div className="ai-tool-page ai-tool-page-swarm swarm-stack">

      {/* Header */}
      <div className="ai-tool-hero">
        <div>
        <span className="ai-tool-kicker"><PhosphorIcon className="bi bi-cpu" /> Multi-agent synthesis</span>
        <h1 className="swarm-heading"><span className="ai-tool-hero-icon"><PhosphorIcon className="bi bi-stars" /></span>Swarm Intelligence</h1>
        <p className="swarm-text">
          Spawn agents, each forming their own research angle, reasoning step-by-step, then synthesising consensus.
        </p>
        </div>
        <div className="ai-tool-hero-stats">
          <div><strong>{agentCount}</strong><span>Agents</span></div>
          <div><strong>{tools === 'none' ? 'Off' : 'On'}</strong><span>Tools</span></div>
        </div>
      </div>

      {/* Input card */}
      <div className="card ai-tool-input-card swarm-card">
        <div className="swarm-row">
          <label className="swarm-label">QUESTION</label>
          <PromptPicker onSelect={p => setIntent(p.content)} />
        </div>
        <textarea
          className="form-textarea swarm-field"
          placeholder="e.g. A customer support agent that handles billing questions professionally"
          value={intent}
          onChange={e => setIntent(e.target.value)}
          disabled={loading}
        />

        <AgentFileUpload
          disabled={loading}
          onFilesChange={(ctx) => setFileContext(ctx)}
        />

        {/* Bottom toolbar */}
        <div className="ai-tool-controls" style={{
          display: 'flex', alignItems: 'center', gap: 10, flexWrap: 'wrap',
          borderTop: '1px solid var(--border)', paddingTop: 14, marginTop: 8
        }}>
          {/* Perspective template */}
          <div className="swarm-stack-2">
            <span style={{ fontSize: 10, fontWeight: 700, color: 'var(--text-muted)', letterSpacing: 0.8 }}>PERSPECTIVE TEMPLATE</span>
            <select
              className="form-input swarm-field-2"
              value={perspectiveTemplate}
              onChange={e => handleTemplateChange(e.target.value)}
              disabled={loading}
            >
              {PERSPECTIVE_TEMPLATES.map(t => <option key={t.value} value={t.value}>{t.label}</option>)}
            </select>
          </div>

          <div className="swarm-panel" />

          {/* Agent count */}
          <div className="swarm-stack-2">
            <span style={{ fontSize: 10, fontWeight: 700, color: 'var(--text-muted)', letterSpacing: 0.8 }}>AGENTS</span>
            <input
              type="number"
              min={1} max={50}
              className="form-input swarm-field-3"
              value={agentCount}
              onChange={e => setAgentCount(Math.max(1, Math.min(50, parseInt(e.target.value) || 1)))}
              disabled={loading}
            />
          </div>

          <div className="swarm-panel" />

          {/* Perspectives */}
          <div className="swarm-stack-3">
            <span style={{ fontSize: 10, fontWeight: 700, color: 'var(--text-muted)', letterSpacing: 0.8 }}>PERSPECTIVES</span>
            <input
              className="form-input swarm-field-2"
              placeholder="optimist, critic, realist, …"
              value={perspectives}
              onChange={e => setPerspectives(e.target.value)}
              disabled={loading}
            />
          </div>

          <div className="swarm-panel" />

          {/* Tools */}
          <div className="swarm-stack-2">
            <span style={{ fontSize: 10, fontWeight: 700, color: 'var(--text-muted)', letterSpacing: 0.8 }}>TOOLS</span>
            <select
              className="form-input swarm-field-2"
              value={tools}
              onChange={e => setTools(e.target.value)}
              disabled={loading}
            >
              <option value="auto">Auto (web search)</option>
              <option value="search">Web Search</option>
              <option value="none">No tools</option>
            </select>
          </div>

          {/* Spacer */}
          <div className="swarm-block" />

          {/* Buttons */}
          <button
            className="btn btn-primary swarm-button"
            onClick={handleGenerate}
            disabled={loading || !intent.trim()}
          >
            {loading
              ? <><div className="spinner" />Running…</>
              : <><PhosphorIcon className="bi bi-play-fill" />Run Swarm</>
            }
          </button>
          <button className="btn btn-secondary swarm-button" onClick={handleReset} disabled={loading}>
            Reset
          </button>
        </div>

        {error && <p className="swarm-text-2">{error}</p>}
      </div>

      {hasGeneratedContent && <UnsavedOutputNotice />}

      <AgentStage
        {...stageProps}
        model={field}
        actions={[
          { id: 'run', label: loading ? 'Running…' : 'Run swarm', icon: 'bi-play-fill', tone: 'primary', disabled: loading || !intent.trim(), onClick: handleGenerate },
          { id: 'reset', label: 'Reset', icon: 'bi-arrow-counterclockwise', disabled: loading, onClick: handleReset },
        ]}
      />

      {/* Loading state */}
      {loading && (
        <div className="card ai-tool-status-card swarm-card-2">
          <div className="swarm-row-2">
            {Array.from({ length: agentCount }).map((_, i) => (
              <div key={i} style={{
                width: 40, height: 40, borderRadius: 20,
                background: 'var(--bg-secondary)', border: '2px solid var(--primary)',
                display: 'flex', alignItems: 'center', justifyContent: 'center',
                animation: `pulse 1.5s ease-in-out ${i * 0.15}s infinite`
              }}>
                <PhosphorIcon className="bi bi-robot swarm-icon" />
              </div>
            ))}
          </div>
          <p className="swarm-text-3">
            {agentCount} agents reasoning in parallel…
          </p>
        </div>
      )}

      {/* Results */}
      {result && (
        <div className="swarm-stack-4">
          {/* Consensus */}
          <div className="card ai-tool-result-card swarm-consensus-card swarm-card-3">
            <div className="swarm-row-3">
              <div>
                <h3 className="swarm-heading-2">
                  <PhosphorIcon className="bi bi-stars swarm-icon-2" />Consensus Prompt
                </h3>
                <span className="swarm-note-2">
                  Average confidence: {(result.averageConfidence * 100).toFixed(0)}%
                </span>
              </div>
              <div className="swarm-row-4">
                <button className="btn btn-secondary swarm-button-2" onClick={() => copyPrompt(result.consensusPrompt)}>
                  <PhosphorIcon className={`bi ${copied ? 'bi-check2' : 'bi-clipboard'}`}  />
                  {copied ? 'Copied' : 'Copy'}
                </button>
              </div>
            </div>
            <div className="swarm-row-5">
              <ExportButtons
                title={intent.trim() || 'Agent Swarm'}
                filenameBase="swarm"
                subtitle="GenPrompt Swarm"
                getBodyHtml={() => exportRef.current?.innerHTML}
                size="sm"
              />
            </div>
            <div ref={exportRef} className="swarm-panel-2">
              {renderMarkdown(result.consensusPrompt)}
            </div>
          </div>

          {/* Agent grid */}
          <div>
            <h3 className="swarm-heading-3">
              Agent Perspectives ({result.agents.length})
            </h3>
            <div className="ai-tool-card-grid swarm-grid">
              {result.agents.map((agent, i) => (
                <div
                  key={i}
                  className="card ai-tool-result-card swarm-agent-card"
                  style={{
                    padding: 16, cursor: 'pointer',
                    border: selectedPrompt === agent.prompt ? '2px solid var(--primary)' : '1.5px solid var(--border)',
                    transition: 'border-color 0.2s'
                  }}
                  onClick={() => setSelectedPrompt(agent.prompt)}
                >
                  <div className="swarm-row-6">
                    <span className="swarm-note-3">
                      Agent {i + 1}
                    </span>
                    <span style={{
                      fontSize: 11, fontWeight: 700, padding: '2px 8px', borderRadius: 12,
                      background: confidenceColor(agent.confidenceScore) + '22',
                      color: confidenceColor(agent.confidenceScore)
                    }}>
                      {(agent.confidenceScore * 100).toFixed(0)}%
                    </span>
                  </div>
                  <p className="swarm-text-4">{agent.perspective}</p>
                  <div className="swarm-note-4">
                    {renderMarkdown(agent.prompt)}
                  </div>
                  <div className="swarm-row-7">
                    <button className="btn btn-secondary swarm-button-3"
                      onClick={e => { e.stopPropagation(); copyPrompt(agent.prompt) }}>
                      <PhosphorIcon className="bi bi-clipboard"  />Copy
                    </button>
                  </div>
                </div>
              ))}
            </div>
          </div>
        </div>
      )}
    </div>
  )
}
