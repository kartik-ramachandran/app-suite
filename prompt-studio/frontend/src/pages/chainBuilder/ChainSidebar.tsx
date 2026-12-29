import type { CSSProperties } from 'react'
import PhosphorIcon from '../../components/PhosphorIcon'
import { NODE_CATEGORIES } from './nodeCategories'
import type { ChainEdgeData, ChainNodeData, NodeType } from './types'

interface ChainSidebarProps {
  name: string
  description: string
  category: string
  onNameChange: (value: string) => void
  onDescriptionChange: (value: string) => void
  onCategoryChange: (value: string) => void
  /** Which collapsible sections are open: 'info', 'connections' and each palette category. */
  expanded: Record<string, boolean>
  onToggleSection: (key: string) => void
  nodes: ChainNodeData[]
  edges: ChainEdgeData[]
  onAddNode: (type: NodeType) => void
  onPaletteDragStart: (type: string) => void
  onDeleteEdge: (index: number) => void
}

/** Left sidebar: workflow details, the node palette and the connection list. */
export default function ChainSidebar({
  name, description, category, onNameChange, onDescriptionChange, onCategoryChange,
  expanded, onToggleSection, nodes, edges, onAddNode, onPaletteDragStart, onDeleteEdge,
}: ChainSidebarProps) {
  return (
    <div className="cb-sidebar cb-sidebar-v2">
      {/* Workflow Info */}
      <div className="cb-sidebar-section">
        <div className="cb-section-header cb-section-header-rich" onClick={() => onToggleSection('info')}>
          <div className="cb-section-heading-block">
            <div className="cb-section-badge cb-section-badge-primary">
              <PhosphorIcon className="bi bi-diagram-3"></PhosphorIcon>
            </div>
            <div>
              <span className="cb-sidebar-eyebrow">Builder</span>
              <h4 className="cb-sidebar-title">Workflow</h4>
              <p className="cb-sidebar-subtitle">Set the workflow identity before wiring the canvas.</p>
            </div>
          </div>
          <PhosphorIcon className={`bi bi-chevron-${expanded.info ? 'up' : 'down'} cb-section-chevron`}></PhosphorIcon>
        </div>
        {!expanded.info && name && (
          <div className="cb-section-peek">
            <PhosphorIcon className="bi bi-diagram-3 cb-peek-info-icon"></PhosphorIcon>
            <span className="cb-peek-name">{name}</span>
          </div>
        )}
        {expanded.info && (
          <div className="cb-section-body">
            <div className="cb-form-group cb-form-group-modern">
              <label>Name <span className="cb-required-mark">*</span></label>
              <input type="text" value={name} onChange={(e) => onNameChange(e.target.value)} placeholder="My Workflow" />
            </div>
            <div className="cb-form-group cb-form-group-modern">
              <label>Description</label>
              <input type="text" value={description} onChange={(e) => onDescriptionChange(e.target.value)} placeholder="What does this workflow do?" />
            </div>
            <div className="cb-form-group cb-form-group-modern">
              <label>Category</label>
              <input type="text" value={category} onChange={(e) => onCategoryChange(e.target.value)} placeholder="e.g., Content Pipeline" />
            </div>
          </div>
        )}
      </div>

      {/* Node palette — collapsible categories */}
      {NODE_CATEGORIES.map(({ category: cat, nodes: catNodes }) => (
        <div key={cat} className="cb-sidebar-section cb-palette-category">
          <div className="cb-section-header cb-section-header-rich" onClick={() => onToggleSection(cat)}>
            <div className="cb-section-heading-block cb-section-heading-inline">
              <div className="cb-section-badge">
                <PhosphorIcon className="bi bi-plus-square"></PhosphorIcon>
              </div>
              <div>
                <h5 className="cb-palette-category-label">{cat}</h5>
                <span className="cb-section-count">{catNodes.length} blocks</span>
              </div>
            </div>
            <PhosphorIcon className={`bi bi-chevron-${expanded[cat] ? 'up' : 'down'} cb-section-chevron`}></PhosphorIcon>
          </div>
          {!expanded[cat] && (
            <div className="cb-section-peek cb-palette-peek">
              {catNodes.slice(0, 5).map(n => (
                <span key={n.type} className="cb-peek-icon" style={{ color: n.color }} title={n.label}>
                  <PhosphorIcon className={`bi ${n.icon}`}></PhosphorIcon>
                </span>
              ))}
              {catNodes.length > 5 && <span className="cb-peek-more">+{catNodes.length - 5}</span>}
            </div>
          )}
          {expanded[cat] && (
            <div className="cb-node-palette">
              {catNodes.map(({ type, label, icon, color }) => (
                <button
                  key={type}
                  className="cb-palette-btn"
                  draggable
                  onDragStart={(e) => {
                    onPaletteDragStart(type)
                    e.dataTransfer.effectAllowed = 'copy'
                    e.dataTransfer.setData('text/plain', type)
                  }}
                  onClick={() => onAddNode(type as NodeType)}
                  style={{ '--node-color': color } as CSSProperties}
                  title={label}
                >
                  <PhosphorIcon className={`bi ${icon}`}></PhosphorIcon>
                  <span>{label}</span>
                </button>
              ))}
            </div>
          )}
        </div>
      ))}

      {/* Connections */}
      {edges.length > 0 && (
        <div className="cb-sidebar-section">
          <div className="cb-section-header" onClick={() => onToggleSection('connections')}>
            <h4 className="cb-sidebar-title">Connections ({edges.length})</h4>
            <PhosphorIcon className={`bi bi-chevron-${expanded.connections ? 'up' : 'down'} cb-section-chevron`}></PhosphorIcon>
          </div>
          {!expanded.connections && (
            <div className="cb-section-peek">
              <span className="cb-peek-name">{edges.length} connection{edges.length !== 1 ? 's' : ''}</span>
            </div>
          )}
          {expanded.connections && (
            <div className="cb-edge-list">
              {edges.map((edge, i) => {
                const src = nodes.find(n => n.tempId === edge.sourceTempId)
                const tgt = nodes.find(n => n.tempId === edge.targetTempId)
                return (
                  <div key={`${edge.sourceTempId}-${edge.targetTempId}-${edge.label || 'edge'}-${i}`} className="cb-edge-item">
                    <span>{src?.label || '?'} → {tgt?.label || '?'}</span>
                    <button className="cb-edge-delete" onClick={() => onDeleteEdge(i)} title="Remove connection">
                      <PhosphorIcon className="bi bi-x"></PhosphorIcon>
                    </button>
                  </div>
                )
              })}
            </div>
          )}
        </div>
      )}
    </div>
  )
}
