import { useEffect, useRef, useState } from 'react'
import { Link } from 'react-router-dom'
import PhosphorIcon from '../../components/PhosphorIcon'
import { LIST_PREVIEW_COUNT, getCategoryStyle } from './constants'
import type { Prompt } from './types'

export interface PromptCardActions {
  onEdit: (prompt: Prompt) => void
  onRun: (prompt: Prompt) => void
  onCopy: (content: string) => void
  onToggleFavorite: (id: number) => void
  onShare: (id: number) => void
  onUnshare: (id: number) => void
  onAddToCollection: (id: number) => void
  onDelete: (id: number) => void
}

interface PromptCardProps extends PromptCardActions {
  prompt: Prompt
  bulkMode: boolean
  selected: boolean
  favorite: boolean
  menuOpen: boolean
  onToggleMenu: () => void
  onCloseMenu: () => void
  onToggleSelected: () => void
}

function PromptCard({
  prompt, bulkMode, selected, favorite, menuOpen, onToggleMenu, onCloseMenu, onToggleSelected,
  onEdit, onRun, onCopy, onToggleFavorite, onShare, onUnshare, onAddToCollection, onDelete,
}: PromptCardProps) {
  const cs = getCategoryStyle(prompt.category)
  const menuRef = useRef<HTMLDivElement | null>(null)

  // Close the open menu on any click outside it.
  useEffect(() => {
    if (!menuOpen) return
    const close = (e: MouseEvent) => {
      if (menuRef.current && !menuRef.current.contains(e.target as Node)) onCloseMenu()
    }
    document.addEventListener('mousedown', close)
    return () => document.removeEventListener('mousedown', close)
  }, [menuOpen, onCloseMenu])

  const act = (fn: () => void) => () => { onCloseMenu(); fn() }

  return (
    <div className={`gpd-prompt-card${selected ? ' is-selected' : ''}`}>
      <div className="gpd-prompt-card-row">
        {bulkMode && (
          <input type="checkbox" checked={selected} onChange={onToggleSelected}
            className="gpd-prompt-check" onClick={e => e.stopPropagation()}
          />
        )}
        {/* Category icon */}
        <div className="gpd-category-icon" style={{ background: cs.bg }}>
          <PhosphorIcon className={`bi bi-${cs.icon}`} />
        </div>
        <div className="gpd-prompt-body">
          <div className="gpd-prompt-title-row">
            <span className="gpd-prompt-name">{prompt.name}</span>
            {prompt.currentVersion && <span className="gpd-pill gpd-pill-version">v{prompt.currentVersion}</span>}
            {prompt.approvalStatus && (
              <span className={`gpd-pill gpd-pill-approval${prompt.approvalStatus === 'approved' ? ' is-approved' : ''}`}>{prompt.approvalStatus}</span>
            )}
            <span className="gpd-pill gpd-pill-active">Active</span>
          </div>
          <p className="gpd-prompt-content">{prompt.content}</p>
          <span className="gpd-prompt-date">
            {new Date(prompt.createdAt).toLocaleDateString('en-GB', { day: 'numeric', month: 'short', year: 'numeric' })}
          </span>
        </div>
        {/* 3-dot menu */}
        <div ref={menuRef} className="gpd-menu-anchor">
          <button onClick={e => { e.stopPropagation(); onToggleMenu() }} className="gpd-menu-toggle">
            <PhosphorIcon className="bi bi-three-dots" />
          </button>
          {menuOpen && (
            <div className="gpd-menu">
              <button className="export-dropdown-item" onClick={act(() => onEdit(prompt))}><PhosphorIcon className="bi bi-pencil" /> Edit</button>
              <button className="export-dropdown-item" onClick={act(() => onRun(prompt))}><PhosphorIcon className="bi bi-play-fill" /> Run</button>
              <button className="export-dropdown-item" onClick={act(() => onCopy(prompt.content))}><PhosphorIcon className="bi bi-clipboard" /> Copy</button>
              <button className="export-dropdown-item" onClick={e => { e.stopPropagation(); onToggleFavorite(prompt.id); onCloseMenu() }}>
                <PhosphorIcon className={`bi bi-star${favorite ? '-fill' : ''}`} /> {favorite ? 'Unfavorite' : 'Favorite'}
              </button>
              {prompt.isPublic
                ? <button className="export-dropdown-item" onClick={act(() => onUnshare(prompt.id))}><PhosphorIcon className="bi bi-lock" /> Unshare</button>
                : <button className="export-dropdown-item" onClick={act(() => onShare(prompt.id))}><PhosphorIcon className="bi bi-share" /> Share</button>
              }
              <button className="export-dropdown-item" onClick={act(() => onAddToCollection(prompt.id))}><PhosphorIcon className="bi bi-collection" /> Add to Collection</button>
              <div className="gpd-menu-divider" />
              <button className="export-dropdown-item gpd-menu-danger" onClick={act(() => onDelete(prompt.id))}><PhosphorIcon className="bi bi-trash" /> Delete</button>
            </div>
          )}
        </div>
      </div>
    </div>
  )
}

interface PromptListProps extends PromptCardActions {
  isMobile: boolean
  title: string
  filteredPrompts: Prompt[]
  displayedPrompts: Prompt[]
  showAll: boolean
  onToggleShowAll: () => void
  searchQuery: string
  onSearch: (q: string) => void
  error: string | null
  onDismissError: () => void
  favorites: number[]
  bulkMode: boolean
  onToggleBulkMode: () => void
  selectedIds: number[]
  onToggleSelected: (id: number) => void
  onSelectAll: () => void
  onBulkDelete: () => void
  onImport: () => void
  onExport: (format: 'json' | 'csv') => void
  showExportMenu: boolean
  onToggleExportMenu: () => void
}

/** Middle pane: title + toolbar, search, bulk bar and the prompt cards. */
export default function PromptList(props: PromptListProps) {
  const {
    isMobile, title, filteredPrompts, displayedPrompts, showAll, onToggleShowAll, searchQuery, onSearch,
    error, onDismissError, favorites, bulkMode, onToggleBulkMode, selectedIds, onToggleSelected, onSelectAll,
    onBulkDelete, onImport, onExport, showExportMenu, onToggleExportMenu, ...cardActions
  } = props
  const [openMenuId, setOpenMenuId] = useState<number | null>(null)
  const allSelected = selectedIds.length === filteredPrompts.length && filteredPrompts.length > 0

  return (
    <div className={`gp-dashboard-list-pane gpd-list-pane${isMobile ? ' is-mobile' : ''}`}>
      {/* Header */}
      <div className="gpd-list-head">
        <div className="gpd-list-title-row">
          <h2 className="gpd-list-title">{title}</h2>
          <span className="gpd-list-count">{filteredPrompts.length}</span>
        </div>
        <p className="gpd-list-sub">Create, manage and organise your AI prompts in one place.</p>
        {/* Toolbar */}
        <div className={`gpd-toolbar${isMobile ? ' is-mobile' : ''}`}>
          <button className={`btn btn-secondary btn-sm gpd-tool-btn ${bulkMode ? 'active' : ''}`} onClick={onToggleBulkMode} title="Select">
            <PhosphorIcon className="bi bi-check-square" />
          </button>
          <button className="btn btn-secondary btn-sm gpd-tool-btn" onClick={onImport} title="Import">
            <PhosphorIcon className="bi bi-upload" />
          </button>
          <div className="gpd-export-anchor">
            <button className="btn btn-secondary btn-sm gpd-tool-btn" onClick={onToggleExportMenu} title="Export">
              <PhosphorIcon className="bi bi-download" />
            </button>
            {showExportMenu && (
              <div className="export-dropdown-menu gpd-export-menu">
                <button className="export-dropdown-item" onClick={() => onExport('json')}><PhosphorIcon className="bi bi-filetype-json" /> JSON</button>
                <button className="export-dropdown-item" onClick={() => onExport('csv')}><PhosphorIcon className="bi bi-filetype-csv" /> CSV</button>
              </div>
            )}
          </div>
          <Link to="/library" className="btn btn-secondary btn-sm gpd-tool-btn" title="Library">
            <PhosphorIcon className="bi bi-grid" />
          </Link>
        </div>
      </div>

      {/* Search bar */}
      <div className="gpd-search-wrap">
        <div className="gpd-search">
          <PhosphorIcon className="bi bi-search gpd-search-icon" />
          <input type="text" placeholder="Search prompts…" value={searchQuery} onChange={e => onSearch(e.target.value)} className="gpd-search-input" />
          {searchQuery && (
            <button onClick={() => onSearch('')} className="gpd-search-clear">
              <PhosphorIcon className="bi bi-x-circle-fill gpd-search-clear-icon" />
            </button>
          )}
        </div>
      </div>

      {error && (
        <div className="gpd-error">
          {error}
          <button onClick={onDismissError} className="gpd-error-close"><PhosphorIcon className="bi bi-x" /></button>
        </div>
      )}

      {/* Bulk bar */}
      {bulkMode && (
        <div className="gpd-bulk-bar">
          <div className="gpd-bulk-row">
            <label className="gpd-bulk-label">
              <input type="checkbox" checked={allSelected} onChange={onSelectAll} />
              All ({selectedIds.length}/{filteredPrompts.length})
            </label>
            <button className="btn btn-danger btn-sm gpd-bulk-delete" onClick={onBulkDelete} disabled={!selectedIds.length}>
              <PhosphorIcon className="bi bi-trash" />
            </button>
          </div>
        </div>
      )}

      {/* Prompt list */}
      <div className="gpd-list-scroll">
        {filteredPrompts.length === 0 ? (
          <div className="gpd-list-empty">
            <PhosphorIcon className="bi bi-file-earmark-text gpd-list-empty-icon" />
            <p>{searchQuery ? 'No prompts match your search.' : 'No prompts yet. Create your first!'}</p>
          </div>
        ) : (
          <>
            {displayedPrompts.map(p => (
              <PromptCard
                key={p.id}
                prompt={p}
                bulkMode={bulkMode}
                selected={selectedIds.includes(p.id)}
                favorite={favorites.includes(p.id)}
                menuOpen={openMenuId === p.id}
                onToggleMenu={() => setOpenMenuId(current => (current === p.id ? null : p.id))}
                onCloseMenu={() => setOpenMenuId(current => (current === p.id ? null : current))}
                onToggleSelected={() => onToggleSelected(p.id)}
                {...cardActions}
              />
            ))}
            {filteredPrompts.length > LIST_PREVIEW_COUNT && (
              <button onClick={onToggleShowAll} className="gpd-show-all">
                {showAll ? 'Show less' : `View All Prompts (${filteredPrompts.length})`}
                <PhosphorIcon className={`bi bi-arrow-${showAll ? 'up' : 'right'}`} />
              </button>
            )}
          </>
        )}
      </div>
    </div>
  )
}
