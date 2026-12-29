import { describe, expect, it } from 'vitest'
import { applyPullEvent, formatGb, initialPull, parseSseData } from './pullProgress'

describe('parseSseData', () => {
  it('reads data lines and ignores the rest', () => {
    expect(parseSseData('data: {"status":"pulling manifest"}')).toEqual({ status: 'pulling manifest' })
    expect(parseSseData('event: done')).toBeNull()
    expect(parseSseData('data: {}')).toBeNull()
    expect(parseSseData('data: not json')).toBeNull()
  })
})

describe('applyPullEvent', () => {
  it('sums progress across layers and finishes on success', () => {
    let s = applyPullEvent(initialPull, { status: 'pulling manifest' })
    expect(s.status).toBe('Pulling manifest')
    expect(s.percent).toBeNull()
    s = applyPullEvent(s, { status: 'pulling abc', digest: 'a', total: 100, completed: 50 })
    s = applyPullEvent(s, { status: 'pulling def', digest: 'b', total: 100, completed: 0 })
    expect(s.percent).toBe(25)
    expect(s.status).toBe('Downloading')
    s = applyPullEvent(s, { status: 'success' })
    expect(s).toMatchObject({ percent: 100, done: true, status: 'Installed' })
  })

  it('records an error', () => {
    expect(applyPullEvent(initialPull, { error: 'pull model manifest: file does not exist' }).error).toContain('does not exist')
  })
})

it('formats sizes in GB', () => {
  expect(formatGb(2_019_393_189)).toBe('2.0 GB')
})

it('treats a bare name and :latest as the same model', async () => {
  const { sameModel } = await import('./models')
  expect(sameModel('llama3.2', 'llama3.2:latest')).toBe(true)
  expect(sameModel('qwen2.5:7b', 'qwen2.5:14b')).toBe(false)
})
