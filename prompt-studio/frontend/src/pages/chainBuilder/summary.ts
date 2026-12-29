// Text and view models derived from a chain: the Workflow Insight summary, the
// one-line node previews, the run-history card and the gamefield office floor.
import { bubble } from '../../gamefield'
import type { FieldModel } from '../../gamefield'
import type { GraphSnapshot } from './graph'
import { NODE_LABELS } from './nodeCategories'
import type { ChainNodeData, ExecutionResult } from './types'

const plural = (n: number) => (n === 1 ? '' : 's')

/** Plain-language description of the selected node, or of the whole workflow. */
export function summarizeWorkflow({ nodes, edges }: GraphSnapshot, selectedNode: number | null): string {
  if (nodes.length === 0) {
    return 'This workflow is empty. Add a start node, then chain agent, logic, or output nodes to build a flow.'
  }

  const selected = selectedNode ? nodes.find(node => node.tempId === selectedNode) : null
  if (selected) {
    const outgoing = edges.filter(edge => edge.sourceTempId === selected.tempId).length
    const incoming = edges.filter(edge => edge.targetTempId === selected.tempId).length
    const details = [
      `${selected.label} is a ${NODE_LABELS[selected.nodeType] || selected.nodeType} node.`,
      incoming > 0 ? `It receives ${incoming} connection${plural(incoming)}.` : 'It does not receive any upstream input yet.',
      outgoing > 0 ? `It sends output to ${outgoing} node${plural(outgoing)}.` : 'It does not forward output to any downstream node yet.',
    ]
    if (selected.inlinePrompt) {
      details.push(`Configured prompt: ${selected.inlinePrompt.substring(0, 120)}${selected.inlinePrompt.length > 120 ? '...' : ''}`)
    } else if (selected.conditionExpression) {
      details.push(`Condition: ${selected.conditionExpression}`)
    } else if (selected.httpUrl) {
      details.push(`Calls ${selected.httpMethod || 'GET'} ${selected.httpUrl}`)
    }
    return details.join(' ')
  }

  const types = Array.from(new Set(nodes.map(node => NODE_LABELS[node.nodeType] || node.nodeType)))
  const starts = nodes.filter(node => node.nodeType === 'input').length
  const outputs = nodes.filter(node => node.nodeType === 'output').length
  return `This workflow has ${nodes.length} node${plural(nodes.length)} across ${types.join(', ')}. It currently has ${edges.length} connection${plural(edges.length)}, ${starts} start node${plural(starts)}, and ${outputs} output node${plural(outputs)}.`
}

/** The line under a node's label showing its main setting, or null when there is nothing to show. */
export function nodePreview(node: ChainNodeData): string | null {
  switch (node.nodeType) {
    case 'prompt':
    case 'agent': return node.inlinePrompt ? `${node.inlinePrompt.substring(0, 40)}…` : null
    case 'condition': return node.conditionExpression || null
    case 'transform': return node.transformExpression || null
    case 'http_request': return node.httpUrl ? `${node.httpMethod || 'GET'} ${node.httpUrl.substring(0, 24)}…` : null
    case 'web_search': return node.inlinePrompt ? `${node.inlinePrompt.substring(0, 36)}…` : '{{input}}'
    case 'set_variable': return node.variableName ? `${node.variableName} = ${node.variableValue?.substring(0, 16) ?? ''}` : null
    case 'delay': return node.delaySeconds ? `${node.delaySeconds}s delay` : null
    case 'note': return node.noteText ? `${node.noteText.substring(0, 40)}…` : null
    case 'classify': return node.classifyLabels ? `${node.classifyLabels.substring(0, 30)}…` : null
    case 'loop': return node.loopCondition || null
    case 'mcp': return node.mcpToolName || null
    default: return null
  }
}

export interface HistoryItem { label: string; time: string; status: 'success' | 'idle' }

/** Rows of the Run History card: the last run, or the canvas state before any run. */
export function runHistory(result: ExecutionResult | null, nodeCount: number, undoCount: number): HistoryItem[] {
  if (result) {
    return [
      { label: 'Workflow executed', time: 'Just now', status: 'success' },
      { label: 'Agent completed', time: `${result.stepResults.length} steps`, status: 'success' },
      { label: 'Output generated', time: `${Math.round(result.executionTimeMs)}ms`, status: 'success' },
    ]
  }
  return [
    { label: 'Workflow ready', time: 'No run yet', status: 'idle' },
    { label: 'Undo available', time: `${undoCount} change${plural(undoCount)}`, status: undoCount > 0 ? 'success' : 'idle' },
    { label: 'Nodes on canvas', time: `${nodeCount} total`, status: nodeCount > 0 ? 'success' : 'idle' },
  ]
}

/**
 * Gamefield: one desk per chain node. Before a run they sit idle; a run seats
 * each node that reported a step result and posts its output downstream.
 */
export function chainField(
  { nodes, edges }: GraphSnapshot,
  run: { result: ExecutionResult | null; executing: boolean; error: string | null; chainName: string },
): FieldModel {
  const { result, executing, error, chainName } = run
  const steps = result?.stepResults ?? []
  const byNode = new Map(steps.map(r => [r.nodeId, r]))

  return {
    title: chainName || 'Chain',
    subtitle: `${nodes.length} nodes · ${edges.length} links`,
    running: executing,
    agents: [
      ...nodes.map(n => {
        const step = byNode.get(n.tempId)
        return {
          id: `node-${n.tempId}`,
          name: n.label || n.nodeType,
          role: n.nodeType,
          status: (step?.error ? 'failed' : step ? 'done' : executing ? 'working' : 'idle') as 'failed' | 'done' | 'working' | 'idle',
          detail: step?.error ? bubble(step.error) : executing ? 'Running this step…' : bubble(step?.output),
          output: step ? step.output || step.error : undefined,
        }
      }),
      {
        id: 'runner',
        name: 'Runner',
        role: result ? `${result.totalTokens} tokens` : 'chain executor',
        status: error ? 'failed' : executing ? 'working' : result ? 'done' : 'idle',
        detail: error ? bubble(error) : executing ? 'Walking the graph…' : bubble(result?.finalOutput),
        output: result?.finalOutput || undefined,
        boss: true,
      },
    ],
    messages: edges
      .filter(e => byNode.has(e.sourceTempId) && byNode.has(e.targetTempId))
      .map(e => ({ id: `edge-${e.sourceTempId}-${e.targetTempId}`, from: `node-${e.sourceTempId}`, to: `node-${e.targetTempId}` })),
    events: steps.map(r => ({
      id: `step-${r.nodeId}`,
      text: r.error ? `${r.label} failed: ${r.error}` : `${r.label} produced ${r.tokensUsed} tokens.`,
      tone: r.error ? 'bad' as const : 'good' as const,
    })),
  }
}
