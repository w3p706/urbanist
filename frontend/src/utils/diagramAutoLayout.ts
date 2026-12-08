import ELK, { type ElkExtendedEdge, type ElkNode } from 'elkjs/lib/elk.bundled.js'
import {
  ELEMENT_TYPE_META,
  isArchiMateElement,
  isBpmnElement,
  type AiDiagramDraftResponse,
  type AiLayoutPlanResponse,
  type AiStagedElementDto,
  type AiStagedRelationshipDto,
  type ArchiMateLayer,
  type DiagramViewDto,
  type EdgeHandleId,
  type ElementType,
  type ViewType,
} from '@/types/models'
import { isVisualContainment } from '@/utils/diagramContainment'
import { FREE_SHAPE_SIZE_STEP, usesFreeShapeSizeStep } from '@/utils/nodeSizing'

const elk = new ELK()

export interface ComputedNodeLayout {
  refId: string
  x: number
  y: number
  width: number
  height: number
  parentRefId: string | null
}

export interface ComputedEdgeHandles {
  refId: string
  sourceHandle: EdgeHandleId | null
  targetHandle: EdgeHandleId | null
}

export interface ComputedDraftLayout {
  nodesByRef: Map<string, ComputedNodeLayout>
  edgesByRef: Map<string, ComputedEdgeHandles>
}

const ARCHIMATE_LAYER_RANK: Record<ArchiMateLayer, number> = {
  motivation: 0,
  strategy: 1,
  business: 2,
  application: 3,
  technology: 4,
  physical: 4,
  implementation: 5,
  composite: 3,
}

const UPWARD_ARCHIMATE_RELS = new Set(['Serving', 'Realization', 'Influence'])
const UPWARD_UML_RELS = new Set(['Generalization', 'InterfaceRealization', 'Realization'])

function snap(val: number): number {
  return Math.round(val / 10) * 10
}

/** Rounds a size up to the next multiple of `step` so estimated content still fits. */
function ceilTo(val: number, step: number): number {
  return Math.ceil(val / step) * step
}

/**
 * Computes realistic width/height BEFORE graph layout so UML compartments and BPMN symbols never overlap.
 */
export function estimateElementSize(el: AiStagedElementDto): { width: number; height: number } {
  const meta = ELEMENT_TYPE_META[el.elementType]
  const isBpmn = isBpmnElement(el.elementType)
  const isCompactUml = Boolean(
    meta?.umlShape &&
      ['initial', 'final', 'flow-final', 'diamond', 'fork-join', 'history', 'actor', 'execution', 'port'].includes(
        meta.umlShape,
      ),
  )

  if (el.elementType === 'BPMN_Pool') {
    return el.bpmnIsExpanded === false ? { width: 760, height: 76 } : { width: 820, height: 220 }
  }
  if (el.elementType === 'BPMN_Lane') {
    return { width: 784, height: 170 }
  }

  // Calibrated to real rendered EaElementNode.vue card dimensions (max-width: 280px, header + path + tags ~125px)
  let width = isBpmn || isCompactUml ? (meta?.defaultWidth ?? 160) : Math.max(meta?.defaultWidth ?? 220, 280)
  let height = isBpmn || isCompactUml ? (meta?.defaultHeight ?? 80) : Math.max(meta?.defaultHeight ?? 100, 125)

  if (!isBpmn && !isCompactUml && el.title.length > 36) {
    height = Math.max(height, 145)
  }

  // UML compartments (attributes & operations rendered inside EaElementNode)
  const attrCount = Math.min(8, (el.attributes ?? []).filter((a) => a.trim().length > 0).length)
  const opCount = Math.min(8, (el.operations ?? []).filter((o) => o.trim().length > 0).length)
  if (attrCount > 0 || opCount > 0) {
    const extraHeight =
      (attrCount > 0 ? 18 + attrCount * 20 : 0) + (opCount > 0 ? 18 + opCount * 20 : 0)
    height = Math.max(height, 92 + extraHeight)
    width = 280
  }

  // Free block shapes use 20px size steps so their centre (and handles) land on the 10px grid.
  if (usesFreeShapeSizeStep(el.elementType)) {
    return { width: ceilTo(width, FREE_SHAPE_SIZE_STEP), height: ceilTo(height, FREE_SHAPE_SIZE_STEP) }
  }
  return { width: snap(width), height: snap(height) }
}

function getArchiMateLayerRank(type: ElementType): number {
  const meta = ELEMENT_TYPE_META[type]
  if (meta?.notation === 'ArchiMate' && meta.layer) {
    return ARCHIMATE_LAYER_RANK[meta.layer] ?? 3
  }
  if (meta?.notation === 'UML') return 4
  return 3
}

/**
 * Main entry point: computes clean deterministic coordinates for ArchiMate, UML, or BPMN drafts.
 */
export async function computeAiDraftLayout(
  draft: AiDiagramDraftResponse,
  existingView: DiagramViewDto | null,
): Promise<ComputedDraftLayout> {
  if (draft.mode === 'extendView' && existingView) {
    return computeExtendViewLayout(draft, existingView)
  }

  if (draft.proposedViewType === 'BpmnProcess' || draft.proposedViewType === 'BpmnCollaboration') {
    return computeBpmnSwimlaneLayout(draft)
  }

  if (draft.proposedViewType === 'UmlSequence') {
    return computeUmlSequenceLayout(draft)
  }

  return computeLayeredElkLayout(draft)
}

// Inner padding of visual containers (Grouping, Location, Node, Plateau, UML packages/frames) around their members;
// the top padding leaves room for the container's title and icon.
const CONTAINER_PAD_X = 40
const CONTAINER_PAD_TOP = 60
const CONTAINER_PAD_BOTTOM = 40

/**
 * Layered Sugiyama layout (ELK) tuned for ArchiMate viewpoints & UML structure/behavior diagrams.
 * Elements whose `parentRefId` points to a visual container are laid out inside that container first;
 * the container then grows to enclose them and is laid out as a single block on its own level.
 * All returned coordinates are absolute (visual nesting never sets a parent node).
 */
async function computeLayeredElkLayout(draft: AiDiagramDraftResponse): Promise<ComputedDraftLayout> {
  const nodesByRef = new Map<string, ComputedNodeLayout>()
  const edgesByRef = new Map<string, ComputedEdgeHandles>()

  if (draft.elements.length === 0) {
    return { nodesByRef, edgesByRef }
  }

  const isArchiView = draft.proposedViewType.startsWith('ArchiMate')
  const isHorizontalFlow =
    draft.proposedViewType === 'UmlActivity' ||
    draft.proposedViewType === 'UmlStateMachine' ||
    draft.proposedViewType === 'UmlUseCase'

  const elByRef = new Map(draft.elements.map((e) => [e.refId, e]))
  const sizes = new Map<string, { width: number; height: number }>()
  for (const el of draft.elements) {
    sizes.set(el.refId, estimateElementSize(el))
  }

  // 1. Resolve visual containment (ignore unknown parents, non-containers and cycles)
  const visualParent = new Map<string, string>()
  for (const el of draft.elements) {
    const parent = el.parentRefId ? elByRef.get(el.parentRefId) : undefined
    if (parent && parent.refId !== el.refId && isVisualContainment(parent.elementType, el.elementType)) {
      visualParent.set(el.refId, parent.refId)
    }
  }
  for (const el of draft.elements) {
    const seen = new Set<string>([el.refId])
    let cur = visualParent.get(el.refId)
    while (cur !== undefined) {
      if (seen.has(cur)) {
        visualParent.delete(el.refId)
        break
      }
      seen.add(cur)
      cur = visualParent.get(cur)
    }
  }

  const childrenOf = new Map<string | null, string[]>()
  for (const el of draft.elements) {
    const parent = visualParent.get(el.refId) ?? null
    const list = childrenOf.get(parent) ?? []
    list.push(el.refId)
    childrenOf.set(parent, list)
  }

  /** The ancestor-or-self of `refId` that is a direct member of `level` (null = canvas root). */
  function memberAtLevel(refId: string, level: string | null): string | null {
    let cur: string | undefined = refId
    while (cur !== undefined) {
      const parent: string | null = visualParent.get(cur) ?? null
      if (parent === level) return cur
      cur = parent ?? undefined
    }
    return null
  }

  async function runElk(members: string[]): Promise<Map<string, { x: number; y: number }>> {
    const memberSet = new Set(members)
    const positions = new Map<string, { x: number; y: number }>()
    const level = visualParent.get(members[0]!) ?? null

    const elkChildren: ElkNode[] = members.map((refId) => {
      const el = elByRef.get(refId)!
      const size = sizes.get(refId)!
      const layoutOptions: Record<string, string> = {}
      if (isArchiView && isArchiMateElement(el.elementType)) {
        layoutOptions['elk.partitioning.partition'] = String(getArchiMateLayerRank(el.elementType))
      }
      return { id: refId, width: size.width, height: size.height, layoutOptions }
    })

    const elkEdges: ElkExtendedEdge[] = []
    for (const rel of draft.relationships) {
      if (!elByRef.has(rel.sourceRefId) || !elByRef.has(rel.targetRefId)) continue
      if (rel.sourceRefId === rel.targetRefId) continue

      // Edges into or out of a container's members pull on the container block at this level
      const srcMember = memberAtLevel(rel.sourceRefId, level)
      const tgtMember = memberAtLevel(rel.targetRefId, level)
      if (!srcMember || !tgtMember || srcMember === tgtMember) continue
      if (!memberSet.has(srcMember) || !memberSet.has(tgtMember)) continue

      const srcEl = elByRef.get(rel.sourceRefId)!
      const tgtEl = elByRef.get(rel.targetRefId)!

      // Invert upward-pointing ArchiMate/UML edges solely for ELK layering so Business/Superclasses stay on top
      let elkSrc = srcMember
      let elkTgt = tgtMember
      if (isArchiView && UPWARD_ARCHIMATE_RELS.has(rel.relationshipType)) {
        const srcRank = getArchiMateLayerRank(srcEl.elementType)
        const tgtRank = getArchiMateLayerRank(tgtEl.elementType)
        if (srcRank >= tgtRank) {
          elkSrc = tgtMember
          elkTgt = srcMember
        }
      } else if (!isArchiView && !isHorizontalFlow && UPWARD_UML_RELS.has(rel.relationshipType)) {
        elkSrc = tgtMember
        elkTgt = srcMember
      }

      elkEdges.push({ id: rel.refId, sources: [elkSrc], targets: [elkTgt] })
    }

    const graph: ElkNode = {
      id: 'root',
      layoutOptions: {
        'elk.algorithm': 'layered',
        'elk.direction': isHorizontalFlow ? 'RIGHT' : 'DOWN',
        'elk.layered.spacing.nodeNodeBetweenLayers': isHorizontalFlow ? '130' : '110',
        'elk.spacing.nodeNode': '110',
        'elk.spacing.componentComponent': '120',
        'elk.layered.nodePlacement.strategy': 'BRANDES_KOEPF',
        ...(isArchiView ? { 'elk.partitioning.activate': 'true' } : {}),
      },
      children: elkChildren,
      edges: elkEdges,
    }

    try {
      const laidOut = await elk.layout(graph)
      for (const child of laidOut.children ?? []) {
        positions.set(child.id, { x: child.x ?? 0, y: child.y ?? 0 })
      }
    } catch {
      // Clean grid fallback if ELK ever encounters a degenerate graph
      const cols = Math.max(2, Math.ceil(Math.sqrt(members.length)))
      members.forEach((refId, idx) => {
        positions.set(refId, { x: (idx % cols) * 290, y: Math.floor(idx / cols) * 180 })
      })
    }

    // Normalize so the level's content starts at (0, 0)
    let minX = Infinity
    let minY = Infinity
    for (const p of positions.values()) {
      minX = Math.min(minX, p.x)
      minY = Math.min(minY, p.y)
    }
    for (const [refId, p] of positions) {
      positions.set(refId, { x: snap(p.x - minX), y: snap(p.y - minY) })
    }
    return positions
  }

  // 2. Lay out levels bottom-up: inner members first, then grow each container to enclose them
  const relative = new Map<string, { x: number; y: number }>()
  async function layoutLevel(level: string | null): Promise<void> {
    const members = childrenOf.get(level) ?? []
    if (members.length === 0) return

    for (const refId of members) {
      const inner = childrenOf.get(refId)
      if (!inner || inner.length === 0) continue
      await layoutLevel(refId)
      let innerWidth = 0
      let innerHeight = 0
      for (const childRef of inner) {
        const pos = relative.get(childRef)!
        const size = sizes.get(childRef)!
        innerWidth = Math.max(innerWidth, pos.x + size.width)
        innerHeight = Math.max(innerHeight, pos.y + size.height)
      }
      const own = sizes.get(refId)!
      sizes.set(refId, {
        width: Math.max(own.width, ceilTo(innerWidth + 2 * CONTAINER_PAD_X, FREE_SHAPE_SIZE_STEP)),
        height: Math.max(own.height, ceilTo(innerHeight + CONTAINER_PAD_TOP + CONTAINER_PAD_BOTTOM, FREE_SHAPE_SIZE_STEP)),
      })
    }

    for (const [refId, pos] of await runElk(members)) {
      relative.set(refId, pos)
    }
  }
  await layoutLevel(null)

  // 3. Convert to absolute coordinates top-down
  function place(level: string | null, originX: number, originY: number): void {
    for (const refId of childrenOf.get(level) ?? []) {
      const rel = relative.get(refId) ?? { x: 0, y: 0 }
      const size = sizes.get(refId)!
      const x = snap(originX + rel.x)
      const y = snap(originY + rel.y)
      nodesByRef.set(refId, { refId, x, y, width: size.width, height: size.height, parentRefId: null })
      place(refId, x + CONTAINER_PAD_X, y + CONTAINER_PAD_TOP)
    }
  }
  place(null, 80, 70)

  // Pick clean handles based on relative node centers
  for (const rel of draft.relationships) {
    const src = nodesByRef.get(rel.sourceRefId)
    const tgt = nodesByRef.get(rel.targetRefId)
    if (!src || !tgt) continue
    edgesByRef.set(rel.refId, pickBestHandles(src, tgt))
  }

  return { nodesByRef, edgesByRef }
}

/**
 * Dedicated horizontal lifeline layout for UML Sequence diagrams.
 */
function computeUmlSequenceLayout(draft: AiDiagramDraftResponse): ComputedDraftLayout {
  const nodesByRef = new Map<string, ComputedNodeLayout>()
  const edgesByRef = new Map<string, ComputedEdgeHandles>()

  const lifelines = draft.elements.filter(
    (e) => e.elementType === 'UML_Lifeline' || e.elementType === 'UML_Actor',
  )
  const lifelineRefSet = new Set(lifelines.map((e) => e.refId))
  const executions = draft.elements.filter(
    (e) => e.elementType === 'UML_ExecutionSpecification' && e.parentRefId && lifelineRefSet.has(e.parentRefId),
  )
  const execRefSet = new Set(executions.map((e) => e.refId))
  const others = draft.elements.filter(
    (e) => !lifelineRefSet.has(e.refId) && !execRefSet.has(e.refId),
  )

  let cursorX = 80
  for (const el of lifelines) {
    const size = estimateElementSize(el)
    const height = el.elementType === 'UML_Lifeline' ? Math.max(size.height, 280) : size.height
    nodesByRef.set(el.refId, {
      refId: el.refId,
      x: snap(cursorX),
      y: 80,
      width: size.width,
      height,
      parentRefId: null,
    })
    cursorX += size.width + 110
  }

  // Place attached UML_ExecutionSpecification bars centered on their parent lifeline stem
  const execCursorByParent = new Map<string, number>()
  let maxLifelineBottom = 360
  for (const exec of executions) {
    const parent = nodesByRef.get(exec.parentRefId!)
    if (!parent) continue
    const barW = 22
    const barH = 100
    const nextRelY = execCursorByParent.get(parent.refId) ?? 70
    nodesByRef.set(exec.refId, {
      refId: exec.refId,
      x: Math.round((parent.width - barW) / 2),
      y: snap(nextRelY),
      width: barW,
      height: barH,
      parentRefId: parent.refId,
    })
    execCursorByParent.set(parent.refId, nextRelY + barH + 24)
    maxLifelineBottom = Math.max(maxLifelineBottom, parent.y + nextRelY + barH + 30)
  }

  // Ensure all lifelines stretch past the lowest execution bar
  for (const el of lifelines) {
    if (el.elementType !== 'UML_Lifeline') continue
    const layout = nodesByRef.get(el.refId)
    if (layout) {
      layout.height = Math.max(layout.height, snap(maxLifelineBottom - layout.y))
    }
  }

  let otherX = 80
  const othersY = snap(maxLifelineBottom + 40)
  for (const el of others) {
    const size = estimateElementSize(el)
    nodesByRef.set(el.refId, {
      refId: el.refId,
      x: snap(otherX),
      y: othersY,
      width: size.width,
      height: size.height,
      parentRefId: null,
    })
    otherX += size.width + 70
  }

  const absBounds = computeAbsoluteBounds(nodesByRef)
  for (const rel of draft.relationships) {
    const src = absBounds.get(rel.sourceRefId)
    const tgt = absBounds.get(rel.targetRefId)
    if (!src || !tgt) continue
    const srcCx = src.x + src.width / 2
    const tgtCx = tgt.x + tgt.width / 2
    if (srcCx <= tgtCx) {
      edgesByRef.set(rel.refId, { refId: rel.refId, sourceHandle: 'right', targetHandle: 'left' })
    } else {
      edgesByRef.set(rel.refId, { refId: rel.refId, sourceHandle: 'left', targetHandle: 'right' })
    }
  }

  return { nodesByRef, edgesByRef }
}

/**
 * BPMN 2.0.2 Left-to-Right Swimlane Layout with true relative Pool -> Lane -> FlowNode -> BoundaryEvent coordinates.
 */
async function computeBpmnSwimlaneLayout(
  draft: AiDiagramDraftResponse,
): Promise<ComputedDraftLayout> {
  const nodesByRef = new Map<string, ComputedNodeLayout>()
  const edgesByRef = new Map<string, ComputedEdgeHandles>()

  const elByRef = new Map(draft.elements.map((e) => [e.refId, e]))
  const childrenByParent = new Map<string, AiStagedElementDto[]>()

  for (const el of draft.elements) {
    if (el.parentRefId && elByRef.has(el.parentRefId)) {
      const list = childrenByParent.get(el.parentRefId) ?? []
      list.push(el)
      childrenByParent.set(el.parentRefId, list)
    }
  }

  // Compute global left-to-right topological rank across SequenceFlow edges so cross-lane flows progress L->R
  const flowRank = computeHorizontalFlowRanks(draft.elements, draft.relationships)

  const pools = draft.elements.filter((e) => e.elementType === 'BPMN_Pool')
  const blackBoxPools = pools.filter(
    (p) => p.bpmnIsExpanded === false || (childrenByParent.get(p.refId)?.length ?? 0) === 0,
  )
  const whiteBoxPools = pools.filter((p) => !blackBoxPools.includes(p))

  const POOL_HEADER_W = 36
  const LANE_HEADER_W = 34
  const NODE_PAD_X = 56
  const LANE_PAD_Y = 34
  const START_X = 60

  let cursorY = 40
  let maxPoolWidth = 760

  // 1. Place top Black-Box pools (e.g., "Kunde" / external participant) first
  const placedTopBlackBox = blackBoxPools.slice(0, 1)
  const remainingBlackBox = blackBoxPools.slice(1)

  for (const bb of placedTopBlackBox) {
    nodesByRef.set(bb.refId, {
      refId: bb.refId,
      x: START_X,
      y: cursorY,
      width: maxPoolWidth,
      height: 76,
      parentRefId: null,
    })
    cursorY += 76 + 54
  }

  // 2. Layout White-Box Pools with their nested Lanes & FlowNodes
  for (const pool of whiteBoxPools) {
    const directChildren = childrenByParent.get(pool.refId) ?? []
    const lanes = directChildren.filter((c) => c.elementType === 'BPMN_Lane')
    const directNonLanes = directChildren.filter((c) => c.elementType !== 'BPMN_Lane')

    if (lanes.length > 0) {
      let laneY = 0
      let widestLane = 720
      const laneLayouts: ComputedNodeLayout[] = []

      for (const lane of lanes) {
        const laneItems = (childrenByParent.get(lane.refId) ?? []).filter(
          (n) => n.elementType !== 'BPMN_BoundaryEvent',
        )
        const { width: contentW, height: contentH } = layoutBpmnRowContainer(
          lane.refId,
          laneItems,
          childrenByParent,
          flowRank,
          LANE_HEADER_W + 34,
          LANE_PAD_Y,
          NODE_PAD_X,
          nodesByRef,
        )
        const laneHeight = Math.max(160, snap(contentH))
        const laneWidth = Math.max(720, snap(contentW))
        widestLane = Math.max(widestLane, laneWidth)

        const laneLayout: ComputedNodeLayout = {
          refId: lane.refId,
          x: POOL_HEADER_W,
          y: laneY,
          width: laneWidth,
          height: laneHeight,
          parentRefId: pool.refId,
        }
        laneLayouts.push(laneLayout)
        laneY += laneHeight
      }

      // Normalize all lanes inside the same Pool to identical full width
      for (const ll of laneLayouts) {
        ll.width = widestLane
        nodesByRef.set(ll.refId, ll)
      }

      const poolWidth = POOL_HEADER_W + widestLane
      maxPoolWidth = Math.max(maxPoolWidth, poolWidth)

      nodesByRef.set(pool.refId, {
        refId: pool.refId,
        x: START_X,
        y: cursorY,
        width: poolWidth,
        height: Math.max(180, laneY),
        parentRefId: null,
      })
      cursorY += Math.max(180, laneY) + 54
    } else {
      // White-box pool without explicit lanes
      const items = directNonLanes.filter((n) => n.elementType !== 'BPMN_BoundaryEvent')
      const { width: contentW, height: contentH } = layoutBpmnRowContainer(
        pool.refId,
        items,
        childrenByParent,
        flowRank,
        POOL_HEADER_W + 44,
        LANE_PAD_Y,
        NODE_PAD_X,
        nodesByRef,
      )
      const poolWidth = Math.max(760, snap(contentW))
      const poolHeight = Math.max(190, snap(contentH))
      maxPoolWidth = Math.max(maxPoolWidth, poolWidth)

      nodesByRef.set(pool.refId, {
        refId: pool.refId,
        x: START_X,
        y: cursorY,
        width: poolWidth,
        height: poolHeight,
        parentRefId: null,
      })
      cursorY += poolHeight + 54
    }
  }

  // Sync top black-box pool width to match main pool width cleanly
  for (const bb of placedTopBlackBox) {
    const existing = nodesByRef.get(bb.refId)
    if (existing) existing.width = maxPoolWidth
  }

  // 3. Remaining Black-Box pools below
  for (const bb of remainingBlackBox) {
    nodesByRef.set(bb.refId, {
      refId: bb.refId,
      x: START_X,
      y: cursorY,
      width: maxPoolWidth,
      height: 76,
      parentRefId: null,
    })
    cursorY += 76 + 50
  }

  // 4. Standalone BPMN flow nodes (e.g. simple BpmnProcess without Pools)
  const unplacedBpmn = draft.elements.filter(
    (e) =>
      isBpmnElement(e.elementType) &&
      !nodesByRef.has(e.refId) &&
      e.elementType !== 'BPMN_BoundaryEvent',
  )
  if (unplacedBpmn.length > 0) {
    const { height: flowH } = layoutBpmnRowContainer(
      null,
      unplacedBpmn,
      childrenByParent,
      flowRank,
      START_X,
      cursorY,
      NODE_PAD_X,
      nodesByRef,
    )
    cursorY += Math.max(150, snap(flowH)) + 40
  }

  // 5. Cross-notation reused elements (e.g. ArchiMate ApplicationComponents / UML Components) placed neatly below
  const crossElements = draft.elements.filter((e) => !nodesByRef.has(e.refId))
  let crossX = START_X + 40
  for (const el of crossElements) {
    const size = estimateElementSize(el)
    nodesByRef.set(el.refId, {
      refId: el.refId,
      x: snap(crossX),
      y: snap(cursorY + 20),
      width: size.width,
      height: size.height,
      parentRefId: null,
    })
    crossX += size.width + 60
  }

  // 6. Compute absolute bounds to assign clean BPMN handles (SequenceFlow right->left, MessageFlow vertical)
  const absBounds = computeAbsoluteBounds(nodesByRef)
  for (const rel of draft.relationships) {
    const src = absBounds.get(rel.sourceRefId)
    const tgt = absBounds.get(rel.targetRefId)
    if (!src || !tgt) continue

    if (rel.relationshipType === 'MessageFlow') {
      const srcBelow = src.y > tgt.y
      edgesByRef.set(rel.refId, {
        refId: rel.refId,
        sourceHandle: srcBelow ? 'top' : 'bottom',
        targetHandle: srcBelow ? 'bottom' : 'top',
      })
    } else if (rel.relationshipType === 'SequenceFlow') {
      const dx = tgt.x + tgt.width / 2 - (src.x + src.width / 2)
      const dy = tgt.y + tgt.height / 2 - (src.y + src.height / 2)
      if (Math.abs(dx) >= Math.abs(dy) * 0.7 && dx >= 0) {
        edgesByRef.set(rel.refId, { refId: rel.refId, sourceHandle: 'right', targetHandle: 'left' })
      } else if (dy > 40) {
        edgesByRef.set(rel.refId, { refId: rel.refId, sourceHandle: 'bottom', targetHandle: 'top' })
      } else if (dy < -40) {
        edgesByRef.set(rel.refId, { refId: rel.refId, sourceHandle: 'top', targetHandle: 'bottom' })
      } else {
        edgesByRef.set(rel.refId, { refId: rel.refId, sourceHandle: 'right', targetHandle: 'left' })
      }
    } else {
      edgesByRef.set(rel.refId, pickBestHandles(src, tgt))
    }
  }

  return { nodesByRef, edgesByRef }
}

function layoutBpmnRowContainer(
  parentRefId: string | null,
  items: AiStagedElementDto[],
  childrenByParent: Map<string, AiStagedElementDto[]>,
  flowRank: Map<string, number>,
  startX: number,
  startY: number,
  gapX: number,
  nodesByRef: Map<string, ComputedNodeLayout>,
): { width: number; height: number } {
  if (items.length === 0) {
    return { width: 720, height: 150 }
  }

  // Group items by their global horizontal flow rank
  const byRank = new Map<number, AiStagedElementDto[]>()
  for (const item of items) {
    const r = flowRank.get(item.refId) ?? 0
    const bucket = byRank.get(r) ?? []
    bucket.push(item)
    byRank.set(r, bucket)
  }

  const sortedRanks = [...byRank.keys()].sort((a, b) => a - b)
  const colSlotWidth = 210
  let maxX = startX + 200
  let maxY = startY + 110

  // Map rank indices to x positions using global rank so cross-lane handoffs align horizontally
  const minRank = sortedRanks[0] ?? 0
  let prevRight = startX - gapX

  for (const rank of sortedRanks) {
    const colItems = byRank.get(rank)!
    const idealX = startX + (rank - minRank) * colSlotWidth
    const colX = snap(Math.max(idealX, prevRight + gapX))

    let colWidth = 0
    let colY = startY

    for (const item of colItems) {
      const size = estimateElementSize(item)
      // Vertically center small events/gateways around standard task center
      const centerOffset = colItems.length === 1 && size.height < 80 ? Math.round((80 - size.height) / 2) : 0
      const itemY = snap(colY + centerOffset)

      nodesByRef.set(item.refId, {
        refId: item.refId,
        x: colX,
        y: itemY,
        width: size.width,
        height: size.height,
        parentRefId,
      })

      // Attach any BPMN_BoundaryEvents cleanly onto the host Activity's bottom edge
      const boundaryEvents = (childrenByParent.get(item.refId) ?? []).filter(
        (c) => c.elementType === 'BPMN_BoundaryEvent',
      )
      boundaryEvents.forEach((be, bIdx) => {
        const beSize = estimateElementSize(be)
        nodesByRef.set(be.refId, {
          refId: be.refId,
          x: snap(Math.max(8, size.width - 44 - bIdx * 48)),
          y: snap(size.height - beSize.height / 2),
          width: beSize.width,
          height: beSize.height,
          parentRefId: item.refId,
        })
      })

      colWidth = Math.max(colWidth, size.width)
      colY += size.height + 36
      maxY = Math.max(maxY, colY + (boundaryEvents.length > 0 ? 20 : 0))
    }

    prevRight = colX + colWidth
    maxX = Math.max(maxX, prevRight + 60)
  }

  return {
    width: maxX + 20,
    height: maxY - startY + 46,
  }
}

function computeHorizontalFlowRanks(
  elements: AiStagedElementDto[],
  relationships: AiStagedRelationshipDto[],
): Map<string, number> {
  const ranks = new Map<string, number>()
  const adj = new Map<string, string[]>()
  const inDegree = new Map<string, number>()

  for (const el of elements) {
    ranks.set(el.refId, 0)
    adj.set(el.refId, [])
    inDegree.set(el.refId, 0)
  }

  for (const rel of relationships) {
    if (rel.relationshipType !== 'SequenceFlow') continue
    if (!adj.has(rel.sourceRefId) || !adj.has(rel.targetRefId)) continue
    if (rel.sourceRefId === rel.targetRefId) continue
    adj.get(rel.sourceRefId)!.push(rel.targetRefId)
    inDegree.set(rel.targetRefId, (inDegree.get(rel.targetRefId) ?? 0) + 1)
  }

  // Kahn topological longest-path ranking (cycle-safe)
  const queue: string[] = []
  for (const [id, deg] of inDegree.entries()) {
    if (deg === 0) queue.push(id)
  }

  let processed = 0
  while (queue.length > 0 && processed < elements.length * 2) {
    const cur = queue.shift()!
    processed++
    const curRank = ranks.get(cur) ?? 0
    for (const next of adj.get(cur) ?? []) {
      ranks.set(next, Math.max(ranks.get(next) ?? 0, curRank + 1))
      const nextDeg = (inDegree.get(next) ?? 1) - 1
      inDegree.set(next, nextDeg)
      if (nextDeg === 0) {
        queue.push(next)
      }
    }
  }

  return ranks
}

/**
 * Extend-view layout: keeps all already-placed ViewNodes untouched and places new nodes neatly alongside.
 */
async function computeExtendViewLayout(
  draft: AiDiagramDraftResponse,
  existingView: DiagramViewDto,
): Promise<ComputedDraftLayout> {
  const nodesByRef = new Map<string, ComputedNodeLayout>()
  const edgesByRef = new Map<string, ComputedEdgeHandles>()

  // 1. Preserve existing nodes' exact positions
  let maxRight = 80
  let minTop = 80
  const existingNodeById = new Map(existingView.nodes.map((n) => [n.id, n]))

  for (const n of existingView.nodes) {
    if (!n.parentNodeId) {
      maxRight = Math.max(maxRight, n.x + n.width)
      minTop = Math.min(minTop, n.y)
    }
  }

  const newElements: AiStagedElementDto[] = []
  for (const el of draft.elements) {
    if (el.alreadyOnTargetView && el.existingViewNodeId) {
      const vn = existingNodeById.get(el.existingViewNodeId)
      if (vn) {
        nodesByRef.set(el.refId, {
          refId: el.refId,
          x: vn.x,
          y: vn.y,
          width: vn.width,
          height: vn.height,
          parentRefId: el.parentRefId ?? null,
        })
        continue
      }
    }
    newElements.push(el)
  }

  if (newElements.length > 0) {
    // Run ELK on only the newly added subgraph, then place it cleanly to the right of the existing diagram
    const subDraft: AiDiagramDraftResponse = {
      ...draft,
      mode: 'createView',
      elements: newElements,
      relationships: draft.relationships.filter(
        (r) =>
          newElements.some((e) => e.refId === r.sourceRefId) &&
          newElements.some((e) => e.refId === r.targetRefId),
      ),
    }

    const subLayout =
      draft.proposedViewType === 'BpmnProcess' || draft.proposedViewType === 'BpmnCollaboration'
        ? await computeBpmnSwimlaneLayout(subDraft)
        : draft.proposedViewType === 'UmlSequence'
          ? computeUmlSequenceLayout(subDraft)
          : await computeLayeredElkLayout(subDraft)

    let subMinX = Infinity
    let subMinY = Infinity
    for (const pos of subLayout.nodesByRef.values()) {
      if (!pos.parentRefId) {
        subMinX = Math.min(subMinX, pos.x)
        subMinY = Math.min(subMinY, pos.y)
      }
    }
    if (!Number.isFinite(subMinX)) subMinX = 0
    if (!Number.isFinite(subMinY)) subMinY = 0

    const shiftX = existingView.nodes.length > 0 ? maxRight + 100 - subMinX : 0
    const shiftY = existingView.nodes.length > 0 ? Math.max(60, minTop) - subMinY : 0

    for (const [refId, pos] of subLayout.nodesByRef.entries()) {
      nodesByRef.set(refId, {
        ...pos,
        x: pos.parentRefId ? pos.x : snap(pos.x + shiftX),
        y: pos.parentRefId ? pos.y : snap(pos.y + shiftY),
      })
    }
  }

  const absBounds = computeAbsoluteBounds(nodesByRef)
  for (const rel of draft.relationships) {
    const src = absBounds.get(rel.sourceRefId)
    const tgt = absBounds.get(rel.targetRefId)
    if (!src || !tgt) continue
    edgesByRef.set(rel.refId, pickBestHandles(src, tgt))
  }

  return { nodesByRef, edgesByRef }
}

function computeAbsoluteBounds(
  nodesByRef: Map<string, ComputedNodeLayout>,
): Map<string, { x: number; y: number; width: number; height: number }> {
  const result = new Map<string, { x: number; y: number; width: number; height: number }>()

  function resolve(refId: string, stack = new Set<string>()): { x: number; y: number; width: number; height: number } {
    const cached = result.get(refId)
    if (cached) return cached
    const n = nodesByRef.get(refId)
    if (!n || stack.has(refId)) return { x: 0, y: 0, width: 200, height: 80 }
    if (n.parentRefId && nodesByRef.has(n.parentRefId)) {
      stack.add(refId)
      const p = resolve(n.parentRefId, stack)
      const abs = { x: p.x + n.x, y: p.y + n.y, width: n.width, height: n.height }
      result.set(refId, abs)
      return abs
    }
    const abs = { x: n.x, y: n.y, width: n.width, height: n.height }
    result.set(refId, abs)
    return abs
  }

  for (const refId of nodesByRef.keys()) {
    resolve(refId)
  }

  return result
}

function pickBestHandles(
  src: { x: number; y: number; width: number; height: number },
  tgt: { x: number; y: number; width: number; height: number },
): ComputedEdgeHandles {
  const dx = tgt.x + tgt.width / 2 - (src.x + src.width / 2)
  const dy = tgt.y + tgt.height / 2 - (src.y + src.height / 2)

  if (Math.abs(dy) >= Math.abs(dx)) {
    return dy >= 0
      ? { refId: '', sourceHandle: 'bottom', targetHandle: 'top' }
      : { refId: '', sourceHandle: 'top', targetHandle: 'bottom' }
  }

  return dx >= 0
    ? { refId: '', sourceHandle: 'right', targetHandle: 'left' }
    : { refId: '', sourceHandle: 'left', targetHandle: 'right' }
}

// =============================================================================
// Step 2: Deterministic Geometry Solver for AI Semantic Grid Layout Plans
// =============================================================================

export interface GridSolverNodeInput {
  nodeId: string
  width: number
  height: number
  isBpmn?: boolean
}

export interface GridSolverEdgeInput {
  edgeId: string
  sourceNodeId: string
  targetNodeId: string
}

export interface SolvedGridLayout {
  nodes: Array<{ nodeId: string; x: number; y: number; width: number; height: number }>
  edges: Array<{ edgeId: string; sourceHandle: EdgeHandleId; targetHandle: EdgeHandleId }>
}

/**
 * Projects an AI-planned semantic (row, col, colSpan) grid onto guaranteed collision-free,
 * gallery-calibrated pixel coordinates (280px cards, 120-150px label corridors, centered spans).
 */
export function projectSemanticGridLayout(
  plan: AiLayoutPlanResponse,
  nodes: GridSolverNodeInput[],
  edges: GridSolverEdgeInput[],
  viewType: ViewType,
): SolvedGridLayout {
  const isUml = viewType.startsWith('Uml')
  const colGap = isUml ? 145 : 115
  const rowGap = isUml ? 115 : 100
  const marginX = 80
  const marginY = 70

  // `sizeByNode` is the layout footprint (inflated to gallery-sized cards so tracks get enough room);
  // `realSizeByNode` is what is actually rendered and is used to centre nodes in their cells, so
  // nodes of different sizes in one column/row share the same centre line (straight edges).
  const sizeByNode = new Map<string, { width: number; height: number }>()
  const realSizeByNode = new Map<string, { width: number; height: number }>()
  for (const n of nodes) {
    const minW = n.isBpmn ? n.width : Math.max(n.width, 280)
    const minH = n.isBpmn ? n.height : Math.max(n.height, 120)
    sizeByNode.set(n.nodeId, { width: snap(minW), height: snap(minH) })
    realSizeByNode.set(n.nodeId, {
      width: Number.isFinite(n.width) && n.width > 0 ? Math.round(n.width) : snap(minW),
      height: Number.isFinite(n.height) && n.height > 0 ? Math.round(n.height) : snap(minH),
    })
  }

  // Normalize placements & ensure every node is present without cell collisions
  const placementByNode = new Map<string, { row: number; col: number; colSpan: number }>()
  const occupied = new Set<string>()

  const sortedPlacements = [...plan.placements].sort((a, b) => a.row - b.row || a.col - b.col)
  for (const p of sortedPlacements) {
    if (!sizeByNode.has(p.nodeId) || placementByNode.has(p.nodeId)) continue
    let col = Math.max(0, Math.round(p.col))
    const row = Math.max(0, Math.round(p.row))
    const colSpan = Math.max(1, Math.min(8, Math.round(p.colSpan || 1)))
    while (occupied.has(`${row}:${col}`)) {
      col++
    }
    occupied.add(`${row}:${col}`)
    placementByNode.set(p.nodeId, { row, col, colSpan })
  }

  // Fallback for any node omitted by AI
  let maxRow = -1
  for (const p of placementByNode.values()) maxRow = Math.max(maxRow, p.row)
  let fallbackCol = 0
  for (const n of nodes) {
    if (!placementByNode.has(n.nodeId)) {
      placementByNode.set(n.nodeId, { row: maxRow + 1, col: fallbackCol++, colSpan: 1 })
    }
  }

  // Compact row indices to 0..R and determine max column index
  const uniqueRows = [...new Set([...placementByNode.values()].map((p) => p.row))].sort((a, b) => a - b)
  const rowRemap = new Map(uniqueRows.map((r, i) => [r, i]))
  let maxCol = 0
  for (const p of placementByNode.values()) {
    p.row = rowRemap.get(p.row) ?? 0
    maxCol = Math.max(maxCol, p.col + p.colSpan - 1)
  }

  // Compute column track widths (single-column nodes drive their column width)
  const colWidths = new Array<number>(maxCol + 1).fill(280)
  for (const [nodeId, p] of placementByNode.entries()) {
    const size = sizeByNode.get(nodeId)!
    if (p.colSpan === 1) {
      colWidths[p.col] = Math.max(colWidths[p.col], size.width)
    } else {
      const perCol = Math.ceil((size.width - (p.colSpan - 1) * colGap) / p.colSpan)
      for (let c = p.col; c < p.col + p.colSpan && c <= maxCol; c++) {
        colWidths[c] = Math.max(colWidths[c], perCol)
      }
    }
  }

  const colX = new Array<number>(maxCol + 1).fill(marginX)
  for (let c = 1; c <= maxCol; c++) {
    colX[c] = colX[c - 1] + colWidths[c - 1] + colGap
  }
  const totalGridWidth =
    maxCol >= 0 ? colX[maxCol] + colWidths[maxCol] - marginX : 280

  // Compute row heights
  const rowCount = uniqueRows.length
  const rowHeights = new Array<number>(rowCount).fill(120)
  for (const [nodeId, p] of placementByNode.entries()) {
    const size = sizeByNode.get(nodeId)!
    rowHeights[p.row] = Math.max(rowHeights[p.row], size.height)
  }

  const rowY = new Array<number>(rowCount).fill(marginY)
  for (let r = 1; r < rowCount; r++) {
    rowY[r] = rowY[r - 1] + rowHeights[r - 1] + rowGap
  }

  // Check if a row starts at col 0 and is strictly narrower than the grid (e.g. 1-2 centered Goals above 4 stages)
  const rowHorizontalShift = new Array<number>(rowCount).fill(0)
  for (let r = 0; r < rowCount; r++) {
    const rowItems = [...placementByNode.entries()].filter(([, p]) => p.row === r)
    if (rowItems.length === 0) continue
    const minC = Math.min(...rowItems.map(([, p]) => p.col))
    const maxC = Math.max(...rowItems.map(([, p]) => p.col + p.colSpan - 1))
    // If the AI placed a single centered header or 2-3 unaligned summary cards starting at col 0
    if (minC === 0 && maxC < maxCol && rowItems.length === 1 && rowItems[0][1].colSpan === 1) {
      const spanWidth = colX[maxC] + colWidths[maxC] - marginX
      rowHorizontalShift[r] = snap((totalGridWidth - spanWidth) / 2)
    }
  }

  // Final collision-free pixel positions
  const boundsByNode = new Map<string, { x: number; y: number; width: number; height: number }>()
  const solvedNodes: SolvedGridLayout['nodes'] = []

  for (const n of nodes) {
    const p = placementByNode.get(n.nodeId)!
    const size = realSizeByNode.get(n.nodeId)!
    const spanStart = colX[p.col]
    const spanEndCol = Math.min(maxCol, p.col + p.colSpan - 1)
    const spanWidth = colX[spanEndCol] + colWidths[spanEndCol] - spanStart
    const x = snap(spanStart + rowHorizontalShift[p.row] + (spanWidth - size.width) / 2)
    const y = snap(rowY[p.row] + (rowHeights[p.row] - size.height) / 2)

    boundsByNode.set(n.nodeId, { x, y, width: size.width, height: size.height })
    solvedNodes.push({
      nodeId: n.nodeId,
      x,
      y,
      width: n.width,
      height: n.height,
    })
  }

  // Compute crisp orthogonal handles (preferring AI hint when geometrically sensible)
  const aiHandleByEdge = new Map(plan.edgeHandles.map((eh) => [eh.edgeId, eh]))
  const solvedEdges: SolvedGridLayout['edges'] = []

  for (const edge of edges) {
    const src = boundsByNode.get(edge.sourceNodeId)
    const tgt = boundsByNode.get(edge.targetNodeId)
    if (!src || !tgt) continue

    const srcP = placementByNode.get(edge.sourceNodeId)
    const tgtP = placementByNode.get(edge.targetNodeId)
    const aiHint = aiHandleByEdge.get(edge.edgeId)

    let sourceHandle: EdgeHandleId
    let targetHandle: EdgeHandleId

    if (srcP && tgtP && srcP.row === tgtP.row) {
      // Same horizontal row: strictly right->left or left->right
      if (src.x <= tgt.x) {
        sourceHandle = 'right'
        targetHandle = 'left'
      } else {
        sourceHandle = 'left'
        targetHandle = 'right'
      }
    } else if (srcP && tgtP && srcP.row !== tgtP.row) {
      // Cross-row: strictly bottom->top (downward) or top->bottom (upward) unless AI chose valid opposite sides
      const goingDown = srcP.row < tgtP.row
      sourceHandle = goingDown ? 'bottom' : 'top'
      targetHandle = goingDown ? 'top' : 'bottom'

      if (aiHint?.sourceHandle && aiHint?.targetHandle) {
        const validAi =
          (goingDown && aiHint.sourceHandle !== 'top' && aiHint.targetHandle !== 'bottom') ||
          (!goingDown && aiHint.sourceHandle !== 'bottom' && aiHint.targetHandle !== 'top')
        if (validAi) {
          sourceHandle = aiHint.sourceHandle
          targetHandle = aiHint.targetHandle
        }
      }
    } else {
      const auto = pickBestHandles(src, tgt)
      sourceHandle = aiHint?.sourceHandle ?? auto.sourceHandle ?? 'right'
      targetHandle = aiHint?.targetHandle ?? auto.targetHandle ?? 'left'
    }

    solvedEdges.push({ edgeId: edge.edgeId, sourceHandle, targetHandle })
  }

  return { nodes: solvedNodes, edges: solvedEdges }
}

// =============================================================================
// Step 3: Deterministic Row-Alignment Layout (ported from relayout.py)
// =============================================================================

export interface RowAlignNodeInput {
  nodeId: string
  x: number
  y: number
  width: number
  height: number
}

export interface RowAlignOptions {
  colGap?: number
  rowGap?: number
  marginX?: number
  marginY?: number
  rowThreshold?: number
}

export interface SolvedRowAlignedLayout {
  rowCount: number
  nodes: Array<{ nodeId: string; x: number; y: number; width: number; height: number }>
  edges: Array<{ edgeId: string; sourceHandle: EdgeHandleId; targetHandle: EdgeHandleId }>
}

/**
 * Re-spaces existing diagram rows deterministically: groups nodes by Y proximity, sorts left-to-right,
 * normalizes horizontal/vertical gaps, centers narrower rows, and sets orthogonal edge handles by row/X.
 * Node centres are snapped to the 10px grid. Mirrored in the backend by `RowAlignedLayout.cs` (MCP tool
 * `align_view_rows`); keep both in sync.
 */
export function computeRowAlignedLayout(
  nodes: RowAlignNodeInput[],
  edges: GridSolverEdgeInput[],
  options?: RowAlignOptions,
): SolvedRowAlignedLayout {
  if (nodes.length === 0) {
    return { rowCount: 0, nodes: [], edges: [] }
  }

  const colGap = options?.colGap ?? 90
  const rowGap = options?.rowGap ?? 130
  const marginX = options?.marginX ?? 40
  const marginY = options?.marginY ?? 40
  const rowThreshold = options?.rowThreshold ?? 40

  const sizeOf = (n: RowAlignNodeInput): { w: number; h: number } => ({
    w: Number.isFinite(n.width) && n.width > 0 ? Math.round(n.width) : 220,
    h: Number.isFinite(n.height) && n.height > 0 ? Math.round(n.height) : 100,
  })

  const sorted = [...nodes].sort(
    (a, b) => a.y - b.y || a.x - b.x || a.nodeId.localeCompare(b.nodeId),
  )

  const rows: RowAlignNodeInput[][] = []
  for (const n of sorted) {
    const lastRow = rows[rows.length - 1]
    if (lastRow && Math.abs(lastRow[0].y - n.y) < rowThreshold) {
      lastRow.push(n)
    } else {
      rows.push([n])
    }
  }

  for (const row of rows) {
    row.sort((a, b) => a.x - b.x || a.nodeId.localeCompare(b.nodeId))
  }

  const rowWidths = rows.map(
    (row) =>
      row.reduce((sum, n) => sum + sizeOf(n).w, 0) + Math.max(0, row.length - 1) * colGap,
  )
  const rowHeights = rows.map((row) => Math.max(...row.map((n) => sizeOf(n).h)))
  const widestRowWidth = Math.max(...rowWidths)

  const posByNode = new Map<string, { x: number; y: number; row: number }>()
  const solvedNodes: SolvedRowAlignedLayout['nodes'] = []

  let cursorY = marginY
  rows.forEach((row, ri) => {
    const offX = (widestRowWidth - rowWidths[ri]) / 2
    let cursorX = marginX + offX
    // All nodes of a row share one centre line on the 10px grid (straight horizontal edges);
    // each node's centre x is snapped too, so nodes with 20px-step sizes keep their corners on the grid.
    const rowCenterY = snap(cursorY + rowHeights[ri] / 2)
    for (const n of row) {
      const { w, h } = sizeOf(n)
      const x = Math.round(snap(cursorX + w / 2) - w / 2)
      const y = Math.round(rowCenterY - h / 2)
      posByNode.set(n.nodeId, { x, y, row: ri })
      solvedNodes.push({ nodeId: n.nodeId, x, y, width: w, height: h })
      cursorX += w + colGap
    }
    cursorY += rowHeights[ri] + rowGap
  })

  const solvedEdges: SolvedRowAlignedLayout['edges'] = []
  for (const edge of edges) {
    if (edge.sourceNodeId === edge.targetNodeId) continue
    const src = posByNode.get(edge.sourceNodeId)
    const tgt = posByNode.get(edge.targetNodeId)
    if (!src || !tgt) continue

    let sourceHandle: EdgeHandleId
    let targetHandle: EdgeHandleId
    if (src.row === tgt.row) {
      if (src.x < tgt.x) {
        sourceHandle = 'right'
        targetHandle = 'left'
      } else {
        sourceHandle = 'left'
        targetHandle = 'right'
      }
    } else if (src.row > tgt.row) {
      sourceHandle = 'top'
      targetHandle = 'bottom'
    } else {
      sourceHandle = 'bottom'
      targetHandle = 'top'
    }

    solvedEdges.push({ edgeId: edge.edgeId, sourceHandle, targetHandle })
  }

  return { rowCount: rows.length, nodes: solvedNodes, edges: solvedEdges }
}
