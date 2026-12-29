import { useState, useEffect, useLayoutEffect, useMemo, useCallback } from 'react'
import { useNavigate } from 'react-router-dom'
import api, { getPromptVersions, getPromptAudit, requestPromptApproval, approvePrompt } from '../services/api'
import { errorStatus } from '../utils/errors'
import { useLayoutControls } from '../components/layoutContext'
import ExecutionModal from '../components/ExecutionModal'
import SavedFilesPanel from '../components/SavedFilesPanel'
import { MEDIA_STUDIO_CATEGORIES, exportPrompts, parseImportFile } from './dashboard/constants'
import type { ImportedPrompt, Prompt, PromptAuditEvent, PromptVersion, QuickFilter } from './dashboard/types'
import { usePromptFilters, usePrompts } from './dashboard/usePrompts'
import { usePromptWizard } from './dashboard/usePromptWizard'
import DashboardSidebar from './dashboard/DashboardSidebar'
import PromptList from './dashboard/PromptList'
import PromptOpsPanel from './dashboard/PromptOpsPanel'
import QuickGenerateForm, { WizardHeader, WizardStepper } from './dashboard/PromptWizard'
import { CollectionPickerModal, ConfirmModal, ImportModal, RecyclerModal } from './dashboard/DashboardModals'
import '../App.css'
import './dashboard/Dashboard.css'

const MOBILE_QUERY_WIDTH = 900

function Dashboard() {
  const navigate = useNavigate()
  const {
    prompts, deletedPrompts, loading, error, setError, favorites, toggleFavorite,
    collections, topPerformers, fetchPrompts, fetchDeletedPrompts,
  } = usePrompts()
  const filters = usePromptFilters(prompts, favorites)
  const { filteredPrompts, quickFilter, selectedFolder } = filters

  const [showRecycler, setShowRecycler] = useState(false)
  const [confirm, setConfirm] = useState<{ message: string; action: () => void; buttonText: string } | null>(null)
  const [toast, setToast] = useState<{ message: string; visible: boolean }>({ message: '', visible: false })

  const [bulkMode, setBulkMode] = useState(false)
  const [selectedPrompts, setSelectedPrompts] = useState<number[]>([])

  const [showImportModal, setShowImportModal] = useState(false)
  const [importFile, setImportFile] = useState<File | null>(null)
  const [importPreview, setImportPreview] = useState<ImportedPrompt[]>([])
  const [importing, setImporting] = useState(false)
  const [showExportMenu, setShowExportMenu] = useState(false)

  const [executionPrompt, setExecutionPrompt] = useState<Prompt | null>(null)
  const [promptVersions, setPromptVersions] = useState<PromptVersion[]>([])
  const [promptAudit, setPromptAudit] = useState<PromptAuditEvent[]>([])

  const [isSidebarCollapsed, setIsSidebarCollapsed] = useState(false)
  const [isMobile, setIsMobile] = useState(() => window.innerWidth <= MOBILE_QUERY_WIDTH)

  const [collectionTargetId, setCollectionTargetId] = useState<number | null>(null)

  const showToast = useCallback((message: string) => {
    setToast({ message, visible: true })
    setTimeout(() => setToast({ message: '', visible: false }), 2000)
  }, [])

  const wizard = usePromptWizard({ prompts, showToast, onSaved: () => { void fetchPrompts() } })
  const editingPromptId = wizard.editingPromptId
  const editingPrompt = useMemo(
    () => prompts.find(prompt => prompt.id === editingPromptId) ?? null,
    [prompts, editingPromptId]
  )
  const isRequestApprovalDisabled = editingPrompt?.approvalStatus === 'pending' || editingPrompt?.approvalStatus === 'approved'

  const showConfirmation = (message: string, action: () => void, buttonText = 'Confirm') =>
    setConfirm({ message, action, buttonText })

  const handleConfirm = () => { confirm?.action(); setConfirm(null) }

  const handleCopyPrompt = async (content: string) => {
    try { await navigator.clipboard.writeText(content); showToast('Copied!') }
    catch { showToast('Failed to copy') }
  }

  const handleSharePrompt = (id: number) =>
    showConfirmation('Share this prompt to the public library?', async () => {
      try { await api.post(`/prompts/${id}/share`); showToast('Shared!'); fetchPrompts() }
      catch { showToast('Failed to share') }
    }, 'Share')

  const handleUnsharePrompt = (id: number) =>
    showConfirmation('Remove this prompt from the public library?', async () => {
      try { await api.post(`/prompts/${id}/unshare`); showToast('Removed'); fetchPrompts() }
      catch { showToast('Failed to unshare') }
    }, 'OK')

  const toggleBulkMode = () => { setBulkMode(!bulkMode); setSelectedPrompts([]) }
  const togglePromptSelection = (id: number) =>
    setSelectedPrompts(prev => prev.includes(id) ? prev.filter(p => p !== id) : [...prev, id])
  const selectAllPrompts = () =>
    setSelectedPrompts(selectedPrompts.length === filteredPrompts.length && filteredPrompts.length > 0 ? [] : filteredPrompts.map(p => p.id))

  const handleBulkDelete = async () => {
    if (!selectedPrompts.length) return
    try {
      await api.post('/prompts/bulk/delete', { ids: selectedPrompts })
      showToast(`${selectedPrompts.length} prompts moved to recycler`)
      setSelectedPrompts([]); setBulkMode(false); fetchPrompts(); fetchDeletedPrompts()
    } catch { showToast('Failed to delete') }
  }

  const handleBulkExport = (format: 'json' | 'csv') => {
    const toExport = selectedPrompts.length > 0 ? prompts.filter(p => selectedPrompts.includes(p.id)) : filteredPrompts
    if (!toExport.length) { showToast('No prompts to export'); return }
    exportPrompts(toExport, format)
    showToast(`Exported ${toExport.length} prompts`); setShowExportMenu(false)
  }

  const handleAddToCollection = async (collectionId: string) => {
    if (!collectionTargetId) return
    try {
      await api.post(`/collections/${collectionId}/prompts/${collectionTargetId}`)
      showToast('Added to collection!')
    } catch (err: unknown) {
      showToast(errorStatus(err) === 409 ? 'Already in that collection' : 'Failed to add')
    }
    setCollectionTargetId(null)
  }

  const loadPromptOps = async (promptId: string) => {
    try {
      const [versionsRes, auditRes] = await Promise.all([
        getPromptVersions(promptId),
        getPromptAudit(promptId)
      ])
      setPromptVersions(Array.isArray(versionsRes.data) ? versionsRes.data : [])
      setPromptAudit(Array.isArray(auditRes.data) ? auditRes.data : [])
    } catch {
      setPromptVersions([])
      setPromptAudit([])
    }
  }

  const handleEdit = (prompt: Prompt) => {
    if (MEDIA_STUDIO_CATEGORIES.includes(prompt.category)) {
      navigate(`/media-studio?load=${prompt.id}&category=${encodeURIComponent(prompt.category)}`)
      return
    }
    wizard.startEditing(prompt)
    loadPromptOps(String(prompt.id))
  }

  const handleRequestApproval = async () => {
    if (editingPromptId === null) return
    try {
      await requestPromptApproval(String(editingPromptId))
      showToast('Approval requested')
      await fetchPrompts()
      await loadPromptOps(String(editingPromptId))
    } catch {
      showToast('Failed to request approval')
    }
  }

  const handleApprovePrompt = async () => {
    if (editingPromptId === null) return
    try {
      await approvePrompt(String(editingPromptId))
      showToast('Prompt approved')
      await fetchPrompts()
      await loadPromptOps(String(editingPromptId))
    } catch {
      showToast('Failed to approve prompt')
    }
  }

  const handleDelete = (id: number) =>
    showConfirmation('Move this prompt to the recycler?', async () => {
      try {
        const p = prompts.find(x => x.id === id)
        if (p) { await api.put(`/prompts/${id}`, { ...p, isActive: false }); fetchPrompts(); fetchDeletedPrompts() }
      } catch { setError('Failed to move prompt to recycler') }
    }, 'Delete')

  const handleRestore = async (id: number) => {
    try {
      const p = deletedPrompts.find(x => x.id === id)
      if (p) { await api.put(`/prompts/${id}`, { ...p, isActive: true }); fetchPrompts(); fetchDeletedPrompts() }
    } catch { setError('Failed to restore') }
  }

  const handlePermanentDelete = (id: number) =>
    showConfirmation('Permanently delete? This cannot be undone.', async () => {
      try { await api.delete(`/prompts/${id}`); fetchDeletedPrompts() }
      catch { setError('Failed to permanently delete') }
    }, 'Delete')

  const handleImportFile = async (file: File) => {
    try {
      const parsed = parseImportFile(file.name, await file.text())
      if (!parsed) { showToast('Unsupported format'); return }
      setImportPreview(parsed)
      setImportFile(file)
    } catch { showToast('Failed to parse file') }
  }

  const clearImport = () => { setImportFile(null); setImportPreview([]) }

  const handleConfirmImport = async () => {
    if (!importPreview.length) return
    setImporting(true)
    try {
      let ok = 0
      for (const p of importPreview) { try { await api.post('/prompts', p); ok++ } catch { /* skip */ } }
      if (ok > 0) { showToast(`Imported ${ok} prompt(s)`); fetchPrompts() }
      setShowImportModal(false); clearImport()
    } catch { showToast('Import failed') } finally { setImporting(false) }
  }

  const { setBreadcrumbs, setHeaderActions } = useLayoutControls()
  useLayoutEffect(() => {
    setBreadcrumbs([{ label: 'Dashboard' }])
    setHeaderActions(null)
    return () => { setBreadcrumbs([]); setHeaderActions(null) }
  }, [setBreadcrumbs, setHeaderActions])

  useEffect(() => {
    const handleResize = () => setIsMobile(window.innerWidth <= MOBILE_QUERY_WIDTH)
    window.addEventListener('resize', handleResize)
    return () => window.removeEventListener('resize', handleResize)
  }, [])

  if (loading) return <div className="loading">Loading prompts...</div>

  const filterTitle: Record<QuickFilter, string> = {
    all: selectedFolder ?? 'My Prompts',
    favorites: 'Favorites',
    recent: 'Recent',
    shared: 'Shared with me'
  }

  const pickFilter = (filter: QuickFilter) => { filters.setQuickFilter(filter); filters.setSelectedFolder(null) }

  return (
    <>
      {collectionTargetId !== null && (
        <CollectionPickerModal
          collections={collections}
          onPick={handleAddToCollection}
          onClose={() => setCollectionTargetId(null)}
        />
      )}

      {confirm && (
        <ConfirmModal
          message={confirm.message}
          confirmText={confirm.buttonText}
          onConfirm={handleConfirm}
          onCancel={() => setConfirm(null)}
        />
      )}

      {/* ══ MAIN 3-COLUMN LAYOUT ══ */}
      <div className={`gp-dashboard-workspace gpd-workspace${isMobile ? ' is-mobile' : ''}`}>
        <DashboardSidebar
          isMobile={isMobile}
          collapsed={isSidebarCollapsed}
          onToggleCollapsed={() => setIsSidebarCollapsed(current => !current)}
          quickFilter={quickFilter}
          selectedFolder={selectedFolder}
          onFilter={pickFilter}
          onFolder={folder => { filters.setQuickFilter('all'); filters.setSelectedFolder(folder) }}
          counts={{
            all: prompts.length,
            favorites: favorites.filter(id => prompts.some(p => p.id === id)).length,
            shared: prompts.filter(p => p.isPublic).length,
            recent: filters.recentCount,
            deleted: deletedPrompts.length,
          }}
          folders={filters.folders}
          hasFolders={filters.hasFolders}
          showRecycler={showRecycler}
          onOpenRecycler={() => { setShowRecycler(true); fetchDeletedPrompts() }}
          onFolderHint={() => showToast('Name a prompt "Folder/Prompt Name" to create a folder automatically')}
        />

        <PromptList
          isMobile={isMobile}
          title={filterTitle[quickFilter]}
          filteredPrompts={filteredPrompts}
          displayedPrompts={filters.displayedPrompts}
          showAll={filters.showAllList}
          onToggleShowAll={() => filters.setShowAllList(!filters.showAllList)}
          searchQuery={filters.searchQuery}
          onSearch={filters.setSearchQuery}
          error={error}
          onDismissError={() => setError(null)}
          favorites={favorites}
          bulkMode={bulkMode}
          onToggleBulkMode={toggleBulkMode}
          selectedIds={selectedPrompts}
          onToggleSelected={togglePromptSelection}
          onSelectAll={selectAllPrompts}
          onBulkDelete={handleBulkDelete}
          onImport={() => setShowImportModal(true)}
          onExport={handleBulkExport}
          showExportMenu={showExportMenu}
          onToggleExportMenu={() => setShowExportMenu(!showExportMenu)}
          onEdit={handleEdit}
          onRun={setExecutionPrompt}
          onCopy={handleCopyPrompt}
          onToggleFavorite={toggleFavorite}
          onShare={handleSharePrompt}
          onUnshare={handleUnsharePrompt}
          onAddToCollection={setCollectionTargetId}
          onDelete={handleDelete}
        />

        {/* ── RIGHT: CREATE NEW PROMPT WIZARD ── */}
        <div className="gp-dashboard-builder-pane gpd-builder-pane">
          <div className={`gp-dashboard-builder-content gpd-builder-content${isMobile ? ' is-mobile' : ''}`}>
            <WizardHeader wizard={wizard} isMobile={isMobile} />
            <WizardStepper wizard={wizard} isMobile={isMobile} />

            {/* Files kept from the free PDF tools; renders nothing when empty. */}
            <SavedFilesPanel />

            <PromptOpsPanel
              isMobile={isMobile}
              editing={editingPromptId !== null}
              requestApprovalDisabled={isRequestApprovalDisabled}
              onRequestApproval={handleRequestApproval}
              onApprove={handleApprovePrompt}
              versions={promptVersions}
              audit={promptAudit}
              topPerformers={topPerformers}
            />

            <QuickGenerateForm wizard={wizard} isMobile={isMobile} showToast={showToast} />
          </div>
        </div>
      </div>

      {/* ══ MODALS ══ */}

      {showRecycler && (
        <RecyclerModal
          deletedPrompts={deletedPrompts}
          onRestore={handleRestore}
          onPermanentDelete={handlePermanentDelete}
          onClose={() => setShowRecycler(false)}
        />
      )}

      {showImportModal && (
        <ImportModal
          file={importFile}
          preview={importPreview}
          importing={importing}
          onFile={handleImportFile}
          onClear={clearImport}
          onConfirm={handleConfirmImport}
          onHide={() => setShowImportModal(false)}
          onCancel={() => { setShowImportModal(false); clearImport() }}
        />
      )}

      {toast.visible && <div className="toast-notification">{toast.message}</div>}

      {executionPrompt && (
        <ExecutionModal
          isOpen
          onClose={() => setExecutionPrompt(null)}
          prompt={{ id: String(executionPrompt.id), name: executionPrompt.name, content: executionPrompt.content, isTemplate: executionPrompt.isTemplate }}
        />
      )}
    </>
  )
}

export default Dashboard
