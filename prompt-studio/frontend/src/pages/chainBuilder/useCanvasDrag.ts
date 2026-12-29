import { useCallback, useEffect, useRef, useState, type MouseEvent as ReactMouseEvent } from 'react'
import type { PortRef } from './graph'
import type { InteractionMode, PortDragState, PortPosition } from './types'
import type { CanvasView } from './useCanvasView'
import type { ChainGraph } from './useChainGraph'

/** Everything dragged on the canvas: nodes, the background (pan) and connector ports (new edges). */
export function useCanvasDrag(graph: ChainGraph, view: CanvasView, mode: InteractionMode) {
  const { moveNode, connect } = graph
  const { panTo, getPan, toCanvas } = view

  const [draggingNode, setDraggingNode] = useState<number | null>(null)
  const [dragOffset, setDragOffset] = useState({ x: 0, y: 0 })
  const [isPanning, setIsPanning] = useState(false)
  const [panOrigin, setPanOrigin] = useState({ x: 0, y: 0, panX: 0, panY: 0 })
  const [portDrag, setPortDrag] = useState<PortDragState | null>(null)
  const [hoveredPort, setHoveredPort] = useState<PortRef | null>(null)
  // Mirrors for the window listeners below, which run between renders.
  const portDragRef = useRef<PortDragState | null>(null)
  const hoveredPortRef = useRef<PortRef | null>(null)

  const updatePortDrag = useCallback((next: PortDragState | null) => {
    portDragRef.current = next
    setPortDrag(next)
  }, [])

  const startPortDrag = (nodeId: number, port: PortPosition, e: ReactMouseEvent) => {
    if (mode !== 'select') return
    e.stopPropagation()
    e.preventDefault()
    const at = toCanvas(e)
    if (at) updatePortDrag({ sourceNodeId: nodeId, sourcePort: port, mouseX: at.x, mouseY: at.y })
  }

  const hoverPort = (target: PortRef | null) => {
    hoveredPortRef.current = target
    setHoveredPort(target)
  }

  const startNodeDrag = (tempId: number, e: ReactMouseEvent) => {
    if (mode !== 'select' || e.button !== 0) return
    e.stopPropagation()
    const node = graph.nodes.find(n => n.tempId === tempId)
    const at = toCanvas(e)
    if (!node || !at) return
    setDraggingNode(tempId)
    setDragOffset({ x: at.x - node.positionX, y: at.y - node.positionY })
    e.preventDefault()
  }

  /** Mouse down on the canvas: pans, unless it hit a node or port in select mode. */
  const startPan = (e: ReactMouseEvent) => {
    if (e.button !== 0) return
    const target = e.target as HTMLElement
    if (mode !== 'pan' && target.closest('.cb-node, .cb-port')) return
    const pan = getPan()
    setIsPanning(true)
    setPanOrigin({ x: e.clientX, y: e.clientY, panX: pan.x, panY: pan.y })
    e.preventDefault()
  }

  const onMouseMove = useCallback((e: MouseEvent) => {
    if (isPanning) {
      panTo({ x: panOrigin.panX + (e.clientX - panOrigin.x), y: panOrigin.panY + (e.clientY - panOrigin.y) })
      return
    }
    const at = toCanvas(e)
    if (!at) return
    if (draggingNode !== null) {
      moveNode(draggingNode, at.x - dragOffset.x, at.y - dragOffset.y)
    } else if (portDragRef.current) {
      updatePortDrag({ ...portDragRef.current, mouseX: at.x, mouseY: at.y })
    }
  }, [toCanvas, panTo, moveNode, updatePortDrag, dragOffset, draggingNode, isPanning, panOrigin])

  const onMouseUp = useCallback(() => {
    if (isPanning) setIsPanning(false)
    if (draggingNode !== null) {
      setDraggingNode(null)
      return
    }
    const drag = portDragRef.current
    if (drag && hoveredPortRef.current) {
      connect({ nodeId: drag.sourceNodeId, port: drag.sourcePort }, hoveredPortRef.current)
    }
    updatePortDrag(null)
  }, [connect, updatePortDrag, draggingNode, isPanning])

  useEffect(() => {
    window.addEventListener('mousemove', onMouseMove)
    window.addEventListener('mouseup', onMouseUp)
    return () => {
      window.removeEventListener('mousemove', onMouseMove)
      window.removeEventListener('mouseup', onMouseUp)
    }
  }, [onMouseMove, onMouseUp])

  return { draggingNode, portDrag, hoveredPort, startPortDrag, hoverPort, startNodeDrag, startPan }
}

export type CanvasDrag = ReturnType<typeof useCanvasDrag>
