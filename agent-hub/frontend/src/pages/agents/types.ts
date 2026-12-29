// Shapes of the agents page and the /api/agents endpoints.

export interface Agent {
  id: number
  name: string
  description: string
  instructions: string
  model: string
  enabledTools: string
  toolPermissions: string
  inputSchemaJson: string
  memoryConfigJson: string
  guardrailsJson: string
  outputSchemaJson: string
  knowledgeSourcesJson: string
  integrationActionsJson: string
  modelRoutingJson: string
  benchmarkConfigJson: string
  governanceJson: string
  sourcePromptId?: string
  sourcePersonaId?: number
  fallbackBehavior: string
  escalationRules: string
  temperature: number
  maxIterations: number
  version?: number
  isTemplate?: boolean
  templateCategory?: string
  isPublic: boolean
  createdAt: string
  updatedAt: string
}

/** A community template, listed by GET /agents/public. */
export interface PublicAgentTemplate {
  id: number
  name: string
  description: string
  model: string
  enabledTools: string
  knowledgeSourcesJson: string
  integrationActionsJson: string
  templateCategory?: string
  isTemplate: boolean
  version: number
  authorName: string
}

export interface PersonaOption {
  id: number
  name: string
  category?: string
  isTemplate?: boolean
  isPublic?: boolean
}

/** The create / edit form; tools and permissions are JSON strings on the wire. */
export interface AgentForm {
  name: string
  description: string
  instructions: string
  model: string
  enabledTools: string[]
  toolPermissions: Record<string, string>   // {web_search: 'always_allow' | 'confirm' | 'deny'}
  inputSchemaJson: string
  memoryConfigJson: string
  guardrailsJson: string
  outputSchemaJson: string
  knowledgeSourcesJson: string
  integrationActionsJson: string
  modelRoutingJson: string
  benchmarkConfigJson: string
  governanceJson: string
  fallbackBehavior: string
  escalationRules: string
  isTemplate: boolean
  templateCategory: string
  isPublic: boolean
  temperature: number
  maxIterations: number
}

export type AgentTab = 'templates' | 'my-agents' | 'a2a'

/** One event of a streamed agent run. */
export interface StreamStep {
  type: string    // thinking | tool_call | tool_result | output | done | error
  content?: string
  toolName?: string
  toolInput?: string
  toolOutput?: string
  finalOutput?: string   // on the 'done' event
}
