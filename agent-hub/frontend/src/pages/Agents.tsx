import PhosphorIcon from '../components/PhosphorIcon'
import { useState, useLayoutEffect, useMemo } from 'react'
import { useLayoutControls } from '../components/layoutContext'
import { AgentStage, useFieldView } from '../gamefield'
import PromptPicker, { type PromptPickerPrompt } from '../components/PromptPicker'
import ConfirmDialog from '../components/ConfirmDialog'
import { FALLBACK_MODELS, useAvailableModels } from '../data/models'
import { useToast } from '../hooks/useToast'
import A2ATab from './agents/A2ATab'
import AgentFormModal from './agents/AgentFormModal'
import MyAgents from './agents/MyAgents'
import TemplateGallery from './agents/TemplateGallery'
import { BLANK_FORM, canSave, formFromAgent } from './agents/agentForm'
import { agentsField } from './agents/agentsField'
import type { Agent, AgentForm, AgentTab } from './agents/types'
import { useA2A } from './agents/useA2A'
import { useAgentRun } from './agents/useAgentRun'
import { useAgents } from './agents/useAgents'
import '../App.css'
import './Agents.css'

export default function Agents() {
  const { setBreadcrumbs } = useLayoutControls()
  const { stageProps } = useFieldView('agents')
  useLayoutEffect(() => {
    setBreadcrumbs([{ label: 'Dashboard', path: '/dashboard' }, { label: 'Agents' }])
    return () => setBreadcrumbs([])
  }, [setBreadcrumbs])

  const availableModels = useAvailableModels()
  // Templates and new agents start on a model this server can actually run.
  const defaultModel = availableModels[0]?.model ?? FALLBACK_MODELS[0].model

  const { toast, showToast } = useToast(3000)
  const library = useAgents(showToast)
  const { agents, personas } = library
  const run = useAgentRun()
  const a2a = useA2A()

  const [tab, setTab] = useState<AgentTab>('templates')
  const [templateCategory, setTemplateCategory] = useState('All')
  const [selectedPrompt, setSelectedPrompt] = useState<PromptPickerPrompt | null>(null)
  const [selectedPersonaId, setSelectedPersonaId] = useState<number | null>(null)
  const [deleteTarget, setDeleteTarget] = useState<Agent | null>(null)
  /** The open create / edit form; `id` is null for a new agent. */
  const [editor, setEditor] = useState<{ id: number | null; form: AgentForm } | null>(null)
  const [saving, setSaving] = useState(false)

  const openCreate = () => setEditor({ id: null, form: { ...BLANK_FORM, model: defaultModel } })

  const handleSave = async () => {
    if (!editor || !canSave(editor.form)) return
    setSaving(true)
    if (await library.save(editor.form, editor.id)) setEditor(null)
    setSaving(false)
  }

  const handleDelete = async () => {
    if (deleteTarget && await library.remove(deleteTarget.id)) setDeleteTarget(null)
  }

  const handleConvertPrompt = async () => {
    if (!selectedPrompt || !await library.createFromPrompt(selectedPrompt.id)) return
    setSelectedPrompt(null)
    setTab('my-agents')
  }

  const handleConvertPersona = async () => {
    if (selectedPersonaId && await library.createFromPersona(selectedPersonaId)) setTab('my-agents')
  }

  const openTab = (id: AgentTab) => {
    setTab(id)
    if (id === 'a2a' && !a2a.card) void a2a.fetchCard()
  }

  const { runningId, input, output, steps } = run
  const { running: a2aRunning, result: a2aResult } = a2a
  const field = useMemo(
    () => agentsField(agents, tab, { runningId, input, output, steps }, { running: a2aRunning, result: a2aResult }),
    [agents, tab, runningId, input, output, steps, a2aRunning, a2aResult]
  )

  return (
    <div className="agents-page agt-p24-flex-gap20" style={{ flexDirection: 'column' }}>
      <ConfirmDialog
        open={!!deleteTarget}
        title="Delete agent?"
        message={`This will permanently delete "${deleteTarget?.name ?? 'this agent'}".`}
        confirmLabel="Delete"
        onConfirm={handleDelete}
        onCancel={() => setDeleteTarget(null)}
      />

      <AgentStage {...stageProps} model={field} />

      {/* Header */}
      <div className="agents-page-hero agt-flex-items-start-justify-between" style={{ flexWrap: 'wrap' }}>
        <div>
          <h1 className="agt-m-0-0-4px" style={{ fontSize: 22, fontWeight: 700 }}>
            <PhosphorIcon className="bi bi-robot agt-mr10-c-primary" />Agents
          </h1>
          <p className="agt-c-text-secondary-fs13-m0">
            Build AI agents with tools, memory, governance, connectors, model routing, and evaluation.
          </p>
        </div>
        <div className="agents-hero-actions agt-flex-gap8-items-center" style={{ flexWrap: 'wrap' }}>
          <PromptPicker label={selectedPrompt?.name || 'Select prompt'} onSelect={p => setSelectedPrompt(p)} />
          <button className="btn btn-success" onClick={handleConvertPrompt} disabled={!selectedPrompt}>
            <PhosphorIcon className="bi bi-box-arrow-in-down-right" />Convert Prompt
          </button>
          <select className="form-input" style={{ width: 240 }} value={selectedPersonaId ?? ''} onChange={e => setSelectedPersonaId(e.target.value ? Number(e.target.value) : null)}>
            <option value="">Select persona</option>
            {personas.map(persona => <option key={persona.id} value={persona.id}>{persona.name}{persona.isTemplate ? ' · Template' : ''}</option>)}
          </select>
          <button className="btn btn-success" onClick={handleConvertPersona} disabled={!selectedPersonaId}>
            <PhosphorIcon className="bi bi-person-badge" />Convert Persona
          </button>
          <button className="btn btn-primary" onClick={openCreate}>
            <PhosphorIcon className="bi bi-plus-lg" />New Agent
          </button>
        </div>
      </div>

      {toast && (
        <div className="agt-p-8px-16px-bg-primary-c-fff">
          {toast}
        </div>
      )}

      {/* Tabs */}
      <div className="agents-tabs agt-flex-gap4-borderbottom-1px-solid-b">
        {([
          ['templates', 'bi-grid-3x3-gap', 'Template Gallery'],
          ['my-agents', 'bi-person-gear', `My Agents (${agents.length})`],
          ['a2a', 'bi-share', 'A2A Integration'],
        ] as const).map(([id, icon, label]) => (
          <button className="agents-tab-btn agt-bg-none-p-8px-16px-cur-pointer" key={id} onClick={() => openTab(id)}
            style={{ border: 'none', borderBottom: tab === id ? '2px solid var(--primary)' : '2px solid transparent', color: tab === id ? 'var(--primary)' : 'var(--text-secondary)', fontWeight: tab === id ? 600 : 400, fontSize: 14 }}>
            <PhosphorIcon className={`bi ${icon} agt-mr6`} />{label}
          </button>
        ))}
      </div>

      {tab === 'templates' && (
        <TemplateGallery
          category={templateCategory}
          onCategoryChange={setTemplateCategory}
          installedNames={library.installedNames}
          installing={library.installing}
          onInstall={template => library.install(template, defaultModel)}
          publicAgents={library.publicAgents}
        />
      )}

      {tab === 'my-agents' && (
        <MyAgents
          agents={agents}
          loading={library.loading}
          run={run}
          onCreate={openCreate}
          onBrowseTemplates={() => setTab('templates')}
          onEdit={agent => setEditor({ id: agent.id, form: formFromAgent(agent) })}
          onDelete={setDeleteTarget}
        />
      )}

      {tab === 'a2a' && <A2ATab agents={agents} a2a={a2a} />}

      {editor && (
        <AgentFormModal
          form={editor.form}
          onChange={form => setEditor({ ...editor, form })}
          isEditing={!!editor.id}
          saving={saving}
          models={availableModels}
          onSave={handleSave}
          onCancel={() => setEditor(null)}
        />
      )}
    </div>
  )
}
