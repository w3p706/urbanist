<script setup lang="ts">
import { computed, ref } from 'vue'
import { useRouter } from 'vue-router'
import { RefreshCw, Search } from 'lucide-vue-next'
import EntityQualityCard from '@/components/governance/EntityQualityCard.vue'
import AskAiButton from '@/components/ui/AskAiButton.vue'
import {
  OWNER_CATEGORY_LABELS,
  QUALITY_LEVEL_LABELS,
  type MyOwnedEntitiesDto,
  type OwnedEntityItemDto,
  type OwnerCategory,
  type QualityLevel,
} from '@/types/models'

const props = defineProps<{
  data: MyOwnedEntitiesDto | null
  loading: boolean
}>()

const emit = defineEmits<{
  reload: []
}>()

const router = useRouter()

const projectFilter = ref<'all' | string>('all')
const categoryFilter = ref<'all' | OwnerCategory>('all')
const qualityFilter = ref<'all' | 'issues' | QualityLevel>('all')
const searchQuery = ref('')

const items = computed(() => {
  const q = searchQuery.value.trim().toLowerCase()
  return (props.data?.items ?? []).filter((i) => {
    if (projectFilter.value !== 'all' && i.projectId !== projectFilter.value) return false
    if (categoryFilter.value !== 'all' && i.category !== categoryFilter.value) return false
    if (qualityFilter.value === 'issues' && i.issues.length === 0) return false
    if (qualityFilter.value !== 'all' && qualityFilter.value !== 'issues' && i.qualityLevel !== qualityFilter.value)
      return false
    if (q && !`${i.title} ${i.packagePath} ${i.projectName ?? ''}`.toLowerCase().includes(q)) return false
    return true
  })
})

function openInProject(item: OwnedEntityItemDto) {
  void router.push({
    name: 'project-quality',
    params: { projectId: item.projectId, tab: 'ownership' },
    query: { entityId: item.entityId },
  })
}

function askPrompt(item: OwnedEntityItemDto): string {
  return item.issues.length > 0
    ? `Was sollte ich bei „${item.title}“ zuerst verbessern?`
    : `Gib mir einen kurzen Überblick über „${item.title}“.`
}
</script>

<template>
  <section class="my-owned" aria-label="Meine Entitäten">
    <div v-if="data" class="mo-summary">
      <div class="mo-kpi">
        <span class="v">{{ data.totalCount }}</span><span class="l">Entitäten</span>
      </div>
      <div class="mo-kpi">
        <span class="v">{{ data.totalCount > 0 ? `${data.averageQuality} %` : '–' }}</span><span class="l">Ø Qualität</span>
      </div>
      <div class="mo-kpi" :class="{ warn: data.criticalCount > 0 }">
        <span class="v">{{ data.criticalCount }}</span><span class="l">Kritisch</span>
      </div>
      <div class="mo-kpi" :class="{ warn: data.openIssueCount > 0 }">
        <span class="v">{{ data.openIssueCount }}</span><span class="l">Offene Mängel</span>
      </div>
    </div>

    <div class="mo-filters">
      <label class="search-field">
        <Search :size="13" />
        <input v-model="searchQuery" type="search" class="form-input" placeholder="Suchen …" />
      </label>
      <select v-model="projectFilter" class="form-select" aria-label="Workspace filtern">
        <option value="all">Alle Workspaces</option>
        <option v-for="p in data?.projects ?? []" :key="p.projectId" :value="p.projectId">
          {{ p.projectName }} ({{ p.entityCount }})
        </option>
      </select>
      <select v-model="categoryFilter" class="form-select" aria-label="Kategorie filtern">
        <option value="all">Alle Kategorien</option>
        <option v-for="(label, key) in OWNER_CATEGORY_LABELS" :key="key" :value="key">{{ label }}</option>
      </select>
      <select v-model="qualityFilter" class="form-select" aria-label="Qualität filtern">
        <option value="all">Alle Qualitätsstufen</option>
        <option value="issues">Nur mit Mängeln</option>
        <option value="Critical">{{ QUALITY_LEVEL_LABELS.Critical }}</option>
        <option value="NeedsAttention">{{ QUALITY_LEVEL_LABELS.NeedsAttention }}</option>
        <option value="Good">{{ QUALITY_LEVEL_LABELS.Good }}</option>
      </select>
      <button class="btn btn-secondary btn-sm" type="button" :disabled="loading" @click="emit('reload')">
        <RefreshCw :size="13" /> Aktualisieren
      </button>
    </div>

    <div v-if="loading && !data" class="loading-box">Eigene Entitäten werden geladen …</div>

    <div v-else-if="(data?.totalCount ?? 0) === 0" class="empty-state">
      <h3>Noch keine Entitäten zugewiesen</h3>
      <p>
        Sobald du in einem Workspace als verantwortlicher Owner für eine Applikation, Technologie, Capability,
        einen Prozess oder eine View eingetragen wirst, erscheint die Entität hier – workspaceübergreifend.
      </p>
    </div>

    <div v-else-if="items.length === 0" class="empty-state">
      <p>Keine Entitäten für die aktuellen Filter.</p>
    </div>

    <ul v-else class="mo-list">
      <li v-for="item in items" :key="`${item.projectId}-${item.entityId}`">
        <EntityQualityCard :item="item" @changed="emit('reload')" @open="openInProject(item)">
          <template #header-extra>
            <AskAiButton
              :label="item.title"
              :prompt="askPrompt(item)"
              :focus="{ source: 'owned-entity', label: item.title, projectId: item.projectId, entityId: item.entityId }"
            />
          </template>
        </EntityQualityCard>
      </li>
    </ul>
  </section>
</template>

<style scoped>
.my-owned {
  display: flex;
  flex-direction: column;
  gap: 14px;
}

.mo-summary {
  display: grid;
  grid-template-columns: repeat(4, minmax(0, 1fr));
  gap: 10px;
}

.mo-kpi {
  display: flex;
  flex-direction: column;
  padding: 12px 14px;
  border: 1px solid var(--border);
  border-radius: var(--radius-lg);
  background: var(--bg-surface);
  box-shadow: var(--shadow-xs);
}

.mo-kpi .v {
  font-size: 20px;
  font-weight: 700;
  font-variant-numeric: tabular-nums;
}

.mo-kpi .l {
  font-size: 12px;
  color: var(--text-secondary);
}

.mo-kpi.warn .v {
  color: var(--warning);
}

.mo-filters {
  display: flex;
  flex-wrap: wrap;
  gap: 8px;
  align-items: center;
}

.mo-filters .form-select {
  width: auto;
  min-width: 160px;
}

.search-field {
  position: relative;
  display: inline-flex;
  align-items: center;
}

.search-field svg {
  position: absolute;
  left: 8px;
  color: var(--text-muted);
}

.search-field .form-input {
  padding-left: 26px;
  width: 220px;
}

.mo-list {
  list-style: none;
  margin: 0;
  padding: 0;
  display: grid;
  grid-template-columns: repeat(auto-fill, minmax(420px, 1fr));
  gap: 12px;
}

@media (max-width: 900px) {
  .mo-summary {
    grid-template-columns: repeat(2, minmax(0, 1fr));
  }

  .mo-list {
    grid-template-columns: 1fr;
  }
}
</style>
