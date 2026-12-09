import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { nextTick, ref } from 'vue'
import { createPinia, setActivePinia } from 'pinia'
import type { DiagramViewDto } from '@/types/models'
import {
  computeViewEdgeLayout,
  type EdgeRoutingInput,
  type NodeBounds,
  type NodeRoutingInfo,
} from '@/utils/edgeRouting'
import {
  EdgeRoutingCache,
  buildViewRoutingFingerprint,
  viewEdgeRoutingCache,
} from '@/utils/edgeRoutingCache'
import { useCanvasEdgeRouting } from '@/composables/useCanvasEdgeRouting'

function makeNodeMap(entries: Array<[string, Partial<NodeRoutingInfo>]>): Map<string, NodeRoutingInfo> {
  const map = new Map<string, NodeRoutingInfo>()
  for (const [id, partial] of entries) {
    map.set(id, {
      id,
      x: 0,
      y: 0,
      width: 220,
      height: 100,
      isContainer: false,
      isCompact: false,
      isSequenceLifeline: false,
      isSequenceExecution: false,
      ...partial,
    })
  }
  return map
}

function makeEdges(count = 2): EdgeRoutingInput[] {
  return Array.from({ length: count }, (_, i) => ({
    id: `edge-${i}`,
    sourceNodeId: 'n1',
    targetNodeId: 'n2',
    label: `Link ${i}`,
    relationshipType: 'Serving',
    orderIndex: i,
  }))
}

describe('EdgeRoutingCache', () => {
  it('returns cached layout on identical fingerprint with 0 recomputations', () => {
    const cache = new EdgeRoutingCache(15)
    const nodes = makeNodeMap([
      ['n1', { x: 20, y: 40 }],
      ['n2', { x: 400, y: 40 }],
    ])
    const edges = makeEdges(2)
    const computeSpy = vi.fn(computeViewEdgeLayout)

    const first = cache.getOrCompute('view-a', edges, nodes, 'ArchiMateApplication', computeSpy)
    const second = cache.getOrCompute('view-a', edges, nodes, 'ArchiMateApplication', computeSpy)

    expect(computeSpy).toHaveBeenCalledTimes(1)
    expect(second).toBe(first)
  })

  it('produces identical fingerprints regardless of node insertion order', () => {
    const nodesA = makeNodeMap([
      ['n1', { x: 10, y: 20 }],
      ['n2', { x: 300, y: 20 }],
    ])
    const nodesB = makeNodeMap([
      ['n2', { x: 300, y: 20 }],
      ['n1', { x: 10, y: 20 }],
    ])
    const edges = makeEdges(2)

    expect(buildViewRoutingFingerprint(edges, nodesA, 'ArchiMateApplication')).toBe(
      buildViewRoutingFingerprint(edges, nodesB, 'ArchiMateApplication'),
    )
  })

  it('invalidates automatically when node geometry, edge metadata or viewType changes', () => {
    const cache = new EdgeRoutingCache(15)
    const baseNodes = makeNodeMap([
      ['n1', { x: 20, y: 40 }],
      ['n2', { x: 400, y: 40 }],
    ])
    const baseEdges = makeEdges(1)
    const computeSpy = vi.fn(computeViewEdgeLayout)

    cache.getOrCompute('v1', baseEdges, baseNodes, 'ArchiMateApplication', computeSpy)
    expect(computeSpy).toHaveBeenCalledTimes(1)

    // Node position changed
    cache.getOrCompute(
      'v1',
      baseEdges,
      makeNodeMap([
        ['n1', { x: 60, y: 40 }],
        ['n2', { x: 400, y: 40 }],
      ]),
      'ArchiMateApplication',
      computeSpy,
    )
    expect(computeSpy).toHaveBeenCalledTimes(2)

    // Node size changed
    cache.getOrCompute(
      'v1',
      baseEdges,
      makeNodeMap([
        ['n1', { x: 60, y: 40, width: 260 }],
        ['n2', { x: 400, y: 40 }],
      ]),
      'ArchiMateApplication',
      computeSpy,
    )
    expect(computeSpy).toHaveBeenCalledTimes(3)

    // Edge label changed
    cache.getOrCompute(
      'v1',
      [{ ...baseEdges[0], label: 'Renamed' }],
      makeNodeMap([
        ['n1', { x: 60, y: 40, width: 260 }],
        ['n2', { x: 400, y: 40 }],
      ]),
      'ArchiMateApplication',
      computeSpy,
    )
    expect(computeSpy).toHaveBeenCalledTimes(4)

    // ViewType changed
    cache.getOrCompute(
      'v1',
      [{ ...baseEdges[0], label: 'Renamed' }],
      makeNodeMap([
        ['n1', { x: 60, y: 40, width: 260 }],
        ['n2', { x: 400, y: 40 }],
      ]),
      'UmlClass',
      computeSpy,
    )
    expect(computeSpy).toHaveBeenCalledTimes(5)
  })

  it('evicts the least-recently-used view when exceeding capacity', () => {
    const cache = new EdgeRoutingCache(3)
    const nodes = makeNodeMap([
      ['n1', { x: 20, y: 40 }],
      ['n2', { x: 320, y: 40 }],
    ])
    const edges = makeEdges(1)
    const computeSpy = vi.fn(computeViewEdgeLayout)

    cache.getOrCompute('v1', edges, nodes, 'ArchiMateApplication', computeSpy)
    cache.getOrCompute('v2', edges, nodes, 'ArchiMateApplication', computeSpy)
    cache.getOrCompute('v3', edges, nodes, 'ArchiMateApplication', computeSpy)
    expect(cache.keys()).toEqual(['v1', 'v2', 'v3'])

    // Touch v1 -> v2 becomes LRU
    cache.getOrCompute('v1', edges, nodes, 'ArchiMateApplication', computeSpy)
    expect(cache.keys()).toEqual(['v2', 'v3', 'v1'])
    expect(computeSpy).toHaveBeenCalledTimes(3)

    // Inserting v4 evicts v2, keeping v1 and v3 warm
    cache.getOrCompute('v4', edges, nodes, 'ArchiMateApplication', computeSpy)
    expect(cache.keys()).toEqual(['v3', 'v1', 'v4'])
    expect(computeSpy).toHaveBeenCalledTimes(4)

    // Returning to v1 hits cache (0 new calls), returning to v2 misses (+1 call)
    cache.getOrCompute('v1', edges, nodes, 'ArchiMateApplication', computeSpy)
    expect(computeSpy).toHaveBeenCalledTimes(4)
    cache.getOrCompute('v2', edges, nodes, 'ArchiMateApplication', computeSpy)
    expect(computeSpy).toHaveBeenCalledTimes(5)
  })
})

describe('useCanvasEdgeRouting + viewEdgeRoutingCache integration', () => {
  beforeEach(() => {
    setActivePinia(createPinia())
    viewEdgeRoutingCache.clear()
  })

  afterEach(() => {
    viewEdgeRoutingCache.clear()
  })

  function makeView(id: string): DiagramViewDto {
    return {
      id,
      projectId: 'p1',
      packageId: 'pkg1',
      shortCode: id,
      name: id,
      viewType: 'ArchiMateApplication',
      description: '',
      nodes: [
        { id: `${id}-n1`, viewId: id, elementId: 'e1', parentNodeId: null, x: 40, y: 40, width: 220, height: 100 },
        { id: `${id}-n2`, viewId: id, elementId: 'e2', parentNodeId: null, x: 420, y: 40, width: 220, height: 100 },
      ],
      edges: [
        {
          id: `${id}-edge1`,
          viewId: id,
          relationshipId: 'r1',
          sourceNodeId: `${id}-n1`,
          targetNodeId: `${id}-n2`,
          sourceHandle: null,
          targetHandle: null,
          waypoints: [],
        },
      ],
    }
  }

  function toBoundsMap(view: DiagramViewDto, overrideWidth?: number): Map<string, NodeBounds> {
    return new Map(
      view.nodes.map((n) => [
        n.id,
        { id: n.id, x: n.x, y: n.y, width: overrideWidth ?? n.width, height: n.height },
      ]),
    )
  }

  it('runs <= 1 routing pass on view switch despite ResizeObserver bursts, and 0 on cache hit (A -> B -> A)', async () => {
    const viewA = makeView('view-A')
    const viewB = makeView('view-B')

    const renderedView = ref<DiagramViewDto | null>(viewA)
    const liveBoundsById = ref<Map<string, NodeBounds>>(toBoundsMap(viewA))
    const draggingNodeIds = ref<Set<string>>(new Set())
    const computeSpy = vi.fn(computeViewEdgeLayout)

    const ctrl = useCanvasEdgeRouting({
      renderedView,
      liveBoundsById,
      draggingNodeIds,
      exportOnly: false,
    })

    const runBundleIfSettled = () => {
      const view = renderedView.value
      if (!view || !ctrl.isSettledForActiveView.value) return null
      const bounds = ctrl.effectiveRoutingBoundsById.value
      const nodesById = new Map<string, NodeRoutingInfo>()
      for (const b of bounds.values()) {
        nodesById.set(b.id, { ...b, isContainer: false, isCompact: false })
      }
      const edges: EdgeRoutingInput[] = view.edges.map((ve, idx) => ({
        id: ve.id,
        sourceNodeId: ve.sourceNodeId!,
        targetNodeId: ve.targetNodeId!,
        label: 'Uses',
        relationshipType: 'Serving',
        orderIndex: idx,
      }))
      return viewEdgeRoutingCache.getOrCompute(view.id, edges, nodesById, view.viewType, computeSpy)
    }

    // Open View A: beginViewSwitch suppresses routing while ResizeObserver fires multiple times
    ctrl.beginViewSwitch(viewA.id)
    expect(ctrl.isSettledForActiveView.value).toBe(false)
    expect(runBundleIfSettled()).toBeNull()

    liveBoundsById.value = toBoundsMap(viewA, 235)
    await nextTick()
    liveBoundsById.value = toBoundsMap(viewA, 242)
    await nextTick()
    expect(computeSpy).toHaveBeenCalledTimes(0)

    // Settle commits once -> exactly 1 routing pass for View A
    ctrl.commitViewSettle(viewA.id)
    expect(ctrl.isSettledForActiveView.value).toBe(true)
    runBundleIfSettled()
    expect(computeSpy).toHaveBeenCalledTimes(1)

    // Sub-threshold ResizeObserver jitter (< 2px) does NOT invalidate routing bounds
    liveBoundsById.value = toBoundsMap(viewA, 243)
    await nextTick()
    expect(ctrl.effectiveRoutingBoundsById.value.get('view-A-n1')?.width).toBe(242)

    // Switch to View B -> 1 routing pass
    renderedView.value = viewB
    liveBoundsById.value = toBoundsMap(viewB)
    ctrl.beginViewSwitch(viewB.id)
    await nextTick()
    liveBoundsById.value = toBoundsMap(viewB, 248)
    await nextTick()
    ctrl.commitViewSettle(viewB.id)
    runBundleIfSettled()
    expect(computeSpy).toHaveBeenCalledTimes(2)

    // Switch back to View A -> LRU cache hit -> 0 new computeViewEdgeLayout calls!
    renderedView.value = viewA
    liveBoundsById.value = toBoundsMap(viewA, 242)
    ctrl.beginViewSwitch(viewA.id)
    await nextTick()
    ctrl.commitViewSettle(viewA.id)
    runBundleIfSettled()
    expect(computeSpy).toHaveBeenCalledTimes(2)
  })

  it('pauses routing during active node dragging and routes once on drag stop', async () => {
    const viewA = makeView('view-drag')
    const renderedView = ref<DiagramViewDto | null>(viewA)
    const liveBoundsById = ref<Map<string, NodeBounds>>(toBoundsMap(viewA))
    const draggingNodeIds = ref<Set<string>>(new Set())
    const computeSpy = vi.fn(computeViewEdgeLayout)

    const ctrl = useCanvasEdgeRouting({
      renderedView,
      liveBoundsById,
      draggingNodeIds,
      exportOnly: false,
    })

    ctrl.beginViewSwitch(viewA.id)
    ctrl.commitViewSettle(viewA.id)

    const routeNow = () => {
      const nodesById = new Map<string, NodeRoutingInfo>()
      for (const b of ctrl.effectiveRoutingBoundsById.value.values()) {
        nodesById.set(b.id, { ...b })
      }
      const edges: EdgeRoutingInput[] = viewA.edges.map((ve, idx) => ({
        id: ve.id,
        sourceNodeId: ve.sourceNodeId!,
        targetNodeId: ve.targetNodeId!,
        orderIndex: idx,
      }))
      return viewEdgeRoutingCache.getOrCompute(viewA.id, edges, nodesById, viewA.viewType, computeSpy)
    }

    routeNow()
    expect(computeSpy).toHaveBeenCalledTimes(1)

    // Start dragging node -> 15 pointer frames move node, routing snapshot stays frozen
    draggingNodeIds.value = new Set(['view-drag-n1'])
    await nextTick()
    for (let step = 1; step <= 15; step++) {
      const next = toBoundsMap(viewA)
      next.get('view-drag-n1')!.x += step * 12
      liveBoundsById.value = next
      await nextTick()
    }
    expect(ctrl.effectiveRoutingBoundsById.value.get('view-drag-n1')?.x).toBe(40)
    expect(computeSpy).toHaveBeenCalledTimes(1)

    // Drag stop -> routing snapshot updates to final x and computes exactly 1 new pass
    draggingNodeIds.value = new Set()
    await nextTick()
    expect(ctrl.effectiveRoutingBoundsById.value.get('view-drag-n1')?.x).toBe(40 + 15 * 12)
    routeNow()
    expect(computeSpy).toHaveBeenCalledTimes(2)
  })

  it('keeps exportOnly mode strictly synchronous and deterministic without settle timers', () => {
    const viewA = makeView('view-export')
    const renderedView = ref<DiagramViewDto | null>(viewA)
    const liveBoundsById = ref<Map<string, NodeBounds>>(toBoundsMap(viewA))
    const draggingNodeIds = ref<Set<string>>(new Set())

    const ctrl = useCanvasEdgeRouting({
      renderedView,
      liveBoundsById,
      draggingNodeIds,
      exportOnly: true,
    })

    expect(ctrl.isSettledForActiveView.value).toBe(true)
    expect(ctrl.effectiveRoutingBoundsById.value).toBe(liveBoundsById.value)
  })
})
