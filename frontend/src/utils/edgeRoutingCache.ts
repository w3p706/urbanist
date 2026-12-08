import {
  computeViewEdgeLayout,
  type EdgeRoutingInput,
  type NodeRoutingInfo,
  type ViewEdgeLayoutOutput,
} from '@/utils/edgeRouting'
import type { ViewType } from '@/types/models'

export const DEFAULT_EDGE_ROUTING_CACHE_CAPACITY = 15

function fmtNum(value: number | null | undefined): string {
  if (typeof value !== 'number' || !Number.isFinite(value)) return '0'
  return String(Math.round(value * 100) / 100)
}

/**
 * Builds a deterministic geometry + metadata fingerprint for a view's routing input.
 * Any node move/resize, container/sequence flag change, edge endpoint/handle/waypoint/label
 * update, or viewType change produces a different fingerprint (automatic cache miss).
 */
export function buildViewRoutingFingerprint(
  edges: EdgeRoutingInput[],
  nodesById: Map<string, NodeRoutingInfo>,
  viewType?: ViewType,
): string {
  const sortedNodes = Array.from(nodesById.values()).sort((a, b) =>
    a.id < b.id ? -1 : a.id > b.id ? 1 : 0,
  )
  const nodeParts = new Array<string>(sortedNodes.length)
  for (let i = 0; i < sortedNodes.length; i++) {
    const n = sortedNodes[i]
    nodeParts[i] =
      `${n.id}:${fmtNum(n.x)},${fmtNum(n.y)},${fmtNum(n.width)},${fmtNum(n.height)}:` +
      `${n.isContainer ? 1 : 0}${n.isCompact ? 1 : 0}${n.isSequenceLifeline ? 1 : 0}${n.isSequenceExecution ? 1 : 0}:` +
      `${n.lifelineHeadHeight ?? ''}`
  }

  const sortedEdges = [...edges].sort((a, b) => (a.id < b.id ? -1 : a.id > b.id ? 1 : 0))
  const edgeParts = new Array<string>(sortedEdges.length)
  for (let i = 0; i < sortedEdges.length; i++) {
    const e = sortedEdges[i]
    const wps = e.waypoints
    const wpStr =
      wps && wps.length > 0 ? wps.map((p) => `${fmtNum(p.x)},${fmtNum(p.y)}`).join(',') : ''
    edgeParts[i] =
      `${e.id}:${e.sourceNodeId}->${e.targetNodeId}:${e.sourceHandle ?? ''}:${e.targetHandle ?? ''}:` +
      `${wpStr}:${e.relationshipType ?? ''}:${e.orderIndex ?? ''}:${e.label ?? ''}`
  }

  return `${viewType ?? ''}|N[${nodeParts.join(';')}]|E[${edgeParts.join(';')}]`
}

interface CacheEntry {
  fingerprint: string
  layout: ViewEdgeLayoutOutput
}

export class EdgeRoutingCache {
  private readonly maxEntries: number
  private readonly entries = new Map<string, CacheEntry>()

  constructor(maxEntries = DEFAULT_EDGE_ROUTING_CACHE_CAPACITY) {
    this.maxEntries = Math.max(1, maxEntries)
  }

  get size(): number {
    return this.entries.size
  }

  keys(): string[] {
    return Array.from(this.entries.keys())
  }

  get(viewId: string, fingerprint: string): ViewEdgeLayoutOutput | undefined {
    const entry = this.entries.get(viewId)
    if (!entry || entry.fingerprint !== fingerprint) {
      return undefined
    }
    // Refresh LRU order (most recently used at the tail)
    this.entries.delete(viewId)
    this.entries.set(viewId, entry)
    return entry.layout
  }

  set(viewId: string, fingerprint: string, layout: ViewEdgeLayoutOutput): void {
    if (this.entries.has(viewId)) {
      this.entries.delete(viewId)
    } else if (this.entries.size >= this.maxEntries) {
      const oldestKey = this.entries.keys().next().value
      if (oldestKey !== undefined) {
        this.entries.delete(oldestKey)
      }
    }
    this.entries.set(viewId, { fingerprint, layout })
  }

  delete(viewId: string): boolean {
    return this.entries.delete(viewId)
  }

  clear(): void {
    this.entries.clear()
  }

  getOrCompute(
    viewId: string,
    edges: EdgeRoutingInput[],
    nodesById: Map<string, NodeRoutingInfo>,
    viewType?: ViewType,
    computeFn: typeof computeViewEdgeLayout = computeViewEdgeLayout,
  ): ViewEdgeLayoutOutput {
    const fingerprint = buildViewRoutingFingerprint(edges, nodesById, viewType)
    const cached = this.get(viewId, fingerprint)
    if (cached) return cached
    const layout = computeFn(edges, nodesById, viewType)
    this.set(viewId, fingerprint, layout)
    return layout
  }
}

export const viewEdgeRoutingCache = new EdgeRoutingCache(DEFAULT_EDGE_ROUTING_CACHE_CAPACITY)
