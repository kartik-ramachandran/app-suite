import PhosphorIcon from '../../components/PhosphorIcon'
import { TEMPLATES, TEMPLATE_CATEGORIES, toolIcon, type AgentTemplate } from './catalog'
import type { PublicAgentTemplate } from './types'

interface TemplateGalleryProps {
  category: string
  onCategoryChange: (category: string) => void
  /** Names of the agents the user already has. */
  installedNames: Set<string>
  /** Name of the template being installed, if any. */
  installing: string | null
  onInstall: (template: AgentTemplate) => void
  publicAgents: PublicAgentTemplate[]
}

/** Built-in agent templates by category, and the community's. */
export default function TemplateGallery({ category, onCategoryChange, installedNames, installing, onInstall, publicAgents }: TemplateGalleryProps) {
  const shown = category === 'All' ? TEMPLATES : TEMPLATES.filter(t => t.category === category)
  return (
    <div>
      <div className="agents-filter-row agt-flex-gap8-mb20" style={{ flexWrap: 'wrap' }}>
        {TEMPLATE_CATEGORIES.map(c => (
          <button className="agents-filter-chip agt-p-5px-14px-cur-pointer-transition" key={c} onClick={() => onCategoryChange(c)}
            style={{ borderRadius: 20, border: `1.5px solid ${category === c ? 'var(--primary)' : 'var(--border)'}`, background: category === c ? 'var(--primary)' : 'var(--bg-card)', color: category === c ? '#fff' : 'var(--text-secondary)', fontSize: 13, fontWeight: 500 }}>
            {c}
          </button>
        ))}
      </div>
      <div className="agents-template-grid agt-grid-cols-repeat-auto-fi-gap16">
        {shown.map(t => {
          const isInstalled = installedNames.has(t.name)
          const isInstalling = installing === t.name
          return (
            <div key={t.name} className="card agent-template-card agt-p20-flex-gap12" style={{ flexDirection: 'column' }}>
              <div className="agt-flex-justify-between-items-start">
                <div className="agt-flex-items-center-gap10">
                  <PhosphorIcon className={`bi ${t.icon} agent-template-icon`} style={{ fontSize: 28 }} />
                  <div>
                    <div className="agt-fw600-fs15">{t.name}</div>
                    <span className="agt-p-2px-8px" style={{ fontSize: 11, borderRadius: 10, background: 'var(--bg-secondary)', color: 'var(--text-secondary)', fontWeight: 600 }}>{t.category}</span>
                  </div>
                </div>
              </div>
              <p className="agt-fs13-c-text-secondary-m0" style={{ lineHeight: 1.6 }}>{t.description}</p>
              <div className="agt-flex-gap6" style={{ flexWrap: 'wrap' }}>
                {t.enabledTools.map(tool => (
                  <span className="agt-p-2px-8px" key={tool} style={{ fontSize: 11, borderRadius: 10, background: 'rgba(24,119,242,0.08)', color: 'var(--primary)', fontWeight: 600 }}>
                    <PhosphorIcon className={`bi ${toolIcon(tool)} agt-mr4`} />{tool.replace('_', ' ')}
                  </span>
                ))}
                {t.enabledTools.length === 0 && <span style={{ fontSize: 11, color: 'var(--text-muted)' }}>No tools</span>}
              </div>
              <div className="agent-template-footer agt-bordertop-1px-solid-bord-pt12-flex">
                {isInstalled && (
                  <button className="btn btn-secondary" disabled style={{ fontSize: 13 }}>
                    <PhosphorIcon className="bi bi-check2" />Installed
                  </button>
                )}
                <button className="btn btn-primary agt-flex1" onClick={() => onInstall(t)} disabled={isInstalling} style={{ fontSize: 13 }}>
                  {isInstalling ? <><div className="spinner" />Installing…</> : isInstalled ? <><PhosphorIcon className="bi bi-download" />Install Again</> : <><PhosphorIcon className="bi bi-download" />Install</>}
                </button>
              </div>
            </div>
          )
        })}
      </div>

      {publicAgents.length > 0 && (
        <div className="agt-mt24">
          <h3 className="agt-fs16-mb12">Community Agent Templates</h3>
          <div className="agents-template-grid agt-grid-cols-repeat-auto-fi-gap16">
            {publicAgents.slice(0, 6).map(agent => {
              const tools = JSON.parse(agent.enabledTools || '[]') as string[]
              return (
                <div key={`public-${agent.id}`} className="card agent-template-card agt-p18-flex-gap10" style={{ flexDirection: 'column' }}>
                  <div className="agt-flex-justify-between-gap8">
                    <div>
                      <div className="agt-fw700">{agent.name}</div>
                      <div className="agt-fs12-c-text-secondary">by {agent.authorName}</div>
                    </div>
                    <span className="agt-p-2px-8px" style={{ fontSize: 11, borderRadius: 10, background: 'var(--bg-secondary)' }}>{agent.templateCategory || 'General'}</span>
                  </div>
                  <p className="agt-m0-fs13-c-text-secondary" style={{ lineHeight: 1.6 }}>{agent.description}</p>
                  <div className="agt-flex-gap6" style={{ flexWrap: 'wrap' }}>
                    {tools.slice(0, 4).map(t => <span className="agt-p-2px-8px" key={t} style={{ fontSize: 11, borderRadius: 10, background: 'rgba(24,119,242,0.08)', color: 'var(--primary)' }}>{t}</span>)}
                  </div>
                </div>
              )
            })}
          </div>
        </div>
      )}
    </div>
  )
}
