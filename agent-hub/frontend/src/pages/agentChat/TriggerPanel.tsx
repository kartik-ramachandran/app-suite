import type { Dispatch, SetStateAction } from 'react'
import { useNavigate } from 'react-router-dom'
import PhosphorIcon from '../../components/PhosphorIcon'
import { ALL_MODULE_LINKS, CHAT_MODULE_TRIGGERS, INTENT_WORDS } from './modules'

/** Right-hand panel: words that trigger modules from chat, their starter forms, and links to every module. */
export default function TriggerPanel({ setInput, onOpenForm }: {
  setInput: Dispatch<SetStateAction<string>>
  onOpenForm: (moduleTitle: string) => void
}) {
  const navigate = useNavigate()
  return (
    <aside className="ac-trigger-panel">
      <div className="ac-trigger-panel-inner">
        <div className="ac-trigger-kicker">Triggers</div>
        <h2>Chat module keywords</h2>
        <p>Use an intent word plus a module keyword group to create starter records from chat.</p>

        <div className="ac-trigger-card ac-trigger-intents">
          <h3>Intent words</h3>
          <div className="ac-trigger-chips">
            {INTENT_WORDS.map(word => (
              <button key={word} type="button" onClick={() => setInput(word)}>
                {word}
              </button>
            ))}
          </div>
        </div>

        {CHAT_MODULE_TRIGGERS.map(group => (
          <div key={group.title} className="ac-trigger-card">
            <div className="ac-trigger-card-head">
              <h3>{group.title}</h3>
              <button type="button" onClick={() => onOpenForm(group.title)} title={`Open ${group.title} form`}>
                <PhosphorIcon className="bi bi-send" />
              </button>
            </div>
            <p>{group.subtitle}</p>
            <div className="ac-trigger-chips">
              {group.words.map(word => (
                <button key={word} type="button" onClick={() => setInput(prev => `${prev ? `${prev.trim()} ` : ''}${word}`)}>
                  {word}
                </button>
              ))}
            </div>
          </div>
        ))}

        <div className="ac-trigger-card">
          <div className="ac-trigger-card-head">
            <h3>All Modules</h3>
          </div>
          <p>Navigate directly to any module.</p>
          <div className="ac-module-nav-grid">
            {ALL_MODULE_LINKS.map(m => (
              <button
                key={m.path}
                type="button"
                className="ac-module-nav-btn"
                onClick={() => navigate(m.path)}
              >
                <PhosphorIcon className={`bi ${m.icon}`} />
                <span>{m.label}</span>
              </button>
            ))}
          </div>
        </div>
      </div>
    </aside>
  )
}
