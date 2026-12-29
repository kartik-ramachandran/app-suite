import type { ImportedPrompt, SuggestionMode } from './types'

const CATEGORY_STYLES: Record<string, { bg: string; icon: string }> = {
  'Marketing': { bg: 'var(--ig-purple)', icon: 'megaphone-fill' },
  'Development': { bg: '#3b82f6', icon: 'code-slash' },
  'Research': { bg: '#f59e0b', icon: 'search' },
  'Writing': { bg: '#10b981', icon: 'pen-fill' },
  'Analysis': { bg: '#f97316', icon: 'graph-up' },
  'Product': { bg: 'var(--ig-pink)', icon: 'box' },
  'Support': { bg: 'var(--ig-purple)', icon: 'headset' },
  'Design': { bg: '#ec4899', icon: 'palette-fill' },
  'Imported': { bg: '#64748b', icon: 'file-earmark-text' },
}

/** Badge colour and icon for a prompt category. */
export const getCategoryStyle = (cat: string) =>
  CATEGORY_STYLES[cat] || { bg: 'var(--ig-purple)', icon: 'stars' }

export const STYLES = ['Professional', 'Creative', 'Technical', 'Casual', 'Academic']

export function styleHint(style: string): string {
  switch (style) {
    case 'Professional': return 'Best for business & formal content'
    case 'Creative': return 'Best for imaginative, expressive content'
    case 'Technical': return 'Best for precise, detailed instructions'
    case 'Academic': return 'Best for research & academic writing'
    default: return 'Best for friendly, conversational content'
  }
}

export const SUGGESTION_MODE_COPY: Record<SuggestionMode, { title: string; optionLabel: string; description: string; placeholder: string }> = {
  Intent: {
    title: 'Intent based',
    optionLabel: 'Intent - describe what you want to create',
    description: 'Use a natural-language request. The AI reads what you want to create and suggests the most relevant goals.',
    placeholder: "e.g., 'Create a customer support chatbot that handles complaints professionally'"
  },
  Goals: {
    title: 'Goal based',
    optionLabel: 'Goals - describe the outcomes you want',
    description: 'Describe the outcomes you want. The AI focuses on the objectives the prompt should achieve and suggests goal-driven options.',
    placeholder: "e.g., 'Improve response quality, reduce escalation, and keep replies on-brand'"
  }
}

/** Categories edited in Media Studio rather than the dashboard wizard. */
export const MEDIA_STUDIO_CATEGORIES = ['Image Generation', 'Video Script', 'Voice Prompt']

/** Prompts named "Folder/Name" live in a folder; the rest are in this pseudo-folder. */
export const NO_FOLDER = '(No folder)'
export const getFolderName = (name: string) => name.includes('/') ? name.split('/')[0] : NO_FOLDER

/** The list shows this many prompts until "View All" is pressed. */
export const LIST_PREVIEW_COUNT = 6

/** Rough token estimate shown under the generated prompt. */
export const estimateTokens = (text: string) => Math.ceil(text.trim().split(/\s+/).filter(Boolean).length * 1.3)

/**
 * Parse an import file (JSON array/object or a simple header-row CSV) into prompts.
 * Returns null for an unsupported extension. Throws on malformed JSON.
 */
export function parseImportFile(fileName: string, text: string): ImportedPrompt[] | null {
  let rows: Record<string, unknown>[] = []
  if (fileName.endsWith('.json')) {
    const json: unknown = JSON.parse(text)
    rows = (Array.isArray(json) ? json : [json]).filter((r): r is Record<string, unknown> => !!r && typeof r === 'object')
  } else if (fileName.endsWith('.csv')) {
    const lines = text.split('\n').filter(l => l.trim())
    const headers = lines[0]?.split(',').map(h => h.trim().toLowerCase()) ?? []
    for (let i = 1; i < lines.length; i++) {
      const vals = lines[i].split(',')
      const obj: Record<string, string> = {}
      headers.forEach((h, idx) => { obj[h] = vals[idx]?.trim() || '' })
      rows.push(obj)
    }
  } else {
    return null
  }
  const str = (v: unknown) => (typeof v === 'string' ? v : '')
  return rows.map(item => ({
    name: str(item.name) || str(item.title) || 'Imported Prompt',
    content: str(item.content) || str(item.prompt) || str(item.text) || '',
    category: str(item.category) || 'Imported',
  })).filter(p => p.content.trim())
}

/** Download prompts as JSON or CSV. */
export function exportPrompts(prompts: { name: string; content: string; category?: string; createdAt: string }[], format: 'json' | 'csv') {
  let blob: Blob
  let filename: string
  const date = new Date().toISOString().slice(0, 10)
  if (format === 'json') {
    blob = new Blob([JSON.stringify(prompts.map(p => ({ name: p.name, content: p.content, category: p.category, createdAt: p.createdAt })), null, 2)], { type: 'application/json' })
    filename = `genprompt-export-${date}.json`
  } else {
    const esc = (s: string) => `"${s.replace(/"/g, '""')}"`
    blob = new Blob(['Name,Content,Category,Created At\n' + prompts.map(p => [esc(p.name), esc(p.content), esc(p.category || ''), p.createdAt].join(',')).join('\n')], { type: 'text/csv' })
    filename = `genprompt-export-${date}.csv`
  }
  const url = URL.createObjectURL(blob)
  const a = document.createElement('a')
  a.href = url; a.download = filename; a.click(); URL.revokeObjectURL(url)
}
