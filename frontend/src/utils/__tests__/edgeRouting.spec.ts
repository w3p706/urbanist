import { describe, expect, it } from 'vitest'
import {
  ELEMENT_TYPE_META,
  RELATIONSHIP_TYPE_META,
  formatUmlStereotype,
  isBpmnElement,
  type EdgeWaypointDto,
  type ElementType,
  type RelationshipType,
  type ViewType,
} from '@/types/models'
import {
  HANDLE_TO_POSITION,
  computeParallelEdgePath,
  computeViewEdgeLayout,
  type EdgeRoutingInput,
  type NodeRoutingInfo,
} from '@/utils/edgeRouting'

interface SampleElement {
  id: string
  elementType: ElementType
  bpmnIsExpanded?: boolean | null
}

interface SampleRelationship {
  id: string
  relationshipType: RelationshipType
  name?: string | null
  stereotype?: string | null
  influenceModifier?: string | null
  conditionExpression?: string | null
  crudFlags?: string | null
  isSystemOfRecord?: boolean | null
}

interface SampleViewNode {
  id: string
  elementId: string
  parentNodeId?: string | null
  x: number
  y: number
  width?: number
  height?: number
}

interface SampleViewEdge {
  id: string
  relationshipId: string
  sourceNodeId: string
  targetNodeId: string
  sourceHandle?: string | null
  targetHandle?: string | null
  waypoints?: EdgeWaypointDto[] | null
}

interface SampleView {
  id: string
  name: string
  viewType: ViewType
  nodes: SampleViewNode[]
  edges: SampleViewEdge[]
}

interface SampleModelJson {
  elements?: SampleElement[]
  relationships?: SampleRelationship[]
  views?: SampleView[]
}

const sampleModules = import.meta.glob<SampleModelJson>(
  '../../../../samples/**/*.v1.json',
  { eager: true, import: 'default' },
)

function isContainerElement(
  el: SampleElement | undefined,
  b: { id: string; x: number; y: number; width: number; height: number },
  allBounds: Array<{ id: string; x: number; y: number; width: number; height: number }>,
): boolean {
  if (!el) return false
  const t = el.elementType
  if (t === 'BPMN_Pool' || t === 'BPMN_Lane' || t === 'BPMN_Group') return true
  if (
    (t === 'BPMN_SubProcess' || t === 'BPMN_EventSubProcess' || t === 'BPMN_Transaction') &&
    el.bpmnIsExpanded !== false
  ) {
    return true
  }
  const meta = ELEMENT_TYPE_META[t]
  const isDedicated =
    t === 'ArchiMate_Grouping' || meta?.umlShape === 'package' || meta?.umlShape === 'frame'
  const isExpandable =
    t === 'ArchiMate_Location' ||
    t === 'ArchiMate_Node' ||
    t === 'ArchiMate_Plateau' ||
    t === 'UML_Node' ||
    t === 'UML_Device' ||
    t === 'UML_ExecutionEnvironment' ||
    t === 'UML_Component' ||
    t === 'UML_State'
  if (!isDedicated && !isExpandable) return false
  if (b.width > 290 || b.height > 140) return true
  return allBounds.some(
    (other) =>
      other.id !== b.id &&
      other.x + other.width / 2 > b.x &&
      other.x + other.width / 2 < b.x + b.width &&
      other.y + other.height / 2 > b.y &&
      other.y + other.height / 2 < b.y + b.height,
  )
}

function isCompactElement(el: SampleElement | undefined): boolean {
  if (!el) return false
  const meta = ELEMENT_TYPE_META[el.elementType]
  if (!meta) return false
  if (
    meta.umlShape &&
    ['initial', 'final', 'flow-final', 'diamond', 'fork-join', 'history', 'actor', 'execution', 'port'].includes(
      meta.umlShape,
    )
  ) {
    return true
  }
  if (meta.bpmnShape && ['event', 'gateway', 'data-object', 'data-store'].includes(meta.bpmnShape)) {
    return true
  }
  return false
}

function buildSampleRoutingInputs(model: SampleModelJson, view: SampleView) {
  const elementById = new Map((model.elements ?? []).map((e) => [e.id, e]))
  const relById = new Map((model.relationships ?? []).map((r) => [r.id, r]))
  const vnById = new Map(view.nodes.map((n) => [n.id, n]))
  const absMemo = new Map<string, { x: number; y: number }>()

  const resolveAbs = (id: string, stack = new Set<string>()): { x: number; y: number } => {
    const cached = absMemo.get(id)
    if (cached) return cached
    const vn = vnById.get(id)
    if (!vn || stack.has(id)) return { x: 0, y: 0 }
    if (vn.parentNodeId && vnById.has(vn.parentNodeId)) {
      stack.add(id)
      const p = resolveAbs(vn.parentNodeId, stack)
      const abs = { x: p.x + vn.x, y: p.y + vn.y }
      absMemo.set(id, abs)
      return abs
    }
    const abs = { x: vn.x, y: vn.y }
    absMemo.set(id, abs)
    return abs
  }

  const rawBounds = view.nodes.map((vn) => {
    const el = elementById.get(vn.elementId)
    const meta = el ? ELEMENT_TYPE_META[el.elementType] : undefined
    const isBpmn = Boolean(el && isBpmnElement(el.elementType))
    const isExec = el?.elementType === 'UML_ExecutionSpecification'
    const width = isExec
      ? 22
      : isBpmn
        ? vn.width || meta?.defaultWidth || 160
        : vn.width || 230
    const height = isExec
      ? Math.max(40, vn.height || 100)
      : isBpmn
        ? vn.height || meta?.defaultHeight || 80
        : vn.height || 108
    const abs = resolveAbs(vn.id)
    return { id: vn.id, x: abs.x, y: abs.y, width, height }
  })

  const nodesById = new Map<string, NodeRoutingInfo>()
  const isSequenceView = view.viewType === 'UmlSequence'
  rawBounds.forEach((b, idx) => {
    const vn = view.nodes[idx]
    const el = elementById.get(vn.elementId)
    const isSeqLife = isSequenceView && el?.elementType === 'UML_Lifeline'
    const isSeqExec = isSequenceView && el?.elementType === 'UML_ExecutionSpecification'
    nodesById.set(b.id, {
      ...b,
      isContainer: isContainerElement(el, b, rawBounds),
      isCompact: isCompactElement(el),
      isSequenceLifeline: isSeqLife,
      isSequenceExecution: isSeqExec,
      lifelineHeadHeight: isSeqLife ? 50 : undefined,
    })
  })

  const edges: EdgeRoutingInput[] = view.edges.map((ve, orderIndex) => {
    const rel = relById.get(ve.relationshipId)
    const relType = rel?.relationshipType ?? 'Association'
    const meta = RELATIONSHIP_TYPE_META[relType]
    const labelParts: string[] = []
    const stereoLabel = rel?.stereotype
      ? formatUmlStereotype(rel.stereotype)
      : meta.defaultStereotype || ''
    if (stereoLabel) labelParts.push(stereoLabel)
    if (rel?.name) labelParts.push(rel.name)
    if (relType === 'Influence' && rel?.influenceModifier) labelParts.push(rel.influenceModifier)
    if (relType === 'SequenceFlow' && rel?.conditionExpression && !rel?.name) {
      labelParts.push(`[${rel.conditionExpression}]`)
    }
    if (relType === 'Access' && rel?.crudFlags) {
      labelParts.push(`${rel.crudFlags}${rel.isSystemOfRecord ? '*' : ''}`)
    }
    return {
      id: ve.id,
      sourceNodeId: ve.sourceNodeId,
      targetNodeId: ve.targetNodeId,
      sourceHandle: ve.sourceHandle,
      targetHandle: ve.targetHandle,
      waypoints: ve.waypoints,
      label: labelParts.join(' '),
      relationshipType: relType,
      orderIndex,
    }
  })

  return { nodesById, edges }
}

function buildSyntheticGraph(nodeCount: number, edgeCount: number): {
  nodesById: Map<string, NodeRoutingInfo>
  edges: EdgeRoutingInput[]
} {
  const cols = Math.max(4, Math.ceil(Math.sqrt(nodeCount)))
  const nodesById = new Map<string, NodeRoutingInfo>()
  const nodeIds: string[] = []
  for (let i = 0; i < nodeCount; i++) {
    const id = `n-${i}`
    nodeIds.push(id)
    const col = i % cols
    const row = Math.floor(i / cols)
    nodesById.set(id, {
      id,
      x: 40 + col * 300,
      y: 40 + row * 180,
      width: 220,
      height: 100,
      isContainer: i % 25 === 0,
      isCompact: false,
    })
  }

  const edges: EdgeRoutingInput[] = []
  for (let i = 0; i < edgeCount; i++) {
    const srcIdx = (i * 7) % nodeCount
    // Mix short neighbor connections and long cross-grid connections so A*, channel separation & label avoidance all exercise
    const jump = i % 3 === 0 ? cols * 2 + 2 : i % 3 === 1 ? cols + 1 : 2
    let tgtIdx = (srcIdx + jump) % nodeCount
    if (tgtIdx === srcIdx) tgtIdx = (srcIdx + 1) % nodeCount
    edges.push({
      id: `e-${i}`,
      sourceNodeId: nodeIds[srcIdx],
      targetNodeId: nodeIds[tgtIdx],
      label: i % 2 === 0 ? `Rel ${i}` : '',
      relationshipType: 'Serving',
      orderIndex: i,
    })
  }

  return { nodesById, edges }
}

describe('edgeRouting – sample models & invariants', () => {
  const sampleEntries = Object.entries(sampleModules).sort(([a], [b]) => a.localeCompare(b))

  it('finds all ArchiMate, UML and BPMN sample models', () => {
    expect(sampleEntries.length).toBeGreaterThanOrEqual(8)
  })

  it('routes every view in all samples/*.v1.json deterministically and preserves invariants', () => {
    let totalViews = 0
    let totalEdges = 0

    for (const [, parsed] of sampleEntries) {
      for (const view of parsed.views ?? []) {
        totalViews++
        const { nodesById, edges } = buildSampleRoutingInputs(parsed, view)
        const layout1 = computeViewEdgeLayout(edges, nodesById, view.viewType)
        const layout2 = computeViewEdgeLayout(edges, nodesById, view.viewType)

        expect(layout1.edges.size).toBe(edges.length)

        for (const edge of edges) {
          totalEdges++
          const r1 = layout1.edges.get(edge.id)!
          const r2 = layout2.edges.get(edge.id)!
          expect(r1).toEqual(r2)

          const src = nodesById.get(edge.sourceNodeId)!
          const tgt = nodesById.get(edge.targetNodeId)!

          // Routed interior bends must stay orthogonal
          if (r1.routedInteriorPoints && r1.routedInteriorPoints.length >= 2) {
            for (let i = 0; i < r1.routedInteriorPoints.length - 1; i++) {
              const a = r1.routedInteriorPoints[i]
              const b = r1.routedInteriorPoints[i + 1]
              const isHoriz = Math.abs(a.y - b.y) < 0.5
              const isVert = Math.abs(a.x - b.x) < 0.5
              expect(isHoriz || isVert).toBe(true)
            }
          }

          // Labels must stay finite
          if (r1.labelPosition) {
            expect(Number.isFinite(r1.labelPosition.x)).toBe(true)
            expect(Number.isFinite(r1.labelPosition.y)).toBe(true)
          }

          // Final SVG path must be valid
          const srcAnchor = {
            x:
              r1.effectiveSourceHandle === 'left'
                ? src.x
                : r1.effectiveSourceHandle === 'right'
                  ? src.x + src.width
                  : src.x + src.width / 2,
            y:
              r1.effectiveSourceHandle === 'top'
                ? src.y
                : r1.effectiveSourceHandle === 'bottom'
                  ? src.y + src.height
                  : src.y + src.height / 2,
          }
          const tgtAnchor = {
            x:
              r1.effectiveTargetHandle === 'left'
                ? tgt.x
                : r1.effectiveTargetHandle === 'right'
                  ? tgt.x + tgt.width
                  : tgt.x + tgt.width / 2,
            y:
              r1.effectiveTargetHandle === 'top'
                ? tgt.y
                : r1.effectiveTargetHandle === 'bottom'
                  ? tgt.y + tgt.height
                  : tgt.y + tgt.height / 2,
          }
          const geom = computeParallelEdgePath({
            sourceX: srcAnchor.x,
            sourceY: srcAnchor.y,
            targetX: tgtAnchor.x,
            targetY: tgtAnchor.y,
            sourcePosition: HANDLE_TO_POSITION[r1.effectiveSourceHandle],
            targetPosition: HANDLE_TO_POSITION[r1.effectiveTargetHandle],
            sourceWidth: src.width,
            sourceHeight: src.height,
            targetWidth: tgt.width,
            targetHeight: tgt.height,
            parallelIndex: r1.parallelIndex,
            parallelCount: r1.parallelCount,
            centeredIndex: r1.centeredIndex,
            isSelfLoop: r1.isSelfLoop,
            waypoints: edge.waypoints ?? [],
            sourceAnchorOffset: r1.sourceAnchorOffset,
            targetAnchorOffset: r1.targetAnchorOffset,
            routedInteriorPoints: r1.routedInteriorPoints,
            isSequenceMessage: r1.isSequenceMessage,
            sourceIsExecution: Boolean(src.isSequenceExecution),
            targetIsExecution: Boolean(tgt.isSequenceExecution),
            sourceBarHalfWidth: r1.sourceBarHalfWidth,
            targetBarHalfWidth: r1.targetBarHalfWidth,
            sequenceY: r1.sequenceY,
            labelPosition: r1.labelPosition,
          })
          expect(geom.path.startsWith('M')).toBe(true)
          expect(geom.path.length).toBeGreaterThan(4)
        }

        if (view.viewType === 'UmlSequence' && edges.length > 0) {
          expect(layout1.sequenceBottomY).not.toBeNull()
          const seqEdges = Array.from(layout1.edges.values()).filter((e) => e.isSequenceMessage)
          expect(seqEdges.length).toBeGreaterThan(0)
          for (const se of seqEdges) {
            expect(se.sequenceY).not.toBeNull()
          }
        }
      }
    }

    expect(totalViews).toBeGreaterThanOrEqual(40)
    expect(totalEdges).toBeGreaterThanOrEqual(150)
  })

  it('fans out parallel edges and routes around non-container obstacles while ignoring containers', () => {
    const nodesById = new Map<string, NodeRoutingInfo>([
      ['src', { id: 'src', x: 40, y: 100, width: 200, height: 100, isContainer: false }],
      ['blocker', { id: 'blocker', x: 340, y: 100, width: 200, height: 100, isContainer: false }],
      ['tgt', { id: 'tgt', x: 640, y: 100, width: 200, height: 100, isContainer: false }],
      ['group', { id: 'group', x: 20, y: 40, width: 860, height: 240, isContainer: true }],
    ])

    const edges: EdgeRoutingInput[] = [
      { id: 'e1', sourceNodeId: 'src', targetNodeId: 'tgt', label: 'Flow 1', relationshipType: 'Flow' },
      { id: 'e2', sourceNodeId: 'src', targetNodeId: 'tgt', label: 'Flow 2', relationshipType: 'Flow' },
    ]

    const layout = computeViewEdgeLayout(edges, nodesById, 'ArchiMateApplication')
    const r1 = layout.edges.get('e1')!
    const r2 = layout.edges.get('e2')!

    expect(r1.parallelCount).toBe(2)
    expect(r2.parallelCount).toBe(2)
    expect(r1.sourceAnchorOffset.y).not.toBe(r2.sourceAnchorOffset.y)
    // Both routes must avoid the middle blocker using interior bend points
    expect(r1.routedInteriorPoints?.length ?? 0).toBeGreaterThan(0)
    expect(r2.routedInteriorPoints?.length ?? 0).toBeGreaterThan(0)
    // Labels must not overlap each other
    expect(r1.labelPosition).not.toBeNull()
    expect(r2.labelPosition).not.toBeNull()
    const labelDist = Math.hypot(
      r1.labelPosition!.x - r2.labelPosition!.x,
      r1.labelPosition!.y - r2.labelPosition!.y,
    )
    expect(labelDist).toBeGreaterThan(15)
  })
})

describe('edgeRouting – synthetic scaling benchmarks', () => {
  it('routes 100 nodes / 150 edges well under the 350 ms budget', () => {
    const { nodesById, edges } = buildSyntheticGraph(100, 150)
    // Warm up JIT
    computeViewEdgeLayout(edges, nodesById, 'ArchiMateApplication')

    const t0 = performance.now()
    const layout = computeViewEdgeLayout(edges, nodesById, 'ArchiMateApplication')
    const elapsedMs = performance.now() - t0

    expect(layout.edges.size).toBe(150)
    expect(elapsedMs).toBeLessThan(350)
  })

  it('scales cleanly across 50/80, 100/180, 200/350 and 260/420 graphs', () => {
    const tiers: Array<[number, number, number]> = [
      [50, 80, 200],
      [100, 180, 350],
      [200, 350, 600],
      [260, 420, 800],
    ]

    for (const [nodeCount, edgeCount, budgetMs] of tiers) {
      const { nodesById, edges } = buildSyntheticGraph(nodeCount, edgeCount)
      const t0 = performance.now()
      const layout = computeViewEdgeLayout(edges, nodesById, 'ArchiMateApplication')
      const elapsedMs = performance.now() - t0
      expect(layout.edges.size).toBe(edgeCount)
      expect(elapsedMs).toBeLessThan(budgetMs)
    }
  })
})
