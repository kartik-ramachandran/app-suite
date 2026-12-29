import { useCallback, useRef, useState, type RefObject } from 'react'
import api, { apiFetch } from '../../services/api'
import { isAbortError } from '../../utils/errors'
import { applyChatEvent, readChatEvents, updateLastAssistant } from './chatStream'
import { userMessageText } from './chatText'
import { moduleFormMarker } from './modules'
import type { Message } from './types'
import type { Attachments } from './useAttachments'

interface ChatOptions {
  attachments: Attachments
  /** Called when a reply has ended, however it ended. */
  onSent: () => Promise<void>
  /** The message box, whose auto-grown height is reset on send. */
  textareaRef: RefObject<HTMLTextAreaElement | null>
}

/** The open conversation: its messages, the text being typed, and streaming replies. */
export function useChat({ attachments, onSent, textareaRef }: ChatOptions) {
  const [activeId, setActiveId] = useState<string | null>(null)
  const [messages, setMessages] = useState<Message[]>([])
  const [input, setInput] = useState('')
  const [sending, setSending] = useState(false)
  const abortRef = useRef<AbortController | null>(null)

  const open = useCallback(async (sessionId: string) => {
    setActiveId(sessionId)
    try {
      const { data } = await api.get<{ messages: Message[] }>(`/agentchat/sessions/${sessionId}/messages`)
      setMessages(data.messages)
    } catch { /* ignore */ }
  }, [])

  const startNew = () => {
    setActiveId(null)
    setMessages([])
    setInput('')
    attachments.clearSent()
  }

  const send = async (textOverride?: string) => {
    const { files, cloudUrl, recording } = attachments
    const text = (textOverride ?? input).trim()
    if (!text && files.length === 0 && !cloudUrl.trim() && !recording) return
    if (sending) return

    setSending(true)
    const content = userMessageText(text, { files, cloudUrl, recording: recording?.label ?? null })
    setMessages(prev => [...prev, { role: 'user', content }, { role: 'assistant', content: '', streaming: true }])
    setInput('')
    attachments.clearSent()
    if (textareaRef.current) textareaRef.current.style.height = 'auto'

    const form = new FormData()
    if (activeId) form.append('sessionId', activeId)
    form.append('message', text)
    files.forEach(f => form.append('files', f))
    if (cloudUrl.trim()) form.append('cloudUrl', cloudUrl.trim())
    if (recording) form.append('interactionSessionId', recording.id)

    abortRef.current = new AbortController()
    try {
      const res = await apiFetch('/agentchat/send', { method: 'POST', body: form, signal: abortRef.current.signal })

      // The first message of a new chat creates its session.
      const newSessionId = res.headers.get('X-Session-Id')
      if (newSessionId && !activeId) setActiveId(newSessionId)

      if (!res.body) throw new Error('No response body')
      for await (const event of readChatEvents(res.body)) setMessages(prev => applyChatEvent(prev, event))
    } catch (err: unknown) {
      if (!isAbortError(err)) {
        setMessages(prev => updateLastAssistant(prev, last => ({ ...last, content: 'Something went wrong. Please try again.' })))
      }
    } finally {
      setMessages(prev => prev.map(m => ({ ...m, streaming: false })))
      setSending(false)
      await onSent()
    }
  }

  const stop = () => {
    abortRef.current?.abort()
    setSending(false)
  }

  /** Show a module's starter form as an assistant message, unless it is already open. */
  const openModuleForm = (title: string) => {
    const marker = moduleFormMarker(title)
    setMessages(prev => prev.some(m => m.content === marker) ? prev : [...prev, { role: 'assistant', content: marker }])
  }

  return {
    activeId, messages, input, setInput, sending, open, startNew, send, stop, openModuleForm,
    removeMessage: (index: number) => setMessages(prev => prev.filter((_, i) => i !== index)),
  }
}

export type Chat = ReturnType<typeof useChat>
