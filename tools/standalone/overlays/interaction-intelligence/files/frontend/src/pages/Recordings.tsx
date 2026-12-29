import { useEffect, useMemo, useRef, useState } from 'react'
import { useNavigate } from 'react-router-dom'
import Recorder from '../capture/Recorder'
import ScreenshotEditor from '../capture/ScreenshotEditor'
import type { RecordingResult } from '../capture/recorderEngine'
import { recordingsApi, mediaUrl, clock, fileSize, type Capabilities, type Recording } from '../capture/recordingsApi'
import {
  ChatCircleIcon, CheckCircleIcon, EyeIcon, FilmStripIcon, ImageIcon, MagnifyingGlassIcon, RowsIcon, SparkleIcon, SquaresFourIcon, TrashIcon, WarningIcon,
} from '../capture/icons'
import ConfirmDialog from '../components/ConfirmDialog'
import '../capture/capture.css'

type Kind = 'all' | 'video' | 'screenshot'
type Sort = 'newest' | 'oldest' | 'name' | 'longest' | 'largest'

function groupName(iso: string) {
  const d = new Date(iso)
  const today = new Date()
  const days = Math.round((+new Date(today.getFullYear(), today.getMonth(), today.getDate()) - +new Date(d.getFullYear(), d.getMonth(), d.getDate())) / 86400000)
  if (days <= 0) return 'Today'
  if (days === 1) return 'Yesterday'
  if (days < 7) return 'This week'
  if (d.getFullYear() === today.getFullYear() && d.getMonth() === today.getMonth()) return 'Earlier this month'
  return d.toLocaleString(undefined, { month: 'long', year: 'numeric' })
}

interface Draft { blob: Blob; url: string; duration: number; width: number; height: number; source: string }

export default function Recordings() {
  const navigate = useNavigate()
  const [items, setItems] = useState<Recording[] | null>(null)
  const [caps, setCaps] = useState<Capabilities | null>(null)
  const [error, setError] = useState('')
  const [draft, setDraft] = useState<Draft | null>(null)
  const [shot, setShot] = useState<Blob | null>(null)
  const [title, setTitle] = useState('')
  const [notes, setNotes] = useState('')
  const [progress, setProgress] = useState<number | null>(null)
  const [query, setQuery] = useState('')
  const [kind, setKind] = useState<Kind>('all')
  const [sort, setSort] = useState<Sort>('newest')
  const [view, setView] = useState<'grid' | 'list'>(() => (localStorage.getItem('signal.library.view') as 'grid' | 'list') || 'grid')
  const [dragging, setDragging] = useState(false)
  const [toDelete, setToDelete] = useState<Recording | null>(null)
  const draftVideo = useRef<HTMLVideoElement>(null)

  const load = () => recordingsApi.list().then(setItems).catch(e => { setError(e.message); setItems([]) })
  useEffect(() => {
    load()
    recordingsApi.capabilities().then(setCaps).catch(() => {})
  }, [])

  const filtered = useMemo(() => {
    const q = query.trim().toLowerCase()
    const list = (items ?? []).filter(r =>
      (kind === 'all' || r.kind === kind) &&
      (!q || `${r.title} ${r.notes ?? ''} ${r.insights.summary ?? ''} ${(r.insights.tags ?? []).join(' ')}`.toLowerCase().includes(q)))
    return [...list].sort((a, b) =>
      sort === 'oldest' ? +new Date(a.createdAt) - +new Date(b.createdAt)
        : sort === 'name' ? a.title.localeCompare(b.title)
          : sort === 'longest' ? b.durationSeconds - a.durationSeconds
            : sort === 'largest' ? b.sizeBytes - a.sizeBytes
              : +new Date(b.createdAt) - +new Date(a.createdAt))
  }, [items, query, kind, sort])

  const groups = useMemo(() => {
    if (sort !== 'newest' && sort !== 'oldest') return [{ name: '', items: filtered }]
    const map = new Map<string, Recording[]>()
    for (const r of filtered) map.set(groupName(r.createdAt), [...(map.get(groupName(r.createdAt)) ?? []), r])
    return [...map.entries()].map(([name, list]) => ({ name, items: list }))
  }, [filtered, sort])

  const counts = useMemo(() => ({
    all: items?.length ?? 0,
    video: items?.filter(r => r.kind === 'video').length ?? 0,
    screenshot: items?.filter(r => r.kind === 'screenshot').length ?? 0,
  }), [items])

  const onRecorded = (r: RecordingResult) => {
    setError('')
    setTitle('')
    setNotes('')
    setDraft({ blob: r.blob, url: URL.createObjectURL(r.blob), duration: r.duration, width: r.width, height: r.height, source: r.mode })
  }

  const discardDraft = () => {
    if (draft) URL.revokeObjectURL(draft.url)
    setDraft(null)
  }

  const saveBlob = async (blob: Blob, meta: { title?: string; notes?: string; source: string; durationSeconds?: number; width?: number; height?: number; fileName?: string }) => {
    setError(''); setProgress(0)
    try {
      const saved = await recordingsApi.upload(blob, meta, f => setProgress(f))
      setProgress(null)
      return saved
    } catch (e) {
      setProgress(null)
      setError((e as Error).message)
      return null
    }
  }

  const saveDraft = async () => {
    if (!draft) return
    const saved = await saveBlob(draft.blob, { title: title.trim() || undefined, notes: notes.trim() || undefined, source: draft.source, durationSeconds: draft.duration, width: draft.width, height: draft.height })
    if (!saved) return
    discardDraft()
    // The watch page writes the transcript and summary as soon as it opens.
    navigate(`/recordings/${saved.id}`, { state: { fresh: true } })
  }

  const upload = async (files: File[]) => {
    const media = files.filter(f => /^(video|audio|image)\//.test(f.type))
    if (!media.length) { setError('Only videos, audio and pictures can go in the library.'); return }
    let last: Recording | null = null
    for (const f of media) {
      last = await saveBlob(f, { title: f.name.replace(/\.[^.]+$/, ''), source: f.type.startsWith('image/') ? 'screenshot' : 'upload', fileName: f.name })
      if (!last) return
    }
    if (media.length === 1 && last) navigate(`/recordings/${last.id}`, { state: { fresh: last.kind === 'video' } })
    else load()
  }

  const remove = async () => {
    const r = toDelete
    setToDelete(null)
    if (!r) return
    try { await recordingsApi.remove(r.id); setItems(list => (list ?? []).filter(x => x.id !== r.id)) }
    catch (e) { setError((e as Error).message) }
  }

  return (
    <div className="rec-page"
      onDragOver={e => { if (!draft && !shot) { e.preventDefault(); setDragging(true) } }}
      onDragLeave={e => { if (e.currentTarget === e.target) setDragging(false) }}
      onDrop={e => { e.preventDefault(); setDragging(false); if (!draft && !shot) upload(Array.from(e.dataTransfer.files)) }}>
      <header className="rec-hero">
        <div>
          <p className="rec-eyebrow">Record &amp; share</p>
          <h1>Show it instead of typing it</h1>
          <p className="rec-lede">Record your screen with your voice and camera, or grab a marked-up screenshot. Every recording gets a transcript, a summary, chapters and action items — and it stays on this computer.</p>
        </div>
        {caps && (
          <ul className="rec-caps" aria-label="What this computer can do">
            <li className={caps.transcription ? 'ok' : 'warn'}>
              {caps.transcription ? <CheckCircleIcon weight="fill" /> : <WarningIcon weight="fill" />}
              {caps.transcription ? <>Transcripts by <b>{caps.transcription}</b></> : <>No transcripts yet</>}
            </li>
            <li className={caps.mp4 ? 'ok' : 'warn'}>
              {caps.mp4 ? <CheckCircleIcon weight="fill" /> : <WarningIcon weight="fill" />}
              {caps.mp4 ? 'MP4 and share-page exports' : 'MP4 export needs ffmpeg'}
            </li>
            {caps.transcriptionHelp && <li className="help">{caps.transcriptionHelp}</li>}
          </ul>
        )}
      </header>

      {draft ? (
        <section className="rec-card rec-review">
          <div className="rec-review-media">
            <video ref={draftVideo} src={draft.url} controls playsInline
              onLoadedMetadata={e => {
                // Fresh recordings have no length until played through once.
                const v = e.currentTarget
                if (!Number.isFinite(v.duration)) { v.currentTime = 1e9; v.ontimeupdate = () => { v.ontimeupdate = null; v.currentTime = 0 } }
              }} />
          </div>
          <div className="rec-review-form">
            <h2>Your recording · {clock(draft.duration)}</h2>
            <label className="rec-label">Title
              <input className="rec-input" value={title} onChange={e => setTitle(e.target.value)} placeholder={caps?.transcription ? 'Leave empty and the AI names it from what you said' : 'e.g. Checkout bug walkthrough'} />
            </label>
            <label className="rec-label">Notes
              <textarea className="rec-input" rows={3} value={notes} onChange={e => setNotes(e.target.value)} placeholder="Anything viewers should know (optional)" />
            </label>
            {progress !== null && (
              <div className="rec-progress" role="progressbar" aria-valuenow={Math.round(progress * 100)} aria-valuemin={0} aria-valuemax={100}>
                <span style={{ width: `${Math.round(progress * 100)}%` }} />
                <em>{progress < 1 ? `Saving… ${Math.round(progress * 100)}%` : 'Preparing it for playback…'}</em>
              </div>
            )}
            <div className="rec-row">
              <button className="rec-secondary" onClick={discardDraft} disabled={progress !== null}>Discard</button>
              <button className="rec-primary" onClick={saveDraft} disabled={progress !== null}>Save and open</button>
            </div>
            <p className="rec-hint">Saved recordings get a transcript, summary and chapters you can share.</p>
          </div>
        </section>
      ) : shot ? (
        <section className="rec-card">
          <ScreenshotEditor blob={shot} saving={progress !== null} onCancel={() => setShot(null)}
            onSave={async (blob, meta) => {
              const saved = await saveBlob(blob, { title: meta.title, notes: meta.notes, source: 'screenshot', width: meta.width, height: meta.height, fileName: 'screenshot.png' })
              if (saved) { setShot(null); setItems(list => [saved, ...(list ?? [])]) }
            }} />
        </section>
      ) : (
        <Recorder onRecorded={onRecorded} onScreenshot={s => setShot(s.blob)} onUpload={upload} busy={progress !== null} />
      )}

      {progress !== null && !draft && !shot && <p className="rec-hint" role="status">Saving… {Math.round(progress * 100)}%</p>}
      {error && <p className="rec-error" role="alert">{error}</p>}

      <section className="rec-library">
        <div className="rec-library-head">
          <h2>Your library</h2>
          <div className="rec-filters">
            <div className="rec-search">
              <MagnifyingGlassIcon size={16} />
              <input type="search" value={query} onChange={e => setQuery(e.target.value)} placeholder="Search titles, notes and summaries" aria-label="Search the library" />
            </div>
            <div className="rec-seg" role="tablist" aria-label="Show">
              {(['all', 'video', 'screenshot'] as Kind[]).map(k => (
                <button key={k} role="tab" aria-selected={kind === k} className={kind === k ? 'on' : ''} onClick={() => setKind(k)}>
                  {k === 'all' ? 'All' : k === 'video' ? 'Videos' : 'Screenshots'} <b>{counts[k]}</b>
                </button>
              ))}
            </div>
            <select className="rec-select" value={sort} onChange={e => setSort(e.target.value as Sort)} aria-label="Sort">
              <option value="newest">Newest first</option>
              <option value="oldest">Oldest first</option>
              <option value="name">Name A–Z</option>
              <option value="longest">Longest</option>
              <option value="largest">Largest files</option>
            </select>
            <div className="rec-seg icons" aria-label="Layout">
              <button className={view === 'grid' ? 'on' : ''} onClick={() => { setView('grid'); localStorage.setItem('signal.library.view', 'grid') }} title="Grid" aria-label="Grid"><SquaresFourIcon size={16} /></button>
              <button className={view === 'list' ? 'on' : ''} onClick={() => { setView('list'); localStorage.setItem('signal.library.view', 'list') }} title="List" aria-label="List"><RowsIcon size={16} /></button>
            </div>
          </div>
        </div>

        {items === null ? (
          <div className="rec-grid">{[0, 1, 2].map(i => <div key={i} className="rec-tile skeleton" />)}</div>
        ) : filtered.length === 0 ? (
          <div className="rec-empty">
            <FilmStripIcon size={36} />
            <p><b>{items.length ? 'Nothing matches that.' : 'No recordings yet.'}</b></p>
            <p>{items.length ? 'Try another word or filter.' : 'Record your first one above — or drop a video or picture anywhere on this page.'}</p>
          </div>
        ) : groups.map(g => (
          <div key={g.name || 'all'} className="rec-group">
            {g.name && <h3 className="rec-group-name">{g.name}<span>{g.items.length}</span></h3>}
            <div className={view === 'grid' ? 'rec-grid' : 'rec-list'}>
              {g.items.map(r => (
                <article key={r.id} className="rec-tile" onClick={() => navigate(`/recordings/${r.id}`)} tabIndex={0}
                  onKeyDown={e => { if (e.key === 'Enter') navigate(`/recordings/${r.id}`) }}>
                  <div className="rec-thumb">
                    {r.hasPoster ? <img src={mediaUrl(r.id, 'poster')} alt="" loading="lazy" /> : <span className="rec-thumb-empty">{r.kind === 'video' ? <FilmStripIcon size={28} /> : <ImageIcon size={28} />}</span>}
                    {r.kind === 'video' ? <span className="rec-badge">{clock((r.trimEnd ?? r.durationSeconds) - (r.trimStart ?? 0))}</span> : <span className="rec-badge"><ImageIcon size={12} /> Screenshot</span>}
                  </div>
                  <div className="rec-tile-body">
                    <h4 title={r.title}>{r.title}</h4>
                    {r.insights.summary && view === 'list' && <p className="rec-tile-summary">{r.insights.summary}</p>}
                    <p className="rec-tile-meta">
                      {new Date(r.createdAt).toLocaleDateString(undefined, { day: 'numeric', month: 'short' })} · {fileSize(r.sizeBytes)}
                      {r.transcriptStatus === 'ready' && <span title="Has a transcript and summary"><SparkleIcon size={13} weight="fill" /></span>}
                      {r.views > 0 && <span title="Times watched"><EyeIcon size={13} /> {r.views}</span>}
                      {r.commentCount > 0 && <span title="Comments"><ChatCircleIcon size={13} /> {r.commentCount}</span>}
                    </p>
                  </div>
                  <button className="rec-tile-delete" onClick={e => { e.stopPropagation(); setToDelete(r) }} title="Delete" aria-label={`Delete ${r.title}`}><TrashIcon size={15} /></button>
                </article>
              ))}
            </div>
          </div>
        ))}
      </section>

      {dragging && <div className="rec-drop">Drop videos or pictures to add them to your library</div>}
      <ConfirmDialog
        open={!!toDelete}
        title="Delete this recording?"
        message={`"${toDelete?.title}" and its transcript, summary and comments will be removed from this computer. This can't be undone.`}
        confirmLabel="Delete"
        variant="danger"
        onConfirm={remove}
        onCancel={() => setToDelete(null)}
      />
    </div>
  )
}
