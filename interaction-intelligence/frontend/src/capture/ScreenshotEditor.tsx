import { useEffect, useRef, useState } from 'react'
import {
  ArrowCounterClockwiseIcon, ArrowUpRightIcon, CopyIcon, CropIcon, DownloadSimpleIcon, EyeSlashIcon,
  HighlighterIcon, PencilIcon, SquareIcon, TextTIcon, TrashIcon, XIcon,
} from './icons'

type Tool = 'arrow' | 'box' | 'highlight' | 'pen' | 'text' | 'blur' | 'crop'
interface Pt { x: number; y: number }
type Shape =
  | { tool: 'arrow' | 'box' | 'highlight' | 'blur'; color: string; a: Pt; b: Pt; width: number }
  | { tool: 'pen'; color: string; points: Pt[]; width: number }
  | { tool: 'text'; color: string; at: Pt; text: string; size: number }

const TOOLS: { key: Tool; label: string; Icon: typeof SquareIcon }[] = [
  { key: 'arrow', label: 'Arrow', Icon: ArrowUpRightIcon },
  { key: 'box', label: 'Box', Icon: SquareIcon },
  { key: 'highlight', label: 'Highlight', Icon: HighlighterIcon },
  { key: 'pen', label: 'Draw', Icon: PencilIcon },
  { key: 'text', label: 'Text', Icon: TextTIcon },
  { key: 'blur', label: 'Hide (blur)', Icon: EyeSlashIcon },
  { key: 'crop', label: 'Crop', Icon: CropIcon },
]
const COLORS = ['#e5484d', '#f5a524', '#126f78', '#3b82f6', '#111827', '#ffffff']

interface Props {
  blob: Blob
  onSave: (blob: Blob, meta: { title: string; notes: string; width: number; height: number }) => void
  onCancel: () => void
  saving?: boolean
}

function norm(a: Pt, b: Pt) {
  return { x: Math.min(a.x, b.x), y: Math.min(a.y, b.y), w: Math.abs(a.x - b.x), h: Math.abs(a.y - b.y) }
}

function drawShape(ctx: CanvasRenderingContext2D, s: Shape, scale: number) {
  ctx.save()
  if (s.tool === 'pen') {
    ctx.strokeStyle = s.color; ctx.lineWidth = s.width * scale; ctx.lineCap = 'round'; ctx.lineJoin = 'round'
    ctx.beginPath()
    s.points.forEach((p, i) => (i ? ctx.lineTo(p.x, p.y) : ctx.moveTo(p.x, p.y)))
    ctx.stroke()
  } else if (s.tool === 'text') {
    ctx.font = `600 ${s.size * scale}px "Open Sans", "Segoe UI", sans-serif`
    ctx.textBaseline = 'top'
    ctx.lineWidth = 4 * scale; ctx.strokeStyle = s.color === '#ffffff' ? 'rgba(0,0,0,.55)' : 'rgba(255,255,255,.85)'
    ctx.strokeText(s.text, s.at.x, s.at.y)
    ctx.fillStyle = s.color; ctx.fillText(s.text, s.at.x, s.at.y)
  } else {
    const r = norm(s.a, s.b)
    if (s.tool === 'box') {
      ctx.strokeStyle = s.color; ctx.lineWidth = s.width * scale
      ctx.beginPath(); ctx.roundRect(r.x, r.y, r.w, r.h, 6 * scale); ctx.stroke()
    } else if (s.tool === 'highlight') {
      ctx.globalCompositeOperation = 'multiply'; ctx.fillStyle = s.color === '#ffffff' ? '#fff59d' : s.color
      ctx.globalAlpha = 0.35; ctx.fillRect(r.x, r.y, r.w, r.h)
    } else if (s.tool === 'blur' && r.w > 2 && r.h > 2) {
      // Pixelate what's under the box so text and faces can't be read.
      const block = Math.max(8, Math.round(Math.min(r.w, r.h) / 10))
      const tmp = document.createElement('canvas')
      tmp.width = Math.max(1, Math.round(r.w / block)); tmp.height = Math.max(1, Math.round(r.h / block))
      const t = tmp.getContext('2d')!
      t.drawImage(ctx.canvas, r.x, r.y, r.w, r.h, 0, 0, tmp.width, tmp.height)
      ctx.imageSmoothingEnabled = false
      ctx.drawImage(tmp, 0, 0, tmp.width, tmp.height, r.x, r.y, r.w, r.h)
    } else if (s.tool === 'arrow') {
      const w = s.width * scale
      const ang = Math.atan2(s.b.y - s.a.y, s.b.x - s.a.x)
      const head = Math.max(14 * scale, w * 4)
      ctx.strokeStyle = s.color; ctx.fillStyle = s.color; ctx.lineWidth = w; ctx.lineCap = 'round'
      ctx.beginPath(); ctx.moveTo(s.a.x, s.a.y)
      ctx.lineTo(s.b.x - Math.cos(ang) * head * 0.6, s.b.y - Math.sin(ang) * head * 0.6); ctx.stroke()
      ctx.beginPath(); ctx.moveTo(s.b.x, s.b.y)
      ctx.lineTo(s.b.x - head * Math.cos(ang - 0.45), s.b.y - head * Math.sin(ang - 0.45))
      ctx.lineTo(s.b.x - head * Math.cos(ang + 0.45), s.b.y - head * Math.sin(ang + 0.45))
      ctx.closePath(); ctx.fill()
    }
  }
  ctx.restore()
}

export default function ScreenshotEditor({ blob, onSave, onCancel, saving }: Props) {
  const canvas = useRef<HTMLCanvasElement>(null)
  const [img, setImg] = useState<HTMLImageElement | null>(null)
  const [crop, setCrop] = useState<{ x: number; y: number; w: number; h: number } | null>(null)
  const [shapes, setShapes] = useState<Shape[]>([])
  const [draft, setDraft] = useState<Shape | null>(null)
  const [cropDraft, setCropDraft] = useState<{ a: Pt; b: Pt } | null>(null)
  const [tool, setTool] = useState<Tool>('arrow')
  const [color, setColor] = useState(COLORS[0])
  const [textAt, setTextAt] = useState<{ at: Pt; screen: Pt } | null>(null)
  const [textValue, setTextValue] = useState('')
  const [title, setTitle] = useState(`Screenshot ${new Date().toLocaleDateString(undefined, { day: 'numeric', month: 'short' })}, ${new Date().toLocaleTimeString(undefined, { hour: '2-digit', minute: '2-digit' })}`)
  const [notes, setNotes] = useState('')
  const [copied, setCopied] = useState('')
  const drawing = useRef(false)

  useEffect(() => {
    const url = URL.createObjectURL(blob)
    const i = new Image()
    i.onload = () => setImg(i)
    i.src = url
    return () => URL.revokeObjectURL(url)
  }, [blob])

  const area = crop ?? (img ? { x: 0, y: 0, w: img.naturalWidth, h: img.naturalHeight } : null)
  const scale = area ? Math.max(1, Math.min(area.w, area.h) / 700) : 1

  // Redraw: the picture (cropped), then every mark in order.
  useEffect(() => {
    const c = canvas.current
    if (!c || !img || !area) return
    c.width = area.w; c.height = area.h
    const ctx = c.getContext('2d')!
    ctx.drawImage(img, area.x, area.y, area.w, area.h, 0, 0, area.w, area.h)
    for (const s of draft ? [...shapes, draft] : shapes) drawShape(ctx, s, scale)
    if (cropDraft) {
      const r = norm(cropDraft.a, cropDraft.b)
      ctx.save()
      ctx.fillStyle = 'rgba(0,0,0,.45)'
      ctx.beginPath(); ctx.rect(0, 0, area.w, area.h); ctx.rect(r.x, r.y, r.w, r.h); ctx.fill('evenodd')
      ctx.strokeStyle = '#fff'; ctx.setLineDash([8 * scale, 6 * scale]); ctx.lineWidth = 2 * scale; ctx.strokeRect(r.x, r.y, r.w, r.h)
      ctx.restore()
    }
  }, [img, area?.x, area?.y, area?.w, area?.h, shapes, draft, cropDraft, scale]) // eslint-disable-line react-hooks/exhaustive-deps

  const pointAt = (e: React.PointerEvent): Pt => {
    const c = canvas.current!
    const r = c.getBoundingClientRect()
    return { x: (e.clientX - r.left) * (c.width / r.width), y: (e.clientY - r.top) * (c.height / r.height) }
  }

  const down = (e: React.PointerEvent) => {
    if (!img) return
    const p = pointAt(e)
    if (tool === 'text') {
      const box = canvas.current!.getBoundingClientRect()
      setTextAt({ at: p, screen: { x: e.clientX - box.left, y: e.clientY - box.top } })
      setTextValue('')
      return
    }
    drawing.current = true
    ;(e.target as Element).setPointerCapture(e.pointerId)
    if (tool === 'crop') { setCropDraft({ a: p, b: p }); return }
    if (tool === 'pen') setDraft({ tool: 'pen', color, points: [p], width: 4 })
    else setDraft({ tool, color, a: p, b: p, width: tool === 'arrow' ? 5 : 4 } as Shape)
  }
  const move = (e: React.PointerEvent) => {
    if (!drawing.current) return
    const p = pointAt(e)
    if (tool === 'crop') { setCropDraft(d => d && { ...d, b: p }); return }
    setDraft(d => !d ? d : d.tool === 'pen' ? { ...d, points: [...d.points, p] } : d.tool === 'text' ? d : { ...d, b: p })
  }
  const up = () => {
    if (!drawing.current) return
    drawing.current = false
    if (tool === 'crop' && cropDraft && area) {
      const r = norm(cropDraft.a, cropDraft.b)
      setCropDraft(null)
      if (r.w > 20 && r.h > 20) {
        // Bake current marks into the picture's coordinates, then crop.
        const ox = area.x, oy = area.y
        const shift = (p: Pt) => ({ x: p.x + ox - (ox + r.x), y: p.y + oy - (oy + r.y) })
        setShapes(prev => prev.map(s => s.tool === 'pen' ? { ...s, points: s.points.map(shift) }
          : s.tool === 'text' ? { ...s, at: shift(s.at) } : { ...s, a: shift(s.a), b: shift(s.b) }))
        setCrop({ x: Math.round(ox + r.x), y: Math.round(oy + r.y), w: Math.round(r.w), h: Math.round(r.h) })
      }
      setTool('arrow')
      return
    }
    if (draft) {
      const tiny = draft.tool === 'pen' ? draft.points.length < 2 : draft.tool !== 'text' && Math.hypot(draft.a.x - draft.b.x, draft.a.y - draft.b.y) < 4
      if (!tiny) setShapes(s => [...s, draft])
      setDraft(null)
    }
  }

  const commitText = () => {
    if (textAt && textValue.trim()) setShapes(s => [...s, { tool: 'text', color, at: textAt.at, text: textValue.trim(), size: 26 }])
    setTextAt(null); setTextValue('')
  }

  const result = () => new Promise<Blob | null>(r => canvas.current!.toBlob(r, 'image/png'))

  const copy = async () => {
    const b = await result()
    if (!b) return
    try {
      await navigator.clipboard.write([new ClipboardItem({ 'image/png': b })])
      setCopied('Copied — paste it into an email, chat or document.')
    } catch { setCopied('Copying isn\'t allowed here — use Download instead.') }
    setTimeout(() => setCopied(''), 4000)
  }
  const downloadPng = async () => {
    const b = await result()
    if (!b) return
    const url = URL.createObjectURL(b)
    const a = document.createElement('a'); a.href = url; a.download = `${title.replace(/[\\/:*?"<>|]/g, '-') || 'screenshot'}.png`; a.click()
    setTimeout(() => URL.revokeObjectURL(url), 5000)
  }
  const save = async () => {
    const b = await result()
    if (b && canvas.current) onSave(b, { title, notes, width: canvas.current.width, height: canvas.current.height })
  }

  return (
    <div className="shot-editor">
      <div className="shot-toolbar" role="toolbar" aria-label="Mark up">
        {TOOLS.map(t => (
          <button key={t.key} className={`shot-tool${tool === t.key ? ' on' : ''}`} onClick={() => setTool(t.key)} title={t.label} aria-pressed={tool === t.key}>
            <t.Icon size={18} /> <span>{t.label}</span>
          </button>
        ))}
        <span className="shot-sep" />
        {COLORS.map(c => (
          <button key={c} className={`shot-color${color === c ? ' on' : ''}`} style={{ background: c }} onClick={() => setColor(c)} aria-label={`Colour ${c}`} />
        ))}
        <span className="shot-sep" />
        <button className="shot-tool" onClick={() => setShapes(s => s.slice(0, -1))} disabled={!shapes.length} title="Undo"><ArrowCounterClockwiseIcon size={18} /> <span>Undo</span></button>
        <button className="shot-tool" onClick={() => { setShapes([]); setCrop(null) }} disabled={!shapes.length && !crop} title="Start again"><TrashIcon size={18} /> <span>Clear</span></button>
      </div>

      <div className="shot-stage">
        <div className="shot-canvas-wrap">
          <canvas ref={canvas} className={`shot-canvas tool-${tool}`} onPointerDown={down} onPointerMove={move} onPointerUp={up} onPointerCancel={up} />
          {textAt && (
            <input className="shot-text-input" autoFocus value={textValue} placeholder="Type, then Enter"
              style={{ left: textAt.screen.x, top: textAt.screen.y, color }}
              onChange={e => setTextValue(e.target.value)}
              onKeyDown={e => { if (e.key === 'Enter') commitText(); if (e.key === 'Escape') setTextAt(null) }}
              onBlur={commitText} />
          )}
        </div>
        {!img && <p className="rec-hint">Loading the screenshot…</p>}
      </div>

      <div className="shot-footer">
        <input className="rec-input" value={title} onChange={e => setTitle(e.target.value)} aria-label="Title" placeholder="Title" />
        <input className="rec-input grow" value={notes} onChange={e => setNotes(e.target.value)} aria-label="Notes" placeholder="Notes (optional) — what should people notice?" />
        <button className="rec-secondary" onClick={copy}><CopyIcon size={16} /> Copy</button>
        <button className="rec-secondary" onClick={downloadPng}><DownloadSimpleIcon size={16} /> Download</button>
        <button className="rec-secondary" onClick={onCancel} disabled={saving}><XIcon size={16} /> Discard</button>
        <button className="rec-primary" onClick={save} disabled={saving || !title.trim()}>{saving ? 'Saving…' : 'Save to library'}</button>
      </div>
      {copied && <p className="rec-hint" role="status">{copied}</p>}
    </div>
  )
}
