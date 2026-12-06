import { describe, expect, it } from 'vitest'
import { allocateTechnologyCosts, type CostAllocationApp } from '@/utils/technologyCostAllocation'

const tech = (id: string, linkKind = 'DirectServing') => ({ elementId: id, title: id.toUpperCase(), elementType: 'ArchiMate_Node', linkKind })
const app = (id: string, techs: string[], extra: Partial<CostAllocationApp> = {}): CostAllocationApp => ({
  elementId: id,
  technologies: techs.map((t) => tech(t)),
  ...extra,
})

describe('allocateTechnologyCosts', () => {
  it('splits a technology cost equally across the applications using it', () => {
    const r = allocateTechnologyCosts([app('a', ['n']), app('b', ['n'])], new Map([['n', 1200]]))
    expect(r.byApp.get('a')!.allocatedTechnologyCost).toBe(600)
    expect(r.byApp.get('b')!.technologyCostShares[0]).toMatchObject({ sharedByApplications: 2, share: 600, annualCost: 1200 })
    expect(r.sharingByTech.get('n')).toBe(2)
  })

  it('adds own cost to the allocated share for the total', () => {
    const r = allocateTechnologyCosts([app('a', ['n'], { annualOperatingCost: 500 })], new Map([['n', 300]]))
    expect(r.byApp.get('a')).toMatchObject({ allocatedTechnologyCost: 300, totalAnnualCost: 800 })
  })

  it('counts every cost source once per application even if listed twice', () => {
    const a: CostAllocationApp = { elementId: 'a', technologies: [tech('n'), tech('n', 'Derived')] }
    const r = allocateTechnologyCosts([a], new Map([['n', 100]]))
    expect(r.byApp.get('a')!.technologyCostShares).toHaveLength(1)
    expect(r.byApp.get('a')!.allocatedTechnologyCost).toBe(100)
  })

  it('gives retired applications no share and re-distributes it to the others', () => {
    const r = allocateTechnologyCosts(
      [app('a', ['n']), app('b', ['n']), app('c', ['n'], { lifecycleStatus: 'Retired', annualOperatingCost: 50 })],
      new Map([['n', 900]]),
    )
    expect(r.byApp.get('a')!.allocatedTechnologyCost).toBe(450)
    expect(r.byApp.get('c')).toMatchObject({ allocatedTechnologyCost: null, totalAnnualCost: 50, technologyCostShares: [] })
    expect(r.sharingByTech.get('n')).toBe(2)
  })

  it('ignores technologies without cost and returns null totals when nothing is known', () => {
    const r = allocateTechnologyCosts([app('a', ['n', 'm'])], new Map([['n', null], ['m', 0]]))
    expect(r.byApp.get('a')).toMatchObject({ allocatedTechnologyCost: null, totalAnnualCost: null })
    expect(r.sharingByTech.size).toBe(0)
  })

  it('does not allocate a cost nobody uses', () => {
    const r = allocateTechnologyCosts([app('a', [])], new Map([['n', 100]]))
    expect(r.byApp.get('a')!.allocatedTechnologyCost).toBeNull()
    expect(r.sharingByTech.has('n')).toBe(false)
  })
})
