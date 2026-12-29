import PhosphorIcon from '../components/PhosphorIcon'
import { useState, useLayoutEffect, useMemo } from 'react'
import { Link } from 'react-router-dom'
import { useLayoutControls } from '../components/layoutContext'
import { AgentStage, useFieldView, bubble } from '../gamefield'
import type { FieldModel } from '../gamefield'
import api from '../services/api'
import { createAgent } from '../services/api'
import '../App.css'
import './KitBuilder.css'

// ── Types ─────────────────────────────────────────────────────────────────────

interface KitPersona {
  name: string; description: string; systemPrompt: string
  expertise: string; tone: string; category: string
}
interface KitAgent {
  name: string; description: string; instructions: string; enabledTools: string[]
}
interface KitSkill {
  name: string; description: string; instruction: string; category: string; tags: string[]
}
interface Kit { personas: KitPersona[]; agents: KitAgent[]; skills: KitSkill[] }

interface CreationSummary { personas: number; agents: number; skills: number }

// ── Constants ─────────────────────────────────────────────────────────────────

const EXAMPLES = [
  'A customer support team for a SaaS product',
  'A content marketing operation for a B2B startup',
  'A research and analysis team for investment decisions',
  'A software engineering team building a mobile app',
  'An HR onboarding and recruitment workflow',
  'A legal document review and contract drafting operation',
]

const SKILL_CAT_ICON: Record<string, string> = {
  marketing: 'bi-megaphone', engineering: 'bi-code-slash', support: 'bi-headset',
  legal: 'bi-shield-check', finance: 'bi-bar-chart-line', hr: 'bi-people',
  product: 'bi-layers', sales: 'bi-graph-up-arrow', data: 'bi-database', education: 'bi-mortarboard',
}

const TOOL_ICON: Record<string, string> = {
  web_search: 'bi-search', http_request: 'bi-globe', code_interpreter: 'bi-terminal',
}

// ── Step indicator ────────────────────────────────────────────────────────────

const STEPS = [
  { n: 1, label: 'Intent' },
  { n: 2, label: 'Review Kit' },
  { n: 3, label: 'Created' },
]

function StepBar({ current }: { current: number }) {
  return (
    <div className="kb-flex-items-center-gap0">
      {STEPS.map((s, i) => {
        const done = current > s.n
        const active = current === s.n
        return (
          <div className="kb-flex-items-center" key={s.n} style={{ flex: i < STEPS.length - 1 ? 1 : 'none' }}>
            <div className="kb-flex-items-center-gap7">
              <div className="kb-h28-r14-flex" style={{ width: 28, background: done ? '#22c55e' : active ? 'var(--primary)' : 'var(--bg-secondary)', border: done ? 'none' : active ? 'none' : '1.5px solid var(--border)', color: done || active ? '#fff' : 'var(--text-muted)' }}>
                {done ? <PhosphorIcon className="bi bi-check" /> : s.n}
              </div>
              <span style={{
                fontSize: 12, fontWeight: active ? 700 : 400,
                color: active ? 'var(--text-primary)' : done ? '#22c55e' : 'var(--text-muted)',
              }}>
                {s.label}
              </span>
            </div>
            {i < STEPS.length - 1 && (
              <div className="kb-flex1-h2-m-0-12px" style={{ background: done ? '#22c55e' : 'var(--border)' }} />
            )}
          </div>
        )
      })}
    </div>
  )
}

// ── Download ─────────────────────────────────────────────────────────────────

function buildMarkdown(description: string, kit: Kit, selectedPersonas: Set<string>, selectedAgents: Set<string>, selectedSkills: Set<string>): string {
  const lines = [`# AI Workspace Kit\n\n> **Use case:** ${description}\n\n---\n`]

  const ps = kit.personas.filter(p => selectedPersonas.has(p.name))
  const as_ = kit.agents.filter(a => selectedAgents.has(a.name))
  const ss = kit.skills.filter(s => selectedSkills.has(s.name))

  if (ps.length) {
    lines.push(`## Personas\n`)
    ps.forEach(p => lines.push(`### ${p.name}\n**Category:** ${p.category} | **Tone:** ${p.tone}\n\n**Description:** ${p.description}\n\n**Expertise:** ${p.expertise}\n\n**System Prompt:**\n\`\`\`\n${p.systemPrompt}\n\`\`\`\n`))
  }
  if (as_.length) {
    lines.push(`## Agents\n`)
    as_.forEach(a => lines.push(`### ${a.name}\n**Description:** ${a.description}\n\n**Tools:** ${a.enabledTools.join(', ') || 'none'}\n\n**Instructions:**\n\`\`\`\n${a.instructions}\n\`\`\`\n`))
  }
  if (ss.length) {
    lines.push(`## Skills\n`)
    ss.forEach(s => lines.push(`### ${s.name}\n**Category:** ${s.category} | **Tags:** ${s.tags.join(', ')}\n\n**Description:** ${s.description}\n\n**Instruction:**\n\`\`\`\n${s.instruction}\n\`\`\`\n`))
  }
  return lines.join('\n')
}

function downloadMd(description: string, kit: Kit, selectedPersonas: Set<string>, selectedAgents: Set<string>, selectedSkills: Set<string>) {
  const blob = new Blob([buildMarkdown(description, kit, selectedPersonas, selectedAgents, selectedSkills)], { type: 'text/markdown' })
  const url = URL.createObjectURL(blob)
  const a = document.createElement('a'); a.href = url; a.download = 'workspace-kit.md'; a.click()
  URL.revokeObjectURL(url)
}

// ── Component ─────────────────────────────────────────────────────────────────

export default function KitBuilder() {
  const { setBreadcrumbs } = useLayoutControls()
  const { stageProps } = useFieldView('kit-builder')
  useLayoutEffect(() => {
    setBreadcrumbs([{ label: 'Dashboard', path: '/dashboard' }, { label: 'Kit Builder' }])
    return () => setBreadcrumbs([])
  }, [setBreadcrumbs])

  const [step, setStep] = useState<1 | 2 | 3>(1)
  const [description, setDescription] = useState('')
  const [loading, setLoading] = useState(false)
  const [kit, setKit] = useState<Kit | null>(null)
  const [error, setError] = useState('')

  // selection (Step 2)
  const [selectedPersonas, setSelectedPersonas] = useState(new Set<string>())
  const [selectedAgents, setSelectedAgents] = useState(new Set<string>())
  const [selectedSkills, setSelectedSkills] = useState(new Set<string>())

  // creation (Step 3)
  const [creating, setCreating] = useState(false)
  const [summary, setSummary] = useState<CreationSummary | null>(null)

  // ── Step 1 → 2: Generate ────────────────────────────────────────────────────

  const handleGenerate = async () => {
    if (!description.trim()) return
    setLoading(true)
    setError('')
    setKit(null)
    try {
      const res = await api.post<Kit>('/workspace/generate', { description })
      const k = res.data
      setKit(k)
      // default: all selected
      setSelectedPersonas(new Set(k.personas.map(p => p.name)))
      setSelectedAgents(new Set(k.agents.map(a => a.name)))
      setSelectedSkills(new Set(k.skills.map(s => s.name)))
      setStep(2)
    } catch (e: unknown) {
      setError((e as { response?: { data?: { message?: string } } })?.response?.data?.message ?? 'Generation failed. Please try again.')
    } finally {
      setLoading(false)
    }
  }

  // ── Step 2 → 3: Create selected ────────────────────────────────────────────

  const handleCreate = async () => {
    if (!kit) return
    setCreating(true)
    setError('')

    const ps = kit.personas.filter(p => selectedPersonas.has(p.name))
    const as_ = kit.agents.filter(a => selectedAgents.has(a.name))
    const ss = kit.skills.filter(s => selectedSkills.has(s.name))

    let personaCount = 0, agentCount = 0, skillCount = 0

    await Promise.allSettled([
      ...ps.map(p =>
        api.post('/personas', { name: p.name, systemPrompt: p.systemPrompt, description: p.description, expertise: p.expertise, tone: p.tone, category: p.category })
          .then(() => personaCount++)
      ),
      ...as_.map(a =>
        createAgent({ name: a.name, description: a.description, instructions: a.instructions, model: 'gpt-4o', enabledTools: JSON.stringify(a.enabledTools), toolPermissions: '{}', inputSchemaJson: '{}', memoryConfigJson: '{}', guardrailsJson: '{}', outputSchemaJson: '{}', knowledgeSourcesJson: '{}', integrationActionsJson: '[]', modelRoutingJson: '{}', benchmarkConfigJson: '{}', governanceJson: '{}', fallbackBehavior: 'respond_with_error', escalationRules: '', isTemplate: false, isPublic: false, temperature: 0.7, maxIterations: 5 })
          .then(() => agentCount++)
      ),
      ...ss.map(s =>
        api.post('/skills', { name: s.name, instruction: s.instruction, category: s.category, description: s.description, tags: s.tags })
          .then(() => skillCount++)
      ),
    ])

    setSummary({ personas: personaCount, agents: agentCount, skills: skillCount })
    setCreating(false)
    setStep(3)
  }

  const toggle = (set: Set<string>, name: string, setter: (s: Set<string>) => void) => {
    const next = new Set(set)
    if (next.has(name)) next.delete(name)
    else next.add(name)
    setter(next)
  }

  const selectedCount = selectedPersonas.size + selectedAgents.size + selectedSkills.size

  // ── Render ──────────────────────────────────────────────────────────────────

  // Gamefield: three build crews under an architect who reads your brief.
  const field = useMemo<FieldModel>(() => {
    const crews: { id: string; name: string; role: string; count: number; made?: number }[] = [
      { id: 'personas', name: 'Personas', role: 'voices and briefs', count: kit?.personas.length ?? 0, made: summary?.personas },
      { id: 'agents', name: 'Agents', role: 'the doers', count: kit?.agents.length ?? 0, made: summary?.agents },
      { id: 'skills', name: 'Skills', role: 'reusable know-how', count: kit?.skills.length ?? 0, made: summary?.skills },
    ]

    const desks = crews.map(c => ({
      id: c.id,
      name: c.name,
      role: c.made != null ? `${c.made} created` : c.count ? `${c.count} drafted` : c.role,
      status: (loading || creating ? 'working' : c.made != null ? 'done' : c.count ? 'blocked' : 'idle') as 'working' | 'done' | 'blocked' | 'idle',
      detail: loading ? 'Drafting the kit…'
        : creating ? 'Creating them in your workspace…'
        : c.count && c.made == null ? 'Drafted — pick what you want to keep.'
        : undefined,
    }))

    return {
      title: 'Kit Builder',
      subtitle: description ? bubble(description, 70) : 'Describe the workspace you want built.',
      running: loading || creating,
      agents: [
        ...desks,
        {
          id: 'architect',
          name: 'Architect',
          role: `step ${step} of 3`,
          status: (error ? 'failed' : loading || creating ? 'working' : summary ? 'done' : kit ? 'blocked' : 'idle') as 'failed' | 'working' | 'done' | 'blocked' | 'idle',
          detail: error ? bubble(error)
            : summary ? 'Kit installed in your workspace.'
            : kit ? 'Kit drafted — waiting on your picks.'
            : loading ? 'Reading the brief…'
            : undefined,
          boss: true,
        },
      ],
      messages: kit ? desks.map(d => ({ id: `brief-${d.id}`, from: 'architect', to: d.id })) : [],
      events: [
        ...(kit ? [{ id: 'drafted', text: `Drafted ${kit.personas.length} personas, ${kit.agents.length} agents, ${kit.skills.length} skills.`, tone: 'info' as const }] : []),
        ...(summary ? [{ id: 'made', text: `Created ${summary.personas + summary.agents + summary.skills} items in your workspace.`, tone: 'good' as const }] : []),
        ...(error ? [{ id: 'err', text: error, tone: 'bad' as const }] : []),
      ],
    }
  }, [kit, summary, loading, creating, error, step, description])

  return (
    <div className="kb-p-24px-maxw900-m-0-auto">

      {/* Header */}
      <div className="kb-mb20">
        <h1 className="kb-m-0-0-4px" style={{ fontSize: 22, fontWeight: 700 }}>
          <PhosphorIcon className="bi bi-boxes kb-mr8-c-primary" />
          Kit Builder
        </h1>
        <p className="kb-c-text-secondary-fs13-m0">
          Describe what you want to accomplish — AI suggests the right personas, agents, and skills, then creates them in your library.
        </p>
      </div>

      <StepBar current={step} />

      {error && (
        <div className="kb-p-10px-14px-bg-ef444410-bd-1px-sol">
          <PhosphorIcon className="bi bi-exclamation-circle" />{error}
          <button className="kb-ml-auto-bg-none-cur-pointer" onClick={() => setError('')} style={{ border: 'none' }}><PhosphorIcon className="bi bi-x" /></button>
        </div>
      )}

      <AgentStage {...stageProps} model={field} />

      {/* ── STEP 1: Intent ── */}
      {step === 1 && (
        <div className="card kb-p-24px-28px">
          <div className="kb-mb16">
            <div className="kb-fs16-fw700-mb4">What do you want to build?</div>
            <div className="kb-fs13-c-text-secondary">Describe your use case, team, or workflow in plain language.</div>
          </div>

          <textarea
            className="form-textarea kb-minheight110-lh1_65-mb12"
            style={{ fontSize: 15 }}
            placeholder="e.g. A customer support team for a SaaS product that handles billing, onboarding, and technical issues…"
            value={description}
            onChange={e => setDescription(e.target.value)}
            disabled={loading}
            onKeyDown={e => { if (e.key === 'Enter' && (e.metaKey || e.ctrlKey)) handleGenerate() }}
            autoFocus
          />

          <div className="kb-mb18">
            <div className="kb-fs11-fw700-c-text-muted">EXAMPLES — click to fill</div>
            <div className="kb-flex-wrap-gap6">
              {EXAMPLES.map(ex => (
                <button className="kb-bg-bg-secondary-p-4px-12px-cur-poi"
                  key={ex}
                  onClick={() => setDescription(ex)}
                  style={{ border: '1px solid var(--border)', borderRadius: 20, fontSize: 12 }}
                >
                  {ex}
                </button>
              ))}
            </div>
          </div>

          <div className="kb-flex-justify-end">
            <button
              className="btn btn-primary kb-h38-minw160"
              style={{ fontSize: 14 }}
              onClick={handleGenerate}
              disabled={loading || !description.trim()}
            >
              {loading
                ? <><div className="spinner" />Generating kit…</>
                : <><PhosphorIcon className="bi bi-stars" />Generate Kit<PhosphorIcon className="bi bi-arrow-right kb-ml4" /></>
              }
            </button>
          </div>
        </div>
      )}

      {/* Loading overlay during generation */}
      {loading && (
        <div className="card kb-p28-mt12-text-center">
          <div className="spinner" style={{ width: 24, height: 24, margin: '0 auto 12px', borderWidth: 3 }} />
          <div className="kb-fs14-fw600-mb4">Building your workspace kit…</div>
          <div className="kb-fs13-c-text-secondary">AI is designing personas, agents, and skills tailored to your use case.</div>
        </div>
      )}

      {/* ── STEP 2: Review Kit ── */}
      {step === 2 && kit && (
        <div className="kb-flex-column-gap20">

          {/* Intent recap */}
          <div className="kb-p-10px-14px-bg-bg-secondary-r8">
            <PhosphorIcon className="bi bi-lightbulb kb-c-primary-flexshrink0" />
            <span><strong className="kb-c-text-primary">Intent:</strong> {description}</span>
            <button className="kb-ml-auto-bg-none-cur-pointer-2" onClick={() => setStep(1)} style={{ border: 'none', fontSize: 12 }}>
              <PhosphorIcon className="bi bi-pencil" />Edit
            </button>
          </div>

          {/* Instructions */}
          <div className="kb-fs13-c-text-secondary">
            <strong className="kb-c-text-primary">Review and select</strong> what to add to your library. Deselect anything you don't need, then click <strong>Create Selected</strong>.
          </div>

          {/* Personas */}
          {kit.personas.length > 0 && (
            <section>
              <div className="kb-flex-items-center-gap8">
                <h3 className="kb-fs12-fw700-c-text-secondary">
                  <PhosphorIcon className="bi bi-person-badge kb-mr5" />Personas
                </h3>
                <span style={{ fontSize: 11, color: 'var(--text-muted)' }}>{selectedPersonas.size} of {kit.personas.length} selected</span>
              </div>
              <div className="kb-grid-cols-repeat-auto-fi-gap10">
                {kit.personas.map(p => {
                  const selected = selectedPersonas.has(p.name)
                  return (
                    <div
                      key={p.name}
                      onClick={() => toggle(selectedPersonas, p.name, setSelectedPersonas)}
                      className="card kb-p-12px-14px-cur-pointer-userselect"
                      style={{ border: selected ? '2px solid var(--primary)' : '1.5px solid var(--border)', opacity: selected ? 1 : 0.55 }}
                    >
                      <div className="kb-flex-items-start-gap8">
                        <div className="kb-h20-r4-flexshrink0" style={{ width: 20, background: selected ? 'var(--primary)' : 'var(--bg-secondary)', border: selected ? 'none' : '1.5px solid var(--border)' }}>
                          {selected && <PhosphorIcon className="bi bi-check kb-c-fff" style={{ fontSize: 12 }} />}
                        </div>
                        <div className="kb-flex1">
                          <div className="kb-fs13-fw600-mb2">{p.name}</div>
                          <div className="kb-flex-gap4">
                            <span className="kb-p-1px-6px" style={{ fontSize: 10, background: 'var(--bg-secondary)', borderRadius: 8, color: 'var(--text-muted)' }}>{p.category}</span>
                            <span className="kb-p-1px-6px" style={{ fontSize: 10, background: 'var(--bg-secondary)', borderRadius: 8, color: 'var(--text-muted)' }}>{p.tone}</span>
                          </div>
                        </div>
                      </div>
                      <p className="kb-fs12-c-text-secondary-m-0-0-4px">{p.description}</p>
                      <div className="kb-fs11-c-text-muted-fontstyle-italic">
                        <PhosphorIcon className="bi bi-lightning-charge kb-mr3" />{p.expertise}
                      </div>
                      <details className="kb-mt8" onClick={e => e.stopPropagation()}>
                        <summary className="kb-fs11-c-primary-cur-pointer">View system prompt</summary>
                        <pre className="kb-fs11-lh1_5-m-6px-0-0">{p.systemPrompt}</pre>
                      </details>
                    </div>
                  )
                })}
              </div>
            </section>
          )}

          {/* Agents */}
          {kit.agents.length > 0 && (
            <section>
              <div className="kb-flex-items-center-gap8">
                <h3 className="kb-fs12-fw700-c-text-secondary">
                  <PhosphorIcon className="bi bi-robot kb-mr5" />Agents
                </h3>
                <span style={{ fontSize: 11, color: 'var(--text-muted)' }}>{selectedAgents.size} of {kit.agents.length} selected</span>
              </div>
              <div className="kb-grid-cols-repeat-auto-fi-gap10">
                {kit.agents.map(a => {
                  const selected = selectedAgents.has(a.name)
                  return (
                    <div
                      key={a.name}
                      onClick={() => toggle(selectedAgents, a.name, setSelectedAgents)}
                      className="card kb-p-12px-14px-cur-pointer-userselect"
                      style={{ border: selected ? '2px solid var(--primary)' : '1.5px solid var(--border)', opacity: selected ? 1 : 0.55 }}
                    >
                      <div className="kb-flex-items-start-gap8">
                        <div className="kb-h20-r4-flexshrink0" style={{ width: 20, background: selected ? 'var(--primary)' : 'var(--bg-secondary)', border: selected ? 'none' : '1.5px solid var(--border)' }}>
                          {selected && <PhosphorIcon className="bi bi-check kb-c-fff" style={{ fontSize: 12 }} />}
                        </div>
                        <div className="kb-fs13-fw600">{a.name}</div>
                      </div>
                      <p className="kb-fs12-c-text-secondary-m-0-0-8px">{a.description}</p>
                      {a.enabledTools.length > 0 && (
                        <div className="kb-flex-gap4-wrap">
                          {a.enabledTools.map(t => (
                            <span className="kb-p-2px-6px" key={t} style={{ fontSize: 10, background: 'rgba(99,102,241,0.1)', color: 'var(--primary)', borderRadius: 8, fontWeight: 600 }}>
                              <PhosphorIcon className={`bi ${TOOL_ICON[t] ?? 'bi-gear'} kb-mr3`} />{t}
                            </span>
                          ))}
                        </div>
                      )}
                      <details onClick={e => e.stopPropagation()}>
                        <summary className="kb-fs11-c-primary-cur-pointer">View instructions</summary>
                        <pre className="kb-fs11-lh1_5-m-6px-0-0">{a.instructions}</pre>
                      </details>
                    </div>
                  )
                })}
              </div>
            </section>
          )}

          {/* Skills */}
          {kit.skills.length > 0 && (
            <section>
              <div className="kb-flex-items-center-gap8">
                <h3 className="kb-fs12-fw700-c-text-secondary">
                  <PhosphorIcon className="bi bi-lightning-charge kb-mr5" />Skills
                </h3>
                <span style={{ fontSize: 11, color: 'var(--text-muted)' }}>{selectedSkills.size} of {kit.skills.length} selected</span>
              </div>
              <div className="kb-grid-cols-repeat-auto-fi-gap10">
                {kit.skills.map(s => {
                  const selected = selectedSkills.has(s.name)
                  return (
                    <div
                      key={s.name}
                      onClick={() => toggle(selectedSkills, s.name, setSelectedSkills)}
                      className="card kb-p-12px-14px-cur-pointer-userselect"
                      style={{ border: selected ? '2px solid var(--primary)' : '1.5px solid var(--border)', opacity: selected ? 1 : 0.55 }}
                    >
                      <div className="kb-flex-items-start-gap8">
                        <div className="kb-h20-r4-flexshrink0" style={{ width: 20, background: selected ? 'var(--primary)' : 'var(--bg-secondary)', border: selected ? 'none' : '1.5px solid var(--border)' }}>
                          {selected && <PhosphorIcon className="bi bi-check kb-c-fff" style={{ fontSize: 12 }} />}
                        </div>
                        <div className="kb-flex1">
                          <div className="kb-fs13-fw600-mb3">{s.name}</div>
                          <span className="kb-p-1px-6px" style={{ fontSize: 10, background: 'var(--bg-secondary)', borderRadius: 8, color: 'var(--text-muted)' }}>
                            <PhosphorIcon className={`bi ${SKILL_CAT_ICON[s.category] ?? 'bi-stars'} kb-mr3`} />{s.category}
                          </span>
                        </div>
                      </div>
                      <p className="kb-fs12-c-text-secondary-m-0-0-6px">{s.description}</p>
                      {s.tags.length > 0 && (
                        <div className="kb-flex-wrap-gap4">
                          {s.tags.map(t => <span className="kb-p-1px-5px" key={t} style={{ fontSize: 10, background: 'var(--bg-secondary)', border: '1px solid var(--border)', borderRadius: 8, color: 'var(--text-muted)' }}>#{t}</span>)}
                        </div>
                      )}
                      <details onClick={e => e.stopPropagation()}>
                        <summary className="kb-fs11-c-primary-cur-pointer">View instruction</summary>
                        <pre className="kb-fs11-lh1_5-m-6px-0-0">{s.instruction}</pre>
                      </details>
                    </div>
                  )
                })}
              </div>
            </section>
          )}

          {/* Footer actions */}
          <div className="kb-flex-items-center-justify-between">
            <div className="kb-flex-gap8">
              <button className="btn btn-secondary" style={{ fontSize: 13 }} onClick={() => setStep(1)}>
                <PhosphorIcon className="bi bi-arrow-left" />Back
              </button>
              <button className="btn btn-secondary" style={{ fontSize: 13 }} onClick={() => downloadMd(description, kit, selectedPersonas, selectedAgents, selectedSkills)} disabled={selectedCount === 0}>
                <PhosphorIcon className="bi bi-download" />Download .md
              </button>
            </div>
            <button
              className="btn btn-primary kb-h38-minw200"
              style={{ fontSize: 14 }}
              onClick={handleCreate}
              disabled={creating || selectedCount === 0}
            >
              {creating
                ? <><div className="spinner" />Creating…</>
                : <><PhosphorIcon className="bi bi-cloud-upload" />Create Selected ({selectedCount})<PhosphorIcon className="bi bi-arrow-right kb-ml4" /></>
              }
            </button>
          </div>
        </div>
      )}

      {/* ── STEP 3: Created ── */}
      {step === 3 && summary && kit && (
        <div className="kb-flex-column-gap16">

          {/* Success banner */}
          <div className="kb-p-20px-24px-bg-rgba-34-197-94-bd-1">
            <div className="kb-fs32-mb8">
              <PhosphorIcon className="bi bi-check-circle-fill kb-c-22c55e" />
            </div>
            <div className="kb-fs16-fw700-mb4">Workspace kit created!</div>
            <div className="kb-fs13-c-text-secondary">
              {summary.personas} persona{summary.personas !== 1 ? 's' : ''}, {summary.agents} agent{summary.agents !== 1 ? 's' : ''}, and {summary.skills} skill{summary.skills !== 1 ? 's' : ''} added to your library.
            </div>
          </div>

          {/* Links to library sections */}
          <div className="kb-grid-cols-repeat-3-1fr-gap12">
            {summary.personas > 0 && (
              <Link to="/personas" style={{ textDecoration: 'none' }}>
                <div className="card kb-p-16px-18px-text-center-cur-pointe">
                  <PhosphorIcon className="bi bi-person-badge kb-c-primary-mb6" style={{ fontSize: 22, display: 'block' }} />
                  <div className="kb-fs13-fw600-mb2">{summary.personas} Persona{summary.personas !== 1 ? 's' : ''}</div>
                  <div className="kb-fs11-c-primary">View in Personas →</div>
                </div>
              </Link>
            )}
            {summary.agents > 0 && (
              <Link to="/agents" style={{ textDecoration: 'none' }}>
                <div className="card kb-p-16px-18px-text-center-cur-pointe-2">
                  <PhosphorIcon className="bi bi-robot kb-c-primary-mb6" style={{ fontSize: 22, display: 'block' }} />
                  <div className="kb-fs13-fw600-mb2">{summary.agents} Agent{summary.agents !== 1 ? 's' : ''}</div>
                  <div className="kb-fs11-c-primary">View in Agents →</div>
                </div>
              </Link>
            )}
            {summary.skills > 0 && (
              <Link to="/skills" style={{ textDecoration: 'none' }}>
                <div className="card kb-p-16px-18px-text-center-cur-pointe-2">
                  <PhosphorIcon className="bi bi-lightning-charge kb-c-primary-mb6" style={{ fontSize: 22, display: 'block' }} />
                  <div className="kb-fs13-fw600-mb2">{summary.skills} Skill{summary.skills !== 1 ? 's' : ''}</div>
                  <div className="kb-fs11-c-primary">View in Skills →</div>
                </div>
              </Link>
            )}
          </div>

          {/* Bottom actions */}
          <div className="kb-flex-gap8-justify-center">
            <button className="btn btn-secondary" style={{ fontSize: 13 }} onClick={() => downloadMd(description, kit, selectedPersonas, selectedAgents, selectedSkills)}>
              <PhosphorIcon className="bi bi-download" />Download .md
            </button>
            <button className="btn btn-primary" style={{ fontSize: 13 }} onClick={() => { setStep(1); setKit(null); setDescription(''); setSummary(null) }}>
              <PhosphorIcon className="bi bi-plus" />Build Another
            </button>
          </div>
        </div>
      )}
    </div>
  )
}
