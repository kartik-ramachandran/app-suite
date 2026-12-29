import { useState } from 'react'
import PhosphorIcon from '../../components/PhosphorIcon'
import { SKILLS, pythonExample, pythonSnippet, taskCurl } from './a2aContent'
import type { Agent } from './types'
import type { A2A } from './useA2A'

/** A button that copies text and says so for two seconds. */
function CopyButton({ text, label, className = '' }: { text: string; label: string; className?: string }) {
  const [copied, setCopied] = useState(false)
  const copy = () => {
    void navigator.clipboard.writeText(text)
    setCopied(true)
    setTimeout(() => setCopied(false), 2000)
  }
  return (
    <button className={`btn btn-secondary ${className}`.trim()} style={{ fontSize: 12 }} onClick={copy}>
      <PhosphorIcon className={`bi ${copied ? 'bi-check2' : 'bi-clipboard'}`} />{copied ? 'Copied!' : label}
    </button>
  )
}

/** Send a task to the A2A endpoint with the current session. */
function LiveTester({ agents, a2a }: { agents: Agent[]; a2a: A2A }) {
  const { skill, setSkill, input, setInput, targetId, setTargetId, running, result } = a2a
  return (
    <div className="card agt-p24" id="a2a-tester">
      <h3 className="agt-fs15-fw700-m-0-0-4px">Live Tester</h3>
      <p className="agt-fs13-c-text-secondary-m-0-0-16px">Test the A2A task endpoint directly using your session credentials.</p>
      <div className="agt-flex-gap12" style={{ flexDirection: 'column' }}>
        <div className="agt-flex-gap12" style={{ flexWrap: 'wrap' }}>
          <div className="agt-minw180" style={{ flex: 1 }}>
            <label className="form-label">Skill</label>
            <select className="form-input" value={skill} onChange={e => setSkill(e.target.value)}>
              <option value="generate-prompt">generate-prompt</option>
              <option value="test-prompt">test-prompt</option>
              <option value="execute-chain">execute-chain</option>
              <option value="swarm-generate">swarm-generate</option>
              <option value="run-agent">run-agent</option>
            </select>
          </div>
          {skill === 'run-agent' && (
            <div className="agt-minw140" style={{ flex: 1 }}>
              <label className="form-label">Agent ID</label>
              <select className="form-input" value={targetId} onChange={e => setTargetId(e.target.value)}>
                <option value="">Select agent…</option>
                {agents.map(a => <option key={a.id} value={String(a.id)}>{a.name}</option>)}
              </select>
            </div>
          )}
          {skill === 'execute-chain' && (
            <div className="agt-minw140" style={{ flex: 1 }}>
              <label className="form-label">Chain ID</label>
              <input className="form-input" placeholder="e.g. 3" value={targetId} onChange={e => setTargetId(e.target.value)} />
            </div>
          )}
        </div>
        <div>
          <label className="form-label">Input message</label>
          <textarea className="form-textarea" rows={3} placeholder="Enter your task…" value={input} onChange={e => setInput(e.target.value)} />
        </div>
        <button className="btn btn-primary agt-alignself-start" onClick={a2a.sendTask} disabled={!input.trim() || running}>
          {running ? <><div className="spinner" />Running…</> : <><PhosphorIcon className="bi bi-send" />Send Task</>}
        </button>
        {result && (
          <div>
            <div className="agt-flex-justify-between-items-center">
              <label className="form-label agt-m0">Response</label>
              <CopyButton text={result} label="Copy" className="agt-p-3px-10px" />
            </div>
            <pre className="agt-bg-bg-secondary-r8-p14-2">{result}</pre>
          </div>
        )}
      </div>
    </div>
  )
}

/** A2A integration: the agent card, the task endpoint, its skills, a live tester and a client example. */
export default function A2ATab({ agents, a2a }: { agents: Agent[]; a2a: A2A }) {
  const { card, cardLoading } = a2a
  const origin = window.location.origin
  const trySkill = (id: string) => {
    a2a.setSkill(id)
    document.getElementById('a2a-tester')?.scrollIntoView({ behavior: 'smooth' })
  }
  return (
    <div className="agt-flex-gap20" style={{ flexDirection: 'column' }}>

      {/* Intro */}
      <div className="card agt-p24-flex-gap20-2">
        <div className="agt-fs40">🔗</div>
        <div>
          <h2 className="agt-fs17-fw700-m-0-0-6px">Agent-to-Agent (A2A) Protocol</h2>
          <p className="agt-c-text-secondary-fs14-m0" style={{ lineHeight: 1.7 }}>
            Connect agents built in LangChain, CrewAI, OpenAI Assistants, or any A2A-compatible framework.
            GenPrompt exposes a standard agent card and task endpoint so external agents can invoke your prompts,
            chains, and installed agents. Generate an API key in <strong>Settings → API Keys</strong>, then use it as
            the <code className="agt-bg-bg-secondary-p-1px-6px-r4">X-GenPrompt-Header</code> on task requests.
          </p>
        </div>
      </div>

      {/* Endpoints */}
      <div className="agt-grid-cols-repeat-auto-fi-gap16-2">
        {/* Agent Card */}
        <div className="card agt-p20">
          <div className="agt-flex-items-center-gap8-2">
            <span className="agt-p-3px-8px" style={{ fontSize: 11, fontWeight: 700, borderRadius: 6, background: '#22c55e22', color: '#16a34a' }}>GET</span>
            <code className="agt-fs13-fw600">/.well-known/agent.json</code>
            <span className="agt-ml-auto" style={{ fontSize: 11, color: 'var(--text-muted)' }}>Public</span>
          </div>
          <p className="agt-fs13-c-text-secondary-m-0-0-12px">Agent Card — discover capabilities, skills, and auth requirements.</p>
          <div className="agt-flex-gap8">
            <button className="btn btn-secondary" style={{ fontSize: 12 }} onClick={a2a.fetchCard} disabled={cardLoading}>
              {cardLoading ? <><div className="spinner" />Fetching…</> : <><PhosphorIcon className="bi bi-eye" />Preview</>}
            </button>
            <CopyButton text={`curl ${origin}/.well-known/agent.json`} label="Copy curl" />
          </div>
          {card && (
            <pre className="agt-mt12-bg-bg-secondary-r8">
              {JSON.stringify(card, null, 2)}
            </pre>
          )}
        </div>

        {/* Task Submit */}
        <div className="card agt-p20">
          <div className="agt-flex-items-center-gap8-2">
            <span className="agt-p-3px-8px" style={{ fontSize: 11, fontWeight: 700, borderRadius: 6, background: '#3b82f622', color: 'var(--ig-magenta)' }}>POST</span>
            <code className="agt-fs13-fw600">/api/a2a/tasks</code>
            <span className="agt-ml-auto" style={{ fontSize: 11, color: 'var(--text-muted)' }}>API Key</span>
          </div>
          <p className="agt-fs13-c-text-secondary-m-0-0-12px">Submit a task to any GenPrompt skill. Returns a result artifact.</p>
          <CopyButton text={taskCurl(origin)} label="Copy example curl" />
        </div>
      </div>

      {/* Skills Reference */}
      <div className="card agt-p20">
        <h3 className="agt-fs15-fw700-m-0-0-14px">Available Skills</h3>
        <div className="agt-grid-cols-repeat-auto-fi-gap10">
          {SKILLS.map(s => (
            <div className="agt-p-12px-14px-r10-bd-1px-solid-bord" key={s.id}>
              <div className="agt-flex-items-center-gap8-3">
                <PhosphorIcon className={`bi ${s.icon}`} style={{ fontSize: 18 }} />
                <span style={{ fontWeight: 600, fontSize: 13 }}>{s.label}</span>
                {s.param && <span className="agt-p-1px-6px-ml-auto" style={{ fontSize: 10, borderRadius: 6, background: 'rgba(251,146,60,0.15)', color: '#ea580c' }}>+{s.param}</span>}
              </div>
              <p className="agt-fs12-c-text-secondary-m-0-0-8px" style={{ lineHeight: 1.5 }}>{s.desc}</p>
              <button className="btn btn-secondary agt-p-3px-10px" style={{ fontSize: 11 }} onClick={() => trySkill(s.id)}>
                Try it →
              </button>
            </div>
          ))}
        </div>
      </div>

      <LiveTester agents={agents} a2a={a2a} />

      {/* SDK snippet */}
      <div className="card agt-p20">
        <h3 className="agt-fs15-fw700-m-0-0-12px">Python SDK Example</h3>
        <pre className="agt-bg-bg-secondary-r8-p14-3">{pythonExample(origin)}</pre>
        <CopyButton text={pythonSnippet(origin)} label="Copy Python snippet" className="agt-mt12" />
      </div>

    </div>
  )
}
