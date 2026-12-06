import type { ElementType } from '@/types/models'
import {
  APPLICATION_DETAIL_TABS,
  APPLICATION_DETAIL_TAB_LABELS,
  CAPABILITY_DETAIL_TABS,
  CAPABILITY_DETAIL_TAB_LABELS,
  type ApplicationDetailTab,
  type CapabilityDetailTab,
} from '@/utils/portfolioRoutes'

export type ElementEditorPanel = 'properties' | 'application' | 'capability'

export interface ElementEditorTab {
  id: string
  label: string
  panel: ElementEditorPanel
  panelTab?: ApplicationDetailTab | CapabilityDetailTab
}

export interface ElementEditorContext {
  elementType: ElementType
  hasApplicationPortfolioItem: boolean
  hasCapabilityPortfolioItem?: boolean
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
  (ctx) =>
    ctx.elementType === 'ArchiMate_Capability' && ctx.hasCapabilityPortfolioItem
      ? CAPABILITY_DETAIL_TABS.map((tab) => ({
          id: `capability:${tab}`,
          label: CAPABILITY_DETAIL_TAB_LABELS[tab],
          panel: 'capability' as const,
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
