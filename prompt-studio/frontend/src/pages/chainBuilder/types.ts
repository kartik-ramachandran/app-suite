// Shapes shared by the chain builder canvas, its panels and the /api/chains endpoints.

export type PortPosition = 'top' | 'right' | 'bottom' | 'left'
export type InteractionMode = 'select' | 'pan'

export type NodeType =
  // Core
  | 'input' | 'agent' | 'classify' | 'note' | 'output'
  // Tools
  | 'prompt' | 'web_search' | 'http_request' | 'file_search' | 'code' | 'mcp'
  // Logic
  | 'condition' | 'switch' | 'loop' | 'user_approval' | 'merge' | 'delay'
  // Data
  | 'transform' | 'set_variable' | 'format' | 'filter' | 'aggregate'

export interface ChainNodeData {
  tempId: number
  nodeType: NodeType
  label: string
  promptId?: string
  inlinePrompt?: string
  personaId?: number
  conditionExpression?: string
  transformExpression?: string
  // new fields
  systemPrompt?: string
  classifyLabels?: string
  switchExpression?: string
  loopCondition?: string
  loopMax?: number
  httpUrl?: string
  httpMethod?: string
  httpBody?: string
  codeSnippet?: string
  variableName?: string
  variableValue?: string
  formatTemplate?: string
  filterExpression?: string
  delaySeconds?: number
  noteText?: string
  // MCP
  mcpServerUrl?: string
  mcpToolName?: string
  mcpArguments?: string
  // File Search
  fileSearchQuery?: string
  fileSearchTypes?: string
  fileSearchMaxResults?: number
  // Merge
  mergeStrategy?: string
  mergeSeparator?: string
  // User Approval
  approvalMessage?: string
  approvalTimeout?: number
  approvalButtonLabel?: string
  positionX: number
  positionY: number
  sortOrder: number
}

export interface ChainEdgeData {
  sourceTempId: number
  targetTempId: number
  sourcePort?: PortPosition
  targetPort?: PortPosition
  label?: string
  conditionBranch?: string
}

export interface ChainApiNode {
  id: number
  nodeType: NodeType
  label?: string
  promptId?: string
  inlinePrompt?: string
  personaId?: number
  conditionExpression?: string
  transformExpression?: string
  systemPrompt?: string
  classifyLabels?: string
  switchExpression?: string
  loopCondition?: string
  loopMax?: number
  httpUrl?: string
  httpMethod?: string
  httpBody?: string
  codeSnippet?: string
  variableName?: string
  variableValue?: string
  formatTemplate?: string
  filterExpression?: string
  delaySeconds?: number
  noteText?: string
  mergeStrategy?: string
  mergeSeparator?: string
  fileSearchQuery?: string
  fileSearchTypes?: string
  fileSearchMaxResults?: number
  mcpServerUrl?: string
  mcpToolName?: string
  mcpArguments?: string
  positionX: number
  positionY: number
  sortOrder: number
}

export interface ChainApiEdge {
  sourceNodeId: number
  targetNodeId: number
  label?: string
  conditionBranch?: string
}

export interface ChainApiResponse {
  name: string
  description?: string
  category?: string
  nodes?: ChainApiNode[]
  edges?: ChainApiEdge[]
}

export interface PortDragState {
  sourceNodeId: number
  sourcePort: PortPosition
  mouseX: number
  mouseY: number
}

export interface ExecutionResult {
  finalOutput: string
  stepResults: { nodeId: number; nodeType: string; label: string; input: string; output: string; tokensUsed: number; error?: string }[]
  totalTokens: number
  executionTimeMs: number
}

export interface AiSuggestedNode {
  nodeType: string; label?: string; inlinePrompt?: string; systemPrompt?: string
  conditionExpression?: string; transformExpression?: string; classifyLabels?: string
  switchExpression?: string; loopCondition?: string; loopMax?: number
  httpUrl?: string; httpMethod?: string; httpBody?: string; codeSnippet?: string
  variableName?: string; variableValue?: string; formatTemplate?: string; filterExpression?: string
  delaySeconds?: number; noteText?: string; mergeStrategy?: string; mergeSeparator?: string
  fileSearchQuery?: string; fileSearchTypes?: string; fileSearchMaxResults?: number
  mcpServerUrl?: string; mcpToolName?: string; mcpArguments?: string
  approvalMessage?: string; approvalTimeout?: number; approvalButtonLabel?: string
}
export interface AiSuggestedEdge { sourceIndex: number; targetIndex: number; label?: string; conditionBranch?: string }
