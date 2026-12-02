import { useRouter } from 'vue-router'
import { useWorkspaceStore } from '@/stores/workspace'
import { areaRoute, type WorkspaceArea } from '@/utils/workspaceAreas'

/**
 * Navigation between the areas of the open workspace (REQ-IA-03). Returning to the model reopens the last active view
 * (BN-12): the route carries its short code.
 */
export function useWorkspaceNavigation() {
  const router = useRouter()
  const workspace = useWorkspaceStore()

  function areaLocation(area: WorkspaceArea, options: { tab?: string | null; query?: Record<string, string> } = {}) {
    const projectId = workspace.project?.id
    if (!projectId) return null
    return areaRoute(area, projectId, {
      ...options,
      shortCode: area === 'model' ? workspace.activeView?.shortCode : null,
    })
  }

  async function openArea(area: WorkspaceArea, options: { tab?: string | null; query?: Record<string, string> } = {}) {
    const location = areaLocation(area, options)
    if (!location) return
    await router.push(location)
  }

  /** `openArea('model')` that does not wait for the navigation (event handlers that continue to work in the model). */
  function openModel() {
    void openArea('model')
  }

  return { areaLocation, openArea, openModel }
}
