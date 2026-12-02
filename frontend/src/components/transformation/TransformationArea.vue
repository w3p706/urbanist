<script setup lang="ts">
import { computed, defineAsyncComponent, watch } from 'vue'
import { useRoute } from 'vue-router'
import { useWorkspaceStore } from '@/stores/workspace'
import { useTransformationData } from '@/composables/useTransformationData'
import TransformationRoadmap from '@/components/transformation/TransformationRoadmap.vue'
import {
  TRANSFORMATION_TABS,
  TRANSFORMATION_TAB_LABELS,
  hasTransformationQuery,
  mergeTransformationQuery,
  parseTransformationQuery,
  resolveTransformationTab,
  serializeTransformationQuery,
  type TransformationTab,
} from '@/utils/transformation'
import { useRouter } from 'vue-router'

/**
 * Area "Transformation" (REQ-IA-06): what changes when, in which order and with which dependencies, across all
 * applications. Shows and links; the data is maintained where it already lives (portfolio detail page, inspector).
 * The tab, period, focus and filters are part of the URL (TR-02).
 */
const TransformationTarget = defineAsyncComponent(() => import('@/components/transformation/TransformationTarget.vue'))
const TransformationSuccessions = defineAsyncComponent(
  () => import('@/components/transformation/TransformationSuccessions.vue'),
)
const TransformationTransitions = defineAsyncComponent(
  () => import('@/components/transformation/TransformationTransitions.vue'),
)
const TransformationExceptions = defineAsyncComponent(
  () => import('@/components/transformation/TransformationExceptions.vue'),
)

const props = defineProps<{ tab?: string }>()

const emit = defineEmits<{ 'open-in-model': [payload: { elementId: string; section: boolean }] }>()

const route = useRoute()
const router = useRouter()
const workspace = useWorkspaceStore()
// Loads the portfolio once for all tabs
useTransformationData({ load: true })

const activeTab = computed<TransformationTab>(() => resolveTransformationTab(props.tab))

// BN-13: remember the tab so that the rail link reopens it
watch(
  activeTab,
  (tab) => {
    workspace.areaState.transformation.tab = tab
  },
  { immediate: true },
)

// BN-13: reopening the area without parameters restores the last period and filters; otherwise the URL is remembered
watch(
  () => route.query,
  (query) => {
    workspace.areaState.transformation.query = serializeTransformationQuery(parseTransformationQuery(query))
  },
)

if (!hasTransformationQuery(route.query) && Object.keys(workspace.areaState.transformation.query).length > 0) {
  const restored = parseTransformationQuery(workspace.areaState.transformation.query)
  void router.replace({
    name: route.name ?? undefined,
    params: route.params,
    query: mergeTransformationQuery(route.query, restored),
  })
}

/** Links of the tabs keep period, focus and filters (TR-02). */
function tabQuery() {
  const { syncPointId: _syncPointId, ...rest } = route.query as Record<string, unknown>
  return rest as Record<string, string>
}
</script>

<template>
  <div class="transformation-area">
    <nav class="tf-tabs" aria-label="Transformation">
      <template v-if="workspace.project">
        <router-link
          v-for="tab in TRANSFORMATION_TABS"
          :key="tab"
          :to="{ name: 'project-transformation', params: { projectId: workspace.project.id, tab }, query: tabQuery() }"
          class="tf-tab"
          :class="{ active: activeTab === tab }"
          :aria-current="activeTab === tab ? 'page' : undefined"
        >
          {{ TRANSFORMATION_TAB_LABELS[tab] }}
        </router-link>
      </template>
    </nav>

    <TransformationRoadmap v-if="activeTab === 'roadmap'" />
    <TransformationTarget v-else-if="activeTab === 'target'" />
    <TransformationSuccessions v-else-if="activeTab === 'successions'" />
    <TransformationTransitions v-else-if="activeTab === 'transitions'" @open-in-model="emit('open-in-model', $event)" />
    <TransformationExceptions v-else />
  </div>
</template>

<style scoped>
.transformation-area {
  flex: 1;
  min-width: 0;
  min-height: 0;
  display: flex;
  flex-direction: column;
  background: var(--bg-app);
}

.tf-tabs {
  display: flex;
  gap: 4px;
  padding: 8px 20px 0;
  border-bottom: 1px solid var(--border);
  background: var(--bg-surface);
  flex-shrink: 0;
}

.tf-tab {
  padding: 8px 14px;
  font-size: 13px;
  font-weight: 600;
  color: var(--text-secondary);
  text-decoration: none;
  border-bottom: 2px solid transparent;
  margin-bottom: -1px;
}

.tf-tab:hover {
  color: var(--text-primary);
}

.tf-tab:focus-visible {
  outline: 2px solid var(--accent);
  outline-offset: -2px;
  border-radius: 4px;
}

.tf-tab.active {
  color: var(--accent);
  border-bottom-color: var(--accent);
}
</style>
