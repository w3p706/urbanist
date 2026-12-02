<script setup lang="ts">
import { computed } from 'vue'
import { AlertCircle, ChevronDown, Info, Layers, Search, SlidersHorizontal, X } from 'lucide-vue-next'
import ShellMenu from '@/components/shell/ShellMenu.vue'
import { useWorkspaceStore } from '@/stores/workspace'
import { usePortfolioFilters } from '@/composables/usePortfolioFilters'
import {
  ALL_PORTFOLIO_CRITICALITIES,
  ALL_PORTFOLIO_LIFECYCLE_STATUSES,
  ALL_TECHNOLOGY_STANDARD_STATUSES,
  ELEMENT_TYPE_META,
  PORTFOLIO_CRITICALITY_LABELS,
  PORTFOLIO_LIFECYCLE_LABELS,
  TECHNOLOGY_ELEMENT_TYPES,
  TECHNOLOGY_STANDARD_STATUS_LABELS,
  type PortfolioCriticality,
  type PortfolioLifecycleStatus,
  type PortfolioRecommendation,
} from '@/types/models'
import {
  PORTFOLIO_FLAGS,
  PORTFOLIO_FLAG_LABELS,
  PORTFOLIO_RECOMMENDATION_FILTERS,
  PORTFOLIO_TARGET_FILTER_LABELS,
  activeApplicationFilterCount,
  activeTechnologyFilterCount,
  type PortfolioFlag,
  type PortfolioTargetFilter,
  type TechnologyStatusFilter,
} from '@/utils/portfolioFilters'
import { getRecommendationStyle } from '@/utils/portfolioCalculator'

/**
 * Shared filter bar of the overview and the lists (REQ-IA-08 PF-20 … PF-22). "Pflegebedarf" replaces the two "Fehlende
 * Angaben" buttons, the redundant-capabilities strip became a chip, and the target-state bar became the combined
 * filter "Zielbild: Plateau · Status" (PF-04). KPI tiles and chips are the same state – the URL.
 */
const props = defineProps<{
  mode: 'applications' | 'technologies'
}>()

const workspace = useWorkspaceStore()
const filters = usePortfolioFilters()
const { state } = filters

const config = computed(() => workspace.portfolioConfig)

const needsCount = computed(() =>
  props.mode === 'applications' ? filters.applicationNeedsCount.value : filters.technologyNeedsCount.value,
)

const activeCount = computed(() =>
  props.mode === 'applications' ? activeApplicationFilterCount(state.value) : activeTechnologyFilterCount(state.value),
)

const searchPlaceholder = computed(() =>
  props.mode === 'applications'
    ? 'Applikationen, Capabilities, Technologien suchen …'
    : 'Technologien oder Applikationen suchen …',
)

function recommendationLabel(rec: PortfolioRecommendation): string {
  if (rec === 'Unclassified') return 'Nicht klassifiziert'
  return config.value ? getRecommendationStyle(rec, config.value).label : rec
}

interface Chip {
  key: string
  label: string
  warning?: string
  clear: () => void
}

const chips = computed<Chip[]>(() => {
  const s = state.value
  const list: Chip[] = []
  if (props.mode === 'applications') {
    if (s.rec) list.push({ key: 'rec', label: `Handlungsempfehlung: ${recommendationLabel(s.rec)}`, clear: () => filters.update({ rec: null }) })
    if (s.crit) list.push({ key: 'crit', label: `Kritikalität: ${PORTFOLIO_CRITICALITY_LABELS[s.crit]}`, clear: () => filters.update({ crit: null }) })
    if (s.life) list.push({ key: 'life', label: `Lebenszyklus: ${PORTFOLIO_LIFECYCLE_LABELS[s.life]}`, clear: () => filters.update({ life: null }) })
    if (s.target) {
      const plateau = filters.plateauTitle.value ?? 'kein Plateau'
      list.push({
        key: 'target',
        label: `Zielbild: ${plateau} · ${PORTFOLIO_TARGET_FILTER_LABELS[s.target]}`,
        warning: filters.differsFromActivePlateau.value ? 'Nicht das aktive Zielbild des Workspaces' : undefined,
        clear: () => filters.update({ target: null, plateau: null }),
      })
    }
    for (const flag of s.flags) {
      list.push({ key: `flag-${flag}`, label: PORTFOLIO_FLAG_LABELS[flag], clear: () => filters.update({ flags: s.flags.filter((f) => f !== flag) }) })
    }
  } else {
    if (s.techType) list.push({ key: 'type', label: `Typ: ${ELEMENT_TYPE_META[s.techType as keyof typeof ELEMENT_TYPE_META]?.label ?? s.techType}`, clear: () => filters.update({ techType: null }) })
    if (s.techStatus) {
      const label = s.techStatus === 'unassigned' ? 'ohne Status' : TECHNOLOGY_STANDARD_STATUS_LABELS[s.techStatus]
      list.push({ key: 'std', label: `Standardstatus: ${label}`, clear: () => filters.update({ techStatus: null }) })
    }
    if (s.techSupport) list.push({ key: 'support', label: 'Support endet ≤ 12 Mt.', clear: () => filters.update({ techSupport: false }) })
  }
  return list
})

const recommendationOptions = PORTFOLIO_RECOMMENDATION_FILTERS

function onRec(event: Event) {
  const v = (event.target as HTMLSelectElement).value
  filters.update({ rec: (v || null) as PortfolioRecommendation | null })
}
function onCrit(event: Event) {
  const v = (event.target as HTMLSelectElement).value
  filters.update({ crit: (v || null) as PortfolioCriticality | null })
}
function onLife(event: Event) {
  const v = (event.target as HTMLSelectElement).value
  filters.update({ life: (v || null) as PortfolioLifecycleStatus | null })
}
function onPlateau(event: Event) {
  const v = (event.target as HTMLSelectElement).value
  // Choosing the active plateau is the default and needs no URL parameter.
  filters.update({ plateau: v && v !== filters.activePlateauId.value ? v : null })
}
function onTarget(event: Event) {
  const v = (event.target as HTMLSelectElement).value
  filters.update({ target: (v || null) as PortfolioTargetFilter | null })
}
function toggleFlag(flag: PortfolioFlag, checked: boolean) {
  const next = checked ? [...state.value.flags, flag] : state.value.flags.filter((f) => f !== flag)
  filters.update({ flags: PORTFOLIO_FLAGS.filter((f) => next.includes(f)) })
}
function onTechType(event: Event) {
  filters.update({ techType: (event.target as HTMLSelectElement).value || null })
}
function onTechStatus(event: Event) {
  filters.update({ techStatus: ((event.target as HTMLSelectElement).value || null) as TechnologyStatusFilter | null })
}

const redundantTooltip = computed(() =>
  filters.redundantCapabilities.value.map((c) => `${c.title} (${c.realizingApplications.length})`).join('\n'),
)

const settingsLocation = computed(() =>
  workspace.project ? { name: 'project-settings', params: { projectId: workspace.project.id, tab: 'portfolio' } } : null,
)

function showRedundant() {
  filters.update({ flags: PORTFOLIO_FLAGS.filter((f) => f === 'redundant' || state.value.flags.includes(f)) })
}
</script>

<template>
  <div class="filter-bar" role="search">
    <div class="filter-row">
      <div class="search-box">
        <Search :size="13" class="search-icon" />
        <input
          :value="state.q"
          type="search"
          class="search-input"
          :placeholder="searchPlaceholder"
          :aria-label="searchPlaceholder"
          @input="filters.update({ q: ($event.target as HTMLInputElement).value })"
        />
      </div>

      <ShellMenu
        label="Filter"
        role="dialog"
        trigger-class="btn btn-secondary btn-sm filter-trigger"
        panel-class="filter-panel"
      >
        <template #trigger>
          <SlidersHorizontal :size="13" />
          <span>Filter</span>
          <span v-if="activeCount > 0" class="filter-count">{{ activeCount }}</span>
          <ChevronDown :size="12" />
        </template>

        <div v-if="mode === 'applications'" class="filter-form">
          <label class="filter-field">
            <span>Handlungsempfehlung</span>
            <select class="form-select" :value="state.rec ?? ''" @change="onRec">
              <option value="">Alle</option>
              <option v-for="rec in recommendationOptions" :key="rec" :value="rec">{{ recommendationLabel(rec) }}</option>
            </select>
          </label>
          <label class="filter-field">
            <span>Kritikalität</span>
            <select class="form-select" :value="state.crit ?? ''" @change="onCrit">
              <option value="">Alle</option>
              <option v-for="c in ALL_PORTFOLIO_CRITICALITIES" :key="c" :value="c">{{ PORTFOLIO_CRITICALITY_LABELS[c] }}</option>
            </select>
          </label>
          <label class="filter-field">
            <span>Lebenszyklus</span>
            <select class="form-select" :value="state.life ?? ''" @change="onLife">
              <option value="">Alle</option>
              <option v-for="st in ALL_PORTFOLIO_LIFECYCLE_STATUSES" :key="st" :value="st">{{ PORTFOLIO_LIFECYCLE_LABELS[st] }}</option>
            </select>
          </label>

          <fieldset v-if="workspace.portfolioPlateaus.length > 0" class="filter-group">
            <legend>Zielbild</legend>
            <label class="filter-field">
              <span>Plateau</span>
              <select class="form-select" :value="filters.plateauId.value ?? ''" @change="onPlateau">
                <option v-if="!filters.activePlateauId.value" value="">Plateau wählen …</option>
                <option v-for="p in workspace.portfolioPlateaus" :key="p.elementId" :value="p.elementId">
                  {{ p.title }}{{ p.elementId === filters.activePlateauId.value ? ' (aktiv)' : '' }}
                </option>
              </select>
            </label>
            <label class="filter-field">
              <span>Status</span>
              <select class="form-select" :value="state.target ?? ''" @change="onTarget">
                <option value="">Alle</option>
                <option v-for="(label, key) in PORTFOLIO_TARGET_FILTER_LABELS" :key="key" :value="key">{{ label }}</option>
              </select>
            </label>
            <router-link
              v-if="workspace.portfolioCanConfigure && settingsLocation"
              role="menuitem"
              class="filter-link"
              :to="settingsLocation"
            >
              Als aktives Zielbild festlegen …
            </router-link>
          </fieldset>

          <fieldset class="filter-group">
            <legend>Besonderheiten</legend>
            <label v-for="flag in PORTFOLIO_FLAGS" :key="flag" class="filter-check">
              <input type="checkbox" :checked="state.flags.includes(flag)" @change="toggleFlag(flag, ($event.target as HTMLInputElement).checked)" />
              <span>{{ PORTFOLIO_FLAG_LABELS[flag] }}</span>
            </label>
          </fieldset>
        </div>

        <div v-else class="filter-form">
          <label class="filter-field">
            <span>Typ</span>
            <select class="form-select" :value="state.techType ?? ''" @change="onTechType">
              <option value="">Alle</option>
              <option v-for="t in TECHNOLOGY_ELEMENT_TYPES" :key="t" :value="t">{{ ELEMENT_TYPE_META[t]?.label || t }}</option>
            </select>
          </label>
          <label class="filter-field">
            <span>Standardstatus</span>
            <select class="form-select" :value="state.techStatus ?? ''" @change="onTechStatus">
              <option value="">Alle</option>
              <option v-for="st in ALL_TECHNOLOGY_STANDARD_STATUSES" :key="st" :value="st">{{ TECHNOLOGY_STANDARD_STATUS_LABELS[st] }}</option>
              <option value="unassigned">Ohne Status</option>
            </select>
          </label>
          <label class="filter-check">
            <input type="checkbox" :checked="state.techSupport" @change="filters.update({ techSupport: ($event.target as HTMLInputElement).checked })" />
            <span>Support endet ≤ 12 Mt.</span>
          </label>
        </div>
      </ShellMenu>

      <button
        type="button"
        class="btn btn-sm need-toggle"
        :class="state.missing ? 'btn-primary' : 'btn-secondary'"
        :aria-pressed="state.missing"
        title="Nur Einträge mit offenen Angaben anzeigen"
        @click="filters.update({ missing: !state.missing })"
      >
        <AlertCircle :size="13" />
        Pflegebedarf ({{ needsCount }})
      </button>

      <button
        v-if="mode === 'applications' && filters.redundantCapabilities.value.length > 0"
        type="button"
        class="chip chip-warn"
        :title="redundantTooltip"
        @click="showRedundant"
      >
        <Layers :size="12" />
        {{ filters.redundantCapabilities.value.length }}
        {{ filters.redundantCapabilities.value.length === 1 ? 'redundante Capability' : 'redundante Capabilities' }}
      </button>

      <div class="filter-spacer" />
      <slot name="right" />
    </div>

    <div v-if="chips.length > 0 || state.q" class="chip-row" aria-label="Aktive Filter">
      <span v-for="chip in chips" :key="chip.key" class="chip">
        <Info v-if="chip.warning" :size="12" class="chip-warn-icon" :title="chip.warning" />
        {{ chip.label }}
        <button type="button" class="chip-x" :aria-label="`Filter entfernen: ${chip.label}`" @click="chip.clear">
          <X :size="11" />
        </button>
      </span>
      <button type="button" class="chip-reset" @click="filters.reset()">Alle zurücksetzen</button>
    </div>
  </div>
</template>

<style scoped>
.filter-bar {
  display: flex;
  flex-direction: column;
  gap: 8px;
  min-width: 0;
}

.filter-row {
  display: flex;
  flex-wrap: wrap;
  align-items: center;
  gap: 8px;
  min-width: 0;
}

.filter-spacer {
  flex: 1;
}

.search-box {
  position: relative;
  display: flex;
  align-items: center;
  flex: 1 1 240px;
  max-width: 420px;
  min-width: 180px;
}

.search-icon {
  position: absolute;
  left: 9px;
  color: var(--text-muted);
  pointer-events: none;
}

.search-input {
  width: 100%;
  padding: 5px 10px 5px 28px;
  border: 1px solid var(--border-strong);
  border-radius: var(--radius-sm);
  font-size: 12.5px;
  background: var(--bg-surface);
  color: var(--text-primary);
}

.filter-count {
  min-width: 16px;
  padding: 0 5px;
  border-radius: 999px;
  background: var(--accent);
  color: #fff;
  font-size: 10.5px;
  font-weight: 700;
  text-align: center;
}

.need-toggle {
  white-space: nowrap;
}

.chip-row {
  display: flex;
  flex-wrap: wrap;
  align-items: center;
  gap: 6px;
}

.chip {
  display: inline-flex;
  align-items: center;
  gap: 5px;
  padding: 2px 8px;
  border: 1px solid var(--border-strong);
  border-radius: 999px;
  background: var(--bg-surface);
  color: var(--text-primary);
  font: inherit;
  font-size: 11.5px;
  font-weight: 600;
}

.chip-warn {
  border-color: #d97706;
  background: #fffbeb;
  color: #92400e;
  cursor: pointer;
}

.chip-warn-icon {
  color: #b45309;
}

.chip-x {
  display: inline-flex;
  align-items: center;
  padding: 0;
  border: 0;
  background: none;
  color: var(--text-muted);
  cursor: pointer;
}

.chip-x:hover {
  color: var(--text-primary);
}

.chip-reset {
  padding: 2px 6px;
  border: 0;
  background: none;
  color: var(--accent);
  font: inherit;
  font-size: 11.5px;
  font-weight: 600;
  cursor: pointer;
}

.filter-form {
  display: flex;
  flex-direction: column;
  gap: 10px;
  padding: 6px;
  min-width: 260px;
}

.filter-field {
  display: flex;
  flex-direction: column;
  gap: 3px;
  font-size: 11.5px;
  font-weight: 600;
  color: var(--text-secondary);
}

.filter-group {
  display: flex;
  flex-direction: column;
  gap: 8px;
  margin: 0;
  padding: 8px 0 0;
  border: 0;
  border-top: 1px solid var(--border);
}

.filter-group legend {
  padding: 0 4px 0 0;
  font-size: 10.5px;
  font-weight: 700;
  letter-spacing: 0.04em;
  text-transform: uppercase;
  color: var(--text-muted);
}

.filter-check {
  display: flex;
  align-items: center;
  gap: 7px;
  font-size: 12.5px;
  color: var(--text-primary);
}

.filter-link {
  font-size: 12px;
  font-weight: 600;
  color: var(--accent);
  text-decoration: none;
}

.filter-link:hover {
  text-decoration: underline;
}
</style>
