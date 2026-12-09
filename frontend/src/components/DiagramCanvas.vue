<script setup lang="ts">
import { computed, nextTick, onBeforeUnmount, onMounted, provide, readonly, ref, watch } from 'vue'
import {
  VueFlow,
  useVueFlow,
  ConnectionMode,
  type Connection,
  type Edge,
  type Node,
  type NodeDragEvent,
  type NodeMouseEvent,
  type EdgeMouseEvent,
  type EdgeUpdateEvent,
} from '@vue-flow/core'
import EdgeAnchorNode from '@/components/canvas/EdgeAnchorNode.vue'
import { isArchiMateRelationship, relationshipEndpointTypes } from '@/utils/relationshipEndpoints'
import { Background } from '@vue-flow/background'
import CanvasControls from '@/components/canvas/CanvasControls.vue'
import { MiniMap } from '@vue-flow/minimap'
import {
  isDedicatedContainerElement,
  isExpandableContainerElement,
  isPotentialContainerElement,
} from '@/utils/diagramContainment'
import {
  PlusSquare,
  MapPin,
  Maximize,
  Minimize,
  Fullscreen,
  LayoutGrid,
  Plus,
  Share2,
  Image as ImageIcon,
  FileText,
  FileJson,
  FileCode2,
  ChevronDown,
  Sparkles,
  Link2,
  Check,
  Wand2,
  Loader2,
  Lock,
  Unlock,
  Building2,
  Activity,
  Undo2,
  Redo2,
  X,
} from 'lucide-vue-next'
import { useWorkspaceStore } from '@/stores/workspace'
import { useToastStore } from '@/stores/toast'
import EaElementNode from '@/components/EaElementNode.vue'
import EaEdge, { type EaEdgeData } from '@/components/EaEdge.vue'
import AiDraftBanner from '@/components/AiDraftBanner.vue'
import ShellMenu from '@/components/shell/ShellMenu.vue'
import NodeRadialMenu from '@/components/canvas/NodeRadialMenu.vue'
import { NODE_ACTION_MENU_KEY, type NodeMenuRequest } from '@/components/canvas/nodeActionMenu'
import type { RadialActionId } from '@/utils/radialMenu'
import { arrangeMenuEntries, insertMenuEntries, type MenuEntryId } from '@/utils/modelMenus'
import {
  ALL_VIEW_STATUSES,
  ELEMENT_TYPE_META,
  RELATIONSHIP_TYPE_META,
  VIEW_STATUS_LABELS,
  VIEW_TYPE_LABELS,
  canContainBpmnChild,
  formatUmlStereotype,
  getElementPalette,
  isArchiMateElement,
  isBpmnActivityType,
  isBpmnElement,
  isCrossNotationRelationship,
  isUmlElement,
  type EdgeHandleId,
  type ElementType,
  type ImpactAnalysisDirection,
  type ViewNodeDto,
  type ViewStatus,
} from '@/types/models'
import {
  computeViewEdgeLayout,
  isValidEdgeHandle,
  snapToGrid,
  type AutoActivationBar,
  type EdgeRoutingInput,
  type NodeBounds,
  type NodeRoutingInfo,
} from '@/utils/edgeRouting'
import { exportDiagramAsPdf, exportDiagramAsPng } from '@/utils/diagramExport'
import { exportViewAsArchiMate, formatArchiMateExportToast } from '@/utils/archimateExport'
import { exportViewAsJson } from '@/utils/projectJsonExport'
import { buildViewShareUrl, copyTextToClipboard } from '@/utils/viewShare'
import { useRegisterCommands } from '@/composables/useCommandRegistry'
import { APP_VERSION, APP_VERSION_TOOLTIP } from '@/utils/appVersion'
import { undoShortcutLabel } from '@/utils/undoHelpers'
import { isMacPlatform } from '@/utils/workspaceAreas'
import { canYieldToPaint, isHeavyView, waitForNextPaint } from '@/utils/viewLoading'
import { useCanvasEdgeRouting } from '@/composables/useCanvasEdgeRouting'
import { viewEdgeRoutingCache } from '@/utils/edgeRoutingCache'

const props = defineProps<{
  exportOnly?: boolean
  /** Focus mode / fullscreen of the diagram is active. */
  fullscreen?: boolean
}>()

const emit = defineEmits<{
  'open-catalog': []
  'create-element-in-view': []
  'place-existing-element': []
  'create-relationship': [
    payload?: {
      sourceRelationshipId?: string
      sourceEdgeId?: string
      targetRelationshipId?: string
      targetEdgeId?: string
      sourceElementId?: string
      targetElementId?: string
      viewId?: string
      sourceNodeId?: string
      targetNodeId?: string
      sourceHandle?: EdgeHandleId
      targetHandle?: EdgeHandleId
      lockEndpoints?: boolean
    },
  ]
  'create-view': []
  'open-ai-chat': [prefill?: string]
  'regenerate-ai': []
  'open-analysis': []
  'toggle-fullscreen': []
}>()

const workspace = useWorkspaceStore()
const toast = useToastStore()
const undoShortcut = computed(() => undoShortcutLabel('undo', isMacPlatform()))
const redoShortcut = computed(() => undoShortcutLabel('redo', isMacPlatform()))
const {
  id: vueFlowId,
  fitView,
  setCenter,
  dimensions,
  updateNode,
  getNodes,
  setEdges,
  getSelectedNodes,
  getSelectedEdges,
  screenToFlowCoordinate,
} = useVueFlow()

const flowNodes = ref<Node[]>([])
const edgeMidpoints = ref(new Map<string, { x: number; y: number }>())
const edgeAnchorId = (edgeId: string) => `edge-anchor:${edgeId}`

function isViewpointDeviation(elementId: string): boolean {
  const element = workspace.elementById.get(elementId)
  return !props.exportOnly && workspace.highlightViewpointDeviations && !!element && !workspace.allowsViewpointElement(element.elementType)
}

const dropTargetNodeId = ref<string | null>(null)
const isTreeDragOver = ref(false)
const flowContainerRef = ref<HTMLElement | null>(null)
const copiedShareLink = ref(false)
let copyResetTimer: ReturnType<typeof setTimeout> | null = null
const exportingFormat = ref<'png' | 'pdf' | 'json' | 'archimate' | null>(null)
const isInitialMountDeferred = ref(
  !props.exportOnly && canYieldToPaint() && isHeavyView(workspace.activeView),
)
const renderedView = computed(() => (isInitialMountDeferred.value ? null : workspace.activeView))
const showViewLoading = computed(
  () => !props.exportOnly && (isInitialMountDeferred.value || workspace.viewSwitchingToId !== null),
)
const loadingTargetView = computed(() => {
  const id =
    workspace.viewSwitchingToId ??
    (isInitialMountDeferred.value ? (workspace.activeView?.id ?? null) : null)
  return id ? (workspace.viewById.get(id) ?? workspace.activeView) : workspace.activeView
})

let isUnmounted = false
let settleSeq = 0
let settleTimer: ReturnType<typeof setTimeout> | null = null
let settleRaf: number | null = null

function clearSettleTimers() {
  if (settleTimer !== null) {
    clearTimeout(settleTimer)
    settleTimer = null
  }
  if (settleRaf !== null && typeof window !== 'undefined' && typeof window.cancelAnimationFrame === 'function') {
    window.cancelAnimationFrame(settleRaf)
    settleRaf = null
  }
}

function scheduleViewSettle(viewId: string, hasNodes: boolean) {
  const seq = ++settleSeq
  clearSettleTimers()
  nextTick(() => {
    if (isUnmounted || seq !== settleSeq) return
    settleTimer = setTimeout(() => {
      settleTimer = null
      if (isUnmounted || seq !== settleSeq || renderedView.value?.id !== viewId) return
      routingCtrl.commitViewSettle(viewId)
      if (hasNodes && workspace.elementFocus?.viewId !== viewId) {
        fitView({ padding: 0.2, duration: 240 })
      }
      if (typeof window !== 'undefined' && typeof window.requestAnimationFrame === 'function') {
        settleRaf = window.requestAnimationFrame(() => {
          settleRaf = null
          if (!isUnmounted && seq === settleSeq) {
            workspace.finishViewSwitch(viewId)
          }
        })
      } else {
        workspace.finishViewSwitch(viewId)
      }
    }, 60)
  })
}

function isAlwaysContainerElement(elementType: ElementType, bpmnIsExpanded?: boolean | null): boolean {
  if (
    elementType === 'BPMN_Pool' ||
    elementType === 'BPMN_Lane' ||
    elementType === 'BPMN_Group'
  ) {
    return true
  }
  if (
    (elementType === 'BPMN_SubProcess' ||
      elementType === 'BPMN_EventSubProcess' ||
      elementType === 'BPMN_Transaction') &&
    bpmnIsExpanded !== false
  ) {
    return true
  }
  return false
}

function isCompactRoutingShape(elementType: ElementType): boolean {
  const meta = ELEMENT_TYPE_META[elementType]
  if (!meta) return false
  if (
    meta.umlShape &&
    ['initial', 'final', 'flow-final', 'diamond', 'fork-join', 'history', 'actor', 'execution', 'port'].includes(
      meta.umlShape,
    )
  ) {
    return true
  }
  if (
    meta.bpmnShape &&
    ['event', 'gateway', 'data-object', 'data-store'].includes(meta.bpmnShape)
  ) {
    return true
  }
  return false
}

function getNodeZIndex(elementId: string, width?: number, height?: number): number {
  const el = workspace.elementById.get(elementId)
  if (!el) return 1
  if (el.elementType === 'BPMN_Pool') return -20
  if (el.elementType === 'BPMN_Lane') return -15
  if (
    (el.elementType === 'BPMN_SubProcess' ||
      el.elementType === 'BPMN_EventSubProcess' ||
      el.elementType === 'BPMN_Transaction') &&
    el.bpmnIsExpanded !== false
  ) {
    return -10
  }
  if (el.elementType === 'BPMN_Group') return -10
  if (isDedicatedContainerElement(el.elementType)) {
    // Larger containers sit slightly deeper so nested groupings/packages remain clickable on top
    const area = (width ?? 220) * (height ?? 100)
    if (area > 120_000) return -12
    if (area > 45_000) return -10
    return -8
  }
  if (isExpandableContainerElement(el.elementType)) {
    if ((width ?? 0) > 290 || (height ?? 0) > 140) return -8
  }
  if (el.elementType === 'UML_ExecutionSpecification') return 3
  if (el.elementType === 'BPMN_BoundaryEvent') return 15
  return 1
}

function orderNodesTopologically<T extends { id: string; parentNodeId?: string | null }>(
  nodes: T[],
): T[] {
  const byId = new Map(nodes.map((n) => [n.id, n]))
  const depthMemo = new Map<string, number>()

  function getDepth(id: string, stack = new Set<string>()): number {
    const cached = depthMemo.get(id)
    if (cached !== undefined) return cached
    if (stack.has(id)) return 0
    const n = byId.get(id)
    if (!n?.parentNodeId || !byId.has(n.parentNodeId)) {
      depthMemo.set(id, 0)
      return 0
    }
    stack.add(id)
    const d = 1 + getDepth(n.parentNodeId, stack)
    depthMemo.set(id, d)
    return d
  }

  return [...nodes].sort((a, b) => getDepth(a.id) - getDepth(b.id))
}

function getAbsoluteNodeBoundsMap(): Map<string, NodeBounds> {
  const map = new Map<string, NodeBounds>()
  const view = renderedView.value
  if (!view) return map

  const vnById = new Map(view.nodes.map((n) => [n.id, n]))
  const liveById = new Map(getNodes.value.map((n) => [n.id, n]))
  const absMemo = new Map<string, { x: number; y: number }>()

  function resolveAbsPos(id: string, stack = new Set<string>()): { x: number; y: number } {
    const cached = absMemo.get(id)
    if (cached) return cached
    const vn = vnById.get(id)
    if (!vn || stack.has(id)) return { x: 0, y: 0 }
    const live = liveById.get(id)
    const relX = live?.position ? live.position.x : vn.x
    const relY = live?.position ? live.position.y : vn.y
    if (vn.parentNodeId && vnById.has(vn.parentNodeId)) {
      stack.add(id)
      const parentAbs = resolveAbsPos(vn.parentNodeId, stack)
      const abs = { x: parentAbs.x + relX, y: parentAbs.y + relY }
      absMemo.set(id, abs)
      return abs
    }
    const abs = { x: relX, y: relY }
    absMemo.set(id, abs)
    return abs
  }

  for (const vn of view.nodes) {
    const live = liveById.get(vn.id)
    const el = workspace.elementById.get(vn.elementId)
    const meta = el ? ELEMENT_TYPE_META[el.elementType] : undefined
    const isBpmn = Boolean(el && isBpmnElement(el.elementType))
    const isExec = el?.elementType === 'UML_ExecutionSpecification'
    const width = isExec
      ? 22
      : isBpmn
        ? vn.width || meta?.defaultWidth || 160
        : live?.dimensions?.width && live.dimensions.width > 0
          ? live.dimensions.width
          : vn.width || 230
    const height = isExec
      ? live?.dimensions?.height && live.dimensions.height > 0
        ? live.dimensions.height
        : Math.max(40, vn.height || 100)
      : isBpmn
        ? vn.height || meta?.defaultHeight || 80
        : live?.dimensions?.height && live.dimensions.height > 0
          ? live.dimensions.height
          : vn.height || 108
    const abs = resolveAbsPos(vn.id)
    map.set(vn.id, { id: vn.id, x: abs.x, y: abs.y, width, height })
  }

  return map
}

const sequenceRequiredBottomY = computed<number | null>(() => {
  const view = renderedView.value
  if (!view || view.viewType !== 'UmlSequence') return null

  const vnById = new Map(view.nodes.map((n) => [n.id, n]))
  const participantIds = new Set<string>()
  let maxHeadBottom = 0
  let maxExecBottom = 0

  for (const vn of view.nodes) {
    const el = workspace.elementById.get(vn.elementId)
    if (el?.elementType === 'UML_Lifeline') {
      participantIds.add(vn.id)
      maxHeadBottom = Math.max(maxHeadBottom, vn.y + 50)
    } else if (el?.elementType === 'UML_ExecutionSpecification') {
      participantIds.add(vn.id)
      const parent = vn.parentNodeId ? vnById.get(vn.parentNodeId) : undefined
      const absY = parent ? parent.y + vn.y : vn.y
      const barH = Math.max(40, vn.height || 100)
      maxExecBottom = Math.max(maxExecBottom, absY + barH)
    }
  }
  if (participantIds.size === 0) return null

  let autoCursor = maxHeadBottom + 26
  let hasContent = maxExecBottom > 0
  let maxUsedY = maxExecBottom

  for (const ve of view.edges) {
    if (!ve.sourceNodeId || !ve.targetNodeId || !participantIds.has(ve.sourceNodeId) || !participantIds.has(ve.targetNodeId)) continue
    const wps = ve.waypoints ?? []
    const isSelf = ve.sourceNodeId === ve.targetNodeId
    hasContent = true
    if (wps.length === 1 && Number.isFinite(wps[0].y)) {
      maxUsedY = Math.max(maxUsedY, isSelf ? wps[0].y + 24 : wps[0].y)
    } else {
      maxUsedY = Math.max(maxUsedY, isSelf ? autoCursor + 24 : autoCursor)
      autoCursor += isSelf ? 62 : 40
    }
  }
  if (!hasContent && maxUsedY === 0) return null

  return Math.round(maxUsedY + 24)
})

const nodeBoundsById = computed(() => getAbsoluteNodeBoundsMap())

const routingCtrl = useCanvasEdgeRouting({
  renderedView,
  liveBoundsById: nodeBoundsById,
  draggingNodeIds: computed(() => workspace.draggingNodeIds),
  exportOnly: Boolean(props.exportOnly),
})

const connectableEdgeId = computed(() => {
  if (props.exportOnly || !workspace.canEditActiveViewContent) return null
  const edge = renderedView.value?.edges.find((candidate) => candidate.id === workspace.selectedEdgeId)
  return edge && isArchiMateRelationship(edge.relationshipId, workspace.relationshipById, workspace.elementById)
    ? edge.id : null
})

const requiredEdgeAnchors = computed(() => {
  const required = new Set<string>()
  if (connectableEdgeId.value) required.add(connectableEdgeId.value)
  for (const edge of renderedView.value?.edges ?? []) {
    if (edge.sourceEdgeId) required.add(edge.sourceEdgeId)
    if (edge.targetEdgeId) required.add(edge.targetEdgeId)
  }
  return required
})

const anchorNodes = computed<Node[]>(() => {
  const nodes: Node[] = []
  for (const edgeId of requiredEdgeAnchors.value) {
    const midpoint = edgeMidpoints.value.get(edgeId)
    if (!midpoint) continue
    nodes.push({
      id: edgeAnchorId(edgeId),
      type: 'edgeAnchor',
      position: midpoint,
      data: { active: connectableEdgeId.value === edgeId },
      zIndex: 26,
      draggable: false,
      selectable: false,
      focusable: false,
      connectable: connectableEdgeId.value === edgeId,
      style: { pointerEvents: 'none' },
    })
  }
  return nodes
})

function updateEdgeMidpoint(edgeId: string, point: { x: number; y: number }) {
  const previous = edgeMidpoints.value.get(edgeId)
  if (previous?.x === point.x && previous.y === point.y) return
  edgeMidpoints.value.set(edgeId, point)
}

watch(anchorNodes, (anchors) => {
  flowNodes.value = [...flowNodes.value.filter((node) => node.type !== 'edgeAnchor'), ...anchors]
})

watch(() => renderedView.value?.id, () => edgeMidpoints.value.clear())

const flowNodesSyncKey = computed(() => {
  const view = renderedView.value
  const dropTargetId = dropTargetNodeId.value ?? ''
  const seqBottomY = sequenceRequiredBottomY.value ?? ''
  if (!view) return `none|${dropTargetId}|${seqBottomY}`
  const parts = new Array<string>(view.nodes.length + 1)
  parts[0] = `${view.id}|${dropTargetId}|${seqBottomY}`
  for (let i = 0; i < view.nodes.length; i++) {
    const n = view.nodes[i]
    parts[i + 1] = `${n.id}:${n.elementId}:${n.parentNodeId ?? ''}:${n.x},${n.y},${n.width},${n.height}`
  }
  return parts.join(';')
})

let lastSyncedViewId: string | null | undefined = undefined

// Reconcile store ViewNodes -> Vue Flow nodes cleanly without disturbing active local drag
watch(
  flowNodesSyncKey,
  () => {
    const view = renderedView.value
    const dropTargetId = dropTargetNodeId.value
    const seqBottomY = sequenceRequiredBottomY.value
    const incoming = orderNodesTopologically(view?.nodes ?? [])
    const existingById = new Map(flowNodes.value.map((n) => [n.id, n]))
    const validIds = new Set(incoming.map((n) => n.id))

    const nextNodes: Node[] = incoming.map((vn) => {
      const existing = existingById.get(vn.id)
      const parentNode = vn.parentNodeId && validIds.has(vn.parentNodeId) ? vn.parentNodeId : undefined
      const zIndex = getNodeZIndex(vn.elementId, vn.width, vn.height)
      const el = workspace.elementById.get(vn.elementId)
      const isBoundary = el?.elementType === 'BPMN_BoundaryEvent'
      const isExecution = el?.elementType === 'UML_ExecutionSpecification'
      const expandParent = Boolean(parentNode && !isBoundary && !isExecution)
      const sequenceMinHeight =
        el?.elementType === 'UML_Lifeline' && seqBottomY !== null
          ? Math.max(170, Math.round(seqBottomY - vn.y))
          : undefined
      const nextData = {
        elementId: vn.elementId,
        nodeId: vn.id,
        isDropTarget: dropTargetId === vn.id,
        sequenceMinHeight,
      }

      if (existing) {
        // Never fight an active local drag on this node
        if (!workspace.isDraggingNode(vn.id)) {
          const parentChanged = (existing.parentNode ?? undefined) !== parentNode
          if (
            parentChanged ||
            Math.round(existing.position.x) !== Math.round(vn.x) ||
            Math.round(existing.position.y) !== Math.round(vn.y)
          ) {
            existing.position = { x: vn.x, y: vn.y }
            existing.parentNode = parentNode
            existing.expandParent = expandParent
            updateNode(vn.id, {
              position: { x: vn.x, y: vn.y },
              parentNode,
              expandParent,
            })
          }
        }
        if (existing.zIndex !== zIndex) {
          existing.zIndex = zIndex
          updateNode(vn.id, { zIndex })
        }
        existing.data = nextData
        return existing
      }

      return {
        id: vn.id,
        type: 'eaElement',
        position: { x: vn.x, y: vn.y },
        parentNode,
        expandParent,
        zIndex,
        data: nextData,
      }
    })

    flowNodes.value = [...nextNodes, ...anchorNodes.value]

    // Fit view cleanly when switching to another view or staging a new AI draft, then end loading state
    const currentViewId = view?.id ?? null
    if (currentViewId !== lastSyncedViewId) {
      lastSyncedViewId = currentViewId
      routingCtrl.beginViewSwitch(currentViewId)
      if (currentViewId) {
        scheduleViewSettle(currentViewId, nextNodes.length > 0)
      } else if (!isInitialMountDeferred.value) {
        clearSettleTimers()
        workspace.finishViewSwitch(null)
      }
    }
  },
  { immediate: true },
)

watch(
  () => workspace.stagedAiDraft,
  (draft) => {
    if (draft) {
      nextTick(() => {
        setTimeout(() => {
          fitView({ padding: 0.18, duration: 260 })
        }, 60)
      })
    }
  },
)

watch(
  () => workspace.aiLayoutVersion,
  () => {
    nextTick(() => {
      setTimeout(() => {
        fitView({ padding: 0.18, duration: 280 })
      }, 60)
    })
  },
)

watch(
  [
    () => workspace.elementFocus,
    () => renderedView.value?.id,
    () => dimensions.value.width > 0 && dimensions.value.height > 0,
  ],
  ([focus, viewId, hasViewport]) => {
    if (!hasViewport || !focus || focus.viewId !== viewId) return
    const bounds = nodeBoundsById.value.get(focus.nodeId)
    if (!bounds) return

    // Leave room around the element and avoid magnifying small nodes.
    const margin = 160
    const zoom = Math.max(0.25, Math.min(
      1,
      dimensions.value.width / (bounds.width + 2 * margin),
      dimensions.value.height / (bounds.height + 2 * margin),
    ))
    void setCenter(bounds.x + bounds.width / 2, bounds.y + bounds.height / 2, {
      zoom,
      duration: 250,
    })
  },
  { flush: 'post' },
)

const viewEdgeRoutingBundle = computed(() => {
  const view = renderedView.value
  if (!view || !routingCtrl.isSettledForActiveView.value) {
    return {
      viewLayout: {
        edges: new Map(),
        sequenceBottomY: null as number | null,
        autoActivationsByLifeline: new Map<string, AutoActivationBar[]>(),
      },
      routingNodesById: new Map<string, NodeRoutingInfo>(),
      edgeMetaById: new Map<
        string,
        {
          rel: ReturnType<typeof workspace.relationshipById.get>
          relType: keyof typeof RELATIONSHIP_TYPE_META
          meta: (typeof RELATIONSHIP_TYPE_META)[keyof typeof RELATIONSHIP_TYPE_META]
          isUmlPair: boolean
          isBpmnPair: boolean
          sourceIsBpmnActivity: boolean
          strokeColor: string
          effectiveLineStyle: string
          strokeDasharray: string | undefined
          labelText: string
          tooltip: string
        }
      >(),
      boundsById: new Map<string, NodeBounds>(),
    }
  }

  const boundsById = routingCtrl.effectiveRoutingBoundsById.value
  const sortedCenters = Array.from(boundsById.values(), (n) => ({
    id: n.id,
    cx: n.x + n.width / 2,
    cy: n.y + n.height / 2,
  })).sort((a, b) => a.cx - b.cx)

  function enclosesAnotherNode(b: NodeBounds): boolean {
    const minX = b.x
    const maxX = b.x + b.width
    const minY = b.y
    const maxY = b.y + b.height
    let lo = 0
    let hi = sortedCenters.length
    while (lo < hi) {
      const mid = (lo + hi) >> 1
      if (sortedCenters[mid].cx <= minX) lo = mid + 1
      else hi = mid
    }
    for (let i = lo; i < sortedCenters.length; i++) {
      const c = sortedCenters[i]
      if (c.cx >= maxX) break
      if (c.id !== b.id && c.cy > minY && c.cy < maxY) {
        return true
      }
    }
    return false
  }

  const isSequenceView = view.viewType === 'UmlSequence'

  // Enrich bounds with container, compact-shape and sequence-lifeline metadata for view-wide routing
  const routingNodesById = new Map<string, NodeRoutingInfo>()
  for (const vn of view.nodes) {
    const b = boundsById.get(vn.id)
    if (!b) continue
    const el = workspace.elementById.get(vn.elementId)
    let isContainer = false
    let isCompact = false
    let isSequenceLifeline = false
    let isSequenceExecution = false
    if (el) {
      if (isAlwaysContainerElement(el.elementType, el.bpmnIsExpanded)) {
        isContainer = true
      } else if (isPotentialContainerElement(el.elementType)) {
        const hasOversizedFrame = b.width > 290 || b.height > 140
        isContainer = hasOversizedFrame || enclosesAnotherNode(b)
      }
      isCompact = isCompactRoutingShape(el.elementType)
      isSequenceLifeline = isSequenceView && el.elementType === 'UML_Lifeline'
      isSequenceExecution = isSequenceView && el.elementType === 'UML_ExecutionSpecification'
    }
    routingNodesById.set(vn.id, {
      ...b,
      isContainer,
      isCompact,
      isSequenceLifeline,
      isSequenceExecution,
      lifelineHeadHeight: isSequenceLifeline ? 50 : undefined,
    })
  }

  // Precompute labels so the global label collision pass knows exact text lengths
  const edgeMetaById = new Map<
    string,
    {
      rel: ReturnType<typeof workspace.relationshipById.get>
      relType: keyof typeof RELATIONSHIP_TYPE_META
      meta: (typeof RELATIONSHIP_TYPE_META)[keyof typeof RELATIONSHIP_TYPE_META]
      isUmlPair: boolean
      isBpmnPair: boolean
      sourceIsBpmnActivity: boolean
      strokeColor: string
      effectiveLineStyle: string
      strokeDasharray: string | undefined
      labelText: string
      tooltip: string
    }
  >()

  const routingInputs: EdgeRoutingInput[] = view.edges.flatMap((ve, orderIndex) => {
    const rel = workspace.relationshipById.get(ve.relationshipId)
    const relType = rel?.relationshipType ?? 'Association'
    const meta = RELATIONSHIP_TYPE_META[relType]
    const srcEl = rel?.sourceElementId ? workspace.elementById.get(rel.sourceElementId) : undefined
    const tgtEl = rel?.targetElementId ? workspace.elementById.get(rel.targetElementId) : undefined
    const cross = isCrossNotationRelationship(srcEl?.elementType, tgtEl?.elementType)
    const isUmlPair = Boolean(
      srcEl && tgtEl && isUmlElement(srcEl.elementType) && isUmlElement(tgtEl.elementType),
    )
    const isBpmnPair = Boolean(
      srcEl && tgtEl && isBpmnElement(srcEl.elementType) && isBpmnElement(tgtEl.elementType),
    )
    const sourceIsBpmnActivity = Boolean(srcEl && isBpmnActivityType(srcEl.elementType))

    const strokeColor = cross ? '#7c3aed' : meta.color
    const effectiveLineStyle =
      isBpmnPair && relType === 'Association' ? 'dotted' : meta.lineStyle
    const strokeDasharray =
      effectiveLineStyle === 'dotted'
        ? '2.5 3.5'
        : effectiveLineStyle === 'dashed'
          ? '6 4'
          : undefined

    // Authentic ArchiMate 3.2, UML 2.5.1 & BPMN 2.0.2 edge labels
    const labelParts: string[] = []
    const stereoLabel = rel?.stereotype
      ? formatUmlStereotype(rel.stereotype)
      : meta.defaultStereotype || ''
    if (stereoLabel) {
      labelParts.push(stereoLabel)
    }
    if (rel?.name) {
      labelParts.push(rel.name)
    }
    if (relType === 'Influence' && rel?.influenceModifier) {
      labelParts.push(rel.influenceModifier)
    }
    if (relType === 'SequenceFlow' && rel?.conditionExpression && !rel?.name) {
      labelParts.push(`[${rel.conditionExpression}]`)
    }
    // CRUD semantics of an access to a business/data object ("*" = system of record)
    if (relType === 'Access' && rel?.crudFlags) {
      labelParts.push(`${rel.crudFlags}${rel.isSystemOfRecord ? '*' : ''}`)
    }
    const labelText = labelParts.join(' ')
    const tooltip = rel?.name
      ? `${rel.name} (${meta.label})`
      : rel?.conditionExpression
        ? `[${rel.conditionExpression}] (${meta.label})`
        : meta.label

    edgeMetaById.set(ve.id, {
      rel,
      relType,
      meta,
      isUmlPair,
      isBpmnPair,
      sourceIsBpmnActivity,
      strokeColor,
      effectiveLineStyle,
      strokeDasharray,
      labelText,
      tooltip,
    })

    if (!ve.sourceNodeId || !ve.targetNodeId) return []
    return [{
      id: ve.id,
      sourceNodeId: ve.sourceNodeId,
      targetNodeId: ve.targetNodeId,
      sourceHandle: ve.sourceHandle,
      targetHandle: ve.targetHandle,
      waypoints: ve.waypoints,
      label: labelText,
      relationshipType: relType,
      orderIndex,
    }]
  })

  const viewLayout = props.exportOnly
    ? computeViewEdgeLayout(routingInputs, routingNodesById, view.viewType)
    : viewEdgeRoutingCache.getOrCompute(view.id, routingInputs, routingNodesById, view.viewType)
  return { viewLayout, routingNodesById, edgeMetaById, boundsById }
})

const autoActivationBarsByNode = computed(() => {
  const result = new Map<string, Array<{ topOffset: number; height: number }>>()
  const { viewLayout, boundsById } = viewEdgeRoutingBundle.value
  for (const [nodeId, bars] of viewLayout.autoActivationsByLifeline.entries()) {
    const b = boundsById.get(nodeId)
    if (!b) continue
    result.set(
      nodeId,
      bars.map((bar) => ({
        topOffset: Math.max(46, Math.round(bar.topY - b.y)),
        height: Math.max(22, Math.round(bar.bottomY - bar.topY)),
      })),
    )
  }
  return result
})

// Vue Flow drops edges whose endpoints are not in its node store yet.
const mountedEdgeAnchors = computed(() => new Set(
  getNodes.value.filter((node) => node.type === 'edgeAnchor').map((node) => node.id),
))

const flowEdges = computed<Edge<EaEdgeData>[]>(() => {
  const view = renderedView.value
  if (!view || !routingCtrl.isSettledForActiveView.value) return []

  const { viewLayout, routingNodesById, edgeMetaById, boundsById } = viewEdgeRoutingBundle.value
  const draggingIds = workspace.draggingNodeIds
  const hasActiveDrag = !props.exportOnly && draggingIds.size > 0

  return view.edges.flatMap((ve) => {
    const sourceId = ve.sourceNodeId ?? (ve.sourceEdgeId ? edgeAnchorId(ve.sourceEdgeId) : null)
    const targetId = ve.targetNodeId ?? (ve.targetEdgeId ? edgeAnchorId(ve.targetEdgeId) : null)
    if (!sourceId || !targetId ||
        (ve.sourceEdgeId && !mountedEdgeAnchors.value.has(sourceId)) ||
        (ve.targetEdgeId && !mountedEdgeAnchors.value.has(targetId))) return []
    const em = edgeMetaById.get(ve.id)!
    const {
      rel,
      relType,
      meta,
      isUmlPair,
      isBpmnPair,
      sourceIsBpmnActivity,
      strokeColor,
      effectiveLineStyle,
      strokeDasharray,
      labelText,
      tooltip,
    } = em

    const slot = viewLayout.edges.get(ve.id)
    const srcBounds = boundsById.get(sourceId)
    const tgtBounds = boundsById.get(targetId)
    const isSelected = workspace.selectedEdgeId === ve.id
    const isIncidentToDragged =
      hasActiveDrag && (draggingIds.has(sourceId) || draggingIds.has(targetId))

    return [{
      id: ve.id,
      source: sourceId,
      target: targetId,
      sourceHandle: ve.sourceEdgeId ? 'source' : slot?.effectiveSourceHandle ?? ve.sourceHandle ?? 'right',
      targetHandle: ve.targetEdgeId ? 'target' : slot?.effectiveTargetHandle ?? ve.targetHandle ?? 'left',
      type: 'eaEdge',
      label: labelText || undefined,
      animated: false,
      updatable: isSelected && !ve.sourceEdgeId && !ve.targetEdgeId && !slot?.isSequenceMessage,
      zIndex: isSelected ? 25 : 5,
      style: {
        stroke: strokeColor,
        strokeWidth: isSelected ? 2.6 : 1.75,
        strokeDasharray,
      },
      data: {
        viewId: view.id,
        relationshipId: ve.relationshipId,
        relationshipType: relType,
        isViewpointDeviation: !props.exportOnly && workspace.highlightViewpointDeviations &&
          workspace.activeViewpoint?.relationshipTypes.includes(relType) === false,
        isUmlPair,
        isBpmnPair,
        sourceIsBpmnActivity,
        accessType: rel?.accessType ?? null,
        influenceModifier: rel?.influenceModifier ?? null,
        isDirected: rel?.isDirected ?? null,
        sourceMultiplicity: rel?.sourceMultiplicity ?? null,
        targetMultiplicity: rel?.targetMultiplicity ?? null,
        sourceRole: rel?.sourceRole ?? null,
        targetRole: rel?.targetRole ?? null,
        stereotype: rel?.stereotype ?? null,
        isDefaultFlow: rel?.isDefaultFlow ?? null,
        conditionExpression: rel?.conditionExpression ?? null,
        tooltip,
        strokeColor,
        dashed: meta.dashed || effectiveLineStyle !== 'solid',
        parallelIndex: slot?.parallelIndex ?? 0,
        parallelCount: slot?.parallelCount ?? 1,
        centeredIndex: slot?.centeredIndex ?? 0,
        isSelfLoop: slot?.isSelfLoop ?? false,
        sourceWidth: srcBounds?.width ?? 230,
        sourceHeight: srcBounds?.height ?? 108,
        targetWidth: tgtBounds?.width ?? 230,
        targetHeight: tgtBounds?.height ?? 108,
        waypoints: ve.waypoints ?? [],
        sourceEdgeAnchor: ve.sourceEdgeId ? edgeMidpoints.value.get(ve.sourceEdgeId) : undefined,
        targetEdgeAnchor: ve.targetEdgeId ? edgeMidpoints.value.get(ve.targetEdgeId) : undefined,
        sourceAnchorOffset: slot?.sourceAnchorOffset ?? null,
        targetAnchorOffset: slot?.targetAnchorOffset ?? null,
        routedInteriorPoints: isIncidentToDragged ? null : (slot?.routedInteriorPoints ?? null),
        isSequenceMessage: slot?.isSequenceMessage ?? false,
        sourceIsExecution: Boolean(routingNodesById.get(sourceId)?.isSequenceExecution),
        targetIsExecution: Boolean(routingNodesById.get(targetId)?.isSequenceExecution),
        sourceBarHalfWidth: slot?.sourceBarHalfWidth ?? 0,
        targetBarHalfWidth: slot?.targetBarHalfWidth ?? 0,
        sequenceY: slot?.sequenceY ?? null,
        labelPosition: isIncidentToDragged ? null : (slot?.labelPosition ?? null),
      },
    }]
  })
})

// Install edges after Vue Flow has reconciled the nodes for this render.
watch(flowEdges, (edges) => setEdges(edges), { flush: 'post' })

function onNodeClick(event: NodeMouseEvent) {
  const nodeData = event.node.data as { elementId: string; nodeId: string }
  workspace.selectElement(nodeData.elementId, nodeData.nodeId)
}

function onEdgeClick(event: EdgeMouseEvent) {
  workspace.selectEdge(event.edge.id)
}

function onPaneClick() {
  closeRadialMenu()
  workspace.clearSelection()
}

// ---------------------------------------------------------------------------
// Radial node action menu (gear on hover / right-click)
// ---------------------------------------------------------------------------
const radialMenu = ref<NodeMenuRequest | null>(null)
const radialMenuNodeId = computed(() => radialMenu.value?.nodeId ?? null)

function openRadialMenu(request: NodeMenuRequest) {
  if (props.exportOnly) return
  if (!workspace.activeView?.nodes.some((n) => n.id === request.nodeId)) return
  workspace.selectElement(request.elementId, request.nodeId)
  radialMenu.value = request
}

function closeRadialMenu() {
  radialMenu.value = null
}

if (!props.exportOnly) {
  provide(NODE_ACTION_MENU_KEY, { openNodeId: readonly(radialMenuNodeId), open: openRadialMenu })
}

function onNodeContextMenu(event: NodeMouseEvent) {
  if (props.exportOnly) return
  const nodeData = event.node.data as { elementId?: string; nodeId?: string } | undefined
  if (!nodeData?.elementId || !nodeData.nodeId) return
  if (workspace.getAiDraftNodeStatus(nodeData.nodeId) === 'new') return
  const mouse = event.event as MouseEvent
  mouse.preventDefault()
  openRadialMenu({
    elementId: nodeData.elementId,
    nodeId: nodeData.nodeId,
    anchor: { x: mouse.clientX, y: mouse.clientY },
    source: 'contextmenu',
    returnFocus: document.activeElement instanceof HTMLElement ? document.activeElement : null,
  })
}

/** Opens the menu for the selected node via the ContextMenu key or Shift+F10. */
function onCanvasMenuKey(event: KeyboardEvent) {
  const isMenuKey = event.key === 'ContextMenu' || (event.key === 'F10' && event.shiftKey)
  if (!isMenuKey || props.exportOnly || radialMenu.value) return
  if (isEditableTarget(event.target)) return
  const nodeId = workspace.selectedNodeId
  const node = nodeId ? workspace.activeView?.nodes.find((n) => n.id === nodeId) : null
  if (!node) return
  const el = flowContainerRef.value?.querySelector<HTMLElement>(`.vue-flow__node[data-id="${CSS.escape(node.id)}"]`)
  if (!el) return
  event.preventDefault()
  const rect = el.getBoundingClientRect()
  openRadialMenu({
    elementId: node.elementId,
    nodeId: node.id,
    anchor: { x: rect.left + rect.width / 2, y: rect.top + rect.height / 2 },
    source: 'keyboard',
    returnFocus: document.activeElement instanceof HTMLElement ? document.activeElement : null,
  })
}

watch(
  () => workspace.activeViewId,
  () => closeRadialMenu(),
)
watch(
  () => workspace.hasStagedAiDraft,
  (staged) => {
    if (staged) closeRadialMenu()
  },
)
watch(
  () => {
    const req = radialMenu.value
    if (!req) return true
    return Boolean(workspace.activeView?.nodes.some((n) => n.id === req.nodeId))
  },
  (stillThere) => {
    if (!stillThere) closeRadialMenu()
  },
)

async function handleRadialAction(
  action: RadialActionId,
  payload?: { viewId?: string; direction?: ImpactAnalysisDirection },
) {
  const req = radialMenu.value
  if (!req) return
  const { elementId, nodeId } = req
  closeRadialMenu()

  switch (action) {
    case 'edit':
      workspace.selectElement(elementId, nodeId)
      workspace.openElementEditor(elementId)
      break
    case 'comments':
      await workspace.openCommentsForTarget('Element', elementId)
      break
    case 'views':
      if (payload?.viewId) {
        await workspace.jumpToElementInView(payload.viewId, elementId)
      } else {
        workspace.selectElement(elementId, nodeId)
        workspace.requestInspectorSection('usage')
      }
      break
    case 'impact':
      if (workspace.impactAnalysis?.rootElement.elementId === elementId) {
        workspace.clearImpactAnalysis()
        break
      }
      workspace.selectElement(elementId, nodeId)
      try {
        await workspace.runImpactAnalysis({ elementId, direction: payload?.direction ?? 'downstream' })
      } catch (err) {
        toast.error(err instanceof Error ? err.message : 'Auswirkung konnte nicht berechnet werden.')
      }
      break
    case 'ai':
      workspace.selectElement(elementId, nodeId)
      emit('open-ai-chat')
      break
    case 'remove': {
      const viewId = workspace.activeViewId
      if (!viewId || !workspace.canEditActiveViewContent || workspace.hasStagedAiDraft || deletingSelection.value) break
      deletingSelection.value = true
      try {
        await workspace.removeNodeFromView(viewId, nodeId)
        toast.info('Darstellung aus der View entfernt (Element bleibt im Modell erhalten).')
      } catch (err) {
        toast.error(err instanceof Error ? err.message : 'Darstellung konnte nicht aus der View entfernt werden.')
      } finally {
        deletingSelection.value = false
      }
      break
    }
  }
}

function collectDescendantNodeIds(rootId: string, nodes: ViewNodeDto[]): Set<string> {
  const result = new Set<string>([rootId])
  let added = true
  while (added) {
    added = false
    for (const n of nodes) {
      if (n.parentNodeId && result.has(n.parentNodeId) && !result.has(n.id)) {
        result.add(n.id)
        added = true
      }
    }
  }
  return result
}

function getDepthOfNode(nodeId: string, nodesById: Map<string, ViewNodeDto>): number {
  let depth = 0
  let cur = nodesById.get(nodeId)
  const visited = new Set<string>([nodeId])
  while (cur?.parentNodeId && nodesById.has(cur.parentNodeId) && !visited.has(cur.parentNodeId)) {
    visited.add(cur.parentNodeId)
    depth++
    cur = nodesById.get(cur.parentNodeId)
  }
  return depth
}

function findBestDropParentForElement(
  elementType: ElementType,
  draggedAbsX: number,
  draggedAbsY: number,
  draggedW: number,
  draggedH: number,
  forbiddenNodeIds: Set<string>,
): string | null {
  const view = workspace.activeView
  if (!view) return null

  const boundsMap = getAbsoluteNodeBoundsMap()
  const cx = draggedAbsX + draggedW / 2
  const cy = draggedAbsY + draggedH / 2

  // UML ExecutionSpecification (Activation Bar) snaps onto any nearby UML_Lifeline stem
  if (elementType === 'UML_ExecutionSpecification') {
    let bestLifelineId: string | null = null
    let bestDistX = Infinity
    for (const candidate of view.nodes) {
      if (forbiddenNodeIds.has(candidate.id)) continue
      const candEl = workspace.elementById.get(candidate.elementId)
      if (!candEl || candEl.elementType !== 'UML_Lifeline') continue
      const b = boundsMap.get(candidate.id)
      if (!b) continue
      const stemX = b.x + b.width / 2
      const distX = Math.abs(cx - stemX)
      const withinY = cy >= b.y + 15 && cy <= b.y + b.height + 120
      if (distX <= 65 && withinY && distX < bestDistX) {
        bestDistX = distX
        bestLifelineId = candidate.id
      }
    }
    return bestLifelineId
  }

  if (!isBpmnElement(elementType) || elementType === 'BPMN_Pool') return null

  const nodesById = new Map(view.nodes.map((n) => [n.id, n]))
  const isBoundary = elementType === 'BPMN_BoundaryEvent'
  const hitMargin = isBoundary ? 18 : 0

  let bestId: string | null = null
  let bestScore = -Infinity

  for (const candidate of view.nodes) {
    if (forbiddenNodeIds.has(candidate.id)) continue
    const candEl = workspace.elementById.get(candidate.elementId)
    if (!candEl || !isBpmnElement(candEl.elementType)) continue
    if (!canContainBpmnChild(candEl.elementType, elementType, candEl.bpmnIsExpanded)) {
      continue
    }

    const b = boundsMap.get(candidate.id)
    if (!b) continue
    if (
      cx >= b.x - hitMargin &&
      cx <= b.x + b.width + hitMargin &&
      cy >= b.y - hitMargin &&
      cy <= b.y + b.height + hitMargin
    ) {
      // Prefer deeper nested containers (e.g. Lane over Pool, SubProcess over Lane), tie-break by smaller area
      const depth = getDepthOfNode(candidate.id, nodesById)
      const area = Math.max(1, b.width * b.height)
      const score = depth * 1_000_000 - area
      if (score > bestScore) {
        bestScore = score
        bestId = candidate.id
      }
    }
  }

  return bestId
}

function findBestDropParent(
  draggedNodeId: string,
  draggedAbsX: number,
  draggedAbsY: number,
  draggedW: number,
  draggedH: number,
): string | null {
  const view = workspace.activeView
  if (!view) return null
  const draggedVn = view.nodes.find((n) => n.id === draggedNodeId)
  if (!draggedVn) return null
  const draggedEl = workspace.elementById.get(draggedVn.elementId)
  if (!draggedEl) return null

  const forbidden = collectDescendantNodeIds(draggedNodeId, view.nodes)
  return findBestDropParentForElement(
    draggedEl.elementType,
    draggedAbsX,
    draggedAbsY,
    draggedW,
    draggedH,
    forbidden,
  )
}

function getDraggedNodes(event: NodeDragEvent) {
  if (Array.isArray(event.nodes) && event.nodes.length > 0) {
    return event.nodes.filter((n): n is NonNullable<typeof n> => Boolean(n && n.id))
  }
  return event.node && event.node.id ? [event.node] : []
}

function getDraggedAbsolutePosForNode(draggedNode: {
  id: string
  position: { x: number; y: number }
}): { absX: number; absY: number; w: number; h: number } {
  const view = workspace.activeView
  const vn = view?.nodes.find((n) => n.id === draggedNode.id)
  const boundsMap = getAbsoluteNodeBoundsMap()
  const b = boundsMap.get(draggedNode.id)
  const w = b?.width ?? vn?.width ?? 160
  const h = b?.height ?? vn?.height ?? 80

  // draggedNode.position is relative to existing parentNode in Vue Flow
  let absX = draggedNode.position.x
  let absY = draggedNode.position.y
  if (vn?.parentNodeId) {
    const parentBounds = boundsMap.get(vn.parentNodeId)
    if (parentBounds) {
      absX += parentBounds.x
      absY += parentBounds.y
    }
  }
  return { absX, absY, w, h }
}

function snapBoundaryToActivityBorder(
  relX: number,
  relY: number,
  evW: number,
  evH: number,
  hostW: number,
  hostH: number,
): { x: number; y: number } {
  const cx = relX + evW / 2
  const cy = relY + evH / 2
  const distTop = Math.abs(cy)
  const distBottom = Math.abs(cy - hostH)
  const distLeft = Math.abs(cx)
  const distRight = Math.abs(cx - hostW)
  const minDist = Math.min(distTop, distBottom, distLeft, distRight)

  if (minDist === distBottom) {
    return {
      x: Math.round(Math.max(4, Math.min(hostW - evW - 4, relX))),
      y: Math.round(hostH - evH / 2),
    }
  }
  if (minDist === distTop) {
    return {
      x: Math.round(Math.max(4, Math.min(hostW - evW - 4, relX))),
      y: Math.round(-evH / 2),
    }
  }
  if (minDist === distRight) {
    return {
      x: Math.round(hostW - evW / 2),
      y: Math.round(Math.max(4, Math.min(hostH - evH - 4, relY))),
    }
  }
  return {
    x: Math.round(-evW / 2),
    y: Math.round(Math.max(4, Math.min(hostH - evH - 4, relY))),
  }
}

function snapExecutionToLifeline(
  relX: number,
  relY: number,
  barW: number,
  barH: number,
  hostW: number,
  hostNodeId: string,
  selfNodeId: string | null,
): { x: number; y: number } {
  const clampedY = Math.max(56, snapToGrid(relY, 10))
  const centerRelX = Math.round((hostW - barW) / 2)

  // Support UML nested/recursive activation bars: if another execution overlaps vertically
  // and the user intentionally pulled right of center, offset cleanly by +8px
  const view = workspace.activeView
  let overlapsSibling = false
  if (view) {
    for (const other of view.nodes) {
      if (other.id === selfNodeId || other.parentNodeId !== hostNodeId) continue
      const otherEl = workspace.elementById.get(other.elementId)
      if (otherEl?.elementType !== 'UML_ExecutionSpecification') continue
      const otherTop = other.y
      const otherBot = other.y + Math.max(40, other.height || 100)
      if (clampedY < otherBot && clampedY + barH > otherTop) {
        overlapsSibling = true
        break
      }
    }
  }

  const finalX = overlapsSibling && relX > centerRelX + 4 ? centerRelX + 8 : centerRelX
  return { x: finalX, y: clampedY }
}

let activeCanvasDragIds: string[] = []

function onNodeDragStart(event: NodeDragEvent) {
  const dragged = getDraggedNodes(event)
  const primary = event.node ?? dragged[0]
  const dragIds = new Set<string>(dragged.map((n) => n.id))
  if (primary?.id) dragIds.add(primary.id)
  // Also include all currently selected nodes if dragging a selected node in a multi-selection
  if (primary?.selected || dragged.length > 1) {
    for (const sel of getSelectedNodes.value) {
      if (sel?.id) dragIds.add(sel.id)
    }
  }
  if (dragIds.size === 0) return

  closeRadialMenu()
  activeCanvasDragIds = Array.from(dragIds)
  workspace.startDraggingNodes(activeCanvasDragIds)

  if (dragIds.size === 1 && primary) {
    const nodeData = primary.data as { elementId?: string; nodeId?: string } | undefined
    if (nodeData?.elementId && nodeData?.nodeId) {
      workspace.selectElement(nodeData.elementId, nodeData.nodeId)
    }
  }
}

function onNodeDrag(event: NodeDragEvent) {
  const draggedNodes = getDraggedNodes(event)
  if (draggedNodes.length !== 1) {
    dropTargetNodeId.value = null
    return
  }
  const primary = draggedNodes[0]
  const { absX, absY, w, h } = getDraggedAbsolutePosForNode(primary)
  dropTargetNodeId.value = findBestDropParent(primary.id, absX, absY, w, h)
}

async function onNodeDragStop(event: NodeDragEvent) {
  const viewId = workspace.activeViewId
  const view = workspace.activeView
  dropTargetNodeId.value = null
  const dragIdsToRelease = activeCanvasDragIds
  activeCanvasDragIds = []

  if (!viewId || !view) {
    if (dragIdsToRelease.length > 0) workspace.stopDraggingNodes(dragIdsToRelease)
    return
  }

  // Deduplicate & snapshot final positions synchronously BEFORE any await / store mutation
  const rawDragged = getDraggedNodes(event)
  const seenIds = new Set<string>()
  const uniqueDragged: typeof rawDragged = []
  for (const n of rawDragged) {
    if (!n?.id || seenIds.has(n.id)) continue
    seenIds.add(n.id)
    uniqueDragged.push(n)
  }
  if (uniqueDragged.length === 0) {
    if (dragIdsToRelease.length > 0) workspace.stopDraggingNodes(dragIdsToRelease)
    return
  }

  try {
    if (uniqueDragged.length > 1) {
      const snapshots = uniqueDragged
        .filter((n) => view.nodes.some((vn) => vn.id === n.id))
        .map((n) => ({
          nodeId: n.id,
          x: n.position.x,
          y: n.position.y,
        }))
      if (snapshots.length === 0) return
      try {
        await workspace.commitNodePositions(viewId, snapshots)
      } catch (err) {
        toast.error(err instanceof Error ? err.message : 'Positionen konnten nicht gespeichert werden.')
      }
      return
    }

    const draggedNode = uniqueDragged[0]
    const vn = view.nodes.find((n) => n.id === draggedNode.id)
    if (!vn) return
    const el = workspace.elementById.get(vn.elementId)
    const prevParentId = vn.parentNodeId ?? null

    let finalX = draggedNode.position.x
    let finalY = draggedNode.position.y
    let nextParentId = prevParentId
    let updateParent = false

    if (
      el &&
      (isBpmnElement(el.elementType) || el.elementType === 'UML_ExecutionSpecification')
    ) {
      const { absX, absY, w, h } = getDraggedAbsolutePosForNode(draggedNode)
      const detectedParentId = findBestDropParent(vn.id, absX, absY, w, h)
      const boundsMap = getAbsoluteNodeBoundsMap()

      if (detectedParentId !== prevParentId) {
        nextParentId = detectedParentId
        updateParent = true
        if (detectedParentId) {
          const parentBounds = boundsMap.get(detectedParentId)
          if (parentBounds) {
            finalX = absX - parentBounds.x
            finalY = absY - parentBounds.y
          }
        } else {
          finalX = absX
          finalY = absY
        }
      }

      if (el.elementType === 'BPMN_BoundaryEvent' && nextParentId) {
        const hostBounds = boundsMap.get(nextParentId)
        if (hostBounds) {
          const snapped = snapBoundaryToActivityBorder(
            finalX,
            finalY,
            w,
            h,
            hostBounds.width,
            hostBounds.height,
          )
          finalX = snapped.x
          finalY = snapped.y
        }
      } else if (el.elementType === 'UML_ExecutionSpecification' && nextParentId) {
        const hostBounds = boundsMap.get(nextParentId)
        if (hostBounds) {
          const snapped = snapExecutionToLifeline(
            finalX,
            finalY,
            22,
            Math.max(40, vn.height || h || 100),
            hostBounds.width,
            nextParentId,
            vn.id,
          )
          finalX = snapped.x
          finalY = snapped.y
        }
      }
    }

    try {
      await workspace.commitNodePosition(
        viewId,
        draggedNode.id,
        finalX,
        finalY,
        undefined,
        undefined,
        updateParent ? { parentNodeId: nextParentId, updateParent: true } : undefined,
      )
    } catch (err) {
      toast.error(err instanceof Error ? err.message : 'Position konnte nicht gespeichert werden.')
    }
  } finally {
    if (dragIdsToRelease.length > 0) {
      workspace.stopDraggingNodes(dragIdsToRelease)
    }
  }
}

let connectionStart: { nodeId?: string; handleId: string | null } | null = null

function onConnectStart(event: { nodeId?: string; handleId: string | null }) {
  connectionStart = event
}

function onConnectEnd(event?: MouseEvent | TouchEvent) {
  const start = connectionStart
  connectionStart = null
  const view = workspace.activeView
  if (!event || !start?.nodeId || !view || !workspace.canEditActiveViewContent) return
  const point = 'changedTouches' in event ? event.changedTouches[0] : event
  if (!point) return
  const target = document.elementsFromPoint(point.clientX, point.clientY)
    .map((element) => element.closest('.vue-flow__edge[data-id]'))
    .find((edge) => edge && flowContainerRef.value?.contains(edge))
  const targetEdge = view.edges.find((edge) => edge.id === target?.getAttribute('data-id'))
  const sourceNode = view.nodes.find((node) => node.id === start.nodeId)
  if (!targetEdge) return
  if (!sourceNode) {
    if (start.nodeId.startsWith('edge-anchor:')) {
      toast.info('Zwischen zwei Beziehungen ist keine Verbindung zulässig.')
    }
    return
  }
  const sourceElement = workspace.elementById.get(sourceNode.elementId)
  if (!relationshipEndpointTypes(
    sourceElement?.elementType,
    false,
    isArchiMateRelationship(targetEdge.relationshipId, workspace.relationshipById, workspace.elementById),
  ).length) {
    toast.info('Für diese Kante und dieses Element ist keine Verbindung zulässig.')
    return
  }
  emit('create-relationship', {
    sourceElementId: sourceNode.elementId,
    targetRelationshipId: targetEdge.relationshipId,
    viewId: view.id,
    sourceNodeId: sourceNode.id,
    targetEdgeId: targetEdge.id,
    sourceHandle: isValidEdgeHandle(start.handleId) ? start.handleId : undefined,
    lockEndpoints: true,
  })
}

function onConnect(connection: Connection) {
  connectionStart = null
  if (!workspace.canEdit) return
  if (!workspace.activeView || !connection.source || !connection.target) return
  if (connection.source === connection.target) return

  const srcNode = workspace.activeView.nodes.find((n) => n.id === connection.source)
  const tgtNode = workspace.activeView.nodes.find((n) => n.id === connection.target)
  if (!srcNode && tgtNode) {
    const sourceEdge = workspace.activeView.edges.find((edge) => edgeAnchorId(edge.id) === connection.source)
    if (!sourceEdge) return
    const targetElement = workspace.elementById.get(tgtNode.elementId)
    if (!relationshipEndpointTypes(
      targetElement?.elementType, true,
      isArchiMateRelationship(sourceEdge.relationshipId, workspace.relationshipById, workspace.elementById),
    ).length) {
      toast.info('Für diese Kante und dieses Element ist keine Verbindung zulässig.')
      return
    }
    emit('create-relationship', {
      sourceRelationshipId: sourceEdge.relationshipId,
      targetElementId: tgtNode.elementId,
      viewId: workspace.activeView.id,
      sourceEdgeId: sourceEdge.id,
      targetNodeId: tgtNode.id,
      targetHandle: isValidEdgeHandle(connection.targetHandle) ? connection.targetHandle : undefined,
      lockEndpoints: true,
    })
    return
  }
  if (!srcNode || !tgtNode) return

  emit('create-relationship', {
    sourceElementId: srcNode.elementId,
    targetElementId: tgtNode.elementId,
    viewId: workspace.activeView.id,
    sourceNodeId: srcNode.id,
    targetNodeId: tgtNode.id,
    sourceHandle: isValidEdgeHandle(connection.sourceHandle) ? connection.sourceHandle : undefined,
    targetHandle: isValidEdgeHandle(connection.targetHandle) ? connection.targetHandle : undefined,
    lockEndpoints: true,
  })
}

async function onEdgeUpdate(event: EdgeUpdateEvent) {
  if (!workspace.canEdit) return
  const view = workspace.activeView
  if (!view) return

  const viewEdge = view.edges.find((e) => e.id === event.edge.id)
  if (!viewEdge) return

  if (
    event.connection.source !== viewEdge.sourceNodeId ||
    event.connection.target !== viewEdge.targetNodeId
  ) {
    toast.info('Anschlüsse können nur an andere Seiten derselben Komponente umgehängt werden.')
    return
  }

  const payload: { sourceHandle?: EdgeHandleId | null; targetHandle?: EdgeHandleId | null } = {}
  const newSrc = isValidEdgeHandle(event.connection.sourceHandle)
    ? event.connection.sourceHandle
    : null
  const newTgt = isValidEdgeHandle(event.connection.targetHandle)
    ? event.connection.targetHandle
    : null

  if (newSrc && newSrc !== event.edge.sourceHandle) {
    payload.sourceHandle = newSrc
  }
  if (newTgt && newTgt !== event.edge.targetHandle) {
    payload.targetHandle = newTgt
  }

  if (!('sourceHandle' in payload) && !('targetHandle' in payload)) {
    return
  }

  try {
    await workspace.updateViewEdge(view.id, viewEdge.id, payload)
  } catch (err) {
    toast.error(err instanceof Error ? err.message : 'Anschlussseite konnte nicht gespeichert werden.')
  }
}

const insertEntries = computed(() =>
  insertMenuEntries({
    canEditViewContent: workspace.canEditActiveViewContent,
    hasStagedAiDraft: workspace.hasStagedAiDraft,
    nodeCount: workspace.activeView?.nodes.length ?? 0,
  }),
)

const arrangeEntries = computed(() =>
  arrangeMenuEntries({
    canEditViewContent: workspace.canEditActiveViewContent,
    hasStagedAiDraft: workspace.hasStagedAiDraft,
    isBusy: workspace.aiLayoutOptimizing || workspace.rowLayoutAligning,
    nodeCount: workspace.activeView?.nodes.length ?? 0,
  }),
)

function runInsertEntry(id: MenuEntryId, close: (returnFocus?: boolean) => void) {
  close()
  if (id === 'new-element') emit('create-element-in-view')
  else if (id === 'existing-element') emit('place-existing-element')
  else if (id === 'catalog') emit('open-catalog')
  else if (id === 'relationship') emit('create-relationship')
}

function handleFitView() {
  fitView({ padding: 0.2, duration: 250 })
}

// The canvas gets a different size in or out of the focus mode: fit the diagram into the new area afterwards
watch(
  () => props.fullscreen,
  async () => {
    await nextTick()
    // Wait for the layout (and the browser fullscreen transition) to settle
    setTimeout(() => fitView({ padding: 0.2, duration: 200 }), 150)
  },
)

function collectMeasuredNodeSizes(): Map<string, { width: number; height: number }> {
  const bounds = getAbsoluteNodeBoundsMap()
  const measuredSizes = new Map<string, { width: number; height: number }>()
  for (const [id, b] of bounds.entries()) {
    measuredSizes.set(id, { width: b.width, height: b.height })
  }
  return measuredSizes
}

async function handleAlignActiveLayout() {
  if (!workspace.activeView || workspace.aiLayoutOptimizing || workspace.rowLayoutAligning) return
  const prevUndoId = workspace.lastUndoEntryId
  try {
    const res = await workspace.alignActiveViewRows({ measuredSizes: collectMeasuredNodeSizes() })
    toast.success(
      `View in ${res.rowCount} ${res.rowCount === 1 ? 'Zeile' : 'Zeilen'} ausgerichtet und gespeichert.`,
      workspace.consumeUndoToastAction(prevUndoId),
    )
  } catch (err) {
    toast.error(err instanceof Error ? err.message : 'Zeilen-Ausrichtung fehlgeschlagen.')
  }
}

async function handleOptimizeActiveLayout() {
  if (!workspace.activeView || workspace.aiLayoutOptimizing || workspace.rowLayoutAligning) return
  const prevUndoId = workspace.lastUndoEntryId
  try {
    const plan = await workspace.optimizeActiveViewLayoutWithAi({
      measuredSizes: collectMeasuredNodeSizes(),
    })
    toast.success(
      plan.rationale
        ? `KI-Layout gespeichert: ${plan.rationale}`
        : 'Layout der View wurde per KI optimiert und gespeichert.',
      workspace.consumeUndoToastAction(prevUndoId),
    )
  } catch (err) {
    toast.error(err instanceof Error ? err.message : 'KI-Layout-Optimierung fehlgeschlagen.')
  }
}

function runArrangeEntry(id: MenuEntryId, close: (returnFocus?: boolean) => void) {
  close()
  if (id === 'align-rows') void handleAlignActiveLayout()
  else if (id === 'ai-layout') void handleOptimizeActiveLayout()
}

const deletingSelection = ref(false)
const updatingViewGovernance = ref(false)

const activeViewOwner = computed(() =>
  workspace.activeView ? workspace.getEffectivePackageOwner(workspace.activeView.packageId) : null,
)

async function handleActiveViewStatusChange(nextStatus: ViewStatus) {
  const view = workspace.activeView
  if (!view || !workspace.canManageActiveView || updatingViewGovernance.value) return
  const prevUndoId = workspace.lastUndoEntryId
  updatingViewGovernance.value = true
  try {
    await workspace.updateView(view.id, { status: nextStatus })
    toast.success(
      `View-Status auf „${VIEW_STATUS_LABELS[nextStatus]}“ gesetzt.`,
      workspace.consumeUndoToastAction(prevUndoId),
    )
  } catch (err) {
    toast.error(err instanceof Error ? err.message : 'Status konnte nicht geändert werden.')
  } finally {
    updatingViewGovernance.value = false
  }
}

async function handleToggleActiveViewLock() {
  const view = workspace.activeView
  if (!view || !workspace.canManageActiveView || updatingViewGovernance.value) return
  const prevUndoId = workspace.lastUndoEntryId
  const nextLocked = !Boolean(view.isLocked)
  updatingViewGovernance.value = true
  try {
    await workspace.updateView(view.id, { isLocked: nextLocked })
    toast.info(
      nextLocked
        ? 'Schreibschutz für diese View aktiviert.'
        : 'Schreibschutz für diese View aufgehoben.',
      workspace.consumeUndoToastAction(prevUndoId),
    )
  } catch (err) {
    toast.error(err instanceof Error ? err.message : 'Schreibschutz konnte nicht geändert werden.')
  } finally {
    updatingViewGovernance.value = false
  }
}

function isEditableTarget(target: EventTarget | null): boolean {
  if (!(target instanceof HTMLElement)) return false
  if (target.isContentEditable) return true
  const tag = target.tagName
  if (tag === 'INPUT' || tag === 'TEXTAREA' || tag === 'SELECT') return true
  return Boolean(target.closest('input, textarea, select, [contenteditable="true"]'))
}

async function handleKeyboardDeleteSelection() {
  const viewId = workspace.activeViewId
  const view = workspace.activeView
  if (!viewId || !view || !workspace.canEditActiveViewContent || workspace.hasStagedAiDraft || deletingSelection.value) {
    return
  }

  const validNodeIds = new Set(view.nodes.map((n) => n.id))
  const selectedNodeIds = getSelectedNodes.value
    .map((n) => n.id)
    .filter((id) => validNodeIds.has(id))
  if (selectedNodeIds.length === 0 && workspace.selectedNodeId && validNodeIds.has(workspace.selectedNodeId)) {
    selectedNodeIds.push(workspace.selectedNodeId)
  }

  const validEdgeIds = new Set(view.edges.map((e) => e.id))
  const selectedEdgeIds = getSelectedEdges.value
    .map((e) => e.id)
    .filter((id) => validEdgeIds.has(id))
  if (selectedEdgeIds.length === 0 && workspace.selectedEdgeId && validEdgeIds.has(workspace.selectedEdgeId)) {
    selectedEdgeIds.push(workspace.selectedEdgeId)
  }

  if (selectedNodeIds.length === 0 && selectedEdgeIds.length === 0) return

  const prevUndoId = workspace.lastUndoEntryId
  const nodesById = new Map(view.nodes.map((n) => [n.id, n]))
  const orderedNodeIds = [...selectedNodeIds].sort(
    (a, b) => getDepthOfNode(b, nodesById) - getDepthOfNode(a, nodesById),
  )

  deletingSelection.value = true
  try {
    let removedNodesCount = 0
    let removedEdgesCount = 0
    const groupLabel =
      orderedNodeIds.length > 0
        ? orderedNodeIds.length === 1
          ? 'Darstellung aus View entfernt'
          : `${orderedNodeIds.length} Darstellungen aus View entfernt`
        : selectedEdgeIds.length === 1
          ? 'Beziehung aus View entfernt'
          : `${selectedEdgeIds.length} Beziehungen aus View entfernt`

    await workspace.runUndoGroup(
      groupLabel,
      async () => {
        for (const nodeId of orderedNodeIds) {
          await workspace.removeNodeFromView(viewId, nodeId)
          removedNodesCount++
        }

        for (const edgeId of selectedEdgeIds) {
          // Skip edges already deleted as incident edges of removed nodes
          if (!workspace.activeView?.edges.some((e) => e.id === edgeId)) continue
          await workspace.removeEdgeFromView(viewId, edgeId)
          removedEdgesCount++
        }
      },
      { area: 'model', viewId },
    )

    const undoAction = workspace.consumeUndoToastAction(prevUndoId)
    if (removedNodesCount > 0) {
      toast.info(
        removedNodesCount === 1
          ? 'Darstellung aus der View entfernt (Element bleibt im Modell erhalten).'
          : `${removedNodesCount} Darstellungen aus der View entfernt (Elemente bleiben im Modell erhalten).`,
        undoAction,
      )
    } else if (removedEdgesCount > 0) {
      toast.info(
        removedEdgesCount === 1
          ? 'Beziehung aus der View entfernt (sie bleibt im Modell erhalten).'
          : `${removedEdgesCount} Beziehungen aus der View entfernt (sie bleiben im Modell erhalten).`,
        undoAction,
      )
    }
  } catch (err) {
    toast.error(err instanceof Error ? err.message : 'Auswahl konnte nicht aus der View entfernt werden.')
  } finally {
    deletingSelection.value = false
  }
}

function onDocumentKeyDown(event: KeyboardEvent) {
  if (event.key !== 'Backspace' && event.key !== 'Delete') return
  if (event.metaKey || event.ctrlKey || event.altKey) return
  if (!workspace.canEditActiveViewContent || !workspace.activeViewId || workspace.hasStagedAiDraft) return
  if (isEditableTarget(event.target) || isEditableTarget(document.activeElement)) return
  if (document.querySelector('.modal-backdrop, [role="dialog"], [role="menu"]')) return

  const hasSelection =
    getSelectedNodes.value.length > 0 ||
    getSelectedEdges.value.length > 0 ||
    Boolean(workspace.selectedNodeId) ||
    Boolean(workspace.selectedEdgeId)

  if (!hasSelection) return

  event.preventDefault()
  void handleKeyboardDeleteSelection()
}

onMounted(() => {
  document.addEventListener('keydown', onDocumentKeyDown)
  document.addEventListener('keydown', onCanvasMenuKey)
  if (!props.exportOnly) {
    workspace.registerCanvasMounted(true)
    if (isInitialMountDeferred.value) {
      workspace.beginViewLoading(workspace.activeView?.id ?? null)
      void waitForNextPaint().then(() => {
        if (!isUnmounted) {
          isInitialMountDeferred.value = false
        }
      })
    }
  }
})

onBeforeUnmount(() => {
  isUnmounted = true
  clearSettleTimers()
  document.removeEventListener('keydown', onDocumentKeyDown)
  document.removeEventListener('keydown', onCanvasMenuKey)
  if (!props.exportOnly) {
    workspace.registerCanvasMounted(false)
  }
  if (copyResetTimer) {
    clearTimeout(copyResetTimer)
    copyResetTimer = null
  }
})

async function handleCopyViewLink() {
  const view = workspace.activeView
  if (!view || !view.shortCode || workspace.hasStagedAiDraft) return
  const url = buildViewShareUrl(view.shortCode)
  const ok = await copyTextToClipboard(url)
  if (!ok) {
    toast.error('Link konnte nicht in die Zwischenablage kopiert werden.')
    return
  }
  copiedShareLink.value = true
  if (copyResetTimer) clearTimeout(copyResetTimer)
  copyResetTimer = setTimeout(() => {
    copiedShareLink.value = false
  }, 2000)
  toast.success(`View-Link kopiert: ${url} (Zugriff ab Rolle Lesen)`)
}

const hasArchiMateNodes = computed(() =>
  Boolean(
    workspace.activeView?.nodes.some((n) => {
      const el = workspace.elementById.get(n.elementId)
      return Boolean(el && isArchiMateElement(el.elementType))
    }),
  ),
)

async function handleExport(format: 'png' | 'pdf'): Promise<string | null> {
  if (exportingFormat.value) return null

  const view = workspace.activeView
  const container = flowContainerRef.value
  if (!view || !container) return null

  exportingFormat.value = format

  try {
    const boundsList = Array.from(getAbsoluteNodeBoundsMap().values())
    const extraPoints = view.edges.flatMap((e) => e.waypoints ?? [])
    const exportOpts = {
      flowContainer: container,
      nodeBounds: boundsList,
      extraPoints,
      viewName: view.name,
      viewTypeLabel: VIEW_TYPE_LABELS[view.viewType],
      projectName: workspace.project?.name,
    }

    const filename =
      format === 'png'
        ? await exportDiagramAsPng(exportOpts)
        : await exportDiagramAsPdf(exportOpts)

    toast.success(`View als „${filename}“ exportiert.`)
    return filename
  } catch (err) {
    toast.error(err instanceof Error ? err.message : 'Export der View fehlgeschlagen.')
    return null
  } finally {
    exportingFormat.value = null
  }
}

async function handleExportJson(): Promise<string | null> {
  if (exportingFormat.value) return null
  const project = workspace.project
  const view = workspace.activeView
  if (!project || !view) return null

  exportingFormat.value = 'json'
  try {
    const filename = await exportViewAsJson(project.id, view.id, view.name)
    toast.success(`View als „${filename}“ exportiert.`)
    return filename
  } catch (err) {
    toast.error(err instanceof Error ? err.message : 'JSON-Export der View fehlgeschlagen.')
    return null
  } finally {
    exportingFormat.value = null
  }
}

async function handleExportArchiMate(): Promise<string | null> {
  if (exportingFormat.value) return null
  const project = workspace.project
  const view = workspace.activeView
  if (!project || !view) return null

  exportingFormat.value = 'archimate'
  try {
    const outcome = await exportViewAsArchiMate(project.id, view.id, view.name)
    toast.success(formatArchiMateExportToast('View', outcome))
    return outcome.filename
  } catch (err) {
    toast.error(err instanceof Error ? err.message : 'ArchiMate-XML-Export der View fehlgeschlagen.')
    return null
  } finally {
    exportingFormat.value = null
  }
}

function miniMapNodeColor(node: Node) {
  if (node.type === 'edgeAnchor') return 'transparent'
  const elementId = (node.data as { elementId?: string })?.elementId
  const el = elementId ? workspace.elementById.get(elementId) : undefined
  if (!el) return '#94a3b8'
  return getElementPalette(el.elementType).minimap
}

function isTreeElementDrag(event: DragEvent): boolean {
  return Boolean(
    workspace.draggingTreeElementId ||
      event.dataTransfer?.types.includes('application/x-eatool-element'),
  )
}

function onTreeDragOver(event: DragEvent) {
  if (!workspace.canEditActiveViewContent || !workspace.activeView || !isTreeElementDrag(event)) return
  const dragged = workspace.elementById.get(workspace.draggingTreeElementId ?? '')
  if (dragged && !workspace.allowsViewpointElement(dragged.elementType)) {
    if (event.dataTransfer) event.dataTransfer.dropEffect = 'none'
    return
  }
  event.preventDefault()
  if (event.dataTransfer) {
    event.dataTransfer.dropEffect = 'copy'
  }
  isTreeDragOver.value = true

  if (workspace.draggingTreeElementId) {
    const el = workspace.elementById.get(workspace.draggingTreeElementId)
    if (el && (isBpmnElement(el.elementType) || el.elementType === 'UML_ExecutionSpecification')) {
      const meta = ELEMENT_TYPE_META[el.elementType]
      const w = meta.defaultWidth
      const h = meta.defaultHeight
      const flowPt = screenToFlowCoordinate({ x: event.clientX, y: event.clientY })
      dropTargetNodeId.value = findBestDropParentForElement(
        el.elementType,
        flowPt.x - w / 2,
        flowPt.y - h / 2,
        w,
        h,
        new Set<string>(),
      )
    } else {
      dropTargetNodeId.value = null
    }
  }
}

function onTreeDragLeave(event: DragEvent) {
  const container = event.currentTarget as HTMLElement | null
  const related = event.relatedTarget as globalThis.Node | null
  if (container && related && container.contains(related)) {
    return
  }
  isTreeDragOver.value = false
  dropTargetNodeId.value = null
}

async function onTreeDrop(event: DragEvent) {
  if (!workspace.canEditActiveViewContent || !workspace.activeView) return
  const elementId =
    event.dataTransfer?.getData('application/x-eatool-element') || workspace.draggingTreeElementId
  isTreeDragOver.value = false
  dropTargetNodeId.value = null
  workspace.setDraggingTreeElement(null)

  if (!elementId) return
  event.preventDefault()

  const el = workspace.elementById.get(elementId)
  if (!el) return
  if (!workspace.allowsViewpointElement(el.elementType)) {
    toast.info(`„${el.title}“ ist im Viewpoint „${workspace.activeViewpoint?.name}“ nicht vorgesehen.`)
    return
  }

  const meta = ELEMENT_TYPE_META[el.elementType]
  const w = meta.defaultWidth
  const h = meta.defaultHeight
  const flowPt = screenToFlowCoordinate({ x: event.clientX, y: event.clientY })
  let finalX = snapToGrid(flowPt.x - w / 2, 10)
  let finalY = snapToGrid(flowPt.y - h / 2, 10)
  let parentNodeId: string | null = null

  if (isBpmnElement(el.elementType) || el.elementType === 'UML_ExecutionSpecification') {
    const detectedParentId = findBestDropParentForElement(
      el.elementType,
      finalX,
      finalY,
      w,
      h,
      new Set<string>(),
    )
    if (detectedParentId) {
      const boundsMap = getAbsoluteNodeBoundsMap()
      const parentBounds = boundsMap.get(detectedParentId)
      if (parentBounds) {
        parentNodeId = detectedParentId
        finalX = Math.round(finalX - parentBounds.x)
        finalY = Math.round(finalY - parentBounds.y)
        if (el.elementType === 'BPMN_BoundaryEvent') {
          const snapped = snapBoundaryToActivityBorder(
            finalX,
            finalY,
            w,
            h,
            parentBounds.width,
            parentBounds.height,
          )
          finalX = snapped.x
          finalY = snapped.y
        } else if (el.elementType === 'UML_ExecutionSpecification') {
          const snapped = snapExecutionToLifeline(
            finalX,
            finalY,
            22,
            Math.max(40, h),
            parentBounds.width,
            detectedParentId,
            null,
          )
          finalX = snapped.x
          finalY = snapped.y
        }
      }
    }
  }

  const prevUndoId = workspace.lastUndoEntryId
  try {
    const res = await workspace.placeExistingElementInActiveView(
      el.id,
      { x: finalX, y: finalY },
      parentNodeId,
    )
    const edgeCount = res.addedEdges?.length ?? 0
    toast.success(
      edgeCount > 0
        ? `„${el.title}“ in aktiver View platziert (${edgeCount} ${edgeCount === 1 ? 'Beziehung' : 'Beziehungen'} ergänzt).`
        : `„${el.title}“ in aktiver View platziert.`,
      workspace.consumeUndoToastAction(prevUndoId),
    )
  } catch (err) {
    toast.error(err instanceof Error ? err.message : 'Element konnte nicht platziert werden.')
  }
}

// Actions of the quick search (`⌘K` → `>`): they use the same handlers and rules as the toolbar
if (!props.exportOnly) {
  const hasView = () => Boolean(workspace.activeView) && !workspace.hasStagedAiDraft
  const hasContent = () => hasView() && (workspace.activeView?.nodes.length ?? 0) > 0
  const canArrange = () =>
    workspace.canEditActiveViewContent &&
    hasView() &&
    (workspace.activeView?.nodes.length ?? 0) >= 2 &&
    !workspace.aiLayoutOptimizing &&
    !workspace.rowLayoutAligning

  useRegisterCommands(() => [
    {
      id: 'diagram.fit',
      label: 'Ansicht einpassen',
      keywords: ['zoom', 'zentrieren', 'fit', 'einpassen'],
      group: 'View',
      available: () => Boolean(workspace.activeView),
      run: () => handleFitView(),
    },
    {
      id: 'diagram.export-png',
      label: 'Als PNG exportieren',
      keywords: ['png', 'bild', 'export', 'download', 'herunterladen'],
      group: 'View',
      available: hasContent,
      run: () => void handleExport('png'),
    },
    {
      id: 'diagram.export-pdf',
      label: 'Als PDF exportieren',
      keywords: ['pdf', 'export', 'drucken', 'download', 'herunterladen'],
      group: 'View',
      available: hasContent,
      run: () => void handleExport('pdf'),
    },
    {
      id: 'view.export-json',
      label: 'Aktive View als JSON exportieren',
      keywords: ['json', 'view', 'export', 'sichern', 'download', 'herunterladen'],
      group: 'View',
      available: hasView,
      run: () => void handleExportJson(),
    },
    {
      id: 'view.export-archimate',
      label: 'Aktive View als ArchiMate-XML exportieren',
      keywords: ['archimate', 'ameff', 'xml', 'export', 'download', 'herunterladen', 'archi', 'sparx', 'bizzdesign'],
      group: 'View',
      available: () => hasView() && hasArchiMateNodes.value,
      run: () => void handleExportArchiMate(),
    },
    {
      id: 'diagram.copy-link',
      label: 'Kurzlink zur View kopieren',
      keywords: ['link', 'url', 'teilen', 'kopieren', 'share'],
      group: 'View',
      available: () => hasView() && Boolean(workspace.activeView?.shortCode),
      run: () => handleCopyViewLink(),
    },
    {
      id: 'diagram.layout-rows',
      label: 'Layout: Zeilen ausrichten',
      keywords: ['layout', 'anordnen', 'ausrichten', 'aufräumen', 'zeilen'],
      group: 'View',
      available: canArrange,
      run: () => handleAlignActiveLayout(),
    },
    {
      id: 'diagram.layout-ai',
      label: 'Layout: KI-Layout',
      keywords: ['layout', 'anordnen', 'ki', 'optimieren', 'aufräumen'],
      group: 'View',
      available: canArrange,
      run: () => handleOptimizeActiveLayout(),
    },
    {
      id: 'diagram.toggle-lock',
      label: workspace.activeView?.isLocked ? 'View entsperren' : 'View sperren',
      keywords: ['sperren', 'entsperren', 'schreibschutz', 'schreibschützen', 'lock'],
      group: 'View',
      available: () => hasView() && workspace.canManageActiveView,
      run: () => handleToggleActiveViewLock(),
    },
  ])
}

defineExpose({
  exportDiagram: (format: 'png' | 'pdf') => handleExport(format),
  fitDiagramView: () => fitView({ padding: 0.16, duration: 0 }),
})
</script>

<template>
  <section class="canvas-panel">
    <!-- Toolbar when a View is active -->
    <div v-if="workspace.activeView && !props.exportOnly" class="canvas-toolbar" aria-label="Werkzeugleiste der View">
      <div class="toolbar-left">
        <!-- Gruppen 1–2: Inhalt und Anordnen (MO-10) -->
        <template v-if="workspace.canEditActiveViewContent">
          <ShellMenu
            v-if="insertEntries.length > 0"
            label="Einfügen"
            trigger-class="btn btn-secondary btn-sm toolbar-menu-trigger"
            :disabled="workspace.hasStagedAiDraft"
          >
            <template #trigger>
              <PlusSquare :size="15" />
              <span class="toolbar-label">Einfügen</span>
              <ChevronDown :size="12" />
            </template>
            <template #default="{ close }">
              <template v-for="entry in insertEntries" :key="entry.id">
                <div v-if="entry.separatorBefore" class="shell-menu-sep" role="separator" />
                <button
                  type="button"
                  role="menuitem"
                  class="shell-menu-item"
                  :disabled="entry.disabled"
                  :title="entry.reason"
                  @click="runInsertEntry(entry.id, close)"
                >
                  {{ entry.label }}
                </button>
              </template>
            </template>
          </ShellMenu>

          <span class="toolbar-sep" />

          <ShellMenu
            v-if="arrangeEntries.length > 0"
            label="Anordnen"
            trigger-class="btn btn-secondary btn-sm toolbar-menu-trigger"
            :disabled="
              workspace.hasStagedAiDraft ||
              workspace.aiLayoutOptimizing ||
              workspace.rowLayoutAligning
            "
          >
            <template #trigger>
              <Loader2
                v-if="workspace.aiLayoutOptimizing || workspace.rowLayoutAligning"
                :size="14"
                class="spin"
              />
              <LayoutGrid v-else :size="15" />
              <span class="toolbar-label">
                {{
                  workspace.aiLayoutOptimizing
                    ? 'KI-Layout …'
                    : workspace.rowLayoutAligning
                      ? 'Richtet aus …'
                      : 'Anordnen'
                }}
              </span>
              <ChevronDown :size="12" />
            </template>
            <template #default="{ close }">
              <button
                v-for="entry in arrangeEntries"
                :key="entry.id"
                type="button"
                role="menuitem"
                class="shell-menu-item"
                :disabled="entry.disabled"
                :title="
                  entry.disabled
                    ? entry.reason
                    : entry.id === 'align-rows'
                      ? 'Bestehende Zeilen zentrieren, Abstände angleichen und Anschlüsse ausrichten'
                      : workspace.aiLayoutStatusMessage ||
                        'Aktuelle View in einem KI-Layout-Schritt sauber im Raster ausrichten'
                "
                @click="runArrangeEntry(entry.id, close)"
              >
                <LayoutGrid v-if="entry.id === 'align-rows'" :size="15" />
                <Wand2 v-else :size="15" />
                {{ entry.label }}
              </button>
            </template>
          </ShellMenu>
        </template>

        <!-- Hinweise zur View (MO-16); die Rolle zeigt der Pfad -->
        <span v-else-if="workspace.activeView.isLocked" class="badge badge-warning">
          <Lock :size="12" /> Schreibgeschützt
        </span>
        <span
          v-else-if="workspace.canEdit && activeViewOwner?.teamName"
          class="badge badge-neutral"
          :title="`Pflegehoheit liegt bei Abteilung ${activeViewOwner.teamName}`"
        >
          <Building2 :size="12" /> Pflegehoheit: {{ activeViewOwner.teamName }} (Nur lesen)
        </span>
      </div>

      <div class="toolbar-right">
        <template v-if="props.fullscreen && workspace.canEdit && !props.exportOnly">
          <button
            class="btn btn-ghost btn-sm"
            type="button"
            :disabled="!workspace.canUndo || workspace.undoBusy"
            :title="
              workspace.nextUndoLabel
                ? `Rückgängig: ${workspace.nextUndoLabel} (${undoShortcut})`
                : `Rückgängig (${undoShortcut})`
            "
            aria-label="Rückgängig"
            @click="workspace.undoLastAction({ currentArea: 'model' })"
          >
            <Undo2 :size="14" />
          </button>
          <button
            class="btn btn-ghost btn-sm"
            type="button"
            :disabled="!workspace.canRedo || workspace.undoBusy"
            :title="
              workspace.nextRedoLabel
                ? `Wiederherstellen: ${workspace.nextRedoLabel} (${redoShortcut})`
                : `Wiederherstellen (${redoShortcut})`
            "
            aria-label="Wiederherstellen"
            @click="workspace.redoLastAction({ currentArea: 'model' })"
          >
            <Redo2 :size="14" />
          </button>
          <span class="toolbar-sep" />
        </template>

        <!-- Gruppe 3: Status und Schreibschutz -->
        <ShellMenu
          v-if="workspace.canManageActiveView && !workspace.hasStagedAiDraft"
          label="Status der View"
          align="right"
          trigger-class="btn btn-secondary btn-sm toolbar-menu-trigger"
          :disabled="updatingViewGovernance"
        >
          <template #trigger>
            <span class="status-dot" :class="`status-${(workspace.activeView.status ?? 'Draft').toLowerCase()}`" />
            <span class="toolbar-status-label">{{ VIEW_STATUS_LABELS[workspace.activeView.status ?? 'Draft'] }}</span>
            <ChevronDown :size="12" />
          </template>
          <template #default="{ close }">
            <button
              v-for="st in ALL_VIEW_STATUSES"
              :key="st"
              type="button"
              role="menuitem"
              class="shell-menu-item"
              :aria-current="(workspace.activeView.status ?? 'Draft') === st ? 'true' : undefined"
              @click="close(); handleActiveViewStatusChange(st)"
            >
              <span class="status-dot" :class="`status-${st.toLowerCase()}`" />
              {{ VIEW_STATUS_LABELS[st] }}
              <Check v-if="(workspace.activeView.status ?? 'Draft') === st" :size="13" class="shell-menu-check" />
            </button>
          </template>
        </ShellMenu>
        <span
          v-else
          class="badge view-status-badge"
          :class="`status-${(workspace.activeView.status ?? 'Draft').toLowerCase()}`"
        >
          {{ VIEW_STATUS_LABELS[workspace.activeView.status ?? 'Draft'] }}
        </span>

        <button
          v-if="workspace.canManageActiveView && !workspace.hasStagedAiDraft"
          class="btn btn-sm"
          :class="workspace.activeView.isLocked ? 'btn-warning-soft' : 'btn-ghost'"
          type="button"
          :disabled="updatingViewGovernance"
          :aria-label="workspace.activeView.isLocked ? 'Schreibschutz aufheben' : 'View schreibschützen'"
          :title="
            workspace.activeView.isLocked
              ? 'Schreibschutz aufheben'
              : 'View gegen versehentliche Änderungen schreibschützen'
          "
          @click="handleToggleActiveViewLock"
        >
          <Lock v-if="workspace.activeView.isLocked" :size="13" />
          <Unlock v-else :size="13" />
        </button>

        <span class="toolbar-sep" />

        <!-- Gruppe 4: Ausgabe -->
        <ShellMenu
          label="Teilen"
          align="right"
          trigger-class="btn btn-secondary btn-sm toolbar-menu-trigger"
          :disabled="Boolean(exportingFormat)"
        >
          <template #trigger>
            <Check v-if="copiedShareLink" :size="14" class="copy-ok-icon" />
            <Share2 v-else :size="14" />
            <span class="toolbar-label">
              {{
                copiedShareLink
                  ? 'Kopiert'
                  : exportingFormat === 'png'
                    ? 'Exportiert PNG …'
                    : exportingFormat === 'pdf'
                      ? 'Exportiert PDF …'
                      : exportingFormat === 'json'
                        ? 'Exportiert JSON …'
                        : exportingFormat === 'archimate'
                          ? 'Exportiert XML …'
                          : 'Teilen'
              }}
            </span>
            <ChevronDown :size="12" />
          </template>
          <template #default="{ close }">
            <button
              type="button"
              role="menuitem"
              class="shell-menu-item"
              :disabled="workspace.hasStagedAiDraft || !workspace.activeView.shortCode"
              title="Kurzlink zur aktuellen View kopieren (Zugriff ab Rolle Lesen)"
              @click="close(); handleCopyViewLink()"
            >
              <Link2 :size="15" /> Link kopieren
            </button>
            <div class="shell-menu-sep" role="separator" />
            <button
              type="button"
              role="menuitem"
              class="shell-menu-item"
              :disabled="workspace.activeView.nodes.length === 0"
              :title="workspace.activeView.nodes.length === 0 ? 'Die View ist leer.' : undefined"
              @click="close(); handleExport('png')"
            >
              <ImageIcon :size="15" /> Als PNG exportieren
            </button>
            <button
              type="button"
              role="menuitem"
              class="shell-menu-item"
              :disabled="workspace.activeView.nodes.length === 0"
              :title="workspace.activeView.nodes.length === 0 ? 'Die View ist leer.' : undefined"
              @click="close(); handleExport('pdf')"
            >
              <FileText :size="15" /> Als PDF exportieren
            </button>
            <button
              type="button"
              role="menuitem"
              class="shell-menu-item"
              :disabled="workspace.hasStagedAiDraft"
              title="Aktive View im Format ea-view-v1 als JSON exportieren"
              @click="close(); handleExportJson()"
            >
              <FileJson :size="15" /> Als JSON exportieren
            </button>
            <button
              type="button"
              role="menuitem"
              class="shell-menu-item"
              :disabled="!hasArchiMateNodes || workspace.hasStagedAiDraft"
              :title="
                workspace.activeView.nodes.length === 0
                  ? 'Die View ist leer.'
                  : !hasArchiMateNodes
                    ? 'Nur für Views mit ArchiMate-Elementen verfügbar.'
                    : 'Aktive View im ArchiMate Open Exchange Format (AMEFF) exportieren'
              "
              @click="close(); handleExportArchiMate()"
            >
              <FileCode2 :size="15" /> Als ArchiMate-XML exportieren
            </button>
          </template>
        </ShellMenu>

        <button
          class="btn btn-ghost btn-sm"
          type="button"
          title="Ansicht einpassen"
          aria-label="Ansicht einpassen"
          @click="handleFitView"
        >
          <Fullscreen :size="14" />
        </button>
        <button
          class="btn btn-ghost btn-sm"
          type="button"
          :title="props.fullscreen ? 'Vollbild beenden (Esc)' : 'Vollbild (F)'"
          :aria-label="props.fullscreen ? 'Vollbild beenden' : 'Vollbild'"
          :aria-pressed="Boolean(props.fullscreen)"
          @click="emit('toggle-fullscreen')"
        >
          <Minimize v-if="props.fullscreen" :size="14" />
          <Maximize v-else :size="14" />
        </button>
      </div>
    </div>

    <!-- AI Staged Preview Review Banner -->
    <AiDraftBanner
      v-if="workspace.hasStagedAiDraft"
      @regenerate="emit('regenerate-ai')"
    />

    <!-- Live Impact Analysis Overlay Banner -->
    <div
      v-if="workspace.hasActiveImpactOverlay && workspace.impactAnalysis && !props.exportOnly"
      class="impact-canvas-banner"
    >
      <div class="impact-banner-left">
        <Activity :size="15" class="impact-banner-icon" />
        <span class="impact-banner-title">
          <strong>Auswirkung:</strong>
          {{
            workspace.impactAnalysis.rootElement.alias
              ? `[${workspace.impactAnalysis.rootElement.alias}] `
              : ''
          }}{{ workspace.impactAnalysis.rootElement.title }}
        </span>
        <span class="impact-banner-pill">
          {{
            workspace.impactAnalysis.direction === 'upstream'
              ? 'Abhängigkeiten'
              : workspace.impactAnalysis.direction === 'both'
                ? 'Beide Richtungen'
                : 'Wirkungsbereich'
          }}
        </span>
        <span class="impact-banner-pill pill-mode">
          {{ workspace.impactFocusTargetId ? 'Pfad-Fokus (Kette)' : `${workspace.impactAnalysis.summary.totalAffectedElements} betroffen` }}
        </span>
      </div>
      <div class="impact-banner-actions">
        <button
          v-if="workspace.impactFocusTargetId"
          type="button"
          class="btn btn-xs btn-secondary"
          @click="workspace.setImpactFocusTarget(null)"
        >
          Gesamter Wirkungsbereich
        </button>
        <button
          type="button"
          class="btn btn-xs btn-secondary"
          @click="emit('open-analysis')"
        >
          Auswirkung
        </button>
        <button
          type="button"
          class="icon-btn impact-banner-close"
          title="Hervorhebung beenden"
          @click="workspace.clearImpactAnalysis()"
        >
          <X :size="14" />
        </button>
      </div>
    </div>

    <div class="canvas-stage">
      <!-- Active Diagram Canvas -->
      <div
        v-if="workspace.activeView"
        ref="flowContainerRef"
        class="flow-container"
        :class="{ 'is-tree-drag-over': isTreeDragOver }"
        @dragover="onTreeDragOver"
        @dragleave="onTreeDragLeave"
        @drop="onTreeDrop"
      >
      <div v-if="isTreeDragOver" class="tree-drop-banner">
        Element hier ablegen, um es in der View zu platzieren
      </div>
      <VueFlow
        :id="vueFlowId"
        v-model:nodes="flowNodes"
        :nodes-draggable="workspace.canEditActiveViewContent"
        :nodes-connectable="workspace.canEditActiveViewContent"
        :edges-updatable="workspace.canEditActiveViewContent"
        :elevate-nodes-on-select="false"
        :edge-updater-radius="15"
        :delete-key-code="null"
        :connection-mode="ConnectionMode.Loose"
        :snap-to-grid="true"
        :snap-grid="[10, 10]"
        :min-zoom="0.25"
        :max-zoom="2"
        @node-click="onNodeClick"
        @node-context-menu="onNodeContextMenu"
        @move-start="closeRadialMenu"
        @edge-click="onEdgeClick"
        @edge-update="onEdgeUpdate"
        @pane-click="onPaneClick"
        @node-drag-start="onNodeDragStart"
        @node-drag="onNodeDrag"
        @node-drag-stop="onNodeDragStop"
        @selection-drag-start="onNodeDragStart"
        @selection-drag="onNodeDrag"
        @selection-drag-stop="onNodeDragStop"
        @connect-start="onConnectStart"
        @connect="onConnect"
        @connect-end="onConnectEnd"
      >
        <template #node-eaElement="nodeProps">
          <EaElementNode
            :id="nodeProps.id"
            :selected="nodeProps.selected"
            :data="nodeProps.data"
            :auto-activation-bars="autoActivationBarsByNode.get(nodeProps.id)"
            :class="{ 'viewpoint-deviation': isViewpointDeviation(nodeProps.data.elementId) }"
          />
        </template>

        <template #node-edgeAnchor="nodeProps">
          <EdgeAnchorNode :active="nodeProps.data.active" />
        </template>

        <template #edge-eaEdge="edgeProps">
          <EaEdge
            :id="edgeProps.id"
            :source-x="edgeProps.sourceX"
            :source-y="edgeProps.sourceY"
            :target-x="edgeProps.targetX"
            :target-y="edgeProps.targetY"
            :source-position="edgeProps.sourcePosition"
            :target-position="edgeProps.targetPosition"
            :marker-end="edgeProps.markerEnd"
            :marker-start="edgeProps.markerStart"
            :style="edgeProps.style"
            :label="typeof edgeProps.label === 'string' ? edgeProps.label : undefined"
            :selected="edgeProps.selected"
            :animated="edgeProps.animated"
            :data="edgeProps.data"
            :track-midpoint="requiredEdgeAnchors.has(edgeProps.id)"
            :show-connection-anchor="connectableEdgeId === edgeProps.id"
            @midpoint="updateEdgeMidpoint(edgeProps.id, $event)"
          />
        </template>

        <Background pattern-color="#cbd5e1" :gap="20" :size="1.2" />
        <CanvasControls :fullscreen="props.fullscreen" @toggle-fullscreen="emit('toggle-fullscreen')" />
        <MiniMap position="bottom-right" :node-color="miniMapNodeColor" pannable zoomable />
      </VueFlow>

      <NodeRadialMenu
        v-if="radialMenu && !props.exportOnly"
        :key="radialMenu.nodeId"
        :request="radialMenu"
        @close="closeRadialMenu"
        @select="handleRadialAction"
      />

      <div v-if="workspace.activeView.nodes.length === 0 && !showViewLoading" class="empty-view-overlay">
        <div class="empty-view-card">
          <h4>Diese View enthält noch keine Elemente</h4>
          <p>
            Lege ein neues Element direkt an, platziere ein vorhandenes Element über den Button oder
            ziehe Elemente per Drag &amp; Drop aus dem Modell-Explorer links auf die Zeichenfläche.
          </p>
          <div v-if="workspace.canEdit" class="empty-view-actions">
            <button
              class="btn btn-primary btn-sm"
              type="button"
              @click="emit('create-element-in-view')"
            >
              <PlusSquare :size="14" /> Neues Element anlegen
            </button>
            <button
              class="btn btn-secondary btn-sm"
              type="button"
              :disabled="workspace.elements.length === 0"
              @click="emit('place-existing-element')"
            >
              <MapPin :size="14" /> Vorhandenes Element platzieren
            </button>
            <button
              class="btn btn-ai btn-sm"
              type="button"
              @click="emit('open-ai-chat', 'Erweitere die aktuelle View um: ')"
            >
              <Sparkles :size="14" /> Im KI-Chat befüllen
            </button>
          </div>
        </div>
      </div>
    </div>

    <!-- No View Selected State -->
    <div v-else class="no-view-state">
      <div class="no-view-card">
        <div class="no-view-icon">
          <LayoutGrid :size="28" />
        </div>
        <h3>Keine View geöffnet</h3>
        <p v-if="workspace.views.length > 0">
          Wähle im Modell-Explorer links eine View aus, um Elemente zu bearbeiten und
          kollaborativ zu modellieren.
        </p>
        <p v-else>
          Lege im Modell-Explorer zunächst ein Modell, ein Package und deine erste View an
          – oder lass dir direkt eine View per KI aus Text erstellen.
        </p>
        <div v-if="workspace.canEdit" class="no-view-actions">
          <button
            v-if="workspace.packages.length > 0"
            class="btn btn-primary"
            type="button"
            @click="emit('create-view')"
          >
            <Plus :size="15" /> View anlegen
          </button>
          <button
            class="btn btn-ai"
            type="button"
            @click="emit('open-ai-chat', 'Erstelle eine neue View für: ')"
          >
            <Sparkles :size="15" /> View im KI-Chat erstellen
          </button>
        </div>
      </div>
    </div>

      <Transition name="view-loading-fade">
        <div v-if="showViewLoading" class="view-loading-layer" role="status" aria-live="polite">
          <div class="view-loading-backdrop">
            <div class="view-loading-card">
              <div class="view-loading-spinner-wrap" aria-hidden="true">
                <Loader2 :size="24" class="view-loading-spinner" />
              </div>
              <div class="view-loading-title">View wird geladen …</div>
              <div v-if="loadingTargetView" class="view-loading-name">
                {{ loadingTargetView.name }}
              </div>
              <div v-if="loadingTargetView" class="view-loading-meta">
                {{ loadingTargetView.nodes.length }} Elemente · {{ loadingTargetView.edges.length }} Beziehungen
              </div>
            </div>
          </div>
        </div>
      </Transition>
    </div>
    <div
      v-if="!props.exportOnly"
      class="canvas-version-watermark"
      :title="APP_VERSION_TOOLTIP"
      aria-label="Produktversion"
    >
      {{ APP_VERSION }}
    </div>
  </section>
</template>

<style scoped>
.status-dot {
  width: 8px;
  height: 8px;
  border-radius: 50%;
  flex-shrink: 0;
  background: var(--text-muted);
}

.status-dot.status-approved {
  background: #10b981;
}

.status-dot.status-inreview {
  background: #f59e0b;
}

.status-dot.status-deprecated {
  background: #ef4444;
}

.view-status-badge.status-approved {
  background: rgba(16, 185, 129, 0.12);
  border-color: rgba(16, 185, 129, 0.35);
  color: #047857;
}

.view-status-badge.status-inreview {
  background: rgba(245, 158, 11, 0.12);
  border-color: rgba(245, 158, 11, 0.35);
  color: #b45309;
}

.view-status-badge.status-deprecated {
  background: rgba(239, 68, 68, 0.12);
  border-color: rgba(239, 68, 68, 0.35);
  color: #b91c1c;
}

.btn-warning-soft {
  background: rgba(245, 158, 11, 0.14);
  color: #b45309;
  border: 1px solid rgba(245, 158, 11, 0.35);
}
.canvas-panel {
  flex: 1;
  min-width: 0;
  height: 100%;
  display: flex;
  flex-direction: column;
  background: var(--bg-app);
  position: relative;
}

.canvas-toolbar {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 10px;
  padding: 8px 12px;
  background: var(--bg-surface);
  border-bottom: 1px solid var(--border);
  flex-wrap: wrap;
}

.toolbar-left,
.toolbar-right {
  display: flex;
  align-items: center;
  gap: 7px;
  flex-wrap: wrap;
}

.toolbar-sep {
  width: 1px;
  height: 20px;
  background: var(--border);
  margin: 0 2px;
}

.canvas-toolbar {
  container-type: inline-size;
  container-name: toolbar;
  /* Containment makes the toolbar a stacking context: lift it so its menus stay above the canvas */
  position: relative;
  z-index: 20;
}

.toolbar-label {
  white-space: nowrap;
}

/* MO-17: on narrow canvases "Einfügen", "Anordnen" and "Teilen" keep only their icon (the tooltip names them) */
@container toolbar (max-width: 560px) {
  .toolbar-label {
    display: none;
  }
}

.canvas-stage {
  flex: 1;
  min-height: 0;
  position: relative;
  display: flex;
  flex-direction: column;
}

.flow-container {
  flex: 1;
  position: relative;
  min-height: 0;
}

.view-loading-layer {
  position: absolute;
  inset: 0;
  z-index: 48;
  pointer-events: auto;
}

.view-loading-fade-leave-active {
  transition: opacity 150ms ease-out;
}

.view-loading-fade-leave-to {
  opacity: 0;
}

.view-loading-backdrop {
  position: absolute;
  inset: 0;
  display: flex;
  align-items: center;
  justify-content: center;
  padding: 24px;
  background: color-mix(in srgb, var(--bg-app) 82%, transparent);
  will-change: opacity;
  transform: translateZ(0);
  animation: view-loading-reveal 1.16s linear 0ms 1 both;
}

.view-loading-card {
  display: flex;
  flex-direction: column;
  align-items: center;
  gap: 8px;
  max-width: 320px;
  padding: 22px 28px;
  text-align: center;
  background: var(--bg-surface);
  border: 1px solid var(--border);
  border-radius: var(--radius-lg);
  box-shadow: var(--shadow-md);
}

.view-loading-spinner-wrap {
  width: 48px;
  height: 48px;
  margin-bottom: 2px;
  border-radius: 999px;
  background: var(--accent-soft);
  color: var(--accent);
  display: flex;
  align-items: center;
  justify-content: center;
}

.view-loading-spinner {
  will-change: transform;
  transform: translateZ(0);
  animation: spin 0.85s linear infinite;
}

.view-loading-title {
  font-size: 14px;
  font-weight: 600;
  color: var(--text-primary);
}

.view-loading-name {
  max-width: 260px;
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
  font-size: 13px;
  color: var(--text-secondary);
}

.view-loading-meta {
  font-size: 11.5px;
  color: var(--text-muted);
}

@keyframes view-loading-reveal {
  0%,
  86% {
    opacity: 0.001;
  }
  100% {
    opacity: 1;
  }
}

@media (prefers-reduced-motion: reduce) {
  .view-loading-spinner {
    animation: none;
  }
}

.flow-container :deep(.vue-flow__panel.bottom.left) {
  margin-bottom: 26px;
}

/* Same line icons as the toolbar instead of the filled defaults of Vue Flow */
.flow-container :deep(.vue-flow__controls-button svg) {
  max-width: 14px;
  max-height: 14px;
}

.canvas-version-watermark {
  position: absolute;
  left: 15px;
  bottom: 5px;
  z-index: 5;
  font-family: var(--font-mono);
  font-size: 10px;
  font-weight: 500;
  line-height: 1;
  letter-spacing: 0.02em;
  color: var(--text-muted);
  opacity: 0.42;
  user-select: none;
  cursor: default;
  transition: opacity 0.15s ease;
}

.canvas-version-watermark:hover {
  opacity: 0.72;
}

.flow-container.is-tree-drag-over::after {
  content: '';
  position: absolute;
  inset: 8px;
  border: 2px dashed var(--accent);
  border-radius: var(--radius-md);
  background: rgba(39, 100, 134, 0.05);
  pointer-events: none;
  z-index: 40;
}

.viewpoint-deviation {
  outline: 3px dashed var(--warning);
  outline-offset: 3px;
}

.tree-drop-banner {
  position: absolute;
  top: 16px;
  left: 50%;
  transform: translateX(-50%);
  padding: 6px 14px;
  border-radius: 999px;
  background: var(--accent);
  color: #ffffff;
  font-size: 12px;
  font-weight: 600;
  box-shadow: var(--shadow-md);
  pointer-events: none;
  z-index: 45;
  white-space: nowrap;
}

.empty-view-overlay {
  position: absolute;
  inset: 0;
  display: flex;
  align-items: center;
  justify-content: center;
  pointer-events: none;
  padding: 20px;
}

.empty-view-card {
  pointer-events: auto;
  max-width: 440px;
  background: rgba(255, 255, 255, 0.94);
  backdrop-filter: blur(4px);
  border: 1px solid var(--border);
  border-radius: var(--radius-lg);
  box-shadow: var(--shadow-md);
  padding: 22px 24px;
  text-align: center;
}

.empty-view-card h4 {
  margin: 0 0 6px;
  font-size: 15px;
}

.empty-view-card p {
  margin: 0 0 16px;
  font-size: 12.5px;
  color: var(--text-secondary);
}

.empty-view-actions {
  display: flex;
  align-items: center;
  justify-content: center;
  gap: 8px;
  flex-wrap: wrap;
}

.no-view-state {
  flex: 1;
  display: flex;
  align-items: center;
  justify-content: center;
  padding: 24px;
}

.no-view-card {
  max-width: 420px;
  background: var(--bg-surface);
  border: 1px solid var(--border);
  border-radius: var(--radius-lg);
  padding: 28px;
  text-align: center;
  box-shadow: var(--shadow-sm);
}

.no-view-icon {
  width: 54px;
  height: 54px;
  margin: 0 auto 14px;
  border-radius: 14px;
  background: var(--accent-soft);
  color: var(--accent);
  display: flex;
  align-items: center;
  justify-content: center;
}

.no-view-card h3 {
  margin: 0 0 8px;
  font-size: 16px;
}

.no-view-card p {
  margin: 0 0 18px;
  font-size: 13px;
  color: var(--text-secondary);
}
.btn-ai {
  background: var(--accent-soft);
  color: var(--accent);
  border: 1px solid var(--accent-ring);
  font-weight: 600;
}

.btn-ai:hover:not(:disabled) {
  background: var(--accent-soft);
  border-color: var(--accent);
  color: var(--accent-hover);
}

.no-view-actions {
  display: flex;
  align-items: center;
  justify-content: center;
  gap: 10px;
  flex-wrap: wrap;
}

.copy-ok-icon {
  color: var(--success, #16a34a);
}

.spin {
  animation: spin 1s linear infinite;
}

@keyframes spin {
  from {
    transform: rotate(0deg);
  }
  to {
    transform: rotate(360deg);
  }
}

.impact-canvas-banner {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 10px;
  padding: 7px 14px;
  background: #fef2f2;
  border-bottom: 1px solid #fecaca;
  color: #7f1d1d;
  font-size: 12.5px;
  flex-shrink: 0;
}

.impact-banner-left,
.impact-banner-actions {
  display: flex;
  align-items: center;
  gap: 8px;
  min-width: 0;
}

.impact-banner-icon {
  color: #dc2626;
  flex-shrink: 0;
}

.impact-banner-title {
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
}

.impact-banner-pill {
  padding: 1px 7px;
  border-radius: 999px;
  background: #fee2e2;
  border: 1px solid #fca5a5;
  color: #991b1b;
  font-size: 11px;
  font-weight: 600;
  white-space: nowrap;
}

.impact-banner-pill.pill-mode {
  background: #dc2626;
  border-color: #b91c1c;
  color: #ffffff;
}

.impact-banner-close {
  color: #991b1b;
}
</style>
