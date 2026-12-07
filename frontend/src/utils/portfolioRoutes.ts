import type { RouteLocationNormalized, RouteLocationRaw } from 'vue-router'
import { mapLegacyDetailTab, type ElementDetailTabId } from '@/utils/elementDetailTabs'

/**
 * Routes of the area "Portfolio" (REQ-IA-08 PF-01, PF-40). Pure helpers so that the redirect of old links and the
 * route names can be tested without a DOM.
 */
export type PortfolioSubpage = 'overview' | 'capabilities' | 'applications' | 'technologies' | 'data'

export const PORTFOLIO_SUBPAGES: readonly PortfolioSubpage[] = [
  'overview',
  'capabilities',
  'applications',
  'technologies',
  'data',
]

export const PORTFOLIO_SUBPAGE_LABELS: Record<PortfolioSubpage, string> = {
  overview: 'Übersicht',
  capabilities: 'Capabilities',
  applications: 'Applikationen',
  technologies: 'Technologien',
  data: 'Daten',
}

/**
 * Tabs of all detail pages (`…/applications/:elementId/:tab?` and the same for technologies, capabilities, data):
 * the tabs of the element detail view (Steckbrief). Links with the old per-kind tabs (`scores`, `data`, `standard`,
 * `usage`, `lineage`, `compliance` …) are redirected to the new ids, see {@link detailTabRedirect}.
 */
export type { ElementDetailTabId }

export const PORTFOLIO_ROUTE_NAMES = {
  base: 'project-portfolio',
  overview: 'project-portfolio-overview',
  capabilities: 'project-portfolio-capabilities',
  capability: 'project-portfolio-capability',
  applications: 'project-portfolio-applications',
  application: 'project-portfolio-application',
  technologies: 'project-portfolio-technologies',
  technology: 'project-portfolio-technology',
  data: 'project-portfolio-data',
  dataObject: 'project-portfolio-data-object',
} as const

const PORTFOLIO_ROUTE_NAME_SET = new Set<string>(Object.values(PORTFOLIO_ROUTE_NAMES))

export function isPortfolioRouteName(name: unknown): boolean {
  return typeof name === 'string' && PORTFOLIO_ROUTE_NAME_SET.has(name)
}

/** The tab ids a detail link may carry: the new ids, or `null` for the first tab of the element. */
export function resolveDetailTabParam(value: unknown): ElementDetailTabId | null {
  return typeof value === 'string' ? mapLegacyDetailTab(value) : null
}

/**
 * Old detail links (`…/applications/<id>/scores`, `…/technologies/<id>/standard`, `…/data/<id>/compliance` …) keep
 * working: the old `:tab` is mapped to the new tab id. Returns `undefined` if the link needs no redirect, otherwise the
 * tab to redirect to (`null` = drop the unknown tab).
 */
export function detailTabRedirect(tabParam: unknown): ElementDetailTabId | null | undefined {
  if (typeof tabParam !== 'string' || tabParam === '') return undefined
  const mapped = mapLegacyDetailTab(tabParam)
  return mapped === tabParam ? undefined : mapped
}

export function subpageRouteName(sub: PortfolioSubpage): string {
  return PORTFOLIO_ROUTE_NAMES[sub]
}

/** Sub page the route belongs to (the detail pages belong to their list). */
export function portfolioSubpageOfRoute(name: unknown): PortfolioSubpage | null {
  switch (name) {
    case PORTFOLIO_ROUTE_NAMES.overview:
      return 'overview'
    case PORTFOLIO_ROUTE_NAMES.capabilities:
    case PORTFOLIO_ROUTE_NAMES.capability:
      return 'capabilities'
    case PORTFOLIO_ROUTE_NAMES.applications:
    case PORTFOLIO_ROUTE_NAMES.application:
      return 'applications'
    case PORTFOLIO_ROUTE_NAMES.technologies:
    case PORTFOLIO_ROUTE_NAMES.technology:
      return 'technologies'
    case PORTFOLIO_ROUTE_NAMES.data:
    case PORTFOLIO_ROUTE_NAMES.dataObject:
      return 'data'
    default:
      return null
  }
}

export function isPortfolioDetailRoute(name: unknown): boolean {
  return (
    name === PORTFOLIO_ROUTE_NAMES.application ||
    name === PORTFOLIO_ROUTE_NAMES.technology ||
    name === PORTFOLIO_ROUTE_NAMES.capability ||
    name === PORTFOLIO_ROUTE_NAMES.dataObject
  )
}

type Query = Record<string, string | null | undefined | Array<string | null>>

function first(value: string | null | undefined | Array<string | null>): string | undefined {
  if (Array.isArray(value)) return value[0] ?? undefined
  return value ?? undefined
}

const LEGACY_KEYS = ['section', 'list', 'missing'] as const

export function hasLegacyPortfolioQuery(query: Query): boolean {
  return LEGACY_KEYS.some((k) => query[k] !== undefined)
}

export interface LegacyPortfolioTarget {
  sub: PortfolioSubpage
  query: Record<string, string>
}

/**
 * Old links (`?section=stewardship&list=technologies&missing=1`, digest e-mails, bookmarks) are rewritten once to the new
 * sub pages (PF-01). `section=assessment` (or only `missing`) maps to the overview resp. the application list; query
 * parameters that are not part of the old scheme (`elementId`, `open`, `tab`, filters) are kept.
 */
export function legacyPortfolioTarget(query: Query): LegacyPortfolioTarget {
  const section = first(query.section)
  const list = first(query.list)
  const missingRaw = first(query.missing)
  const missing = missingRaw === '1' || missingRaw === 'true'

  let sub: PortfolioSubpage
  if (section === 'stewardship') sub = list === 'technologies' ? 'technologies' : 'applications'
  else if (section === 'assessment') sub = 'overview'
  else if (list === 'technologies') sub = 'technologies'
  else if (list === 'applications' || missing) sub = 'applications'
  else sub = 'overview'

  const next: Record<string, string> = {}
  for (const [key, raw] of Object.entries(query)) {
    if ((LEGACY_KEYS as readonly string[]).includes(key)) continue
    const value = first(raw)
    if (value !== undefined) next[key] = value
  }
  if (missing) next.missing = '1'
  return { sub, query: next }
}

/**
 * Redirect of `…/portfolio` (PF-01): to the overview, or – for an old link – to the sub page it stood for.
 */
export function portfolioBaseRedirect(to: Pick<RouteLocationNormalized, 'params' | 'query'>): RouteLocationRaw {
  const params = { projectId: String(to.params.projectId ?? '') }
  if (hasLegacyPortfolioQuery(to.query as Query)) {
    const target = legacyPortfolioTarget(to.query as Query)
    return { name: subpageRouteName(target.sub), params, query: target.query }
  }
  return { name: PORTFOLIO_ROUTE_NAMES.overview, params, query: to.query }
}

export function portfolioSubpageLocation(
  projectId: string,
  sub: PortfolioSubpage,
  query: Record<string, string> = {},
): RouteLocationRaw {
  return {
    name: subpageRouteName(sub),
    params: { projectId },
    query: Object.keys(query).length > 0 ? query : undefined,
  }
}

function detailLocation(
  name: string,
  projectId: string,
  elementId: string,
  tab: ElementDetailTabId | null,
  query: Record<string, string>,
): RouteLocationRaw {
  return {
    name,
    params: { projectId, elementId, ...(tab && tab !== 'overview' ? { tab } : {}) },
    query: Object.keys(query).length > 0 ? query : undefined,
  }
}

export function applicationDetailLocation(
  projectId: string,
  elementId: string,
  tab: ElementDetailTabId | null = null,
  query: Record<string, string> = {},
): RouteLocationRaw {
  return detailLocation(PORTFOLIO_ROUTE_NAMES.application, projectId, elementId, tab, query)
}

export function technologyDetailLocation(
  projectId: string,
  elementId: string,
  tab: ElementDetailTabId | null = null,
  query: Record<string, string> = {},
): RouteLocationRaw {
  return detailLocation(PORTFOLIO_ROUTE_NAMES.technology, projectId, elementId, tab, query)
}

export function capabilityDetailLocation(
  projectId: string,
  elementId: string,
  tab: ElementDetailTabId | null = null,
  query: Record<string, string> = {},
): RouteLocationRaw {
  return detailLocation(PORTFOLIO_ROUTE_NAMES.capability, projectId, elementId, tab, query)
}

export function dataObjectDetailLocation(
  projectId: string,
  elementId: string,
  tab: ElementDetailTabId | null = null,
  query: Record<string, string> = {},
): RouteLocationRaw {
  return detailLocation(PORTFOLIO_ROUTE_NAMES.dataObject, projectId, elementId, tab, query)
}
