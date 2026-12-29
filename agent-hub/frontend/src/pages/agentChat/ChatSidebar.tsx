import { useState } from 'react'
import PhosphorIcon from '../../components/PhosphorIcon'
import { formatRelativeTime } from './chatText'
import type { Session } from './types'

interface ChatSidebarProps {
  sessions: Session[]
  activeId: string | null
  /** Slid in on small screens. */
  open: boolean
  onNewChat: () => void
  onOpenChat: (sessionId: string) => void
  onRename: (sessionId: string, title: string) => Promise<void>
  onDelete: (session: Session) => void
}

/** Saved chats: open, rename in place, delete, or start a new one. */
export default function ChatSidebar({ sessions, activeId, open, onNewChat, onOpenChat, onRename, onDelete }: ChatSidebarProps) {
  /** The session being renamed. */
  const [renaming, setRenaming] = useState<string | null>(null)
  const [renameVal, setRenameVal] = useState('')

  const commitRename = async (sessionId: string) => {
    if (!renameVal.trim()) return
    await onRename(sessionId, renameVal)
    setRenaming(null)
  }

  return (
    <aside className={`ac-sidebar${open ? ' open' : ''}`}>
      <div className="ac-sidebar-header">
        <div className="ac-sidebar-brand">
          <PhosphorIcon className="bi bi-chat-dots-fill" />
          <span>Agent Chat</span>
        </div>
        <button className="ac-new-btn" onClick={onNewChat}>
          <PhosphorIcon className="bi bi-plus-lg" /> New chat
        </button>
      </div>

      <div className="ac-sessions-label">
        <span>Recent</span>
        <span className="ac-sessions-count">{sessions.length}</span>
      </div>

      <div className="ac-sessions-list">
        {sessions.length === 0 && (
          <div className="ac-sessions-empty">No chats yet</div>
        )}
        {sessions.map(s => (
          <div
            key={s.sessionId}
            className={`ac-session-item${activeId === s.sessionId ? ' active' : ''}`}
            onClick={() => onOpenChat(s.sessionId)}
          >
            {renaming === s.sessionId ? (
              <input
                className="ac-rename-input"
                value={renameVal}
                autoFocus
                onChange={e => setRenameVal(e.target.value)}
                onKeyDown={e => {
                  if (e.key === 'Enter') commitRename(s.sessionId)
                  if (e.key === 'Escape') setRenaming(null)
                }}
                onBlur={() => commitRename(s.sessionId)}
                onClick={e => e.stopPropagation()}
              />
            ) : (
              <>
                <div className="ac-session-title">{s.title}</div>
                <div className="ac-session-meta">{s.messageCount} messages · {formatRelativeTime(s.updatedAt)}</div>
                <div className="ac-session-actions">
                  <button onClick={e => { e.stopPropagation(); setRenaming(s.sessionId); setRenameVal(s.title) }}>
                    <PhosphorIcon className="bi bi-pencil" />
                  </button>
                  <button onClick={e => { e.stopPropagation(); onDelete(s) }}>
                    <PhosphorIcon className="bi bi-trash" />
                  </button>
                </div>
              </>
            )}
          </div>
        ))}
      </div>
    </aside>
  )
}
