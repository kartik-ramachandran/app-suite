import PhosphorIcon from '../components/PhosphorIcon'
import { useState, useLayoutEffect, useRef, useMemo } from 'react'
import { useLayoutControls } from '../components/layoutContext'
import { AgentStage, useFieldView, bubble } from '../gamefield'
import type { FieldModel } from '../gamefield'
import PromptPicker from '../components/PromptPicker'
import ExportButtons from '../components/ExportButtons'
import { consumeCosmosHandoff } from '../utils/cosmosHandoff'
import { apiFetch } from '../services/api'
import '../App.css'
import './ContentStudio.css'

type Phase = 'idle' | 'search' | 'research' | 'outline' | 'writing' | 'done' | 'error'

interface SavedArticle { id: string; topic: string; content: string; wordCount: number; savedAt: string }

function loadSaved(): SavedArticle[] {
  try { return JSON.parse(localStorage.getItem('saved_articles') ?? '[]') } catch { return [] }
}

function persistSaved(articles: SavedArticle[]) {
  localStorage.setItem('saved_articles', JSON.stringify(articles))
}

// Gamefield: the article passes down a four-desk line, editor in the corner.
const DESK_ORDER: { id: Phase; name: string; role: string }[] = [
  { id: 'search', name: 'Search', role: 'finds the sources' },
  { id: 'research', name: 'Research', role: 'reads and notes' },
  { id: 'outline', name: 'Outline', role: 'shapes the piece' },
  { id: 'writing', name: 'Writer', role: 'drafts the article' },
]

export default function ContentStudio() {
  const { setBreadcrumbs } = useLayoutControls()
  const { stageProps } = useFieldView('content-studio')
  useLayoutEffect(() => {
    setBreadcrumbs([{ label: 'Content Studio' }])
    return () => setBreadcrumbs([])
  }, [setBreadcrumbs])

  // Prefill from a pending Cosmos handoff (AI-routed from the knowledge graph), consumed once.
  const [topic, setTopic] = useState(() => consumeCosmosHandoff('/content-studio')?.input ?? '')
  const [phase, setPhase] = useState<Phase>('idle')
  const [finalContent, setFinalContent] = useState('')
  const [currentPhaseLabel, setCurrentPhaseLabel] = useState('')
  const [copied, setCopied] = useState(false)
  const [savedMsg, setSavedMsg] = useState('')
  const [errorMsg, setErrorMsg] = useState('')
  const [savedArticles, setSavedArticles] = useState<SavedArticle[]>(loadSaved)
  const [selectedArticle, setSelectedArticle] = useState<SavedArticle | null>(null)
  const abortRef = useRef<AbortController | null>(null)
  const exportRef = useRef<HTMLDivElement>(null)


  const PHASE_LABELS: Record<string, string> = {
    search: 'Researching the web…',
    research: 'Extracting key points…',
    outline: 'Building outline…',
    writing: 'Writing article…',
  }

  const handleGenerate = async () => {
    if (!topic.trim()) return
    abortRef.current?.abort()
    const ctrl = new AbortController()
    abortRef.current = ctrl

    setPhase('search')
    setCurrentPhaseLabel(PHASE_LABELS['search'])
    setFinalContent('')
    setErrorMsg('')
    setSavedMsg('')
    setSelectedArticle(null)

    try {
      const resp = await apiFetch('/content/generate', {
        method: 'POST',
        headers: { 'Content-Type': 'application/json' },
        body: JSON.stringify({ topic, contentType: 'article', tone: 'professional', targetLength: 800, includeWebSearch: true }),
        signal: ctrl.signal
      })

      if (!resp.ok || !resp.body) { setPhase('error'); setErrorMsg('Failed to start generation'); return }

      const reader = resp.body.getReader()
      const decoder = new TextDecoder()
      let buf = ''
      let writingContent = ''

      while (true) {
        const { done, value } = await reader.read()
        if (done) break
        buf += decoder.decode(value, { stream: true })
        const lines = buf.split('\n')
        buf = lines.pop() || ''

        for (const line of lines) {
          if (!line.startsWith('data: ')) continue
          try {
            const data = JSON.parse(line.slice(6))
            if (data.type === 'error') { setPhase('error'); setErrorMsg(data.content); return }
            if (data.type === 'done') { setPhase('done'); setFinalContent(writingContent); return }
            if (data.type === 'writing') {
              writingContent += data.content
              setFinalContent(writingContent)
              setPhase('writing')
              setCurrentPhaseLabel(PHASE_LABELS['writing'])
            } else {
              setPhase(data.type as Phase)
              setCurrentPhaseLabel(PHASE_LABELS[data.type] ?? data.type)
            }
          } catch { /* skip */ }
        }
      }
    } catch (e) {
      if ((e as Error).name !== 'AbortError') {
        setPhase('error')
        setErrorMsg('Generation failed. Please try again.')
      }
    }
  }

  const handleStop = () => { abortRef.current?.abort(); setPhase('idle') }

  const copyContent = async () => {
    await navigator.clipboard.writeText(finalContent)
    setCopied(true)
    setTimeout(() => setCopied(false), 2000)
  }

  const saveArticle = () => {
    const article: SavedArticle = {
      id: Date.now().toString(),
      topic: topic.slice(0, 60),
      content: finalContent,
      wordCount: finalContent.split(/\s+/).length,
      savedAt: new Date().toLocaleDateString()
    }
    const updated = [article, ...savedArticles]
    setSavedArticles(updated)
    persistSaved(updated)
    setSavedMsg('Saved!')
    setTimeout(() => setSavedMsg(''), 2000)
  }

  const deleteArticle = (id: string) => {
    const updated = savedArticles.filter(a => a.id !== id)
    setSavedArticles(updated)
    persistSaved(updated)
    if (selectedArticle?.id === id) setSelectedArticle(null)
  }

  const isRunning = phase !== 'idle' && phase !== 'done' && phase !== 'error'

  const field = useMemo<FieldModel>(() => {
    const order = DESK_ORDER.map(d => d.id)
    const at = order.indexOf(phase)
    const finished = phase === 'done'

    const desks = DESK_ORDER.map((d, i) => ({
      id: d.id,
      name: d.name,
      role: d.role,
      status: (finished || (at >= 0 && i < at) ? 'done'
        : at === i ? 'working'
        : phase === 'error' && at < 0 ? 'idle'
        : 'idle') as 'done' | 'working' | 'idle',
      detail: at === i ? (currentPhaseLabel || 'Working…') : undefined,
    }))

    return {
      title: 'Content Studio',
      subtitle: topic ? bubble(topic, 70) : 'Give it a keyword to work on.',
      running: phase !== 'idle' && phase !== 'done' && phase !== 'error',
      agents: [
        ...desks,
        {
          id: 'editor',
          name: 'Editor',
          role: finalContent ? `${finalContent.split(/\s+/).length} words` : 'signs it off',
          status: (errorMsg ? 'failed' : finished ? 'done' : phase === 'idle' ? 'idle' : 'blocked') as 'failed' | 'done' | 'idle' | 'blocked',
          detail: errorMsg || (finished ? 'Article ready.' : phase === 'idle' ? undefined : 'Waiting on the line.'),
          output: finalContent || undefined,
          boss: true,
        },
      ],
      messages: desks.filter(d => d.status === 'done').map(d => ({ id: `hand-${d.id}`, from: d.id, to: 'editor' })),
      events: [
        ...(currentPhaseLabel ? [{ id: 'phase', text: currentPhaseLabel, tone: 'info' as const }] : []),
        ...(finished ? [{ id: 'done', text: 'Draft finished and on the editor desk.', tone: 'good' as const }] : []),
        ...(errorMsg ? [{ id: 'err', text: errorMsg, tone: 'bad' as const }] : []),
      ],
    }
  }, [phase, currentPhaseLabel, finalContent, errorMsg, topic])

  return (
    <div className="cstudio-grid">

      {/* Main content area */}
      <div className="cstudio-stack">

        {/* Header */}
        <div>
          <h1 className="cstudio-heading">Content Studio</h1>
          <p className="cstudio-text">
            Generate long-form SEO articles powered by AI research and publish them anywhere via webhook.
          </p>
        </div>

        <AgentStage
          {...stageProps}
          model={field}
          actions={phase !== 'idle' && phase !== 'done' && phase !== 'error'
            ? [{ id: 'stop', label: 'Stop', icon: 'bi-stop-circle', tone: 'danger', onClick: handleStop }]
            : [{ id: 'run', label: 'Write article', icon: 'bi-play-fill', tone: 'primary', disabled: !topic.trim(), onClick: handleGenerate }]}
        />

        {/* Input card */}
        <div className="card cstudio-card">
          <div className="cstudio-row">
            <label className="cstudio-label">KEYWORD OR TOPIC</label>
            <PromptPicker onSelect={p => setTopic(p.content)} />
          </div>
          <div className="cstudio-row-2">
            <input
              className="form-input cstudio-field"
              placeholder="e.g. best AI tools for content marketing 2025"
              value={topic}
              onChange={e => setTopic(e.target.value)}
              onKeyDown={e => e.key === 'Enter' && handleGenerate()}
              disabled={isRunning}
            />
            {isRunning ? (
              <button className="btn btn-secondary cstudio-button" onClick={handleStop}>
                <PhosphorIcon className="bi bi-stop-fill cstudio-icon" />Stop
              </button>
            ) : (
              <button className="btn btn-primary cstudio-button" onClick={handleGenerate} disabled={!topic.trim()}>
                Generate
              </button>
            )}
          </div>
          {isRunning && (
            <div className="cstudio-row-3">
              <div className="spinner cstudio-block" />
              {currentPhaseLabel}
            </div>
          )}
        </div>

        {/* Error */}
        {phase === 'error' && (
          <div className="cstudio-note">
            <PhosphorIcon className="bi bi-exclamation-circle cstudio-icon" />{errorMsg}
          </div>
        )}

        {/* Generated article or selected saved article */}
        {selectedArticle ? (
          <div className="card cstudio-card-2">
            <div className="cstudio-row-4">
              <div>
                <h3 className="cstudio-heading-2">{selectedArticle.topic}</h3>
                <span className="cstudio-note-2">~{selectedArticle.wordCount} words · {selectedArticle.savedAt}</span>
              </div>
              <button className="btn btn-secondary cstudio-button-2" onClick={() => setSelectedArticle(null)}>
                <PhosphorIcon className="bi bi-x cstudio-icon-2" />Close
              </button>
            </div>
            <div className="cstudio-note-3">
              {selectedArticle.content}
            </div>
          </div>
        ) : (phase === 'writing' || phase === 'done') && finalContent ? (
          <div className="card cstudio-card-2">
            <div className="cstudio-row-4">
              <div>
                <h3 className="cstudio-heading-2">
                  Article
                  {phase === 'writing' && <span className="cstudio-note-4">Writing…</span>}
                </h3>
                {phase === 'done' && <span className="cstudio-note-2">~{finalContent.split(/\s+/).length} words</span>}
              </div>
              {phase === 'done' && (
                <div className="cstudio-row-5">
                  <button className="btn btn-secondary cstudio-button-2" onClick={copyContent}>
                    <PhosphorIcon className={`bi ${copied ? 'bi-check2' : 'bi-clipboard'} cstudio-icon-2`} />
                    {copied ? 'Copied' : 'Copy'}
                  </button>
                  <button className="btn btn-primary cstudio-button-2" onClick={saveArticle}>
                    <PhosphorIcon className="bi bi-bookmark cstudio-icon-2" />
                    {savedMsg || 'Save'}
                  </button>
                </div>
              )}
            </div>
            <div className="cstudio-row-6">
              <ExportButtons
                title={topic || 'Content Studio'}
                filenameBase="content-studio"
                subtitle="GenPrompt Content Studio"
                getBodyHtml={() => exportRef.current?.innerHTML}
                size="sm"
              />
            </div>
            <div ref={exportRef} data-visualize className="cstudio-note-5">
              {finalContent}
              {phase === 'writing' && <span className="cstudio-note-6">|</span>}
            </div>
          </div>
        ) : null}
      </div>

      {/* Saved Articles panel */}
      <div className="cstudio-stack-2">
        <div className="cstudio-block-2">
          <h4 className="cstudio-heading-3">SAVED ARTICLES</h4>
        </div>
        {savedArticles.length === 0 ? (
          <div className="cstudio-stack-3">
            <PhosphorIcon className="bi bi-file-earmark-text cstudio-icon-3" />
            <p className="cstudio-text-2">
              No saved articles yet.<br />Generate one and click Save.
            </p>
          </div>
        ) : (
          <div className="cstudio-stack-4">
            {savedArticles.map(a => (
              <div
                key={a.id}
                onClick={() => setSelectedArticle(a)}
                style={{
                  padding: '10px 12px', borderRadius: 8, cursor: 'pointer',
                  border: `1.5px solid ${selectedArticle?.id === a.id ? 'var(--primary)' : 'transparent'}`,
                  background: selectedArticle?.id === a.id ? 'var(--bg-secondary)' : 'transparent',
                  transition: 'background 0.15s'
                }}
              >
                <p className="cstudio-text-3">{a.topic}</p>
                <div className="cstudio-row-7">
                  <span className="cstudio-note-7">~{a.wordCount}w · {a.savedAt}</span>
                  <button
                    onClick={e => { e.stopPropagation(); deleteArticle(a.id) }}
                    className="cstudio-button-3"
                  >
                    <PhosphorIcon className="bi bi-trash" />
                  </button>
                </div>
              </div>
            ))}
          </div>
        )}
      </div>
    </div>
  )
}
