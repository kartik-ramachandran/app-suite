import { useState } from 'react'
import { appendHistory } from './promptTools'
import type { GenerationHistoryItem } from './types'

/** Versions of the prompt this session: undo / redo, the history panel and version compare. */
export function usePromptHistory(setContent: (content: string) => void) {
  const [items, setItems] = useState<GenerationHistoryItem[]>([])
  const [index, setIndex] = useState(-1)
  const [showPanel, setShowPanel] = useState(false)
  const [compareIndex, setCompareIndex] = useState<number | null>(null)

  const goTo = (next: number) => {
    setIndex(next)
    setContent(items[next].content)
  }

  const canUndo = index > 0
  const canRedo = index < items.length - 1

  const add = (item: Omit<GenerationHistoryItem, 'id' | 'timestamp'>) => {
    const next = appendHistory(items, index, { ...item, id: Date.now().toString(), timestamp: new Date() })
    setItems(next)
    setIndex(next.length - 1)
  }

  /** Forget the latest version (its refinement was reverted). */
  const dropLast = () => {
    if (items.length === 0) return
    setItems(prev => prev.slice(0, -1))
    setIndex(prev => Math.max(prev - 1, -1))
  }

  const jumpTo = (target: number) => {
    goTo(target)
    if (compareIndex === null) setShowPanel(false)
  }

  return {
    items, index, canUndo, canRedo,
    undo: () => { if (canUndo) goTo(index - 1) },
    redo: () => { if (canRedo) goTo(index + 1) },
    add, dropLast, jumpTo,
    showPanel, setShowPanel,
    compareIndex,
    /** The version shown beside the current prompt, if comparing. */
    compared: compareIndex === null ? null : items[compareIndex] ?? null,
    toggleCompare: (target: number) => setCompareIndex(current => current === target ? null : target),
    stopComparing: () => setCompareIndex(null),
  }
}

export type PromptHistory = ReturnType<typeof usePromptHistory>
