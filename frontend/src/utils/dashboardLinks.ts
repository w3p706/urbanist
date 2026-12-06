import type { RouteLocationRaw } from 'vue-router'
import type { DashboardWorkspaceHealthDto } from '@/types/models'
import { PORTFOLIO_ROUTE_NAMES } from '@/utils/portfolioRoutes'

/**
 * Drill-downs of the tenant overview. Every number and finding leads to the area of a workspace that already exists,
 * using only query parameters the target pages understand (`rec`, `flags`, `missing`, `support`, `show`, `syncPointId`,
 * `filter`, plus the new `issue`, `rule` and `open=impact`). The backend describes a target as `area/tab?query`;
 * this module turns that into a route. Pure, so it can be tested without a DOM.
 */
export type DashboardKpiKey =
  | 'timeInvest'
  | 'timeMigrate'
  | 'timeSustain'
  | 'timeRetire'
  | 'timeUnclassified'
  | 'capabilityUncovered'
  | 'capabilityRedundant'
  | 'needsMaintenance'
  | 'syncOverdue'
  | 'syncOpen'
  | 'exceptionsExpired'
  | 'exceptionsExpiring'
  | 'successionGaps'
  | 'successionOpen'
  | 'successionWithout'
  | 'successionReplaced'
  | 'spof'
  | 'techExpired'
  | 'techExpiring'
  | 'consistencyErrors'
  | 'consistencyWarnings'
  | 'missingOwner'
  | 'inactiveOwner'
  | 'overdueReviews'
  | 'emptyViews'
  | 'notApprovedViews'
  | 'criticalEntities'

export const KPI_DRILLDOWNS: Record<DashboardKpiKey, string> = {
  timeInvest: 'portfolio/applications?rec=Invest',
  timeMigrate: 'portfolio/applications?rec=Migrate',
  timeSustain: 'portfolio/applications?rec=Sustain',
  timeRetire: 'portfolio/applications?rec=Retire',
  timeUnclassified: 'portfolio/applications?rec=Unclassified',
  capabilityUncovered: 'portfolio/applications?flags=nocap',
  capabilityRedundant: 'portfolio/applications?flags=redundant',
  needsMaintenance: 'portfolio/applications?missing=1',
  syncOverdue: 'transformation/transitions?show=overdue',
  syncOpen: 'transformation/transitions?show=open',
  exceptionsExpired: 'transformation/exceptions',
  exceptionsExpiring: 'transformation/exceptions',
  successionGaps: 'transformation/successions',
  successionOpen: 'transformation/successions',
  successionWithout: 'transformation/successions',
  successionReplaced: 'transformation/successions',
  spof: 'quality/consistency?rule=spof-and-tech-risks',
  techExpired: 'portfolio/technologies?support=1',
  techExpiring: 'portfolio/technologies?support=1',
  consistencyErrors: 'quality/consistency',
  consistencyWarnings: 'quality/consistency',
  missingOwner: 'quality/ownership?issue=MISSING_OWNER',
  inactiveOwner: 'quality/ownership?issue=INACTIVE_OWNER',
  overdueReviews: 'quality/ownership?filter=overdue-reviews',
  emptyViews: 'quality/ownership?issue=EMPTY_VIEW',
  notApprovedViews: 'quality/ownership?issue=VIEW_NOT_APPROVED',
  criticalEntities: 'quality/ownership',
}

export interface ParsedDrilldown {
  area: string
  tab: string | null
  query: Record<string, string>
}

export function parseDrilldown(drilldown: string): ParsedDrilldown {
  const [path, queryString = ''] = drilldown.split('?', 2)
  const [area = '', tab = null] = path.split('/', 2)
  const query: Record<string, string> = {}
  for (const [key, value] of new URLSearchParams(queryString)) query[key] = value
  return { area, tab: tab || null, query }
}

/** Drill-down of a consistency rule (`quality/consistency?rule=<ruleId>`). */
export function ruleDrilldown(ruleId: string): string {
  return `quality/consistency?rule=${encodeURIComponent(ruleId)}`
}

/** Route in `projectId` for a backend drill-down (`area/tab?query`). Unknown areas fall back to the model. */
export function drilldownLocation(projectId: string, drilldown: string): RouteLocationRaw {
  const { area, tab, query } = parseDrilldown(drilldown)
  const params = { projectId }
  switch (area) {
    case 'portfolio': {
      if (tab === 'application' && query.elementId) {
        const { elementId, ...rest } = query
        return { name: PORTFOLIO_ROUTE_NAMES.application, params: { projectId, elementId }, query: rest }
      }
      if (tab === 'capability' && query.elementId) {
        const { elementId, ...rest } = query
        return { name: PORTFOLIO_ROUTE_NAMES.capability, params: { projectId, elementId }, query: rest }
      }
      if (tab === 'capabilities') return { name: PORTFOLIO_ROUTE_NAMES.capabilities, params, query }
      if (tab === 'technologies') return { name: PORTFOLIO_ROUTE_NAMES.technologies, params, query }
      if (tab === 'applications') return { name: PORTFOLIO_ROUTE_NAMES.applications, params, query }
      return { name: PORTFOLIO_ROUTE_NAMES.overview, params, query }
    }
    case 'transformation':
      return { name: 'project-transformation', params: { projectId, tab: tab ?? 'roadmap' }, query }
    case 'quality':
      return { name: 'project-quality', params: { projectId, tab: tab ?? 'ownership' }, query }
    default:
      return { name: 'workspace', params, query }
  }
}

export interface KpiWorkspace {
  projectId: string
  name: string
  count: number
}

/** Workspaces that actually have something behind a KPI, largest first. */
export function kpiWorkspaces(health: readonly DashboardWorkspaceHealthDto[], key: string): KpiWorkspace[] {
  return health
    .map((h) => ({ projectId: h.projectId, name: h.name, count: h.counts?.[key] ?? 0 }))
    .filter((w) => w.count > 0)
    .sort((a, b) => b.count - a.count || a.name.localeCompare(b.name, 'de-CH'))
}

export type KpiClickResult =
  | { kind: 'none' }
  | { kind: 'navigate'; location: RouteLocationRaw }
  | { kind: 'choose'; workspaces: KpiWorkspace[]; drilldown: string }

/**
 * What a click on a KPI does: nothing without data, a direct jump if exactly one workspace has data, otherwise a
 * choice among the (few) workspaces that do, so there is never a dead end and never a guess.
 */
export function resolveKpiClick(
  health: readonly DashboardWorkspaceHealthDto[],
  key: DashboardKpiKey | string,
  drilldown: string = KPI_DRILLDOWNS[key as DashboardKpiKey] ?? '',
): KpiClickResult {
  const workspaces = kpiWorkspaces(health, key)
  if (workspaces.length === 0 || !drilldown) return { kind: 'none' }
  if (workspaces.length === 1) {
    return { kind: 'navigate', location: drilldownLocation(workspaces[0].projectId, drilldown) }
  }
  return { kind: 'choose', workspaces, drilldown }
}

/** Per-workspace key of a consistency rule in `counts` (`rule:<ruleId>`). */
export function ruleCountKey(ruleId: string): string {
  return `rule:${ruleId}`
}
