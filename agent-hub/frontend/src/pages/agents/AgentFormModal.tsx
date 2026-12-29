import PhosphorIcon from '../../components/PhosphorIcon'
import PromptPicker from '../../components/PromptPicker'
import { groupByProvider, type ModelOption } from '../../data/models'
import { setToolPermission, toggleTool } from './agentForm'
import { PERMISSION_LABELS, TOOLS } from './catalog'
import type { AgentForm } from './types'

type TextFieldName = { [K in keyof AgentForm]: AgentForm[K] extends string ? K : never }[keyof AgentForm]

/** A labelled textarea bound to one of the form's text settings. */
function TextField({ form, update, field, label, rows, placeholder }: {
  form: AgentForm
  update: (patch: Partial<AgentForm>) => void
  field: TextFieldName
  label: string
  rows: number
  placeholder?: string
}) {
  return (
    <div>
      <label className="form-label">{label}</label>
      <textarea className="form-textarea" rows={rows} value={form[field]} onChange={e => update({ [field]: e.target.value })} placeholder={placeholder} />
    </div>
  )
}

/** Which tools the agent may use, and whether each needs confirmation. */
function ToolSettings({ form, onChange }: { form: AgentForm; onChange: (form: AgentForm) => void }) {
  return (
    <>
      <div>
        <label className="form-label agt-mb8">Tools</label>
        <div className="agt-grid-cols-1fr-1fr-gap8">
          {TOOLS.map(tool => {
            const active = form.enabledTools.includes(tool.id)
            return (
              <button className="agt-flex-items-center-gap8-4" key={tool.id} onClick={() => onChange(toggleTool(form, tool.id))}
                style={{ borderRadius: 10, border: `1.5px solid ${active ? 'var(--primary)' : 'var(--border)'}`, background: active ? 'rgba(24,119,242,0.07)' : 'var(--bg-card)', color: active ? 'var(--primary)' : 'var(--text-secondary)', fontSize: 13, fontWeight: 500 }}>
                <PhosphorIcon className={`bi ${tool.icon} agt-flexshrink0`} />
                <div className="agt-minw0" style={{ flex: 1 }}>
                  <div className="agt-fw600">{tool.label}</div>
                  <div className="agt-fs11-o0_8-ws-nowrap">{tool.desc}</div>
                </div>
                {active && <PhosphorIcon className="bi bi-check2-circle agt-flexshrink0" />}
              </button>
            )
          })}
        </div>
      </div>

      {/* Per-tool permission toggles */}
      {form.enabledTools.length > 0 && (
        <div>
          <label className="form-label agt-mb8">Tool Permissions</label>
          <div className="agt-flex-gap6" style={{ flexDirection: 'column' }}>
            {form.enabledTools.map(toolId => {
              const tool = TOOLS.find(t => t.id === toolId)
              const perm = form.toolPermissions[toolId] || 'always_allow'
              return (
                <div className="agt-flex-items-center-justify-between-2" key={toolId}>
                  <div className="agt-flex-items-center-gap8-5">
                    <PhosphorIcon className={`bi ${tool?.icon} agt-c-primary`} style={{ fontSize: 14 }} />
                    <span style={{ fontSize: 13, fontWeight: 500 }}>{tool?.label}</span>
                  </div>
                  <div className="agt-flex-gap4">
                    {Object.entries(PERMISSION_LABELS).map(([p, { label, color }]) => (
                      <button className="agt-p-3px-10px-cur-pointer-transition" key={p} onClick={() => onChange(setToolPermission(form, toolId, p))}
                        style={{ borderRadius: 6, border: `1.5px solid ${perm === p ? color : 'var(--border)'}`, background: perm === p ? `${color}22` : 'transparent', color: perm === p ? color : 'var(--text-muted)', fontSize: 11, fontWeight: 600 }}>
                        {label}
                      </button>
                    ))}
                  </div>
                </div>
              )
            })}
          </div>
        </div>
      )}
    </>
  )
}

/** The blueprint, memory, integration and governance settings, mostly raw JSON. */
function AdvancedSettings({ form, update }: { form: AgentForm; update: (patch: Partial<AgentForm>) => void }) {
  return (
    <>
      <div className="agt-bordertop-1px-solid-bord-pt12">
        <h3 className="agt-m-0-0-10px-fs15">Agent Blueprint</h3>
        <div className="agt-grid-cols-1fr-1fr-gap12">
          <TextField form={form} update={update} field="inputSchemaJson" label="Input Schema JSON" rows={4} />
          <TextField form={form} update={update} field="outputSchemaJson" label="Output Schema JSON" rows={4} />
        </div>
        <div className="agt-grid-cols-1fr-1fr-gap12-2">
          <TextField form={form} update={update} field="fallbackBehavior" label="Fallback Behavior" rows={3} />
          <TextField form={form} update={update} field="escalationRules" label="Escalation Rules" rows={3} />
        </div>
      </div>

      <div className="agt-bordertop-1px-solid-bord-pt12">
        <h3 className="agt-m-0-0-10px-fs15">Memory, Knowledge, and Integrations</h3>
        <div className="agt-grid-cols-1fr-1fr-gap12">
          <TextField form={form} update={update} field="memoryConfigJson" label="Memory Config JSON" rows={4} />
          <TextField form={form} update={update} field="knowledgeSourcesJson" label="Knowledge Sources JSON" rows={4} placeholder='[{"type":"url","name":"Docs","url":"https://..."}]' />
        </div>
        <div className="agt-mt12">
          <label className="form-label">Integration Actions JSON</label>
          <textarea className="form-textarea" rows={4} value={form.integrationActionsJson} onChange={e => update({ integrationActionsJson: e.target.value })} placeholder='[{"toolName":"microsoft_teams_message","displayName":"Post to Launch Channel","target":"General"}]' />
        </div>
      </div>

      <div className="agt-bordertop-1px-solid-bord-pt12">
        <h3 className="agt-m-0-0-10px-fs15">Governance and Routing</h3>
        <div className="agt-grid-cols-1fr-1fr-gap12">
          <TextField form={form} update={update} field="guardrailsJson" label="Guardrails JSON" rows={4} />
          <TextField form={form} update={update} field="governanceJson" label="Governance JSON" rows={4} placeholder='{"approvalMode":"manual","citationRequired":true}' />
        </div>
        <div className="agt-grid-cols-1fr-1fr-gap12-2">
          <TextField form={form} update={update} field="modelRoutingJson" label="Model Routing JSON" rows={4} placeholder='{"mode":"benchmark","models":["gpt-4o","claude-3-5-sonnet"]}' />
          <TextField form={form} update={update} field="benchmarkConfigJson" label="Benchmark Config JSON" rows={4} placeholder='{"enabled":true,"metrics":["latency","cost","safety"]}' />
        </div>
      </div>
    </>
  )
}

interface AgentFormModalProps {
  form: AgentForm
  onChange: (form: AgentForm) => void
  isEditing: boolean
  saving: boolean
  models: ModelOption[]
  onSave: () => void
  onCancel: () => void
}

/** The create / edit agent dialog. */
export default function AgentFormModal({ form, onChange, isEditing, saving, models, onSave, onCancel }: AgentFormModalProps) {
  const update = (patch: Partial<AgentForm>) => onChange({ ...form, ...patch })
  return (
    <div className="agt-fixed-inset0-bg-rgba-0-0-0-0_4">
      <div className="card agt-maxw760-p28-maxheight-90vh" style={{ width: '100%' }}>
        <h2 className="agt-fs18-fw700-m-0-0-20px">{isEditing ? 'Edit Agent' : 'New Agent'}</h2>
        <div className="agt-flex-gap14" style={{ flexDirection: 'column' }}>
          <div>
            <label className="form-label">Name *</label>
            <input className="form-input" value={form.name} onChange={e => update({ name: e.target.value })} placeholder="e.g. Market Research Agent" />
          </div>
          <div>
            <label className="form-label">Description</label>
            <input className="form-input" value={form.description} onChange={e => update({ description: e.target.value })} placeholder="What does this agent do?" />
          </div>
          <div className="agt-grid-cols-1fr-1fr-gap12">
            <div>
              <label className="form-label">Template Category</label>
              <input className="form-input" value={form.templateCategory} onChange={e => update({ templateCategory: e.target.value })} placeholder="Research, Sales, Support..." />
            </div>
            <div className="agt-flex-gap18-items-center">
              <label className="agt-flex-gap8-items-center-2"><input type="checkbox" checked={form.isTemplate} onChange={e => update({ isTemplate: e.target.checked })} /> Template</label>
              <label className="agt-flex-gap8-items-center-2"><input type="checkbox" checked={form.isPublic} onChange={e => update({ isPublic: e.target.checked })} /> Community visible</label>
            </div>
          </div>
          <div>
            <div className="agt-flex-items-center-justify-between">
              <label className="form-label agt-m0">Instructions / System Prompt *</label>
              <PromptPicker onSelect={p => update({ instructions: p.content })} />
            </div>
            <textarea className="form-textarea" rows={5} value={form.instructions} onChange={e => update({ instructions: e.target.value })} placeholder="You are a… Your job is to…" />
          </div>
          <div className="agt-grid-cols-1fr-1fr-gap12">
            <div>
              <label className="form-label">Model</label>
              <AdvancedSettings form={form} update={update} />
              <select className="form-input" value={form.model} onChange={e => update({ model: e.target.value })}>
                {form.model && !models.some(m => m.model === form.model) && (
                  <option value={form.model}>{form.model} (not configured on this server)</option>
                )}
                {groupByProvider(models).map(([provider, names]) => (
                  <optgroup key={provider} label={provider}>
                    {names.map(name => <option key={name} value={name}>{name}</option>)}
                  </optgroup>
                ))}
              </select>
            </div>
            <div>
              <label className="form-label">Max Iterations</label>
              <input className="form-input" type="number" min={1} max={20} value={form.maxIterations} onChange={e => update({ maxIterations: parseInt(e.target.value) || 5 })} />
            </div>
          </div>
          <ToolSettings form={form} onChange={onChange} />
        </div>
        <div className="agt-flex-gap10-mt24">
          <button className="btn btn-primary agt-flex1" onClick={onSave} disabled={saving}>
            {saving ? <><div className="spinner" />Saving…</> : <><PhosphorIcon className="bi bi-check2" />{isEditing ? 'Update' : 'Create'} Agent</>}
          </button>
          <button className="btn btn-secondary" onClick={onCancel}>Cancel</button>
        </div>
      </div>
    </div>
  )
}
