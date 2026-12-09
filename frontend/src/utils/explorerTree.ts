/**
 * Pure rules of the model explorer tree (REQ-IA-02): which packages the active filters show and which nodes the
 * buttons "Eine Ebene aufklappen / zuklappen" (MO-05) open or close.
 *
 * Level 1 are the models (`ModelRoot`), level 2 their packages, level 3 their sub-packages and so on. Elements and
 * views are leaves and never opened or closed. A node is *visible* when all its ancestors are open and it passes the
 * filters. Opening always acts on the topmost level that still has closed visible nodes, closing on the lowest level
 * that still has open visible nodes.
 */

export interface ExplorerRootLike {
  id: string
}

export interface ExplorerPackageLike {
  id: string
  modelRootId: string
  parentPackageId: string | null
}

export interface ExplorerViewLike {
  packageId: string
  status?: string | null
  ownerUserId?: string | null
}

export interface ExplorerElementLike {
  packageId: string
  ownerUserId?: string | null
}

export interface ExplorerTreeData {
  modelRoots: readonly ExplorerRootLike[]
  packages: readonly ExplorerPackageLike[]
  views: readonly ExplorerViewLike[]
  elements: readonly ExplorerElementLike[]
}

export interface ExplorerTreeState {
  /** `true` = model collapsed (models are open by default). */
  collapsedModelRootIds: Readonly<Record<string, boolean | undefined>>
  /** `true` = package expanded (packages are closed by default). */
  expandedPackageIds: Readonly<Record<string, boolean | undefined>>
}

export interface ExplorerFilters {
  /** `all` | `mine` | team id */
  departmentFilter: string
  /** `all` | view status */
  viewStatusFilter: string
  ownedByMe: boolean
  viewpointActive?: boolean
}

export interface ExplorerFilterEnv {
  /** Team that maintains the package (own or inherited), `null` when nobody does. */
  effectiveOwnerTeamId: (packageId: string) => string | null
  editableTeamIds: ReadonlySet<string>
  canEdit: boolean
  isOwnedByMe: (ownerUserId: string | null | undefined) => boolean
}

export interface TreeLevelTargets {
  rootIds: string[]
  packageIds: string[]
}

export interface TreeLevelPlan {
  /** Level the next "aufklappen" opens, `null` when everything visible is open. */
  expandLevel: number | null
  expand: TreeLevelTargets
  /** Level the next "zuklappen" closes, `null` when everything is closed. */
  collapseLevel: number | null
  collapse: TreeLevelTargets
}

export function packageMatchesDepartmentFilter(
  packageId: string,
  filters: Pick<ExplorerFilters, 'departmentFilter'>,
  env: ExplorerFilterEnv,
): boolean {
  const filter = filters.departmentFilter
  if (filter === 'all') return true
  const teamId = env.effectiveOwnerTeamId(packageId)
  if (filter === 'mine') {
    if (teamId) return env.editableTeamIds.has(teamId)
    return env.canEdit
  }
  return teamId === filter
}

export function viewMatchesExplorerFilters(
  view: ExplorerViewLike,
  filters: ExplorerFilters,
  env: ExplorerFilterEnv,
): boolean {
  if (filters.ownedByMe && !env.isOwnedByMe(view.ownerUserId)) return false
  if (filters.viewStatusFilter === 'all') return true
  return (view.status ?? 'Draft') === filters.viewStatusFilter
}

interface Index {
  childPackages: Map<string, ExplorerPackageLike[]>
  topPackages: Map<string, ExplorerPackageLike[]>
  views: Map<string, ExplorerViewLike[]>
  elements: Map<string, ExplorerElementLike[]>
}

function buildIndex(data: ExplorerTreeData): Index {
  const index: Index = {
    childPackages: new Map(),
    topPackages: new Map(),
    views: new Map(),
    elements: new Map(),
  }
  const push = <T>(map: Map<string, T[]>, key: string, value: T) => {
    const list = map.get(key)
    if (list) list.push(value)
    else map.set(key, [value])
  }
  for (const pkg of data.packages) {
    if (pkg.parentPackageId) push(index.childPackages, pkg.parentPackageId, pkg)
    else push(index.topPackages, pkg.modelRootId, pkg)
  }
  for (const view of data.views) push(index.views, view.packageId, view)
  for (const el of data.elements) push(index.elements, el.packageId, el)
  return index
}

/**
 * Same rules as the nodes of the explorer render them: a package is shown when its subtree passes the department and
 * status filter and, with "Nur meine Entitäten", contains an entity owned by the person.
 */
function createVisibility(index: Index, filters: ExplorerFilters, env: ExplorerFilterEnv) {
  const hasStatusFilter = filters.viewStatusFilter !== 'all'
  const matchesCache = new Map<string, boolean>()
  const ownedCache = new Map<string, boolean>()

  function subtreeMatchesFilters(packageId: string): boolean {
    const cached = matchesCache.get(packageId)
    if (cached !== undefined) return cached
    let result = false
    const deptOk = packageMatchesDepartmentFilter(packageId, filters, env)
    if (deptOk && !hasStatusFilter) {
      result = true
    } else if (deptOk && (index.views.get(packageId) ?? []).some((v) => viewMatchesExplorerFilters(v, filters, env))) {
      result = true
    } else {
      result = (index.childPackages.get(packageId) ?? []).some((c) => subtreeMatchesFilters(c.id))
    }
    matchesCache.set(packageId, result)
    return result
  }

  function subtreeHasOwnedEntity(packageId: string): boolean {
    const cached = ownedCache.get(packageId)
    if (cached !== undefined) return cached
    const result =
      (index.elements.get(packageId) ?? []).some((e) => env.isOwnedByMe(e.ownerUserId)) ||
      (index.views.get(packageId) ?? []).some((v) => env.isOwnedByMe(v.ownerUserId)) ||
      (index.childPackages.get(packageId) ?? []).some((c) => subtreeHasOwnedEntity(c.id))
    ownedCache.set(packageId, result)
    return result
  }

  const viewpointCache = new Map<string, boolean>()
  function subtreeHasViewpointContent(packageId: string): boolean {
    const cached = viewpointCache.get(packageId)
    if (cached !== undefined) return cached

    const result = (index.elements.get(packageId) ?? []).some((e) =>
      !filters.ownedByMe || env.isOwnedByMe(e.ownerUserId),
    ) || (index.views.get(packageId) ?? []).some((v) => viewMatchesExplorerFilters(v, filters, env)) ||
      (index.childPackages.get(packageId) ?? []).some((child) => subtreeHasViewpointContent(child.id))
    viewpointCache.set(packageId, result)
    return result
  }

  return {
    isPackageVisible(packageId: string): boolean {
      return subtreeMatchesFilters(packageId) &&
        (!filters.ownedByMe || subtreeHasOwnedEntity(packageId)) &&
        (!filters.viewpointActive || subtreeHasViewpointContent(packageId))
    },
  }
}

/** Ids of all packages the active filters show (one pass over the tree, so it stays cheap for thousands of nodes). */
export function computeVisiblePackageIds(
  data: ExplorerTreeData,
  filters: ExplorerFilters,
  env: ExplorerFilterEnv,
): Set<string> {
  const { isPackageVisible } = createVisibility(buildIndex(data), filters, env)
  const result = new Set<string>()
  for (const pkg of data.packages) {
    if (isPackageVisible(pkg.id)) result.add(pkg.id)
  }
  return result
}

/** Plans what the buttons "Eine Ebene aufklappen / zuklappen" do for the current state and filters. */
export function planTreeLevels(
  data: ExplorerTreeData,
  state: ExplorerTreeState,
  filters: ExplorerFilters,
  env: ExplorerFilterEnv,
): TreeLevelPlan {
  const index = buildIndex(data)
  const { isPackageVisible } = createVisibility(index, filters, env)

  const closedByLevel = new Map<number, TreeLevelTargets>()
  const openByLevel = new Map<number, TreeLevelTargets>()

  const bucket = (map: Map<number, TreeLevelTargets>, level: number): TreeLevelTargets => {
    let entry = map.get(level)
    if (!entry) {
      entry = { rootIds: [], packageIds: [] }
      map.set(level, entry)
    }
    return entry
  }

  const visitPackages = (packages: ExplorerPackageLike[], level: number) => {
    for (const pkg of packages) {
      if (!isPackageVisible(pkg.id)) continue
      const children = (index.childPackages.get(pkg.id) ?? []).filter((c) => isPackageVisible(c.id))
      const hasContent =
        children.length > 0 ||
        (index.views.get(pkg.id) ?? []).some((v) => viewMatchesExplorerFilters(v, filters, env)) ||
        (index.elements.get(pkg.id) ?? []).some((e) => !filters.ownedByMe || env.isOwnedByMe(e.ownerUserId))
      if (!hasContent) continue
      const isOpen = Boolean(state.expandedPackageIds[pkg.id])
      bucket(isOpen ? openByLevel : closedByLevel, level).packageIds.push(pkg.id)
      if (isOpen) visitPackages(children, level + 1)
    }
  }

  for (const root of data.modelRoots) {
    const top = (index.topPackages.get(root.id) ?? []).filter((p) => isPackageVisible(p.id))
    if (top.length === 0) continue
    const isOpen = !state.collapsedModelRootIds[root.id]
    bucket(isOpen ? openByLevel : closedByLevel, 1).rootIds.push(root.id)
    if (isOpen) visitPackages(top, 2)
  }

  const expandLevel = closedByLevel.size > 0 ? Math.min(...closedByLevel.keys()) : null
  const collapseLevel = openByLevel.size > 0 ? Math.max(...openByLevel.keys()) : null
  const none: TreeLevelTargets = { rootIds: [], packageIds: [] }
  return {
    expandLevel,
    expand: expandLevel === null ? none : closedByLevel.get(expandLevel)!,
    collapseLevel,
    collapse: collapseLevel === null ? none : openByLevel.get(collapseLevel)!,
  }
}
