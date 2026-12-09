import { Fragment, useEffect, useMemo, useRef, useState } from 'react'
import { useLocation, useNavigate, useParams } from 'react-router-dom'
import { recordingsApi, mediaUrl, clock, fileSize, download, type Capabilities, type Recording, type Segment } from '../capture/recordingsApi'
import {
  ArrowLeftIcon, ArrowsClockwiseIcon, ChatCircleIcon, ChatsIcon, CheckCircleIcon, ClipboardTextIcon, CopyIcon, DownloadSimpleIcon,
  EyeIcon, FileHtmlIcon, FileVideoIcon, GaugeIcon, LightningIcon, ListBulletsIcon, MagnifyingGlassIcon, PaperPlaneRightIcon,
  PencilSimpleIcon, ScissorsIcon, SparkleIcon, TrashIcon, WarningIcon, XIcon,
} from '../capture/icons'
import ConfirmDialog from '../components/ConfirmDialog'
import '../capture/capture.css'

type Panel = 'summary' | 'transcript' | 'ask' | 'comments'
const SPEEDS = [0.75, 1, 1.25, 1.5, 1.75, 2]
const TIME_RE = /\[(\d{1,2}:\d{2}(?::\d{2})?)\]/g
const toSeconds = (t: string) => t.split(':').map(Number).reduce((a, n) => a * 60 + n, 0)

export default function RecordingView() {
  const { id = '' } = useParams()
  const navigate = useNavigate()
  const location = useLocation()
  const fresh = !!(location.state as { fresh?: boolean } | null)?.fresh
  const [rec, setRec] = useState<Recording | null>(null)
  const [caps, setCaps] = useState<Capabilities | null>(null)
  const [error, setError] = useState('')
  const [panel, setPanel] = useState<Panel>('summary')
  const [now, setNow] = useState(0)
  const [speed, setSpeed] = useState(() => Number(localStorage.getItem('signal.player.speed')) || 1)
  const [busy, setBusy] = useState<'' | 'transcript' | 'insights' | 'mp4' | 'page' | 'analyse'>('')
  const [editingTitle, setEditingTitle] = useState(false)
  const [titleDraft, setTitleDraft] = useState('')
  const [notesDraft, setNotesDraft] = useState<string | null>(null)
  const [find, setFind] = useState('')
  const [question, setQuestion] = useState('')
  const [qa, setQa] = useState<{ q: string; a: string; error?: boolean }[]>([])
  const [asking, setAsking] = useState(false)
  const [comment, setComment] = useState('')
  const [trimming, setTrimming] = useState(false)
  const [trim, setTrim] = useState<{ start: number; end: number }>({ start: 0, end: 0 })
  const [confirmDelete, setConfirmDelete] = useState(false)
  const [toast, setToast] = useState('')
  const video = useRef<HTMLVideoElement>(null)
  const autoStarted = useRef(false)
  const activeSeg = useRef<HTMLDivElement>(null)

  const flash = (msg: string) => { setToast(msg); setTimeout(() => setToast(''), 3500) }

  useEffect(() => {
    let gone = false
    recordingsApi.get(id).then(r => {
      if (gone) return
      setRec(r)
      if (r.kind === 'video') recordingsApi.view(id)
    }).catch(e => setError(e.message))
    recordingsApi.capabilities().then(c => { if (!gone) setCaps(c) }).catch(() => {})
    return () => { gone = true }
  }, [id])

  // A new recording writes its transcript and summary straight away.
  useEffect(() => {
    if (!rec || !caps || autoStarted.current) return
    autoStarted.current = true
    if (fresh && rec.kind === 'video' && rec.transcriptStatus === 'none' && caps.transcription) makeTranscript()
  }, [rec, caps]) // eslint-disable-line react-hooks/exhaustive-deps

  useEffect(() => { if (video.current) video.current.playbackRate = speed }, [speed, rec?.id])

  const start = rec?.trimStart ?? 0
  const end = rec ? (rec.trimEnd ?? rec.durationSeconds) : 0
  const length = Math.max(0, end - start)
  const segments = rec?.segments ?? []
  const chapters = rec?.insights.chapters ?? []

  const currentSeg = useMemo(() => {
    let cur: Segment | null = null
    for (const s of segments) { if (s.start <= now + 0.2) cur = s; else break }
    return cur
  }, [segments, now])

  useEffect(() => {
    if (panel === 'transcript' && !find) activeSeg.current?.scrollIntoView({ block: 'nearest', behavior: 'smooth' })
  }, [currentSeg, panel, find])

  const seek = (t: number, play = true) => {
    const v = video.current
    if (!v) return
    v.currentTime = Math.min(Math.max(t, start), end || t)
    if (play) v.play().catch(() => {})
  }

  const makeTranscript = async () => {
    setBusy('transcript'); setError('')
    setRec(r => r && { ...r, transcriptStatus: 'working' })
    try { const r = await recordingsApi.transcribe(id); setRec(r); setPanel('summary') }
    catch (e) { setError((e as Error).message); recordingsApi.get(id).then(setRec).catch(() => {}) }
    finally { setBusy('') }
  }

  const makeInsights = async () => {
    setBusy('insights'); setError('')
    try { setRec(await recordingsApi.insights(id)) }
    catch (e) { setError((e as Error).message) }
    finally { setBusy('') }
  }

  const ask = async () => {
    const q = question.trim()
    if (!q) return
    setAsking(true); setQuestion('')
    try { const { answer } = await recordingsApi.ask(id, q); setQa(list => [...list, { q, a: answer }]) }
    catch (e) { setQa(list => [...list, { q, a: (e as Error).message, error: true }]) }
    finally { setAsking(false) }
  }

  const addComment = async () => {
    const text = comment.trim()
    if (!text) return
    try { setRec(await recordingsApi.addComment(id, video.current?.currentTime ?? 0, text)); setComment('') }
    catch (e) { setError((e as Error).message) }
  }

  const saveTitle = async () => {
    setEditingTitle(false)
    const t = titleDraft.trim()
    if (!rec || !t || t === rec.title) return
    try { setRec(await recordingsApi.update(id, { title: t })) } catch (e) { setError((e as Error).message) }
  }

  const saveNotes = async () => {
    if (notesDraft === null || !rec) return
    const n = notesDraft
    setNotesDraft(null)
    if ((rec.notes ?? '') === n) return
    try { setRec(await recordingsApi.update(id, { notes: n })) } catch (e) { setError((e as Error).message) }
  }

  const beginTrim = () => {
    if (!rec) return
    setTrim({ start: rec.trimStart ?? 0, end: rec.trimEnd ?? rec.durationSeconds })
    setTrimming(true)
  }
  const saveTrim = async () => {
    try {
      const full = trim.start <= 0.05 && rec && trim.end >= rec.durationSeconds - 0.05
      setRec(await recordingsApi.update(id, full ? { clearTrim: true } : { trimStart: trim.start, trimEnd: trim.end }))
      setTrimming(false)
      flash('Trimmed. The original is kept — you can undo this any time.')
    } catch (e) { setError((e as Error).message) }
  }

  const exportMp4 = async () => {
    setBusy('mp4'); setError('')
    try { await recordingsApi.prepareMp4(id); download(mediaUrl(id, 'export/mp4')); flash('MP4 saved to your saved-files folder.') }
    catch (e) { setError((e as Error).message) }
    finally { setBusy('') }
  }
  const exportPage = async () => {
    setBusy('page'); setError('')
    try {
      if (caps?.mp4 && rec?.kind === 'video') await recordingsApi.prepareMp4(id)
      download(mediaUrl(id, 'export/page'))
      flash('Share page saved. Anyone can open it in a browser — attach it to an email or put it in a shared folder.')
    } catch (e) { setError((e as Error).message) }
    finally { setBusy('') }
  }
  const openInSignal = async () => {
    setBusy('analyse')
    try { const { sessionId } = await recordingsApi.analyse(id); navigate(`/interaction-intelligence?session=${sessionId}`) }
    catch (e) { setError((e as Error).message); setBusy('') }
  }
  const copyTranscript = async () => {
    const text = segments.map(s => `[${clock(s.start - start)}] ${s.text}`).join('\n')
    try { await navigator.clipboard.writeText(text); flash('Transcript copied.') } catch { flash('Copying isn\'t allowed here.') }
  }
  const copySummary = async () => {
    if (!rec) return
    const i = rec.insights
    const text = [rec.title, '', i.summary ?? '', '',
      ...(i.chapters?.length ? ['Chapters', ...i.chapters.map(c => `${clock(c.at - start)} ${c.title}`), ''] : []),
      ...(i.actionItems?.length ? ['Action items', ...i.actionItems.map(a => `• ${a}`)] : [])].join('\n').trim()
    try { await navigator.clipboard.writeText(text); flash('Summary copied — paste it into an email or chat.') } catch { flash('Copying isn\'t allowed here.') }
  }
  const remove = async () => {
    setConfirmDelete(false)
    try { await recordingsApi.remove(id); navigate('/recordings') } catch (e) { setError((e as Error).message) }
  }

  /** Text with [m:ss] turned into buttons that jump the video. */
  const withTimes = (text: string) => {
    const parts: React.ReactNode[] = []
    let last = 0
    for (const m of text.matchAll(TIME_RE)) {
      parts.push(text.slice(last, m.index))
      const t = toSeconds(m[1])
      parts.push(<button key={m.index} className="rv-time" onClick={() => seek(t)}>{clock(Math.max(0, t - start))}</button>)
      last = (m.index ?? 0) + m[0].length
    }
    parts.push(text.slice(last))
    return parts
  }

  if (error && !rec) return (
    <div className="rec-page"><div className="rec-empty"><WarningIcon size={32} /><p><b>{error}</b></p>
      <button className="rec-secondary" onClick={() => navigate('/recordings')}><ArrowLeftIcon size={16} /> Back to the library</button></div></div>
  )
  if (!rec) return <div className="rec-page"><div className="rv-skeleton" /></div>

  const isVideo = rec.kind === 'video'
  const status = rec.transcriptStatus
  const matches = find.trim() ? segments.filter(s => s.text.toLowerCase().includes(find.trim().toLowerCase())) : segments
  const pct = (t: number) => `${length > 0 ? Math.min(100, Math.max(0, ((t - start) / length) * 100)) : 0}%`

  return (
    <div className="rec-page rv-page">
      <div className="rv-top">
        <button className="rec-secondary ghost" onClick={() => navigate('/recordings')}><ArrowLeftIcon size={16} /> Library</button>
        <div className="rv-title">
          {editingTitle ? (
            <input className="rec-input rv-title-input" autoFocus value={titleDraft} onChange={e => setTitleDraft(e.target.value)}
              onBlur={saveTitle} onKeyDown={e => { if (e.key === 'Enter') saveTitle(); if (e.key === 'Escape') setEditingTitle(false) }} aria-label="Title" />
          ) : (
            <h1 onClick={() => { setTitleDraft(rec.title); setEditingTitle(true) }} title="Click to rename">{rec.title} <PencilSimpleIcon size={16} /></h1>
          )}
          <p className="rv-meta">
            {new Date(rec.createdAt).toLocaleString(undefined, { day: 'numeric', month: 'long', hour: '2-digit', minute: '2-digit' })}
            {isVideo && <> · {clock(length)}{rec.trimStart != null || rec.trimEnd != null ? ' (trimmed)' : ''}</>}
            {' · '}{fileSize(rec.sizeBytes)}
            {isVideo && <> · <EyeIcon size={13} /> {rec.views}</>}
          </p>
        </div>
        <div className="rv-actions">
          {isVideo && <button className="rec-secondary" onClick={exportMp4} disabled={!!busy || !caps?.mp4} title={caps?.mp4 ? 'An MP4 that plays everywhere' : 'Needs ffmpeg'}><FileVideoIcon size={16} /> {busy === 'mp4' ? 'Making MP4…' : 'MP4'}</button>}
          <button className="rec-secondary" onClick={exportPage} disabled={!!busy} title="One file with the video, summary and transcript, for anyone to open"><FileHtmlIcon size={16} /> {busy === 'page' ? 'Preparing…' : 'Share page'}</button>
          <button className="rec-secondary" onClick={() => download(mediaUrl(id, 'download'))} title="The original file"><DownloadSimpleIcon size={16} /> Original</button>
          <button className="rec-secondary danger" onClick={() => setConfirmDelete(true)} title="Delete"><TrashIcon size={16} /></button>
        </div>
      </div>

      {error && <p className="rec-error" role="alert">{error}</p>}
      {toast && <p className="rv-toast" role="status"><CheckCircleIcon size={16} weight="fill" /> {toast}</p>}

      <div className={`rv-layout${isVideo ? '' : ' shot'}`}>
        <div className="rv-main">
          <div className="rv-player">
            {isVideo ? (
              <video ref={video} src={mediaUrl(id, 'media')} poster={rec.hasPoster ? mediaUrl(id, 'poster') : undefined} controls playsInline preload="metadata"
                onLoadedMetadata={e => { if (start > 0) e.currentTarget.currentTime = start; e.currentTarget.playbackRate = speed }}
                onTimeUpdate={e => {
                  const t = e.currentTarget.currentTime
                  setNow(t)
                  if (rec.trimEnd != null && t >= rec.trimEnd) { e.currentTarget.pause(); e.currentTarget.currentTime = rec.trimEnd }
                  if (t < start - 0.25) e.currentTarget.currentTime = start
                }} />
            ) : (
              <img src={mediaUrl(id, 'media')} alt={rec.title} />
            )}
          </div>

          {isVideo && length > 0 && (
            <div className="rv-timeline" aria-label="Chapters and comments">
              <div className="rv-track" onClick={e => { const r = e.currentTarget.getBoundingClientRect(); seek(start + ((e.clientX - r.left) / r.width) * length) }}>
                {chapters.map((c, i) => <span key={i} className="rv-chapter-mark" style={{ left: pct(c.at) }} title={c.title} />)}
                {(rec.comments ?? []).map(c => <span key={c.id} className="rv-comment-mark" style={{ left: pct(c.at) }} title={c.text} />)}
                <span className="rv-playhead" style={{ left: pct(now) }} />
              </div>
              <div className="rv-player-tools">
                <label className="rv-speed"><GaugeIcon size={15} />
                  <select value={speed} onChange={e => { const v = Number(e.target.value); setSpeed(v); localStorage.setItem('signal.player.speed', String(v)) }} aria-label="Playback speed">
                    {SPEEDS.map(s => <option key={s} value={s}>{s}×</option>)}
                  </select>
                </label>
                <button className="rec-secondary small" onClick={trimming ? () => setTrimming(false) : beginTrim}><ScissorsIcon size={15} /> {trimming ? 'Close trim' : 'Trim'}</button>
                {currentSeg && <span className="rv-caption" aria-live="off">“{currentSeg.text}”</span>}
              </div>
              {trimming && (
                <div className="rv-trim">
                  <span>Keep from <b>{clock(trim.start)}</b> to <b>{clock(trim.end)}</b> ({clock(Math.max(0, trim.end - trim.start))})</span>
                  <button className="rec-secondary small" onClick={() => setTrim(t => ({ ...t, start: Math.min(video.current?.currentTime ?? 0, t.end - 1) }))}>Start here</button>
                  <button className="rec-secondary small" onClick={() => setTrim(t => ({ ...t, end: Math.max(video.current?.currentTime ?? rec.durationSeconds, t.start + 1) }))}>End here</button>
                  <button className="rec-secondary small" onClick={() => setTrim({ start: 0, end: rec.durationSeconds })}>Keep all</button>
                  <button className="rec-primary small" onClick={saveTrim}>Save trim</button>
                  <small>Play to the spot, then press Start here or End here. Nothing is deleted; exports use the trimmed part.</small>
                </div>
              )}
            </div>
          )}

          <div className="rv-notes">
            {notesDraft !== null ? (
              <textarea className="rec-input" autoFocus rows={3} value={notesDraft} onChange={e => setNotesDraft(e.target.value)} onBlur={saveNotes} placeholder="Notes for viewers" />
            ) : (
              <p onClick={() => setNotesDraft(rec.notes ?? '')} className={rec.notes ? '' : 'empty'} title="Click to edit">
                {rec.notes || 'Add notes for viewers…'}
              </p>
            )}
          </div>
        </div>

        <aside className="rv-side">
          {isVideo && (
            <div className="rv-tabs" role="tablist">
              {([['summary', 'Summary', SparkleIcon], ['transcript', 'Transcript', ListBulletsIcon], ['ask', 'Ask', ChatsIcon], ['comments', `Comments${rec.commentCount ? ` ${rec.commentCount}` : ''}`, ChatCircleIcon]] as const).map(([k, label, Icon]) => (
                <button key={k} role="tab" aria-selected={panel === k} className={panel === k ? 'on' : ''} onClick={() => setPanel(k)}><Icon size={15} /> {label}</button>
              ))}
            </div>
          )}

          {isVideo && status !== 'ready' && panel !== 'comments' && (
            <div className={`rv-status ${status}`}>
              {status === 'working' || busy === 'transcript' ? (
                <><span className="rv-spinner" /> <div><b>Writing the transcript…</b><small>{caps?.transcription ? `Using ${caps.transcription}. ` : ''}The summary, chapters and action items follow straight after.</small></div></>
              ) : status === 'failed' ? (
                <><WarningIcon size={20} /> <div><b>The transcript couldn't be made.</b><small>{rec.transcriptError}</small>
                  <button className="rec-secondary small" onClick={makeTranscript} disabled={!caps?.transcription}><ArrowsClockwiseIcon size={14} /> Try again</button></div></>
              ) : caps?.transcription ? (
                <><SparkleIcon size={20} /> <div><b>Get a transcript, summary and chapters</b><small>Using {caps.transcription}.</small>
                  <button className="rec-primary small" onClick={makeTranscript}>Make transcript</button></div></>
              ) : (
                <><WarningIcon size={20} /> <div><b>Transcripts aren't set up on this computer.</b><small>{caps?.transcriptionHelp}</small></div></>
              )}
            </div>
          )}

          {(!isVideo || panel === 'summary') && status === 'ready' && (
            <div className="rv-panel">
              {rec.insights.summary ? (
                <>
                  <p className="rv-summary">{rec.insights.summary}</p>
                  {!!rec.insights.tags?.length && <p className="rv-tags">{rec.insights.tags.map(t => <span key={t}>{t}</span>)}</p>}
                  {!!chapters.length && (<>
                    <h3>Chapters</h3>
                    <ol className="rv-chapters">
                      {chapters.map((c, i) => {
                        const nextAt = chapters[i + 1]?.at ?? end
                        const on = now >= c.at - 0.2 && now < nextAt
                        return <li key={i} className={on ? 'on' : ''}><button onClick={() => seek(c.at)}><span className="rv-time">{clock(c.at - start)}</span> {c.title}</button></li>
                      })}
                    </ol>
                  </>)}
                  {!!rec.insights.actionItems?.length && (<>
                    <h3>Action items</h3>
                    <ul className="rv-actions-list">{rec.insights.actionItems.map((a, i) => <li key={i}><CheckCircleIcon size={15} /> {a}</li>)}</ul>
                  </>)}
                  {!!rec.insights.keyMoments?.length && (<>
                    <h3>Key moments</h3>
                    <ul className="rv-moments">{rec.insights.keyMoments.map((m, i) => <li key={i}><button onClick={() => seek(m.at)}><span className="rv-time">{clock(m.at - start)}</span> {m.label}</button></li>)}</ul>
                  </>)}
                  <div className="rv-row">
                    <button className="rec-secondary small" onClick={copySummary}><ClipboardTextIcon size={14} /> Copy summary</button>
                    <button className="rec-secondary small" onClick={makeInsights} disabled={!!busy}><ArrowsClockwiseIcon size={14} /> {busy === 'insights' ? 'Rewriting…' : 'Rewrite'}</button>
                    <button className="rec-secondary small" onClick={openInSignal} disabled={!!busy} title="Quality, coaching, compliance, sentiment and more"><LightningIcon size={14} /> {busy === 'analyse' ? 'Opening…' : 'Deeper analysis'}</button>
                  </div>
                </>
              ) : (
                <div className="rv-status">
                  <SparkleIcon size={20} />
                  <div><b>The transcript is ready.</b><small>Write the summary, chapters and action items from it.</small>
                    <button className="rec-primary small" onClick={makeInsights} disabled={!!busy}>{busy === 'insights' ? 'Writing…' : 'Write summary'}</button></div>
                </div>
              )}
            </div>
          )}

          {isVideo && panel === 'transcript' && status === 'ready' && (
            <div className="rv-panel">
              <div className="rv-row">
                <div className="rec-search grow"><MagnifyingGlassIcon size={15} /><input type="search" value={find} onChange={e => setFind(e.target.value)} placeholder="Find in transcript" aria-label="Find in transcript" /></div>
                <button className="rec-secondary small" onClick={copyTranscript} title="Copy transcript"><CopyIcon size={14} /></button>
              </div>
              {rec.transcriptEngine && <p className="rv-engine">Transcribed by {rec.transcriptEngine}</p>}
              <div className="rv-transcript">
                {matches.length === 0 && <p className="rec-hint">{find ? 'Not said in this video.' : 'No speech was found in this recording.'}</p>}
                {matches.map((s, i) => {
                  const on = s === currentSeg
                  return (
                    <div key={i} ref={on ? activeSeg : undefined} className={`rv-seg${on ? ' on' : ''}`} onClick={() => seek(s.start)}>
                      <span className="rv-time">{clock(s.start - start)}</span>
                      <span>{find ? highlight(s.text, find) : s.text}</span>
                    </div>
                  )
                })}
              </div>
            </div>
          )}

          {isVideo && panel === 'ask' && status === 'ready' && (
            <div className="rv-panel">
              <div className="rv-qa">
                {qa.length === 0 && <p className="rec-hint">Ask anything about this video — answers point to the moment it was said.</p>}
                {qa.length === 0 && (
                  <div className="rv-suggest">
                    {['What are the next steps?', 'What problem is shown?', 'Who needs to do what?'].map(s => <button key={s} className="rec-chip" onClick={() => setQuestion(s)}>{s}</button>)}
                  </div>
                )}
                {qa.map((x, i) => (
                  <Fragment key={i}>
                    <p className="rv-q">{x.q}</p>
                    <p className={`rv-a${x.error ? ' error' : ''}`}>{x.error ? x.a : withTimes(x.a)}</p>
                  </Fragment>
                ))}
                {asking && <p className="rv-a"><span className="rv-spinner" /> Thinking…</p>}
              </div>
              <form className="rv-ask" onSubmit={e => { e.preventDefault(); ask() }}>
                <input className="rec-input" value={question} onChange={e => setQuestion(e.target.value)} placeholder="Ask this video a question" aria-label="Question" />
                <button className="rec-primary" disabled={asking || !question.trim()} aria-label="Ask"><PaperPlaneRightIcon size={16} /></button>
              </form>
            </div>
          )}

          {isVideo && panel === 'comments' && (
            <div className="rv-panel">
              <form className="rv-ask" onSubmit={e => { e.preventDefault(); addComment() }}>
                <input className="rec-input" value={comment} onChange={e => setComment(e.target.value)} placeholder={`Comment at ${clock(now - start)}`} aria-label="Comment" />
                <button className="rec-primary" disabled={!comment.trim()} aria-label="Add comment"><PaperPlaneRightIcon size={16} /></button>
              </form>
              <div className="rv-comments">
                {(rec.comments ?? []).length === 0 && <p className="rec-hint">Pause on a moment and leave a note there. Comments appear on the timeline and in the share page.</p>}
                {(rec.comments ?? []).map(c => (
                  <div key={c.id} className="rv-comment">
                    <button className="rv-time" onClick={() => seek(c.at)}>{clock(c.at - start)}</button>
                    <span>{c.text}</span>
                    <button className="rv-x" onClick={async () => setRec(await recordingsApi.deleteComment(id, c.id))} aria-label="Delete comment"><XIcon size={13} /></button>
                  </div>
                ))}
              </div>
            </div>
          )}

          {!isVideo && (
            <div className="rv-panel">
              <p className="rec-hint">{rec.width && rec.height ? `${rec.width} × ${rec.height} pixels. ` : ''}Use <b>Original</b> to download it, or drag it from the picture into an email.</p>
            </div>
          )}
        </aside>
      </div>

      <ConfirmDialog
        open={confirmDelete}
        title="Delete this recording?"
        message={`"${rec.title}" and its transcript, summary and comments will be removed from this computer. This can't be undone.`}
        confirmLabel="Delete"
        variant="danger"
        onConfirm={remove}
        onCancel={() => setConfirmDelete(false)}
      />
    </div>
  )
}

function highlight(text: string, word: string) {
  const i = text.toLowerCase().indexOf(word.trim().toLowerCase())
  if (i < 0) return text
  const n = word.trim().length
  return <>{text.slice(0, i)}<mark>{text.slice(i, i + n)}</mark>{text.slice(i + n)}</>
}
