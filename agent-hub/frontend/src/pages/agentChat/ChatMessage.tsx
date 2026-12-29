import type { ReactNode } from 'react'
import ReactMarkdown, { type Components } from 'react-markdown'
import remarkGfm from 'remark-gfm'
import PhosphorIcon from '../../components/PhosphorIcon'
import type { Message } from './types'

/** Markdown elements with the chat's own classes. */
const MARKDOWN: Components = {
  h1: ({children}) => <h1 className="ac-md-h1">{children}</h1>,
  h2: ({children}) => <h2 className="ac-md-h2">{children}</h2>,
  h3: ({children}) => <h3 className="ac-md-h3">{children}</h3>,
  h4: ({children}) => <h4 className="ac-md-h4">{children}</h4>,
  p:  ({children}) => <p  className="ac-md-p">{children}</p>,
  ul: ({children}) => <ul className="ac-md-ul">{children}</ul>,
  ol: ({children}) => <ol className="ac-md-ol">{children}</ol>,
  li: ({children}) => <li className="ac-md-li">{children}</li>,
  code: ({className, children}) => {
    const isBlock = className?.includes('language-')
    return isBlock
      ? <code className="ac-md-code-block">{children}</code>
      : <code className="ac-md-code">{children}</code>
  },
  pre:   ({children}) => <pre   className="ac-md-pre">{children}</pre>,
  table: ({children}) => <div className="ac-table-wrap"><table className="ac-md-table">{children}</table></div>,
  th:    ({children}) => <th className="ac-md-th">{children}</th>,
  td:    ({children}) => <td className="ac-md-td">{children}</td>,
  blockquote: ({children}) => <blockquote className="ac-md-blockquote">{children}</blockquote>,
  strong: ({children}) => <strong className="ac-md-strong">{children}</strong>,
  em: ({children}) => <em className="ac-md-em">{children}</em>,
  del: ({children}) => <del className="ac-md-del">{children}</del>,
  a: ({href, children}) => (
    <a className="ac-md-link" href={href} target="_blank" rel="noreferrer">
      {children}
    </a>
  ),
  input: props => <input {...props} className="ac-md-checkbox" disabled />,
  hr: () => <hr className="ac-md-hr" />,
}

/** One turn: avatar and bubble. `children` replaces the text (a module form). */
export default function ChatMessage({ message, children }: { message: Message; children?: ReactNode }) {
  const { role, content, streaming, savedPromptId } = message
  return (
    <div className={`ac-msg ac-msg--${role}`}>
      <div className="ac-msg-avatar">
        <PhosphorIcon className={role === 'user' ? 'bi bi-person-fill' : 'bi bi-stars'} />
      </div>
      <div className="ac-msg-bubble">
        {children ?? (role === 'assistant' ? (
          <div className="ac-msg-content ac-md">
            <ReactMarkdown remarkPlugins={[remarkGfm]} components={MARKDOWN}>{content}</ReactMarkdown>
            {streaming && content && <span className="ac-cursor" />}
          </div>
        ) : (
          <div className="ac-msg-content ac-msg-user-text">{content}</div>
        ))}
        {streaming && !content && (
          <div className="ac-typing">
            <span /><span /><span />
          </div>
        )}
        {savedPromptId && !streaming && (
          <a
            href={`/create-prompt?id=${savedPromptId}`}
            className="ac-saved-prompt-banner"
            target="_blank" rel="noreferrer"
          >
            <PhosphorIcon className="bi bi-check-circle-fill" />
            Prompt saved to your library
            <span className="ac-saved-prompt-cta">Open in Prompt Builder <PhosphorIcon className="bi bi-arrow-right" /></span>
          </a>
        )}
      </div>
    </div>
  )
}
