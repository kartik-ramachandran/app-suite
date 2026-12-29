import { describe, expect, it } from 'vitest'
import { wordDiff } from './diff'

describe('wordDiff', () => {
  it('marks unchanged, removed and added words', () => {
    const parts = wordDiff('Managed five engineers at Acme', 'Led five engineers at Acme Corp')
    expect(parts.filter(p => p.kind === 'removed').map(p => p.text.trim())).toEqual(['Managed'])
    expect(parts.filter(p => p.kind === 'added').map(p => p.text.trim())).toEqual(['Led', 'Corp'])
  })

  it('rebuilds both texts from the parts', () => {
    const before = 'One two\nthree four five'
    const after = 'One 2\nthree four five six'
    const parts = wordDiff(before, after)
    const squash = (s: string) => s.replace(/\s+/g, ' ').trim()
    expect(squash(parts.filter(p => p.kind !== 'added').map(p => p.text).join(''))).toBe(squash(before))
    expect(parts.filter(p => p.kind !== 'removed').map(p => p.text).join('').trim()).toBe(after)
  })

  it('handles empty input and the size cap', () => {
    expect(wordDiff('', 'new text')).toEqual([{ kind: 'added', text: 'new text' }])
    const long = Array.from({ length: 30 }, (_, i) => `w${i}`).join(' ')
    const parts = wordDiff(long, long, 10)
    expect(parts[0].kind).toBe('same')
    expect(parts.some(p => p.kind === 'removed')).toBe(true)
  })
})
