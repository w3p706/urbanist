import { computed, watch } from 'vue'
import { useRoute, useRouter } from 'vue-router'
import { useWorkspaceStore } from '@/stores/workspace'
import {
  PORTFOLIO_FILTER_QUERY_KEYS,
  countApplicationNeeds,
  countTechnologyNeeds,
  filterApplications,
  filterTechnologies,
  mergePortfolioFilterQuery,
  parsePortfolioFilters,
  redundantCapabilityIdSet,
  serializePortfolioFilters,
  createPortfolioFilterState,
  type ApplicationFilterContext,
  type PortfolioFilterState,
} from '@/utils/portfolioFilters'
import { compareSortValues, formatSort, parseSort, type SortSpec } from '@/utils/dataTableColumns'
import {
  DEFAULT_APPLICATION_SORT,
  applicationSortValue,
  technologySortValue,
  type SortContext,
} from '@/utils/portfolioColumns'
import {
  countCapabilityNeeds,
  filterCapabilities,
  type CapabilityFilterContext,
} from '@/utils/capabilityPortfolio'
import { DEFAULT_DATA_SORT, countDataNeeds, dataSortValue, filterDataObjects } from '@/utils/dataPortfolio'
import type {
  ApplicationPortfolioItemDto,
  CapabilityPortfolioItemDto,
  DataObjectPortfolioItemDto,
  TechnologyPortfolioItemDto,
} from '@/types/models'

/**
 * Filter state of the area "Portfolio" (REQ-IA-08 PF-20 … PF-22). The URL is the source of truth, so a filtered list is
 * shareable and the overview, the list and the detail page share the same filters. The last state is remembered per
 * workspace and restored when the area is reopened without filter parameters (BN-13).
 */
export function usePortfolioFilters() {
  const route = useRoute()
  const router = useRouter()
  const workspace = useWorkspaceStore()

  const state = computed<PortfolioFilterState>(() => parsePortfolioFilters(route.query))

  const hasFilterQuery = (query: Record<string, unknown>) =>
    PORTFOLIO_FILTER_QUERY_KEYS.some((key) => query[key] !== undefined)

  function update(patch: Partial<PortfolioFilterState>) {
    const next = { ...state.value, ...patch }
    workspace.areaState.portfolio.filterQuery = serializePortfolioFilters(next)
    void router.replace({ query: mergePortfolioFilterQuery(route.query, next) })
  }

  function reset() {
    const cleared = createPortfolioFilterState()
    // The sort is a property of the list, not a filter: "Alle zurücksetzen" keeps it.
    cleared.sort = state.value.sort
    update(cleared)
  }

  /** Puts the remembered filters into a URL without filter parameters (reopening the area). */
  function restoreRemembered() {
    const remembered = workspace.areaState.portfolio.filterQuery
    if (hasFilterQuery(route.query) || Object.keys(remembered).length === 0) return
    void router.replace({ query: { ...route.query, ...remembered } })
  }

  // Remember what the URL says, also when the filters come from a link.
  watch(
    () => route.query,
    (query) => {
      if (hasFilterQuery(query)) {
        workspace.areaState.portfolio.filterQuery = serializePortfolioFilters(parsePortfolioFilters(query))
      }
    },
    { immediate: true },
  )

  const activePlateauId = computed(() => workspace.portfolioConfig?.activePlateauElementId ?? null)
  /** Plateau of the personal target-state filter: the chosen one, otherwise the active target state (PF-04). */
  const plateauId = computed(() => state.value.plateau ?? activePlateauId.value)
  const plateauTitle = computed(() => {
    const id = plateauId.value
    if (!id) return null
    return workspace.portfolioPlateaus.find((p) => p.elementId === id)?.title ?? null
  })
  const differsFromActivePlateau = computed(
    () => Boolean(state.value.plateau) && state.value.plateau !== activePlateauId.value,
  )

  function matchesDepartment(packageId: string): boolean {
    const deptFilter = workspace.departmentFilter
    if (deptFilter === 'all') return true
    const owner = workspace.getEffectivePackageOwner(packageId)
    if (deptFilter === 'mine') return !owner.teamId || workspace.editableTeamIdSet.has(owner.teamId)
    return owner.teamId === deptFilter
  }

  const redundantCapabilities = computed(() => workspace.portfolioCapabilityCoverage.filter((c) => c.isRedundant))

  const applicationContext = computed<ApplicationFilterContext>(() => ({
    plateauId: plateauId.value,
    redundantCapabilityIds: redundantCapabilityIdSet(workspace.portfolioCapabilityCoverage),
    matchesDepartment,
  }))

  const sort = computed<SortSpec>(() => parseSort(state.value.sort, DEFAULT_APPLICATION_SORT))
  const sortContext = computed<SortContext>(() => ({
    config: workspace.portfolioConfig,
    plateauId: plateauId.value,
  }))

  function setSort(next: SortSpec) {
    update({ sort: next.key === DEFAULT_APPLICATION_SORT.key && next.dir === 'asc' ? '' : formatSort(next) })
  }

  function sortApplications(items: ApplicationPortfolioItemDto[]): ApplicationPortfolioItemDto[] {
    const { key, dir } = sort.value
    return [...items].sort((a, b) => {
      const result = compareSortValues(
        applicationSortValue(a, key, sortContext.value),
        applicationSortValue(b, key, sortContext.value),
        dir,
      )
      return result !== 0 ? result : a.title.localeCompare(b.title, 'de')
    })
  }

  function sortTechnologies(items: TechnologyPortfolioItemDto[]): TechnologyPortfolioItemDto[] {
    const { key, dir } = parseSort(state.value.sort, { key: 'title', dir: 'asc' })
    return [...items].sort((a, b) => {
      const result = compareSortValues(technologySortValue(a, key), technologySortValue(b, key), dir)
      return result !== 0 ? result : a.title.localeCompare(b.title, 'de')
    })
  }

  const filteredApplications = computed(() =>
    filterApplications(workspace.portfolioItems, state.value, applicationContext.value),
  )
  const sortedApplications = computed(() => sortApplications(filteredApplications.value))

  const filteredTechnologies = computed(() =>
    filterTechnologies(workspace.portfolioTechnologies, state.value, { matchesDepartment }),
  )
  const sortedTechnologies = computed(() => sortTechnologies(filteredTechnologies.value))

  const capabilityContext = computed<CapabilityFilterContext>(() => ({
    plateauId: plateauId.value,
    matchesDepartment,
  }))

  const filteredCapabilities = computed<CapabilityPortfolioItemDto[]>(() =>
    filterCapabilities(workspace.portfolioCapabilities, state.value, capabilityContext.value),
  )

  const capabilityNeedsCount = computed(() =>
    countCapabilityNeeds(workspace.portfolioCapabilities, state.value, capabilityContext.value),
  )

  const dataItems = computed<DataObjectPortfolioItemDto[]>(() => workspace.dataPortfolio?.items ?? [])
  const filteredDataObjects = computed(() => filterDataObjects(dataItems.value, state.value, { matchesDepartment }))
  const sortedDataObjects = computed(() => {
    const { key, dir } = parseSort(state.value.sort, DEFAULT_DATA_SORT)
    return [...filteredDataObjects.value].sort((a, b) => {
      const result = compareSortValues(dataSortValue(a, key), dataSortValue(b, key), dir)
      return result !== 0 ? result : a.title.localeCompare(b.title, 'de')
    })
  })
  const dataNeedsCount = computed(() => countDataNeeds(dataItems.value, state.value, { matchesDepartment }))

  /** "Pflegebedarf (n)": objects of the current list with open fields (PF-21), one counter per list. */
  const applicationNeedsCount = computed(() =>
    countApplicationNeeds(workspace.portfolioItems, state.value, applicationContext.value),
  )
  const technologyNeedsCount = computed(() =>
    countTechnologyNeeds(workspace.portfolioTechnologies, state.value, { matchesDepartment }),
  )

  return {
    state,
    update,
    reset,
    restoreRemembered,
    plateauId,
    plateauTitle,
    activePlateauId,
    differsFromActivePlateau,
    redundantCapabilities,
    applicationContext,
    sort,
    setSort,
    sortApplications,
    filteredApplications,
    sortedApplications,
    filteredTechnologies,
    sortedTechnologies,
    capabilityContext,
    filteredCapabilities,
    capabilityNeedsCount,
    dataItems,
    filteredDataObjects,
    sortedDataObjects,
    dataNeedsCount,
    applicationNeedsCount,
    technologyNeedsCount,
  }
}
