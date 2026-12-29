import { useCallback, useEffect, useRef, useState } from 'react'
import { MAX_ZOOM, MIN_ZOOM, fitViewport, type Point, type Positioned } from './geometry'

/** The middle of an empty stage, where the canvas starts out. */
const STAGE_CENTRE: Point = { x: 900, y: 600 }

/** Zoom and pan of the canvas, including wheel zoom around the pointer. */
export function useCanvasView() {
  const [zoom, setZoom] = useState(100)
  const [pan, setPan] = useState<Point>({ x: 300, y: 200 })
  const canvasRef = useRef<HTMLDivElement>(null)
  // Mirrors for the native event handlers, which must not read stale state.
  const panRef = useRef<Point>({ x: 300, y: 200 })
  const zoomRef = useRef(zoom)
  const hasPositionedRef = useRef(false)

  const scale = zoom / 100

  useEffect(() => { zoomRef.current = zoom }, [zoom])

  const panTo = useCallback((next: Point) => {
    panRef.current = next
    setPan(next)
  }, [])

  const getPan = useCallback(() => panRef.current, [])

  /** A pointer position in canvas coordinates (null before the canvas is mounted). */
  const toCanvas = useCallback((e: { clientX: number; clientY: number }): Point | null => {
    if (!canvasRef.current) return null
    const rect = canvasRef.current.getBoundingClientRect()
    return {
      x: (e.clientX - rect.left - panRef.current.x) / scale,
      y: (e.clientY - rect.top - panRef.current.y) / scale,
    }
  }, [scale])

  /** Canvas coordinates of the middle of the visible area. */
  const visibleCentre = (): Point | null => {
    const canvas = canvasRef.current
    if (!canvas) return null
    return {
      x: (canvas.clientWidth / 2 - panRef.current.x) / scale,
      y: (canvas.clientHeight / 2 - panRef.current.y) / scale,
    }
  }

  /** Zoom and pan so all points are visible, once the new zoom has rendered. */
  const fit = (points: Positioned[]) => {
    if (!canvasRef.current || points.length === 0) {
      setZoom(100)
      return
    }
    setZoom(fitViewport(points, canvasRef.current.clientWidth, canvasRef.current.clientHeight).zoom)
    requestAnimationFrame(() => {
      if (!canvasRef.current) return
      panTo(fitViewport(points, canvasRef.current.clientWidth, canvasRef.current.clientHeight).pan)
    })
  }

  /** Same as `fit`, applied at once (used right after moving the nodes). */
  const fitNow = (points: Positioned[]) => {
    if (!canvasRef.current) return
    const next = fitViewport(points, canvasRef.current.clientWidth, canvasRef.current.clientHeight)
    setZoom(next.zoom)
    zoomRef.current = next.zoom
    panTo(next.pan)
  }

  const centreOn = useCallback((point: Point = STAGE_CENTRE) => {
    if (!canvasRef.current) return
    const { clientWidth, clientHeight } = canvasRef.current
    panTo({ x: clientWidth / 2 - point.x * scale, y: clientHeight / 2 - point.y * scale })
  }, [panTo, scale])

  // Attach wheel with { passive: false } so preventDefault() actually works
  useEffect(() => {
    const canvas = canvasRef.current
    if (!canvas) return

    const onWheel = (e: WheelEvent) => {
      e.preventDefault()
      e.stopPropagation()

      const currentZoom = zoomRef.current
      const nextZoom = Math.max(MIN_ZOOM, Math.min(MAX_ZOOM, currentZoom + (e.deltaY < 0 ? 10 : -10)))
      if (nextZoom === currentZoom) return

      // Keep the point under the pointer where it is.
      const rect = canvas.getBoundingClientRect()
      const x = e.clientX - rect.left
      const y = e.clientY - rect.top
      const ratio = nextZoom / currentZoom
      zoomRef.current = nextZoom
      setZoom(nextZoom)
      panTo({ x: x - (x - panRef.current.x) * ratio, y: y - (y - panRef.current.y) * ratio })
    }

    canvas.addEventListener('wheel', onWheel, { passive: false })
    return () => canvas.removeEventListener('wheel', onWheel)
  }, [panTo])

  // Start centred on the stage.
  useEffect(() => {
    if (!canvasRef.current || hasPositionedRef.current) return
    requestAnimationFrame(() => {
      if (!canvasRef.current) return
      centreOn()
      hasPositionedRef.current = true
    })
  }, [centreOn])

  return { canvasRef, zoom, setZoom, scale, pan, panTo, getPan, toCanvas, visibleCentre, fit, fitNow, centreOn }
}

export type CanvasView = ReturnType<typeof useCanvasView>
