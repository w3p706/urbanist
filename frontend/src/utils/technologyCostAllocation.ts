import type { TechnologyCostShareDto } from '@/types/models'

/**
 * Mirrors the backend allocation (PortfolioService.ComputeCostAllocation) so that cost edits and
 * lifecycle changes show up live on every application without a reload:
 * the annual cost of a technology element is split equally across the non-retired applications that use it.
 * `technologies` is already de-duplicated per application (DirectServing / ViaTechnologyService / Derived),
 * so a cost source counts once per application however many paths reach it.
 */
export interface CostAllocationApp {
  elementId: string
  lifecycleStatus?: string | null
  annualOperatingCost?: number | null
  technologies?: Array<{ elementId: string; title: string; elementType: string; linkKind: string }> | null
}

export interface AppCostAllocation {
  allocatedTechnologyCost: number | null
  totalAnnualCost: number | null
  technologyCostShares: TechnologyCostShareDto[]
}

export interface CostAllocationResult {
  byApp: Map<string, AppCostAllocation>
  /** Number of applications each costed technology is distributed across. */
  sharingByTech: Map<string, number>
}

export function allocateTechnologyCosts(
  apps: CostAllocationApp[],
  costByTechId: ReadonlyMap<string, number | null | undefined>,
): CostAllocationResult {
  const active = apps.filter((a) => a.lifecycleStatus !== 'Retired')
  const usersByTech = new Map<string, CostAllocationApp[]>()
  for (const app of active) {
    const seen = new Set<string>()
    for (const tech of app.technologies ?? []) {
      const cost = costByTechId.get(tech.elementId)
      if (!cost || cost <= 0 || seen.has(tech.elementId)) continue
      seen.add(tech.elementId)
      const list = usersByTech.get(tech.elementId) ?? []
      list.push(app)
      usersByTech.set(tech.elementId, list)
    }
  }

  const sharesByApp = new Map<string, TechnologyCostShareDto[]>()
  const sharingByTech = new Map<string, number>()
  for (const [techId, users] of usersByTech) {
    const cost = costByTechId.get(techId) as number
    sharingByTech.set(techId, users.length)
    for (const app of users) {
      const tech = app.technologies!.find((t) => t.elementId === techId)!
      const list = sharesByApp.get(app.elementId) ?? []
      list.push({
        elementId: techId,
        title: tech.title,
        elementType: tech.elementType as TechnologyCostShareDto['elementType'],
        linkKind: tech.linkKind,
        annualCost: cost,
        sharedByApplications: users.length,
        share: cost / users.length,
      })
      sharesByApp.set(app.elementId, list)
    }
  }

  const byApp = new Map<string, AppCostAllocation>()
  for (const app of apps) {
    const shares = (sharesByApp.get(app.elementId) ?? []).sort(
      (a, b) => b.share - a.share || a.title.localeCompare(b.title, 'de'),
    )
    const allocated = shares.length > 0 ? shares.reduce((sum, s) => sum + s.share, 0) : null
    const own = app.annualOperatingCost ?? null
    byApp.set(app.elementId, {
      allocatedTechnologyCost: allocated,
      totalAnnualCost: own === null && allocated === null ? null : (own ?? 0) + (allocated ?? 0),
      technologyCostShares: shares,
    })
  }
  return { byApp, sharingByTech }
}
