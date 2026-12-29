import PhosphorIcon from '../../components/PhosphorIcon'
import AgentTestRunner from './AgentTestRunner'
import { toolIcon } from './catalog'
import type { Agent } from './types'
import type { AgentRun } from './useAgentRun'

function AgentCard({ agent, run, onEdit, onDelete }: { agent: Agent; run: AgentRun; onEdit: () => void; onDelete: () => void }) {
  const tools: string[] = JSON.parse(agent.enabledTools || '[]')
  const isTesting = run.testAgentId === agent.id
  return (
    <div className="card agent-owned-card agt-p20">
      <div className="agt-flex-justify-between-items-start-2">
        <div style={{ flex: 1 }}>
          <div className="agt-flex-items-center-gap10-2">
            <PhosphorIcon className="bi bi-robot agt-c-primary" style={{ fontSize: 18 }} />
            <span style={{ fontWeight: 600, fontSize: 15 }}>{agent.name}</span>
            <span className="agt-p-2px-8px" style={{ fontSize: 11, borderRadius: 10, background: 'var(--bg-secondary)', color: 'var(--text-secondary)' }}>{agent.model}</span>
            {agent.templateCategory && <span className="agt-p-2px-8px" style={{ fontSize: 11, borderRadius: 10, background: 'rgba(16,185,129,0.12)', color: '#059669' }}>{agent.templateCategory}</span>}
            {!!agent.isTemplate && <span className="agt-p-2px-8px" style={{ fontSize: 11, borderRadius: 10, background: 'rgba(var(--ig-purple-rgb), 0.12)', color: 'var(--ig-purple)' }}>Template v{agent.version ?? 1}</span>}
          </div>
          {agent.description && <p className="agt-fs13-c-text-secondary-m-0-0-8px">{agent.description}</p>}
          <div className="agt-flex-gap6" style={{ flexWrap: 'wrap' }}>
            {tools.map(t => (
              <span className="agt-p-2px-8px" key={t} style={{ fontSize: 11, borderRadius: 10, background: 'rgba(24,119,242,0.08)', color: 'var(--primary)', fontWeight: 600 }}>
                <PhosphorIcon className={`bi ${toolIcon(t)} agt-mr4`} />{t.replace('_', ' ')}
              </span>
            ))}
            {tools.length === 0 && <span style={{ fontSize: 11, color: 'var(--text-muted)' }}>No tools</span>}
            {(agent.knowledgeSourcesJson && agent.knowledgeSourcesJson !== '[]') && <span style={{ fontSize: 11, color: 'var(--ig-magenta)' }}>Knowledge connected</span>}
            {(agent.integrationActionsJson && agent.integrationActionsJson !== '[]') && <span style={{ fontSize: 11, color: 'var(--ig-purple)' }}>Microsoft actions ready</span>}
          </div>
        </div>
        <div className="agt-flex-gap8" style={{ flexShrink: 0 }}>
          <button className="btn btn-secondary" style={{ fontSize: 13 }} onClick={() => run.toggleTest(agent.id)}>
            <PhosphorIcon className={`bi ${isTesting ? 'bi-chevron-up' : 'bi-play'}`} />{isTesting ? 'Close' : 'Test'}
          </button>
          <button className="btn btn-secondary" style={{ fontSize: 13 }} onClick={onEdit}>
            <PhosphorIcon className="bi bi-pencil" />Edit
          </button>
          <button className="btn btn-secondary" style={{ fontSize: 13, color: '#ef4444' }} onClick={onDelete}>
            <PhosphorIcon className="bi bi-trash" />
          </button>
        </div>
      </div>

      {isTesting && <AgentTestRunner agentId={agent.id} run={run} />}
    </div>
  )
}

interface MyAgentsProps {
  agents: Agent[]
  loading: boolean
  run: AgentRun
  onCreate: () => void
  onBrowseTemplates: () => void
  onEdit: (agent: Agent) => void
  onDelete: (agent: Agent) => void
}

/** The user's agents, each with test, edit and delete. */
export default function MyAgents({ agents, loading, run, onCreate, onBrowseTemplates, onEdit, onDelete }: MyAgentsProps) {
  return (
    <div>
      {loading ? (
        <div className="card agt-p40-text-center-c-text-secondary">
          <div className="spinner" style={{ margin: '0 auto 12px' }} /><p>Loading agents…</p>
        </div>
      ) : agents.length === 0 ? (
        <div className="card agt-p48-text-center">
          <PhosphorIcon className="bi bi-robot agt-c-text-secondary" style={{ fontSize: 48 }} />
          <p className="agt-c-text-secondary-m-12px-0-20px-fs1">No agents yet. Install a template or create your own.</p>
          <div className="agt-flex-gap10-justify-center">
            <button className="btn btn-secondary" onClick={onBrowseTemplates}><PhosphorIcon className="bi bi-grid-3x3-gap" />Browse Templates</button>
            <button className="btn btn-primary" onClick={onCreate}><PhosphorIcon className="bi bi-plus-lg" />Create Agent</button>
          </div>
        </div>
      ) : (
        <div className="agents-list agt-flex-gap12" style={{ flexDirection: 'column' }}>
          {agents.map(a => <AgentCard key={a.id} agent={a} run={run} onEdit={() => onEdit(a)} onDelete={() => onDelete(a)} />)}
        </div>
      )}
    </div>
  )
}
