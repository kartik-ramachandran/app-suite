// Pure text and view-model helpers of the agent chat.
import type { PersonaLens } from '../../data/personaLenses'
import { bubble } from '../../gamefield'
import type { FieldModel } from '../../gamefield'
import { MODULE_FORM_CONFIG } from './modules'
import type { Message } from './types'

/** "5m ago", "3h ago", "2d ago". */
export function formatRelativeTime(date: string, now = Date.now()): string {
  const minutes = Math.floor((now - new Date(date).getTime()) / 60000)
  if (minutes < 60) return `${minutes}m ago`
  const hours = Math.floor(minutes / 60)
  if (hours < 24) return `${hours}h ago`
  return `${Math.floor(hours / 24)}d ago`
}

/** The user's bubble: what they typed, then a line listing the attachments. */
export function userMessageText(text: string, attachments: { files: { name: string }[]; cloudUrl: string; recording: string | null }): string {
  const attached = [
    ...attachments.files.map(f => `📎 ${f.name}`),
    attachments.cloudUrl ? `🔗 ${attachments.cloudUrl}` : '',
    attachments.recording ? `🎙 ${attachments.recording}` : '',
  ].filter(Boolean).join('  ')
  return [text, attached].filter(Boolean).join('\n\n')
}

/** What a filled-in module form sends, including the persona lens and goals chosen along the way. */
export function moduleFormMessage(title: string, value: string, guide?: { lens: PersonaLens | null; goals: string[] }): string {
  let message = MODULE_FORM_CONFIG[title].buildMessage(value)
  if (guide?.lens) message += `\n\nPersona lens: ${guide.lens.title} — ${guide.lens.systemPrompt}`
  if (guide && guide.goals.length > 0) message += `\n\nFocus on these goals:\n${guide.goals.map((g, i) => `${i + 1}. ${g}`).join('\n')}`
  return message
}

/** Gamefield: the assistant at its desk with the last few turns on the floor. */
export function chatField(messages: Message[], sending: boolean, fileCount: number, title: string | undefined): FieldModel {
  const turns = messages.slice(-6)
  const lastReply = [...messages].reverse().find(m => m.role === 'assistant')

  return {
    title: 'Agent Chat',
    subtitle: title ?? 'A new conversation',
    running: sending,
    agents: [
      ...turns.map((m, i) => ({
        id: `turn-${i}`,
        name: m.role === 'user' ? 'You' : 'Reply',
        role: m.role === 'user' ? 'asked' : 'answered',
        status: 'done' as const,
        detail: bubble(m.content),
        output: m.content,
      })),
      {
        id: 'assistant',
        name: 'Assistant',
        role: `${messages.length} messages${fileCount ? ` · ${fileCount} files` : ''}`,
        status: sending ? 'working' : lastReply ? 'done' : 'idle',
        detail: sending ? 'Working on a reply…' : bubble(lastReply?.content),
        output: lastReply?.content,
        boss: true,
      },
    ],
    messages: turns.map((m, i) =>
      m.role === 'user'
        ? { id: `up-${i}`, from: `turn-${i}`, to: 'assistant' }
        : { id: `down-${i}`, from: 'assistant', to: `turn-${i}` }),
    events: [],
  }
}

/** The host of a link for display, or the text itself while it is still being typed. */
export function linkLabel(url: string): string {
  try { return new URL(url).hostname || url } catch { return url }
}
