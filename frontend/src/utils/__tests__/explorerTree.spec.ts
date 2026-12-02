import { describe, expect, it } from 'vitest'
import {
  computeVisiblePackageIds,
  planTreeLevels,
  type ExplorerFilterEnv,
  type ExplorerFilters,
  type ExplorerTreeData,
  type ExplorerTreeState,
} from '@/utils/explorerTree'

const noFilters: ExplorerFilters = { departmentFilter: 'all', viewStatusFilter: 'all', ownedByMe: false }

function envWith(overrides: Partial<ExplorerFilterEnv> = {}, ownerByPackage: Record<string, string> = {}): ExplorerFilterEnv {
  return {
    effectiveOwnerTeamId: (id) => ownerByPackage[id] ?? null,
    editableTeamIds: new Set<string>(),
    canEdit: true,
    isOwnedByMe: (id) => id === 'me',
    ...overrides,
  }
}

/** One model with packages down to level 4: p2 (level 2) > p3 (level 3) > p4 (level 4), each holding an element. */
function deepTree(): ExplorerTreeData {
  return {
    modelRoots: [{ id: 'm1' }],
    packages: [
      { id: 'p2', modelRootId: 'm1', parentPackageId: null },
      { id: 'p3', modelRootId: 'm1', parentPackageId: 'p2' },
      { id: 'p4', modelRootId: 'm1', parentPackageId: 'p3' },
    ],
    views: [],
    elements: [{ packageId: 'p4' }],
  }
}

function state(expanded: string[] = [], collapsedRoots: string[] = []): ExplorerTreeState {
  return {
    collapsedModelRootIds: Object.fromEntries(collapsedRoots.map((id) => [id, true])),
    expandedPackageIds: Object.fromEntries(expanded.map((id) => [id, true])),
  }
}

describe('planTreeLevels (MO-05)', () => {
  it('opens one level per click, starting with the topmost closed level (A-10)', () => {
    const data = deepTree()
    // models open, all packages closed
    let plan = planTreeLevels(data, state(), noFilters, envWith())
    expect(plan.expandLevel).toBe(2)
    expect(plan.expand.packageIds).toEqual(['p2'])

    plan = planTreeLevels(data, state(['p2']), noFilters, envWith())
    expect(plan.expandLevel).toBe(3)
    expect(plan.expand.packageIds).toEqual(['p3'])

    plan = planTreeLevels(data, state(['p2', 'p3']), noFilters, envWith())
    expect(plan.expandLevel).toBe(4)
    expect(plan.expand.packageIds).toEqual(['p4'])

    plan = planTreeLevels(data, state(['p2', 'p3', 'p4']), noFilters, envWith())
    expect(plan.expandLevel).toBeNull()
  })

  it('closes the lowest open level first and the models last (A-11)', () => {
    const data = deepTree()
    let plan = planTreeLevels(data, state(['p2', 'p3', 'p4']), noFilters, envWith())
    expect(plan.collapseLevel).toBe(4)
    expect(plan.collapse.packageIds).toEqual(['p4'])

    plan = planTreeLevels(data, state(['p2', 'p3']), noFilters, envWith())
    expect(plan.collapseLevel).toBe(3)

    plan = planTreeLevels(data, state(['p2']), noFilters, envWith())
    expect(plan.collapseLevel).toBe(2)

    plan = planTreeLevels(data, state(), noFilters, envWith())
    expect(plan.collapseLevel).toBe(1)
    expect(plan.collapse.rootIds).toEqual(['m1'])

    plan = planTreeLevels(data, state([], ['m1']), noFilters, envWith())
    expect(plan.collapseLevel).toBeNull()
    expect(plan.expandLevel).toBe(1)
    expect(plan.expand.rootIds).toEqual(['m1'])
  })

  it('ignores open packages below a closed parent (they are not visible)', () => {
    const plan = planTreeLevels(deepTree(), state(['p3']), noFilters, envWith())
    // p2 is closed, so p3 is hidden although it is flagged open: the next level to open is 2, the lowest open one is 1
    expect(plan.expandLevel).toBe(2)
    expect(plan.collapseLevel).toBe(1)
  })

  it('handles individually opened nodes of different depth', () => {
    const data: ExplorerTreeData = {
      modelRoots: [{ id: 'm1' }],
      packages: [
        { id: 'a', modelRootId: 'm1', parentPackageId: null },
        { id: 'b', modelRootId: 'm1', parentPackageId: null },
        { id: 'a1', modelRootId: 'm1', parentPackageId: 'a' },
        { id: 'a2', modelRootId: 'm1', parentPackageId: 'a1' },
      ],
      views: [{ packageId: 'b' }],
      elements: [{ packageId: 'a2' }],
    }
    // a is open by hand, b is closed
    let plan = planTreeLevels(data, state(['a']), noFilters, envWith())
    expect(plan.expandLevel).toBe(2)
    expect(plan.expand.packageIds).toEqual(['b'])

    plan = planTreeLevels(data, state(['a', 'b']), noFilters, envWith())
    expect(plan.expandLevel).toBe(3)
    expect(plan.expand.packageIds).toEqual(['a1'])
  })

  it('does not count leaf nodes without content', () => {
    const data: ExplorerTreeData = {
      modelRoots: [{ id: 'm1' }, { id: 'empty' }],
      packages: [
        { id: 'p', modelRootId: 'm1', parentPackageId: null },
        { id: 'blank', modelRootId: 'm1', parentPackageId: null },
      ],
      views: [],
      elements: [{ packageId: 'p' }],
    }
    const plan = planTreeLevels(data, state(), noFilters, envWith())
    expect(plan.expand.packageIds).toEqual(['p'])
    expect(plan.collapse.rootIds).toEqual(['m1'])
  })

  it('respects the department filter: hidden packages are not opened', () => {
    const data: ExplorerTreeData = {
      modelRoots: [{ id: 'm1' }],
      packages: [
        { id: 'sales', modelRootId: 'm1', parentPackageId: null },
        { id: 'hr', modelRootId: 'm1', parentPackageId: null },
      ],
      views: [],
      elements: [{ packageId: 'sales' }, { packageId: 'hr' }],
    }
    const env = envWith({}, { sales: 'team-sales', hr: 'team-hr' })
    const plan = planTreeLevels(data, state(), { ...noFilters, departmentFilter: 'team-sales' }, env)
    expect(plan.expand.packageIds).toEqual(['sales'])
  })

  it('respects the status filter: only packages with a matching view count', () => {
    const data: ExplorerTreeData = {
      modelRoots: [{ id: 'm1' }],
      packages: [
        { id: 'approved', modelRootId: 'm1', parentPackageId: null },
        { id: 'draft', modelRootId: 'm1', parentPackageId: null },
      ],
      views: [
        { packageId: 'approved', status: 'Approved' },
        { packageId: 'draft', status: null },
      ],
      elements: [],
    }
    const plan = planTreeLevels(data, state(), { ...noFilters, viewStatusFilter: 'Approved' }, envWith())
    expect(plan.expand.packageIds).toEqual(['approved'])
  })

  it('respects "Nur meine Entitäten"', () => {
    const data: ExplorerTreeData = {
      modelRoots: [{ id: 'm1' }],
      packages: [
        { id: 'mine', modelRootId: 'm1', parentPackageId: null },
        { id: 'other', modelRootId: 'm1', parentPackageId: null },
      ],
      views: [],
      elements: [
        { packageId: 'mine', ownerUserId: 'me' },
        { packageId: 'other', ownerUserId: 'someone' },
      ],
    }
    const plan = planTreeLevels(data, state(), { ...noFilters, ownedByMe: true }, envWith())
    expect(plan.expand.packageIds).toEqual(['mine'])
  })
})

describe('computeVisiblePackageIds', () => {
  it('keeps parents of matching packages visible', () => {
    const data = deepTree()
    const visible = computeVisiblePackageIds(
      data,
      { ...noFilters, departmentFilter: 'team-x' },
      envWith({}, { p4: 'team-x' }),
    )
    expect([...visible].sort()).toEqual(['p2', 'p3', 'p4'])
  })

  it('hides packages that match nothing', () => {
    const visible = computeVisiblePackageIds(
      deepTree(),
      { ...noFilters, departmentFilter: 'team-x' },
      envWith(),
    )
    expect(visible.size).toBe(0)
  })

  it('stays fast for 2000 packages (NF-03)', () => {
    const packages = Array.from({ length: 2000 }, (_, i) => ({
      id: `p${i}`,
      modelRootId: 'm1',
      parentPackageId: i < 10 ? null : `p${Math.floor(i / 10) - 1}`,
    }))
    const data: ExplorerTreeData = {
      modelRoots: [{ id: 'm1' }],
      packages,
      views: [],
      elements: packages.map((p) => ({ packageId: p.id })),
    }
    const started = performance.now()
    planTreeLevels(data, state(), noFilters, envWith())
    expect(performance.now() - started).toBeLessThan(100)
  })
})
