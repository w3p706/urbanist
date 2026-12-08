import { describe, expect, it } from 'vitest'
import type { ApplicationPortfolioItemDto, TechnologyPortfolioItemDto } from '@/types/models'
import {
  adjacentElementId,
  addMonthsIso,
  countApplicationNeeds,
  countTechnologyNeeds,
  countTechnologyTiles,
  createPortfolioFilterState,
  filterApplications,
  filterTechnologies,
  groupByRecommendation,
  isSupportEndingSoon,
  mergePortfolioFilterQuery,
  parsePortfolioFilters,
  serializePortfolioFilters,
  targetStatusInPlateau,
  type ApplicationFilterContext,
} from '@/utils/portfolioFilters'

function app(id: string, extra: Partial<ApplicationPortfolioItemDto> = {}): ApplicationPortfolioItemDto {
  return {
    elementId: id,
    packageId: 'p1',
    packagePath: 'Anwendungen',
    title: `App ${id}`,
    alias: '',
    description: '',
    businessScore: 4,
    technicalScore: 4,
    ratedBusinessCriteriaCount: 7,
    totalBusinessCriteriaCount: 7,
    ratedTechnicalCriteriaCount: 9,
    totalTechnicalCriteriaCount: 9,
    autoRecommendation: 'Invest',
    manualRecommendation: null,
    manualJustification: '',
    effectiveRecommendation: 'Invest',
    hasManualOverride: false,
    annualOperatingCost: null,
    businessCriticality: null,
    lifecycleStatus: null,
    organizationalUnit: '',
    applicationCategory: '',
    owner: '',
    isReviewDue: false,
    canEdit: true,
    scores: [],
    capabilities: [],
    missingFields: [],
    ...extra,
  } as ApplicationPortfolioItemDto
}

function tech(id: string, extra: Partial<TechnologyPortfolioItemDto> = {}): TechnologyPortfolioItemDto {
  return {
    elementId: id,
    packageId: 'p1',
    packagePath: 'Technologie',
    elementType: 'ArchiMate_SystemSoftware',
    title: `Tech ${id}`,
    alias: '',
    description: '',
    updatedAt: '2026-01-01T00:00:00Z',
    canEdit: true,
    linkedApplications: [],
    missingFields: [],
    ...extra,
  } as TechnologyPortfolioItemDto
}

const ctx: ApplicationFilterContext = { plateauId: 'plat-1', redundantCapabilityIds: new Set(['cap-r']) }

describe('filter state ↔ URL (PF-20)', () => {
  it('round-trips every filter', () => {
    const state = createPortfolioFilterState()
    state.q = 'billing'
    state.rec = 'Invest'
    state.crit = 'High'
    state.life = 'Active'
    state.plateau = 'plat-2'
    state.target = 'InTarget'
    state.flags = ['due', 'manual']
    state.missing = true
    state.sort = 'business:desc'

    const query = serializePortfolioFilters(state)
    expect(query).toEqual({
      q: 'billing',
      rec: 'Invest',
      crit: 'High',
      life: 'Active',
      plateau: 'plat-2',
      target: 'InTarget',
      flags: 'manual,due',
      missing: '1',
      sort: 'business:desc',
    })
    expect(parsePortfolioFilters(query)).toEqual({ ...state, flags: ['manual', 'due'] })
  })

  it('serializes the default state to nothing', () => {
    expect(serializePortfolioFilters(createPortfolioFilterState())).toEqual({})
  })

  it('drops unknown values instead of failing', () => {
    const state = parsePortfolioFilters({ rec: 'Nope', crit: 'Huge', target: 'x', flags: 'manual,bogus', sort: 'drop table' })
    expect(state.rec).toBeNull()
    expect(state.crit).toBeNull()
    expect(state.target).toBeNull()
    expect(state.flags).toEqual(['manual'])
    expect(state.sort).toBe('')
  })

  it('carries technology filters in the URL', () => {
    const state = parsePortfolioFilters({ type: 'ArchiMate_Node', std: 'unassigned', support: '1' })
    expect(state.techType).toBe('ArchiMate_Node')
    expect(state.techStatus).toBe('unassigned')
    expect(state.techSupport).toBe(true)
  })

  it('replaces filter keys and keeps unrelated query parameters', () => {
    const state = createPortfolioFilterState()
    state.rec = 'Migrate'
    expect(mergePortfolioFilterQuery({ rec: 'Invest', q: 'x', elementId: 'E1' }, state)).toEqual({
      elementId: 'E1',
      rec: 'Migrate',
    })
  })
})

describe('application filters', () => {
  const items = [
    app('1', { effectiveRecommendation: 'Invest', businessCriticality: 'High', missingFields: ['Owner'] }),
    app('2', { effectiveRecommendation: 'Retire', hasManualOverride: true, missingFields: [] }),
    app('3', {
      effectiveRecommendation: 'Migrate',
      capabilities: [{ elementId: 'cap-r', title: 'Abrechnung' }] as ApplicationPortfolioItemDto['capabilities'],
      missingFields: ['Capability', 'Owner'],
    }),
  ]

  it('a KPI tile and a chip are the same state (PF-20)', () => {
    // Clicking "Investieren" sets rec=Invest; the list is filtered by exactly that state.
    const state = parsePortfolioFilters({ rec: 'Invest' })
    expect(filterApplications(items, state, ctx).map((i) => i.elementId)).toEqual(['1'])
  })

  it('combines filters and special flags', () => {
    const state = createPortfolioFilterState()
    state.flags = ['redundant']
    expect(filterApplications(items, state, ctx).map((i) => i.elementId)).toEqual(['3'])
    state.flags = ['nocap']
    expect(filterApplications(items, state, ctx).map((i) => i.elementId)).toEqual(['1', '2'])
    state.flags = ['manual']
    expect(filterApplications(items, state, ctx).map((i) => i.elementId)).toEqual(['2'])
  })

  it('applies the department filter of the global bar', () => {
    const state = createPortfolioFilterState()
    const result = filterApplications(items, state, { ...ctx, matchesDepartment: () => false })
    expect(result).toEqual([])
  })

  it('searches title, capabilities and owner', () => {
    const state = createPortfolioFilterState()
    state.q = 'abrechnung'
    expect(filterApplications(items, state, ctx).map((i) => i.elementId)).toEqual(['3'])
  })

  it('filters by target status inside the chosen plateau (PF-04, A-14)', () => {
    const inTarget = app('a', {
      plateauStatuses: [
        { plateauElementId: 'plat-1', plateauTitle: 'A', targetStatus: 'OutOfTarget', updatedAt: '' },
        { plateauElementId: 'plat-2', plateauTitle: 'B', targetStatus: 'InTarget', updatedAt: '' },
      ],
    })
    const unassigned = app('b')
    const state = createPortfolioFilterState()
    state.target = 'InTarget'
    expect(filterApplications([inTarget, unassigned], state, { ...ctx, plateauId: 'plat-2' })).toEqual([inTarget])
    expect(filterApplications([inTarget, unassigned], state, { ...ctx, plateauId: 'plat-1' })).toEqual([])
    state.target = 'open'
    expect(filterApplications([inTarget, unassigned], state, { ...ctx, plateauId: 'plat-2' })).toEqual([unassigned])
    expect(targetStatusInPlateau(inTarget, null)).toBeNull()
  })
})

describe('Pflegebedarf counter (PF-21, A-10)', () => {
  it('counts the objects with open fields per list, not the sum of fields', () => {
    const apps = Array.from({ length: 6 }, (_, i) => app(String(i), { missingFields: ['Owner', 'EndOfLifeDate'] }))
    const techs = [
      tech('t1', { missingFields: ['VendorSupportEndDate'] }),
      tech('t2', { missingFields: ['TechnologyStandardStatus'] }),
      tech('t3', { missingFields: ['VendorSupportEndDate', 'TechnologyStandardStatus'] }),
      tech('t4'),
      tech('t5'),
    ]
    const state = createPortfolioFilterState()
    expect(countApplicationNeeds(apps, state, ctx)).toBe(6)
    expect(countTechnologyNeeds(techs, state)).toBe(3)
  })

  it('does not depend on the switch itself but on the other filters of the list', () => {
    const apps = [app('1', { missingFields: ['Owner'] }), app('2', { effectiveRecommendation: 'Retire', missingFields: ['Owner'] })]
    const state = createPortfolioFilterState()
    state.missing = true
    expect(countApplicationNeeds(apps, state, ctx)).toBe(2)
    state.rec = 'Retire'
    expect(countApplicationNeeds(apps, state, ctx)).toBe(1)
  })
})

describe('technology filters and tiles (PF-16, PF-35, A-15)', () => {
  const today = '2026-12-01'
  const techs = [
    tech('1', { technologyStandardStatus: 'Approved', vendorSupportEndDate: '2030-01-01' }),
    tech('2', { technologyStandardStatus: 'Trial', vendorSupportEndDate: '2027-03-31' }),
    tech('3', { vendorSupportEndDate: '2026-01-01' }),
    tech('4', { technologyStandardStatus: 'Approved', elementType: 'ArchiMate_Node' }),
  ]

  it('counts the support window of twelve months including expired support', () => {
    expect(isSupportEndingSoon('2027-03-31', today)).toBe(true)
    expect(isSupportEndingSoon('2027-12-01', today)).toBe(true)
    expect(isSupportEndingSoon('2027-12-02', today)).toBe(false)
    expect(isSupportEndingSoon('2025-05-05', today)).toBe(true)
    expect(isSupportEndingSoon(null, today)).toBe(false)
  })

  it('adds months with a clamped day', () => {
    expect(addMonthsIso('2026-01-31', 1)).toBe('2026-02-28')
    expect(addMonthsIso('2026-12-01', 12)).toBe('2027-12-01')
  })

  it('counts the tiles over all technologies', () => {
    const counts = countTechnologyTiles(techs, today)
    expect(counts.byStatus.Approved).toBe(2)
    expect(counts.byStatus.Trial).toBe(1)
    expect(counts.unassigned).toBe(1)
    expect(counts.supportEnding).toBe(2)
  })

  it('filters by type, standard status and support', () => {
    const state = createPortfolioFilterState()
    state.techSupport = true
    expect(filterTechnologies(techs, state, { today }).map((t) => t.elementId)).toEqual(['2', '3'])
    const byStatus = createPortfolioFilterState()
    byStatus.techStatus = 'unassigned'
    expect(filterTechnologies(techs, byStatus, { today }).map((t) => t.elementId)).toEqual(['3'])
    const byType = createPortfolioFilterState()
    byType.techType = 'ArchiMate_Node'
    expect(filterTechnologies(techs, byType, { today }).map((t) => t.elementId)).toEqual(['4'])
  })
})

describe('previous / next application of the filtered order (PF-41)', () => {
  const ids = ['a', 'b', 'c']
  it('moves inside the list and stops at the ends', () => {
    expect(adjacentElementId(ids, 'b', 'prev')).toBe('a')
    expect(adjacentElementId(ids, 'b', 'next')).toBe('c')
    expect(adjacentElementId(ids, 'a', 'prev')).toBeNull()
    expect(adjacentElementId(ids, 'c', 'next')).toBeNull()
  })

  it('returns null for an element that is not part of the filtered list', () => {
    expect(adjacentElementId(ids, 'x', 'next')).toBeNull()
  })
})

describe('short list grouping (PF-12)', () => {
  it('groups by recommendation, sorts by name and skips empty groups', () => {
    const groups = groupByRecommendation([
      app('1', { title: 'Zeta', effectiveRecommendation: 'Invest' }),
      app('2', { title: 'Alpha', effectiveRecommendation: 'Invest' }),
      app('3', { title: 'Mu', effectiveRecommendation: 'Retire' }),
    ])
    expect(groups.map((g) => [g.recommendation, g.items.map((i) => i.title)])).toEqual([
      ['Invest', ['Alpha', 'Zeta']],
      ['Retire', ['Mu']],
    ])
  })
})

describe('data filters in the URL state', () => {
  it('round-trips the data keys and drops unknown values', () => {
    const state = parsePortfolioFilters({
      dview: 'crud',
      dheat: 'protection',
      level: 'DO',
      axis: 'processes',
      class: 'Secret',
      personal: '1',
      conflicts: 'true',
    })
    expect(state).toMatchObject({
      dview: 'crud',
      dheat: 'protection',
      dlevel: 'DO',
      daxis: 'processes',
      dclass: 'Secret',
      personal: true,
      conflicts: true,
    })
    expect(serializePortfolioFilters(state)).toEqual({
      dview: 'crud',
      dheat: 'protection',
      level: 'DO',
      axis: 'processes',
      class: 'Secret',
      personal: '1',
      conflicts: '1',
    })
    const garbage = parsePortfolioFilters({ dview: 'x', dheat: 'y', level: 'ZZ', axis: 'q', class: 'Top' })
    expect(garbage).toMatchObject({ dview: 'map', dheat: 'classification', dlevel: null, daxis: 'applications', dclass: null })
    expect(serializePortfolioFilters(garbage)).toEqual({})
  })

  it('replaces the data keys when merging into a URL and keeps unrelated parameters', () => {
    const state = createPortfolioFilterState()
    state.dview = 'list'
    const merged = mergePortfolioFilterQuery({ level: 'BO', personal: '1', other: 'keep' }, state)
    expect(merged).toEqual({ other: 'keep', dview: 'list' })
  })

  it('round-trips information flow parameters (dview=flow, ifsrc, ifdiag, iflife, iflinked, iflayout, focus)', () => {
    const state = parsePortfolioFilters({
      dview: 'flow',
      ifsrc: 'crud,flow',
      ifdiag: 'hubs',
      iflife: '1',
      iflinked: 'true',
      iflayout: 'hub',
      focus: 'app-123',
    })
    expect(state).toMatchObject({
      dview: 'flow',
      ifsrc: ['flow', 'crud'],
      ifdiag: 'hubs',
      iflife: true,
      iflinked: true,
      iflayout: 'hub',
      focus: 'app-123',
    })
    expect(serializePortfolioFilters(state)).toEqual({
      dview: 'flow',
      ifsrc: 'flow,crud',
      ifdiag: 'hubs',
      iflife: '1',
      iflinked: '1',
      iflayout: 'hub',
      focus: 'app-123',
    })

    const emptySrc = parsePortfolioFilters({ ifsrc: 'none' })
    expect(emptySrc.ifsrc).toEqual([])
    expect(serializePortfolioFilters(emptySrc)).toEqual({ ifsrc: 'none' })

    const bogus = parsePortfolioFilters({ ifsrc: 'bogus', ifdiag: 'unknown', iflayout: 'spiral', focus: '   ' })
    expect(bogus.ifsrc).toEqual(['flow', 'iface', 'crud'])
    expect(bogus.ifdiag).toBe('all')
    expect(bogus.iflayout).toBe('lr')
    expect(bogus.focus).toBeNull()
  })
})

