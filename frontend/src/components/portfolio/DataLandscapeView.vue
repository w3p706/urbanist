<script setup lang="ts">
import { computed, onBeforeUnmount, onMounted, ref } from 'vue'
import { AlertTriangle, ShieldAlert, UserRound } from 'lucide-vue-next'
import { dataExportSource } from '@/composables/portfolioExportBridge'
import { usePortfolioFilters } from '@/composables/usePortfolioFilters'
import { usePortfolioNavigation } from '@/composables/usePortfolioNavigation'
import { useWorkspaceStore } from '@/stores/workspace'
import { DATA_CONFLICT_LABELS, dataLevelOf, type DataObjectPortfolioItemDto } from '@/types/models'
import { dataHeatLegend, dataHeatTone, exportDataInventoryAsCsv, formatPersonalData } from '@/utils/dataPortfolio'
import { exportDataLandscape } from '@/utils/dataPortfolioExport'
import { DATA_HEAT_OVERLAYS, type DataHeatOverlay } from '@/utils/portfolioFilters'

/**
 * Landscape heatmap of the data (Portfolio › Daten): one tile per business/data object, grouped by package, coloured
 * by the chosen overlay. A click opens the detail page, hovering names the reason for the colour.
 */
const workspace = useWorkspaceStore()
const filters = usePortfolioFilters()
const nav = usePortfolioNavigation()

const OVERLAY_LABELS: Record<DataHeatOverlay, string> = {
  classification: 'Klassifikation',
  protection: 'Schutzbedarf',
  personal: 'Personendaten',
  conflicts: 'Konflikte',
}

const overlay = computed(() => filters.state.value.dheat)
const legendFilter = ref<string | null>(null)

const items = computed(() => filters.sortedDataObjects.value)

const groups = computed(() => {
  const map = new Map<string, DataObjectPortfolioItemDto[]>()
  for (const item of items.value) {
    const key = item.packagePath || 'Ohne Package'
    const list = map.get(key) ?? []
    list.push(item)
    map.set(key, list)
  }
  return [...map.entries()]
    .sort(([a], [b]) => a.localeCompare(b, 'de'))
    .map(([path, list]) => ({ path, items: list.sort((a, b) => a.title.localeCompare(b.title, 'de')) }))
})

const legend = computed(() => dataHeatLegend(overlay.value))

function toneOf(item: DataObjectPortfolioItemDto) {
  return dataHeatTone(item, overlay.value)
}

function isDimmed(item: DataObjectPortfolioItemDto): boolean {
  return legendFilter.value !== null && toneOf(item).label !== legendFilter.value
}

function tileTitle(item: DataObjectPortfolioItemDto): string {
  const parts = [`${item.title} (${dataLevelOf(item.elementType) === 'BO' ? 'Business Object' : 'Data Object'})`]
  parts.push(`Ansicht ${OVERLAY_LABELS[overlay.value]}: ${toneOf(item).label}`)
  parts.push(`Personendaten: ${formatPersonalData(item)}`)
  if (item.systemOfRecordTitle) parts.push(`Führendes System: ${item.systemOfRecordTitle}`)
  for (const code of item.conflictCodes) parts.push(DATA_CONFLICT_LABELS[code])
  return parts.join('\n')
}

function setOverlay(next: DataHeatOverlay) {
  legendFilter.value = null
  filters.update({ dheat: next })
}

function toggleLegend(label: string) {
  legendFilter.value = legendFilter.value === label ? null : label
}

onMounted(() => {
  dataExportSource.value = {
    kind: 'map',
    label: 'Landkarte',
    exportImage: (format) =>
      exportDataLandscape({
        format,
        projectName: workspace.project?.name || 'Workspace',
        overlay: overlay.value,
        overlayLabel: OVERLAY_LABELS[overlay.value],
        items: items.value,
      }),
    exportCsv: () => exportDataInventoryAsCsv(items.value, workspace.project?.name || 'Workspace'),
  }
})

onBeforeUnmount(() => {
  if (dataExportSource.value?.kind === 'map') dataExportSource.value = null
})
</script>

<template>
  <div class="map-root">
    <div class="map-toolbar">
      <div class="map-overlay-group" role="group" aria-label="Einfärbung">
        <button
          v-for="o in DATA_HEAT_OVERLAYS"
          :key="o"
          type="button"
          class="map-overlay-btn"
          :class="{ active: overlay === o }"
          :aria-pressed="overlay === o"
          @click="setOverlay(o)"
        >
          {{ OVERLAY_LABELS[o] }}
        </button>
      </div>
      <div class="map-legend" role="list" aria-label="Legende">
        <button
          v-for="entry in legend"
          :key="entry.label"
          type="button"
          role="listitem"
          class="map-legend-item"
          :class="{ active: legendFilter === entry.label }"
          @click="toggleLegend(entry.label)"
        >
          <span class="swatch" :style="{ background: entry.bg, borderColor: entry.fg }" />
          {{ entry.label }}
        </button>
      </div>
      <span class="map-counter">{{ items.length }} Objekte</span>
    </div>

    <div v-if="items.length === 0" class="map-empty">
      Keine Business Objects oder Data Objects gefunden. Lege Objekte im Modell an oder passe die Filter an.
    </div>

    <section v-for="group in groups" :key="group.path" class="map-group">
      <h3 class="map-group-title">{{ group.path }}</h3>
      <div class="map-grid">
        <button
          v-for="item in group.items"
          :key="item.elementId"
          type="button"
          class="map-tile"
          :class="{ dimmed: isDimmed(item), selected: workspace.selectedElementId === item.elementId }"
          :style="{ background: toneOf(item).bg, color: toneOf(item).fg, borderColor: toneOf(item).fg }"
          :title="tileTitle(item)"
          @click="workspace.selectElement(item.elementId, null)"
          @dblclick="nav.openDataObject(item.elementId)"
          @keydown.enter="nav.openDataObject(item.elementId)"
        >
          <span class="tile-name">{{ item.title }}</span>
          <span class="tile-sub">
            <span class="tile-level">{{ dataLevelOf(item.elementType) }}</span>
            {{ toneOf(item).label }}
          </span>
          <span class="tile-icons">
            <UserRound v-if="item.containsPersonalData" :size="12" aria-label="Personendaten" />
            <ShieldAlert v-if="item.isSensitive" :size="12" aria-label="Besonders schützenswert" />
            <AlertTriangle v-if="item.conflictCodes.length > 0" :size="12" aria-label="Konflikt" />
          </span>
        </button>
      </div>
    </section>
  </div>
</template>

<style scoped>
.map-root {
  display: flex;
  flex-direction: column;
  gap: 12px;
  padding: 14px 20px 24px;
}

.map-toolbar {
  display: flex;
  align-items: center;
  gap: 14px;
  flex-wrap: wrap;
}

.map-overlay-group {
  display: inline-flex;
  background: var(--bg-surface);
  border: 1px solid var(--border);
  border-radius: 8px;
  padding: 2px;
  gap: 2px;
}

.map-overlay-btn {
  border: none;
  background: transparent;
  padding: 5px 11px;
  border-radius: 6px;
  font-size: 12px;
  font-weight: 500;
  color: var(--text-secondary);
  cursor: pointer;
}

.map-overlay-btn.active {
  background: var(--accent);
  color: #fff;
}

.map-legend {
  display: flex;
  flex-wrap: wrap;
  gap: 4px 10px;
  flex: 1;
}

.map-legend-item {
  display: inline-flex;
  align-items: center;
  gap: 6px;
  border: 1px solid transparent;
  background: transparent;
  padding: 2px 6px;
  border-radius: 6px;
  font-size: 11.5px;
  color: var(--text-secondary);
  cursor: pointer;
}

.map-legend-item.active {
  border-color: var(--accent);
  color: var(--text-primary);
  font-weight: 600;
}

.swatch {
  width: 12px;
  height: 12px;
  border-radius: 3px;
  border: 1px solid;
}

.map-counter {
  font-size: 12px;
  color: var(--text-tertiary);
}

.map-empty {
  padding: 40px 20px;
  text-align: center;
  color: var(--text-tertiary);
  border: 1px dashed var(--border);
  border-radius: 10px;
}

.map-group-title {
  margin: 0 0 8px;
  font-size: 12.5px;
  font-weight: 700;
  color: var(--text-primary);
}

.map-grid {
  display: grid;
  grid-template-columns: repeat(auto-fill, minmax(190px, 1fr));
  gap: 8px;
}

.map-tile {
  position: relative;
  display: flex;
  flex-direction: column;
  align-items: flex-start;
  gap: 3px;
  padding: 9px 10px;
  border: 1px solid;
  border-radius: 8px;
  text-align: left;
  cursor: pointer;
  font: inherit;
  transition: opacity 0.12s ease, box-shadow 0.12s ease;
}

.map-tile:hover {
  box-shadow: var(--shadow-sm);
}

.map-tile:focus-visible {
  outline: 2px solid var(--accent);
  outline-offset: 1px;
}

.map-tile.selected {
  box-shadow: 0 0 0 2px var(--accent);
}

.map-tile.dimmed {
  opacity: 0.25;
}

.tile-name {
  font-size: 12.5px;
  font-weight: 600;
  color: var(--text-primary);
  word-break: break-word;
}

.tile-sub {
  display: inline-flex;
  align-items: center;
  gap: 6px;
  font-size: 11px;
  font-weight: 500;
}

.tile-level {
  font-size: 10px;
  font-weight: 700;
  padding: 0 4px;
  border-radius: 3px;
  background: rgba(255, 255, 255, 0.65);
}

.tile-icons {
  position: absolute;
  top: 7px;
  right: 8px;
  display: inline-flex;
  gap: 4px;
}
</style>
