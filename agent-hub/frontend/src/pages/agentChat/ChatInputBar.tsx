import { useRef, type ChangeEvent, type RefObject } from 'react'
import PhosphorIcon from '../../components/PhosphorIcon'
import { linkLabel } from './chatText'
import type { Attachments } from './useAttachments'
import type { Chat } from './useChat'

interface ChatInputBarProps {
  chat: Chat
  attachments: Attachments
  textareaRef: RefObject<HTMLTextAreaElement | null>
}

/** The message box with its attachments and the send / stop button. */
export default function ChatInputBar({ chat, attachments, textareaRef }: ChatInputBarProps) {
  const { input, setInput, sending } = chat
  const { files, cloudUrl, showCloud, recording } = attachments
  const fileInputRef = useRef<HTMLInputElement>(null)

  /** Grow the box with its text, up to 160px. */
  const handleChange = (e: ChangeEvent<HTMLTextAreaElement>) => {
    setInput(e.target.value)
    e.target.style.height = 'auto'
    e.target.style.height = Math.min(e.target.scrollHeight, 160) + 'px'
  }

  return (
    <div className="ac-input-bar">
      {(files.length > 0 || cloudUrl || recording) && (
        <div className="ac-attachment-pills">
          {files.map((f, i) => (
            <div key={i} className="ac-attachment-pill">
              <PhosphorIcon className="bi bi-paperclip" />
              <span>{f.name}</span>
              <button onClick={() => attachments.removeFile(i)}>
                <PhosphorIcon className="bi bi-x" />
              </button>
            </div>
          ))}
          {cloudUrl && (
            <div className="ac-attachment-pill">
              <PhosphorIcon className="bi bi-cloud-fill" />
              <span>{linkLabel(cloudUrl)}</span>
              <button onClick={() => attachments.setCloudUrl('')}>
                <PhosphorIcon className="bi bi-x" />
              </button>
            </div>
          )}
          {recording && (
            <div className="ac-attachment-pill" title="The agent will answer using this recording">
              <PhosphorIcon className="bi bi-soundwave" />
              <span>{recording.label}</span>
              <button onClick={() => attachments.clearRecording()}>
                <PhosphorIcon className="bi bi-x" />
              </button>
            </div>
          )}
        </div>
      )}
      <div className="ac-input-row">
        <input
          ref={fileInputRef}
          type="file"
          multiple
          style={{ display: 'none' }}
          accept="image/*,application/pdf,text/plain,.txt,.docx"
          onChange={e => { if (e.target.files) attachments.addFiles(Array.from(e.target.files)); e.target.value = '' }}
        />
        {/* Textarea on the left */}
        <textarea
          ref={textareaRef}
          className="ac-textarea"
          placeholder="Ask the agent…"
          value={input}
          rows={1}
          onChange={handleChange}
          onKeyDown={e => {
            if (e.key === 'Enter' && !e.shiftKey) { e.preventDefault(); void chat.send() }
          }}
        />
        {/* Right column: attach icons on top, send on bottom */}
        <div className="ac-input-right">
          <div className="ac-input-top">
            <button className="ac-attach-btn" title="Attach file" onClick={() => fileInputRef.current?.click()}>
              <PhosphorIcon className="bi bi-paperclip" />
            </button>
            <button
              className={`ac-cloud-attach-btn${showCloud ? ' active' : ''}`}
              title="Import from Google Drive or OneDrive"
              onClick={() => attachments.setShowCloud(o => !o)}
            >
              <PhosphorIcon className="bi bi-cloud-arrow-up" />
            </button>
            <button
              className={`ac-cloud-attach-btn${recording ? ' active' : ''}`}
              title="Talk to a Signal recording"
              onClick={attachments.openPicker}
            >
              <PhosphorIcon className="bi bi-soundwave" />
            </button>
          </div>
          <div className="ac-input-send">
            {sending
              ? <button className="ac-send-btn ac-stop-btn" onClick={chat.stop}><PhosphorIcon className="bi bi-stop-fill" /></button>
              : <button className="ac-send-btn" onClick={() => chat.send()} disabled={!input.trim() && files.length === 0 && !cloudUrl}>
                  <PhosphorIcon className="bi bi-send-fill" />
                </button>
            }
          </div>
        </div>
      </div>
      <div className="ac-input-hint">Enter to send · Shift+Enter for new line · Attach files, cloud links, or a recording as context</div>
    </div>
  )
}
