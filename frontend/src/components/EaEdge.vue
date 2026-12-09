<script setup lang="ts">
import { computed, onBeforeUnmount, ref, watch, type CSSProperties } from 'vue'
import { EdgeLabelRenderer, Position, useVueFlow } from '@vue-flow/core'
import { MessageSquare } from 'lucide-vue-next'
import { useWorkspaceStore } from '@/stores/workspace'
import { useToastStore } from '@/stores/toast'
import type { AccessType, EdgeWaypointDto, RelationshipType } from '@/types/models'
import {
  computeParallelEdgePath,
  findBestWaypointInsertIndex,
  snapToGrid,
  type Point2D,
} from '@/utils/edgeRouting'

export type ArchiMarkerKind =
  | 'none'
  | 'diamond-filled'
  | 'diamond-hollow'
  | 'circle-filled'
  | 'circle-hollow'
  | 'slash'
  | 'arrow-filled'
  | 'arrow-hollow'
  | 'arrow-open'
  | 'arrow-open-start'
  | 'arrow-half'
  | 'arrow-destroy'

export interface EaEdgeData {
  viewId: string
  relationshipId: string
  relationshipType: RelationshipType
  isViewpointDeviation?: boolean
  isUmlPair?: boolean
  isBpmnPair?: boolean
  sourceIsBpmnActivity?: boolean
  accessType?: AccessType | null
  influenceModifier?: string | null
  isDirected?: boolean | null
  sourceMultiplicity?: string | null
  targetMultiplicity?: string | null
  sourceRole?: string | null
  targetRole?: string | null
  stereotype?: string | null
  isDefaultFlow?: boolean | null
  conditionExpression?: string | null
  tooltip: string
  strokeColor: string
  dashed: boolean
  parallelIndex: number
  parallelCount: number
  centeredIndex: number
  isSelfLoop: boolean
  sourceWidth: number
  sourceHeight: number
  targetWidth: number
  targetHeight: number
  waypoints: EdgeWaypointDto[]
  sourceEdgeAnchor?: Point2D
  targetEdgeAnchor?: Point2D
  sourceAnchorOffset?: Point2D | null
  targetAnchorOffset?: Point2D | null
  routedInteriorPoints?: Point2D[] | null
  isSequenceMessage?: boolean
  sourceIsExecution?: boolean
  targetIsExecution?: boolean
  sourceBarHalfWidth?: number
  targetBarHalfWidth?: number
  sequenceY?: number | null
  labelPosition?: Point2D | null
}

const props = defineProps<{
  id: string
  sourceX: number
  sourceY: number
  targetX: number
  targetY: number
  sourcePosition: Position
  targetPosition: Position
  markerEnd?: string
  markerStart?: string
  style?: CSSProperties
  label?: string
  selected?: boolean
  animated?: boolean
  trackMidpoint?: boolean
  showConnectionAnchor?: boolean
  data: EaEdgeData
}>()

const emit = defineEmits<{ midpoint: [point: Point2D] }>()

const workspace = useWorkspaceStore()
const toast = useToastStore()
const { screenToFlowCoordinate } = useVueFlow()

const draftWaypoints = ref<EdgeWaypointDto[] | null>(null)
const draggingWaypointIndex = ref<number | null>(null)
let activeCleanup: (() => void) | null = null

const isSelected = computed(() => Boolean(props.selected || workspace.selectedEdgeId === props.id))

const isImpactEdge = computed(
  () =>
    workspace.hasActiveImpactOverlay &&
    workspace.impactOverlayRelationshipIds.has(props.data.relationshipId),
)
const isImpactDimmed = computed(() => workspace.hasActiveImpactOverlay && !isImpactEdge.value)
const effectiveStrokeColor = computed(() => (isImpactEdge.value ? '#dc2626' : props.data.strokeColor))
const effectivePathStyle = computed<CSSProperties>(() => {
  const base: CSSProperties = { ...(props.style ?? {}) }
  if (isImpactEdge.value) {
    base.stroke = '#dc2626'
    base.strokeWidth = '2.8px'
  }
  return base
})

const EDGE_UPDATER_RADIUS = 15

function shiftAnchor(x: number, y: number, position: Position, shift: number) {
  if (position === Position.Left) return { x: x - shift, y }
  if (position === Position.Right) return { x: x + shift, y }
  if (position === Position.Top) return { x, y: y - shift }
  if (position === Position.Bottom) return { x, y: y + shift }
  return { x, y }
}

const sourceUpdaterCenter = computed(() =>
  shiftAnchor(props.sourceX, props.sourceY, props.sourcePosition, EDGE_UPDATER_RADIUS),
)

const targetUpdaterCenter = computed(() =>
  shiftAnchor(props.targetX, props.targetY, props.targetPosition, EDGE_UPDATER_RADIUS),
)

const openCommentCount = computed(() =>
  workspace.getOpenCommentCount('Relationship', props.data.relationshipId),
)

const activeWaypoints = computed<EdgeWaypointDto[]>(
  () => draftWaypoints.value ?? props.data.waypoints ?? [],
)

const visibleWaypoints = computed<EdgeWaypointDto[]>(() => {
  if (props.data.isSequenceMessage) {
    return activeWaypoints.value.length === 1 ? activeWaypoints.value : []
  }
  return activeWaypoints.value
})

const geometry = computed(() =>
  computeParallelEdgePath({
    sourceX: props.data.sourceEdgeAnchor?.x ?? props.sourceX,
    sourceY: props.data.sourceEdgeAnchor?.y ?? props.sourceY,
    targetX: props.data.targetEdgeAnchor?.x ?? props.targetX,
    targetY: props.data.targetEdgeAnchor?.y ?? props.targetY,
    sourcePosition: props.sourcePosition,
    targetPosition: props.targetPosition,
    sourceWidth: props.data.sourceWidth,
    sourceHeight: props.data.sourceHeight,
    targetWidth: props.data.targetWidth,
    targetHeight: props.data.targetHeight,
    parallelIndex: props.data.parallelIndex,
    parallelCount: props.data.parallelCount,
    centeredIndex: props.data.centeredIndex,
    isSelfLoop: props.data.isSelfLoop,
    waypoints: activeWaypoints.value,
    sourceAnchorOffset: props.data.sourceAnchorOffset,
    targetAnchorOffset: props.data.targetAnchorOffset,
    routedInteriorPoints: draftWaypoints.value ? null : props.data.routedInteriorPoints,
    isSequenceMessage: props.data.isSequenceMessage,
    sourceIsExecution: props.data.sourceIsExecution,
    targetIsExecution: props.data.targetIsExecution,
    sourceBarHalfWidth: props.data.sourceBarHalfWidth,
    targetBarHalfWidth: props.data.targetBarHalfWidth,
    sequenceY: props.data.sequenceY,
    labelPosition: draftWaypoints.value ? null : props.data.labelPosition,
  }),
)

const labelY = computed(() => {
  const { labelX, labelY, midpoint } = geometry.value
  const coversAnchor = Math.abs(labelX - midpoint.x) < 36 && Math.abs(labelY - midpoint.y) < 24
  return props.showConnectionAnchor && coversAnchor ? midpoint.y - 24 : labelY
})

const interactionPath = ref<SVGPathElement | null>(null)
watch(
  [() => props.trackMidpoint, () => geometry.value.path, interactionPath],
  ([track, , path]) => {
    if (!track || !path) return
    const point = path.getPointAtLength(path.getTotalLength() / 2)
    emit('midpoint', { x: point.x, y: point.y })
  },
  { flush: 'post' },
)

// ArchiMate 3.2, OMG UML 2.5.1 & OMG BPMN 2.0.2 Relationship Notation: exact start/end markers
const startMarkerKind = computed<ArchiMarkerKind>(() => {
  switch (props.data.relationshipType) {
    case 'Composition':
      return 'diamond-filled'
    case 'Aggregation':
      return 'diamond-hollow'
    case 'Assignment':
      return 'circle-filled'
    case 'MessageFlow':
      return 'circle-hollow'
    case 'SequenceFlow':
      if (props.data.isDefaultFlow) return 'slash'
      if (props.data.conditionExpression && props.data.sourceIsBpmnActivity) return 'diamond-hollow'
      return 'none'
    case 'Access':
      if (props.data.accessType === 'Read' || props.data.accessType === 'ReadWrite') {
        return 'arrow-open-start'
      }
      return 'none'
    default:
      return 'none'
  }
})

const endMarkerKind = computed<ArchiMarkerKind>(() => {
  switch (props.data.relationshipType) {
    case 'Composition':
    case 'Aggregation':
    case 'Connector':
    case 'CommunicationPath':
    case 'Anchor':
      return 'none'
    case 'Assignment':
    case 'Triggering':
    case 'Flow':
    case 'SyncMessage':
    case 'Extension':
    case 'SequenceFlow':
      return 'arrow-filled'
    case 'Realization':
    case 'Specialization':
    case 'Generalization':
    case 'InterfaceRealization':
    case 'MessageFlow':
      return 'arrow-hollow'
    case 'DestroyMessage':
      return 'arrow-destroy'
    case 'Serving':
    case 'Influence':
    case 'Dependency':
    case 'Usage':
    case 'Abstraction':
    case 'Substitution':
    case 'Trace':
    case 'Deployment':
    case 'Manifestation':
    case 'PackageImport':
    case 'PackageMerge':
    case 'ProfileApplication':
    case 'Include':
    case 'Extend':
    case 'ControlFlow':
    case 'ObjectFlow':
    case 'Transition':
    case 'AsyncMessage':
    case 'ReplyMessage':
    case 'CreateMessage':
    case 'DataAssociation':
      return 'arrow-open'
    case 'Access':
      if (props.data.accessType === 'Write' || props.data.accessType === 'ReadWrite') {
        return 'arrow-open'
      }
      return 'none'
    case 'Association':
      if (!props.data.isDirected) return 'none'
      return props.data.isUmlPair || props.data.isBpmnPair ? 'arrow-open' : 'arrow-half'
    default:
      return 'arrow-open'
  }
})

const sourceEndText = computed(() => {
  const parts: string[] = []
  if (props.data.sourceRole?.trim()) parts.push(props.data.sourceRole.trim())
  if (props.data.sourceMultiplicity?.trim()) parts.push(props.data.sourceMultiplicity.trim())
  return parts.join(' ')
})

const targetEndText = computed(() => {
  const parts: string[] = []
  if (props.data.targetRole?.trim()) parts.push(props.data.targetRole.trim())
  if (props.data.targetMultiplicity?.trim()) parts.push(props.data.targetMultiplicity.trim())
  return parts.join(' ')
})

const safeId = computed(() => props.id.replace(/[^a-zA-Z0-9_-]/g, '_'))
const startMarkerId = computed(() => `ea-ms-${safeId.value}`)
const endMarkerId = computed(() => `ea-me-${safeId.value}`)

const resolvedMarkerStart = computed(() =>
  startMarkerKind.value !== 'none' ? `url(#${startMarkerId.value})` : undefined,
)
const resolvedMarkerEnd = computed(() =>
  endMarkerKind.value !== 'none' ? `url(#${endMarkerId.value})` : undefined,
)

function cleanupDrag() {
  if (activeCleanup) {
    activeCleanup()
    activeCleanup = null
  }
  draggingWaypointIndex.value = null
}

onBeforeUnmount(() => {
  cleanupDrag()
  workspace.stopDraggingEdge(props.id)
})

async function commitWaypoints(nextWaypoints: EdgeWaypointDto[]) {
  try {
    await workspace.updateViewEdge(props.data.viewId, props.id, {
      waypoints: nextWaypoints,
    })
  } catch (err) {
    toast.error(err instanceof Error ? err.message : 'Verlauf der Beziehung konnte nicht gespeichert werden.')
  } finally {
    draftWaypoints.value = null
  }
}

function beginWaypointDrag(
  event: PointerEvent,
  initialWaypoints: EdgeWaypointDto[],
  targetIdx: number,
  alwaysCommit: boolean,
) {
  if (event.button !== 0) return
  event.stopPropagation()
  event.preventDefault()

  cleanupDrag()
  workspace.selectEdge(props.id)
  workspace.startDraggingEdge(props.id)

  const working = initialWaypoints.map((wp) => ({ x: wp.x, y: wp.y }))
  draftWaypoints.value = working
  draggingWaypointIndex.value = targetIdx

  const startClientX = event.clientX
  const startClientY = event.clientY
  let moved = false

  const onPointerMove = (moveEvent: PointerEvent) => {
    const dist = Math.hypot(moveEvent.clientX - startClientX, moveEvent.clientY - startClientY)
    if (dist > 2) moved = true

    const flowPt = screenToFlowCoordinate({
      x: moveEvent.clientX,
      y: moveEvent.clientY,
    })

    // Sequence messages slide cleanly up/down along the lifeline stems as a single Y anchor
    if (props.data.isSequenceMessage) {
      const snappedY = snapToGrid(flowPt.y, 10)
      const midX = Math.round((geometry.value.startPoint.x + geometry.value.endPoint.x) / 2)
      draftWaypoints.value = [{ x: midX, y: snappedY }]
      return
    }

    const snapped = {
      x: snapToGrid(flowPt.x, 10),
      y: snapToGrid(flowPt.y, 10),
    }

    // Orthogonal snapping to adjacent control points (hold Alt for free angles)
    if (!moveEvent.altKey) {
      const currentList = draftWaypoints.value ?? working
      const prevPt = targetIdx === 0 ? geometry.value.startPoint : currentList[targetIdx - 1]
      const nextPt =
        targetIdx === currentList.length - 1 ? geometry.value.endPoint : currentList[targetIdx + 1]
      const SNAP_THRESH = 12
      if (prevPt && Math.abs(snapped.x - prevPt.x) <= SNAP_THRESH) {
        snapped.x = Math.round(prevPt.x)
      } else if (nextPt && Math.abs(snapped.x - nextPt.x) <= SNAP_THRESH) {
        snapped.x = Math.round(nextPt.x)
      }
      if (prevPt && Math.abs(snapped.y - prevPt.y) <= SNAP_THRESH) {
        snapped.y = Math.round(prevPt.y)
      } else if (nextPt && Math.abs(snapped.y - nextPt.y) <= SNAP_THRESH) {
        snapped.y = Math.round(nextPt.y)
      }
    }

    const next = (draftWaypoints.value ?? working).map((wp, idx) =>
      idx === targetIdx ? snapped : wp,
    )
    draftWaypoints.value = next
  }

  const onPointerUp = () => {
    cleanupDrag()
    const finalPoints = draftWaypoints.value
    if (finalPoints && (moved || alwaysCommit)) {
      void commitWaypoints(finalPoints)
    } else {
      draftWaypoints.value = null
      workspace.stopDraggingEdge(props.id)
    }
  }

  window.addEventListener('pointermove', onPointerMove)
  window.addEventListener('pointerup', onPointerUp, { once: true })
  window.addEventListener('pointercancel', onPointerUp, { once: true })

  activeCleanup = () => {
    window.removeEventListener('pointermove', onPointerMove)
    window.removeEventListener('pointerup', onPointerUp)
    window.removeEventListener('pointercancel', onPointerUp)
  }
}

function onExistingWaypointPointerDown(event: PointerEvent, index: number) {
  beginWaypointDrag(event, activeWaypoints.value, index, false)
}

function onGhostHandlePointerDown(
  event: PointerEvent,
  ghost: { x: number; y: number; insertIndex: number },
) {
  if (props.data.isSequenceMessage) {
    const inserted = { x: Math.round(ghost.x), y: snapToGrid(ghost.y, 10) }
    beginWaypointDrag(event, [inserted], 0, true)
    return
  }
  const next = activeWaypoints.value.map((wp) => ({ x: wp.x, y: wp.y }))
  const inserted = { x: snapToGrid(ghost.x, 10), y: snapToGrid(ghost.y, 10) }
  next.splice(ghost.insertIndex, 0, inserted)
  beginWaypointDrag(event, next, ghost.insertIndex, true)
}

function onEdgeDoubleClick(event: MouseEvent) {
  event.stopPropagation()
  event.preventDefault()

  const flowPt = screenToFlowCoordinate({
    x: event.clientX,
    y: event.clientY,
  })
  const snapped = {
    x: snapToGrid(flowPt.x, 10),
    y: snapToGrid(flowPt.y, 10),
  }

  if (props.data.isSequenceMessage) {
    const midX = Math.round((geometry.value.startPoint.x + geometry.value.endPoint.x) / 2)
    workspace.selectEdge(props.id)
    void commitWaypoints([{ x: midX, y: snapped.y }])
    return
  }

  const current = activeWaypoints.value
  const insertIdx = findBestWaypointInsertIndex(
    geometry.value.startPoint,
    current,
    geometry.value.endPoint,
    snapped,
  )
  const next = current.map((wp) => ({ x: wp.x, y: wp.y }))
  next.splice(insertIdx, 0, snapped)

  workspace.selectEdge(props.id)
  void commitWaypoints(next)
}

function removeWaypoint(event: MouseEvent, index: number) {
  event.stopPropagation()
  event.preventDefault()

  const next = activeWaypoints.value
    .filter((_, idx) => idx !== index)
    .map((wp) => ({ x: wp.x, y: wp.y }))
  void commitWaypoints(next)
}

function onLabelClick(event: MouseEvent) {
  event.stopPropagation()
  workspace.selectEdge(props.id)
}

function onCommentBadgeClick(event: MouseEvent) {
  event.stopPropagation()
  workspace.selectEdge(props.id)
  workspace.setInspectorTab('comments')
}
</script>

<template>
  <g
    class="ea-edge-group"
    :class="{ 'is-impact-edge': isImpactEdge, 'is-impact-dimmed': isImpactDimmed }"
  >
    <!-- ArchiMate 3.2 SVG Marker Definitions -->
    <defs>
      <!-- Start markers -->
      <marker
        v-if="startMarkerKind === 'diamond-filled'"
        :id="startMarkerId"
        viewBox="0 0 16 10"
        markerWidth="16"
        markerHeight="10"
        refX="1"
        refY="5"
        orient="auto"
        markerUnits="userSpaceOnUse"
      >
        <polygon
          points="1,5 8,1 15,5 8,9"
          :fill="effectiveStrokeColor"
          :stroke="effectiveStrokeColor"
          stroke-width="1.2"
        />
      </marker>

      <marker
        v-else-if="startMarkerKind === 'diamond-hollow'"
        :id="startMarkerId"
        viewBox="0 0 16 10"
        markerWidth="16"
        markerHeight="10"
        refX="1"
        refY="5"
        orient="auto"
        markerUnits="userSpaceOnUse"
      >
        <polygon
          points="1,5 8,1 15,5 8,9"
          fill="#ffffff"
          :stroke="effectiveStrokeColor"
          stroke-width="1.6"
          stroke-linejoin="round"
        />
      </marker>

      <marker
        v-else-if="startMarkerKind === 'circle-filled'"
        :id="startMarkerId"
        viewBox="0 0 10 10"
        markerWidth="10"
        markerHeight="10"
        refX="3.5"
        refY="5"
        orient="auto"
        markerUnits="userSpaceOnUse"
      >
        <circle cx="4" cy="5" r="3" :fill="effectiveStrokeColor" />
      </marker>

      <marker
        v-else-if="startMarkerKind === 'circle-hollow'"
        :id="startMarkerId"
        viewBox="0 0 12 12"
        markerWidth="12"
        markerHeight="12"
        refX="4"
        refY="6"
        orient="auto"
        markerUnits="userSpaceOnUse"
      >
        <circle cx="5" cy="6" r="3.6" fill="#ffffff" :stroke="effectiveStrokeColor" stroke-width="1.6" />
      </marker>

      <marker
        v-else-if="startMarkerKind === 'slash'"
        :id="startMarkerId"
        viewBox="0 0 16 14"
        markerWidth="16"
        markerHeight="14"
        refX="1"
        refY="7"
        orient="auto"
        markerUnits="userSpaceOnUse"
      >
        <line
          x1="7"
          y1="12"
          x2="13"
          y2="2"
          :stroke="effectiveStrokeColor"
          stroke-width="2"
          stroke-linecap="round"
        />
      </marker>

      <marker
        v-else-if="startMarkerKind === 'arrow-open-start'"
        :id="startMarkerId"
        viewBox="0 0 12 10"
        markerWidth="12"
        markerHeight="10"
        refX="1"
        refY="5"
        orient="auto"
        markerUnits="userSpaceOnUse"
      >
        <polyline
          points="10,1.5 1,5 10,8.5"
          fill="none"
          :stroke="effectiveStrokeColor"
          stroke-width="1.6"
          stroke-linecap="round"
          stroke-linejoin="round"
        />
      </marker>

      <!-- End markers -->
      <marker
        v-if="endMarkerKind === 'arrow-filled'"
        :id="endMarkerId"
        viewBox="0 0 12 10"
        markerWidth="12"
        markerHeight="10"
        refX="11"
        refY="5"
        orient="auto"
        markerUnits="userSpaceOnUse"
      >
        <polygon points="1,1.2 11,5 1,8.8" :fill="effectiveStrokeColor" />
      </marker>

      <marker
        v-else-if="endMarkerKind === 'arrow-hollow'"
        :id="endMarkerId"
        viewBox="0 0 13 12"
        markerWidth="13"
        markerHeight="12"
        refX="12"
        refY="6"
        orient="auto"
        markerUnits="userSpaceOnUse"
      >
        <polygon
          points="1,1 12,6 1,11"
          fill="#ffffff"
          :stroke="effectiveStrokeColor"
          stroke-width="1.6"
          stroke-linejoin="round"
        />
      </marker>

      <marker
        v-else-if="endMarkerKind === 'arrow-open'"
        :id="endMarkerId"
        viewBox="0 0 12 10"
        markerWidth="12"
        markerHeight="10"
        refX="11"
        refY="5"
        orient="auto"
        markerUnits="userSpaceOnUse"
      >
        <polyline
          points="2,1.5 11,5 2,8.5"
          fill="none"
          :stroke="effectiveStrokeColor"
          stroke-width="1.6"
          stroke-linecap="round"
          stroke-linejoin="round"
        />
      </marker>

      <marker
        v-else-if="endMarkerKind === 'arrow-half'"
        :id="endMarkerId"
        viewBox="0 0 12 10"
        markerWidth="12"
        markerHeight="10"
        refX="11"
        refY="5"
        orient="auto"
        markerUnits="userSpaceOnUse"
      >
        <polyline
          points="2,1.5 11,5"
          fill="none"
          :stroke="effectiveStrokeColor"
          stroke-width="1.8"
          stroke-linecap="round"
        />
      </marker>

      <marker
        v-else-if="endMarkerKind === 'arrow-destroy'"
        :id="endMarkerId"
        viewBox="0 0 18 14"
        markerWidth="18"
        markerHeight="14"
        refX="16"
        refY="7"
        orient="auto"
        markerUnits="userSpaceOnUse"
      >
        <polygon points="1,3.2 9,7 1,10.8" :fill="effectiveStrokeColor" />
        <line
          x1="10.5"
          y1="2.2"
          x2="16.5"
          y2="11.8"
          :stroke="effectiveStrokeColor"
          stroke-width="2"
          stroke-linecap="round"
        />
        <line
          x1="16.5"
          y1="2.2"
          x2="10.5"
          y2="11.8"
          :stroke="effectiveStrokeColor"
          stroke-width="2"
          stroke-linecap="round"
        />
      </marker>
    </defs>

    <path
      v-if="data.isViewpointDeviation"
      :d="geometry.path"
      class="ea-edge-viewpoint-deviation"
      fill="none"
      stroke="var(--warning)"
      stroke-width="8"
      opacity="0.45"
      pointer-events="none"
    />

    <!-- Wide invisible hit-area for easy selection and double-click waypoint insertion -->
    <path
      ref="interactionPath"
      :d="geometry.path"
      fill="none"
      stroke="transparent"
      :stroke-width="18"
      class="vue-flow__edge-interaction"
      @dblclick="onEdgeDoubleClick"
    >
      <title>{{ data.tooltip }}</title>
    </path>

    <!-- Subtle white crossing halo creates crisp visual separation wherever edges intersect -->
    <path
      :d="geometry.path"
      fill="none"
      stroke="#ffffff"
      :stroke-width="isSelected ? 6.4 : 5"
      stroke-linecap="butt"
      stroke-linejoin="round"
      stroke-opacity="0.88"
      class="ea-edge-halo"
    />

    <!-- Visible edge line with authentic ArchiMate 3.2 / UML 2.5.1 / BPMN 2.0.2 markers -->
    <path
      :id="id"
      :d="geometry.path"
      fill="none"
      class="vue-flow__edge-path"
      :style="effectivePathStyle"
      :marker-start="resolvedMarkerStart"
      :marker-end="resolvedMarkerEnd"
      @dblclick="onEdgeDoubleClick"
    >
      <title>{{ data.tooltip }}</title>
    </path>

    <!-- Interactive endpoint & waypoint handles (visible when selected) -->
    <template v-if="isSelected">
      <!-- Visual center dots aligned with Vue Flow's EdgeAnchor grab zones -->
      <g v-if="workspace.canEdit && !data.isSequenceMessage" class="ea-endpoint-dot-group">
        <circle
          :cx="sourceUpdaterCenter.x"
          :cy="sourceUpdaterCenter.y"
          r="5"
          class="ea-endpoint-dot"
        />
        <circle
          :cx="targetUpdaterCenter.x"
          :cy="targetUpdaterCenter.y"
          r="5"
          class="ea-endpoint-dot"
        />
      </g>

      <g
        v-for="(ghost, gIdx) in geometry.ghostHandles"
        :key="`ghost-${gIdx}`"
        class="ea-waypoint-ghost nopan nodrag"
        :transform="`translate(${ghost.x}, ${ghost.y})`"
        @pointerdown="onGhostHandlePointerDown($event, ghost)"
      >
        <circle r="13" fill="transparent" />
        <circle r="7.5" class="ea-waypoint-ghost-circle" />
        <line x1="-3" y1="0" x2="3" y2="0" class="ea-waypoint-ghost-plus" />
        <line x1="0" y1="-3" x2="0" y2="3" class="ea-waypoint-ghost-plus" />
        <title>
          {{
            data.isSequenceMessage
              ? 'Vertikal ziehen, um die zeitliche Position der Nachricht anzupassen'
              : 'Klicken oder ziehen, um einen Knickpunkt einzufügen (Alt für freie Winkel)'
          }}
        </title>
      </g>

      <g
        v-for="(wp, idx) in visibleWaypoints"
        :key="`wp-${idx}`"
        class="ea-waypoint-handle nopan nodrag"
        :class="{ dragging: draggingWaypointIndex === idx }"
        :transform="`translate(${wp.x}, ${wp.y})`"
        @pointerdown="onExistingWaypointPointerDown($event, idx)"
        @dblclick="removeWaypoint($event, idx)"
        @contextmenu="removeWaypoint($event, idx)"
      >
        <circle r="13" fill="transparent" />
        <circle r="6.5" class="ea-waypoint-circle" :style="{ stroke: data.strokeColor }" />
        <title>
          {{
            data.isSequenceMessage
              ? 'Vertikal ziehen · Doppelklick zum Zurücksetzen auf automatische Reihenfolge'
              : 'Ziehen zum Verschieben (rastet orthogonal ein, Alt für freie Winkel) · Doppelklick oder Rechtsklick zum Entfernen'
          }}
        </title>
      </g>
    </template>
  </g>

  <EdgeLabelRenderer>
    <div
      v-if="label || (workspace.canComment && openCommentCount > 0)"
      class="ea-edge-label-stack nodrag nopan"
      :class="{ selected: isSelected }"
      :style="{
        transform: `translate(-50%, -50%) translate(${geometry.labelX}px, ${labelY}px)`,
      }"
    >
      <div
        v-if="label"
        class="ea-edge-label"
        :class="{ selected: isSelected, 'is-sequence': data.isSequenceMessage }"
        :title="data.tooltip"
        :style="{
          color: data.strokeColor,
          borderColor: isSelected
            ? data.strokeColor
            : data.isSequenceMessage
              ? 'rgba(203, 213, 225, 0.55)'
              : 'rgba(203, 213, 225, 0.9)',
        }"
        @click="onLabelClick"
        @dblclick="onEdgeDoubleClick"
      >
        {{ label }}
      </div>
      <button
        v-if="workspace.canComment && openCommentCount > 0"
        type="button"
        class="ea-edge-comment-pill comment-badge-export-hide"
        :title="`${openCommentCount} offene${openCommentCount === 1 ? 'r Kommentar' : ' Kommentare'} zu dieser Beziehung`"
        @click="onCommentBadgeClick"
      >
        <MessageSquare :size="10" />
        <span>{{ openCommentCount }}</span>
      </button>
    </div>

    <div
      v-if="sourceEndText"
      class="ea-edge-end-label nodrag nopan"
      :class="{ selected: isSelected }"
      :title="`Quelle: ${sourceEndText}`"
      :style="{
        transform: `translate(-50%, -50%) translate(${geometry.sourceEndLabel.x}px, ${geometry.sourceEndLabel.y}px)`,
        color: data.strokeColor,
      }"
      @click="onLabelClick"
    >
      {{ sourceEndText }}
    </div>

    <div
      v-if="targetEndText"
      class="ea-edge-end-label nodrag nopan"
      :class="{ selected: isSelected }"
      :title="`Ziel: ${targetEndText}`"
      :style="{
        transform: `translate(-50%, -50%) translate(${geometry.targetEndLabel.x}px, ${geometry.targetEndLabel.y}px)`,
        color: data.strokeColor,
      }"
      @click="onLabelClick"
    >
      {{ targetEndText }}
    </div>
  </EdgeLabelRenderer>
</template>

<style scoped>
.ea-edge-label-stack {
  position: absolute;
  z-index: 1;
  pointer-events: none;
  display: inline-flex;
  align-items: center;
  gap: 4px;
}

.ea-edge-label-stack.selected {
  z-index: 20;
}

.ea-edge-label {
  pointer-events: all;
  cursor: pointer;
  padding: 2px 6px;
  border-radius: 4px;
  border: 1px solid rgba(203, 213, 225, 0.9);
  background: rgba(255, 255, 255, 0.97);
  font-size: 11px;
  font-weight: 600;
  line-height: 1.25;
  white-space: nowrap;
  box-shadow: 0 1px 2px rgba(15, 23, 42, 0.06);
  transition: box-shadow 0.12s ease, transform 0.04s linear;
  user-select: none;
}

.ea-edge-halo {
  pointer-events: none;
}

.ea-edge-label.is-sequence {
  background: rgba(255, 255, 255, 0.92);
  padding: 1px 6px;
  font-size: 11px;
  box-shadow: none;
}

.ea-edge-label.selected {
  box-shadow: 0 0 0 2px var(--accent-ring), 0 2px 6px rgba(24, 28, 32, 0.12);
}

.ea-edge-comment-pill {
  pointer-events: all;
  display: inline-flex;
  align-items: center;
  gap: 3px;
  padding: 2px 6px;
  border-radius: 999px;
  border: 1.5px solid #ffffff;
  background: #f59e0b;
  color: #ffffff;
  font-size: 10px;
  font-weight: 700;
  line-height: 1;
  box-shadow: 0 1px 4px rgba(15, 23, 42, 0.2);
  cursor: pointer;
  user-select: none;
  transition: transform 0.12s ease, background 0.12s ease;
}

.ea-edge-comment-pill:hover {
  background: #d97706;
  transform: scale(1.06);
}

.ea-edge-end-label {
  position: absolute;
  z-index: 1;
  pointer-events: all;
  cursor: pointer;
  padding: 1px 5px;
  border-radius: 3px;
  border: 1px solid rgba(203, 213, 225, 0.78);
  background: rgba(255, 255, 255, 0.95);
  font-family: var(--font-mono);
  font-size: 10px;
  font-weight: 600;
  line-height: 1.2;
  white-space: nowrap;
  user-select: none;
}

.ea-edge-end-label.selected {
  border-color: currentColor;
  z-index: 20;
}

.ea-endpoint-dot-group {
  pointer-events: none;
}

.ea-endpoint-dot {
  fill: #ffffff;
  stroke: var(--accent);
  stroke-width: 2;
}

.ea-waypoint-handle {
  cursor: grab;
  pointer-events: all;
}

.ea-waypoint-handle.dragging {
  cursor: grabbing;
}

.ea-waypoint-circle {
  fill: #ffffff;
  stroke-width: 2.2;
  transition: r 0.1s ease, fill 0.1s ease;
}

.ea-waypoint-handle:hover .ea-waypoint-circle,
.ea-waypoint-handle.dragging .ea-waypoint-circle {
  fill: var(--accent-soft);
  r: 7.5;
}

.ea-waypoint-ghost {
  cursor: copy;
  pointer-events: all;
  opacity: 0.65;
  transition: opacity 0.12s ease;
}

.ea-waypoint-ghost:hover {
  opacity: 1;
}

.ea-waypoint-ghost-circle {
  fill: #ffffff;
  stroke: var(--accent);
  stroke-width: 1.4;
  stroke-dasharray: 2 1.5;
}

.ea-waypoint-ghost-plus {
  stroke: var(--accent);
  stroke-width: 1.5;
  stroke-linecap: round;
}

.ea-edge-group.is-impact-dimmed {
  opacity: 0.16;
  transition: opacity 0.16s ease;
}

.ea-edge-group.is-impact-edge .vue-flow__edge-path {
  filter: drop-shadow(0 0 3px rgba(220, 38, 38, 0.35));
}
</style>
