<script setup lang="ts">
import { computed, onBeforeUnmount, onMounted, ref } from 'vue'
import { ChevronDown, ChevronRight, Grid3x3 } from 'lucide-vue-next'
import { capabilityExportSource } from '@/composables/portfolioExportBridge'
import { usePortfolioFilters } from '@/composables/usePortfolioFilters'
import { usePortfolioNavigation } from '@/composables/usePortfolioNavigation'
import { useWorkspaceStore } from '@/stores/workspace'
import {
  CAPABILITY_DECISION_LABELS,
  CAPABILITY_DOMAIN_ROLE_LABELS,
  type CapabilityPortfolioItemDto,
} from '@/types/models'
import {
  buildLandscapeMatrixCellApps,
  buildLandscapeMatrixColumns,
  capabilityDecisionInPlateau,
  type LandscapeMatrixCellApp,
  type LandscapeMatrixStateMode,
} from '@/utils/capabilityPortfolio'
import { exportCapabilityMatrix } from '@/utils/capabilityPortfolioExport'
import { getRecommendationStyle } from '@/utils/portfolioCalculator'
import type { CapabilityMatrixAxis } from '@/utils/portfolioFilters'

const workspace = useWorkspaceStore()
const filters = usePortfolioFilters()
const nav = usePortfolioNavigation()

const stateMode = ref<LandscapeMatrixStateMode>('current')
const collapsedL1Ids = ref<Set<string>>(new Set())

const axis = computed(() => filters.state.value.matrixAxis)
const plateauId = computed(() => filters.plateauId.value)

const AXIS_OPTIONS: Array<{ id: CapabilityMatrixAxis; label: string }> = [
  { id: 'org', label: 'Organisationseinheiten' },
  { id: 'valuestream', label: 'Wertströme' },
  { id: 'plateau', label: 'Plateaus' },
]

const STATE_MODES: Array<{ id: LandscapeMatrixStateMode; label: string }> = [
  { id: 'current', label: 'Ist-Bestand' },
  { id: 'target', label: 'Zielbild' },
  { id: 'delta', label: 'Delta' },
]

const allCapabilities = computed(() => workspace.portfolioCapabilities)
const filteredCapabilities = computed(() => filters.filteredCapabilities.value)

const effectiveStateMode = computed<LandscapeMatrixStateMode>(() => {
  if (axis.value === 'plateau') return 'target'
  if (stateMode.value !== 'current' && !plateauId.value) return 'current'
  return stateMode.value
})

const columns = computed(() =>
  buildLandscapeMatrixColumns(filteredCapabilities.value, axis.value, workspace.portfolioPlateaus),
)

// Build hierarchical ordered rows (L1 followed by L2, collapsible)
const orderedRows = computed(() => {
  const byId = new Map<string, CapabilityPortfolioItemDto>()
  for (const c of allCapabilities.value) byId.set(c.elementId, c)

  const childrenByParent = new Map<string, CapabilityPortfolioItemDto[]>()
  for (const c of filteredCapabilities.value) {
    if (!c.parentCapabilityId) continue
    const list = childrenByParent.get(c.parentCapabilityId) ?? []
    list.push(c)
    childrenByParent.set(c.parentCapabilityId, list)
  }

  const matchedIds = new Set(filteredCapabilities.value.map((c) => c.elementId))
  const l1s = filteredCapabilities.value
    .filter((c) => c.level === 1)
    .slice()
    .sort((a, b) => a.title.localeCompare(b.title, 'de'))

  const rows: Array<{ cap: CapabilityPortfolioItemDto; hasChildren: boolean }> = []
  const visited = new Set<string>()

  for (const l1 of l1s) {
    const l2s = (childrenByParent.get(l1.elementId) ?? [])
      .filter((c) => c.level === 2)
      .slice()
      .sort((a, b) => a.title.localeCompare(b.title, 'de'))
    rows.push({ cap: l1, hasChildren: l2s.length > 0 })
    visited.add(l1.elementId)

    if (!collapsedL1Ids.value.has(l1.elementId)) {
      for (const l2 of l2s) {
        rows.push({ cap: l2, hasChildren: false })
        visited.add(l2.elementId)
      }
    } else {
      for (const l2 of l2s) visited.add(l2.elementId)
    }
  }

  // Append matched L2/L3 whose L1 wasn't matched directly
  for (const c of filteredCapabilities.value) {
    if (visited.has(c.elementId) || c.level > 2) continue
    if (matchedIds.has(c.elementId)) {
      rows.push({ cap: c, hasChildren: false })
      visited.add(c.elementId)
    }
  }

  return rows
})

function toggleL1(elementId: string) {
  const next = new Set(collapsedL1Ids.value)
  if (next.has(elementId)) next.delete(elementId)
  else next.add(elementId)
  collapsedL1Ids.value = next
}

function setAxis(next: CapabilityMatrixAxis) {
  filters.update({ matrixAxis: next })
}

function cellApps(cap: CapabilityPortfolioItemDto, colIndex: number): LandscapeMatrixCellApp[] {
  const col = columns.value[colIndex]
  if (!col) return []
  return buildLandscapeMatrixCellApps(cap, col, axis.value, effectiveStateMode.value, plateauId.value)
}

function appChipStyle(app: LandscapeMatrixCellApp) {
  const style = getRecommendationStyle(app.effectiveRecommendation, workspace.portfolioConfig)
  if (app.deltaState === 'added') {
    return {
      backgroundColor: '#e4f2e9',
      borderColor: '#2f855a',
      color: '#1f5e3b',
    }
  }
  if (app.deltaState === 'removed') {
    return {
      backgroundColor: '#f8fafc',
      borderColor: '#cbd5e1',
      color: '#64748b',
    }
  }
  return {
    backgroundColor: style.bgColor,
    borderColor: style.pointColor,
    color: style.pointColor,
  }
}

function decisionLabel(cap: CapabilityPortfolioItemDto): string | null {
  const d = capabilityDecisionInPlateau(cap, plateauId.value)
  return d ? CAPABILITY_DECISION_LABELS[d] : null
}

onMounted(() => {
  capabilityExportSource.value = {
    kind: 'matrix',
    exportImage: (format) =>
      exportCapabilityMatrix({
        format,
        projectName: workspace.project?.name || 'Workspace',
        axis: axis.value,
        stateMode: effectiveStateMode.value,
        plateauId: plateauId.value,
        plateauTitle: filters.plateauTitle.value,
        capabilities: orderedRows.value.map((r) => r.cap),
        columns: columns.value,
      }),
  }
})

onBeforeUnmount(() => {
  if (capabilityExportSource.value?.kind === 'matrix') {
    capabilityExportSource.value = null
  }
})
</script>

<template>
  <div class="cap-matrix-root">
    <!-- Toolbar -->
    <div class="cap-matrix-toolbar">
      <div class="cap-axis-group" role="group" aria-label="Matrix-Achse">
        <button
          v-for="opt in AXIS_OPTIONS"
          :key="opt.id"
          type="button"
          class="cap-axis-btn"
          :class="{ active: axis === opt.id }"
          @click="setAxis(opt.id)"
        >
          {{ opt.label }}
        </button>
      </div>

      <div class="cap-matrix-controls">
        <div v-if="axis !== 'plateau'" class="cap-state-group" role="group" aria-label="Darstellungsstand">
          <button
            v-for="m in STATE_MODES"
            :key="m.id"
            type="button"
            class="cap-state-btn"
            :class="{ active: stateMode === m.id }"
            :disabled="m.id !== 'current' && !plateauId"
            :title="m.id !== 'current' && !plateauId ? 'Wähle oben ein Zielbild-Plateau aus' : ''"
            @click="stateMode = m.id"
          >
            {{ m.label }}
          </button>
        </div>

        <span v-if="axis !== 'plateau' && !plateauId" class="cap-plateau-hint">
          Tipp: Wähle ein Zielbild-Plateau für Zielbild & Delta
        </span>
      </div>
    </div>

    <!-- Matrix Table -->
    <div v-if="orderedRows.length === 0 || columns.length === 0" class="cap-matrix-empty">
      <Grid3x3 :size="28" />
      <p v-if="orderedRows.length === 0">Keine Capabilities für die aktuellen Filter gefunden.</p>
      <p v-else-if="axis === 'plateau'">
        Noch keine Transformations-Plateaus im Workspace definiert. Lege Plateaus im Modell oder in der Roadmap an.
      </p>
      <p v-else>Keine Spaltendaten für diese Achse vorhanden.</p>
    </div>

    <div v-else class="cap-matrix-scroll">
      <table class="cap-matrix-table">
        <thead>
          <tr>
            <th class="cap-sticky-col cap-th-cap">Capability (L1 / L2)</th>
            <th v-for="col in columns" :key="col.key" class="cap-th-axis" :class="{ unassigned: col.isUnassigned }">
              {{ col.label }}
            </th>
          </tr>
        </thead>
        <tbody>
          <tr v-for="row in orderedRows" :key="row.cap.elementId" :class="{ 'is-l1': row.cap.level === 1 }">
            <th class="cap-sticky-col cap-row-header">
              <div class="cap-row-inner" :style="{ paddingLeft: row.cap.level === 2 ? '20px' : '4px' }">
                <button
                  v-if="row.hasChildren"
                  type="button"
                  class="cap-collapse-btn"
                  @click="toggleL1(row.cap.elementId)"
                >
                  <ChevronRight v-if="collapsedL1Ids.has(row.cap.elementId)" :size="14" />
                  <ChevronDown v-else :size="14" />
                </button>
                <span v-else class="cap-collapse-spacer" />

                <span class="cap-row-lvl">L{{ row.cap.level }}</span>
                <button
                  type="button"
                  class="cap-row-link"
                  @click="nav.openCapability(row.cap.elementId)"
                >
                  {{ row.cap.title }}
                </button>
                <span v-if="decisionLabel(row.cap)" class="cap-row-decision">
                  {{ decisionLabel(row.cap) }}
                </span>
                <span v-else-if="row.cap.level === 1 && row.cap.effectiveDomainRole" class="cap-row-role">
                  {{ CAPABILITY_DOMAIN_ROLE_LABELS[row.cap.effectiveDomainRole] }}
                </span>
              </div>
            </th>

            <td v-for="(col, cIdx) in columns" :key="col.key" class="cap-matrix-cell">
              <div class="cap-cell-chips">
                <button
                  v-for="app in cellApps(row.cap, cIdx)"
                  :key="app.elementId"
                  type="button"
                  class="cap-app-chip"
                  :class="`delta-${app.deltaState}`"
                  :style="appChipStyle(app)"
                  :title="`${app.title} · ${getRecommendationStyle(app.effectiveRecommendation, workspace.portfolioConfig).label}`"
                  @click="nav.openApplication(app.elementId)"
                >
                  <span v-if="app.deltaState === 'added'" class="cap-delta-prefix">+ Neu</span>
                  <span class="cap-app-name">{{ app.title }}</span>
                  <span class="cap-app-time">{{ app.effectiveRecommendation }}</span>
                </button>
              </div>
            </td>
          </tr>
        </tbody>
      </table>
    </div>
  </div>
</template>

<style scoped>
.cap-matrix-root {
  display: flex;
  flex-direction: column;
  gap: 12px;
  padding: 16px 20px 24px;
}

.cap-matrix-toolbar {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 12px;
  flex-wrap: wrap;
}

.cap-axis-group,
.cap-state-group {
  display: inline-flex;
  background: var(--bg-surface);
  border: 1px solid var(--border);
  border-radius: 8px;
  padding: 2px;
  gap: 2px;
}

.cap-axis-btn,
.cap-state-btn {
  border: none;
  background: transparent;
  padding: 5px 11px;
  border-radius: 6px;
  font-size: 12px;
  font-weight: 500;
  color: var(--text-secondary);
  cursor: pointer;
}

.cap-axis-btn.active,
.cap-state-btn.active {
  background: var(--accent);
  color: #fff;
}

.cap-state-btn:disabled {
  opacity: 0.45;
  cursor: not-allowed;
}

.cap-matrix-controls {
  display: flex;
  align-items: center;
  gap: 10px;
  flex-wrap: wrap;
}

.cap-plateau-hint {
  font-size: 11.5px;
  color: var(--text-tertiary);
}

.cap-matrix-empty {
  display: flex;
  flex-direction: column;
  align-items: center;
  justify-content: center;
  gap: 8px;
  padding: 48px 24px;
  text-align: center;
  color: var(--text-secondary);
  background: var(--bg-surface);
  border: 1px dashed var(--border);
  border-radius: 10px;
}

.cap-matrix-scroll {
  overflow: auto;
  border: 1px solid var(--border);
  border-radius: 10px;
  background: var(--bg-elevated);
  max-height: calc(100vh - 240px);
}

.cap-matrix-table {
  width: 100%;
  border-collapse: separate;
  border-spacing: 0;
  font-size: 12px;
}

.cap-matrix-table thead th {
  position: sticky;
  top: 0;
  z-index: 2;
  background: var(--bg-surface);
  border-bottom: 1px solid var(--border);
  border-right: 1px solid var(--border);
  padding: 9px 10px;
  font-weight: 600;
  text-align: left;
  white-space: nowrap;
}

.cap-matrix-table thead th.cap-sticky-col {
  z-index: 4;
}

.cap-sticky-col {
  position: sticky;
  left: 0;
  z-index: 1;
  background: var(--bg-elevated);
  min-width: 260px;
  max-width: 310px;
  border-right: 1px solid var(--border);
}

.cap-th-axis {
  min-width: 165px;
}

.cap-th-axis.unassigned {
  color: var(--text-tertiary);
  font-style: italic;
}

.cap-row-header {
  padding: 7px 10px;
  border-bottom: 1px solid var(--border);
  text-align: left;
  font-weight: 500;
}

tr.is-l1 .cap-row-header {
  background: var(--bg-surface);
  font-weight: 700;
}

.cap-row-inner {
  display: flex;
  align-items: center;
  gap: 6px;
}

.cap-collapse-btn {
  border: none;
  background: transparent;
  padding: 1px;
  color: var(--text-tertiary);
  cursor: pointer;
  display: inline-flex;
  align-items: center;
}

.cap-collapse-spacer {
  width: 16px;
  flex-shrink: 0;
}

.cap-row-lvl {
  font-size: 10px;
  font-weight: 700;
  color: var(--text-tertiary);
}

.cap-row-link {
  border: none;
  background: transparent;
  padding: 0;
  color: var(--text-primary);
  font: inherit;
  text-align: left;
  cursor: pointer;
  flex: 1;
  min-width: 0;
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
}

.cap-row-link:hover {
  color: var(--accent);
  text-decoration: underline;
}

.cap-row-decision,
.cap-row-role {
  font-size: 10px;
  font-weight: 600;
  color: var(--text-secondary);
  background: var(--bg-elevated);
  border: 1px solid var(--border);
  border-radius: 4px;
  padding: 1px 5px;
  flex-shrink: 0;
}

.cap-matrix-cell {
  border-bottom: 1px solid var(--border);
  border-right: 1px solid var(--border);
  padding: 6px 8px;
  vertical-align: top;
}

tr.is-l1 .cap-matrix-cell {
  background: rgba(148, 163, 184, 0.04);
}

.cap-cell-chips {
  display: flex;
  flex-wrap: wrap;
  gap: 4px;
}

.cap-app-chip {
  display: inline-flex;
  align-items: center;
  gap: 5px;
  border: 1px solid;
  border-radius: 5px;
  padding: 2px 7px;
  font-size: 11px;
  font-weight: 500;
  cursor: pointer;
  max-width: 190px;
}

.cap-app-chip:hover {
  filter: brightness(0.96);
}

.cap-app-chip.delta-removed .cap-app-name {
  text-decoration: line-through;
}

.cap-delta-prefix {
  font-size: 10px;
  font-weight: 700;
}

.cap-app-name {
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
}

.cap-app-time {
  font-size: 9.5px;
  font-weight: 700;
  opacity: 0.8;
}
</style>
