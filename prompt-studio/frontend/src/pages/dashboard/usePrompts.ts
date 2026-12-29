import { useCallback, useEffect, useMemo, useState } from 'react'
import api, { getTopPromptPerformers } from '../../services/api'
import { LIST_PREVIEW_COUNT, NO_FOLDER, getFolderName } from './constants'
import type { Prompt, PromptCollection, QuickFilter, TopPromptPerformer } from './types'

const FAVORITES_KEY = 'prompt-favorites'

function readFavorites(): number[] {
  try {
    const parsed: unknown = JSON.parse(localStorage.getItem(FAVORITES_KEY) || '[]')
    return Array.isArray(parsed) ? parsed.filter((v): v is number => typeof v === 'number') : []
  } catch {
    return []
  }
}

/** The user's prompts, recycler, favourites, collections and analytics, loaded on mount. */
export function usePrompts() {
  const [prompts, setPrompts] = useState<Prompt[]>([])
  const [deletedPrompts, setDeletedPrompts] = useState<Prompt[]>([])
  const [loading, setLoading] = useState(true)
  const [error, setError] = useState<string | null>(null)
  const [favorites, setFavorites] = useState<number[]>(readFavorites)
  const [collections, setCollections] = useState<PromptCollection[]>([])
  const [topPerformers, setTopPerformers] = useState<TopPromptPerformer[]>([])

  const fetchPrompts = useCallback(async () => {
    try {
      setLoading(true)
      const r = await api.get<Prompt[]>('/prompts')
      setPrompts(Array.isArray(r.data) ? r.data : [])
      setError(null)
    } catch {
      setPrompts([])
      setError('Failed to load prompts')
    } finally {
      setLoading(false)
    }
  }, [])

  const fetchDeletedPrompts = useCallback(async () => {
    try {
      const r = await api.get<Prompt[]>('/prompts/deleted')
      setDeletedPrompts(Array.isArray(r.data) ? r.data : [])
    } catch { /* non-fatal */ }
  }, [])

  const fetchCollections = useCallback(async () => {
    try {
      const r = await api.get<PromptCollection[]>('/collections')
      setCollections(r.data)
    } catch { /* silent */ }
  }, [])

  const loadTopPerformers = useCallback(async () => {
    try {
      const r = await getTopPromptPerformers()
      setTopPerformers(Array.isArray(r.data) ? r.data : [])
    } catch {
      setTopPerformers([])
    }
  }, [])

  useEffect(() => {
    // Initial load; each fetch sets state only after its request resolves.
    void fetchPrompts()
    void fetchDeletedPrompts()
    void loadTopPerformers()
    void fetchCollections()
  }, [fetchPrompts, fetchDeletedPrompts, loadTopPerformers, fetchCollections])

  const toggleFavorite = useCallback((id: number) => {
    setFavorites(prev => {
      const next = prev.includes(id) ? prev.filter(f => f !== id) : [...prev, id]
      localStorage.setItem(FAVORITES_KEY, JSON.stringify(next))
      return next
    })
  }, [])

  return {
    prompts, deletedPrompts, loading, error, setError, favorites, toggleFavorite,
    collections, topPerformers, fetchPrompts, fetchDeletedPrompts,
  }
}

/** Folder / quick-filter / search state over a prompt list, and the derived lists. */
export function usePromptFilters(prompts: Prompt[], favorites: number[]) {
  const [selectedFolder, setSelectedFolderState] = useState<string | null>(null)
  const [searchQuery, setSearchQueryState] = useState('')
  const [quickFilter, setQuickFilterState] = useState<QuickFilter>('all')
  const [showAllList, setShowAllList] = useState(false)

  // Changing any filter collapses the list back to its preview length.
  const setSelectedFolder = useCallback((v: string | null) => {
    if (v !== selectedFolder) setShowAllList(false)
    setSelectedFolderState(v)
  }, [selectedFolder])
  const setSearchQuery = useCallback((v: string) => {
    if (v !== searchQuery) setShowAllList(false)
    setSearchQueryState(v)
  }, [searchQuery])
  const setQuickFilter = useCallback((v: QuickFilter) => {
    if (v !== quickFilter) setShowAllList(false)
    setQuickFilterState(v)
  }, [quickFilter])

  const folders = useMemo(() => {
    const map = new Map<string, number>()
    prompts.forEach(p => {
      const f = getFolderName(p.name)
      map.set(f, (map.get(f) ?? 0) + 1)
    })
    return Array.from(map.entries()).sort((a, b) => {
      if (a[0] === NO_FOLDER) return 1
      if (b[0] === NO_FOLDER) return -1
      return a[0].localeCompare(b[0])
    })
  }, [prompts])

  const sevenDaysAgo = useMemo(() => { const d = new Date(); d.setDate(d.getDate() - 7); return d }, [])
  const recentCount = useMemo(() => prompts.filter(p => new Date(p.updatedAt || p.createdAt) >= sevenDaysAgo).length, [prompts, sevenDaysAgo])
  const hasFolders = folders.some(([name]) => name !== NO_FOLDER)

  const filteredPrompts = useMemo(() => prompts.filter(p => {
    if (quickFilter === 'favorites' && !favorites.includes(p.id)) return false
    if (quickFilter === 'shared' && !p.isPublic) return false
    if (quickFilter === 'recent' && new Date(p.updatedAt || p.createdAt) < sevenDaysAgo) return false
    if (quickFilter === 'all' && selectedFolder !== null && getFolderName(p.name) !== selectedFolder) return false
    if (searchQuery.trim()) {
      const q = searchQuery.toLowerCase()
      if (!p.name.toLowerCase().includes(q) && !p.content.toLowerCase().includes(q)) return false
    }
    return true
  }), [prompts, quickFilter, favorites, selectedFolder, searchQuery, sevenDaysAgo])

  const displayedPrompts = showAllList ? filteredPrompts : filteredPrompts.slice(0, LIST_PREVIEW_COUNT)

  return {
    selectedFolder, setSelectedFolder, searchQuery, setSearchQuery, quickFilter, setQuickFilter,
    showAllList, setShowAllList, folders, hasFolders, recentCount, filteredPrompts, displayedPrompts,
  }
}
