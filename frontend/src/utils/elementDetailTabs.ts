import {
  ELEMENT_TYPE_META,
  isBpmnElement,
  isDataElementType,
  isTechnologyElementType,
  isUmlElement,
  type ElementType,
  type ModelElementDto,
} from '@/types/models'
import type { InspectorSectionId } from '@/utils/inspectorSectionState'

/**
 * Element-Steckbrief: the tabs of the one detail view that the element dialog (radial menu) and the portfolio detail
 * pages share. The tabs are ordered by task (what people open it for), a tab only exists if it has content for the
 * element. The registry is pure so the tab set can be tested without a DOM.
 */
export type ElementDetailTabId =
  | 'overview'
  | 'operations'
  | 'relations'
  | 'target'
  | 'assessment'
  | 'model'
  | 'history'

/** Fixed order of the tabs. */
export const ELEMENT_DETAIL_TAB_ORDER: readonly ElementDetailTabId[] = [
  'overview',
  'operations',
  'relations',
  'target',
  'assessment',
  'model',
  'history',
]

export const ELEMENT_DETAIL_TAB_LABELS: Record<ElementDetailTabId, string> = {
  overview: 'Übersicht',
  operations: 'Betrieb & Lebenszyklus',
  relations: 'Zusammenhänge',
  target: 'Zielbild',
  assessment: 'Bewertung',
  model: 'Modell',
  history: 'Historie',
}

export type ElementDetailKind = 'application' | 'capability' | 'technology' | 'data' | 'other'

/** Inner tabs of the portfolio detail pages that are embedded as panels. */
export type ApplicationPanelTab = 'scores' | 'data' | 'target' | 'history' | 'relations'
export type CapabilityPanelTab = 'assessment' | 'lineage' | 'target' | 'history'
export type TechnologyPanelTab = 'standard' | 'usage' | 'history'
export type DataPanelTab = 'lineage' | 'compliance'

export type ElementDetailPanel =
  | { kind: 'application'; tab: ApplicationPanelTab }
  | { kind: 'capability'; tab: CapabilityPanelTab }
  | { kind: 'technology'; tab: TechnologyPanelTab }
  | { kind: 'data'; tab: DataPanelTab }

export interface ElementDetailTab {
  id: ElementDetailTabId
  label: string
  /** Sections of the element properties form shown in this tab. */
  sections: InspectorSectionId[]
  /** Embedded portfolio detail page (and its inner tab) shown in this tab. */
  panel?: ElementDetailPanel
}

export interface ElementDetailContext {
  elementType: ElementType
  hasApplicationPortfolioItem: boolean
  hasCapabilityPortfolioItem?: boolean
  hasTechnologyPortfolioItem?: boolean
  hasDataPortfolioItem?: boolean
  /** The element has notation fields (UML compartments, BPMN markers, stereotype) or a catalog section. */
  hasModelSections?: boolean
}

/** Which portfolio detail page belongs to the element (none if it is not in the portfolio (yet)). */
export function resolveElementDetailKind(ctx: ElementDetailContext): ElementDetailKind {
  if (ctx.elementType === 'ArchiMate_ApplicationComponent' && ctx.hasApplicationPortfolioItem) return 'application'
  if (ctx.elementType === 'ArchiMate_Capability' && ctx.hasCapabilityPortfolioItem) return 'capability'
  if (isTechnologyElementType(ctx.elementType) && ctx.hasTechnologyPortfolioItem) return 'technology'
  if (isDataElementType(ctx.elementType) && ctx.hasDataPortfolioItem) return 'data'
  return 'other'
}

/** The "Notation" section of the properties form exists for the element (UML, BPMN, stereotype, compartments). */
export function elementHasNotationSection(
  el: Pick<ModelElementDto, 'elementType' | 'stereotype' | 'attributes' | 'operations'>,
): boolean {
  const meta = ELEMENT_TYPE_META[el.elementType]
  return (
    isBpmnElement(el.elementType) ||
    isUmlElement(el.elementType) ||
    Boolean(el.stereotype) ||
    Boolean(meta?.supportsAttributes) ||
    (el.attributes?.length ?? 0) > 0 ||
    Boolean(meta?.supportsOperations) ||
    (el.operations?.length ?? 0) > 0
  )
}

const OVERVIEW_SECTIONS: InspectorSectionId[] = ['identity', 'description', 'ownership', 'tags']

/** Labels that differ from the default for a kind of element. */
function labelFor(id: ElementDetailTabId, kind: ElementDetailKind, elementType: ElementType): string {
  if (id === 'operations' && kind === 'data') return 'Schutz & Aufbewahrung'
  if (id === 'target' && elementType === 'ArchiMate_ImplementationEvent') return 'Synchronisation'
  return ELEMENT_DETAIL_TAB_LABELS[id]
}

function tabContent(
  id: ElementDetailTabId,
  kind: ElementDetailKind,
  elementType: ElementType,
  hasModelSections: boolean,
): Pick<ElementDetailTab, 'sections' | 'panel'> | null {
  switch (id) {
    case 'overview':
      return { sections: OVERVIEW_SECTIONS }
    case 'operations':
      if (kind === 'application') return { sections: [], panel: { kind, tab: 'data' } }
      if (kind === 'technology') return { sections: [], panel: { kind, tab: 'standard' } }
      if (kind === 'data') return { sections: [], panel: { kind, tab: 'compliance' } }
      return null
    case 'relations':
      if (kind === 'application') return { sections: ['usage'], panel: { kind, tab: 'relations' } }
      if (kind === 'capability') return { sections: ['usage'], panel: { kind, tab: 'lineage' } }
      if (kind === 'technology') return { sections: ['usage'], panel: { kind, tab: 'usage' } }
      if (kind === 'data') return { sections: ['usage'], panel: { kind, tab: 'lineage' } }
      return { sections: ['usage'] }
    case 'target':
      if (kind === 'application') return { sections: [], panel: { kind, tab: 'target' } }
      if (kind === 'capability') return { sections: [], panel: { kind, tab: 'target' } }
      if (elementType === 'ArchiMate_ImplementationEvent') return { sections: ['sync'] }
      return null
    case 'assessment':
      if (kind === 'application') return { sections: [], panel: { kind, tab: 'scores' } }
      if (kind === 'capability') return { sections: [], panel: { kind, tab: 'assessment' } }
      return null
    case 'model':
      return hasModelSections ? { sections: ['notation', 'catalog'] } : null
    case 'history':
      if (kind === 'application') return { sections: [], panel: { kind, tab: 'history' } }
      if (kind === 'capability') return { sections: [], panel: { kind, tab: 'history' } }
      if (kind === 'technology') return { sections: [], panel: { kind, tab: 'history' } }
      return null
  }
}

export function resolveElementDetailTabs(ctx: ElementDetailContext): ElementDetailTab[] {
  const kind = resolveElementDetailKind(ctx)
  const tabs: ElementDetailTab[] = []
  for (const id of ELEMENT_DETAIL_TAB_ORDER) {
    const content = tabContent(id, kind, ctx.elementType, Boolean(ctx.hasModelSections))
    if (content) tabs.push({ id, label: labelFor(id, kind, ctx.elementType), ...content })
  }
  return tabs
}

/**
 * Old tab ids (dialog: `properties`, `application:data` …; portfolio routes: `scores`, `data`, `standard` …) mapped to
 * the new ones, so links and callers that still use them keep working.
 */
export function mapLegacyDetailTab(requested: string | null | undefined): ElementDetailTabId | null {
  if (!requested) return null
  if ((ELEMENT_DETAIL_TAB_ORDER as readonly string[]).includes(requested)) return requested as ElementDetailTabId
  const bare = requested.includes(':') ? requested.slice(requested.indexOf(':') + 1) : requested
  switch (bare) {
    case 'properties':
      return 'overview'
    case 'scores':
    case 'recommendation':
      return 'assessment'
    case 'metadata':
    case 'data':
    case 'standard':
    case 'compliance':
      return 'operations'
    case 'usage':
    case 'lineage':
      return 'relations'
    case 'exceptions':
      return 'target'
    case 'assessment':
      return 'assessment'
    case 'target':
      return 'target'
    case 'history':
      return 'history'
    default:
      return null
  }
}

/** The requested tab (new or legacy id) if the element has it, otherwise the first one. */
export function resolveInitialTab(
  tabs: readonly ElementDetailTab[],
  requested?: string | null,
): ElementDetailTabId {
  const mapped = mapLegacyDetailTab(requested)
  if (mapped && tabs.some((t) => t.id === mapped)) return mapped
  return tabs[0]?.id ?? 'overview'
}
