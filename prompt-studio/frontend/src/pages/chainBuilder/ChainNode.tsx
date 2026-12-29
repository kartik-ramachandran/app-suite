import type { CSSProperties, MouseEvent, Ref } from 'react'
import PhosphorIcon from '../../components/PhosphorIcon'
import { PORTS } from './geometry'
import { NODE_COLORS, NODE_ICONS, tint } from './nodeCategories'
import { nodePreview } from './summary'
import type { ChainNodeData, PortPosition } from './types'

interface ChainNodeProps {
  ref: Ref<HTMLDivElement>
  node: ChainNodeData
  selected: boolean
  dragging: boolean
  /** The connector port of this node under the pointer, if any. */
  hoveredPort: PortPosition | null
  onSelect: () => void
  onEdit: () => void
  onDelete: () => void
  onMouseDown: (e: MouseEvent) => void
  onDoubleClick: (e: MouseEvent) => void
  onPortMouseDown: (port: PortPosition, e: MouseEvent) => void
  onPortHover: (port: PortPosition | null) => void
}

/** One node on the canvas: icon, label, setting preview, connector ports and hover actions. */
export default function ChainNode({
  ref, node, selected, dragging, hoveredPort,
  onSelect, onEdit, onDelete, onMouseDown, onDoubleClick, onPortMouseDown, onPortHover,
}: ChainNodeProps) {
  const color = NODE_COLORS[node.nodeType]
  const preview = nodePreview(node)
  return (
    <div
      ref={ref}
      className={`cb-node cb-node-${node.nodeType} ${selected ? 'selected' : ''} ${dragging ? 'dragging' : ''}`}
      style={{ left: node.positionX, top: node.positionY, '--node-color': color } as CSSProperties}
      onClick={(e) => { e.stopPropagation(); onSelect() }}
      onMouseDown={onMouseDown}
      onDoubleClick={onDoubleClick}
    >
      <div className="cb-node-inner">
        <div className="cb-node-icon-wrap" style={{ background: tint(color, 13), borderColor: tint(color, 27) }}>
          <PhosphorIcon className={`bi ${NODE_ICONS[node.nodeType]} cb-node-icon`} style={{ color }}></PhosphorIcon>
        </div>
        <div className="cb-node-body">
          <div className="cb-node-label">{node.label}</div>
          {preview && <div className="cb-node-preview">{preview}</div>}
        </div>
      </div>

      {/* Connector port dots — notes are informational, no connectors */}
      {node.nodeType !== 'note' && PORTS.map(port => (
        <div
          key={port}
          className={`cb-port cb-port-${port} ${hoveredPort === port ? 'cb-port-hover' : ''}`}
          onMouseDown={(e) => onPortMouseDown(port, e)}
          onMouseEnter={() => onPortHover(port)}
          onMouseLeave={() => onPortHover(null)}
        />
      ))}

      <div className="cb-node-actions">
        <button onClick={(e) => { e.stopPropagation(); onEdit() }} className="cb-node-action-btn edit" title="Edit">
          <PhosphorIcon className="bi bi-pencil"></PhosphorIcon>
        </button>
        <button onClick={(e) => { e.stopPropagation(); onDelete() }} className="cb-node-action-btn delete" title="Delete">
          <PhosphorIcon className="bi bi-trash"></PhosphorIcon>
        </button>
      </div>
    </div>
  )
}
