import type { InjectionKey, Ref } from 'vue'

export interface NodeMenuRequest {
  elementId: string
  nodeId: string
  /** Screen coordinates (client px) the menu centres on. */
  anchor: { x: number; y: number }
  source: 'gear' | 'contextmenu' | 'keyboard'
  /** Element to give focus back to when the menu closes. */
  returnFocus?: HTMLElement | null
}

export interface NodeActionMenuApi {
  /** ViewNode id whose menu is currently open (keeps its gear visible). */
  openNodeId: Readonly<Ref<string | null>>
  open(request: NodeMenuRequest): void
}

/** Provided by DiagramCanvas (not in export-only mode); nodes without it show no gear. */
export const NODE_ACTION_MENU_KEY: InjectionKey<NodeActionMenuApi> = Symbol('nodeActionMenu')
