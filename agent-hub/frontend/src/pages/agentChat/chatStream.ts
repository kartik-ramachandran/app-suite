// The /agentchat/send event stream, and what each event does to the message list.
import { streamLines } from '../../utils/streamLines'
import type { Message } from './types'

export type ChatEvent =
  /** More text for the reply. */
  | { type: 'chunk'; text: string }
  /** The reply failed: this text replaces it. */
  | { type: 'error'; text: string }
  /** The reply was saved as a prompt. */
  | { type: 'saved'; promptId: string }

/** The events of a reply as they arrive. Unknown events and malformed lines are skipped. */
export async function* readChatEvents(body: ReadableStream<Uint8Array>): AsyncGenerator<ChatEvent> {
  let event = ''
  for await (const line of streamLines(body)) {
    if (line.startsWith('event: ')) {
      event = line.slice(7).trim()
      continue
    }
    if (!line.startsWith('data: ')) continue
    let payload: { text?: string; promptId?: string } | null
    try {
      payload = JSON.parse(line.slice(6))
    } catch {
      continue
    }
    if (payload?.text && (event === 'chunk' || event === 'error')) yield { type: event, text: payload.text }
    else if (payload?.promptId && event === 'saved') yield { type: 'saved', promptId: payload.promptId }
    event = ''
  }
}

/** Replace the last message if it is the assistant's; otherwise the list is unchanged. */
export function updateLastAssistant(messages: Message[], update: (message: Message) => Message): Message[] {
  const last = messages[messages.length - 1]
  return last?.role === 'assistant' ? [...messages.slice(0, -1), update(last)] : messages
}

export function applyChatEvent(messages: Message[], event: ChatEvent): Message[] {
  return updateLastAssistant(messages, last => {
    switch (event.type) {
      case 'chunk': return { ...last, content: last.content + event.text }
      case 'error': return { ...last, content: event.text }
      case 'saved': return { ...last, savedPromptId: event.promptId }
    }
  })
}
