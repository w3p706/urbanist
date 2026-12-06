<script setup lang="ts">
import { computed, onBeforeUnmount, onMounted, ref } from 'vue'
import { AlertTriangle, ArrowRight, Clock, Download, Plus, ShieldAlert } from 'lucide-vue-next'
import { useWorkspaceStore } from '@/stores/workspace'
import { usePortfolioFilters } from '@/composables/usePortfolioFilters'
import { usePortfolioNavigation } from '@/composables/usePortfolioNavigation'
import { usePortfolioPreferences } from '@/composables/usePortfolioPreferences'
import { matrixExportSource } from '@/composables/portfolioExportBridge'
import PortfolioFilterBar from '@/components/portfolio/PortfolioFilterBar.vue'
import PortfolioMatrixChart from '@/components/portfolio/PortfolioMatrixChart.vue'
import {
  ALL_TECHNOLOGY_STANDARD_STATUSES,
  PORTFOLIO_COLOR_PROPERTY_LABELS,
  PORTFOLIO_SIZE_PROPERTY_LABELS,
  TECHNOLOGY_STANDARD_STATUS_LABELS,
  type PortfolioColorProperty,
  type PortfolioRecommendation,
  type PortfolioSizeProperty,
} from '@/types/models'
import { formatPortfolioScore, getRecommendationStyle } from '@/utils/portfolioCalculator'
import { countTechnologyTiles, groupByRecommendation, localIsoDate } from '@/utils/portfolioFilters'

/**
 * Sub page "Übersicht" (REQ-IA-08 PF-10 … PF-16): the KPI tiles are legend and filter at once, the matrix fills the
 * height, and the short list next to it explains the matrix by grouping the applications by recommendation.
 */
const emit = defineEmits<{ 'create-application': [] }>()

const workspace = useWorkspaceStore()
const filters = usePortfolioFilters()
const nav = usePortfolioNavigation()
const prefs = usePortfolioPreferences()
const { state } = filters

const config = computed(() => workspace.portfolioConfig)
const summary = computed(() => workspace.portfolioSummary)
const items = filters.filteredApplications

const sizeBy = computed<PortfolioSizeProperty>({
  get: () => prefs.sizeBy ?? config.value?.defaultSizeProperty ?? 'None',
  set: (v) => (prefs.sizeBy = v),
})
const colorBy = computed<PortfolioColorProperty>({
  get: () => prefs.colorBy ?? config.value?.defaultColorProperty ?? 'EffectiveRecommendation',
  set: (v) => (prefs.colorBy = v),
})
const sizeOptions = Object.entries(PORTFOLIO_SIZE_PROPERTY_LABELS) as Array<[PortfolioSizeProperty, string]>
const colorOptions = Object.entries(PORTFOLIO_COLOR_PROPERTY_LABELS) as Array<[PortfolioColorProperty, string]>

// ─── KPI tiles: the same state as the filter chips (PF-20) ──────────────────────────────────────

function toggleRecommendation(rec: PortfolioRecommendation) {
  filters.update({ rec: state.value.rec === rec ? null : rec })
}

function toggleFlag(flag: 'manual' | 'due') {
  const flags = state.value.flags
  filters.update({ flags: flags.includes(flag) ? flags.filter((f) => f !== flag) : [...flags, flag] })
}

const totalActive = computed(
  () => !state.value.rec && !state.value.flags.includes('manual') && !state.value.flags.includes('due'),
)

function resetTiles() {
  filters.update({ rec: null, flags: state.value.flags.filter((f) => f !== 'manual' && f !== 'due') })
}

const recommendationTiles = computed(() => {
  const cfg = config.value
  if (!cfg) return []
  return [
    { rec: 'Invest' as const, label: cfg.invest.label, color: cfg.invest.pointColor, count: summary.value.investCount },
    { rec: 'Migrate' as const, label: cfg.migrate.label, color: cfg.migrate.pointColor, count: summary.value.migrateCount },
    { rec: 'Sustain' as const, label: cfg.sustain.label, color: cfg.sustain.pointColor, count: summary.value.sustainCount },
    { rec: 'Retire' as const, label: cfg.retire.label, color: cfg.retire.pointColor, count: summary.value.retireCount },
  ]
})

// ─── Technology tiles (PF-16): always all technologies of the workspace ─────────────────────────

const today = localIsoDate()
const techCounts = computed(() => countTechnologyTiles(workspace.portfolioTechnologies, today))
const supportExpired = computed(() =>
  workspace.portfolioTechnologies.some((t) => t.vendorSupportEndDate && t.vendorSupportEndDate < today),
)
interface TechTile {
  key: string
  label: string
  count: number
  query: Record<string, string>
  danger: boolean
}

const techTiles = computed<TechTile[]>(() => {
  const tiles: TechTile[] = ALL_TECHNOLOGY_STANDARD_STATUSES.map((status) => ({
    key: status,
    label: TECHNOLOGY_STANDARD_STATUS_LABELS[status],
    count: techCounts.value.byStatus[status],
    query: { std: status },
    danger: false,
  }))
  tiles.push(
    { key: 'unassigned', label: 'ohne Status', count: techCounts.value.unassigned, query: { std: 'unassigned' }, danger: false },
    {
      key: 'support',
      label: 'Support endet ≤ 12 Mt.',
      count: techCounts.value.supportEnding,
      query: { support: '1' },
      danger: supportExpired.value && techCounts.value.supportEnding > 0,
    },
  )
  return tiles
})

function openCapabilityTile(query: Record<string, string>) {
  void nav.openSubpage('capabilities', query)
}

const capabilitySummary = computed(() => {
  const caps = workspace.portfolioCapabilities
  const total = caps.length
  const whiteSpots = caps.filter((c) => c.coverageStatus === 'WhiteSpot').length
  const redundant = caps.filter((c) => c.coverageStatus === 'Overlap' || c.coverageStatus === 'Redundant').length
  const missing = caps.filter((c) => c.missingFields.length > 0).length
  return { total, whiteSpots, redundant, missing }
})

function openTechTile(query: Record<string, string>) {
  nav.openSubpage('technologies', query)
}

// ─── Not classified (PF-13) ─────────────────────────────────────────────────────────────────────

const unclassifiedCount = computed(() => summary.value.unclassifiedCount)

// ─── Short list (PF-12) ─────────────────────────────────────────────────────────────────────────

const groups = computed(() => groupByRecommendation(items.value))
const highlightedId = ref<string | null>(null)

function groupMeta(rec: PortfolioRecommendation): { label: string; color: string } {
  if (rec === 'Unclassified' || !config.value) return { label: 'Nicht klassifiziert', color: '#94a3b8' }
  const style = getRecommendationStyle(rec, config.value)
  return { label: style.label, color: style.pointColor }
}

function selectApplication(elementId: string) {
  workspace.selectElement(elementId, null)
}

function onShortListKeydown(event: KeyboardEvent) {
  if (event.key !== 'ArrowDown' && event.key !== 'ArrowUp') return
  const list = (event.currentTarget as HTMLElement).querySelectorAll<HTMLElement>('.short-item')
  const index = Array.from(list).indexOf(document.activeElement as HTMLElement)
  if (index < 0) return
  const next = list[index + (event.key === 'ArrowDown' ? 1 : -1)]
  if (!next) return
  event.preventDefault()
  next.focus()
  next.click()
}

function showAllInTable() {
  nav.openSubpage('applications')
}

// ─── Export source for the header menu (PF-03) ──────────────────────────────────────────────────

const matrixRef = ref<InstanceType<typeof PortfolioMatrixChart> | null>(null)

onMounted(() => {
  matrixExportSource.value = {
    getSvgElement: () => matrixRef.value?.getSvgElement() ?? null,
    getLegendItems: () => matrixRef.value?.getLegendItems() ?? [],
    sizeLabel: () => PORTFOLIO_SIZE_PROPERTY_LABELS[sizeBy.value],
    colorLabel: () => PORTFOLIO_COLOR_PROPERTY_LABELS[colorBy.value],
    classifiedCount: () => items.value.filter((i) => i.businessScore !== null && i.technicalScore !== null).length,
    unclassifiedCount: () => items.value.filter((i) => i.businessScore === null || i.technicalScore === null).length,
  }
})
onBeforeUnmount(() => {
  matrixExportSource.value = null
})
</script>

<template>
  <div class="overview">
    <!-- PF-15: empty workspace -->
    <div v-if="workspace.portfolioItems.length === 0" class="empty-portfolio-box">
      <Download :size="24" class="empty-icon" />
      <h3>Noch keine Applikationen im Workspace</h3>
      <p>
        Das Applikationsportfolio wertet automatisch alle Modellelemente vom Typ
        <strong>ArchiMate Application Component</strong> aus. Lege eine erste Applikation an, um mit der fachlichen und
        technischen Bewertung zu starten.
      </p>
      <button v-if="workspace.canEdit" type="button" class="btn btn-primary btn-sm" @click="emit('create-application')">
        <Plus :size="14" /> Neues Element anlegen
      </button>
    </div>

    <template v-else-if="config">
      <!-- PF-10: KPI tiles = legend + filter -->
      <div class="kpi-strip" role="group" aria-label="Kennzahlen und Filter">
        <button type="button" class="kpi-card" :class="{ active: totalActive }" :aria-pressed="totalActive" @click="resetTiles">
          <span class="kpi-label">{{ summary.totalApplications === 1 ? 'Applikation' : 'Applikationen' }}</span>
          <strong class="kpi-value">{{ summary.totalApplications }}</strong>
        </button>
        <button
          v-for="tile in recommendationTiles"
          :key="tile.rec"
          type="button"
          class="kpi-card"
          :class="{ active: state.rec === tile.rec }"
          :aria-pressed="state.rec === tile.rec"
          :style="{ borderTopColor: tile.color }"
          @click="toggleRecommendation(tile.rec)"
        >
          <span class="kpi-label">{{ tile.label }}</span>
          <strong class="kpi-value">{{ tile.count }}</strong>
        </button>
        <button
          type="button"
          class="kpi-card"
          :class="{ active: state.rec === 'Unclassified' }"
          :aria-pressed="state.rec === 'Unclassified'"
          @click="toggleRecommendation('Unclassified')"
        >
          <span class="kpi-label">Nicht klassifiziert</span>
          <strong class="kpi-value">{{ summary.unclassifiedCount }}</strong>
        </button>
        <button
          v-if="summary.manualOverrideCount > 0"
          type="button"
          class="kpi-card"
          :class="{ active: state.flags.includes('manual') }"
          :aria-pressed="state.flags.includes('manual')"
          @click="toggleFlag('manual')"
        >
          <span class="kpi-label"><ShieldAlert :size="11" /> Manuell</span>
          <strong class="kpi-value">{{ summary.manualOverrideCount }}</strong>
        </button>
        <button
          v-if="summary.reviewDueCount > 0"
          type="button"
          class="kpi-card kpi-due"
          :class="{ active: state.flags.includes('due') }"
          :aria-pressed="state.flags.includes('due')"
          @click="toggleFlag('due')"
        >
          <span class="kpi-label"><Clock :size="11" /> Fällig</span>
          <strong class="kpi-value">{{ summary.reviewDueCount }}</strong>
        </button>
      </div>

      <!-- PF-16: second, lower row for technologies -->
      <div
        v-if="techCounts.total > 0"
        class="tech-strip"
        role="group"
        aria-label="Technologien"
        title="Alle Technologien im Workspace"
      >
        <span class="tech-strip-title">Technologien</span>
        <button
          v-for="tile in techTiles"
          :key="tile.key"
          type="button"
          class="tech-tile"
          :class="{ zero: tile.count === 0, danger: tile.danger }"
          title="Alle Technologien im Workspace"
          @click="openTechTile(tile.query)"
        >
          {{ tile.label }} <strong>{{ tile.count }}</strong>
        </button>
      </div>

      <div
        v-if="capabilitySummary.total > 0"
        class="tech-strip"
        role="group"
        aria-label="Capabilities"
        title="Alle Capabilities im Workspace"
      >
        <span class="tech-strip-title">Capabilities</span>
        <button type="button" class="tech-tile" @click="openCapabilityTile({})">
          Gesamt <strong>{{ capabilitySummary.total }}</strong>
        </button>
        <button
          type="button"
          class="tech-tile"
          :class="{ zero: capabilitySummary.whiteSpots === 0 }"
          @click="openCapabilityTile({ cov: 'WhiteSpot' })"
        >
          White Spots <strong>{{ capabilitySummary.whiteSpots }}</strong>
        </button>
        <button
          type="button"
          class="tech-tile"
          :class="{ zero: capabilitySummary.redundant === 0, danger: capabilitySummary.redundant > 0 }"
          @click="openCapabilityTile({ cov: 'Redundant' })"
        >
          Redundant / Überschneidung <strong>{{ capabilitySummary.redundant }}</strong>
        </button>
        <button
          type="button"
          class="tech-tile"
          :class="{ zero: capabilitySummary.missing === 0 }"
          @click="openCapabilityTile({ missing: '1' })"
        >
          Pflegebedarf <strong>{{ capabilitySummary.missing }}</strong>
        </button>
      </div>

      <!-- PF-13: only if there is something to do -->
      <div v-if="unclassifiedCount > 0" class="unclassified-warning" role="status">
        <AlertTriangle :size="14" />
        <span>
          <strong>{{ unclassifiedCount }}</strong>
          {{ unclassifiedCount === 1 ? 'Applikation ist' : 'Applikationen sind' }} nicht klassifiziert (fachliche oder
          technische Bewertung offen).
        </span>
        <button type="button" class="link-btn" @click="toggleRecommendation('Unclassified')">Anzeigen</button>
      </div>

      <PortfolioFilterBar mode="applications">
        <template #right>
          <label class="encoding-label">
            <span>Farbe</span>
            <select v-model="colorBy" class="ctrl-select" aria-label="Farbe der Matrixpunkte">
              <option v-for="[val, label] in colorOptions" :key="val" :value="val">{{ label }}</option>
            </select>
          </label>
          <label class="encoding-label">
            <span>Grösse</span>
            <select v-model="sizeBy" class="ctrl-select" aria-label="Grösse der Matrixpunkte">
              <option v-for="[val, label] in sizeOptions" :key="val" :value="val">{{ label }}</option>
            </select>
          </label>
        </template>
      </PortfolioFilterBar>

      <!-- PF-11 / PF-12: matrix left, short list right (below when there is no room) -->
      <div class="matrix-area">
        <PortfolioMatrixChart
          ref="matrixRef"
          :config="config"
          :items="items"
          :selected-element-id="workspace.selectedElementId"
          :highlighted-element-id="highlightedId"
          :size-by="sizeBy"
          :color-by="colorBy"
          @select-element="selectApplication"
          @open-assess="nav.openApplication($event)"
          @hover-element="highlightedId = $event"
        />

        <aside class="short-list" aria-label="Kurzliste der gefilterten Applikationen">
          <div v-if="items.length === 0" class="short-empty">Keine Applikationen entsprechen den aktuellen Filtern.</div>
          <div v-else class="short-groups" @keydown="onShortListKeydown">
            <section v-for="group in groups" :key="group.recommendation" class="short-group">
              <h3 class="short-group-head">
                <span class="dot" :style="{ background: groupMeta(group.recommendation).color }" />
                {{ groupMeta(group.recommendation).label }}
                <span class="count">{{ group.items.length }}</span>
                <span class="col-head">Fachl.</span>
                <span class="col-head">Techn.</span>
              </h3>
              <button
                v-for="item in group.items"
                :key="item.elementId"
                type="button"
                class="short-item"
                :class="{
                  selected: item.elementId === workspace.selectedElementId,
                  highlighted: item.elementId === highlightedId,
                }"
                @click="selectApplication(item.elementId)"
                @dblclick="nav.openApplication(item.elementId)"
                @keydown.enter.prevent="nav.openApplication(item.elementId)"
                @mouseenter="highlightedId = item.elementId"
                @mouseleave="highlightedId = null"
              >
                <span class="short-name" :title="item.alias ? `${item.title} (${item.alias})` : item.title">
                  {{ item.title }}
                </span>
                <span class="short-score">{{ formatPortfolioScore(item.businessScore, 2) }}</span>
                <span class="short-score">{{ formatPortfolioScore(item.technicalScore, 2) }}</span>
              </button>
            </section>
          </div>
          <button type="button" class="short-all" @click="showAllInTable">
            Alle in Tabelle anzeigen <ArrowRight :size="12" />
          </button>
        </aside>
      </div>
    </template>
  </div>
</template>

<style scoped>
.overview {
  display: flex;
  flex-direction: column;
  gap: 12px;
  min-width: 0;
}

.kpi-strip {
  display: flex;
  flex-wrap: wrap;
  gap: 8px;
}

.kpi-card {
  flex: 1 1 110px;
  min-width: 108px;
  display: flex;
  flex-direction: column;
  align-items: flex-start;
  gap: 2px;
  padding: 9px 12px;
  background: var(--bg-surface);
  border: 1px solid var(--border);
  border-top: 3px solid var(--border-strong);
  border-radius: var(--radius-md);
  cursor: pointer;
  text-align: left;
  font: inherit;
  transition: border-color 0.12s ease, box-shadow 0.12s ease;
}

.kpi-card:hover {
  box-shadow: var(--shadow-sm);
}

.kpi-card.active {
  border-color: var(--accent);
  background: var(--accent-soft);
}

.kpi-due {
  border-top-color: #dc2626;
}

.kpi-label {
  display: inline-flex;
  align-items: center;
  gap: 4px;
  font-size: 11px;
  font-weight: 600;
  color: var(--text-muted);
}

.kpi-value {
  font-size: 18px;
  font-weight: 700;
  color: var(--text-primary);
}

.tech-strip {
  display: flex;
  flex-wrap: wrap;
  align-items: center;
  gap: 6px;
  padding: 5px 10px;
  background: var(--bg-surface);
  border: 1px solid var(--border);
  border-radius: var(--radius-md);
  font-size: 12px;
}

.tech-strip-title {
  margin-right: 4px;
  font-weight: 700;
  color: var(--text-secondary);
}

.tech-tile {
  padding: 2px 8px;
  border: 1px solid var(--border);
  border-radius: 999px;
  background: var(--bg-subtle);
  color: var(--text-primary);
  font: inherit;
  font-size: 11.5px;
  cursor: pointer;
}

.tech-tile:hover {
  border-color: var(--accent);
}

.tech-tile.zero {
  opacity: 0.55;
}

.tech-tile.danger:not(.zero) {
  border-color: #dc2626;
  background: #fef2f2;
  color: #991b1b;
}

.unclassified-warning {
  display: flex;
  align-items: center;
  gap: 8px;
  padding: 6px 12px;
  border: 1px solid #fcd34d;
  border-radius: var(--radius-md);
  background: #fffbeb;
  color: #92400e;
  font-size: 12.5px;
}

.link-btn {
  margin-left: auto;
  padding: 0;
  border: 0;
  background: none;
  color: var(--accent);
  font: inherit;
  font-weight: 600;
  cursor: pointer;
}

.encoding-label {
  display: inline-flex;
  align-items: center;
  gap: 5px;
  font-size: 12px;
  font-weight: 500;
  color: var(--text-secondary);
}

.ctrl-select {
  padding: 5px 8px;
  border: 1px solid var(--border-strong);
  border-radius: var(--radius-sm);
  font-size: 12px;
  background: var(--bg-surface);
  color: var(--text-primary);
}

.matrix-area {
  display: flex;
  flex-wrap: wrap;
  align-items: flex-start;
  gap: 14px;
  min-width: 0;
}

.short-list {
  flex: 1 1 280px;
  min-width: 280px;
  max-width: 560px;
  display: flex;
  flex-direction: column;
  background: var(--bg-surface);
  border: 1px solid var(--border);
  border-radius: var(--radius-lg);
  overflow: hidden;
}

.short-groups {
  max-height: clamp(360px, calc(100vh - 400px), 720px);
  overflow-y: auto;
}

.short-empty {
  padding: 18px;
  color: var(--text-muted);
  font-size: 12.5px;
  text-align: center;
}

.short-group-head {
  display: grid;
  grid-template-columns: auto 1fr auto 52px 52px;
  align-items: center;
  gap: 6px;
  margin: 0;
  padding: 7px 12px;
  position: sticky;
  top: 0;
  z-index: 1;
  background: var(--bg-subtle);
  border-bottom: 1px solid var(--border);
  font-size: 12px;
  font-weight: 700;
  color: var(--text-primary);
}

.short-group-head .dot {
  width: 9px;
  height: 9px;
  border-radius: 999px;
}

.short-group-head .count {
  color: var(--text-muted);
  font-weight: 600;
}

.short-group-head .col-head {
  text-align: right;
  font-size: 10.5px;
  font-weight: 600;
  color: var(--text-muted);
}

.short-item {
  display: grid;
  grid-template-columns: 1fr 52px 52px;
  align-items: center;
  gap: 6px;
  width: 100%;
  padding: 6px 12px 6px 28px;
  border: 0;
  border-bottom: 1px solid var(--border);
  background: transparent;
  font: inherit;
  font-size: 12.5px;
  text-align: left;
  cursor: pointer;
}

.short-item:hover,
.short-item.highlighted {
  background: var(--bg-hover);
}

.short-item.selected {
  background: var(--accent-soft);
}

.short-item:focus-visible {
  outline: 2px solid var(--accent);
  outline-offset: -2px;
}

.short-name {
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
  font-weight: 600;
}

.short-score {
  text-align: right;
  font-variant-numeric: tabular-nums;
  color: var(--text-secondary);
}

.short-all {
  display: inline-flex;
  align-items: center;
  justify-content: center;
  gap: 5px;
  padding: 8px 12px;
  border: 0;
  border-top: 1px solid var(--border);
  background: var(--bg-subtle);
  color: var(--accent);
  font: inherit;
  font-size: 12px;
  font-weight: 600;
  cursor: pointer;
}

.empty-portfolio-box {
  margin: 32px auto;
  max-width: 480px;
  text-align: center;
  padding: 28px 24px;
  background: var(--bg-surface);
  border: 1px solid var(--border);
  border-radius: var(--radius-lg);
  display: flex;
  flex-direction: column;
  align-items: center;
  gap: 10px;
}

.empty-portfolio-box h3 {
  margin: 0;
  font-size: 16px;
}

.empty-portfolio-box p {
  margin: 0;
  font-size: 13px;
  color: var(--text-secondary);
}

.empty-icon {
  color: var(--accent);
}
</style>
