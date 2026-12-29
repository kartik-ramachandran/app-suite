// The node palette: every node type the builder offers, grouped as in the sidebar.
// Colours are CSS colour values (some are theme variables), so combine them with
// `tint()` rather than appending hex alpha.

export type NodeDef = { type: string; label: string; icon: string; color: string }

export const NODE_CATEGORIES: { category: string; nodes: NodeDef[] }[] = [
  {
    category: 'Core',
    nodes: [
      { type: 'input',        label: 'Start',         icon: 'bi-play-circle-fill',     color: '#22c55e' },
      { type: 'agent',        label: 'Agent',         icon: 'bi-cpu',                  color: 'var(--ig-purple)' },
      { type: 'classify',     label: 'Classify',      icon: 'bi-tags',                 color: '#f97316' },
      { type: 'note',         label: 'Note',          icon: 'bi-sticky',               color: '#eab308' },
      { type: 'output',       label: 'Output',        icon: 'bi-stop-circle-fill',     color: '#ef4444' },
    ],
  },
  {
    category: 'Tools',
    nodes: [
      { type: 'prompt',       label: 'Prompt',        icon: 'bi-chat-dots',            color: '#3b82f6' },
      { type: 'web_search',   label: 'Web Search',    icon: 'bi-search',               color: 'var(--ig-pink)' },
      { type: 'http_request', label: 'HTTP Request',  icon: 'bi-send',                 color: 'var(--ig-orange)' },
      { type: 'file_search',  label: 'File Search',   icon: 'bi-folder-symlink',       color: 'var(--ig-purple)' },
      { type: 'code',         label: 'Code',          icon: 'bi-code-slash',           color: '#64748b' },
      { type: 'mcp',          label: 'MCP',           icon: 'bi-plug',                 color: '#ec4899' },
    ],
  },
  {
    category: 'Logic',
    nodes: [
      { type: 'condition',    label: 'If / Else',     icon: 'bi-signpost-split',       color: '#f59e0b' },
      { type: 'switch',       label: 'Switch',        icon: 'bi-diagram-3',            color: '#d97706' },
      { type: 'loop',         label: 'While',         icon: 'bi-arrow-repeat',         color: '#b45309' },
      { type: 'user_approval',label: 'User Approval', icon: 'bi-person-check',         color: 'var(--ig-pink)' },
      { type: 'merge',        label: 'Merge',         icon: 'bi-union',                color: 'var(--ig-purple)' },
      { type: 'delay',        label: 'Delay',         icon: 'bi-hourglass-split',      color: '#94a3b8' },
    ],
  },
  {
    category: 'Data',
    nodes: [
      { type: 'transform',    label: 'Transform',     icon: 'bi-arrow-left-right',     color: '#a855f7' },
      { type: 'set_variable', label: 'Set Variable',  icon: 'bi-braces',               color: 'var(--ig-orange)' },
      { type: 'format',       label: 'Format',        icon: 'bi-filetype-json',        color: '#10b981' },
      { type: 'filter',       label: 'Filter',        icon: 'bi-funnel',               color: '#f43f5e' },
      { type: 'aggregate',    label: 'Aggregate',     icon: 'bi-collection',           color: 'var(--ig-purple)' },
    ],
  },
]

export const ALL_NODES: NodeDef[] = NODE_CATEGORIES.flatMap(c => c.nodes)
export const NODE_COLORS: Record<string, string> = Object.fromEntries(ALL_NODES.map(n => [n.type, n.color]))
export const NODE_ICONS: Record<string, string> = Object.fromEntries(ALL_NODES.map(n => [n.type, n.icon]))
export const NODE_LABELS: Record<string, string> = Object.fromEntries(ALL_NODES.map(n => [n.type, n.label]))

/**
 * A translucent version of a colour (hex or `var(--…)`), e.g. tint(c, 13) for the
 * old `c + '22'` hex-alpha suffix (0x22 ≈ 13%) and tint(c, 27) for `'44'`.
 */
export function tint(color: string | undefined, percent: number): string | undefined {
  if (!color) return undefined
  return `color-mix(in srgb, ${color} ${percent}%, transparent)`
}
