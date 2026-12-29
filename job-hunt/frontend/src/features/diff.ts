export interface DiffPart { kind: 'same' | 'added' | 'removed'; text: string }

/** Words and the whitespace after them, so joining the parts restores the text. */
function tokens(text: string): string[] {
  return text.match(/\S+\s*|\s+/g) ?? []
}

const norm = (t: string) => t.trim().toLowerCase()

/**
 * Word-level diff (longest common subsequence) of the original and tailored
 * text. Adjacent parts of the same kind are merged. Inputs are capped so a
 * pathological pair can't freeze the page: beyond the cap the rest is shown
 * as one removed and one added block.
 */
export function wordDiff(before: string, after: string, maxTokens = 2500): DiffPart[] {
  const a = tokens(before)
  const b = tokens(after)
  const aa = a.slice(0, maxTokens)
  const bb = b.slice(0, maxTokens)
  const n = aa.length
  const m = bb.length
  // lcs[i][j] = LCS length of aa[i..] and bb[j..], in one flat typed array.
  const lcs = new Uint16Array((n + 1) * (m + 1))
  const at = (i: number, j: number) => i * (m + 1) + j
  for (let i = n - 1; i >= 0; i--) {
    for (let j = m - 1; j >= 0; j--) {
      lcs[at(i, j)] = norm(aa[i]) === norm(bb[j])
        ? lcs[at(i + 1, j + 1)] + 1
        : Math.max(lcs[at(i + 1, j)], lcs[at(i, j + 1)])
    }
  }
  const parts: DiffPart[] = []
  const push = (kind: DiffPart['kind'], text: string) => {
    const last = parts[parts.length - 1]
    if (last && last.kind === kind) last.text += text
    else parts.push({ kind, text })
  }
  let i = 0
  let j = 0
  while (i < n && j < m) {
    if (norm(aa[i]) === norm(bb[j])) { push('same', bb[j]); i++; j++ }
    else if (lcs[at(i + 1, j)] >= lcs[at(i, j + 1)]) { push('removed', aa[i]); i++ }
    else { push('added', bb[j]); j++ }
  }
  while (i < n) push('removed', aa[i++])
  while (j < m) push('added', bb[j++])
  if (a.length > maxTokens) push('removed', a.slice(maxTokens).join(''))
  if (b.length > maxTokens) push('added', b.slice(maxTokens).join(''))
  return parts
}
