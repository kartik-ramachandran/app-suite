// Pure geometry for the chain builder canvas: connector ports, edge curves and fit-to-view.
import type { PortPosition } from './types'

export interface Point { x: number; y: number }
/** Anything with a canvas position (a chain node). */
export interface Positioned { positionX: number; positionY: number }

export const NODE_WIDTH = 160
export const NODE_HEIGHT = 70
export const PORTS: PortPosition[] = ['top', 'right', 'bottom', 'left']

/** Canvas coordinates of a node's connector port. Uses the rendered size when the element is known. */
export function getPortPosition(
  node: Positioned,
  port: PortPosition,
  nodeEl?: { offsetWidth: number; offsetHeight: number } | null
): Point {
  const w = nodeEl ? nodeEl.offsetWidth : NODE_WIDTH
  const h = nodeEl ? nodeEl.offsetHeight : NODE_HEIGHT
  switch (port) {
    case 'top':    return { x: node.positionX + w / 2, y: node.positionY }
    case 'bottom': return { x: node.positionX + w / 2, y: node.positionY + h }
    case 'left':   return { x: node.positionX, y: node.positionY + h / 2 }
    case 'right':  return { x: node.positionX + w, y: node.positionY + h / 2 }
  }
}

/** The facing pair of ports for an edge between two nodes (dominant axis wins; ties go vertical). */
export function getBestPorts(source: Positioned, target: Positioned): { sourcePort: PortPosition; targetPort: PortPosition } {
  const dx = target.positionX - source.positionX
  const dy = target.positionY - source.positionY
  if (Math.abs(dx) > Math.abs(dy)) {
    return dx > 0 ? { sourcePort: 'right', targetPort: 'left' } : { sourcePort: 'left', targetPort: 'right' }
  }
  return dy > 0 ? { sourcePort: 'bottom', targetPort: 'top' } : { sourcePort: 'top', targetPort: 'bottom' }
}

export const PORT_DIR: Record<PortPosition, { dx: number; dy: number }> = {
  top:    { dx: 0,  dy: -1 },
  right:  { dx: 1,  dy: 0 },
  bottom: { dx: 0,  dy: 1 },
  left:   { dx: -1, dy: 0 },
}

/** Cubic bezier control points that leave/enter each port along its outward direction. */
export function getBezierControlPoints(
  from: Point,
  to: Point,
  sourcePort: PortPosition | null,
  targetPort: PortPosition | null
) {
  const dist = Math.sqrt((to.x - from.x) ** 2 + (to.y - from.y) ** 2)
  const offset = Math.min(Math.max(dist * 0.4, 30), 120)
  const srcDir = sourcePort ? PORT_DIR[sourcePort] : { dx: 0, dy: 0 }
  const tgtDir = targetPort ? PORT_DIR[targetPort] : { dx: 0, dy: 0 }
  return {
    cp1x: from.x + srcDir.dx * offset,
    cp1y: from.y + srcDir.dy * offset,
    cp2x: to.x + tgtDir.dx * offset,
    cp2y: to.y + tgtDir.dy * offset,
  }
}

/** Point on a cubic bezier at t ∈ [0, 1]. */
export function bezierPointAt(from: Point, cp1: Point, cp2: Point, to: Point, t: number): Point {
  const mt = 1 - t
  return {
    x: mt ** 3 * from.x + 3 * mt ** 2 * t * cp1.x + 3 * mt * t ** 2 * cp2.x + t ** 3 * to.x,
    y: mt ** 3 * from.y + 3 * mt ** 2 * t * cp1.y + 3 * mt * t ** 2 * cp2.y + t ** 3 * to.y,
  }
}

/** SVG path data for an edge curve. */
export function bezierPath(from: Point, cp: ReturnType<typeof getBezierControlPoints>, to: Point): string {
  return `M ${from.x} ${from.y} C ${cp.cp1x} ${cp.cp1y}, ${cp.cp2x} ${cp.cp2y}, ${to.x} ${to.y}`
}

export const MIN_ZOOM = 50
export const MAX_ZOOM = 150

/**
 * Zoom (percent, clamped 50–150) and pan that centre the given node positions in a
 * viewport, allowing 240×180 per node and an 80px margin on each side.
 */
export function fitViewport(points: Positioned[], viewportWidth: number, viewportHeight: number): { zoom: number; pan: Point } {
  const minX = Math.min(...points.map(p => p.positionX))
  const minY = Math.min(...points.map(p => p.positionY))
  const maxX = Math.max(...points.map(p => p.positionX)) + 240
  const maxY = Math.max(...points.map(p => p.positionY)) + 180
  const contentWidth = maxX - minX
  const contentHeight = maxY - minY
  const zoom = Math.max(MIN_ZOOM, Math.min(MAX_ZOOM, Math.floor(Math.min(
    (viewportWidth - 160) / Math.max(contentWidth, 1),
    (viewportHeight - 160) / Math.max(contentHeight, 1)
  ) * 100)))
  const scale = zoom / 100
  return {
    zoom,
    pan: {
      x: (viewportWidth - contentWidth * scale) / 2 - minX * scale,
      y: (viewportHeight - contentHeight * scale) / 2 - minY * scale,
    },
  }
}
