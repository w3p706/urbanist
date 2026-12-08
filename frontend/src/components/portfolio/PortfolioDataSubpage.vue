<script setup lang="ts">
import { computed, onMounted, watch } from 'vue'
import { Grid3x3, List, Map as MapIcon, Network, RotateCcw, Search } from 'lucide-vue-next'
import DataLandscapeView from '@/components/portfolio/DataLandscapeView.vue'
import CrudMatrixView from '@/components/portfolio/CrudMatrixView.vue'
import PortfolioDataObjectList from '@/components/portfolio/PortfolioDataObjectList.vue'
import InformationFlowView from '@/components/portfolio/InformationFlowView.vue'
import { usePortfolioFilters } from '@/composables/usePortfolioFilters'
import { useToastStore } from '@/stores/toast'
import { useWorkspaceStore } from '@/stores/workspace'
import { ALL_DATA_CLASSIFICATIONS, DATA_CLASSIFICATION_LABELS, type DataClassification, type DataLevel } from '@/types/models'
import { hasActiveDataFilter, hasActiveFlowFilter } from '@/utils/dataPortfolio'
import { INFORMATION_FLOW_SOURCES, type DataSubViewMode } from '@/utils/portfolioFilters'

/**
 * Sub page Portfolio › Daten: landscape heatmap, CRUD matrix and list of the business and data objects of the workspace.
 * The filters live in the URL like on the other sub pages, the data comes lazily from `/portfolio/data`.
 */
const emit = defineEmits<{
  'open-impact': [elementId: string]
  'show-in-model': [elementId: string]
}>()

const workspace = useWorkspaceStore()
const toast = useToastStore()
const filters = usePortfolioFilters()

const subView = computed(() => filters.state.value.dview)
const hasFilter = computed(() =>
  subView.value === 'flow' ? hasActiveFlowFilter(filters.state.value) : hasActiveDataFilter(filters.state.value),
)

async function load(force = false) {
  try {
    await workspace.ensureDataPortfolioLoaded(filters.state.value.daxis, force)
  } catch (err) {
    toast.error(err instanceof Error ? err.message : 'Datenportfolio konnte nicht geladen werden.')
  }
}

onMounted(() => void load())

// The CRUD matrix columns depend on the axis → load the other axis on demand
watch(
  () => filters.state.value.daxis,
  (axis) => {
    if (workspace.dataPortfolioAxis !== axis) void load(true)
  },
)

function setSubView(mode: DataSubViewMode) {
  filters.update({ dview: mode })
}

function resetFilters() {
  filters.update({
    q: '',
    dlevel: null,
    dclass: null,
    personal: false,
    conflicts: false,
    missing: false,
    ...(subView.value === 'flow'
      ? {
          ifsrc: [...INFORMATION_FLOW_SOURCES],
          ifdiag: 'all',
          iflife: false,
          iflinked: false,
          focus: null,
        }
      : {}),
  })
}

const summary = computed(() => workspace.dataPortfolio?.summary ?? null)
</script>

<template>
  <div class="data-subpage">
    <div class="data-filter-bar">
      <div class="data-view-switcher" role="tablist" aria-label="Datenansicht">
        <button
          type="button"
          role="tab"
          class="data-view-tab"
          :class="{ active: subView === 'map' }"
          :aria-selected="subView === 'map'"
          @click="setSubView('map')"
        >
          <MapIcon :size="14" />
          Landkarte
        </button>
        <button
          type="button"
          role="tab"
          class="data-view-tab"
          :class="{ active: subView === 'crud' }"
          :aria-selected="subView === 'crud'"
          @click="setSubView('crud')"
        >
          <Grid3x3 :size="14" />
          CRUD-Matrix
        </button>
        <button
          type="button"
          role="tab"
          class="data-view-tab"
          :class="{ active: subView === 'list' }"
          :aria-selected="subView === 'list'"
          @click="setSubView('list')"
        >
          <List :size="14" />
          Liste
        </button>
        <button
          type="button"
          role="tab"
          class="data-view-tab"
          :class="{ active: subView === 'flow' }"
          :aria-selected="subView === 'flow'"
          @click="setSubView('flow')"
        >
          <Network :size="14" />
          Informationsfluss
        </button>
      </div>

      <div class="data-filters-row">
        <label class="data-search-box">
          <Search :size="14" class="data-search-ico" />
          <input
            type="search"
            class="data-search-input"
            placeholder="Objekt, Applikation, Prozess suchen …"
            :value="filters.state.value.q"
            @input="filters.update({ q: ($event.target as HTMLInputElement).value })"
          />
        </label>

        <select
          class="data-filter-select"
          aria-label="Ebene"
          :value="filters.state.value.dlevel ?? ''"
          @change="filters.update({ dlevel: (($event.target as HTMLSelectElement).value || null) as DataLevel | null })"
        >
          <option value="">Alle Ebenen</option>
          <option value="BO">Business Objects</option>
          <option value="DO">Data Objects</option>
        </select>

        <select
          class="data-filter-select"
          aria-label="Klassifikation"
          :value="filters.state.value.dclass ?? ''"
          @change="filters.update({ dclass: (($event.target as HTMLSelectElement).value || null) as DataClassification | null })"
        >
          <option value="">Alle Klassifikationen</option>
          <option v-for="c in ALL_DATA_CLASSIFICATIONS" :key="c" :value="c">{{ DATA_CLASSIFICATION_LABELS[c] }}</option>
        </select>

        <button
          type="button"
          class="data-toggle"
          :class="{ active: filters.state.value.personal }"
          :aria-pressed="filters.state.value.personal"
          @click="filters.update({ personal: !filters.state.value.personal })"
        >
          Nur Personendaten<span v-if="summary"> ({{ summary.personalDataCount }})</span>
        </button>

        <button
          type="button"
          class="data-toggle"
          :class="{ active: filters.state.value.conflicts }"
          :aria-pressed="filters.state.value.conflicts"
          @click="filters.update({ conflicts: !filters.state.value.conflicts })"
        >
          Nur Konflikte<span v-if="summary"> ({{ summary.conflictCount }})</span>
        </button>

        <button
          type="button"
          class="data-toggle needs"
          :class="{ active: filters.state.value.missing }"
          :aria-pressed="filters.state.value.missing"
          @click="filters.update({ missing: !filters.state.value.missing })"
        >
          Pflegebedarf ({{ filters.dataNeedsCount.value }})
        </button>

        <button v-if="hasFilter" type="button" class="data-reset-btn" title="Filter zurücksetzen" @click="resetFilters">
          <RotateCcw :size="13" />
          Zurücksetzen
        </button>
      </div>
    </div>

    <InformationFlowView
      v-if="subView === 'flow'"
      @open-impact="emit('open-impact', $event)"
      @show-in-model="emit('show-in-model', $event)"
    />
    <div v-else-if="workspace.dataPortfolioLoading && !workspace.dataPortfolio" class="data-loading">
      Datenportfolio wird geladen …
    </div>
    <div v-else-if="!workspace.dataPortfolio" class="data-loading">Das Datenportfolio ist nicht verfügbar.</div>
    <template v-else>
      <DataLandscapeView v-if="subView === 'map'" />
      <CrudMatrixView v-else-if="subView === 'crud'" />
      <PortfolioDataObjectList
        v-else
        @open-impact="emit('open-impact', $event)"
        @show-in-model="emit('show-in-model', $event)"
      />
    </template>
  </div>
</template>

<style scoped>
.data-subpage {
  display: flex;
  flex-direction: column;
  flex: 1;
  min-height: 0;
}

.data-filter-bar {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 12px;
  flex-wrap: wrap;
  padding: 10px 20px;
  border-bottom: 1px solid var(--border);
  background: var(--bg-elevated);
}

.data-view-switcher {
  display: inline-flex;
  background: var(--bg-surface);
  border: 1px solid var(--border);
  border-radius: 8px;
  padding: 2px;
  gap: 2px;
}

.data-view-tab {
  display: inline-flex;
  align-items: center;
  gap: 6px;
  border: none;
  background: transparent;
  padding: 5px 11px;
  border-radius: 6px;
  font-size: 12.5px;
  font-weight: 500;
  color: var(--text-secondary);
  cursor: pointer;
}

.data-view-tab.active {
  background: var(--bg-elevated);
  color: var(--text-primary);
  font-weight: 600;
  box-shadow: var(--shadow-sm);
}

.data-filters-row {
  display: flex;
  align-items: center;
  gap: 8px;
  flex-wrap: wrap;
  flex: 1;
  justify-content: flex-end;
}

.data-search-box {
  position: relative;
  display: inline-flex;
  align-items: center;
}

.data-search-ico {
  position: absolute;
  left: 9px;
  color: var(--text-tertiary);
  pointer-events: none;
}

.data-search-input {
  padding: 5px 10px 5px 28px;
  border: 1px solid var(--border);
  border-radius: 7px;
  background: var(--bg-surface);
  color: var(--text-primary);
  font-size: 12px;
  min-width: 210px;
}

.data-filter-select {
  padding: 5px 8px;
  border: 1px solid var(--border);
  border-radius: 7px;
  background: var(--bg-surface);
  color: var(--text-primary);
  font-size: 12px;
}

.data-toggle {
  padding: 5px 10px;
  border: 1px solid var(--border);
  border-radius: 7px;
  background: var(--bg-surface);
  color: var(--text-secondary);
  font-size: 12px;
  font-weight: 500;
  cursor: pointer;
}

.data-toggle.active {
  background: var(--accent-soft);
  border-color: var(--accent);
  color: var(--accent);
  font-weight: 600;
}

.data-toggle.needs.active {
  background: #fff3db;
  border-color: #d89b32;
  color: #7d4c0c;
}

.data-reset-btn {
  display: inline-flex;
  align-items: center;
  gap: 4px;
  padding: 5px 9px;
  border: 1px solid var(--border);
  border-radius: 7px;
  background: transparent;
  color: var(--text-secondary);
  font-size: 12px;
  cursor: pointer;
}

.data-loading {
  padding: 48px 20px;
  text-align: center;
  color: var(--text-secondary);
  font-size: 13.5px;
}
</style>
