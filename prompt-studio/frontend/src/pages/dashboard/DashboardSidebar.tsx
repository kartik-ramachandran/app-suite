import PhosphorIcon from '../../components/PhosphorIcon'
import { NO_FOLDER } from './constants'
import type { QuickFilter } from './types'

interface SidebarItemProps {
  active: boolean
  collapsed: boolean
  icon: string
  label: string
  count: number
  onClick: () => void
}

function SidebarItem({ active, collapsed, icon, label, count, onClick }: SidebarItemProps) {
  return (
    <button
      onClick={onClick}
      className={`gpd-rail-item${active ? ' is-active' : ''}${collapsed ? ' is-collapsed' : ''}`}
      title={label}
    >
      <PhosphorIcon className={`bi bi-${icon} gpd-rail-item-icon`} />
      {!collapsed && (
        <>
          <span className="gpd-ellipsis gpd-grow">{label}</span>
          <span className="gpd-rail-count">{count}</span>
        </>
      )}
    </button>
  )
}

interface DashboardSidebarProps {
  isMobile: boolean
  collapsed: boolean
  onToggleCollapsed: () => void
  quickFilter: QuickFilter
  selectedFolder: string | null
  /** Pick a quick filter (always clears the folder). */
  onFilter: (filter: QuickFilter) => void
  onFolder: (folder: string | null) => void
  counts: { all: number; favorites: number; shared: number; recent: number; deleted: number }
  folders: [string, number][]
  hasFolders: boolean
  showRecycler: boolean
  onOpenRecycler: () => void
  onFolderHint: () => void
}

/** Left rail: quick filters, recycler and folders. */
export default function DashboardSidebar({
  isMobile, collapsed, onToggleCollapsed, quickFilter, selectedFolder, onFilter, onFolder,
  counts, folders, hasFolders, showRecycler, onOpenRecycler, onFolderHint,
}: DashboardSidebarProps) {
  const allActive = quickFilter === 'all' && selectedFolder === null
  return (
    <div
      className={`gp-dashboard-rail gpd-rail${isMobile ? ' is-mobile' : ''}`}
      style={{ width: isMobile ? '100%' : collapsed ? 56 : 228 }}
    >
      <div className={`gpd-rail-head${collapsed ? ' is-collapsed' : ''}`}>
        {!collapsed && <div className="gpd-eyebrow">Quick Filters</div>}
        <button
          type="button"
          onClick={onToggleCollapsed}
          title={collapsed ? 'Expand quick filters' : 'Collapse quick filters'}
          className="gpd-rail-toggle"
        >
          <PhosphorIcon className={`bi ${isMobile ? (collapsed ? 'bi-chevron-down' : 'bi-chevron-up') : `bi-layout-sidebar${collapsed ? '-inset' : '-reverse'}`}`} />
        </button>
      </div>
      {(!isMobile || !collapsed) && (
        <>
          <SidebarItem collapsed={collapsed} active={allActive} icon="collection-fill" label="My Prompts" count={counts.all} onClick={() => onFilter('all')} />
          <SidebarItem collapsed={collapsed} active={quickFilter === 'favorites'} icon="star" label="Favorites" count={counts.favorites} onClick={() => onFilter('favorites')} />
          <SidebarItem collapsed={collapsed} active={quickFilter === 'shared'} icon="people" label="Shared with me" count={counts.shared} onClick={() => onFilter('shared')} />
          <SidebarItem collapsed={collapsed} active={quickFilter === 'recent'} icon="clock-history" label="Recent" count={counts.recent} onClick={() => onFilter('recent')} />
          <div className="gpd-rail-divider" />
          <SidebarItem collapsed={collapsed} active={showRecycler} icon="recycle" label="Recycler" count={counts.deleted} onClick={onOpenRecycler} />

          {/* Folders */}
          <div className="gpd-rail-folders">
            <div className="gpd-rail-folders-head">
              {!collapsed && <span className="gpd-eyebrow">Folders</span>}
              <button
                onClick={onFolderHint}
                className={`gpd-rail-add${collapsed ? ' is-collapsed' : ''}`}
                title="Create folder by naming prompts 'Folder/Name'"
              ><PhosphorIcon className="bi bi-plus" /></button>
            </div>
            {/* All Prompts row */}
            <button
              onClick={() => onFilter('all')}
              className={`gpd-folder-all${allActive ? ' is-active' : ''}${collapsed ? ' is-collapsed' : ''}`}
              title="All Prompts"
            >
              <PhosphorIcon className="bi bi-folder2-open gpd-folder-all-icon" />
              {!collapsed && (
                <>
                  <span className="gpd-grow">All Prompts</span>
                  <span className="gpd-folder-count">{counts.all}</span>
                </>
              )}
            </button>
            {!collapsed && hasFolders && folders.filter(([f]) => f !== NO_FOLDER).map(([folder, count]) => {
              const isA = quickFilter === 'all' && selectedFolder === folder
              return (
                <button
                  key={folder}
                  onClick={() => onFolder(folder)}
                  className={`gpd-folder${isA ? ' is-active' : ''}`}
                  // App.css styles the active folder through [style*="var(--pg-accent)"]
                  style={{ background: isA ? 'var(--pg-accent)' : undefined }}
                >
                  <PhosphorIcon className="bi bi-folder2 gpd-folder-icon" />
                  <span className="gpd-ellipsis gpd-grow">{folder}</span>
                  <span className="gpd-folder-count">{count}</span>
                </button>
              )
            })}
          </div>
        </>
      )}
    </div>
  )
}
