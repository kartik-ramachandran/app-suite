import { bezierPath, bezierPointAt, getBezierControlPoints, getPortPosition } from './geometry'
import { edgePorts } from './graph'
import type { ChainEdgeData, ChainNodeData, PortDragState } from './types'

interface ChainEdgesProps {
  nodes: ChainNodeData[]
  edges: ChainEdgeData[]
  selectedEdge: number | null
  onSelectEdge: (index: number) => void
  /** The connection being dragged out of a port, if any. */
  portDrag: PortDragState | null
  /** The rendered element of a node, for its real size. */
  getNodeElement: (tempId: number) => HTMLElement | undefined
}

/** The SVG layer: one clickable bezier per edge, plus the dashed preview while linking. */
export default function ChainEdges({ nodes, edges, selectedEdge, onSelectEdge, portDrag, getNodeElement }: ChainEdgesProps) {
  const width = Math.max(1800, ...nodes.map(node => node.positionX + 360))
  const height = Math.max(1200, ...nodes.map(node => node.positionY + 260))
  const dragSource = portDrag && nodes.find(n => n.tempId === portDrag.sourceNodeId)

  return (
    <svg className="cb-edges-svg cb-edges-svg-stage" width={width} height={height}>
      <defs>
        <marker id="arrowhead" markerWidth="10" markerHeight="7" refX="8" refY="3.5" orient="auto">
          <polygon points="0 0, 10 3.5, 0 7" fill="#111111" />
        </marker>
        <marker id="arrowhead-preview" markerWidth="10" markerHeight="7" refX="8" refY="3.5" orient="auto">
          <polygon points="0 0, 10 3.5, 0 7" fill="#111111" />
        </marker>
      </defs>

      {edges.map((edge, i) => {
        const source = nodes.find(n => n.tempId === edge.sourceTempId)
        const target = nodes.find(n => n.tempId === edge.targetTempId)
        if (!source || !target) return null

        const ports = edgePorts(edge, source, target)
        const from = getPortPosition(source, ports.sourcePort, getNodeElement(edge.sourceTempId))
        const to = getPortPosition(target, ports.targetPort, getNodeElement(edge.targetTempId))
        const cp = getBezierControlPoints(from, to, ports.sourcePort, ports.targetPort)
        const labelPos = edge.label
          ? bezierPointAt(from, { x: cp.cp1x, y: cp.cp1y }, { x: cp.cp2x, y: cp.cp2y }, to, 0.5)
          : null

        return (
          <g key={`${edge.sourceTempId}-${edge.targetTempId}-${edge.label || 'edge'}-${i}`}>
            <path
              d={bezierPath(from, cp, to)}
              stroke="transparent"
              strokeWidth="16"
              fill="none"
              className="cb-edge-hitbox"
              onClick={(event) => { event.stopPropagation(); onSelectEdge(i) }}
            />
            <path
              d={bezierPath(from, cp, to)}
              stroke="#111111"
              strokeWidth="3"
              fill="none"
              className={selectedEdge === i ? 'cb-edge-path is-selected' : 'cb-edge-path'}
              markerEnd="url(#arrowhead)"
            />
            {edge.label && labelPos && (
              <text
                x={labelPos.x}
                y={labelPos.y - 8}
                textAnchor="middle"
                fontSize="11"
                fill="#111111"
                className={selectedEdge === i ? 'cb-edge-label is-selected' : 'cb-edge-label'}
                onClick={(event) => { event.stopPropagation(); onSelectEdge(i) }}
              >
                {edge.label}
              </text>
            )}
          </g>
        )
      })}

      {portDrag && dragSource && (() => {
        const from = getPortPosition(dragSource, portDrag.sourcePort, getNodeElement(portDrag.sourceNodeId))
        const to = { x: portDrag.mouseX, y: portDrag.mouseY }
        return (
          <path
            d={bezierPath(from, getBezierControlPoints(from, to, portDrag.sourcePort, null), to)}
            stroke="#111111"
            strokeWidth="2"
            strokeDasharray="6 3"
            fill="none"
            opacity="0.8"
            markerEnd="url(#arrowhead-preview)"
          />
        )
      })()}
    </svg>
  )
}
