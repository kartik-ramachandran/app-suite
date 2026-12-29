import { useState } from 'react'
import api from '../../services/api'
import {
  applyPositions, connectionsToEdges, graphForAiCommand, parseCommand, placeSuggestion,
  type SuggestedConnection, type SuggestedPosition,
} from './graph'
import { ALL_NODES } from './nodeCategories'
import { summarizeWorkflow } from './summary'
import type { AiSuggestedEdge, AiSuggestedNode, NodeType } from './types'
import type { CanvasView } from './useCanvasView'
import type { ChainDocument } from './useChainDocument'
import type { ChainGraph } from './useChainGraph'

interface CommandDeps {
  graph: ChainGraph
  view: CanvasView
  doc: ChainDocument
  showToast: (message: string) => void
  /** Open the test-run panel ("run"). */
  onRun: () => void
}

interface AiCommandResponse {
  message?: string
  shouldConnectFromAnchor?: boolean
  nodes?: AiSuggestedNode[]
  edges?: AiSuggestedEdge[]
}

const plural = (n: number) => (n !== 1 ? 's' : '')

/** The command bar, its quick actions (AI connect / layout, explain) and the Workflow Insight text. */
export function useChainCommands({ graph, view, doc, showToast, onRun }: CommandDeps) {
  const { nodes, edges, selectedNode } = graph
  const [prompt, setPrompt] = useState('')
  const [aiLoading, setAiLoading] = useState(false)
  const [insight, setInsight] = useState('Select a node or use Explain to generate a quick workflow summary.')

  /** Drop a new node near the middle of the visible canvas. */
  const addNode = (nodeType: NodeType) => {
    const centre = view.visibleCentre()
    graph.addNode(nodeType, nodeType.charAt(0).toUpperCase() + nodeType.slice(1), {
      x: (centre ? centre.x - 75 : 200) + (Math.random() - 0.5) * 100,
      y: (centre ? centre.y - 30 : 150) + (Math.random() - 0.5) * 80,
    })
  }

  const explain = () => {
    setInsight(summarizeWorkflow(graph, selectedNode))
    showToast(selectedNode ? 'Node explanation updated' : 'Workflow summary updated')
  }

  const autoConnect = async () => {
    if (nodes.length < 2) {
      showToast('Add at least two nodes to auto-connect them')
      return
    }
    setAiLoading(true)
    showToast('AI is connecting nodes…')
    try {
      const { data } = await api.post<{ message: string; edges: SuggestedConnection[] }>('/chains/ai-connect', {
        chainName: doc.name,
        nodes: nodes.map(n => ({ tempId: n.tempId, nodeType: n.nodeType, label: n.label })),
      })
      if (data.edges && data.edges.length > 0) {
        graph.recordUndo()
        graph.setEdges(connectionsToEdges(data.edges, nodes))
        setInsight(data.message || 'Nodes connected by AI.')
        showToast(data.message || 'Workflow auto-connected by AI')
      } else {
        showToast('AI returned no connections')
      }
    } catch {
      showToast('AI connect failed — check API key in Settings')
    } finally {
      setAiLoading(false)
    }
  }

  const optimizeLayout = async () => {
    if (nodes.length === 0) {
      showToast('Add nodes to optimize the layout')
      return
    }
    setAiLoading(true)
    showToast('AI is optimising layout…')
    try {
      const { data } = await api.post<{ message: string; positions: SuggestedPosition[] }>('/chains/ai-layout', {
        chainName: doc.name,
        nodes: nodes.map(n => ({ tempId: n.tempId, nodeType: n.nodeType, label: n.label, positionX: n.positionX, positionY: n.positionY })),
        edges: edges.map(e => ({ sourceTempId: e.sourceTempId, targetTempId: e.targetTempId })),
      })
      if (data.positions && data.positions.length > 0) {
        graph.recordUndo()
        graph.setNodes(prev => applyPositions(prev, data.positions))
        view.fitNow(applyPositions(nodes, data.positions))
        setInsight(data.message || 'Layout optimised by AI.')
        showToast(data.message || 'Layout optimised by AI')
      } else {
        showToast('AI returned no positions')
      }
    } catch {
      showToast('AI layout failed — check API key in Settings')
    } finally {
      setAiLoading(false)
    }
  }

  /** Free text: the AI answers with nodes and edges to append. */
  const askAi = async (request: string) => {
    setAiLoading(true)
    showToast('Asking AI...')
    try {
      const { data } = await api.post<AiCommandResponse>('/chains/ai-command', {
        prompt: request,
        chainName: doc.name,
        chainDescription: doc.description,
        ...graphForAiCommand(graph),
        selectedNodeTempId: selectedNode,
      })
      const { message } = data
      if (!data.nodes || data.nodes.length === 0) {
        setInsight(message || 'AI did not suggest any changes.')
        showToast(message || 'No changes suggested')
        return
      }

      const centre = view.visibleCentre() ?? { x: 300, y: 200 }
      const added = placeSuggestion(
        { nodes: data.nodes, edges: data.edges, connectFromAnchor: data.shouldConnectFromAnchor },
        nodes,
        selectedNode,
        // To the right of what is already there.
        { x: nodes.length > 0 ? Math.max(...nodes.map(n => n.positionX)) + 240 : centre.x, y: centre.y },
        graph.takeTempId,
      )
      graph.recordUndo()
      graph.setNodes(prev => [...prev, ...added.nodes])
      graph.setEdges(prev => [...prev, ...added.edges])
      const count = added.nodes.length
      setInsight(message || `Added ${count} node${plural(count)}`)
      showToast(message || `Added ${count} AI node${plural(count)}`)
    } catch (err) {
      setInsight((err as { response?: { data?: { message?: string } } })?.response?.data?.message || 'AI command failed. Check your API key in Settings.')
      showToast('AI command failed')
    } finally {
      setAiLoading(false)
    }
  }

  const submit = async () => {
    const command = parseCommand(prompt)
    if (command.kind === 'empty') {
      showToast('Type a command to guide your workflow')
      return
    }
    setPrompt('')
    switch (command.kind) {
      case 'add':
        addNode(command.nodeType)
        showToast(`${ALL_NODES.find(n => n.type === command.nodeType)?.label || 'Node'} added to the canvas`)
        break
      case 'connect': await autoConnect(); break
      case 'optimize': await optimizeLayout(); break
      case 'run':
        onRun()
        showToast('Execution panel opened')
        break
      case 'explain': explain(); break
      case 'ai': await askAi(prompt.trim()); break
    }
  }

  return { prompt, setPrompt, submit, aiLoading, insight, addNode, explain, autoConnect, optimizeLayout }
}

export type ChainCommands = ReturnType<typeof useChainCommands>
