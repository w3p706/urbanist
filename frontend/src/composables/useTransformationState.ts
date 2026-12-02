import { computed } from 'vue'
import { useRoute, useRouter } from 'vue-router'
import { useWorkspaceStore } from '@/stores/workspace'
import {
  mergeTransformationQuery,
  parseTransformationQuery,
  serializeTransformationQuery,
  type TransformationQueryState,
} from '@/utils/transformation'

/**
 * Period, focus, perspective and filters of the area "Transformation" live in the URL (REQ-IA-06 TR-02), so that a copied
 * link shows the same view. The last state is also kept in the workspace store so that the rail link reopens it (BN-13).
 */
export function useTransformationState() {
  const route = useRoute()
  const router = useRouter()
  const workspace = useWorkspaceStore()

  const state = computed<TransformationQueryState>(() => parseTransformationQuery(route.query))

  function update(patch: Partial<TransformationQueryState>) {
    const next = { ...state.value, ...patch }
    workspace.areaState.transformation.query = serializeTransformationQuery(next)
    void router.replace({
      name: route.name ?? undefined,
      params: route.params,
      query: mergeTransformationQuery(route.query, next),
    })
  }

  return { state, update }
}
