import { describe, expect, it } from 'vitest'
import type { CapabilityPortfolioItemDto, PlateauOptionDto } from '@/types/models'
import {
  buildLandscapeMatrixCellApps,
  buildLandscapeMatrixColumns,
  capabilityApplicationsForMode,
  capabilityCoverageForMode,
  capabilityDecisionInPlateau,
  countCapabilityNeeds,
  filterCapabilities,
  resolveCapabilityHeatmapTone,
} from '@/utils/capabilityPortfolio'
import { createPortfolioFilterState, parsePortfolioFilters, serializePortfolioFilters } from '@/utils/portfolioFilters'
import {
  CAPABILITY_DETAIL_TABS,
  PORTFOLIO_ROUTE_NAMES,
  capabilityDetailLocation,
  portfolioSubpageLocation,
  portfolioSubpageOfRoute,
  resolveCapabilityDetailTab,
} from '@/utils/portfolioRoutes'

function makeCap(overrides: Partial<CapabilityPortfolioItemDto> = {}): CapabilityPortfolioItemDto {
  return {
    elementId: 'cap-1',
    packageId: 'pkg-1',
    packagePath: 'Capabilities',
    title: 'Kundenverwaltung',
    alias: '',
    description: 'Zentrale Stammdaten',
    isCatalogReference: false,
    level: 2,
    childCapabilityIds: [],
    effectiveDomainRole: 'Core',
    differentiation: 'Competitive',
    strategicImportance: 4,
    currentMaturity: 2.2,
    targetMaturity: 4.0,
    maturityGap: 1.8,
    technologyHealthFactors: [],
    directApplications: [],
    rollupApplications: [],
    activeApplicationCount: 0,
    coverageStatus: 'WhiteSpot',
    rollupAnnualCost: 0,
    riskApplicationCount: 0,
    goalsAndOutcomes: [],
    valueStreams: [],
    coursesOfAction: [],
    businessProcesses: [],
    applicationServices: [],
    dataObjects: [],
    resourcesAndActors: [],
    workPackagesAndGaps: [],
    plateauDecisions: [],
    updatedAt: '2026-12-01T10:00:00Z',
    canEdit: true,
    missingFields: [],
    hasHowNamingWarning: false,
    ...overrides,
  }
}

describe('capabilityPortfolio helpers', () => {
  it('filters capabilities by domain, differentiation, coverage, decision, and counts needs independently', () => {
    const caps = [
      makeCap({
        elementId: 'c1',
        title: 'Kundenmanagement',
        effectiveDomainRole: 'Core',
        differentiation: 'Differentiating',
        coverageStatus: 'Covered',
        activePlateauDecision: 'Improve',
        plateauDecisions: [{ plateauElementId: 'p1', plateauTitle: 'P1', decision: 'Improve', rationale: '', updatedAt: '' }],
        missingFields: ['Owner'],
      }),
      makeCap({
        elementId: 'c2',
        title: 'Buchhaltung',
        effectiveDomainRole: 'Supporting',
        differentiation: 'Commodity',
        coverageStatus: 'Redundant',
        plateauDecisions: [{ plateauElementId: 'p1', plateauTitle: 'P1', decision: 'Stop', rationale: '', updatedAt: '' }],
        missingFields: [],
      }),
    ]

    const state = {
      ...createPortfolioFilterState(),
      capDomain: 'Core' as const,
      capDiff: 'Differentiating' as const,
      capDecision: 'Improve' as const,
      missing: false,
    }
    const filtered = filterCapabilities(caps, state, { plateauId: 'p1' })
    expect(filtered.map((c) => c.elementId)).toEqual(['c1'])
    expect(countCapabilityNeeds(caps, { ...state, missing: false }, { plateauId: 'p1' })).toBe(1)
    expect(capabilityDecisionInPlateau(caps[1], 'p1')).toBe('Stop')
  })

  it('excludes Retired apps and projects target-plateau coverage into 4 tiers', () => {
    const cap = makeCap({
      rollupApplications: [
        {
          elementId: 'a1',
          title: 'Active CRM',
          packagePath: '',
          hasEolOrTechRisk: false,
          effectiveRecommendation: 'Invest',
          lifecycleStatus: 'Active',
          plateauStatuses: [{ plateauElementId: 'p-target', plateauTitle: 'Ziel', targetStatus: 'InTarget', updatedAt: '' }],
        },
        {
          elementId: 'a2',
          title: 'Legacy CRM',
          packagePath: '',
          hasEolOrTechRisk: false,
          effectiveRecommendation: 'Retire',
          lifecycleStatus: 'Active',
          plateauStatuses: [{ plateauElementId: 'p-target', plateauTitle: 'Ziel', targetStatus: 'OutOfTarget', updatedAt: '' }],
        },
        {
          elementId: 'a3',
          title: 'Old Archived CRM',
          packagePath: '',
          hasEolOrTechRisk: false,
          effectiveRecommendation: 'Retire',
          lifecycleStatus: 'Retired',
          plateauStatuses: [{ plateauElementId: 'p-target', plateauTitle: 'Ziel', targetStatus: 'OutOfTarget', updatedAt: '' }],
        },
      ],
    })

    expect(capabilityApplicationsForMode(cap, 'p-target', 'current').map((a) => a.elementId)).toEqual(['a1', 'a2'])
    expect(capabilityCoverageForMode(cap, 'p-target', 'current')).toBe('Overlap')
    expect(capabilityApplicationsForMode(cap, 'p-target', 'target').map((a) => a.elementId)).toEqual(['a1'])
    expect(capabilityCoverageForMode(cap, 'p-target', 'target')).toBe('Covered')

    const redundantCap = makeCap({
      rollupApplications: [
        { elementId: 'r1', title: 'R1', packagePath: '', hasEolOrTechRisk: false, effectiveRecommendation: 'Invest', plateauStatuses: [] },
        { elementId: 'r2', title: 'R2', packagePath: '', hasEolOrTechRisk: false, effectiveRecommendation: 'Migrate', plateauStatuses: [] },
        { elementId: 'r3', title: 'R3', packagePath: '', hasEolOrTechRisk: false, effectiveRecommendation: 'Sustain', plateauStatuses: [] },
      ],
    })
    expect(capabilityCoverageForMode(redundantCap, null, 'current')).toBe('Redundant')
    expect(capabilityCoverageForMode(makeCap(), null, 'current')).toBe('WhiteSpot')
  })

  it('resolves heatmap tones across all 4 overlays', () => {
    const cap = makeCap({
      strategicImportance: 5,
      currentMaturity: 2.0,
      rollupAnnualCost: 80000,
      riskApplicationCount: 1,
      differentiation: 'Differentiating',
      rollupApplications: [{ elementId: 'a1', title: 'App 1', packagePath: '', hasEolOrTechRisk: false, effectiveRecommendation: 'Invest', plateauStatuses: [] }],
    })
    expect(resolveCapabilityHeatmapTone(cap, 'gap', null).bucket).toBe('critical')
    expect(resolveCapabilityHeatmapTone(cap, 'coverage', null, 'current').bucket).toBe('Covered')
    expect(resolveCapabilityHeatmapTone(cap, 'cost', null, 'current', 100000).bucket).toBe('highRisk')
    expect(resolveCapabilityHeatmapTone(cap, 'sourcing', null).bucket).toBe('Differentiating')
  })

  it('builds landscape matrix columns and delta cells across org, valuestream, and plateau axes', () => {
    const plateaus: PlateauOptionDto[] = [{ elementId: 'p1', title: 'Plateau 2027', packagePath: '' }]
    const cap = makeCap({
      resourcesAndActors: [{ elementId: 'act-1', title: 'Vertrieb', elementType: 'ArchiMate_BusinessActor', packagePath: '' }],
      valueStreams: [{ elementId: 'vs-1', title: 'Lead-to-Cash', elementType: 'ArchiMate_ValueStream', packagePath: '' }],
      rollupApplications: [
        {
          elementId: 'app-retained',
          title: 'CRM Core',
          packagePath: '',
          hasEolOrTechRisk: false,
          effectiveRecommendation: 'Invest',
          lifecycleStatus: 'Active',
          organizationalUnit: 'Vertrieb',
          plateauStatuses: [{ plateauElementId: 'p1', plateauTitle: 'Plateau 2027', targetStatus: 'InTarget', updatedAt: '' }],
        },
        {
          elementId: 'app-added',
          title: 'CRM Cloud',
          packagePath: '',
          hasEolOrTechRisk: false,
          effectiveRecommendation: 'Invest',
          lifecycleStatus: 'Planned',
          organizationalUnit: 'Vertrieb',
          plateauStatuses: [{ plateauElementId: 'p1', plateauTitle: 'Plateau 2027', targetStatus: 'Transition', updatedAt: '' }],
        },
        {
          elementId: 'app-removed',
          title: 'Legacy Tool',
          packagePath: '',
          hasEolOrTechRisk: false,
          effectiveRecommendation: 'Retire',
          lifecycleStatus: 'Active',
          organizationalUnit: 'Vertrieb',
          plateauStatuses: [{ plateauElementId: 'p1', plateauTitle: 'Plateau 2027', targetStatus: 'OutOfTarget', updatedAt: '' }],
        },
      ],
    })

    const orgCols = buildLandscapeMatrixColumns([cap], 'org', plateaus)
    expect(orgCols.map((c) => c.label)).toEqual(['Vertrieb'])
    const deltaCells = buildLandscapeMatrixCellApps(cap, orgCols[0], 'org', 'delta', 'p1')
    expect(deltaCells.map((c) => [c.elementId, c.deltaState])).toEqual([
      ['app-retained', 'retained'],
      ['app-added', 'added'],
      ['app-removed', 'removed'],
    ])

    const vsCols = buildLandscapeMatrixColumns([cap], 'valuestream', plateaus)
    expect(vsCols.map((c) => c.label)).toEqual(['Lead-to-Cash'])

    const plateauCols = buildLandscapeMatrixColumns([cap], 'plateau', plateaus)
    expect(plateauCols.map((c) => c.label)).toEqual(['Plateau 2027'])
    const plateauCells = buildLandscapeMatrixCellApps(cap, plateauCols[0], 'plateau', 'target', null)
    expect(plateauCells.map((c) => c.elementId)).toEqual(['app-retained', 'app-added'])
  })

  it('round-trips capability routes and URL query parameters', () => {
    expect(portfolioSubpageLocation('p1', 'capabilities')).toMatchObject({
      name: PORTFOLIO_ROUTE_NAMES.capabilities,
      params: { projectId: 'p1' },
    })
    expect(capabilityDetailLocation('p1', 'cap-9', 'lineage')).toMatchObject({
      name: PORTFOLIO_ROUTE_NAMES.capability,
      params: { projectId: 'p1', elementId: 'cap-9', tab: 'lineage' },
    })
    expect(portfolioSubpageOfRoute(PORTFOLIO_ROUTE_NAMES.capability)).toBe('capabilities')
    expect(resolveCapabilityDetailTab('invalid')).toBe(CAPABILITY_DETAIL_TABS[0])

    const parsed = parsePortfolioFilters({
      cview: 'matrix',
      heatmap: 'cost',
      matrixAxis: 'valuestream',
      domain: 'Strategic',
      diff: 'Differentiating',
      cov: 'Redundant',
      decision: 'Improve',
    })
    expect(parsed).toMatchObject({
      cview: 'matrix',
      heatmap: 'cost',
      matrixAxis: 'valuestream',
      capDomain: 'Strategic',
      capDiff: 'Differentiating',
      capCov: 'Redundant',
      capDecision: 'Improve',
    })
    expect(serializePortfolioFilters(parsed)).toMatchObject({
      cview: 'matrix',
      heatmap: 'cost',
      matrixAxis: 'valuestream',
      domain: 'Strategic',
      diff: 'Differentiating',
      cov: 'Redundant',
      decision: 'Improve',
    })
  })
})
