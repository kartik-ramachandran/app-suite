import { useCallback, useRef, type DragEvent } from 'react'
import PhosphorIcon from '../../components/PhosphorIcon'
import ChainEdges from './ChainEdges'
import ChainNode from './ChainNode'
import type { ChainNodeData, InteractionMode } from './types'
import { useCanvasDrag } from './useCanvasDrag'
import type { CanvasView } from './useCanvasView'
import type { ChainGraph } from './useChainGraph'

interface ChainCanvasProps {
  graph: ChainGraph
  view: CanvasView
  mode: InteractionMode
  showGrid: boolean
  error: string | null
  onDismissError: () => void
  onEditNode: (node: ChainNodeData) => void
  /** Something from the node palette was dropped on the canvas. */
  onDropNode: (e: DragEvent) => void
}

/** The workflow canvas: pannable, zoomable stage with the edges and nodes. */
export default function ChainCanvas({ graph, view, mode, showGrid, error, onDismissError, onEditNode, onDropNode }: ChainCanvasProps) {
  const { nodes, edges, selectedNode, selectedEdge, select } = graph
  const { canvasRef, pan, scale } = view
  const { portDrag, draggingNode, hoveredPort, startPortDrag, hoverPort, startNodeDrag, startPan } = useCanvasDrag(graph, view, mode)
  const nodeRefs = useRef<Map<number, HTMLDivElement>>(new Map())
  const getNodeElement = useCallback((tempId: number) => nodeRefs.current.get(tempId), [])
  const setNodeElement = (tempId: number, el: HTMLDivElement | null) => {
    if (el) nodeRefs.current.set(tempId, el)
    else nodeRefs.current.delete(tempId)
  }

  return (
    <div
      ref={canvasRef}
      className={`cb-canvas ${portDrag ? 'port-dragging' : ''} ${mode === 'pan' ? 'cb-canvas-pan-mode' : ''} ${showGrid ? 'cb-canvas-grid-on' : 'cb-canvas-grid-off'}`}
      onClick={() => { if (mode === 'select') select(null) }}
      onMouseDown={startPan}
      onDragOver={(e) => { e.preventDefault(); e.dataTransfer.dropEffect = 'copy' }}
      onDrop={(e) => { e.preventDefault(); onDropNode(e) }}
    >
      {error && (
        <div className="cb-canvas-error">
          {error}
          <button onClick={onDismissError}><PhosphorIcon className="bi bi-x"></PhosphorIcon></button>
        </div>
      )}

      <div className="cb-canvas-stage" style={{ transform: `translate(${pan.x}px, ${pan.y}px) scale(${scale})`, transformOrigin: '0 0' }}>
        <ChainEdges
          nodes={nodes}
          edges={edges}
          selectedEdge={selectedEdge}
          onSelectEdge={(index) => select({ edge: index })}
          portDrag={portDrag}
          getNodeElement={getNodeElement}
        />
        {nodes.map(node => (
          <ChainNode
            key={node.tempId}
            ref={(el) => setNodeElement(node.tempId, el)}
            node={node}
            selected={selectedNode === node.tempId}
            dragging={draggingNode === node.tempId}
            hoveredPort={hoveredPort?.nodeId === node.tempId ? hoveredPort.port : null}
            onSelect={() => { if (mode === 'select') select({ node: node.tempId }) }}
            onEdit={() => onEditNode(node)}
            onDelete={() => graph.deleteNode(node.tempId)}
            onMouseDown={(e) => startNodeDrag(node.tempId, e)}
            onDoubleClick={(e) => { if (mode !== 'select') return; e.stopPropagation(); onEditNode(node) }}
            onPortMouseDown={(port, e) => startPortDrag(node.tempId, port, e)}
            onPortHover={(port) => hoverPort(port && { nodeId: node.tempId, port })}
          />
        ))}
      </div>
    </div>
  )
}
