import { forwardRef, useEffect, useImperativeHandle, useMemo, useRef } from 'react'

/**
 * A flat, Obsidian-style map of the knowledge graph: a force layout on a 2D
 * canvas. Notes are coloured by where they came from (an app or a folder),
 * tags and concepts have their own colours, and connections pull related
 * notes together so clusters form on their own.
 *
 * Wheel or the zoom buttons zoom (around the cursor for the wheel); drag the
 * background to pan; drag a note to move it; hover to light up its
 * neighbours; click to open it. Labels appear as you zoom in.
 */

export interface FlatNode { id: string; title: string; kind: 'note' | 'concept' | 'tag'; sourceModule?: string | null }
export interface FlatLink { sourceId: string; targetId: string; kind: string }
export interface FlatGraphHandle { zoomIn(): void; zoomOut(): void; fit(): void; focus(id: string): void }

interface Props {
  nodes: FlatNode[]
  links: FlatLink[]
  selectedId: string | null
  onPick: (id: string) => void
}

const CONCEPT = '#d8a32b'
const TAG = '#6c6fd8'
const GROUP_COLORS = ['#e4573d', '#158a92', '#7c5cd6', '#2f9e60', '#d9467f', '#3b82f6', '#c2771a', '#0f766e', '#9333ea', '#64748b']

/** interaction-intelligence → Interaction intelligence; folder names stay as they are. */
const nice = (g: string) => /^[a-z0-9-]+$/.test(g) ? (g.charAt(0).toUpperCase() + g.slice(1)).replace(/-/g, ' ') : g

export function groupOf(n: FlatNode) {
  if (n.kind !== 'note') return n.kind
  const m = n.sourceModule || 'cosmos'
  return m.startsWith('folder:') ? m.slice(7) : m
}

const FlatGraph = forwardRef<FlatGraphHandle, Props>(function FlatGraph({ nodes, links, selectedId, onPick }, ref) {
  const wrap = useRef<HTMLDivElement>(null)
  const canvas = useRef<HTMLCanvasElement>(null)
  const sim = useRef({
    pos: new Map<string, { x: number; y: number; vx: number; vy: number; fixed?: boolean }>(),
    view: { k: 1, tx: 0, ty: 0 },
    alpha: 1,
    hover: null as string | null,
    dirty: true,
    raf: 0,
    fitted: false,
  })

  // Colour per source, most common first so the biggest groups get the clearest colours.
  const groups = useMemo(() => {
    const count = new Map<string, number>()
    for (const n of nodes) if (n.kind === 'note') count.set(groupOf(n), (count.get(groupOf(n)) || 0) + 1)
    return [...count.entries()].sort((a, b) => b[1] - a[1]).map(([g], i) => ({ g, color: GROUP_COLORS[i % GROUP_COLORS.length] }))
  }, [nodes])
  const colorOf = useMemo(() => {
    const map = new Map(groups.map(x => [x.g, x.color]))
    return (n: FlatNode) => n.kind === 'concept' ? CONCEPT : n.kind === 'tag' ? TAG : map.get(groupOf(n)) || GROUP_COLORS[0]
  }, [groups])

  const index = useMemo(() => {
    const ids = new Set(nodes.map(n => n.id))
    const ls = links.filter(l => ids.has(l.sourceId) && ids.has(l.targetId) && l.sourceId !== l.targetId)
    const neighbours = new Map<string, Set<string>>()
    for (const l of ls) {
      if (!neighbours.has(l.sourceId)) neighbours.set(l.sourceId, new Set())
      if (!neighbours.has(l.targetId)) neighbours.set(l.targetId, new Set())
      neighbours.get(l.sourceId)!.add(l.targetId)
      neighbours.get(l.targetId)!.add(l.sourceId)
    }
    return { links: ls, neighbours, byId: new Map(nodes.map(n => [n.id, n])) }
  }, [nodes, links])

  const radiusOf = (id: string) => Math.min(14, 3.2 + Math.sqrt(index.neighbours.get(id)?.size || 0) * 1.6)

  // New nodes start near a neighbour (or on a ring); known ones keep their place.
  useEffect(() => {
    const s = sim.current
    const spread = Math.sqrt(nodes.length) * 22 + 40
    const keep = new Set(nodes.map(n => n.id))
    for (const id of [...s.pos.keys()]) if (!keep.has(id)) s.pos.delete(id)
    nodes.forEach((n, i) => {
      if (s.pos.has(n.id)) return
      const near = [...(index.neighbours.get(n.id) || [])].map(id => s.pos.get(id)).find(Boolean)
      const a = i * 2.399963 // golden angle
      const r = spread * Math.sqrt((i + 0.5) / Math.max(1, nodes.length))
      s.pos.set(n.id, near
        ? { x: near.x + (Math.random() - 0.5) * 30, y: near.y + (Math.random() - 0.5) * 30, vx: 0, vy: 0 }
        : { x: Math.cos(a) * r, y: Math.sin(a) * r, vx: 0, vy: 0 })
    })
    s.alpha = Math.max(s.alpha, 0.9)
    s.dirty = true
  }, [nodes, index])

  // ── Simulation + drawing loop ──────────────────────────────────────────
  useEffect(() => {
    const s = sim.current
    const cv = canvas.current!
    const ctx = cv.getContext('2d')!
    let w = 0, h = 0
    const dpr = Math.min(window.devicePixelRatio || 1, 2)
    const resize = () => {
      const r = wrap.current!.getBoundingClientRect()
      w = r.width; h = r.height
      cv.width = Math.round(w * dpr); cv.height = Math.round(h * dpr)
      cv.style.width = `${w}px`; cv.style.height = `${h}px`
      s.dirty = true
    }
    resize()
    const ro = new ResizeObserver(resize)
    ro.observe(wrap.current!)

    const tick = () => {
      const a = s.alpha
      const ids = [...s.pos.keys()]
      const P = ids.map(id => s.pos.get(id)!)
      // Repulsion between nearby nodes, on a grid so thousands stay quick.
      const cell = 90
      const grid = new Map<string, number[]>()
      P.forEach((p, i) => {
        const key = `${Math.floor(p.x / cell)},${Math.floor(p.y / cell)}`
        const list = grid.get(key); if (list) list.push(i); else grid.set(key, [i])
      })
      P.forEach((p, i) => {
        const cx = Math.floor(p.x / cell), cy = Math.floor(p.y / cell)
        for (let dx = -1; dx <= 1; dx++) for (let dy = -1; dy <= 1; dy++) {
          const list = grid.get(`${cx + dx},${cy + dy}`)
          if (!list) continue
          for (const j of list) {
            if (j <= i) continue
            const q = P[j]
            let ddx = p.x - q.x, ddy = p.y - q.y
            let d2 = ddx * ddx + ddy * ddy
            if (d2 < 0.01) { ddx = Math.random() - 0.5; ddy = Math.random() - 0.5; d2 = 0.25 }
            if (d2 > cell * cell) continue
            const f = (900 / d2) * a
            const d = Math.sqrt(d2)
            p.vx += (ddx / d) * f; p.vy += (ddy / d) * f
            q.vx -= (ddx / d) * f; q.vy -= (ddy / d) * f
          }
        }
      })
      // Springs along connections.
      for (const l of index.links) {
        const p = s.pos.get(l.sourceId), q = s.pos.get(l.targetId)
        if (!p || !q) continue
        const ddx = q.x - p.x, ddy = q.y - p.y
        const d = Math.max(0.01, Math.hypot(ddx, ddy))
        const f = ((d - 48) / d) * 0.06 * a
        p.vx += ddx * f; p.vy += ddy * f
        q.vx -= ddx * f; q.vy -= ddy * f
      }
      // A gentle pull to the middle keeps loose notes in view; then move.
      for (const p of P) {
        p.vx -= p.x * 0.004 * a; p.vy -= p.y * 0.004 * a
        if (p.fixed) { p.vx = p.vy = 0; continue }
        p.vx *= 0.58; p.vy *= 0.58
        p.x += p.vx; p.y += p.vy
      }
      s.alpha *= 0.986
    }

    const fitNow = () => {
      if (!s.pos.size || !w) return
      let x0 = Infinity, y0 = Infinity, x1 = -Infinity, y1 = -Infinity
      for (const p of s.pos.values()) { x0 = Math.min(x0, p.x); y0 = Math.min(y0, p.y); x1 = Math.max(x1, p.x); y1 = Math.max(y1, p.y) }
      const k = Math.min(3, Math.max(0.08, Math.min((w - 80) / Math.max(1, x1 - x0), (h - 160) / Math.max(1, y1 - y0))))
      s.view = { k, tx: -((x0 + x1) / 2) * k, ty: -((y0 + y1) / 2) * k + 10 }
      s.dirty = true
    }
    ;(s as unknown as { fitNow: () => void }).fitNow = fitNow

    const draw = () => {
      const { k, tx, ty } = s.view
      ctx.setTransform(dpr, 0, 0, dpr, 0, 0)
      ctx.clearRect(0, 0, w, h)
      ctx.save()
      ctx.translate(w / 2 + tx, h / 2 + ty)
      ctx.scale(k, k)
      const focus = s.hover || selectedId
      const near = focus ? index.neighbours.get(focus) : null
      const lit = (id: string) => !focus || id === focus || !!near?.has(id)
      // Connections
      ctx.lineWidth = 1 / k
      for (const l of index.links) {
        const p = s.pos.get(l.sourceId), q = s.pos.get(l.targetId)
        if (!p || !q) continue
        const on = focus && (l.sourceId === focus || l.targetId === focus)
        ctx.strokeStyle = on ? 'rgba(18,111,120,.75)' : focus ? 'rgba(120,120,150,.06)' : 'rgba(120,120,150,.22)'
        ctx.beginPath(); ctx.moveTo(p.x, p.y); ctx.lineTo(q.x, q.y); ctx.stroke()
      }
      // Nodes
      for (const n of nodes) {
        const p = s.pos.get(n.id); if (!p) continue
        const r = radiusOf(n.id)
        ctx.globalAlpha = lit(n.id) ? 1 : 0.15
        ctx.fillStyle = colorOf(n)
        ctx.beginPath(); ctx.arc(p.x, p.y, r, 0, Math.PI * 2); ctx.fill()
        if (n.id === selectedId) { ctx.lineWidth = 2.5 / k; ctx.strokeStyle = '#171717'; ctx.stroke() }
      }
      ctx.globalAlpha = 1
      ctx.restore()
      // Labels in screen space, so they stay readable at any zoom.
      ctx.font = '500 12px "Open Sans", "Segoe UI", sans-serif'
      ctx.textAlign = 'center'
      ctx.textBaseline = 'top'
      // Busiest notes get their label first; any label that would overlap one
      // already drawn is skipped, so the middle of a cluster stays readable.
      const placed: { x0: number; y0: number; x1: number; y1: number }[] = []
      const order = [...nodes].sort((a, b) =>
        (b.id === focus ? 1e6 : 0) + (index.neighbours.get(b.id)?.size || 0) - ((a.id === focus ? 1e6 : 0) + (index.neighbours.get(a.id)?.size || 0)))
      for (const n of order) {
        const p = s.pos.get(n.id); if (!p) continue
        const deg = index.neighbours.get(n.id)?.size || 0
        const show = n.id === focus || n.id === selectedId || (focus ? near?.has(n.id) : (k > 1.3 || (k > 0.6 && deg >= 5) || deg >= 14))
        if (!show) continue
        const sx = w / 2 + tx + p.x * k, sy = h / 2 + ty + p.y * k + radiusOf(n.id) * k + 3
        if (sx < -100 || sx > w + 100 || sy < -20 || sy > h + 20) continue
        const text = n.title.length > 40 ? n.title.slice(0, 38) + '…' : n.title
        const tw = ctx.measureText(text).width
        const box = { x0: sx - tw / 2 - 2, y0: sy - 1, x1: sx + tw / 2 + 2, y1: sy + 15 }
        if (placed.some(b => box.x0 < b.x1 && box.x1 > b.x0 && box.y0 < b.y1 && box.y1 > b.y0)) continue
        placed.push(box)
        ctx.lineWidth = 3; ctx.strokeStyle = 'rgba(247,247,255,.9)'; ctx.strokeText(text, sx, sy)
        ctx.fillStyle = lit(n.id) ? '#2d2a45' : 'rgba(45,42,69,.25)'; ctx.fillText(text, sx, sy)
      }
    }

    const loop = () => {
      if (s.alpha > 0.004) { tick(); s.dirty = true }
      if (!s.fitted && s.alpha < 0.35 && s.pos.size) { s.fitted = true; fitNow() }
      if (s.dirty) { draw(); s.dirty = false }
      s.raf = requestAnimationFrame(loop)
    }
    s.raf = requestAnimationFrame(loop)

    // ── Pointer: hover, click, drag a node, pan, wheel zoom ──
    const toWorld = (cx: number, cy: number) => {
      const r = cv.getBoundingClientRect()
      return { x: (cx - r.left - w / 2 - s.view.tx) / s.view.k, y: (cy - r.top - h / 2 - s.view.ty) / s.view.k }
    }
    const hit = (cx: number, cy: number) => {
      const pt = toWorld(cx, cy)
      let best: string | null = null, bestD = Infinity
      for (const [id, p] of s.pos) {
        const d = Math.hypot(p.x - pt.x, p.y - pt.y)
        if (d < radiusOf(id) + 5 / s.view.k && d < bestD) { best = id; bestD = d }
      }
      return best
    }
    let drag: { id: string | null; x: number; y: number; moved: boolean } | null = null
    const down = (e: PointerEvent) => {
      cv.setPointerCapture(e.pointerId)
      drag = { id: hit(e.clientX, e.clientY), x: e.clientX, y: e.clientY, moved: false }
      if (drag.id) { s.pos.get(drag.id)!.fixed = true; s.alpha = Math.max(s.alpha, 0.25) }
    }
    const move = (e: PointerEvent) => {
      if (!drag) {
        const id = hit(e.clientX, e.clientY)
        if (id !== s.hover) { s.hover = id; s.dirty = true; cv.style.cursor = id ? 'pointer' : 'grab' }
        return
      }
      const dx = e.clientX - drag.x, dy = e.clientY - drag.y
      if (Math.hypot(dx, dy) > 3) drag.moved = true
      if (drag.id) {
        const p = s.pos.get(drag.id)!, pt = toWorld(e.clientX, e.clientY)
        p.x = pt.x; p.y = pt.y; s.alpha = Math.max(s.alpha, 0.15)
      } else {
        s.view.tx += dx; s.view.ty += dy; drag.x = e.clientX; drag.y = e.clientY
        cv.style.cursor = 'grabbing'
      }
      s.dirty = true
    }
    const up = () => {
      if (!drag) return
      if (drag.id) { s.pos.get(drag.id)!.fixed = false; if (!drag.moved) onPickRef.current(drag.id) }
      drag = null
      cv.style.cursor = s.hover ? 'pointer' : 'grab'
    }
    const wheel = (e: WheelEvent) => {
      e.preventDefault()
      const r = cv.getBoundingClientRect()
      const mx = e.clientX - r.left - w / 2, my = e.clientY - r.top - h / 2
      const k2 = Math.min(6, Math.max(0.05, s.view.k * Math.exp(-e.deltaY * 0.0015)))
      s.view.tx = mx - ((mx - s.view.tx) * k2) / s.view.k
      s.view.ty = my - ((my - s.view.ty) * k2) / s.view.k
      s.view.k = k2
      s.dirty = true
    }
    const leave = () => { if (s.hover) { s.hover = null; s.dirty = true } }
    cv.addEventListener('pointerdown', down)
    cv.addEventListener('pointermove', move)
    cv.addEventListener('pointerup', up)
    cv.addEventListener('pointercancel', up)
    cv.addEventListener('pointerleave', leave)
    cv.addEventListener('wheel', wheel, { passive: false })
    return () => {
      cancelAnimationFrame(s.raf)
      ro.disconnect()
      cv.removeEventListener('pointerdown', down)
      cv.removeEventListener('pointermove', move)
      cv.removeEventListener('pointerup', up)
      cv.removeEventListener('pointercancel', up)
      cv.removeEventListener('pointerleave', leave)
      cv.removeEventListener('wheel', wheel)
    }
  }, [nodes, index, colorOf, selectedId]) // eslint-disable-line react-hooks/exhaustive-deps

  const onPickRef = useRef(onPick)
  useEffect(() => { onPickRef.current = onPick })

  const zoomBy = (f: number) => {
    const s = sim.current
    const k2 = Math.min(6, Math.max(0.05, s.view.k * f))
    s.view.tx = (s.view.tx * k2) / s.view.k
    s.view.ty = (s.view.ty * k2) / s.view.k
    s.view.k = k2
    s.dirty = true
  }
  useImperativeHandle(ref, () => ({
    zoomIn: () => zoomBy(1.35),
    zoomOut: () => zoomBy(1 / 1.35),
    fit: () => (sim.current as unknown as { fitNow?: () => void }).fitNow?.(),
    focus: (id: string) => {
      const s = sim.current, p = s.pos.get(id)
      if (!p) return
      s.view.k = Math.max(s.view.k, 1.4)
      s.view.tx = -p.x * s.view.k; s.view.ty = -p.y * s.view.k
      s.dirty = true
    },
  }), [])

  return (
    <div className="flat-graph" ref={wrap}>
      <canvas ref={canvas} style={{ cursor: 'grab' }} />
      {groups.length > 0 && (
        <div className="flat-legend" aria-label="Colours">
          {groups.slice(0, 8).map(x => <span key={x.g} title={x.g}><i style={{ background: x.color }} />{nice(x.g)}</span>)}
          <span><i style={{ background: TAG }} />Tag</span>
          <span><i style={{ background: CONCEPT }} />Concept</span>
        </div>
      )}
    </div>
  )
})

export default FlatGraph
