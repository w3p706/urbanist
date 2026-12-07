import { computed } from 'vue'
import { useRoute, useRouter } from 'vue-router'
import { useWorkspaceStore } from '@/stores/workspace'
import { parsePortfolioFilters, serializePortfolioFilters } from '@/utils/portfolioFilters'
import {
  applicationDetailLocation,
  capabilityDetailLocation,
  dataObjectDetailLocation,
  portfolioSubpageLocation,
  technologyDetailLocation,
  type ElementDetailTabId,
  type PortfolioSubpage,
} from '@/utils/portfolioRoutes'

/**
 * Navigation inside the area "Portfolio" (REQ-IA-08 PF-33, PF-46, PF-48). The filters travel with every link, so
 * "← Liste" and the browser back button end on the same filtered, sorted list.
 */
export function usePortfolioNavigation() {
  const route = useRoute()
  const router = useRouter()
  const workspace = useWorkspaceStore()

  const projectId = computed(() => workspace.project?.id ?? '')
  const filterQuery = computed(() => serializePortfolioFilters(parsePortfolioFilters(route.query)))

  function openApplication(elementId: string, tab: ElementDetailTabId | null = null) {
    if (!projectId.value) return
    workspace.areaState.portfolio.lastOpenedElementId = elementId
    workspace.selectElement(elementId, null)
    void router.push(applicationDetailLocation(projectId.value, elementId, tab, filterQuery.value))
  }

  /** Switch between the detail pages of the short list or ‹ › without adding a history entry per step. */
  function replaceApplication(elementId: string, tab: ElementDetailTabId | null = null) {
    if (!projectId.value) return
    workspace.areaState.portfolio.lastOpenedElementId = elementId
    workspace.selectElement(elementId, null)
    void router.replace(applicationDetailLocation(projectId.value, elementId, tab, filterQuery.value))
  }

  function openTechnology(elementId: string, tab: ElementDetailTabId | null = null) {
    if (!projectId.value) return
    workspace.areaState.portfolio.lastOpenedElementId = elementId
    workspace.selectElement(elementId, null)
    void router.push(technologyDetailLocation(projectId.value, elementId, tab, filterQuery.value))
  }

  function replaceTechnology(elementId: string, tab: ElementDetailTabId | null = null) {
    if (!projectId.value) return
    workspace.areaState.portfolio.lastOpenedElementId = elementId
    workspace.selectElement(elementId, null)
    void router.replace(technologyDetailLocation(projectId.value, elementId, tab, filterQuery.value))
  }

  function openSubpage(sub: PortfolioSubpage, query: Record<string, string> = filterQuery.value) {
    if (!projectId.value) return
    void router.push(portfolioSubpageLocation(projectId.value, sub, query))
  }

  function openCapability(elementId: string, tab: ElementDetailTabId | null = null) {
    if (!projectId.value) return
    workspace.areaState.portfolio.lastOpenedElementId = elementId
    workspace.selectElement(elementId, null)
    void router.push(capabilityDetailLocation(projectId.value, elementId, tab, filterQuery.value))
  }

  function replaceCapability(elementId: string, tab: ElementDetailTabId | null = null) {
    if (!projectId.value) return
    workspace.areaState.portfolio.lastOpenedElementId = elementId
    workspace.selectElement(elementId, null)
    void router.replace(capabilityDetailLocation(projectId.value, elementId, tab, filterQuery.value))
  }

  function openDataObject(elementId: string, tab: ElementDetailTabId | null = null) {
    if (!projectId.value) return
    workspace.areaState.portfolio.lastOpenedElementId = elementId
    workspace.selectElement(elementId, null)
    void router.push(dataObjectDetailLocation(projectId.value, elementId, tab, filterQuery.value))
  }

  function replaceDataObject(elementId: string, tab: ElementDetailTabId | null = null) {
    if (!projectId.value) return
    workspace.areaState.portfolio.lastOpenedElementId = elementId
    workspace.selectElement(elementId, null)
    void router.replace(dataObjectDetailLocation(projectId.value, elementId, tab, filterQuery.value))
  }

  return {
    projectId,
    filterQuery,
    openDataObject,
    replaceDataObject,
    openApplication,
    replaceApplication,
    openTechnology,
    replaceTechnology,
    openCapability,
    replaceCapability,
    openSubpage,
  }
}
