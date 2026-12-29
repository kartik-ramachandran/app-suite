import PhosphorIcon from '../components/PhosphorIcon'
import { useState, useEffect, useRef, useLayoutEffect, useMemo, type DragEvent } from 'react'
import { useParams } from 'react-router-dom'
import { useTranslation } from 'react-i18next'
import { useLayoutControls } from '../components/layoutContext'
import { AgentStage, useFieldView } from '../gamefield'
import type { PromptPickerPrompt } from '../components/PromptPicker'
import CopyTextDialog from '../components/CopyTextDialog'
import { useToast } from '../hooks/useToast'
import { consumeCosmosHandoff } from '../utils/cosmosHandoff'
import '../App.css'
import './chainBuilder/ChainBuilder.css'
import type { ChainNodeData, InteractionMode, NodeType } from './chainBuilder/types'
import { ALL_NODES, NODE_LABELS } from './chainBuilder/nodeCategories'
import { MAX_ZOOM } from './chainBuilder/geometry'
import { chainField, runHistory } from './chainBuilder/summary'
import { useChainGraph } from './chainBuilder/useChainGraph'
import { useCanvasView } from './chainBuilder/useCanvasView'
import { useChainDocument } from './chainBuilder/useChainDocument'
import { useChainCommands } from './chainBuilder/useChainCommands'
import ChainSidebar from './chainBuilder/ChainSidebar'
import ChainCanvas from './chainBuilder/ChainCanvas'
import CanvasOverlay from './chainBuilder/CanvasOverlay'
import { CanvasTopTools, ChainTopbar } from './chainBuilder/ChainToolbars'
import ExecutionPanel from './chainBuilder/ExecutionPanel'
import EditNodeModal from './chainBuilder/EditNodeModal'

/** True while the keyboard belongs to a text field, so Delete must not remove nodes. */
function isTyping(): boolean {
  const active = document.activeElement
  return active instanceof HTMLInputElement || active instanceof HTMLTextAreaElement || active instanceof HTMLSelectElement
    || !!(active as HTMLElement | null)?.isContentEditable
}

function ChainBuilder() {
  const { t } = useTranslation()
  const { id } = useParams<{ id: string }>()
  const { setBreadcrumbs, setHeaderActions } = useLayoutControls()
  const { stageProps } = useFieldView('chain-builder')

  const { toast, showToast } = useToast()
  const graph = useChainGraph()
  const view = useCanvasView()
  const doc = useChainDocument(id, graph, showToast)
  const [showExecutePanel, setShowExecutePanel] = useState(false)
  const commands = useChainCommands({ graph, view, doc, showToast, onRun: () => setShowExecutePanel(true) })

  const [interactionMode, setInteractionMode] = useState<InteractionMode>('select')
  const [showCanvasGrid, setShowCanvasGrid] = useState(true)
  const [shareDialogUrl, setShareDialogUrl] = useState('')
  const [editNode, setEditNode] = useState<ChainNodeData | null>(null)
  const [expanded, setExpanded] = useState<Record<string, boolean>>({
    info: true, Core: true, Tools: true, Logic: true, Data: true, connections: false,
  })
  const draggedNodeTypeRef = useRef<string | null>(null)

  const { nodes, edges, undoCount } = graph
  const { name, error, executing, executionResult, suggestName } = doc
  const { setPrompt: setCommandPrompt } = commands

  // Consume a pending Cosmos handoff (AI-routed from the knowledge graph). The
  // brief lands in the command bar so one Enter builds the workflow from it.
  useEffect(() => {
    if (id) return // only on a fresh canvas, never over a loaded workflow
    const handoff = consumeCosmosHandoff('/chain-builder')
    if (!handoff?.input) return
    setCommandPrompt(handoff.input)
    if (handoff.title) suggestName(handoff.title)
  }, [id, setCommandPrompt, suggestName])

  // Re-subscribed on every render, so the shortcuts always act on the current graph.
  useEffect(() => {
    const onKey = (e: KeyboardEvent) => {
      if (e.key === 'Escape') setEditNode(null)
      if ((e.ctrlKey || e.metaKey) && e.key === 'z') { e.preventDefault(); graph.undo() }
      if ((e.key === 'Delete' || e.key === 'Backspace') && !isTyping()) {
        if (graph.selectedEdge !== null) graph.deleteEdge(graph.selectedEdge)
        else if (graph.selectedNode !== null) graph.deleteNode(graph.selectedNode)
      }
    }
    window.addEventListener('keydown', onKey)
    return () => window.removeEventListener('keydown', onKey)
  })

  useLayoutEffect(() => {
    setBreadcrumbs([
      { label: t('nav.dashboard'), path: '/dashboard' },
      { label: t('chains.title'), path: '/chains' },
      { label: id ? name || t('chains.title') : t('chains.createNew') }
    ])
    return () => { setBreadcrumbs([]) }
  }, [id, name, setBreadcrumbs, t])

  useEffect(() => {
    setHeaderActions(null)
    return () => { setHeaderActions(null) }
  }, [setHeaderActions])

  const handleDropNode = (e: DragEvent) => {
    const nodeType = draggedNodeTypeRef.current || e.dataTransfer.getData('text/plain')
    draggedNodeTypeRef.current = null
    const at = view.toCanvas(e)
    if (!nodeType || !at) return
    const definition = ALL_NODES.find(n => n.type === nodeType)
    graph.addNode(nodeType as NodeType, definition?.label || nodeType, { x: at.x - 80, y: at.y - 35 })
    showToast(`${definition?.label || 'Node'} dropped onto canvas`)
  }

  const handleCentreCanvas = () => {
    const target = graph.selectedNode ? nodes.find(node => node.tempId === graph.selectedNode) : null
    view.centreOn(target ? { x: target.positionX + 80, y: target.positionY + 35 } : undefined)
  }

  const handleExportWorkflow = () => {
    const snapshot = { name, description: doc.description, category: doc.category, zoom: view.zoom, nodes, edges }
    const blob = new Blob([JSON.stringify(snapshot, null, 2)], { type: 'application/json' })
    const url = URL.createObjectURL(blob)
    const link = document.createElement('a')
    link.href = url
    link.download = `${(name || 'workflow').replace(/\s+/g, '-').toLowerCase()}-snapshot.json`
    link.click()
    URL.revokeObjectURL(url)
    showToast('Workflow snapshot downloaded')
  }

  const handleShareWorkflow = async () => {
    if (!id) {
      showToast('Save the workflow first to share it')
      return
    }
    const shareUrl = `${window.location.origin}/chain-builder/${id}`
    try {
      if (navigator.clipboard?.writeText) {
        await navigator.clipboard.writeText(shareUrl)
        showToast('Workflow link copied to clipboard')
        return
      }
    } catch {
      // Fall through to the custom copy dialog when clipboard access is unavailable.
    }
    setShareDialogUrl(shareUrl)
  }

  const applySavedPromptToEditNode = (prompt: PromptPickerPrompt) => {
    if (!editNode) return
    const hasGenericLabel = !editNode.label || editNode.label === NODE_LABELS[editNode.nodeType]
    setEditNode({
      ...editNode,
      label: hasGenericLabel ? prompt.name : editNode.label,
      promptId: prompt.id,
      inlinePrompt: prompt.content,
    })
    showToast(`Loaded prompt: ${prompt.name}`)
  }

  const field = useMemo(
    () => chainField({ nodes, edges }, { result: executionResult, executing, error, chainName: name }),
    [nodes, edges, executionResult, executing, error, name]
  )
  const toggleExecutePanel = () => setShowExecutePanel(current => !current)

  return (
    <>
      <CopyTextDialog
        open={!!shareDialogUrl}
        title="Copy workflow link"
        description="Clipboard access was unavailable. Copy the link below to share this workflow."
        value={shareDialogUrl}
        onClose={() => setShareDialogUrl('')}
      />
      <AgentStage {...stageProps} model={field} />

      <div className="cb-layout cb-layout-v2">
        <ChainSidebar
          name={name}
          description={doc.description}
          category={doc.category}
          onNameChange={doc.setName}
          onDescriptionChange={doc.setDescription}
          onCategoryChange={doc.setCategory}
          expanded={expanded}
          onToggleSection={(key) => setExpanded(prev => ({ ...prev, [key]: !prev[key] }))}
          nodes={nodes}
          edges={edges}
          onAddNode={commands.addNode}
          onPaletteDragStart={(type) => { draggedNodeTypeRef.current = type }}
          onDeleteEdge={graph.deleteEdge}
        />

        <div className="cb-workspace">
          <ChainTopbar
            doc={doc}
            isSaved={!!id}
            canUndo={undoCount > 0}
            onUndo={graph.undo}
            onToggleRunPanel={toggleExecutePanel}
            onShare={handleShareWorkflow}
          />

          <div className="cb-canvas-shell">
            <CanvasTopTools
              commands={commands}
              zoom={view.zoom}
              onZoomChange={view.setZoom}
              onToggleRunPanel={toggleExecutePanel}
              onFit={() => view.fit(nodes)}
              onCentre={handleCentreCanvas}
              onExport={handleExportWorkflow}
            />

            <div className="cb-canvas-body">
              <ChainCanvas
                graph={graph}
                view={view}
                mode={interactionMode}
                showGrid={showCanvasGrid}
                error={error}
                onDismissError={() => doc.setError(null)}
                onEditNode={(node) => setEditNode({ ...node })}
                onDropNode={handleDropNode}
              />

              {/* Empty state — outside transform stage so 50%/50% is relative to the canvas container */}
              {nodes.length === 0 && (
                <div className="cb-canvas-empty">
                  <PhosphorIcon className="bi bi-diagram-3"></PhosphorIcon>
                  <h3>Start building your workflow</h3>
                  <p>Add nodes from the sidebar, then drag between the connector dots to link them</p>
                </div>
              )}

              <CanvasOverlay
                history={runHistory(executionResult, nodes.length, undoCount)}
                hasRun={!!executionResult}
                insight={commands.insight}
                onRefreshInsight={commands.explain}
                mode={interactionMode}
                onModeChange={setInteractionMode}
                showGrid={showCanvasGrid}
                onToggleGrid={() => setShowCanvasGrid(current => !current)}
                onZoomIn={() => view.setZoom(current => Math.min(MAX_ZOOM, current + 10))}
                canUndo={undoCount > 0}
                onUndo={graph.undo}
                onOptimizeLayout={commands.optimizeLayout}
              />

              {showExecutePanel && (
                <ExecutionPanel
                  input={doc.executeInput}
                  onInputChange={doc.setExecuteInput}
                  executing={executing}
                  canRun={!!id}
                  result={executionResult}
                  onRun={doc.execute}
                  onClose={() => setShowExecutePanel(false)}
                />
              )}
            </div>
          </div>
        </div>
      </div>

      {editNode && (
        <EditNodeModal
          node={editNode}
          onChange={(field, value) => setEditNode({ ...editNode, [field]: value })}
          onApplyPrompt={applySavedPromptToEditNode}
          onClearPrompt={() => setEditNode({ ...editNode, promptId: undefined })}
          onClose={() => setEditNode(null)}
          onSave={() => { graph.updateNode(editNode); setEditNode(null) }}
        />
      )}

      {toast && <div className="toast-notification">{toast}</div>}
    </>
  )
}

export default ChainBuilder
