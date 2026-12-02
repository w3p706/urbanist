import { describe, expect, it } from 'vitest'
import type { DashboardWorkspaceHealthDto } from '@/types/models'
import {
  KPI_DRILLDOWNS,
  drilldownLocation,
  kpiWorkspaces,
  parseDrilldown,
  resolveKpiClick,
  ruleCountKey,
  ruleDrilldown,
} from '../dashboardLinks'

function health(projectId: string, name: string, counts: Record<string, number>): DashboardWorkspaceHealthDto {
  return {
    projectId,
    name,
    teamName: 'Team',
    applicationCount: 0,
    entityCount: 0,
    averageQuality: 0,
    portfolio: 'none',
    transformation: 'none',
    risk: 'none',
    governance: 'none',
    errors: 0,
    warnings: 0,
    counts,
  }
}

describe('parseDrilldown', () => {
  it('splits area, tab and query', () => {
    expect(parseDrilldown('quality/ownership?issue=MISSING_OWNER')).toEqual({
      area: 'quality',
      tab: 'ownership',
      query: { issue: 'MISSING_OWNER' },
    })
    expect(parseDrilldown('model?elementId=abc&open=impact')).toEqual({
      area: 'model',
      tab: null,
      query: { elementId: 'abc', open: 'impact' },
    })
  })
})

describe('drilldownLocation', () => {
  it('opens the ownership list with the issue filter', () => {
    expect(drilldownLocation('p1', KPI_DRILLDOWNS.missingOwner)).toEqual({
      name: 'project-quality',
      params: { projectId: 'p1', tab: 'ownership' },
      query: { issue: 'MISSING_OWNER' },
    })
  })

  it('opens overdue synchronization points in the tab "Übergänge"', () => {
    expect(drilldownLocation('p1', KPI_DRILLDOWNS.syncOverdue)).toEqual({
      name: 'project-transformation',
      params: { projectId: 'p1', tab: 'transitions' },
      query: { show: 'overdue' },
    })
  })

  it('keeps the existing portfolio filter parameters', () => {
    expect(drilldownLocation('p1', KPI_DRILLDOWNS.timeRetire)).toMatchObject({
      name: 'project-portfolio-applications',
      query: { rec: 'Retire' },
    })
    expect(drilldownLocation('p1', KPI_DRILLDOWNS.capabilityUncovered)).toMatchObject({ query: { flags: 'nocap' } })
    expect(drilldownLocation('p1', KPI_DRILLDOWNS.techExpired)).toMatchObject({
      name: 'project-portfolio-technologies',
      query: { support: '1' },
    })
  })

  it('opens an application detail page without leaking the element id into the query', () => {
    expect(drilldownLocation('p1', 'portfolio/application?elementId=e1')).toEqual({
      name: 'project-portfolio-application',
      params: { projectId: 'p1', elementId: 'e1' },
      query: {},
    })
  })

  it('opens the impact analysis in the model and a consistency rule', () => {
    expect(drilldownLocation('p1', 'model?elementId=e1&open=impact')).toEqual({
      name: 'workspace',
      params: { projectId: 'p1' },
      query: { elementId: 'e1', open: 'impact' },
    })
    expect(drilldownLocation('p1', ruleDrilldown('spof-and-tech-risks'))).toEqual({
      name: 'project-quality',
      params: { projectId: 'p1', tab: 'consistency' },
      query: { rule: 'spof-and-tech-risks' },
    })
  })
})

describe('resolveKpiClick', () => {
  const rows = [health('a', 'Alpha', { missingOwner: 3 }), health('b', 'Beta', { missingOwner: 7 }), health('c', 'Gamma', {})]

  it('offers the workspaces with data, largest first', () => {
    expect(kpiWorkspaces(rows, 'missingOwner').map((w) => w.projectId)).toEqual(['b', 'a'])
    const result = resolveKpiClick(rows, 'missingOwner')
    expect(result).toMatchObject({ kind: 'choose', drilldown: 'quality/ownership?issue=MISSING_OWNER' })
  })

  it('resolves a consistency rule through its own count key', () => {
    const withRule = [health('a', 'Alpha', { [ruleCountKey('spof-and-tech-risks')]: 2 })]
    expect(resolveKpiClick(withRule, ruleCountKey('spof-and-tech-risks'), ruleDrilldown('spof-and-tech-risks'))).toEqual({
      kind: 'navigate',
      location: drilldownLocation('a', 'quality/consistency?rule=spof-and-tech-risks'),
    })
  })

  it('jumps directly when exactly one workspace has data', () => {
    const result = resolveKpiClick([rows[0], rows[2]], 'missingOwner')
    expect(result).toEqual({
      kind: 'navigate',
      location: drilldownLocation('a', KPI_DRILLDOWNS.missingOwner),
    })
  })

  it('does nothing without data', () => {
    expect(resolveKpiClick(rows, 'syncOverdue')).toEqual({ kind: 'none' })
  })
})
