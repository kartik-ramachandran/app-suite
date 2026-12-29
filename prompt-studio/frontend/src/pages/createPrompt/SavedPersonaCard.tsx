import PhosphorIcon from '../../components/PhosphorIcon'
import type { Persona } from '../../types/persona'

/** Summary of the chosen saved persona: usage, description, tone, expertise and audience. */
export default function SavedPersonaCard({ persona }: { persona: Persona }) {
  const expertise = persona.expertise ? persona.expertise.split(',') : []
  return (
    <div style={{ marginTop: '1rem', padding: '1rem', background: 'linear-gradient(135deg, #fff5fb, #fff5f5)', borderRadius: '8px', border: '1px solid #e0e7ff' }}>
      <div style={{ display: 'flex', alignItems: 'center', marginBottom: '0.5rem' }}>
        <span style={{ fontSize: '1.5rem', marginRight: '0.5rem' }}>{persona.icon}</span>
        <strong style={{ fontSize: '0.95rem' }}>{persona.name}</strong>
        <span style={{ marginLeft: 'auto', fontSize: '0.75rem', color: '#64748b' }}>
          <PhosphorIcon className="bi bi-graph-up"></PhosphorIcon> Used {persona.usageCount} times
        </span>
      </div>
      {persona.description && (
        <p style={{ fontSize: '0.85rem', color: '#475569', margin: '0.5rem 0', lineHeight: '1.4' }}>{persona.description}</p>
      )}
      <div style={{ display: 'flex', flexWrap: 'wrap', gap: '0.5rem', marginTop: '0.5rem' }}>
        {persona.tone && (
          <span style={{ fontSize: '0.75rem', padding: '0.25rem 0.5rem', background: 'var(--color-surface)', borderRadius: '4px', color: 'var(--color-accent-2)' }}>
            <PhosphorIcon className="bi bi-chat-heart"></PhosphorIcon> {persona.tone}
          </span>
        )}
        {expertise.length > 0 && (
          <span style={{ fontSize: '0.75rem', padding: '0.25rem 0.5rem', background: 'var(--color-surface)', borderRadius: '4px', color: 'var(--color-accent-2)' }}>
            <PhosphorIcon className="bi bi-stars"></PhosphorIcon> {expertise[0].trim()}
            {expertise.length > 1 && ` +${expertise.length - 1}`}
          </span>
        )}
        {persona.targetAudience && (
          <span style={{ fontSize: '0.75rem', padding: '0.25rem 0.5rem', background: 'white', borderRadius: '4px', color: '#ec4899' }}>
            <PhosphorIcon className="bi bi-people"></PhosphorIcon> {persona.targetAudience}
          </span>
        )}
      </div>
    </div>
  )
}
