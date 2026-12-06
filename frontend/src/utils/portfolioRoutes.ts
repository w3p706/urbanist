import type { RouteLocationNormalized, RouteLocationRaw } from 'vue-router'

/**
 * Routes of the area "Portfolio" (REQ-IA-08 PF-01, PF-40). Pure helpers so that the redirect of old links and the
 * route names can be tested without a DOM.
 */
export type PortfolioSubpage = 'overview' | 'capabilities' | 'applications' | 'technologies'

export const PORTFOLIO_SUBPAGES: readonly PortfolioSubpage[] = [
  'overview',
  'capabilities',
  'applications',
  'technologies',
]

export const PORTFOLIO_SUBPAGE_LABELS: Record<PortfolioSubpage, string> = {
  overview: 'Übersicht',
  capabilities: 'Capabilities',
  applications: 'Applikationen',
  technologies: 'Technologien',
}

/** Tabs of the detail page of an application (`…/applications/:elementId/:tab?`). */
export type ApplicationDetailTab = 'scores' | 'data' | 'target' | 'history'
export const APPLICATION_DETAIL_TABS: readonly ApplicationDetailTab[] = ['scores', 'data', 'target', 'history']

export const APPLICATION_DETAIL_TAB_LABELS: Record<ApplicationDetailTab, string> = {
  scores: 'Bewertung',
  data: 'Daten & Lebenszyklus',
  target: 'Zielbild & Ausnahmen',
  history: 'Historie',
}

/** Tabs of the detail page of a technology. */
export type TechnologyDetailTab = 'standard' | 'usage' | 'history'
export const TECHNOLOGY_DETAIL_TABS: readonly TechnologyDetailTab[] = ['standard', 'usage', 'history']
export const TECHNOLOGY_DETAIL_TAB_LABELS: Record<TechnologyDetailTab, string> = {
  standard: 'Standard & Lebenszyklus',
  usage: 'Verwendung',
  history: 'Historie',
}

/** Tabs of the detail page of a capability (`…/capabilities/:elementId/:tab?`). */
export type CapabilityDetailTab = 'assessment' | 'lineage' | 'target' | 'history'
export const CAPABILITY_DETAIL_TABS: readonly CapabilityDetailTab[] = ['assessment', 'lineage', 'target', 'history']
export const CAPABILITY_DETAIL_TAB_LABELS: Record<CapabilityDetailTab, string> = {
  assessment: 'Bewertung & Reifegrad',
  lineage: 'Wirkungskette',
  target: 'Zielbild & Steuerung',
  history: 'Historie',
}

export const PORTFOLIO_ROUTE_NAMES = {
  base: 'project-portfolio',
  overview: 'project-portfolio-overview',
  capabilities: 'project-portfolio-capabilities',
  capability: 'project-portfolio-capability',
  applications: 'project-portfolio-applications',
  application: 'project-portfolio-application',
  technologies: 'project-portfolio-technologies',
  technology: 'project-portfolio-technology',
} as const

const PORTFOLIO_ROUTE_NAME_SET = new Set<string>(Object.values(PORTFOLIO_ROUTE_NAMES))

export function isPortfolioRouteName(name: unknown): boolean {
  return typeof name === 'string' && PORTFOLIO_ROUTE_NAME_SET.has(name)
}

export function resolveApplicationDetailTab(value: unknown): ApplicationDetailTab {
  return APPLICATION_DETAIL_TABS.includes(value as ApplicationDetailTab) ? (value as ApplicationDetailTab) : 'scores'
}

export function resolveTechnologyDetailTab(value: unknown): TechnologyDetailTab {
  return TECHNOLOGY_DETAIL_TABS.includes(value as TechnologyDetailTab) ? (value as TechnologyDetailTab) : 'standard'
}

export function resolveCapabilityDetailTab(value: unknown): CapabilityDetailTab {
  return CAPABILITY_DETAIL_TABS.includes(value as CapabilityDetailTab) ? (value as CapabilityDetailTab) : 'assessment'
}

/** Maps the tabs of the old dialog (`PortfolioAssessmentModal`) to the tabs of the detail page. */
export function mapLegacyAssessmentTab(tab: unknown): ApplicationDetailTab {
  switch (tab) {
    case 'scores':
    case 'recommendation':
      return 'scores'
    case 'metadata':
      return 'data'
    case 'exceptions':
      return 'target'
    case 'history':
      return 'history'
    default:
      return resolveApplicationDetailTab(tab)
  }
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
    default:
      return null
  }
}

export function isPortfolioDetailRoute(name: unknown): boolean {
  return (
    name === PORTFOLIO_ROUTE_NAMES.application ||
    name === PORTFOLIO_ROUTE_NAMES.technology ||
    name === PORTFOLIO_ROUTE_NAMES.capability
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

export function applicationDetailLocation(
  projectId: string,
  elementId: string,
  tab: ApplicationDetailTab | null = null,
  query: Record<string, string> = {},
): RouteLocationRaw {
  return {
    name: PORTFOLIO_ROUTE_NAMES.application,
    params: { projectId, elementId, ...(tab && tab !== 'scores' ? { tab } : {}) },
    query: Object.keys(query).length > 0 ? query : undefined,
  }
}

export function technologyDetailLocation(
  projectId: string,
  elementId: string,
  tab: TechnologyDetailTab | null = null,
  query: Record<string, string> = {},
): RouteLocationRaw {
  return {
    name: PORTFOLIO_ROUTE_NAMES.technology,
    params: { projectId, elementId, ...(tab && tab !== 'standard' ? { tab } : {}) },
    query: Object.keys(query).length > 0 ? query : undefined,
  }
}

export function capabilityDetailLocation(
  projectId: string,
  elementId: string,
  tab: CapabilityDetailTab | null = null,
  query: Record<string, string> = {},
): RouteLocationRaw {
  return {
    name: PORTFOLIO_ROUTE_NAMES.capability,
    params: { projectId, elementId, ...(tab && tab !== 'assessment' ? { tab } : {}) },
    query: Object.keys(query).length > 0 ? query : undefined,
  }
}
