import { Position, getSmoothStepPath } from '@vue-flow/core'
import type { EdgeHandleId, EdgeWaypointDto, ViewType } from '@/types/models'

export interface NodeBounds {
  id: string
  x: number
  y: number
  width: number
  height: number
}

export interface NodeRoutingInfo extends NodeBounds {
  /** Containers (BPMN Pools/Lanes/SubProcesses/Groups, ArchiMate Grouping, UML Package/Frame) never block edge routing. */
  isContainer?: boolean
  /** Compact shapes (BPMN events/gateways, UML diamonds/circles/actors) keep handles centered on their perimeter. */
  isCompact?: boolean
  /** UML_Lifeline participating in a UmlSequence diagram (messages attach to vertical center stem). */
  isSequenceLifeline?: boolean
  /** UML_ExecutionSpecification activation bar in a UmlSequence diagram (messages attach flush to left/right bar edge). */
  isSequenceExecution?: boolean
  /** Approximate header box height for a UML_Lifeline so messages start cleanly below the head. */
  lifelineHeadHeight?: number
}

export interface EdgeRoutingInput {
  id: string
  sourceNodeId: string
  targetNodeId: string
  sourceHandle?: string | null
  targetHandle?: string | null
  waypoints?: EdgeWaypointDto[] | null
  label?: string
  relationshipType?: string
  orderIndex?: number
}

export interface ParallelEdgeSlot {
  edgeId: string
  effectiveSourceHandle: EdgeHandleId
  effectiveTargetHandle: EdgeHandleId
  parallelIndex: number
  parallelCount: number
  centeredIndex: number
  isSelfLoop: boolean
}

export interface Point2D {
  x: number
  y: number
}

export interface ComputedEdgeGeometry {
  path: string
  labelX: number
  labelY: number
  startPoint: Point2D
  endPoint: Point2D
  sourceEndLabel: Point2D
  targetEndLabel: Point2D
  ghostHandles: Array<{ x: number; y: number; insertIndex: number }>
  midpoint: Point2D
}

export interface ViewEdgeRoutingResult extends ParallelEdgeSlot {
  /** Per-side distributed anchor offset applied on top of Vue Flow's handle center. */
  sourceAnchorOffset: Point2D
  targetAnchorOffset: Point2D
  /**
   * Precomputed interior orthogonal bend points (excluding start/end anchors) for obstacle-avoiding
   * or channel-separated auto-routed edges. Null when standard smoothstep or manual waypoints apply.
   */
  routedInteriorPoints: Point2D[] | null
  /** True when this edge connects two participants in a UmlSequence view. */
  isSequenceMessage: boolean
  /** Absolute Y flow coordinate for a horizontal UML sequence message. */
  sequenceY: number | null
  /** Half-width (px) of an auto-rendered activation bar on the source/target lifeline at sequenceY (0 if none). */
  sourceBarHalfWidth: number
  targetBarHalfWidth: number
  /** Global collision-free label anchor computed across all nodes & labeled edges. */
  labelPosition: Point2D | null
}

export interface AutoActivationBar {
  /** Absolute flow Y of the top of the activation bar */
  topY: number
  /** Absolute flow Y of the bottom of the activation bar */
  bottomY: number
}

export interface ViewEdgeLayoutOutput {
  edges: Map<string, ViewEdgeRoutingResult>
  /** Recommended bottom Y coordinate for UML_Lifeline stems in a UmlSequence view. */
  sequenceBottomY: number | null
  /** Auto-inferred activation bars per UML_Lifeline nodeId (only for lifelines without explicit ExecutionSpecification bars). */
  autoActivationsByLifeline: Map<string, AutoActivationBar[]>
}

export const HANDLE_TO_POSITION: Record<EdgeHandleId, Position> = {
  top: Position.Top,
  right: Position.Right,
  bottom: Position.Bottom,
  left: Position.Left,
}

export function isValidEdgeHandle(value: string | null | undefined): value is EdgeHandleId {
  return value === 'top' || value === 'right' || value === 'bottom' || value === 'left'
}

export function resolveEdgeHandles(
  edge: {
    sourceNodeId: string
    targetNodeId: string
    sourceHandle?: string | null
    targetHandle?: string | null
  },
  sourceNode: NodeBounds | undefined,
  targetNode: NodeBounds | undefined,
): { sourceHandle: EdgeHandleId; targetHandle: EdgeHandleId } {
  if (edge.sourceNodeId === edge.targetNodeId) {
    return {
      sourceHandle: isValidEdgeHandle(edge.sourceHandle) ? edge.sourceHandle : 'right',
      targetHandle: isValidEdgeHandle(edge.targetHandle) ? edge.targetHandle : 'top',
    }
  }

  let autoSource: EdgeHandleId = 'right'
  let autoTarget: EdgeHandleId = 'left'

  if (sourceNode && targetNode) {
    const srcCx = sourceNode.x + sourceNode.width / 2
    const srcCy = sourceNode.y + sourceNode.height / 2
    const tgtCx = targetNode.x + targetNode.width / 2
    const tgtCy = targetNode.y + targetNode.height / 2
    const dx = tgtCx - srcCx
    const dy = tgtCy - srcCy

    if (Math.abs(dx) >= Math.abs(dy)) {
      autoSource = dx >= 0 ? 'right' : 'left'
      autoTarget = dx >= 0 ? 'left' : 'right'
    } else {
      autoSource = dy >= 0 ? 'bottom' : 'top'
      autoTarget = dy >= 0 ? 'top' : 'bottom'
    }
  }

  return {
    sourceHandle: isValidEdgeHandle(edge.sourceHandle) ? edge.sourceHandle : autoSource,
    targetHandle: isValidEdgeHandle(edge.targetHandle) ? edge.targetHandle : autoTarget,
  }
}

/**
 * Groups edges sharing the same undirected node+handle corridor (including bidirectional edges A->B and B->A)
 * so parallel arrows automatically fan out without overlapping.
 */
export function buildParallelEdgeLayout(
  edges: Array<{
    id: string
    sourceNodeId: string
    targetNodeId: string
    sourceHandle?: string | null
    targetHandle?: string | null
  }>,
  nodesById: Map<string, NodeBounds>,
): Map<string, ParallelEdgeSlot> {
  const resolved = new Map<string, { sourceHandle: EdgeHandleId; targetHandle: EdgeHandleId }>()
  const groups = new Map<
    string,
    Array<{
      id: string
      sourceNodeId: string
      targetNodeId: string
      sourceHandle?: string | null
      targetHandle?: string | null
    }>
  >()

  for (const edge of edges) {
    const handles = resolveEdgeHandles(
      edge,
      nodesById.get(edge.sourceNodeId),
      nodesById.get(edge.targetNodeId),
    )
    resolved.set(edge.id, handles)

    const epA = `${edge.sourceNodeId}:${handles.sourceHandle}`
    const epB = `${edge.targetNodeId}:${handles.targetHandle}`
    const corridorKey = epA <= epB ? `${epA}|${epB}` : `${epB}|${epA}`

    let bucket = groups.get(corridorKey)
    if (!bucket) {
      bucket = []
      groups.set(corridorKey, bucket)
    }
    bucket.push(edge)
  }

  const result = new Map<string, ParallelEdgeSlot>()

  for (const bucket of groups.values()) {
    const sorted = [...bucket].sort((a, b) => a.id.localeCompare(b.id))
    const count = sorted.length

    for (let i = 0; i < count; i++) {
      const edge = sorted[i]
      const handles = resolved.get(edge.id)!
      result.set(edge.id, {
        edgeId: edge.id,
        effectiveSourceHandle: handles.sourceHandle,
        effectiveTargetHandle: handles.targetHandle,
        parallelIndex: i,
        parallelCount: count,
        centeredIndex: i - (count - 1) / 2,
        isSelfLoop: edge.sourceNodeId === edge.targetNodeId,
      })
    }
  }

  return result
}

function isHorizontalHandle(pos: Position): boolean {
  return pos === Position.Left || pos === Position.Right
}

function isOppositeHandles(a: Position, b: Position): boolean {
  return (
    (a === Position.Left && b === Position.Right) ||
    (a === Position.Right && b === Position.Left) ||
    (a === Position.Top && b === Position.Bottom) ||
    (a === Position.Bottom && b === Position.Top)
  )
}

function sideSpan(pos: Position, width: number, height: number): number {
  return isHorizontalHandle(pos) ? height : width
}

function handleCenterPoint(node: NodeBounds, handle: EdgeHandleId): Point2D {
  switch (handle) {
    case 'top':
      return { x: node.x + node.width / 2, y: node.y }
    case 'bottom':
      return { x: node.x + node.width / 2, y: node.y + node.height }
    case 'left':
      return { x: node.x, y: node.y + node.height / 2 }
    case 'right':
      return { x: node.x + node.width, y: node.y + node.height / 2 }
  }
}

function pushOutFromHandle(pt: Point2D, handle: EdgeHandleId, dist: number): Point2D {
  switch (handle) {
    case 'top':
      return { x: pt.x, y: pt.y - dist }
    case 'bottom':
      return { x: pt.x, y: pt.y + dist }
    case 'left':
      return { x: pt.x - dist, y: pt.y }
    case 'right':
      return { x: pt.x + dist, y: pt.y }
  }
}

function computeAnchorShift(
  centeredIndex: number,
  parallelCount: number,
  srcPos: Position,
  tgtPos: Position,
  srcWidth: number,
  srcHeight: number,
  tgtWidth: number,
  tgtHeight: number,
): { srcDx: number; srcDy: number; tgtDx: number; tgtDy: number; anchorGap: number } {
  if (parallelCount <= 1 || centeredIndex === 0) {
    return { srcDx: 0, srcDy: 0, tgtDx: 0, tgtDy: 0, anchorGap: 0 }
  }

  const srcUsable = Math.max(0, sideSpan(srcPos, srcWidth, srcHeight) - 28)
  const tgtUsable = Math.max(0, sideSpan(tgtPos, tgtWidth, tgtHeight) - 28)
  const usable = Math.min(srcUsable, tgtUsable)
  const desiredGap = 24
  const anchorGap = usable > 0 ? Math.min(desiredGap, usable / (parallelCount - 1)) : 0
  const shift = centeredIndex * anchorGap

  const srcHoriz = isHorizontalHandle(srcPos)
  const tgtHoriz = isHorizontalHandle(tgtPos)

  if (srcHoriz === tgtHoriz) {
    return srcHoriz
      ? { srcDx: 0, srcDy: shift, tgtDx: 0, tgtDy: shift, anchorGap }
      : { srcDx: shift, srcDy: 0, tgtDx: shift, tgtDy: 0, anchorGap }
  }

  const srcDx = srcHoriz ? 0 : shift
  const srcDy = srcHoriz ? shift : 0
  const tgtDx = tgtHoriz ? 0 : -shift
  const tgtDy = tgtHoriz ? -shift : 0
  return { srcDx, srcDy, tgtDx, tgtDy, anchorGap }
}

/**
 * Builds a clean SVG path through ordered 2D points with rounded corners.
 */
export function buildRoundedPolylinePath(points: Point2D[], borderRadius = 10): string {
  if (points.length === 0) return ''
  if (points.length === 1) return `M ${points[0].x} ${points[0].y}`
  if (points.length === 2) {
    return `M ${points[0].x} ${points[0].y} L ${points[1].x} ${points[1].y}`
  }

  const parts: string[] = [`M ${points[0].x} ${points[0].y}`]

  for (let i = 1; i < points.length - 1; i++) {
    const prev = points[i - 1]
    const curr = points[i]
    const next = points[i + 1]

    const v1x = curr.x - prev.x
    const v1y = curr.y - prev.y
    const v2x = next.x - curr.x
    const v2y = next.y - curr.y
    const len1 = Math.hypot(v1x, v1y)
    const len2 = Math.hypot(v2x, v2y)

    if (len1 < 0.5 || len2 < 0.5) {
      parts.push(`L ${curr.x} ${curr.y}`)
      continue
    }

    const r = Math.min(borderRadius, len1 / 2, len2 / 2)
    const pBeforeX = curr.x - (v1x / len1) * r
    const pBeforeY = curr.y - (v1y / len1) * r
    const pAfterX = curr.x + (v2x / len2) * r
    const pAfterY = curr.y + (v2y / len2) * r

    parts.push(`L ${pBeforeX} ${pBeforeY}`)
    parts.push(`Q ${curr.x} ${curr.y} ${pAfterX} ${pAfterY}`)
  }

  const last = points[points.length - 1]
  parts.push(`L ${last.x} ${last.y}`)
  return parts.join(' ')
}

/**
 * Parses an SVG path consisting of M, L, and Q commands (such as Vue Flow's getSmoothStepPath output)
 * into a sampled polyline for accurate label & ghost-handle placement along the actual rendered curve.
 */
export function sampleSvgPath(path: string): Point2D[] {
  const tokens = path.match(/[MLQ]|-?\d*\.?\d+(?:e[-+]?\d+)?/gi)
  if (!tokens || tokens.length === 0) return []

  const points: Point2D[] = []
  let i = 0
  let cmd = ''
  let curr: Point2D = { x: 0, y: 0 }

  while (i < tokens.length) {
    const token = tokens[i]
    if (token === 'M' || token === 'L' || token === 'Q') {
      cmd = token
      i++
      continue
    }

    if (cmd === 'M' || cmd === 'L') {
      const x = Number(tokens[i])
      const y = Number(tokens[i + 1])
      i += 2
      if (Number.isFinite(x) && Number.isFinite(y)) {
        curr = { x, y }
        points.push(curr)
      }
      if (cmd === 'M') cmd = 'L'
    } else if (cmd === 'Q') {
      const cx = Number(tokens[i])
      const cy = Number(tokens[i + 1])
      const ex = Number(tokens[i + 2])
      const ey = Number(tokens[i + 3])
      i += 4
      if (Number.isFinite(cx) && Number.isFinite(cy) && Number.isFinite(ex) && Number.isFinite(ey)) {
        const sx = curr.x
        const sy = curr.y
        const steps = 4
        for (let s = 1; s <= steps; s++) {
          const t = s / steps
          const mt = 1 - t
          const px = mt * mt * sx + 2 * mt * t * cx + t * t * ex
          const py = mt * mt * sy + 2 * mt * t * cy + t * t * ey
          points.push({ x: px, y: py })
        }
        curr = { x: ex, y: ey }
      }
    } else {
      i++
    }
  }

  return points
}

/**
 * Extracts exact unrounded orthogonal vertices from Vue Flow's smoothstep SVG path
 * so collision detection and channel separation operate on crisp axis-aligned segments.
 */
function extractOrthogonalCornersFromSmoothStep(path: string): Point2D[] {
  const tokens = path.match(/[MLQ]|-?\d*\.?\d+(?:e[-+]?\d+)?/gi)
  if (!tokens || tokens.length === 0) return []

  const raw: Point2D[] = []
  let i = 0
  let cmd = ''

  while (i < tokens.length) {
    const token = tokens[i]
    if (token === 'M' || token === 'L' || token === 'Q') {
      cmd = token
      i++
      continue
    }

    if (cmd === 'M') {
      const x = Number(tokens[i])
      const y = Number(tokens[i + 1])
      i += 2
      if (Number.isFinite(x) && Number.isFinite(y)) raw.push({ x, y })
      cmd = 'L'
    } else if (cmd === 'L') {
      const x = Number(tokens[i])
      const y = Number(tokens[i + 1])
      i += 2
      // Skip the L command right before a Q bend (the Q control point is the true corner)
      const nextToken = tokens[i]
      if (nextToken !== 'Q' && Number.isFinite(x) && Number.isFinite(y)) {
        raw.push({ x, y })
      }
    } else if (cmd === 'Q') {
      const cx = Number(tokens[i])
      const cy = Number(tokens[i + 1])
      i += 4 // skip ex, ey
      if (Number.isFinite(cx) && Number.isFinite(cy)) {
        raw.push({ x: cx, y: cy })
      }
    } else {
      i++
    }
  }

  return simplifyOrthogonalPoints(raw)
}

function simplifyOrthogonalPoints(pts: Point2D[]): Point2D[] {
  if (pts.length <= 2) return pts.map((p) => ({ x: p.x, y: p.y }))

  // 1. Remove consecutive near-duplicate points
  const dedup: Point2D[] = [{ x: pts[0].x, y: pts[0].y }]
  for (let i = 1; i < pts.length; i++) {
    const prev = dedup[dedup.length - 1]
    if (Math.hypot(pts[i].x - prev.x, pts[i].y - prev.y) >= 0.5) {
      dedup.push({ x: pts[i].x, y: pts[i].y })
    }
  }
  if (dedup.length <= 2) return dedup

  // 2. Remove redundant collinear middle points
  const simplified: Point2D[] = [dedup[0]]
  for (let i = 1; i < dedup.length - 1; i++) {
    const prev = simplified[simplified.length - 1]
    const curr = dedup[i]
    const next = dedup[i + 1]
    const sameX = Math.abs(prev.x - curr.x) < 0.5 && Math.abs(curr.x - next.x) < 0.5
    const sameY = Math.abs(prev.y - curr.y) < 0.5 && Math.abs(curr.y - next.y) < 0.5
    if (sameX || sameY) continue
    simplified.push(curr)
  }
  simplified.push(dedup[dedup.length - 1])
  return simplified
}

export function pointAtFraction(polyline: Point2D[], fraction: number): Point2D {
  if (polyline.length === 0) return { x: 0, y: 0 }
  if (polyline.length === 1) return polyline[0]

  const clamped = Math.max(0, Math.min(1, fraction))
  let totalLen = 0
  const segLens: number[] = []
  for (let i = 0; i < polyline.length - 1; i++) {
    const len = Math.hypot(polyline[i + 1].x - polyline[i].x, polyline[i + 1].y - polyline[i].y)
    segLens.push(len)
    totalLen += len
  }

  if (totalLen < 1e-6) {
    return polyline[0]
  }

  const targetDist = clamped * totalLen
  let acc = 0
  for (let i = 0; i < segLens.length; i++) {
    const segLen = segLens[i]
    if (acc + segLen >= targetDist || i === segLens.length - 1) {
      const localT = segLen > 1e-6 ? (targetDist - acc) / segLen : 0
      return {
        x: polyline[i].x + (polyline[i + 1].x - polyline[i].x) * localT,
        y: polyline[i].y + (polyline[i + 1].y - polyline[i].y) * localT,
      }
    }
    acc += segLen
  }

  return polyline[polyline.length - 1]
}

function polylineLength(polyline: Point2D[]): number {
  let total = 0
  for (let i = 0; i < polyline.length - 1; i++) {
    total += Math.hypot(polyline[i + 1].x - polyline[i].x, polyline[i + 1].y - polyline[i].y)
  }
  return total
}

function pointAtDistanceWithOffset(
  polyline: Point2D[],
  distanceFromStart: number,
  normalOffset: number,
): Point2D {
  if (polyline.length === 0) return { x: 0, y: 0 }
  if (polyline.length === 1) return polyline[0]

  const totalLen = polylineLength(polyline)
  if (totalLen < 1e-6) return polyline[0]

  const clamped = Math.max(0, Math.min(totalLen, distanceFromStart))
  let acc = 0
  for (let i = 0; i < polyline.length - 1; i++) {
    const a = polyline[i]
    const b = polyline[i + 1]
    const dx = b.x - a.x
    const dy = b.y - a.y
    const segLen = Math.hypot(dx, dy)
    if (acc + segLen >= clamped || i === polyline.length - 2) {
      const localT = segLen > 1e-6 ? (clamped - acc) / segLen : 0
      const px = a.x + dx * localT
      const py = a.y + dy * localT
      if (segLen > 1e-6 && normalOffset !== 0) {
        let nx = -dy / segLen
        let ny = dx / segLen
        if (ny > 0.2) {
          nx = -nx
          ny = -ny
        }
        return { x: px + nx * normalOffset, y: py + ny * normalOffset }
      }
      return { x: px, y: py }
    }
    acc += segLen
  }
  return polyline[polyline.length - 1]
}

function computeEndLabelPositions(
  sampled: Point2D[],
  fallbackStart: Point2D,
  fallbackEnd: Point2D,
): { sourceEndLabel: Point2D; targetEndLabel: Point2D } {
  const poly = sampled.length >= 2 ? sampled : [fallbackStart, fallbackEnd]
  const totalLen = polylineLength(poly)
  const dist = Math.min(28, Math.max(14, totalLen * 0.18))
  return {
    sourceEndLabel: pointAtDistanceWithOffset(poly, dist, 14),
    targetEndLabel: pointAtDistanceWithOffset(poly, Math.max(0, totalLen - dist), 14),
  }
}

function computeStaggeredLabelFraction(parallelIndex: number, parallelCount: number): number {
  if (parallelCount <= 1) return 0.5
  const centered = parallelIndex - (parallelCount - 1) / 2
  const spread = Math.min(0.48, 0.24 * (parallelCount - 1))
  const normalized = parallelCount > 1 ? centered / ((parallelCount - 1) / 2) : 0
  return Math.max(0.24, Math.min(0.76, 0.5 + normalized * (spread / 2)))
}

/**
 * Finds the best segment index at which to insert a new waypoint (e.g. on edge double-click).
 */
export function findBestWaypointInsertIndex(
  start: Point2D,
  waypoints: EdgeWaypointDto[],
  end: Point2D,
  clickPoint: Point2D,
): number {
  const pts: Point2D[] = [start, ...waypoints, end]
  let bestIdx = 0
  let bestDistSq = Number.POSITIVE_INFINITY

  for (let i = 0; i < pts.length - 1; i++) {
    const a = pts[i]
    const b = pts[i + 1]
    const abx = b.x - a.x
    const aby = b.y - a.y
    const abLenSq = abx * abx + aby * aby
    const t =
      abLenSq > 1e-6
        ? Math.max(0, Math.min(1, ((clickPoint.x - a.x) * abx + (clickPoint.y - a.y) * aby) / abLenSq))
        : 0
    const projX = a.x + abx * t
    const projY = a.y + aby * t
    const distSq = (clickPoint.x - projX) ** 2 + (clickPoint.y - projY) ** 2
    if (distSq < bestDistSq) {
      bestDistSq = distSq
      bestIdx = i
    }
  }

  return bestIdx
}

export function snapToGrid(value: number, gridSize = 10): number {
  return Math.round(value / gridSize) * gridSize
}

// =============================================================================
// View-Wide Routing Engine:
// 1. Per-Side Port Distribution (fan-out / fan-in without crossings)
// 2. UML Sequence Diagram Stem-to-Stem Chronological Routing
// 3. Obstacle-Aware Orthogonal Visibility-Grid A*
// 4. Shared Channel / Bus Lane Separation
// 5. Global Edge-Label Collision Avoidance
// =============================================================================

interface Rect2D {
  left: number
  right: number
  top: number
  bottom: number
}

function inflateNode(n: NodeBounds, margin: number): Rect2D {
  return {
    left: n.x - margin,
    right: n.x + n.width + margin,
    top: n.y - margin,
    bottom: n.y + n.height + margin,
  }
}

function pointInsideRect(pt: Point2D, r: Rect2D): boolean {
  return pt.x > r.left && pt.x < r.right && pt.y > r.top && pt.y < r.bottom
}

function segmentIntersectsRect(a: Point2D, b: Point2D, r: Rect2D): boolean {
  // Fast axis-aligned paths
  if (Math.abs(a.y - b.y) < 0.5) {
    const y = (a.y + b.y) / 2
    if (y <= r.top || y >= r.bottom) return false
    const minX = Math.min(a.x, b.x)
    const maxX = Math.max(a.x, b.x)
    return maxX > r.left && minX < r.right
  }
  if (Math.abs(a.x - b.x) < 0.5) {
    const x = (a.x + b.x) / 2
    if (x <= r.left || x >= r.right) return false
    const minY = Math.min(a.y, b.y)
    const maxY = Math.max(a.y, b.y)
    return maxY > r.top && minY < r.bottom
  }

  // General Liang-Barsky fallback for diagonal segments
  const dx = b.x - a.x
  const dy = b.y - a.y
  let t0 = 0
  let t1 = 1
  const p = [-dx, dx, -dy, dy]
  const q = [a.x - r.left, r.right - a.x, a.y - r.top, r.bottom - a.y]
  for (let i = 0; i < 4; i++) {
    if (Math.abs(p[i]) < 1e-9) {
      if (q[i] <= 0) return false
    } else {
      const t = q[i] / p[i]
      if (p[i] < 0) {
        if (t > t1) return false
        if (t > t0) t0 = t
      } else {
        if (t < t0) return false
        if (t < t1) t1 = t
      }
    }
  }
  return t0 < t1
}

function polylineCollidesWithObstaclesIndexed(
  pts: Point2D[],
  obstacles: Rect2D[],
  srcBlockIdx: number,
  tgtBlockIdx: number,
  srcRect: Rect2D | null,
  tgtRect: Rect2D | null,
): boolean {
  for (let i = 0; i < pts.length - 1; i++) {
    const a = pts[i]
    const b = pts[i + 1]
    for (let j = 0; j < obstacles.length; j++) {
      if (j === srcBlockIdx || j === tgtBlockIdx) continue
      if (segmentIntersectsRect(a, b, obstacles[j])) return true
    }
    // Check interior segments so path doesn't double back through its own source/target node
    if (i > 0 && srcRect && segmentIntersectsRect(a, b, srcRect)) return true
    if (i < pts.length - 2 && tgtRect && segmentIntersectsRect(a, b, tgtRect)) return true
  }
  return false
}

function computeSmoothStepArgs(
  sx: number,
  sy: number,
  tx: number,
  ty: number,
  sourcePosition: Position,
  targetPosition: Position,
  parallelCount: number,
  parallelIndex: number,
  centeredIndex: number,
): { centerX?: number; centerY?: number; offset: number } {
  const dx = tx - sx
  const dy = ty - sy
  const laneGap = 22
  let centerX: number | undefined
  let centerY: number | undefined
  let offset = 22

  if (parallelCount > 1) {
    if (isOppositeHandles(sourcePosition, targetPosition)) {
      if (isHorizontalHandle(sourcePosition)) {
        const signX = dx === 0 ? 1 : Math.sign(dx)
        const signY = Math.abs(dy) < 4 ? 0 : Math.sign(dy)
        const maxShift = Math.max(0, Math.abs(dx) / 2 - 24)
        const desiredShift = -centeredIndex * laneGap * signX * signY
        const clampedShift = Math.max(-maxShift, Math.min(maxShift, desiredShift))
        centerX = (sx + tx) / 2 + clampedShift
        offset = 22 + Math.abs(centeredIndex) * 10
      } else {
        const signX = Math.abs(dx) < 4 ? 0 : Math.sign(dx)
        const signY = dy === 0 ? 1 : Math.sign(dy)
        const maxShift = Math.max(0, Math.abs(dy) / 2 - 24)
        const desiredShift = -centeredIndex * laneGap * signX * signY
        const clampedShift = Math.max(-maxShift, Math.min(maxShift, desiredShift))
        centerY = (sy + ty) / 2 + clampedShift
        offset = 22 + Math.abs(centeredIndex) * 10
      }
    } else if (sourcePosition === targetPosition) {
      offset = 26 + parallelIndex * 20
    } else {
      offset = 22 + parallelIndex * 14
    }
  }

  return { centerX, centerY, offset }
}

function buildBaseVisibilityGrid(blockingNodes: NodeRoutingInfo[]): {
  baseXs: number[]
  baseYs: number[]
  midXs: Set<number>
  midYs: Set<number>
} {
  const MARGIN = 16
  const rawXs: Array<{ v: number; isMid: boolean }> = []
  const rawYs: Array<{ v: number; isMid: boolean }> = []

  if (blockingNodes.length === 0) {
    return { baseXs: [], baseYs: [], midXs: new Set(), midYs: new Set() }
  }

  let minX = Infinity
  let maxX = -Infinity
  let minY = Infinity
  let maxY = -Infinity

  const xIntervals: Array<[number, number]> = []
  const yIntervals: Array<[number, number]> = []

  for (const n of blockingNodes) {
    const l = n.x
    const r = n.x + n.width
    const t = n.y
    const b = n.y + n.height
    minX = Math.min(minX, l)
    maxX = Math.max(maxX, r)
    minY = Math.min(minY, t)
    maxY = Math.max(maxY, b)
    rawXs.push({ v: Math.round(l - MARGIN), isMid: false }, { v: Math.round(r + MARGIN), isMid: false })
    rawYs.push({ v: Math.round(t - MARGIN), isMid: false }, { v: Math.round(b + MARGIN), isMid: false })
    xIntervals.push([l, r])
    yIntervals.push([t, b])
  }

  // Outer perimeter escape lanes
  rawXs.push({ v: Math.round(minX - 52), isMid: true }, { v: Math.round(maxX + 52), isMid: true })
  rawYs.push({ v: Math.round(minY - 52), isMid: true }, { v: Math.round(maxY + 52), isMid: true })

  // Compute clean gap midlines along X and Y so paths glide through corridor centers
  const addMidlines = (
    intervals: Array<[number, number]>,
    target: Array<{ v: number; isMid: boolean }>,
  ) => {
    const sorted = [...intervals].sort((a, b) => a[0] - b[0] || a[1] - b[1])
    const merged: Array<[number, number]> = []
    for (const iv of sorted) {
      if (merged.length === 0 || iv[0] > merged[merged.length - 1][1]) {
        merged.push([iv[0], iv[1]])
      } else {
        merged[merged.length - 1][1] = Math.max(merged[merged.length - 1][1], iv[1])
      }
    }
    for (let i = 0; i < merged.length - 1; i++) {
      const gapStart = merged[i][1]
      const gapEnd = merged[i + 1][0]
      if (gapEnd - gapStart >= 14) {
        target.push({ v: Math.round((gapStart + gapEnd) / 2), isMid: true })
      }
    }
  }

  addMidlines(xIntervals, rawXs)
  addMidlines(yIntervals, rawYs)

  const compactCoords = (items: Array<{ v: number; isMid: boolean }>, tol = 8) => {
    items.sort((a, b) => a.v - b.v)
    const vals: number[] = []
    const mids = new Set<number>()
    for (const item of items) {
      if (vals.length === 0) {
        vals.push(item.v)
        if (item.isMid) mids.add(item.v)
      } else {
        const last = vals[vals.length - 1]
        if (item.v - last < tol) {
          if (item.isMid && !mids.has(last)) {
            vals[vals.length - 1] = item.v
            mids.add(item.v)
          }
        } else {
          vals.push(item.v)
          if (item.isMid) mids.add(item.v)
        }
      }
    }
    return { vals, mids }
  }

  const cx = compactCoords(rawXs, 8)
  const cy = compactCoords(rawYs, 8)
  return { baseXs: cx.vals, baseYs: cy.vals, midXs: cx.mids, midYs: cy.mids }
}

class MinHeap {
  private keys: number[] = []
  private fs: number[] = []
  private _size = 0

  get size(): number {
    return this._size
  }

  clear(): void {
    this._size = 0
  }

  push(key: number, f: number): void {
    const keys = this.keys
    const fs = this.fs
    let i = this._size++
    keys[i] = key
    fs[i] = f
    while (i > 0) {
      const p = (i - 1) >> 1
      if (fs[p] <= fs[i]) break
      const tk = keys[p]
      const tf = fs[p]
      keys[p] = keys[i]
      fs[p] = fs[i]
      keys[i] = tk
      fs[i] = tf
      i = p
    }
  }

  popKey(): number {
    const keys = this.keys
    const fs = this.fs
    const top = keys[0]
    const lastIdx = --this._size
    if (lastIdx > 0) {
      keys[0] = keys[lastIdx]
      fs[0] = fs[lastIdx]
      let i = 0
      while (true) {
        const l = (i << 1) + 1
        if (l >= lastIdx) break
        const r = l + 1
        let smallest = l
        if (r < lastIdx && fs[r] < fs[l]) smallest = r
        if (fs[smallest] >= fs[i]) break
        const tk = keys[i]
        const tf = fs[i]
        keys[i] = keys[smallest]
        fs[i] = fs[smallest]
        keys[smallest] = tk
        fs[smallest] = tf
        i = smallest
      }
    }
    return top
  }
}

class AStarWorkspace {
  gScore = new Float64Array(0)
  cameFrom = new Int32Array(0)
  closedStamp = new Uint32Array(0)
  seenStamp = new Uint32Array(0)
  visitStamp = 0
  heap = new MinHeap()

  prepare(totalStates: number): number {
    if (this.gScore.length < totalStates) {
      const cap = Math.max(totalStates, Math.ceil(totalStates * 1.25))
      this.gScore = new Float64Array(cap)
      this.cameFrom = new Int32Array(cap)
      this.closedStamp = new Uint32Array(cap)
      this.seenStamp = new Uint32Array(cap)
    }
    this.visitStamp++
    if (this.visitStamp >= 0xffff_fffe) {
      this.closedStamp.fill(0)
      this.seenStamp.fill(0)
      this.visitStamp = 1
    }
    this.heap.clear()
    return this.visitStamp
  }
}

function packCorridorKey(isVertical: boolean, bucket: number, segIdx: number): number {
  return bucket * 131072 + (isVertical ? 65536 : 0) + (segIdx & 0xffff)
}

function upperBound(sorted: number[], value: number): number {
  let lo = 0
  let hi = sorted.length
  while (lo < hi) {
    const mid = (lo + hi) >> 1
    if (sorted[mid] <= value) lo = mid + 1
    else hi = mid
  }
  return lo
}

function lowerBound(sorted: number[], value: number): number {
  let lo = 0
  let hi = sorted.length
  while (lo < hi) {
    const mid = (lo + hi) >> 1
    if (sorted[mid] < value) lo = mid + 1
    else hi = mid
  }
  return lo
}

interface GridObstacleIndex {
  rects: Rect2D[]
  baseXs: number[]
  baseYs: number[]
  bnx: number
  bny: number
  hSegsPerRow: number
  vSegsPerCol: number
  hCount: Uint16Array
  hId1: Int32Array
  hId2: Int32Array
  vCount: Uint16Array
  vId1: Int32Array
  vId2: Int32Array
}

function buildGridObstacleIndex(
  blockingNodes: NodeRoutingInfo[],
  baseXs: number[],
  baseYs: number[],
  margin: number,
): GridObstacleIndex {
  const m = blockingNodes.length
  const rects = new Array<Rect2D>(m)
  for (let i = 0; i < m; i++) {
    rects[i] = inflateNode(blockingNodes[i], margin)
  }

  const bnx = baseXs.length
  const bny = baseYs.length
  const hSegsPerRow = Math.max(0, bnx - 1)
  const vSegsPerCol = Math.max(0, bny - 1)

  const hLen = bny * hSegsPerRow
  const hCount = new Uint16Array(hLen)
  const hId1 = new Int32Array(hLen)
  const hId2 = new Int32Array(hLen)
  hId1.fill(-1)
  hId2.fill(-1)

  const vLen = bnx * vSegsPerCol
  const vCount = new Uint16Array(vLen)
  const vId1 = new Int32Array(vLen)
  const vId2 = new Int32Array(vLen)
  vId1.fill(-1)
  vId2.fill(-1)

  if (bnx >= 2 && bny >= 2) {
    for (let idx = 0; idx < m; idx++) {
      const r = rects[idx]

      // Horizontal segments along baseYs[byi] spanning [baseXs[bxi], baseXs[bxi + 1]]
      const hByStart = upperBound(baseYs, r.top)
      const hByEnd = lowerBound(baseYs, r.bottom)
      const hBxStart = Math.max(0, upperBound(baseXs, r.left) - 1)
      const hBxEnd = Math.min(hSegsPerRow, lowerBound(baseXs, r.right))
      for (let byi = hByStart; byi < hByEnd; byi++) {
        const rowOffset = byi * hSegsPerRow
        for (let bxi = hBxStart; bxi < hBxEnd; bxi++) {
          const cell = rowOffset + bxi
          const c = hCount[cell]
          if (c === 0) hId1[cell] = idx
          else if (c === 1) hId2[cell] = idx
          hCount[cell] = c + 1
        }
      }

      // Vertical segments along baseXs[bxi] spanning [baseYs[byi], baseYs[byi + 1]]
      const vBxStart = upperBound(baseXs, r.left)
      const vBxEnd = lowerBound(baseXs, r.right)
      const vByStart = Math.max(0, upperBound(baseYs, r.top) - 1)
      const vByEnd = Math.min(vSegsPerCol, lowerBound(baseYs, r.bottom))
      for (let bxi = vBxStart; bxi < vBxEnd; bxi++) {
        const colOffset = bxi * vSegsPerCol
        for (let byi = vByStart; byi < vByEnd; byi++) {
          const cell = colOffset + byi
          const c = vCount[cell]
          if (c === 0) vId1[cell] = idx
          else if (c === 1) vId2[cell] = idx
          vCount[cell] = c + 1
        }
      }
    }
  }

  return {
    rects,
    baseXs,
    baseYs,
    bnx,
    bny,
    hSegsPerRow,
    vSegsPerCol,
    hCount,
    hId1,
    hId2,
    vCount,
    vId1,
    vId2,
  }
}

class SpatialRectGrid {
  private readonly cellSize: number
  private readonly cells = new Map<number, number[]>()
  private readonly rects: Rect2D[] = []
  private seenStamp = new Uint32Array(0)
  private stamp = 0

  constructor(cellSize = 128) {
    this.cellSize = cellSize
  }

  private cellKey(cx: number, cy: number): number {
    return (cy + 65536) * 131072 + (cx + 65536)
  }

  add(rect: Rect2D): void {
    const idx = this.rects.length
    this.rects.push(rect)
    if (this.seenStamp.length <= idx) {
      const next = new Uint32Array(Math.max(64, this.rects.length * 2))
      next.set(this.seenStamp)
      this.seenStamp = next
    }
    const cs = this.cellSize
    const x0 = Math.floor(rect.left / cs)
    const x1 = Math.floor(rect.right / cs)
    const y0 = Math.floor(rect.top / cs)
    const y1 = Math.floor(rect.bottom / cs)
    for (let cy = y0; cy <= y1; cy++) {
      for (let cx = x0; cx <= x1; cx++) {
        const k = this.cellKey(cx, cy)
        let bucket = this.cells.get(k)
        if (!bucket) {
          bucket = []
          this.cells.set(k, bucket)
        }
        bucket.push(idx)
      }
    }
  }

  overlapPenalty(query: Rect2D, basePenalty: number, areaWeight: number): number {
    if (this.rects.length === 0) return 0
    let total = 0
    let s = ++this.stamp
    if (s >= 0xffff_fffe) {
      this.seenStamp.fill(0)
      s = 1
      this.stamp = 1
    }
    const cs = this.cellSize
    const x0 = Math.floor(query.left / cs)
    const x1 = Math.floor(query.right / cs)
    const y0 = Math.floor(query.top / cs)
    const y1 = Math.floor(query.bottom / cs)
    const rects = this.rects
    const seen = this.seenStamp
    for (let cy = y0; cy <= y1; cy++) {
      for (let cx = x0; cx <= x1; cx++) {
        const bucket = this.cells.get(this.cellKey(cx, cy))
        if (!bucket) continue
        for (let i = 0; i < bucket.length; i++) {
          const idx = bucket[i]
          if (seen[idx] === s) continue
          seen[idx] = s
          const r = rects[idx]
          const ox = Math.min(query.right, r.right) - Math.max(query.left, r.left)
          if (ox <= 0) continue
          const oy = Math.min(query.bottom, r.bottom) - Math.max(query.top, r.top)
          if (oy <= 0) continue
          total += basePenalty + ox * oy * areaWeight
        }
      }
    }
    return total
  }
}

function mergeSortedUnique(base: number[], extras: number[]): number[] {
  const sortedExtras = [...extras].sort((a, b) => a - b)
  const out: number[] = []
  const pushUnique = (v: number) => {
    if (out.length === 0 || Math.abs(v - out[out.length - 1]) >= 0.5) {
      out.push(v)
    }
  }
  let bi = 0
  let ei = 0
  while (bi < base.length && ei < sortedExtras.length) {
    if (base[bi] <= sortedExtras[ei]) {
      pushUnique(base[bi++])
    } else {
      pushUnique(sortedExtras[ei++])
    }
  }
  while (bi < base.length) pushUnique(base[bi++])
  while (ei < sortedExtras.length) pushUnique(sortedExtras[ei++])
  return out
}

function findNearestIndex(sorted: number[], value: number): number {
  let lo = 0
  let hi = sorted.length - 1
  while (lo < hi) {
    const mid = (lo + hi) >> 1
    if (sorted[mid] < value) lo = mid + 1
    else hi = mid
  }
  if (lo > 0 && Math.abs(sorted[lo - 1] - value) < Math.abs(sorted[lo] - value)) {
    return lo - 1
  }
  return lo
}

function mapCoordsToBase(
  coords: number[],
  base: number[],
): { toBase: Int32Array; segBase: Int32Array; segExact: Uint8Array } {
  const n = coords.length
  const bn = base.length
  const toBase = new Int32Array(n)
  toBase.fill(-1)
  let bi = 0
  for (let i = 0; i < n; i++) {
    const v = coords[i]
    while (bi < bn && base[bi] < v) bi++
    if (bi < bn && base[bi] === v) {
      toBase[i] = bi
    }
  }

  const segCount = Math.max(0, n - 1)
  const segBase = new Int32Array(segCount)
  const segExact = new Uint8Array(segCount)
  segBase.fill(-1)
  let segBi = 0
  for (let i = 0; i < segCount; i++) {
    const b0 = toBase[i]
    if (b0 >= 0 && toBase[i + 1] === b0 + 1) {
      segBase[i] = b0
      segExact[i] = 1
      segBi = b0
    } else {
      const c0 = coords[i]
      const c1 = coords[i + 1]
      while (segBi + 1 < bn && base[segBi + 1] < c1) segBi++
      if (segBi + 1 < bn && base[segBi] <= c0 && c1 <= base[segBi + 1]) {
        segBase[i] = segBi
      } else if (segBi > 0 && base[segBi - 1] <= c0 && c1 <= base[segBi]) {
        segBase[i] = segBi - 1
      }
    }
  }
  return { toBase, segBase, segExact }
}

function runOrthogonalAStar(
  start: Point2D,
  end: Point2D,
  srcHandle: EdgeHandleId,
  tgtHandle: EdgeHandleId,
  gridIndex: GridObstacleIndex,
  midXs: Set<number>,
  midYs: Set<number>,
  srcIdx: number,
  tgtIdx: number,
  srcNode: NodeBounds,
  tgtNode: NodeBounds,
  usedCorridors: Map<number, number>,
  ws: AStarWorkspace,
): Point2D[] | null {
  const { rects, baseXs, baseYs, hSegsPerRow, vSegsPerCol, hCount, hId1, hId2, vCount, vId1, vId2 } =
    gridIndex
  const srcInner = inflateNode(srcNode, -2)
  const tgtInner = inflateNode(tgtNode, -2)

  // Find clean stub points right outside source and target handles
  const pickStub = (anchor: Point2D, handle: EdgeHandleId): Point2D => {
    for (const d of [20, 12, 6]) {
      const cand = pushOutFromHandle(anchor, handle, d)
      let hit = false
      for (let i = 0; i < rects.length; i++) {
        if (i === srcIdx || i === tgtIdx) continue
        if (pointInsideRect(cand, rects[i])) {
          hit = true
          break
        }
      }
      if (!hit) return cand
    }
    return pushOutFromHandle(anchor, handle, 4)
  }

  const startStub = pickStub(start, srcHandle)
  const endStub = pickStub(end, tgtHandle)

  const xs = mergeSortedUnique(baseXs, [start.x, startStub.x, endStub.x, end.x])
  const ys = mergeSortedUnique(baseYs, [start.y, startStub.y, endStub.y, end.y])
  const nx = xs.length
  const ny = ys.length
  if (nx === 0 || ny === 0) return null

  const sxi = findNearestIndex(xs, startStub.x)
  const syi = findNearestIndex(ys, startStub.y)
  const txi = findNearestIndex(xs, endStub.x)
  const tyi = findNearestIndex(ys, endStub.y)

  const srcPrefDir = srcHandle === 'left' || srcHandle === 'right' ? 1 : 2
  const tgtPrefDir = tgtHandle === 'left' || tgtHandle === 'right' ? 1 : 2

  const xMap = mapCoordsToBase(xs, baseXs)
  const yMap = mapCoordsToBase(ys, baseYs)
  const xToBase = xMap.toBase
  const xSegBase = xMap.segBase
  const xSegExact = xMap.segExact
  const yToBase = yMap.toBase
  const ySegBase = yMap.segBase
  const ySegExact = yMap.segExact

  const rowRectCache = new Map<number, number[]>()
  const colRectCache = new Map<number, number[]>()

  const getRowRects = (yi: number, y: number): number[] => {
    let list = rowRectCache.get(yi)
    if (!list) {
      list = []
      for (let i = 0; i < rects.length; i++) {
        if (i === srcIdx || i === tgtIdx) continue
        const r = rects[i]
        if (y > r.top && y < r.bottom) list.push(i)
      }
      rowRectCache.set(yi, list)
    }
    return list
  }

  const getColRects = (xi: number, x: number): number[] => {
    let list = colRectCache.get(xi)
    if (!list) {
      list = []
      for (let i = 0; i < rects.length; i++) {
        if (i === srcIdx || i === tgtIdx) continue
        const r = rects[i]
        if (x > r.left && x < r.right) list.push(i)
      }
      colRectCache.set(xi, list)
    }
    return list
  }

  const isHorizontalBlocked = (xiMin: number, yi: number): boolean => {
    const x0 = xs[xiMin]
    const x1 = xs[xiMin + 1]
    const y = ys[yi]
    if (y > srcInner.top && y < srcInner.bottom && x1 > srcInner.left && x0 < srcInner.right) {
      return true
    }
    if (y > tgtInner.top && y < tgtInner.bottom && x1 > tgtInner.left && x0 < tgtInner.right) {
      return true
    }

    const byi = yToBase[yi]
    if (byi >= 0) {
      const bxi = xSegBase[xiMin]
      if (bxi >= 0) {
        const cell = byi * hSegsPerRow + bxi
        const c = hCount[cell]
        if (c === 0) return false
        if (xSegExact[xiMin] === 1) {
          if (c === 1) {
            const id1 = hId1[cell]
            return id1 !== srcIdx && id1 !== tgtIdx
          }
          if (c === 2) {
            const id1 = hId1[cell]
            const id2 = hId2[cell]
            return (id1 !== srcIdx && id1 !== tgtIdx) || (id2 !== srcIdx && id2 !== tgtIdx)
          }
          return true
        }
        if (c <= 2) {
          const id1 = hId1[cell]
          if (id1 !== srcIdx && id1 !== tgtIdx) {
            const r1 = rects[id1]
            if (x1 > r1.left && x0 < r1.right) return true
          }
          if (c === 2) {
            const id2 = hId2[cell]
            if (id2 !== srcIdx && id2 !== tgtIdx) {
              const r2 = rects[id2]
              if (x1 > r2.left && x0 < r2.right) return true
            }
          }
          return false
        }
      }
    }

    const list = getRowRects(yi, y)
    for (let i = 0; i < list.length; i++) {
      const r = rects[list[i]]
      if (x1 > r.left && x0 < r.right) return true
    }
    return false
  }

  const isVerticalBlocked = (xi: number, yiMin: number): boolean => {
    const x = xs[xi]
    const y0 = ys[yiMin]
    const y1 = ys[yiMin + 1]
    if (x > srcInner.left && x < srcInner.right && y1 > srcInner.top && y0 < srcInner.bottom) {
      return true
    }
    if (x > tgtInner.left && x < tgtInner.right && y1 > tgtInner.top && y0 < tgtInner.bottom) {
      return true
    }

    const bxi = xToBase[xi]
    if (bxi >= 0) {
      const byi = ySegBase[yiMin]
      if (byi >= 0) {
        const cell = bxi * vSegsPerCol + byi
        const c = vCount[cell]
        if (c === 0) return false
        if (ySegExact[yiMin] === 1) {
          if (c === 1) {
            const id1 = vId1[cell]
            return id1 !== srcIdx && id1 !== tgtIdx
          }
          if (c === 2) {
            const id1 = vId1[cell]
            const id2 = vId2[cell]
            return (id1 !== srcIdx && id1 !== tgtIdx) || (id2 !== srcIdx && id2 !== tgtIdx)
          }
          return true
        }
        if (c <= 2) {
          const id1 = vId1[cell]
          if (id1 !== srcIdx && id1 !== tgtIdx) {
            const r1 = rects[id1]
            if (y1 > r1.top && y0 < r1.bottom) return true
          }
          if (c === 2) {
            const id2 = vId2[cell]
            if (id2 !== srcIdx && id2 !== tgtIdx) {
              const r2 = rects[id2]
              if (y1 > r2.top && y0 < r2.bottom) return true
            }
          }
          return false
        }
      }
    }

    const list = getColRects(xi, x)
    for (let i = 0; i < list.length; i++) {
      const r = rects[list[i]]
      if (y1 > r.top && y0 < r.bottom) return true
    }
    return false
  }

  // State index: ((yi * nx + xi) * 3 + dir), dir in {0: start, 1: horiz, 2: vert}
  const totalStates = nx * ny * 3
  const stamp = ws.prepare(totalStates)
  const { gScore, cameFrom, closedStamp, seenStamp, heap } = ws

  const encode = (xi: number, yi: number, dir: number) => (yi * nx + xi) * 3 + dir
  const goalX = xs[txi]
  const goalY = ys[tyi]

  const startKey = encode(sxi, syi, 0)
  seenStamp[startKey] = stamp
  gScore[startKey] = 0
  cameFrom[startKey] = -1
  heap.push(startKey, Math.abs(xs[sxi] - goalX) + Math.abs(ys[syi] - goalY))

  let bestGoalKey = -1
  let expansions = 0
  const MAX_EXPANSIONS = 4800

  const dxStep = [1, -1, 0, 0]
  const dyStep = [0, 0, 1, -1]
  const dirStep = [1, 1, 2, 2]

  while (heap.size > 0 && expansions < MAX_EXPANSIONS) {
    const curKey = heap.popKey()
    if (closedStamp[curKey] === stamp) continue
    closedStamp[curKey] = stamp
    expansions++

    const curDir = curKey % 3
    const cell = (curKey - curDir) / 3
    const xi = cell % nx
    const yi = (cell - xi) / nx

    if (xi === txi && yi === tyi) {
      bestGoalKey = curKey
      break
    }

    const curG = gScore[curKey]
    const cx = xs[xi]
    const cy = ys[yi]
    const cyMidPenalty = !midYs.has(Math.round(cy)) ? 12 : 0
    const cxMidPenalty = !midXs.has(Math.round(cx)) ? 12 : 0
    const hBucket = Math.round(cy / 8)
    const vBucket = Math.round(cx / 8)

    for (let d = 0; d < 4; d++) {
      const nxi = xi + dxStep[d]
      const nyi = yi + dyStep[d]
      if (nxi < 0 || nxi >= nx || nyi < 0 || nyi >= ny) continue

      const nextDir = dirStep[d]
      const nextKey = encode(nxi, nyi, nextDir)
      if (closedStamp[nextKey] === stamp) continue

      if (nextDir === 1) {
        if (isHorizontalBlocked(xi < nxi ? xi : nxi, yi)) continue
      } else {
        if (isVerticalBlocked(xi, yi < nyi ? yi : nyi)) continue
      }

      const nxCoord = xs[nxi]
      const nyCoord = ys[nyi]
      let stepCost = Math.abs(nxCoord - cx) + Math.abs(nyCoord - cy)

      // Strongly penalize bends so routes stay crisp & minimal
      if (curDir !== 0 && curDir !== nextDir) {
        stepCost += 95
      } else if (curDir === 0 && nextDir !== srcPrefDir) {
        stepCost += 35
      }

      // Slight preference for entering endStub along the handle's natural axis
      if (nxi === txi && nyi === tyi && nextDir !== tgtPrefDir) {
        stepCost += 35
      }

      // Slight preference for centered whitespace corridors over hugging obstacle edges
      if (nextDir === 1) {
        stepCost += cyMidPenalty
      } else {
        stepCost += cxMidPenalty
      }

      // Gently discourage reusing the exact same corridor segment when alternatives exist
      const corridorKey =
        nextDir === 1
          ? packCorridorKey(false, hBucket, xi < nxi ? xi : nxi)
          : packCorridorKey(true, vBucket, yi < nyi ? yi : nyi)
      const usage = usedCorridors.get(corridorKey) ?? 0
      if (usage > 0) {
        stepCost += Math.min(180, usage * 42)
      }

      const tentativeG = curG + stepCost
      const prevG = seenStamp[nextKey] === stamp ? gScore[nextKey] : Infinity
      if (tentativeG < prevG) {
        seenStamp[nextKey] = stamp
        gScore[nextKey] = tentativeG
        cameFrom[nextKey] = curKey
        const h = Math.abs(nxCoord - goalX) + Math.abs(nyCoord - goalY)
        heap.push(nextKey, tentativeG + h)
      }
    }
  }

  if (bestGoalKey === -1) return null

  const rev: Point2D[] = []
  let k = bestGoalKey
  while (k !== -1) {
    const dir = k % 3
    const cell = (k - dir) / 3
    const xi = cell % nx
    const yi = (cell - xi) / nx
    rev.push({ x: xs[xi], y: ys[yi] })
    k = cameFrom[k]
  }
  rev.reverse()

  // Record corridor usage for subsequent edges
  for (let i = 0; i < rev.length - 1; i++) {
    const a = rev[i]
    const b = rev[i + 1]
    if (Math.abs(a.y - b.y) < 0.5) {
      const bucket = Math.round(a.y / 8)
      const xiA = findNearestIndex(xs, Math.min(a.x, b.x))
      const xiB = findNearestIndex(xs, Math.max(a.x, b.x))
      for (let xi = xiA; xi < xiB; xi++) {
        const key = packCorridorKey(false, bucket, xi)
        usedCorridors.set(key, (usedCorridors.get(key) ?? 0) + 1)
      }
    } else if (Math.abs(a.x - b.x) < 0.5) {
      const bucket = Math.round(a.x / 8)
      const yiA = findNearestIndex(ys, Math.min(a.y, b.y))
      const yiB = findNearestIndex(ys, Math.max(a.y, b.y))
      for (let yi = yiA; yi < yiB; yi++) {
        const key = packCorridorKey(true, bucket, yi)
        usedCorridors.set(key, (usedCorridors.get(key) ?? 0) + 1)
      }
    }
  }

  return simplifyOrthogonalPoints([start, ...rev, end])
}

/**
 * Separates overlapping interior horizontal/vertical tracks that share the exact same corridor
 * (e.g. multiple ValueStream -> Capability edges merging onto one horizontal line) into clean
 * parallel PCB-style lanes without hitting nearby cards.
 */
function separateSharedChannels(
  polylines: Map<string, Point2D[]>,
  eligibleIds: string[],
  blockingNodes: NodeRoutingInfo[],
  modifiedIds?: Set<string>,
): void {
  const OBSTACLE_PAD = 9
  const LANE_GAP = 10
  const nodesByX = [...blockingNodes].sort((a, b) => a.x - b.x)
  const nodesByY = [...blockingNodes].sort((a, b) => a.y - b.y)

  interface SegRef {
    edgeId: string
    segIdx: number
    coord: number
    minSpan: number
    maxSpan: number
    turnBias: number
    minLimit: number
    maxLimit: number
  }

  const runAxis = (horizontal: boolean) => {
    const segs: SegRef[] = []

    for (const edgeId of eligibleIds) {
      const pts = polylines.get(edgeId)
      if (!pts || pts.length < 4) continue

      for (let i = 1; i < pts.length - 2; i++) {
        const prev = pts[i - 1]
        const a = pts[i]
        const b = pts[i + 1]
        const next = pts[i + 2]

        if (horizontal) {
          if (Math.abs(a.y - b.y) >= 0.5) continue
          const minX = Math.min(a.x, b.x)
          const maxX = Math.max(a.x, b.x)
          if (maxX - minX < 10) continue
          // Both adjacent segments must be strictly vertical to preserve orthogonality when shifting Y
          if (Math.abs(prev.x - a.x) >= 0.5 || Math.abs(b.x - next.x) >= 0.5) continue

          // Stay at least 12px away from adjacent bends/anchors along the vertical stubs
          let minLimit = -Infinity
          let maxLimit = Infinity
          if (prev.y < a.y) minLimit = Math.max(minLimit, prev.y + 12)
          else if (prev.y > a.y) maxLimit = Math.min(maxLimit, prev.y - 12)
          if (next.y < b.y) minLimit = Math.max(minLimit, next.y + 12)
          else if (next.y > b.y) maxLimit = Math.min(maxLimit, next.y - 12)

          const turnBias = (prev.y < a.y ? -1 : 1) + (next.y < b.y ? -1 : 1)
          segs.push({
            edgeId,
            segIdx: i,
            coord: a.y,
            minSpan: minX,
            maxSpan: maxX,
            turnBias,
            minLimit,
            maxLimit,
          })
        } else {
          if (Math.abs(a.x - b.x) >= 0.5) continue
          const minY = Math.min(a.y, b.y)
          const maxY = Math.max(a.y, b.y)
          if (maxY - minY < 10) continue
          if (Math.abs(prev.y - a.y) >= 0.5 || Math.abs(b.y - next.y) >= 0.5) continue

          let minLimit = -Infinity
          let maxLimit = Infinity
          if (prev.x < a.x) minLimit = Math.max(minLimit, prev.x + 12)
          else if (prev.x > a.x) maxLimit = Math.min(maxLimit, prev.x - 12)
          if (next.x < b.x) minLimit = Math.max(minLimit, next.x + 12)
          else if (next.x > b.x) maxLimit = Math.min(maxLimit, next.x - 12)

          const turnBias = (prev.x < a.x ? -1 : 1) + (next.x < b.x ? -1 : 1)
          segs.push({
            edgeId,
            segIdx: i,
            coord: a.x,
            minSpan: minY,
            maxSpan: maxY,
            turnBias,
            minLimit,
            maxLimit,
          })
        }
      }
    }

    if (segs.length < 2) return

    // Group segments sharing nearly the same coordinate (within 5px)
    segs.sort((a, b) => a.coord - b.coord)
    const coordBands: SegRef[][] = []
    for (const s of segs) {
      const lastBand = coordBands[coordBands.length - 1]
      if (!lastBand || Math.abs(s.coord - lastBand[0].coord) > 5) {
        coordBands.push([s])
      } else {
        lastBand.push(s)
      }
    }

    const sortedNodes = horizontal ? nodesByX : nodesByY

    for (const band of coordBands) {
      if (band.length < 2) continue

      // Partition band into overlapping span clusters
      band.sort((a, b) => a.minSpan - b.minSpan || a.maxSpan - b.maxSpan)
      const clusters: SegRef[][] = []
      let current: SegRef[] = [band[0]]
      let curMax = band[0].maxSpan

      for (let i = 1; i < band.length; i++) {
        const seg = band[i]
        if (seg.minSpan <= curMax + 6) {
          current.push(seg)
          curMax = Math.max(curMax, seg.maxSpan)
        } else {
          clusters.push(current)
          current = [seg]
          curMax = seg.maxSpan
        }
      }
      clusters.push(current)

      for (const cluster of clusters) {
        // Distinct edges in this overlapping cluster
        if (cluster.length < 2) continue

        // Deterministic ordering minimizing bends/crossings
        cluster.sort(
          (a, b) =>
            a.turnBias - b.turnBias ||
            (a.minSpan + a.maxSpan) - (b.minSpan + b.maxSpan) ||
            a.edgeId.localeCompare(b.edgeId),
        )

        const baseCoord = cluster.reduce((sum, s) => sum + s.coord, 0) / cluster.length
        let spanStart = Infinity
        let spanEnd = -Infinity
        let stubMin = -Infinity
        let stubMax = Infinity
        for (const s of cluster) {
          if (s.minSpan < spanStart) spanStart = s.minSpan
          if (s.maxSpan > spanEnd) spanEnd = s.maxSpan
          if (s.minLimit > stubMin) stubMin = s.minLimit
          if (s.maxLimit < stubMax) stubMax = s.maxLimit
        }

        // Find tightest collision-free bounds across obstacles in this span
        let safeMin = -Infinity
        let safeMax = Infinity
        for (let ni = 0; ni < sortedNodes.length; ni++) {
          const n = sortedNodes[ni]
          const nSpanMin = horizontal ? n.x : n.y
          if (nSpanMin >= spanEnd + 4) break
          const nSpanMax = horizontal ? n.x + n.width : n.y + n.height
          if (nSpanMax <= spanStart - 4) continue

          const nCoordMin = horizontal ? n.y : n.x
          const nCoordMax = horizontal ? n.y + n.height : n.x + n.width
          if (nCoordMax <= baseCoord + 2) {
            safeMin = Math.max(safeMin, nCoordMax + OBSTACLE_PAD)
          } else if (nCoordMin >= baseCoord - 2) {
            safeMax = Math.min(safeMax, nCoordMin - OBSTACLE_PAD)
          }
        }

        const lower = Math.max(safeMin, stubMin)
        const upper = Math.min(safeMax, stubMax)

        const count = cluster.length
        let gap = LANE_GAP
        let center = baseCoord

        if (Number.isFinite(lower) && Number.isFinite(upper)) {
          const available = upper - lower
          if (available < 8) continue
          gap = Math.min(LANE_GAP, available / Math.max(1, count - 1))
          const halfTotal = ((count - 1) * gap) / 2
          center = Math.max(lower + halfTotal, Math.min(upper - halfTotal, baseCoord))
        } else if (Number.isFinite(lower)) {
          const halfTotal = ((count - 1) * gap) / 2
          center = Math.max(lower + halfTotal, baseCoord)
        } else if (Number.isFinite(upper)) {
          const halfTotal = ((count - 1) * gap) / 2
          center = Math.min(upper - halfTotal, baseCoord)
        }

        for (let idx = 0; idx < count; idx++) {
          const s = cluster[idx]
          const newCoord = Math.round(center + (idx - (count - 1) / 2) * gap)
          const pts = polylines.get(s.edgeId)
          if (!pts) continue
          if (horizontal) {
            if (modifiedIds && Math.round(pts[s.segIdx].y) !== newCoord) {
              modifiedIds.add(s.edgeId)
            }
            pts[s.segIdx].y = newCoord
            pts[s.segIdx + 1].y = newCoord
          } else {
            if (modifiedIds && Math.round(pts[s.segIdx].x) !== newCoord) {
              modifiedIds.add(s.edgeId)
            }
            pts[s.segIdx].x = newCoord
            pts[s.segIdx + 1].x = newCoord
          }
        }
      }
    }
  }

  runAxis(true)
  runAxis(false)
}

function parseSequenceStepOrder(label: string | undefined): number | null {
  if (!label) return null
  const m = label.match(/^\s*(\d+)\s*[:.)\-]/)
  if (!m) return null
  const num = Number(m[1])
  return Number.isFinite(num) ? num : null
}

function estimateLabelBox(label: string): { w: number; h: number } {
  const w = Math.max(46, Math.min(250, Math.round(label.length * 6.5 + 18)))
  return { w, h: 22 }
}

function makeCenteredRect(pt: Point2D, w: number, h: number, pad = 0): Rect2D {
  return {
    left: pt.x - w / 2 - pad,
    right: pt.x + w / 2 + pad,
    top: pt.y - h / 2 - pad,
    bottom: pt.y + h / 2 + pad,
  }
}

/**
 * Full view-level edge routing pass:
 *  - Per-side port distribution (eliminates fan-out/fan-in overlap and reduces crossings)
 *  - Authentic horizontal stem-to-stem UML Sequence message routing
 *  - Obstacle-aware orthogonal visibility-grid A* routing (with container exemptions)
 *  - Shared channel/bus lane separation for multi-edge corridors
 *  - Global label collision avoidance against all cards and other edge labels
 */
export function computeViewEdgeLayout(
  edges: EdgeRoutingInput[],
  nodesById: Map<string, NodeRoutingInfo>,
  viewType?: ViewType,
): ViewEdgeLayoutOutput {
  const results = new Map<string, ViewEdgeRoutingResult>()
  const autoActivationsByLifeline = new Map<string, AutoActivationBar[]>()
  if (edges.length === 0) {
    return { edges: results, sequenceBottomY: null, autoActivationsByLifeline }
  }

  const isSequenceView = viewType === 'UmlSequence'
  const parallelSlots = buildParallelEdgeLayout(edges, nodesById)

  const blockingNodes: NodeRoutingInfo[] = []
  for (const node of nodesById.values()) {
    if (!node.isContainer) blockingNodes.push(node)
  }

  // -------------------------------------------------------------------------
  // 1. Detect & schedule UML Sequence messages (Lifeline & ExecutionSpecification)
  // -------------------------------------------------------------------------
  const sequenceEdgeIds = new Set<string>()
  const sequenceYByEdge = new Map<string, number>()
  let sequenceBottomY: number | null = null

  if (isSequenceView) {
    const seqEdges: Array<{
      edge: EdgeRoutingInput
      step: number | null
      order: number
    }> = []

    const isSeqParticipant = (n: NodeRoutingInfo | undefined): boolean =>
      Boolean(n && (n.isSequenceLifeline || n.isSequenceExecution))

    let maxHeadBottom = 0
    let maxExecBottom = 0
    for (const node of nodesById.values()) {
      if (node.isSequenceLifeline) {
        maxHeadBottom = Math.max(maxHeadBottom, node.y + (node.lifelineHeadHeight ?? 50))
      }
      if (node.isSequenceExecution) {
        maxExecBottom = Math.max(maxExecBottom, node.y + node.height)
      }
    }

    edges.forEach((edge, idx) => {
      const src = nodesById.get(edge.sourceNodeId)
      const tgt = nodesById.get(edge.targetNodeId)
      if (isSeqParticipant(src) && isSeqParticipant(tgt)) {
        sequenceEdgeIds.add(edge.id)
        seqEdges.push({
          edge,
          step: parseSequenceStepOrder(edge.label),
          order: edge.orderIndex ?? idx,
        })
      }
    })

    if (seqEdges.length > 0 || maxExecBottom > 0) {
      seqEdges.sort((a, b) => {
        const aHas = a.step !== null ? 0 : 1
        const bHas = b.step !== null ? 0 : 1
        if (aHas !== bHas) return aHas - bHas
        if (a.step !== null && b.step !== null && a.step !== b.step) return a.step - b.step
        return a.order - b.order
      })

      const ROW_GAP = 40
      let cursorY = maxHeadBottom + 26
      let maxUsedY = Math.max(maxExecBottom, maxHeadBottom + 60)
      const placedSeqMsgs: Array<{ y: number; minX: number; maxX: number }> = []

      const overlapsHorizontally = (minX: number, maxX: number, otherMinX: number, otherMaxX: number) =>
        Math.min(maxX, otherMaxX) - Math.max(minX, otherMinX) > -10

      for (const item of seqEdges) {
        const edge = item.edge
        const src = nodesById.get(edge.sourceNodeId)!
        const tgt = nodesById.get(edge.targetNodeId)!
        const wps = edge.waypoints ?? []
        const isSelf = edge.sourceNodeId === edge.targetNodeId
        const isReply = edge.relationshipType === 'ReplyMessage'
        const srcCx = src.x + src.width / 2
        const tgtCx = tgt.x + tgt.width / 2
        const minX = Math.min(srcCx, tgtCx)
        const maxX = Math.max(srcCx, tgtCx)

        let msgY: number
        if (wps.length === 1 && Number.isFinite(wps[0].y)) {
          // User explicitly positioned this sequence message vertically
          msgY = Math.max(maxHeadBottom + 18, snapToGrid(wps[0].y, 10))
        } else if (src.isSequenceExecution || tgt.isSequenceExecution) {
          // Constrain arrow cleanly within the vertical span of its attached ExecutionSpecification bar(s)
          const pad = 10
          const srcTop = src.y + pad
          const srcBot = Math.max(srcTop, src.y + src.height - pad)
          const tgtTop = tgt.y + pad
          const tgtBot = Math.max(tgtTop, tgt.y + tgt.height - pad)

          let bandTop: number
          let bandBot: number
          if (src.isSequenceExecution && tgt.isSequenceExecution) {
            const interTop = Math.max(srcTop, tgtTop)
            const interBot = Math.min(srcBot, tgtBot)
            if (interTop <= interBot) {
              bandTop = interTop
              bandBot = interBot
            } else if (isReply) {
              bandTop = srcTop
              bandBot = srcBot
            } else {
              bandTop = tgtTop
              bandBot = tgtBot
            }
          } else if (tgt.isSequenceExecution) {
            bandTop = tgtTop
            bandBot = tgtBot
          } else {
            bandTop = srcTop
            bandBot = srcBot
          }

          const hasConflict = (candY: number) =>
            placedSeqMsgs.some(
              (m) => Math.abs(m.y - candY) < 22 && overlapsHorizontally(minX, maxX, m.minX, m.maxX),
            )

          if (isReply) {
            // Reply messages naturally exit near the bottom of the activation bar
            let cand = Math.round(bandBot)
            while (cand - 26 >= bandTop && hasConflict(cand)) {
              cand -= 26
            }
            msgY = cand
          } else {
            // Call messages enter near the top of the target activation bar (or chronological cursor inside the band)
            let cand = Math.round(
              cursorY >= bandTop && cursorY <= bandBot ? cursorY : bandTop,
            )
            while (cand + 26 <= bandBot && hasConflict(cand)) {
              cand += 26
            }
            msgY = cand
            cursorY = Math.max(cursorY, msgY + (isSelf ? ROW_GAP + 22 : ROW_GAP))
          }
        } else {
          msgY = Math.round(cursorY)
          cursorY += isSelf ? ROW_GAP + 22 : ROW_GAP
        }

        sequenceYByEdge.set(edge.id, msgY)
        placedSeqMsgs.push({ y: msgY, minX, maxX })
        maxUsedY = Math.max(maxUsedY, isSelf ? msgY + 24 : msgY)
      }

      sequenceBottomY = Math.round(maxUsedY + 24)
    }

    // Auto-infer crisp UML 2.5.1 activation bars for lifelines that don't have explicit ExecutionSpecification bars
    const AUTO_BAR_PAD = 5
    const lifelinesWithExplicitExec = new Set<string>()
    for (const node of nodesById.values()) {
      if (!node.isSequenceExecution) continue
      const execCx = node.x + node.width / 2
      for (const ll of nodesById.values()) {
        if (!ll.isSequenceLifeline) continue
        const stemX = ll.x + ll.width / 2
        if (Math.abs(execCx - stemX) <= 32) {
          lifelinesWithExplicitExec.add(ll.id)
        }
      }
    }

    interface SeqLifeEvent {
      y: number
      order: number
      kind: 'in-call' | 'out-call' | 'in-reply' | 'out-reply' | 'self-call'
      otherId: string
    }

    const eventsByLifeline = new Map<string, SeqLifeEvent[]>()
    const pushEvent = (lifelineId: string, ev: SeqLifeEvent) => {
      let list = eventsByLifeline.get(lifelineId)
      if (!list) {
        list = []
        eventsByLifeline.set(lifelineId, list)
      }
      list.push(ev)
    }

    seqEdges.forEach((item, order) => {
      const edge = item.edge
      const msgY = sequenceYByEdge.get(edge.id)
      if (msgY === undefined) return
      const src = nodesById.get(edge.sourceNodeId)
      const tgt = nodesById.get(edge.targetNodeId)
      const isReply = edge.relationshipType === 'ReplyMessage'

      if (edge.sourceNodeId === edge.targetNodeId) {
        if (src?.isSequenceLifeline && !lifelinesWithExplicitExec.has(src.id)) {
          pushEvent(src.id, { y: msgY, order, kind: 'self-call', otherId: src.id })
        }
        return
      }

      if (src?.isSequenceLifeline && !lifelinesWithExplicitExec.has(src.id)) {
        pushEvent(src.id, {
          y: msgY,
          order,
          kind: isReply ? 'out-reply' : 'out-call',
          otherId: edge.targetNodeId,
        })
      }
      if (tgt?.isSequenceLifeline && !lifelinesWithExplicitExec.has(tgt.id)) {
        pushEvent(tgt.id, {
          y: msgY,
          order,
          kind: isReply ? 'in-reply' : 'in-call',
          otherId: edge.sourceNodeId,
        })
      }
    })

    for (const [lifelineId, evs] of eventsByLifeline.entries()) {
      evs.sort((a, b) => a.y - b.y || a.order - b.order)
      const bars: AutoActivationBar[] = []
      let open: {
        startY: number
        lastY: number
        kind: 'caller' | 'callee'
        hadNestedOrReply: boolean
        lastWasInReply: boolean
      } | null = null

      const flushBar = (endY: number) => {
        if (!open) return
        const topY = Math.round(open.startY - AUTO_BAR_PAD)
        const bottomY = Math.round(Math.max(open.startY + 20, endY) + AUTO_BAR_PAD)
        bars.push({ topY, bottomY })
        open = null
      }

      for (let i = 0; i < evs.length; i++) {
        const ev = evs[i]
        const nextEv = evs[i + 1]

        if (ev.kind === 'in-call') {
          if (open && open.kind === 'callee' && !open.hadNestedOrReply) {
            // Previous standalone call finished before this new incoming call arrived (e.g. Server blocks)
            flushBar(Math.min(ev.y - 14, open.startY + 24))
            open = {
              startY: ev.y,
              lastY: ev.y,
              kind: 'callee',
              hadNestedOrReply: false,
              lastWasInReply: false,
            }
          } else if (!open) {
            open = {
              startY: ev.y,
              lastY: ev.y,
              kind: 'callee',
              hadNestedOrReply: false,
              lastWasInReply: false,
            }
          } else {
            open.lastY = ev.y
            open.hadNestedOrReply = true
            open.lastWasInReply = false
          }
        } else if (ev.kind === 'out-call') {
          if (!open) {
            open = {
              startY: ev.y,
              lastY: ev.y,
              kind: 'caller',
              hadNestedOrReply: false,
              lastWasInReply: false,
            }
          } else {
            open.lastY = ev.y
            open.hadNestedOrReply = true
            open.lastWasInReply = false
          }
        } else if (ev.kind === 'out-reply') {
          if (open) {
            flushBar(ev.y)
          } else {
            bars.push({
              topY: Math.round(ev.y - 22),
              bottomY: Math.round(ev.y + AUTO_BAR_PAD),
            })
          }
        } else if (ev.kind === 'in-reply') {
          if (open) {
            open.lastY = ev.y
            open.hadNestedOrReply = true
            open.lastWasInReply = true
            if (!nextEv || (open.kind === 'caller' && nextEv.kind === 'in-call')) {
              flushBar(ev.y)
            }
          }
        } else if (ev.kind === 'self-call') {
          if (!open) {
            open = {
              startY: ev.y,
              lastY: ev.y + 24,
              kind: 'callee',
              hadNestedOrReply: true,
              lastWasInReply: false,
            }
          } else {
            open.lastY = Math.max(open.lastY, ev.y + 24)
            open.hadNestedOrReply = true
            open.lastWasInReply = false
          }
        }
      }

      if (open) {
        const endY = open.hadNestedOrReply
          ? open.lastWasInReply
            ? open.lastY
            : open.lastY + 12
          : open.startY + 24
        flushBar(endY)
      }

      if (bars.length > 0) {
        autoActivationsByLifeline.set(lifelineId, bars)
        const lowestBar = bars[bars.length - 1].bottomY
        sequenceBottomY = Math.max(sequenceBottomY ?? 0, Math.round(lowestBar + 24))
      }
    }
  }

  const AUTO_BAR_HALF_W = 7
  const hasAutoBarAtY = (lifelineId: string, y: number): boolean => {
    const bars = autoActivationsByLifeline.get(lifelineId)
    if (!bars) return false
    return bars.some((b) => y >= b.topY - 2 && y <= b.bottomY + 2)
  }

  // -------------------------------------------------------------------------
  // 2. Per-side port distribution across all non-sequence edges
  // -------------------------------------------------------------------------
  interface PortEndpoint {
    edgeId: string
    end: 'source' | 'target'
    nodeId: string
    side: EdgeHandleId
    angleScore: number
  }

  const portBuckets = new Map<string, PortEndpoint[]>()

  for (const edge of edges) {
    if (sequenceEdgeIds.has(edge.id)) continue
    const slot = parallelSlots.get(edge.id)
    if (!slot) continue
    const srcNode = nodesById.get(edge.sourceNodeId)
    const tgtNode = nodesById.get(edge.targetNodeId)
    if (!srcNode || !tgtNode) continue

    const wps = edge.waypoints ?? []
    const srcAnchor = handleCenterPoint(srcNode, slot.effectiveSourceHandle)
    const tgtAnchor = handleCenterPoint(tgtNode, slot.effectiveTargetHandle)

    const srcTargetPt: Point2D =
      wps.length > 0
        ? wps[0]
        : { x: tgtNode.x + tgtNode.width / 2, y: tgtNode.y + tgtNode.height / 2 }
    const tgtTargetPt: Point2D =
      wps.length > 0
        ? wps[wps.length - 1]
        : { x: srcNode.x + srcNode.width / 2, y: srcNode.y + srcNode.height / 2 }

    const angleForSide = (side: EdgeHandleId, anchor: Point2D, toward: Point2D): number => {
      switch (side) {
        case 'bottom':
          return -Math.atan2(Math.max(1, toward.y - anchor.y), toward.x - anchor.x)
        case 'top':
          return -Math.atan2(Math.max(1, anchor.y - toward.y), toward.x - anchor.x)
        case 'right':
          return Math.atan2(toward.y - anchor.y, Math.max(1, toward.x - anchor.x))
        case 'left':
          return Math.atan2(toward.y - anchor.y, Math.max(1, anchor.x - toward.x))
      }
    }

    const pushBucket = (ep: PortEndpoint) => {
      const key = `${ep.nodeId}:${ep.side}`
      let list = portBuckets.get(key)
      if (!list) {
        list = []
        portBuckets.set(key, list)
      }
      list.push(ep)
    }

    pushBucket({
      edgeId: edge.id,
      end: 'source',
      nodeId: edge.sourceNodeId,
      side: slot.effectiveSourceHandle,
      angleScore: angleForSide(slot.effectiveSourceHandle, srcAnchor, srcTargetPt),
    })

    pushBucket({
      edgeId: edge.id,
      end: 'target',
      nodeId: edge.targetNodeId,
      side: slot.effectiveTargetHandle,
      angleScore: angleForSide(slot.effectiveTargetHandle, tgtAnchor, tgtTargetPt),
    })
  }

  const sourceOffsetByEdge = new Map<string, Point2D>()
  const targetOffsetByEdge = new Map<string, Point2D>()

  for (const bucket of portBuckets.values()) {
    const node = nodesById.get(bucket[0].nodeId)
    if (!node) continue
    const side = bucket[0].side
    const count = bucket.length

    if (count <= 1 || node.isCompact) {
      for (const ep of bucket) {
        if (ep.end === 'source') sourceOffsetByEdge.set(ep.edgeId, { x: 0, y: 0 })
        else targetOffsetByEdge.set(ep.edgeId, { x: 0, y: 0 })
      }
      continue
    }

    bucket.sort((a, b) => {
      if (Math.abs(a.angleScore - b.angleScore) > 1e-4) {
        return a.angleScore - b.angleScore
      }
      return a.edgeId.localeCompare(b.edgeId)
    })

    const isVertSide = side === 'left' || side === 'right'
    const span = isVertSide ? node.height : node.width
    const usable = Math.max(0, span - 42)
    const gap = usable > 0 ? Math.min(22, usable / (count - 1)) : 0

    for (let i = 0; i < count; i++) {
      const ep = bucket[i]
      const shift = Math.round((i - (count - 1) / 2) * gap)
      const pt: Point2D = isVertSide ? { x: 0, y: shift } : { x: shift, y: 0 }
      if (ep.end === 'source') sourceOffsetByEdge.set(ep.edgeId, pt)
      else targetOffsetByEdge.set(ep.edgeId, pt)
    }
  }

  // -------------------------------------------------------------------------
  // 3. Initial routing (Fast-Path SmoothStep + Obstacle-Aware Orthogonal A*)
  // -------------------------------------------------------------------------
  const baseGrid = buildBaseVisibilityGrid(blockingNodes)
  const blockingIndexById = new Map<string, number>()
  const blockingRectsPad7: Rect2D[] = new Array(blockingNodes.length)
  for (let i = 0; i < blockingNodes.length; i++) {
    const n = blockingNodes[i]
    blockingIndexById.set(n.id, i)
    blockingRectsPad7[i] = inflateNode(n, 7)
  }

  let gridIndexMargin10: GridObstacleIndex | null = null
  let gridIndexMargin2: GridObstacleIndex | null = null
  const aStarWs = new AStarWorkspace()
  const usedCorridors = new Map<number, number>()

  const polylinesByEdge = new Map<string, Point2D[]>()
  const wasCustomRouted = new Set<string>()
  const channelEligibleIds: string[] = []

  // Process shorter edges first so longer edges route cleanly around already-claimed corridors
  const orderedWithDist = edges.map((edge) => {
    const src = nodesById.get(edge.sourceNodeId)
    const tgt = nodesById.get(edge.targetNodeId)
    const dist =
      src && tgt
        ? Math.hypot(
            tgt.x + tgt.width / 2 - (src.x + src.width / 2),
            tgt.y + tgt.height / 2 - (src.y + src.height / 2),
          )
        : 0
    return { edge, dist }
  })
  orderedWithDist.sort((a, b) => {
    if (Math.abs(a.dist - b.dist) > 1) return a.dist - b.dist
    return a.edge.id.localeCompare(b.edge.id)
  })

  for (const { edge } of orderedWithDist) {
    const slot = parallelSlots.get(edge.id)
    if (!slot) continue
    const srcNode = nodesById.get(edge.sourceNodeId)
    const tgtNode = nodesById.get(edge.targetNodeId)
    if (!srcNode || !tgtNode) continue

    // Case A: UML Sequence message (Lifeline stem/auto-activation bar or flush ExecutionSpecification bar border)
    if (sequenceEdgeIds.has(edge.id)) {
      const msgY = sequenceYByEdge.get(edge.id) ?? srcNode.y + 80
      const srcCx = srcNode.x + srcNode.width / 2
      const tgtCx = tgtNode.x + tgtNode.width / 2
      const goingRight = srcCx <= tgtCx
      const srcBarHalf =
        srcNode.isSequenceLifeline && hasAutoBarAtY(srcNode.id, msgY) ? AUTO_BAR_HALF_W : 0
      const tgtBarHalf =
        tgtNode.isSequenceLifeline && hasAutoBarAtY(tgtNode.id, msgY) ? AUTO_BAR_HALF_W : 0

      const srcX = srcNode.isSequenceExecution
        ? goingRight
          ? srcNode.x + srcNode.width
          : srcNode.x
        : goingRight
          ? srcCx + srcBarHalf
          : srcCx - srcBarHalf
      const tgtX = tgtNode.isSequenceExecution
        ? goingRight
          ? tgtNode.x
          : tgtNode.x + tgtNode.width
        : goingRight
          ? tgtCx - tgtBarHalf
          : tgtCx + tgtBarHalf

      if (slot.isSelfLoop) {
        const loopStartX = srcNode.isSequenceExecution
          ? srcNode.x + srcNode.width
          : srcCx + srcBarHalf
        polylinesByEdge.set(edge.id, [
          { x: loopStartX, y: msgY },
          { x: loopStartX + 46, y: msgY },
          { x: loopStartX + 46, y: msgY + 24 },
          { x: loopStartX, y: msgY + 24 },
        ])
      } else {
        polylinesByEdge.set(edge.id, [
          { x: srcX, y: msgY },
          { x: tgtX, y: msgY },
        ])
      }
      continue
    }

    const srcOffset = sourceOffsetByEdge.get(edge.id) ?? { x: 0, y: 0 }
    const tgtOffset = targetOffsetByEdge.get(edge.id) ?? { x: 0, y: 0 }
    const srcAnchor = handleCenterPoint(srcNode, slot.effectiveSourceHandle)
    const tgtAnchor = handleCenterPoint(tgtNode, slot.effectiveTargetHandle)
    const start: Point2D = { x: srcAnchor.x + srcOffset.x, y: srcAnchor.y + srcOffset.y }
    const end: Point2D = { x: tgtAnchor.x + tgtOffset.x, y: tgtAnchor.y + tgtOffset.y }

    // Case B: User-controlled manual waypoints always take precedence
    const wps = edge.waypoints ?? []
    if (wps.length > 0) {
      polylinesByEdge.set(edge.id, [start, ...wps, end])
      continue
    }

    // Case C: Self-loop
    if (slot.isSelfLoop) {
      const loopMargin = 32 + slot.parallelIndex * 22
      const p1: Point2D = { x: start.x + loopMargin, y: start.y }
      const p2: Point2D = { x: start.x + loopMargin, y: Math.min(start.y, end.y) - loopMargin }
      const p3: Point2D = { x: end.x, y: Math.min(start.y, end.y) - loopMargin }
      polylinesByEdge.set(edge.id, [start, p1, p2, p3, end])
      continue
    }

    // Case D: Fast-path smoothstep check
    const srcPos = HANDLE_TO_POSITION[slot.effectiveSourceHandle]
    const tgtPos = HANDLE_TO_POSITION[slot.effectiveTargetHandle]
    const smoothArgs = computeSmoothStepArgs(
      start.x,
      start.y,
      end.x,
      end.y,
      srcPos,
      tgtPos,
      slot.parallelCount,
      slot.parallelIndex,
      slot.centeredIndex,
    )

    const [smoothPath] = getSmoothStepPath({
      sourceX: start.x,
      sourceY: start.y,
      sourcePosition: srcPos,
      targetX: end.x,
      targetY: end.y,
      targetPosition: tgtPos,
      borderRadius: 8,
      centerX: smoothArgs.centerX,
      centerY: smoothArgs.centerY,
      offset: smoothArgs.offset,
    })

    const smoothCorners = extractOrthogonalCornersFromSmoothStep(smoothPath)

    const srcBlockIdx = blockingIndexById.get(srcNode.id) ?? -1
    const tgtBlockIdx = blockingIndexById.get(tgtNode.id) ?? -1
    const srcInner = srcNode.isContainer ? null : inflateNode(srcNode, -2)
    const tgtInner = tgtNode.isContainer ? null : inflateNode(tgtNode, -2)

    const collides = polylineCollidesWithObstaclesIndexed(
      smoothCorners,
      blockingRectsPad7,
      srcBlockIdx,
      tgtBlockIdx,
      srcInner,
      tgtInner,
    )

    if (!collides) {
      polylinesByEdge.set(edge.id, smoothCorners)
      channelEligibleIds.push(edge.id)
    } else {
      // Obstacle detected -> run sparse orthogonal visibility-grid A*
      if (!gridIndexMargin10) {
        gridIndexMargin10 = buildGridObstacleIndex(blockingNodes, baseGrid.baseXs, baseGrid.baseYs, 10)
      }
      let routed = runOrthogonalAStar(
        start,
        end,
        slot.effectiveSourceHandle,
        slot.effectiveTargetHandle,
        gridIndexMargin10,
        baseGrid.midXs,
        baseGrid.midYs,
        srcBlockIdx,
        tgtBlockIdx,
        srcNode,
        tgtNode,
        usedCorridors,
        aStarWs,
      )
      if (!routed) {
        if (!gridIndexMargin2) {
          gridIndexMargin2 = buildGridObstacleIndex(blockingNodes, baseGrid.baseXs, baseGrid.baseYs, 2)
        }
        routed = runOrthogonalAStar(
          start,
          end,
          slot.effectiveSourceHandle,
          slot.effectiveTargetHandle,
          gridIndexMargin2,
          baseGrid.midXs,
          baseGrid.midYs,
          srcBlockIdx,
          tgtBlockIdx,
          srcNode,
          tgtNode,
          usedCorridors,
          aStarWs,
        )
      }

      if (routed && routed.length >= 2) {
        polylinesByEdge.set(edge.id, routed)
        wasCustomRouted.add(edge.id)
        channelEligibleIds.push(edge.id)
      } else {
        polylinesByEdge.set(edge.id, smoothCorners)
        channelEligibleIds.push(edge.id)
      }
    }
  }

  // -------------------------------------------------------------------------
  // 4. Separate overlapping interior channels into distinct parallel tracks
  // -------------------------------------------------------------------------
  separateSharedChannels(polylinesByEdge, channelEligibleIds, blockingNodes, wasCustomRouted)

  // -------------------------------------------------------------------------
  // 5. Global Edge-Label Collision Avoidance
  // -------------------------------------------------------------------------
  const labelPositionByEdge = new Map<string, Point2D>()
  const nodeGrid = new SpatialRectGrid(128)
  for (let i = 0; i < blockingNodes.length; i++) {
    nodeGrid.add(inflateNode(blockingNodes[i], 4))
  }
  const labelGrid = new SpatialRectGrid(128)

  // Place sequence message labels first (cleanly above each horizontal arrow)
  for (const edge of edges) {
    if (!sequenceEdgeIds.has(edge.id) || !edge.label?.trim()) continue
    const pts = polylinesByEdge.get(edge.id)
    if (!pts || pts.length < 2) continue
    const { w, h } = estimateLabelBox(edge.label)

    let pos: Point2D
    if (edge.sourceNodeId === edge.targetNodeId && pts.length >= 4) {
      pos = { x: pts[1].x + w / 2 + 8, y: (pts[1].y + pts[2].y) / 2 }
    } else {
      pos = { x: (pts[0].x + pts[1].x) / 2, y: pts[0].y - 14 }
    }
    labelPositionByEdge.set(edge.id, pos)
    labelGrid.add(makeCenteredRect(pos, w, h, 4))
  }

  // Place remaining labels (shortest edges first so tight spaces get first pick)
  const labeledRegularEdges = edges
    .filter((e) => !sequenceEdgeIds.has(e.id) && Boolean(e.label?.trim()))
    .map((edge) => {
      const pts = polylinesByEdge.get(edge.id) ?? []
      return { edge, pts, len: polylineLength(pts) }
    })
    .sort((a, b) => a.len - b.len || a.edge.id.localeCompare(b.edge.id))

  const baseFractions = [0, 0.5, 0.42, 0.58, 0.34, 0.66, 0.25, 0.75, 0.18, 0.82]

  for (const { edge, pts, len } of labeledRegularEdges) {
    if (pts.length < 2 || !edge.label) continue
    const slot = parallelSlots.get(edge.id)
    const idealT = slot ? computeStaggeredLabelFraction(slot.parallelIndex, slot.parallelCount) : 0.5
    const { w, h } = estimateLabelBox(edge.label)

    const startPt = pts[0]
    const endPt = pts[pts.length - 1]

    // Precompute segment lengths once for all candidate evaluations on this polyline
    const segCount = pts.length - 1
    const segLens = new Float64Array(segCount)
    for (let i = 0; i < segCount; i++) {
      segLens[i] = Math.hypot(pts[i + 1].x - pts[i].x, pts[i + 1].y - pts[i].y)
    }

    const ptAtFrac = (fraction: number, normalOffset = 0): Point2D => {
      if (len < 1e-6) return pts[0]
      const targetDist = Math.max(0, Math.min(1, fraction)) * len
      let acc = 0
      for (let i = 0; i < segCount; i++) {
        const segLen = segLens[i]
        if (acc + segLen >= targetDist || i === segCount - 1) {
          const localT = segLen > 1e-6 ? (targetDist - acc) / segLen : 0
          const a = pts[i]
          const b = pts[i + 1]
          const dx = b.x - a.x
          const dy = b.y - a.y
          const px = a.x + dx * localT
          const py = a.y + dy * localT
          if (segLen > 1e-6 && normalOffset !== 0) {
            let nx = -dy / segLen
            let ny = dx / segLen
            if (ny > 0.2) {
              nx = -nx
              ny = -ny
            }
            return { x: px + nx * normalOffset, y: py + ny * normalOffset }
          }
          return { x: px, y: py }
        }
        acc += segLen
      }
      return pts[segCount]
    }

    // Gather candidate points along the polyline (fractions + straight-segment midpoints)
    interface LabelCandidate {
      pt: Point2D
      t: number
      offLine: boolean
    }
    const candidates: LabelCandidate[] = []

    baseFractions[0] = idealT
    for (let fi = 0; fi < baseFractions.length; fi++) {
      const f = baseFractions[fi]
      candidates.push({ pt: ptAtFrac(f), t: f, offLine: false })
    }

    // Add midpoints of long straight segments (often the cleanest uncrowded spots!)
    if (len > 1) {
      let acc = 0
      for (let i = 0; i < segCount; i++) {
        const segLen = segLens[i]
        if (segLen >= 34) {
          const midT = (acc + segLen / 2) / len
          candidates.push({
            pt: { x: (pts[i].x + pts[i + 1].x) / 2, y: (pts[i].y + pts[i + 1].y) / 2 },
            t: midT,
            offLine: false,
          })
        }
        acc += segLen
      }
    }

    // Add slight normal offsets for the primary fractions in case line is crowded
    for (const f of [idealT, 0.35, 0.65]) {
      candidates.push({ pt: ptAtFrac(f, 15), t: f, offLine: true })
      candidates.push({ pt: ptAtFrac(f, -15), t: f, offLine: true })
    }

    let bestPt = candidates[0].pt
    let bestScore = Infinity

    for (let ci = 0; ci < candidates.length; ci++) {
      const cand = candidates[ci]
      const rect = makeCenteredRect(cand.pt, w, h, 2)
      let score = Math.abs(cand.t - idealT) * 65 + (cand.offLine ? 24 : 0)

      // Avoid covering arrowheads / start markers
      if (Math.hypot(cand.pt.x - startPt.x, cand.pt.y - startPt.y) < 26) score += 260
      if (Math.hypot(cand.pt.x - endPt.x, cand.pt.y - endPt.y) < 26) score += 260

      // Prefer flat straight segments over sitting right on a 90° bend
      for (let k = 1; k < pts.length - 1; k++) {
        const corner = pts[k]
        if (Math.hypot(cand.pt.x - corner.x, cand.pt.y - corner.y) < 16) {
          score += 85
          break
        }
      }

      // Heavy penalty for overlapping any card or another edge label (via 128px spatial grid)
      score += nodeGrid.overlapPenalty(rect, 10_000, 5)
      score += labelGrid.overlapPenalty(rect, 4_500, 6)

      if (score < bestScore) {
        bestScore = score
        bestPt = cand.pt
      }
    }

    labelPositionByEdge.set(edge.id, bestPt)
    labelGrid.add(makeCenteredRect(bestPt, w, h, 4))
  }

  // -------------------------------------------------------------------------
  // 6. Assemble final per-edge routing output
  // -------------------------------------------------------------------------
  for (const edge of edges) {
    const slot = parallelSlots.get(edge.id)
    if (!slot) continue
    const isSeq = sequenceEdgeIds.has(edge.id)
    const poly = polylinesByEdge.get(edge.id)
    const interior =
      !isSeq && wasCustomRouted.has(edge.id) && poly && poly.length > 2
        ? simplifyOrthogonalPoints(poly).slice(1, -1)
        : null

    // Override horizontal handle direction for sequence messages so arrows match lifeline order
    let effSrc = slot.effectiveSourceHandle
    let effTgt = slot.effectiveTargetHandle
    if (isSeq) {
      const srcNode = nodesById.get(edge.sourceNodeId)
      const tgtNode = nodesById.get(edge.targetNodeId)
      if (srcNode && tgtNode && srcNode.id !== tgtNode.id) {
        const srcCx = srcNode.x + srcNode.width / 2
        const tgtCx = tgtNode.x + tgtNode.width / 2
        effSrc = srcCx <= tgtCx ? 'right' : 'left'
        effTgt = srcCx <= tgtCx ? 'left' : 'right'
      } else {
        effSrc = 'right'
        effTgt = 'right'
      }
    }

    const seqY = isSeq ? (sequenceYByEdge.get(edge.id) ?? null) : null
    const srcBarHalf =
      isSeq && seqY !== null && nodesById.get(edge.sourceNodeId)?.isSequenceLifeline && hasAutoBarAtY(edge.sourceNodeId, seqY)
        ? AUTO_BAR_HALF_W
        : 0
    const tgtBarHalf =
      isSeq && seqY !== null && nodesById.get(edge.targetNodeId)?.isSequenceLifeline && hasAutoBarAtY(edge.targetNodeId, seqY)
        ? AUTO_BAR_HALF_W
        : 0

    results.set(edge.id, {
      ...slot,
      effectiveSourceHandle: effSrc,
      effectiveTargetHandle: effTgt,
      sourceAnchorOffset: isSeq ? { x: 0, y: 0 } : (sourceOffsetByEdge.get(edge.id) ?? { x: 0, y: 0 }),
      targetAnchorOffset: isSeq ? { x: 0, y: 0 } : (targetOffsetByEdge.get(edge.id) ?? { x: 0, y: 0 }),
      routedInteriorPoints: interior && interior.length > 0 ? interior : null,
      isSequenceMessage: isSeq,
      sequenceY: seqY,
      sourceBarHalfWidth: srcBarHalf,
      targetBarHalfWidth: tgtBarHalf,
      labelPosition: labelPositionByEdge.get(edge.id) ?? null,
    })
  }

  return { edges: results, sequenceBottomY, autoActivationsByLifeline }
}

// =============================================================================
// Per-Edge Geometry Computation (invoked inside EaEdge.vue)
// =============================================================================

export interface ComputeParallelEdgePathParams {
  sourceX: number
  sourceY: number
  targetX: number
  targetY: number
  sourcePosition: Position
  targetPosition: Position
  sourceWidth: number
  sourceHeight: number
  targetWidth: number
  targetHeight: number
  parallelIndex: number
  parallelCount: number
  centeredIndex: number
  isSelfLoop: boolean
  waypoints: EdgeWaypointDto[]
  /** Optional per-side port offsets from computeViewEdgeLayout */
  sourceAnchorOffset?: Point2D | null
  targetAnchorOffset?: Point2D | null
  /** Optional obstacle-avoiding / channel-separated interior bends from computeViewEdgeLayout */
  routedInteriorPoints?: Point2D[] | null
  /** True when rendering a horizontal UML Sequence message */
  isSequenceMessage?: boolean
  /** True when the sequence message source is a flush 22px UML_ExecutionSpecification bar */
  sourceIsExecution?: boolean
  /** True when the sequence message target is a flush 22px UML_ExecutionSpecification bar */
  targetIsExecution?: boolean
  /** Half-width (px) of an auto-rendered activation bar on source/target lifeline (0 if none) */
  sourceBarHalfWidth?: number
  targetBarHalfWidth?: number
  /** Vertical flow Y coordinate for a UML Sequence message */
  sequenceY?: number | null
  /** Precomputed collision-free label position from computeViewEdgeLayout */
  labelPosition?: Point2D | null
}

function alignOrthogonalStubs(
  start: Point2D,
  interior: Point2D[],
  end: Point2D,
  srcPos: Position,
  tgtPos: Position,
): Point2D[] {
  const pts = [start, ...interior.map((p) => ({ x: p.x, y: p.y })), end]
  if (pts.length < 3) return pts

  // Keep the first and last segments crisp orthogonal even if live DOM handle coords shift by 1-2px
  const firstHoriz = isHorizontalHandle(srcPos)
  if (firstHoriz) {
    if (Math.abs(pts[1].y - start.y) <= 14) pts[1].y = start.y
  } else {
    if (Math.abs(pts[1].x - start.x) <= 14) pts[1].x = start.x
  }

  const lastIdx = pts.length - 2
  const lastHoriz = isHorizontalHandle(tgtPos)
  if (lastHoriz) {
    if (Math.abs(pts[lastIdx].y - end.y) <= 14) pts[lastIdx].y = end.y
  } else {
    if (Math.abs(pts[lastIdx].x - end.x) <= 14) pts[lastIdx].x = end.x
  }

  return simplifyOrthogonalPoints(pts)
}

export function computeParallelEdgePath(
  params: ComputeParallelEdgePathParams,
): ComputedEdgeGeometry {
  const {
    sourceX,
    sourceY,
    targetX,
    targetY,
    sourcePosition,
    targetPosition,
    sourceWidth,
    sourceHeight,
    targetWidth,
    targetHeight,
    parallelIndex,
    parallelCount,
    centeredIndex,
    isSelfLoop,
    waypoints,
    sourceAnchorOffset,
    targetAnchorOffset,
    routedInteriorPoints,
    isSequenceMessage,
    sourceIsExecution,
    targetIsExecution,
    sourceBarHalfWidth,
    targetBarHalfWidth,
    sequenceY,
    labelPosition,
  } = params

  // 0. UML Sequence diagram message (Lifeline stem/auto-activation bar or flush ExecutionSpecification bar edge)
  if (isSequenceMessage) {
    const rawSrcX = sourceIsExecution
      ? sourceX
      : sourcePosition === Position.Right
        ? sourceX - sourceWidth / 2
        : sourcePosition === Position.Left
          ? sourceX + sourceWidth / 2
          : sourceX
    const rawTgtX = targetIsExecution
      ? targetX
      : targetPosition === Position.Left
        ? targetX + targetWidth / 2
        : targetPosition === Position.Right
          ? targetX - targetWidth / 2
          : targetX

    const goingRight = rawSrcX <= rawTgtX
    const sHalf = sourceIsExecution ? 0 : (sourceBarHalfWidth ?? 0)
    const tHalf = targetIsExecution ? 0 : (targetBarHalfWidth ?? 0)
    const srcAttachX = isSelfLoop ? rawSrcX + sHalf : goingRight ? rawSrcX + sHalf : rawSrcX - sHalf
    const tgtAttachX = isSelfLoop ? rawTgtX + tHalf : goingRight ? rawTgtX - tHalf : rawTgtX + tHalf

    const msgY =
      waypoints.length === 1 && Number.isFinite(waypoints[0].y)
        ? waypoints[0].y
        : (sequenceY ?? (sourceY + targetY) / 2)

    if (isSelfLoop) {
      const startPt: Point2D = { x: srcAttachX, y: msgY }
      const p1: Point2D = { x: srcAttachX + 46, y: msgY }
      const p2: Point2D = { x: srcAttachX + 46, y: msgY + 24 }
      const endPt: Point2D = { x: srcAttachX, y: msgY + 24 }
      const path = buildRoundedPolylinePath([startPt, p1, p2, endPt], 6)
      const mid: Point2D = { x: srcAttachX + 46, y: msgY + 12 }
      const lbl: Point2D = labelPosition ?? { x: srcAttachX + 76, y: msgY + 12 }
      return {
        path,
        labelX: lbl.x,
        labelY: lbl.y,
        startPoint: startPt,
        endPoint: endPt,
        sourceEndLabel: { x: startPt.x + 16, y: startPt.y - 10 },
        targetEndLabel: { x: endPt.x + 16, y: endPt.y + 12 },
        ghostHandles: [{ x: mid.x, y: mid.y, insertIndex: 0 }],
        midpoint: mid,
      }
    }

    const startPt: Point2D = { x: srcAttachX, y: msgY }
    const endPt: Point2D = { x: tgtAttachX, y: msgY }
    const path = `M ${startPt.x} ${startPt.y} L ${endPt.x} ${endPt.y}`
    const mid: Point2D = { x: (startPt.x + endPt.x) / 2, y: msgY }
    const lbl: Point2D = { x: mid.x, y: msgY - 14 }
    const dir = endPt.x >= startPt.x ? 1 : -1

    return {
      path,
      labelX: lbl.x,
      labelY: lbl.y,
      startPoint: startPt,
      endPoint: endPt,
      sourceEndLabel: { x: startPt.x + dir * 18, y: msgY + 13 },
      targetEndLabel: { x: endPt.x - dir * 18, y: msgY + 13 },
      ghostHandles: [{ x: mid.x, y: msgY, insertIndex: 0 }],
      midpoint: mid,
    }
  }

  let srcDx = 0
  let srcDy = 0
  let tgtDx = 0
  let tgtDy = 0

  if (sourceAnchorOffset || targetAnchorOffset) {
    srcDx = sourceAnchorOffset?.x ?? 0
    srcDy = sourceAnchorOffset?.y ?? 0
    tgtDx = targetAnchorOffset?.x ?? 0
    tgtDy = targetAnchorOffset?.y ?? 0
  } else {
    const legacy = computeAnchorShift(
      centeredIndex,
      parallelCount,
      sourcePosition,
      targetPosition,
      sourceWidth,
      sourceHeight,
      targetWidth,
      targetHeight,
    )
    srcDx = legacy.srcDx
    srcDy = legacy.srcDy
    tgtDx = legacy.tgtDx
    tgtDy = legacy.tgtDy
  }

  const sx = sourceX + srcDx
  const sy = sourceY + srcDy
  const tx = targetX + tgtDx
  const ty = targetY + tgtDy
  const startPoint: Point2D = { x: sx, y: sy }
  const endPoint: Point2D = { x: tx, y: ty }

  // 1. Manual waypoints path (rounded polyline through user-controlled bend points)
  if (waypoints.length > 0) {
    const controlPoints: Point2D[] = [startPoint, ...waypoints, endPoint]
    const path = buildRoundedPolylinePath(controlPoints, 10)
    const sampled = sampleSvgPath(path)
    const labelT = computeStaggeredLabelFraction(parallelIndex, parallelCount)
    const fallbackLabelPt = pointAtFraction(sampled, labelT)
    const labelPt = labelPosition ?? fallbackLabelPt
    const midpoint = pointAtFraction(sampled, 0.5)
    const { sourceEndLabel, targetEndLabel } = computeEndLabelPositions(sampled, startPoint, endPoint)

    const ghostHandles: Array<{ x: number; y: number; insertIndex: number }> = []
    for (let i = 0; i < controlPoints.length - 1; i++) {
      const a = controlPoints[i]
      const b = controlPoints[i + 1]
      if (Math.hypot(b.x - a.x, b.y - a.y) >= 36) {
        ghostHandles.push({
          x: (a.x + b.x) / 2,
          y: (a.y + b.y) / 2,
          insertIndex: i,
        })
      }
    }

    return {
      path,
      labelX: labelPt.x,
      labelY: labelPt.y,
      startPoint,
      endPoint,
      sourceEndLabel,
      targetEndLabel,
      ghostHandles,
      midpoint,
    }
  }

  // 2. Self-loop path (clean loop outside the node, offset per parallel self-loop)
  if (isSelfLoop) {
    const loopMargin = 32 + parallelIndex * 22
    const p1: Point2D = { x: sx + loopMargin, y: sy }
    const p2: Point2D = { x: sx + loopMargin, y: Math.min(sy, ty) - loopMargin }
    const p3: Point2D = { x: tx, y: Math.min(sy, ty) - loopMargin }
    const pts: Point2D[] = [startPoint, p1, p2, p3, endPoint]
    const path = buildRoundedPolylinePath(pts, 10)
    const sampled = sampleSvgPath(path)
    const midpoint = pointAtFraction(sampled, 0.5)
    const labelPt = labelPosition ?? midpoint
    const { sourceEndLabel, targetEndLabel } = computeEndLabelPositions(sampled, startPoint, endPoint)
    return {
      path,
      labelX: labelPt.x,
      labelY: labelPt.y,
      startPoint,
      endPoint,
      sourceEndLabel,
      targetEndLabel,
      ghostHandles: [{ x: p2.x, y: p2.y, insertIndex: 0 }],
      midpoint,
    }
  }

  // 3. Obstacle-avoiding / channel-separated orthogonal route from view layout
  if (routedInteriorPoints && routedInteriorPoints.length > 0) {
    const aligned = alignOrthogonalStubs(
      startPoint,
      routedInteriorPoints,
      endPoint,
      sourcePosition,
      targetPosition,
    )
    const path = buildRoundedPolylinePath(aligned, 8)
    const sampled = sampleSvgPath(path)
    const labelT = computeStaggeredLabelFraction(parallelIndex, parallelCount)
    const labelPt = labelPosition ?? pointAtFraction(sampled, labelT)
    const midpoint = pointAtFraction(sampled, 0.5)
    const { sourceEndLabel, targetEndLabel } = computeEndLabelPositions(sampled, startPoint, endPoint)

    const ghostFractions = Math.abs(labelT - 0.5) < 0.08 ? [0.25, 0.75] : [0.5]
    const ghostHandles = ghostFractions.map((f) => {
      const pt = pointAtFraction(sampled, f)
      return { x: pt.x, y: pt.y, insertIndex: 0 }
    })

    return {
      path,
      labelX: labelPt.x,
      labelY: labelPt.y,
      startPoint,
      endPoint,
      sourceEndLabel,
      targetEndLabel,
      ghostHandles,
      midpoint,
    }
  }

  // 4. Automatic parallel smoothstep routing (collision-free fast path)
  const { centerX, centerY, offset } = computeSmoothStepArgs(
    sx,
    sy,
    tx,
    ty,
    sourcePosition,
    targetPosition,
    parallelCount,
    parallelIndex,
    centeredIndex,
  )

  const [path] = getSmoothStepPath({
    sourceX: sx,
    sourceY: sy,
    sourcePosition,
    targetX: tx,
    targetY: ty,
    targetPosition,
    borderRadius: 8,
    centerX,
    centerY,
    offset,
  })

  const sampled = sampleSvgPath(path)
  const labelT = computeStaggeredLabelFraction(parallelIndex, parallelCount)
  const labelPt = labelPosition ?? pointAtFraction(sampled, labelT)
  const midpoint = pointAtFraction(sampled, 0.5)
  const { sourceEndLabel, targetEndLabel } = computeEndLabelPositions(sampled, startPoint, endPoint)

  const ghostFractions = Math.abs(labelT - 0.5) < 0.08 ? [0.25, 0.75] : [0.5]
  const ghostHandles = ghostFractions.map((f) => {
    const pt = pointAtFraction(sampled, f)
    return { x: pt.x, y: pt.y, insertIndex: 0 }
  })

  return {
    path,
    labelX: labelPt.x,
    labelY: labelPt.y,
    startPoint,
    endPoint,
    sourceEndLabel,
    targetEndLabel,
    ghostHandles,
    midpoint,
  }
}
