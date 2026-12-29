// Pure operations on a chain's nodes and edges: editing, undo snapshots, the
// /api/chains payloads and merging what the AI endpoints suggest.
import { getBestPorts, type Point } from './geometry'
import { ALL_NODES, NODE_LABELS } from './nodeCategories'
import type {
  AiSuggestedEdge, AiSuggestedNode, ChainApiResponse, ChainEdgeData, ChainNodeData, NodeType, PortPosition,
} from './types'

export interface GraphSnapshot { nodes: ChainNodeData[]; edges: ChainEdgeData[] }

export const MAX_UNDO = 20

/** Append a snapshot, keeping only the most recent MAX_UNDO. */
export function pushSnapshot(stack: GraphSnapshot[], snapshot: GraphSnapshot): GraphSnapshot[] {
  return [...stack.slice(-(MAX_UNDO - 1)), snapshot]
}

/** Remove a node and every edge touching it. */
export function removeNode({ nodes, edges }: GraphSnapshot, tempId: number): GraphSnapshot {
  return {
    nodes: nodes.filter(n => n.tempId !== tempId),
    edges: edges.filter(e => e.sourceTempId !== tempId && e.targetTempId !== tempId),
  }
}

export interface PortRef { nodeId: number; port: PortPosition }

/** Add an edge between two ports. Self-links and a second edge the same way round are ignored. */
export function connectPorts(edges: ChainEdgeData[], source: PortRef, target: PortRef): ChainEdgeData[] {
  if (source.nodeId === target.nodeId) return edges
  if (edges.some(e => e.sourceTempId === source.nodeId && e.targetTempId === target.nodeId)) return edges
  return [...edges, {
    sourceTempId: source.nodeId, targetTempId: target.nodeId, sourcePort: source.port, targetPort: target.port,
  }]
}

/** The ports an edge is drawn between: the ones it was dragged from/to, else the best-facing pair. */
export function edgePorts(edge: ChainEdgeData, source: ChainNodeData, target: ChainNodeData) {
  if (edge.sourcePort && edge.targetPort) return { sourcePort: edge.sourcePort, targetPort: edge.targetPort }
  return getBestPorts(source, target)
}

// ── API payloads ────────────────────────────────────────────────────────────

/** Node settings the backend stores, i.e. everything but identity, label and position. */
const SAVED_FIELDS = [
  'promptId', 'inlinePrompt', 'personaId', 'conditionExpression', 'transformExpression', 'systemPrompt',
  'classifyLabels', 'switchExpression', 'loopCondition', 'loopMax', 'httpUrl', 'httpMethod', 'httpBody',
  'codeSnippet', 'variableName', 'variableValue', 'formatTemplate', 'filterExpression', 'delaySeconds',
  'noteText', 'mergeStrategy', 'mergeSeparator', 'fileSearchQuery', 'fileSearchTypes', 'fileSearchMaxResults',
  'mcpServerUrl', 'mcpToolName', 'mcpArguments',
] as const

const AI_NODE_FIELDS = [
  'inlinePrompt', 'systemPrompt', 'conditionExpression', 'transformExpression', 'classifyLabels',
  'switchExpression', 'loopCondition', 'loopMax', 'httpUrl', 'httpMethod', 'httpBody', 'codeSnippet',
  'variableName', 'variableValue', 'formatTemplate', 'filterExpression', 'delaySeconds', 'noteText',
  'mergeStrategy', 'mergeSeparator', 'fileSearchQuery', 'fileSearchTypes', 'fileSearchMaxResults',
  'mcpServerUrl', 'mcpToolName', 'mcpArguments', 'approvalMessage', 'approvalTimeout', 'approvalButtonLabel',
] as const

function pick<T extends object, K extends keyof T>(source: T, keys: readonly K[]): Pick<T, K> {
  return Object.fromEntries(keys.map(k => [k, source[k]])) as Pick<T, K>
}

/** A saved chain as canvas nodes/edges, renumbered from 1. `nextTempId` is the first free id. */
export function chainFromApi(chain: ChainApiResponse): GraphSnapshot & { nextTempId: number } {
  const tempIds = new Map<number, number>()
  const nodes: ChainNodeData[] = (chain.nodes || []).map((n, i) => {
    tempIds.set(n.id, i + 1)
    return {
      tempId: i + 1,
      nodeType: n.nodeType,
      label: n.label || n.nodeType,
      ...pick(n, SAVED_FIELDS),
      positionX: n.positionX,
      positionY: n.positionY,
      sortOrder: n.sortOrder,
    }
  })
  const edges = (chain.edges || []).map(e => ({
    sourceTempId: tempIds.get(e.sourceNodeId) ?? e.sourceNodeId,
    targetTempId: tempIds.get(e.targetNodeId) ?? e.targetNodeId,
    label: e.label,
    conditionBranch: e.conditionBranch,
  }))
  return { nodes, edges, nextTempId: nodes.length + 1 }
}

/** The nodes and edges of a POST/PUT /chains body. */
export function chainToApi({ nodes, edges }: GraphSnapshot) {
  return {
    nodes: nodes.map(n => ({
      tempId: n.tempId,
      nodeType: n.nodeType,
      label: n.label,
      ...pick(n, SAVED_FIELDS),
      positionX: n.positionX,
      positionY: n.positionY,
      sortOrder: n.sortOrder,
    })),
    edges: edges.map(e => pick(e, ['sourceTempId', 'targetTempId', 'label', 'conditionBranch'])),
  }
}

/** The graph as POST /chains/ai-command wants it. */
export function graphForAiCommand({ nodes, edges }: GraphSnapshot) {
  return {
    nodes: nodes.map(n => pick(n, [
      'tempId', 'nodeType', 'label', 'positionX', 'positionY', 'inlinePrompt', 'systemPrompt',
      'conditionExpression', 'transformExpression', 'httpUrl', 'httpMethod', 'noteText',
      'variableName', 'variableValue', 'classifyLabels',
    ])),
    edges: edges.map(e => pick(e, ['sourceTempId', 'targetTempId', 'label'])),
  }
}

// ── AI suggestions ──────────────────────────────────────────────────────────

export interface AiSuggestion {
  nodes: AiSuggestedNode[]
  edges?: AiSuggestedEdge[] | null
  /** Link the first new node to the selected node (or the last one on the canvas). */
  connectFromAnchor?: boolean
}

/**
 * Turn an AI suggestion into nodes and edges to append: a staggered row starting
 * at `origin`, with ids from `takeTempId`. Edges with an out-of-range index are dropped.
 */
export function placeSuggestion(
  suggestion: AiSuggestion,
  existing: ChainNodeData[],
  selectedNode: number | null,
  origin: Point,
  takeTempId: () => number,
): GraphSnapshot {
  const nodes: ChainNodeData[] = suggestion.nodes.map((n, i) => ({
    ...pick(n, AI_NODE_FIELDS),
    tempId: takeTempId(),
    nodeType: n.nodeType as NodeType,
    label: n.label || NODE_LABELS[n.nodeType] || n.nodeType,
    positionX: origin.x + i * 230,
    positionY: origin.y + (i % 2) * 110,
    sortOrder: existing.length + i,
  }))
  const inRange = (index: number) => index >= 0 && index < nodes.length
  const edges: ChainEdgeData[] = (suggestion.edges || [])
    .filter(e => inRange(e.sourceIndex) && inRange(e.targetIndex))
    .map(e => ({
      sourceTempId: nodes[e.sourceIndex].tempId,
      targetTempId: nodes[e.targetIndex].tempId,
      label: e.label,
      conditionBranch: e.conditionBranch,
    }))
  if (suggestion.connectFromAnchor && nodes.length > 0) {
    const anchorId = selectedNode ?? (existing.length > 0 ? existing[existing.length - 1].tempId : null)
    if (anchorId) edges.push({ sourceTempId: anchorId, targetTempId: nodes[0].tempId })
  }
  return { nodes, edges }
}

export interface SuggestedConnection {
  sourceTempId: number
  targetTempId: number
  label?: string
  conditionBranch?: string
}

/** AI-suggested connections as edges between the best-facing ports; unknown nodes are dropped. */
export function connectionsToEdges(suggested: SuggestedConnection[], nodes: ChainNodeData[]): ChainEdgeData[] {
  return suggested.flatMap(e => {
    const source = nodes.find(n => n.tempId === e.sourceTempId)
    const target = nodes.find(n => n.tempId === e.targetTempId)
    if (!source || !target) return []
    return [{ ...pick(e, ['sourceTempId', 'targetTempId', 'label', 'conditionBranch']), ...getBestPorts(source, target) }]
  })
}

export interface SuggestedPosition { tempId: number; positionX: number; positionY: number }

/** Move the nodes that have a suggested position; the rest stay put. */
export function applyPositions(nodes: ChainNodeData[], positions: SuggestedPosition[]): ChainNodeData[] {
  const byId = new Map(positions.map(p => [p.tempId, { positionX: p.positionX, positionY: p.positionY }]))
  return nodes.map(n => byId.has(n.tempId) ? { ...n, ...byId.get(n.tempId) } : n)
}

// ── Command bar ─────────────────────────────────────────────────────────────

export type ChainCommand =
  | { kind: 'empty' }
  | { kind: 'add'; nodeType: NodeType }
  | { kind: 'connect' | 'optimize' | 'run' | 'explain' }
  /** Not a built-in command: ask the AI. */
  | { kind: 'ai' }

/** What the command bar text asks for: a built-in action, or free text for the AI. */
export function parseCommand(text: string): ChainCommand {
  const normalized = text.trim().toLowerCase()
  if (!normalized) return { kind: 'empty' }

  const addMatch = normalized.match(/^\/?(?:add|insert|create)\s+(.+)$/)
  if (addMatch) {
    const requested = addMatch[1].replace(/[-\s]+/g, '_')
    const exact = ALL_NODES.find(n => n.type === requested || n.label.toLowerCase().replace(/[\s/-]+/g, '_') === requested)
    if (exact) return { kind: 'add', nodeType: exact.type as NodeType }
  }

  if (['/connect', 'connect', 'auto-connect'].includes(normalized)) return { kind: 'connect' }
  if (['/optimize', 'optimize', 'layout'].includes(normalized)) return { kind: 'optimize' }
  if (['/run', 'run', 'test'].includes(normalized)) return { kind: 'run' }
  if (['/explain', 'explain'].includes(normalized)) return { kind: 'explain' }

  const mentioned = ALL_NODES.find(n => normalized.includes(n.label.toLowerCase()) || normalized.includes(n.type.replace('_', ' ')))
  if (mentioned && /(add|insert|create|new)/.test(normalized)) return { kind: 'add', nodeType: mentioned.type as NodeType }

  return { kind: 'ai' }
}
