import type { DiagramViewDto } from '@/types/models'

export const VIEW_LOADING_NODE_THRESHOLD = 15
export const VIEW_LOADING_EDGE_THRESHOLD = 20
export const VIEW_UNMOUNT_NODE_THRESHOLD = 40
export const VIEW_UNMOUNT_EDGE_THRESHOLD = 50

export function isHeavyView(
  view: Pick<DiagramViewDto, 'nodes' | 'edges'> | null | undefined,
): boolean {
  if (!view) return false
  return (
    view.nodes.length >= VIEW_LOADING_NODE_THRESHOLD ||
    view.edges.length >= VIEW_LOADING_EDGE_THRESHOLD
  )
}

export function shouldDeferViewSwitch(
  targetView: Pick<DiagramViewDto, 'nodes' | 'edges'> | null | undefined,
  currentView: Pick<DiagramViewDto, 'nodes' | 'edges'> | null | undefined,
): boolean {
  if (isHeavyView(targetView)) return true
  if (!currentView) return false
  return (
    currentView.nodes.length >= VIEW_UNMOUNT_NODE_THRESHOLD ||
    currentView.edges.length >= VIEW_UNMOUNT_EDGE_THRESHOLD
  )
}

export function canYieldToPaint(): boolean {
  return typeof window !== 'undefined' && typeof window.requestAnimationFrame === 'function'
}

/**
 * Waits for two animation frames so the browser commits and paints the loading UI
 * to the compositor before heavy synchronous rendering work begins.
 */
export function waitForNextPaint(): Promise<void> {
  if (!canYieldToPaint()) return Promise.resolve()
  return new Promise((resolve) => {
    window.requestAnimationFrame(() => {
      window.requestAnimationFrame(() => resolve())
    })
  })
}
