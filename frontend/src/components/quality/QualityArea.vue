<script setup lang="ts">
import { computed, watch } from 'vue'
import { useWorkspaceStore } from '@/stores/workspace'
import OwnershipWorkspace from '@/components/governance/OwnershipWorkspace.vue'
import ConsistencyCheckPanel from '@/components/quality/ConsistencyCheckPanel.vue'
import ModelReviewList from '@/components/quality/ModelReviewList.vue'
import { resolveQualityTab, type QualityTab } from '@/utils/workspaceAreas'

/**
 * Area "Qualität" (REQ-IA-03 BN-40): tab "Verantwortung" (ownership and quality score), "Konsistenz-Check" and
 * "Reviews". The tab is part of the route (`/projects/:projectId/quality/:tab?`).
 */
type AssessTab = 'scores' | 'recommendation' | 'metadata' | 'exceptions' | 'history'

const props = defineProps<{
  tab?: string
  focusEntityId?: string | null
}>()

const emit = defineEmits<{
  'open-assess': [payload: { elementId: string; tab?: AssessTab }]
  'open-tech': [elementId: string]
  'open-capability': [elementId: string]
  'open-data': [elementId: string]
  'show-in-diagram': [payload: { entityKind: 'Element' | 'View'; entityId: string }]
  'show-in-model': []
}>()

const workspace = useWorkspaceStore()

const activeTab = computed<QualityTab>(() => resolveQualityTab(props.tab))

// BN-13: remember the tab so that the rail link reopens it.
watch(
  activeTab,
  (tab) => {
    workspace.areaState.quality.tab = tab
  },
  { immediate: true },
)

const tabs: Array<{ key: QualityTab; label: string }> = [
  { key: 'ownership', label: 'Verantwortung' },
  { key: 'consistency', label: 'Konsistenz-Check' },
  { key: 'reviews', label: 'Reviews' },
]
</script>

<template>
  <div class="quality-area">
    <nav class="quality-tabs" aria-label="Qualität">
      <template v-if="workspace.project">
        <router-link
          v-for="t in tabs"
          :key="t.key"
          :to="{ name: 'project-quality', params: { projectId: workspace.project.id, tab: t.key } }"
          class="quality-tab"
          :class="{ active: activeTab === t.key }"
          :aria-current="activeTab === t.key ? 'page' : undefined"
        >
          {{ t.label }}
        </router-link>
      </template>
    </nav>

    <OwnershipWorkspace
      v-if="activeTab === 'ownership'"
      :focus-entity-id="focusEntityId"
      @open-assess="emit('open-assess', $event)"
      @open-tech="emit('open-tech', $event)"
      @open-capability="emit('open-capability', $event)"
      @open-data="emit('open-data', $event)"
      @show-in-diagram="emit('show-in-diagram', $event)"
    />

    <div v-else-if="activeTab === 'consistency'" class="quality-page">
      <ConsistencyCheckPanel @show-in-model="emit('show-in-model')" />
    </div>

    <div v-else class="quality-page quality-page-fill">
      <ModelReviewList @select-element="workspace.selectElement($event, null)" />
    </div>
  </div>
</template>

<style scoped>
.quality-area {
  flex: 1;
  min-width: 0;
  min-height: 0;
  display: flex;
  flex-direction: column;
  background: var(--bg-app);
}

.quality-tabs {
  display: flex;
  gap: 4px;
  padding: 8px 20px 0;
  border-bottom: 1px solid var(--border);
  background: var(--bg-surface);
  flex-shrink: 0;
}

.quality-tab {
  padding: 8px 14px;
  font-size: 13px;
  font-weight: 600;
  color: var(--text-secondary);
  text-decoration: none;
  border-bottom: 2px solid transparent;
  margin-bottom: -1px;
}

.quality-tab:hover {
  color: var(--text-primary);
}

.quality-tab:focus-visible {
  outline: 2px solid var(--accent);
  outline-offset: -2px;
  border-radius: 4px;
}

.quality-tab.active {
  color: var(--accent);
  border-bottom-color: var(--accent);
}

.quality-page {
  flex: 1;
  min-height: 0;
  overflow-y: auto;
  padding: 16px 20px 28px;
  display: flex;
  flex-direction: column;
}

.quality-page-fill {
  overflow: hidden;
}
</style>
