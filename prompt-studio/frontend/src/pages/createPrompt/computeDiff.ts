export interface DiffPart { type: 'same' | 'added' | 'removed'; text: string }

/**
 * Word-level diff between two texts, via a longest-common-subsequence over
 * word and whitespace tokens. The non-removed parts re-assemble `newText`
 * exactly; whitespace on its own is never highlighted as a change.
 */
export function computeDiff(oldText: string, newText: string): DiffPart[] {
  const a = oldText.split(/(\s+)/).filter(t => t !== '')
  const b = newText.split(/(\s+)/).filter(t => t !== '')
  const m = a.length, n = b.length

  // lcs[i][j] = LCS length of a[i:] and b[j:]
  const lcs: number[][] = Array.from({ length: m + 1 }, () => new Array<number>(n + 1).fill(0))
  for (let i = m - 1; i >= 0; i--)
    for (let j = n - 1; j >= 0; j--)
      lcs[i][j] = a[i] === b[j] ? lcs[i + 1][j + 1] + 1 : Math.max(lcs[i + 1][j], lcs[i][j + 1])

  const diff: DiffPart[] = []
  const push = (type: DiffPart['type'], text: string) => {
    const isSpace = !text.trim()
    const last = diff[diff.length - 1]
    if (isSpace && type === 'removed') {
      // keep spacing inside a removed run readable; otherwise the new text's spacing stands
      if (last?.type === 'removed') last.text += text
      return
    }
    const t = isSpace ? 'same' : type
    if (last && last.type === t) last.text += text
    else diff.push({ type: t, text })
  }

  let i = 0, j = 0
  while (i < m && j < n) {
    if (a[i] === b[j]) { push('same', a[i]); i++; j++ }
    else if (lcs[i + 1][j] >= lcs[i][j + 1]) { push('removed', a[i]); i++ }
    else { push('added', b[j]); j++ }
  }
  while (i < m) push('removed', a[i++])
  while (j < n) push('added', b[j++])
  return diff
}
