// Pure helpers of the prompt builder, plus its two file downloads.
import { generateSkillMarkdown, PREBUILT_SKILLS, type Skill } from '../../data/skills'
import type { GenerationHistoryItem } from './types'

/** The server's message for a content violation; otherwise the given fallback. */
export function getApiErrorMessage(err: unknown, fallback: string): string {
  if (err && typeof err === 'object' && 'response' in err) {
    const response = (err as { response?: { data?: { error?: string; message?: string } } }).response
    if (response?.data?.error === 'content_violation') {
      return response.data.message || "Sorry, we can't help with that type of content."
    }
  }
  return fallback
}

/** Characters, words and a rough token count of a prompt. */
export function textStats(content: string) {
  const words = content.trim() ? content.trim().split(/\s+/).length : 0
  return { chars: content.length, words, tokens: Math.ceil(words * 1.3) }
}

/** True when the prompt has {{placeholders}} to fill in. */
export function hasVariables(content: string): boolean {
  return /\{\{[^}]+\}\}/.test(content)
}

/** The extra context sent with a generation: what the user typed, plus the active skill's framework. */
export function composeContext(additionalContext: string, skill: Skill | null): string | null {
  const typed = additionalContext.trim()
  if (!skill) return typed || null
  return `${typed ? typed + '\n\n' : ''}Apply the following skill framework:\n${skill.instruction}`
}

/** Add a version after the current one, dropping any that were undone past. */
export function appendHistory(history: GenerationHistoryItem[], index: number, item: GenerationHistoryItem) {
  return index >= 0 ? [...history.slice(0, index + 1), item] : [...history, item]
}

/** The skill a prompt is exported as: a prebuilt one matching its name or tags, else one made from the form. */
export function skillForPrompt(prompt: { name: string; intent: string; category: string }): Skill {
  const { name, intent, category } = prompt
  const lower = name.toLowerCase()
  return PREBUILT_SKILLS.find(s => s.name.toLowerCase() === lower || s.tags.some(tag => lower.includes(tag))) ?? {
    id: lower.replace(/\s+/g, '-'),
    name: name || 'My Skill',
    description: intent.slice(0, 120),
    category: category || 'custom',
    categoryIcon: 'bi-stars',
    icon: 'bi-stars',
    tags: category ? [category] : [],
    instruction: '',
    exampleIntent: intent,
  }
}

function downloadText(text: string, filename: string, type: string) {
  const url = URL.createObjectURL(new Blob([text], { type }))
  const a = document.createElement('a')
  a.href = url
  a.download = filename
  document.body.appendChild(a)
  a.click()
  document.body.removeChild(a)
  URL.revokeObjectURL(url)
}

export function downloadPrompt(name: string, content: string, format: 'txt' | 'md') {
  downloadText(content, `${name || 'prompt'}.${format}`, format === 'md' ? 'text/markdown' : 'text/plain')
}

export function downloadSkill(prompt: { name: string; intent: string; category: string; content: string }) {
  downloadText(
    generateSkillMarkdown(skillForPrompt(prompt), prompt.content),
    `${(prompt.name || 'skill').toLowerCase().replace(/\s+/g, '-')}-skill.md`,
    'text/markdown',
  )
}

/** Copy to the clipboard, falling back to a hidden textarea where the API is unavailable. */
export async function copyText(text: string) {
  try {
    await navigator.clipboard.writeText(text)
  } catch {
    const ta = document.createElement('textarea')
    ta.value = text
    document.body.appendChild(ta)
    ta.select()
    document.execCommand('copy')
    document.body.removeChild(ta)
  }
}
