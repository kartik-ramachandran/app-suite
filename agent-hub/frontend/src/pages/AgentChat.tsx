import PhosphorIcon from '../components/PhosphorIcon'
import { AgentStage, useFieldView } from '../gamefield'
import { useState, useEffect, useRef, useMemo, useCallback } from 'react'
import { consumeCosmosHandoff } from '../utils/cosmosHandoff'
import { takeHandoff } from '../utils/fileHandoff'
import ChatInputBar from './agentChat/ChatInputBar'
import ChatMessage from './agentChat/ChatMessage'
import ChatSidebar from './agentChat/ChatSidebar'
import CloudPanel from './agentChat/CloudPanel'
import DeleteChatDialog from './agentChat/DeleteChatDialog'
import ModuleForm from './agentChat/ModuleForm'
import RecordingPicker from './agentChat/RecordingPicker'
import TriggerPanel from './agentChat/TriggerPanel'
import { chatField } from './agentChat/chatText'
import { SUGGESTED, getModuleFormTitle } from './agentChat/modules'
import type { Session } from './agentChat/types'
import { useAttachments } from './agentChat/useAttachments'
import { useChat } from './agentChat/useChat'
import { useChatSessions } from './agentChat/useChatSessions'
import { useModuleForms } from './agentChat/useModuleForms'
import './AgentChat.css'

export default function AgentChat() {
  const { stageProps } = useFieldView('agent-chat')
  const textareaRef = useRef<HTMLTextAreaElement>(null)
  const messagesEndRef = useRef<HTMLDivElement>(null)

  const { sessions, reload, rename, remove } = useChatSessions()
  const attachments = useAttachments()
  const chat = useChat({ attachments, onSent: reload, textareaRef })
  const forms = useModuleForms(chat.send)
  const [sidebarOpen, setSidebarOpen] = useState(false)
  const [deleteTarget, setDeleteTarget] = useState<Session | null>(null)

  const { activeId, messages, sending, setInput } = chat
  const { files, setFiles, showCloud, setShowCloud } = attachments

  // Consume a pending Cosmos handoff (AI-routed from the knowledge graph) — prefill only, never send
  useEffect(() => {
    const handoff = consumeCosmosHandoff('/agent-chat')
    if (handoff?.input) setInput(handoff.input)
  }, [setInput])

  // A file arriving from the free PDF tools ("Summarise with AI" / "Extract
  // tables"). Attach the file and prefill the ask, but never auto-send: the
  // user should see what is about to happen and press Send themselves.
  useEffect(() => {
    const h = takeHandoff('chat-summarise') ?? takeHandoff('chat-tables')
    if (!h) return
    setFiles([new File([h.blob], h.name, { type: h.blob.type || 'application/pdf' })])
    if (h.prompt) setInput(h.prompt)
    textareaRef.current?.focus()
  }, [setFiles, setInput])

  useEffect(() => {
    messagesEndRef.current?.scrollIntoView({ behavior: 'smooth' })
  }, [messages])

  const newChat = () => {
    chat.startNew()
    setSidebarOpen(false)
  }

  const openChat = (sessionId: string) => {
    setSidebarOpen(false)
    void chat.open(sessionId)
  }

  const renameChat = async (sessionId: string, title: string) => {
    await rename(sessionId, title)
    void reload()
  }

  const cancelDelete = useCallback(() => setDeleteTarget(null), [])
  const deleteChat = async () => {
    if (!deleteTarget) return
    await remove(deleteTarget.sessionId)
    if (activeId === deleteTarget.sessionId) newChat()
    setDeleteTarget(null)
    await reload()
  }

  const activeTitle = sessions.find(s => s.sessionId === activeId)?.title
  const field = useMemo(() => chatField(messages, sending, files.length, activeTitle), [messages, sending, files, activeTitle])

  return (
    <div className="ac-root">
      <AgentStage {...stageProps} model={field} height={340} />

      {/* Mobile overlay */}
      {sidebarOpen && <div className="ac-overlay" onClick={() => setSidebarOpen(false)} />}

      {deleteTarget && <DeleteChatDialog title={deleteTarget.title} onDelete={deleteChat} onCancel={cancelDelete} />}

      <ChatSidebar
        sessions={sessions}
        activeId={activeId}
        open={sidebarOpen}
        onNewChat={newChat}
        onOpenChat={openChat}
        onRename={renameChat}
        onDelete={setDeleteTarget}
      />

      <div className="ac-main">
        {/* Header */}
        <div className="ac-header">
          <button className="ac-hamburger" onClick={() => setSidebarOpen(o => !o)}>
            <PhosphorIcon className="bi bi-list" />
          </button>
          <div className="ac-header-info">
            <div className="ac-header-title">
              {messages.length === 0 ? 'New agent chat' : activeTitle ?? 'Agent chat'}
            </div>
            <div className="ac-header-sub">Ask about prompts, AI workflows, or attach a document</div>
          </div>
          <div className="ac-header-right">
            <span className="ac-message-count">{messages.filter(m => !m.streaming).length} messages</span>
            <button
              className={`ac-cloud-btn${showCloud ? ' active' : ''}`}
              onClick={() => setShowCloud(o => !o)}
              title="Import from Google Drive or OneDrive"
            >
              <PhosphorIcon className="bi bi-cloud-arrow-up" /> Cloud
            </button>
          </div>
        </div>

        {showCloud && <CloudPanel url={attachments.cloudUrl} onUrlChange={attachments.setCloudUrl} onClose={() => setShowCloud(false)} />}

        {/* Messages */}
        <div className="ac-messages" data-visualize>
          {messages.length === 0 && (
            <div className="ac-empty">
              <div className="ac-empty-icon">
                <PhosphorIcon className="bi bi-chat-dots" />
              </div>
              <h2>GenPrompt AI Assistant</h2>
              <p>Ask about prompts, AI workflows, techniques, or attach a document for analysis.</p>
              <div className="ac-suggested-grid">
                {SUGGESTED.map(s => (
                  <button key={s} className="ac-suggested-btn" onClick={() => chat.send(s)}>
                    {s}
                  </button>
                ))}
              </div>
            </div>
          )}

          {messages.map((m, i) => {
            const formTitle = m.role === 'assistant' ? getModuleFormTitle(m.content) : null
            return (
              <ChatMessage key={i} message={m}>
                {formTitle && <ModuleForm title={formTitle} forms={forms} sending={sending} onClose={() => chat.removeMessage(i)} />}
              </ChatMessage>
            )
          })}
          <div ref={messagesEndRef} />
        </div>

        <ChatInputBar chat={chat} attachments={attachments} textareaRef={textareaRef} />

        {attachments.showPicker && (
          <RecordingPicker recordings={attachments.recordings} onPick={attachments.pickRecording} onClose={attachments.closePicker} />
        )}
      </div>

      <TriggerPanel setInput={setInput} onOpenForm={chat.openModuleForm} />
    </div>
  )
}
