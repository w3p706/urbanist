import { computed, ref, shallowRef, watch, type Ref } from 'vue'
import type { DiagramViewDto } from '@/types/models'
import type { NodeBounds } from '@/utils/edgeRouting'

export const ROUTING_DIMENSION_TOLERANCE_PX = 2
export const ROUTING_POSITION_TOLERANCE_PX = 0.5

/**
 * Compares two node-bounds maps and ignores sub-threshold ResizeObserver jitter (< 2px)
 * so minor rounding differences never trigger a full view-wide re-route.
 */
export function hasSignificantBoundsChange(
  prev: Map<string, NodeBounds>,
  next: Map<string, NodeBounds>,
): boolean {
  if (prev.size !== next.size) return true
  for (const [id, nextB] of next.entries()) {
    const prevB = prev.get(id)
    if (!prevB) return true
    if (
      Math.abs(nextB.x - prevB.x) >= ROUTING_POSITION_TOLERANCE_PX ||
      Math.abs(nextB.y - prevB.y) >= ROUTING_POSITION_TOLERANCE_PX ||
      Math.abs(nextB.width - prevB.width) >= ROUTING_DIMENSION_TOLERANCE_PX ||
      Math.abs(nextB.height - prevB.height) >= ROUTING_DIMENSION_TOLERANCE_PX
    ) {
      return true
    }
  }
  return false
}

export interface UseCanvasEdgeRoutingOptions {
  renderedView: Ref<DiagramViewDto | null>
  liveBoundsById: Ref<Map<string, NodeBounds>>
  draggingNodeIds: Ref<Set<string>>
  exportOnly: boolean
}

/**
 * Decouples interactive Vue Flow node bounds (used for dragging, drop detection, focus, and export)
 * from the snapshot passed to the view-wide edge-routing engine:
 * - On view switch (non-export), defers edge routing until Vue Flow's ResizeObserver settle window completes.
 * - While nodes are being dragged, freezes the routing snapshot so zero view-wide A* passes run per frame.
 * - In exportOnly mode, reflects live bounds synchronously and deterministically.
 */
export function useCanvasEdgeRouting(options: UseCanvasEdgeRoutingOptions) {
  const { renderedView, liveBoundsById, draggingNodeIds, exportOnly } = options

  const settledViewId = ref<string | null>(null)
  const routingBoundsById = shallowRef<Map<string, NodeBounds>>(new Map())

  const isSettledForActiveView = computed(() => {
    const view = renderedView.value
    if (!view) return false
    return exportOnly || settledViewId.value === view.id
  })

  const effectiveRoutingBoundsById = computed<Map<string, NodeBounds>>(() =>
    exportOnly ? liveBoundsById.value : routingBoundsById.value,
  )

  function beginViewSwitch(viewId: string | null) {
    if (exportOnly) {
      settledViewId.value = viewId
      return
    }
    if (!viewId) {
      settledViewId.value = null
      routingBoundsById.value = new Map()
      return
    }
    const view = renderedView.value
    if (view && view.id === viewId && view.edges.length === 0) {
      routingBoundsById.value = new Map(liveBoundsById.value)
      settledViewId.value = viewId
      return
    }
    settledViewId.value = null
  }

  function commitViewSettle(viewId: string) {
    if (exportOnly) return
    const view = renderedView.value
    if (!view || view.id !== viewId) return
    routingBoundsById.value = new Map(liveBoundsById.value)
    settledViewId.value = viewId
  }

  watch(
    [liveBoundsById, () => draggingNodeIds.value.size],
    ([nextBounds, dragCount]) => {
      if (exportOnly) return
      const view = renderedView.value
      if (!view || settledViewId.value !== view.id) return
      if (dragCount > 0) return
      if (hasSignificantBoundsChange(routingBoundsById.value, nextBounds)) {
        routingBoundsById.value = new Map(nextBounds)
      }
    },
  )

  return {
    settledViewId,
    isSettledForActiveView,
    effectiveRoutingBoundsById,
    beginViewSwitch,
    commitViewSettle,
  }
}
