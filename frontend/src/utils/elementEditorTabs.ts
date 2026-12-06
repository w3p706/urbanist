import type { ElementType } from '@/types/models'
import {
  APPLICATION_DETAIL_TABS,
  APPLICATION_DETAIL_TAB_LABELS,
  type ApplicationDetailTab,
} from '@/utils/portfolioRoutes'

/**
 * Tabs of the element editor popup (radial menu "Bearbeiten"). The popup is context sensitive: every element gets the
 * general properties, element types with a portfolio get their portfolio tabs on top. New portfolios (e.g. a capability
 * portfolio) register another provider here and a matching panel in ElementEditorModal.
 */
export type ElementEditorPanel = 'properties' | 'application'

export interface ElementEditorTab {
  /** Stable id, also used to request a tab from outside (e.g. `application:data`). */
  id: string
  label: string
  panel: ElementEditorPanel
  /** Sub-tab of the panel, e.g. the tab of the application detail page. */
  panelTab?: ApplicationDetailTab
}

export interface ElementEditorContext {
  elementType: ElementType
  /** The element is part of the application portfolio of the workspace. */
  hasApplicationPortfolioItem: boolean
}

type TabProvider = (ctx: ElementEditorContext) => ElementEditorTab[]

export const ELEMENT_EDITOR_TAB_PROVIDERS: readonly TabProvider[] = [
  () => [{ id: 'properties', label: 'Eigenschaften', panel: 'properties' }],
  (ctx) =>
    ctx.elementType === 'ArchiMate_ApplicationComponent' && ctx.hasApplicationPortfolioItem
      ? APPLICATION_DETAIL_TABS.map((tab) => ({
          id: `application:${tab}`,
          label: APPLICATION_DETAIL_TAB_LABELS[tab],
          panel: 'application' as const,
          panelTab: tab,
        }))
      : [],
]

export function resolveElementEditorTabs(ctx: ElementEditorContext): ElementEditorTab[] {
  return ELEMENT_EDITOR_TAB_PROVIDERS.flatMap((provider) => provider(ctx))
}

/** The requested tab if the element has it, otherwise the first one. */
export function resolveInitialEditorTab(tabs: readonly ElementEditorTab[], requested?: string | null): string {
  if (requested && tabs.some((t) => t.id === requested)) return requested
  return tabs[0]?.id ?? 'properties'
}
