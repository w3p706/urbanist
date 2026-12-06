<script setup lang="ts">
import { computed } from 'vue'
import { Grid3x3, List, Map as MapIcon, RotateCcw, Search } from 'lucide-vue-next'
import CapabilityHeatmapView from '@/components/portfolio/CapabilityHeatmapView.vue'
import CapabilityLandscapeMatrix from '@/components/portfolio/CapabilityLandscapeMatrix.vue'
import CapabilityPortfolioList from '@/components/portfolio/CapabilityPortfolioList.vue'
import { usePortfolioFilters } from '@/composables/usePortfolioFilters'
import { useWorkspaceStore } from '@/stores/workspace'
import {
  ALL_CAPABILITY_COVERAGE_STATUSES,
  ALL_CAPABILITY_DECISIONS,
  ALL_CAPABILITY_DIFFERENTIATIONS,
  ALL_CAPABILITY_DOMAIN_ROLES,
  CAPABILITY_COVERAGE_LABELS,
  CAPABILITY_DECISION_LABELS,
  CAPABILITY_DIFFERENTIATION_LABELS,
  CAPABILITY_DOMAIN_ROLE_LABELS,
  type CapabilityCoverageStatus,
  type CapabilityDifferentiation,
  type CapabilityDomainRole,
  type CapabilityPlateauDecision,
} from '@/types/models'
import type { CapabilitySubViewMode } from '@/utils/portfolioFilters'

const emit = defineEmits<{
  'open-impact': [elementId: string]
  'show-in-model': [elementId: string]
}>()

const workspace = useWorkspaceStore()
const filters = usePortfolioFilters()

const subView = computed(() => filters.state.value.cview)

const hasCapabilityFilter = computed(() => {
  const s = filters.state.value
  return Boolean(
    s.q.trim() ||
      s.plateau ||
      s.capDomain ||
      s.capDiff ||
      s.capCov ||
      s.capDecision ||
      s.missing,
  )
})

function setSubView(mode: CapabilitySubViewMode) {
  filters.update({ cview: mode })
}

function resetCapabilityFilters() {
  filters.update({
    q: '',
    plateau: null,
    capDomain: null,
    capDiff: null,
    capCov: null,
    capDecision: null,
    missing: false,
  })
}
</script>

<template>
  <div class="cap-subpage">
    <!-- Unified Subview Switcher & Filter Bar -->
    <div class="cap-filter-bar">
      <div class="cap-view-switcher" role="tablist" aria-label="Capability-Ansicht">
        <button
          type="button"
          role="tab"
          class="cap-view-tab"
          :class="{ active: subView === 'heatmap' }"
          :aria-selected="subView === 'heatmap'"
          @click="setSubView('heatmap')"
        >
          <MapIcon :size="14" />
          Landkarte
        </button>
        <button
          type="button"
          role="tab"
          class="cap-view-tab"
          :class="{ active: subView === 'matrix' }"
          :aria-selected="subView === 'matrix'"
          @click="setSubView('matrix')"
        >
          <Grid3x3 :size="14" />
          Bebauungsplan
        </button>
        <button
          type="button"
          role="tab"
          class="cap-view-tab"
          :class="{ active: subView === 'list' }"
          :aria-selected="subView === 'list'"
          @click="setSubView('list')"
        >
          <List :size="14" />
          Liste
        </button>
      </div>

      <div class="cap-filters-row">
        <label class="cap-search-box">
          <Search :size="14" class="cap-search-ico" />
          <input
            type="search"
            class="cap-search-input"
            placeholder="Capability, Applikation, Wertstrom suchen …"
            :value="filters.state.value.q"
            @input="filters.update({ q: ($event.target as HTMLInputElement).value })"
          />
        </label>

        <select
          class="cap-filter-select"
          aria-label="Zielbild-Plateau"
          :value="filters.state.value.plateau ?? ''"
          @change="filters.update({ plateau: ($event.target as HTMLSelectElement).value || null })"
        >
          <option value="">Aktives Plateau (Workspace)</option>
          <option v-for="p in workspace.portfolioPlateaus" :key="p.elementId" :value="p.elementId">
            {{ p.title }}
          </option>
        </select>

        <select
          class="cap-filter-select"
          aria-label="Domänengruppe"
          :value="filters.state.value.capDomain ?? ''"
          @change="filters.update({ capDomain: (($event.target as HTMLSelectElement).value || null) as CapabilityDomainRole | null })"
        >
          <option value="">Alle Domänen</option>
          <option v-for="d in ALL_CAPABILITY_DOMAIN_ROLES" :key="d" :value="d">
            {{ CAPABILITY_DOMAIN_ROLE_LABELS[d] }}
          </option>
        </select>

        <select
          class="cap-filter-select"
          aria-label="Differenzierung"
          :value="filters.state.value.capDiff ?? ''"
          @change="filters.update({ capDiff: (($event.target as HTMLSelectElement).value || null) as CapabilityDifferentiation | null })"
        >
          <option value="">Alle Klassifikationen</option>
          <option v-for="d in ALL_CAPABILITY_DIFFERENTIATIONS" :key="d" :value="d">
            {{ CAPABILITY_DIFFERENTIATION_LABELS[d] }}
          </option>
        </select>

        <select
          class="cap-filter-select"
          aria-label="IT-Abdeckung"
          :value="filters.state.value.capCov ?? ''"
          @change="filters.update({ capCov: (($event.target as HTMLSelectElement).value || null) as CapabilityCoverageStatus | null })"
        >
          <option value="">Alle Abdeckungen</option>
          <option v-for="c in ALL_CAPABILITY_COVERAGE_STATUSES" :key="c" :value="c">
            {{ CAPABILITY_COVERAGE_LABELS[c] }}
          </option>
        </select>

        <select
          class="cap-filter-select"
          aria-label="Zielbild-Entscheid"
          :value="filters.state.value.capDecision ?? ''"
          @change="filters.update({ capDecision: (($event.target as HTMLSelectElement).value || null) as CapabilityPlateauDecision | null })"
        >
          <option value="">Alle Entscheide</option>
          <option v-for="dec in ALL_CAPABILITY_DECISIONS" :key="dec" :value="dec">
            {{ CAPABILITY_DECISION_LABELS[dec] }}
          </option>
        </select>

        <button
          type="button"
          class="cap-needs-toggle"
          :class="{ active: filters.state.value.missing }"
          @click="filters.update({ missing: !filters.state.value.missing })"
        >
          Pflegebedarf ({{ filters.capabilityNeedsCount.value }})
        </button>

        <button
          v-if="hasCapabilityFilter"
          type="button"
          class="cap-reset-btn"
          title="Filter zurücksetzen"
          @click="resetCapabilityFilters"
        >
          <RotateCcw :size="13" />
          Zurücksetzen
        </button>
      </div>
    </div>

    <!-- Active Subview -->
    <CapabilityHeatmapView
      v-if="subView === 'heatmap'"
      @show-in-model="emit('show-in-model', $event)"
    />
    <CapabilityLandscapeMatrix v-else-if="subView === 'matrix'" />
    <CapabilityPortfolioList
      v-else
      @open-impact="emit('open-impact', $event)"
      @show-in-model="emit('show-in-model', $event)"
    />
  </div>
</template>

<style scoped>
.cap-subpage {
  display: flex;
  flex-direction: column;
  min-height: 0;
}

.cap-filter-bar {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 12px;
  flex-wrap: wrap;
  padding: 10px 20px;
  border-bottom: 1px solid var(--border);
  background: var(--bg-elevated);
}

.cap-view-switcher {
  display: inline-flex;
  background: var(--bg-surface);
  border: 1px solid var(--border);
  border-radius: 8px;
  padding: 2px;
  gap: 2px;
}

.cap-view-tab {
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

.cap-view-tab.active {
  background: var(--bg-elevated);
  color: var(--text-primary);
  font-weight: 600;
  box-shadow: var(--shadow-sm);
}

.cap-filters-row {
  display: flex;
  align-items: center;
  gap: 8px;
  flex-wrap: wrap;
  flex: 1;
  justify-content: flex-end;
}

.cap-search-box {
  position: relative;
  display: inline-flex;
  align-items: center;
}

.cap-search-ico {
  position: absolute;
  left: 9px;
  color: var(--text-tertiary);
  pointer-events: none;
}

.cap-search-input {
  padding: 5px 10px 5px 28px;
  border: 1px solid var(--border);
  border-radius: 7px;
  background: var(--bg-surface);
  color: var(--text-primary);
  font-size: 12px;
  min-width: 210px;
}

.cap-filter-select {
  padding: 5px 8px;
  border: 1px solid var(--border);
  border-radius: 7px;
  background: var(--bg-surface);
  color: var(--text-primary);
  font-size: 12px;
}

.cap-needs-toggle {
  padding: 5px 10px;
  border: 1px solid var(--border);
  border-radius: 7px;
  background: var(--bg-surface);
  color: var(--text-secondary);
  font-size: 12px;
  font-weight: 500;
  cursor: pointer;
}

.cap-needs-toggle.active {
  background: #fff3db;
  border-color: #d89b32;
  color: #7d4c0c;
  font-weight: 600;
}

.cap-reset-btn {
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
</style>
