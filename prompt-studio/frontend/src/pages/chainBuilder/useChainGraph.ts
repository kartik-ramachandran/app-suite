import { useCallback, useEffect, useRef, useState } from 'react'
import { connectPorts, pushSnapshot, removeNode, type GraphSnapshot, type PortRef } from './graph'
import type { Point } from './geometry'
import type { ChainEdgeData, ChainNodeData, NodeType } from './types'

/** The chain's nodes and edges, the current selection and the undo history. */
export function useChainGraph() {
  const [nodes, setNodes] = useState<ChainNodeData[]>([])
  const [edges, setEdges] = useState<ChainEdgeData[]>([])
  const [selectedNode, setSelectedNode] = useState<number | null>(null)
  const [selectedEdge, setSelectedEdge] = useState<number | null>(null)
  const [undoStack, setUndoStack] = useState<GraphSnapshot[]>([])
  const nextTempIdRef = useRef(1)

  useEffect(() => {
    nextTempIdRef.current = Math.max(nextTempIdRef.current, ...nodes.map(node => node.tempId + 1), 1)
  }, [nodes])

  /** The next unused node id. */
  const takeTempId = useCallback(() => nextTempIdRef.current++, [])

  /** Remember the graph as it is now, so the next change can be undone. */
  const recordUndo = () => setUndoStack(s => pushSnapshot(s, { nodes, edges }))

  const undo = () => {
    if (undoStack.length === 0) return
    const previous = undoStack[undoStack.length - 1]
    setUndoStack(s => s.slice(0, -1))
    setNodes(previous.nodes)
    setEdges(previous.edges)
  }

  /** Replace everything with a freshly loaded chain. */
  const load = useCallback((graph: GraphSnapshot & { nextTempId: number }) => {
    setNodes(graph.nodes)
    setEdges(graph.edges)
    nextTempIdRef.current = graph.nextTempId
  }, [])

  const addNode = (nodeType: NodeType, label: string, at: Point) => {
    const node: ChainNodeData = {
      tempId: takeTempId(), nodeType, label, positionX: at.x, positionY: at.y, sortOrder: nodes.length,
    }
    setNodes(prev => [...prev, node])
  }

  const updateNode = (node: ChainNodeData) => setNodes(nodes.map(n => n.tempId === node.tempId ? node : n))

  const moveNode = useCallback((tempId: number, x: number, y: number) => {
    setNodes(prev => prev.map(n => n.tempId === tempId ? { ...n, positionX: x, positionY: y } : n))
  }, [])

  const deleteNode = (tempId: number) => {
    recordUndo()
    const next = removeNode({ nodes, edges }, tempId)
    setNodes(next.nodes)
    setEdges(next.edges)
    if (selectedNode === tempId) setSelectedNode(null)
    setSelectedEdge(null)
  }

  const deleteEdge = (edgeIndex: number) => {
    recordUndo()
    setEdges(edges.filter((_, index) => index !== edgeIndex))
    setSelectedEdge(null)
  }

  const connect = useCallback((source: PortRef, target: PortRef) => {
    setEdges(prev => connectPorts(prev, source, target))
  }, [])

  /** Select one node or one edge, or nothing. */
  const select = (target: { node: number } | { edge: number } | null) => {
    setSelectedNode(target && 'node' in target ? target.node : null)
    setSelectedEdge(target && 'edge' in target ? target.edge : null)
  }

  return {
    nodes, setNodes, edges, setEdges, takeTempId, load,
    selectedNode, selectedEdge, select,
    undoCount: undoStack.length, recordUndo, undo,
    addNode, updateNode, moveNode, deleteNode, deleteEdge, connect,
  }
}

export type ChainGraph = ReturnType<typeof useChainGraph>
