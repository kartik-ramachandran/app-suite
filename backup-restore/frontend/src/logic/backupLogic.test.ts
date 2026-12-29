import { describe, expect, it } from 'vitest'
import { ageLabel, daysSince, fileNameFromDisposition, formatBytes, isBackupStale, listNames, passphraseStrength } from './backupLogic'

describe('passphraseStrength', () => {
  it('refuses anything under the minimum length', () => {
    expect(passphraseStrength('', 12).score).toBe(0)
    const short = passphraseStrength('abc', 12)
    expect(short.score).toBe(0)
    expect(short.hint).toContain('9 more characters')
  })

  it('rates long multi-word passphrases strong and repetition weak', () => {
    expect(passphraseStrength('correct horse battery staple', 12).score).toBe(4)
    expect(passphraseStrength('aaaaaaaaaaaaaaaa', 12).score).toBe(1)
    expect(passphraseStrength('abcdefghijkl', 12).score).toBeLessThan(3)
  })
})

describe('backup age', () => {
  const now = new Date('2026-12-27T12:00:00Z')

  it('counts whole days and treats no backup as stale', () => {
    expect(daysSince('2026-12-25T11:00:00Z', now)).toBe(2)
    expect(daysSince(null, now)).toBeNull()
    expect(isBackupStale(null, now)).toBe(true)
    expect(isBackupStale('2026-12-26T00:00:00Z', now)).toBe(false)
    expect(isBackupStale('2026-12-01T00:00:00Z', now)).toBe(true)
    expect(ageLabel(null, now)).toBe('Never')
    expect(ageLabel('2026-12-27T01:00:00Z', now)).toBe('Today')
    expect(ageLabel('2026-12-26T01:00:00Z', now)).toBe('Yesterday')
  })
})

describe('formatting', () => {
  it('reads file names from Content-Disposition', () => {
    expect(fileNameFromDisposition('attachment; filename=atrium-backup-1.atbackup', 'x')).toBe('atrium-backup-1.atbackup')
    expect(fileNameFromDisposition("attachment; filename=\"a.atbackup\"; filename*=UTF-8''b%20c.atbackup", 'x')).toBe('b c.atbackup')
    expect(fileNameFromDisposition(null, 'fallback')).toBe('fallback')
  })

  it('formats sizes and lists of names', () => {
    expect(formatBytes(0)).toBe('0 B')
    expect(formatBytes(1536)).toBe('1.5 KB')
    expect(formatBytes(50 * 1024 * 1024)).toBe('50 MB')
    expect(listNames(['A'])).toBe('A')
    expect(listNames(['A', 'B', 'C'])).toBe('A, B and C')
  })
})
