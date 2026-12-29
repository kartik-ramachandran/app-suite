// Pure operations on the create / edit agent form.
import { FALLBACK_MODELS } from '../../data/models'
import type { Agent, AgentForm } from './types'

export const BLANK_FORM: AgentForm = {
  name: '', description: '', instructions: '',
  model: FALLBACK_MODELS[0].model, enabledTools: [], toolPermissions: {},
  inputSchemaJson: '[{"name":"input","type":"string","required":true}]',
  memoryConfigJson: '{"mode":"session","writeBack":true}',
  guardrailsJson: '{"blockedTopics":[],"piiPolicy":"warn"}',
  outputSchemaJson: '{"type":"string"}',
  knowledgeSourcesJson: '[]',
  integrationActionsJson: '[]',
  modelRoutingJson: '{"mode":"single","models":[]}',
  benchmarkConfigJson: '{"enabled":false}',
  governanceJson: '{"approvalMode":"none","citationRequired":false}',
  fallbackBehavior: 'Ask a clarifying question when the request is ambiguous.',
  escalationRules: 'Escalate when approval is required or the request falls outside configured guardrails.',
  isTemplate: false,
  templateCategory: 'General',
  isPublic: false,
  temperature: 0.7,
  maxIterations: 5
}

/** Text settings that fall back to the blank form's default when the agent has none. */
const DEFAULTED_FIELDS = [
  'inputSchemaJson', 'memoryConfigJson', 'guardrailsJson', 'outputSchemaJson', 'knowledgeSourcesJson',
  'integrationActionsJson', 'modelRoutingJson', 'benchmarkConfigJson', 'governanceJson',
  'fallbackBehavior', 'escalationRules',
] as const

/** The form filled in from a saved agent. */
export function formFromAgent(agent: Agent): AgentForm {
  const form: AgentForm = {
    ...BLANK_FORM,
    name: agent.name,
    description: agent.description,
    instructions: agent.instructions,
    model: agent.model,
    enabledTools: JSON.parse(agent.enabledTools || '[]'),
    toolPermissions: JSON.parse(agent.toolPermissions || '{}'),
    isTemplate: !!agent.isTemplate,
    templateCategory: agent.templateCategory || 'General',
    isPublic: !!agent.isPublic,
    temperature: agent.temperature,
    maxIterations: agent.maxIterations,
  }
  for (const field of DEFAULTED_FIELDS) form[field] = agent[field] || BLANK_FORM[field]
  return form
}

/** An agent needs at least a name and instructions. */
export function canSave(form: AgentForm): boolean {
  return !!form.name.trim() && !!form.instructions.trim()
}

/** The form as POST/PUT /agents wants it. */
export function toPayload(form: AgentForm) {
  return { ...form, enabledTools: JSON.stringify(form.enabledTools), toolPermissions: JSON.stringify(form.toolPermissions) }
}

/** Turn a tool on (allowed by default) or off (forgetting its permission). */
export function toggleTool(form: AgentForm, toolId: string): AgentForm {
  const toolPermissions = { ...form.toolPermissions }
  if (form.enabledTools.includes(toolId)) {
    delete toolPermissions[toolId]
    return { ...form, enabledTools: form.enabledTools.filter(id => id !== toolId), toolPermissions }
  }
  toolPermissions[toolId] ||= 'always_allow'
  return { ...form, enabledTools: [...form.enabledTools, toolId], toolPermissions }
}

export function setToolPermission(form: AgentForm, toolId: string, permission: string): AgentForm {
  return { ...form, toolPermissions: { ...form.toolPermissions, [toolId]: permission } }
}
