<script setup lang="ts">
import { computed, onBeforeUnmount, onMounted, ref } from 'vue'
import { AlertTriangle, ArrowDown, ArrowUp, CheckCircle2, MoreHorizontal } from 'lucide-vue-next'
import ShellMenu from '@/components/shell/ShellMenu.vue'
import { dataExportSource } from '@/composables/portfolioExportBridge'
import { usePortfolioFilters } from '@/composables/usePortfolioFilters'
import { usePortfolioNavigation } from '@/composables/usePortfolioNavigation'
import { useWorkspaceStore } from '@/stores/workspace'
import {
  DATA_CLASSIFICATION_LABELS,
  DATA_CONFLICT_LABELS,
  DATA_GRANULARITY_LABELS,
  DATA_LEGAL_BASIS_LABELS,
  DATA_RESIDENCY_LABELS,
  PROTECTION_LEVEL_LABELS,
  dataLevelOf,
  type DataObjectPortfolioItemDto,
} from '@/types/models'
import { formatSort, parseSort } from '@/utils/dataTableColumns'
import {
  DEFAULT_DATA_SORT,
  dataHeatTone,
  exportDataInventoryAsCsv,
  formatDataMissingField,
  formatPersonalData,
  formatRetention,
} from '@/utils/dataPortfolio'

const emit = defineEmits<{
  'open-impact': [elementId: string]
  'show-in-model': [elementId: string]
}>()

const workspace = useWorkspaceStore()
const filters = usePortfolioFilters()
const nav = usePortfolioNavigation()

type ColumnPreset = 'compliance' | 'ownership' | 'usage' | 'needs'
const PRESET_LABELS: Record<ColumnPreset, string> = {
  compliance: 'Compliance',
  ownership: 'Verantwortung',
  usage: 'Nutzung',
  needs: 'Pflegebedarf',
}
const preset = ref<ColumnPreset>('compliance')
const scrollRef = ref<HTMLElement | null>(null)

const rows = computed(() => filters.sortedDataObjects.value)
const sort = computed(() => parseSort(filters.state.value.sort, DEFAULT_DATA_SORT))

function toggleSort(key: string) {
  const current = sort.value
  const next = current.key === key ? { key, dir: current.dir === 'asc' ? ('desc' as const) : ('asc' as const) } : { key, dir: 'asc' as const }
  filters.update({ sort: next.key === DEFAULT_DATA_SORT.key && next.dir === 'asc' ? '' : formatSort(next) })
}

function sortIcon(key: string): 'asc' | 'desc' | null {
  return sort.value.key === key ? sort.value.dir : null
}

function formatDate(iso: string | null | undefined): string {
  if (!iso) return 'Offen'
  const d = new Date(iso)
  return Number.isNaN(d.getTime()) ? iso : d.toLocaleDateString('de-CH', { year: 'numeric', month: '2-digit', day: '2-digit' })
}

function qualityClass(row: DataObjectPortfolioItemDto): string {
  switch (row.qualityLevel) {
    case 'Good':
      return 'pill ok'
    case 'NeedsAttention':
      return 'pill warn'
    default:
      return 'pill danger'
  }
}

function classificationPill(row: DataObjectPortfolioItemDto): { text: string; style: Record<string, string> } {
  const tone = dataHeatTone(row, 'classification')
  return { text: row.classification ? DATA_CLASSIFICATION_LABELS[row.classification] : '–', style: { background: tone.bg, color: tone.fg } }
}

function runAction(action: 'open' | 'impact' | 'model', row: DataObjectPortfolioItemDto, close: () => void) {
  close()
  if (action === 'open') nav.openDataObject(row.elementId)
  else if (action === 'impact') emit('open-impact', row.elementId)
  else emit('show-in-model', row.elementId)
}

function onScroll() {
  if (scrollRef.value) workspace.areaState.portfolio.listScroll.data = scrollRef.value.scrollTop
}

onMounted(() => {
  if (scrollRef.value && workspace.areaState.portfolio.listScroll.data > 0) {
    scrollRef.value.scrollTop = workspace.areaState.portfolio.listScroll.data
  }
  dataExportSource.value = {
    kind: 'list',
    label: 'Dateninventar',
    exportCsv: () => exportDataInventoryAsCsv(rows.value, workspace.project?.name || 'Workspace'),
  }
})

onBeforeUnmount(() => {
  if (dataExportSource.value?.kind === 'list') dataExportSource.value = null
})
</script>

<template>
  <div class="dl-root">
    <div class="dl-toolbar">
      <div class="dl-preset-group" role="group" aria-label="Spaltenset">
        <button
          v-for="(label, key) in PRESET_LABELS"
          :key="key"
          type="button"
          class="dl-preset-btn"
          :class="{ active: preset === key }"
          @click="preset = key as ColumnPreset"
        >
          {{ label }}
        </button>
      </div>
      <span class="dl-counter">{{ rows.length }} Objekte</span>
    </div>

    <div ref="scrollRef" class="dl-scroll" @scroll.passive="onScroll">
      <table class="dl-table">
        <thead>
          <tr>
            <th class="dl-sticky-col dl-sortable" @click="toggleSort('title')">
              <span>Objekt</span>
              <ArrowUp v-if="sortIcon('title') === 'asc'" :size="12" />
              <ArrowDown v-else-if="sortIcon('title') === 'desc'" :size="12" />
            </th>
            <th class="dl-sortable" @click="toggleSort('level')">Ebene</th>

            <template v-if="preset === 'compliance'">
              <th class="dl-sortable" @click="toggleSort('classification')">Klassifikation</th>
              <th class="dl-sortable" @click="toggleSort('personal')">Personendaten</th>
              <th>Rechtsgrundlage</th>
              <th class="dl-sortable num" @click="toggleSort('retention')">Aufbewahrung</th>
              <th class="dl-sortable" @click="toggleSort('residency')">Datenhaltung</th>
              <th class="dl-sortable" @click="toggleSort('protection')">Schutzbedarf</th>
            </template>

            <template v-else-if="preset === 'ownership'">
              <th>Granularität</th>
              <th class="dl-sortable" @click="toggleSort('owner')">Owner</th>
              <th class="dl-sortable" @click="toggleSort('steward')">Steward</th>
              <th class="dl-sortable" @click="toggleSort('systemOfRecord')">Führendes System</th>
              <th>Review</th>
            </template>

            <template v-else-if="preset === 'usage'">
              <th class="dl-sortable" @click="toggleSort('systemOfRecord')">Führendes System</th>
              <th class="dl-sortable num" @click="toggleSort('writers')">Schreibende</th>
              <th class="dl-sortable num" @click="toggleSort('readers')">Lesende</th>
              <th class="dl-sortable num" @click="toggleSort('conflicts')">Konflikte</th>
            </template>

            <template v-else>
              <th class="dl-sortable" @click="toggleSort('owner')">Owner</th>
              <th class="dl-sortable num" @click="toggleSort('quality')">Qualität</th>
              <th class="dl-sortable" @click="toggleSort('needs')">Pflegebedarf</th>
            </template>

            <th class="dl-sticky-action">Aktionen</th>
          </tr>
        </thead>

        <tbody>
          <tr v-if="rows.length === 0">
            <td colspan="10" class="dl-empty">Keine Business Objects oder Data Objects gefunden.</td>
          </tr>

          <tr
            v-for="row in rows"
            :key="row.elementId"
            :class="{ selected: workspace.selectedElementId === row.elementId }"
            @click="workspace.selectElement(row.elementId, null)"
            @dblclick="nav.openDataObject(row.elementId)"
          >
            <td class="dl-sticky-col">
              <div class="dl-cell-main">
                <button type="button" class="dl-name-link" @click.stop="nav.openDataObject(row.elementId)">{{ row.title }}</button>
                <span v-if="row.isCatalogReference" class="dl-tag">Katalog</span>
              </div>
              <div class="dl-cell-sub">{{ row.packagePath }}</div>
            </td>
            <td><span class="dl-lvl-pill">{{ dataLevelOf(row.elementType) }}</span></td>

            <template v-if="preset === 'compliance'">
              <td><span class="pill" :style="classificationPill(row).style">{{ classificationPill(row).text }}</span></td>
              <td>{{ formatPersonalData(row) }}</td>
              <td>{{ row.legalBasis ? DATA_LEGAL_BASIS_LABELS[row.legalBasis] : '–' }}</td>
              <td class="num">{{ formatRetention(row.retentionMonths) }}</td>
              <td>{{ row.residency ? DATA_RESIDENCY_LABELS[row.residency] : '–' }}</td>
              <td>
                <span v-if="row.protectionLevel" class="pill" :style="{ background: dataHeatTone(row, 'protection').bg, color: dataHeatTone(row, 'protection').fg }">
                  {{ PROTECTION_LEVEL_LABELS[row.protectionLevel] }}
                </span>
                <span v-else class="muted">–</span>
              </td>
            </template>

            <template v-else-if="preset === 'ownership'">
              <td>{{ row.granularity ? DATA_GRANULARITY_LABELS[row.granularity] : '–' }}</td>
              <td>{{ row.ownerDisplayName || 'Ohne Owner' }}</td>
              <td>{{ row.stewardDisplayName || '–' }}</td>
              <td>{{ row.systemOfRecordTitle || '–' }}</td>
              <td>{{ formatDate(row.lastReviewedAt) }}</td>
            </template>

            <template v-else-if="preset === 'usage'">
              <td>{{ row.systemOfRecordTitle || '–' }}</td>
              <td class="num">{{ row.writerCount }}</td>
              <td class="num">{{ row.readerCount }}</td>
              <td class="num">
                <span v-if="row.conflictCodes.length === 0" class="muted">0</span>
                <span v-else class="conflict-chip" :title="row.conflictCodes.map((c) => DATA_CONFLICT_LABELS[c]).join('\n')">
                  <AlertTriangle :size="11" /> {{ row.conflictCodes.length }}
                </span>
              </td>
            </template>

            <template v-else>
              <td>{{ row.ownerDisplayName || 'Ohne Owner' }}</td>
              <td class="num"><span :class="qualityClass(row)">{{ row.qualityScore }}</span></td>
              <td>
                <div class="dl-needs-cell">
                  <span v-if="row.missingFields.length === 0" class="ok-text"><CheckCircle2 :size="13" /> Vollständig</span>
                  <span v-for="m in row.missingFields" v-else :key="m" class="missing-chip">{{ formatDataMissingField(m) }}</span>
                </div>
              </td>
            </template>

            <td class="dl-sticky-action" @click.stop>
              <ShellMenu :label="`Aktionen für ${row.title}`" align="right" trigger-class="row-menu-trigger" floating>
                <template #trigger><MoreHorizontal :size="15" /></template>
                <template #default="{ close }">
                  <button type="button" role="menuitem" class="shell-menu-item" @click="runAction('open', row, close)">Steckbrief öffnen</button>
                  <button type="button" role="menuitem" class="shell-menu-item" @click="runAction('impact', row, close)">Auswirkung anzeigen</button>
                  <button type="button" role="menuitem" class="shell-menu-item" @click="runAction('model', row, close)">Im Modell zeigen</button>
                </template>
              </ShellMenu>
            </td>
          </tr>
        </tbody>
      </table>
    </div>
  </div>
</template>

<style scoped>
.dl-root {
  display: flex;
  flex-direction: column;
  gap: 10px;
  padding: 14px 20px 24px;
}

.dl-toolbar {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 10px;
  flex-wrap: wrap;
}

.dl-preset-group {
  display: inline-flex;
  background: var(--bg-surface);
  border: 1px solid var(--border);
  border-radius: 8px;
  padding: 2px;
  gap: 2px;
  flex-wrap: wrap;
}

.dl-preset-btn {
  border: none;
  background: transparent;
  padding: 5px 11px;
  border-radius: 6px;
  font-size: 12px;
  font-weight: 500;
  color: var(--text-secondary);
  cursor: pointer;
}

.dl-preset-btn.active {
  background: var(--accent);
  color: #fff;
}

.dl-counter {
  font-size: 12px;
  color: var(--text-tertiary);
}

.dl-scroll {
  overflow: auto;
  border: 1px solid var(--border);
  border-radius: 10px;
  background: var(--bg-elevated);
  max-height: calc(100vh - 235px);
}

.dl-table {
  width: 100%;
  border-collapse: separate;
  border-spacing: 0;
  font-size: 12.5px;
}

.dl-table th {
  position: sticky;
  top: 0;
  z-index: 2;
  background: var(--bg-surface);
  border-bottom: 1px solid var(--border);
  padding: 9px 12px;
  text-align: left;
  font-weight: 600;
  color: var(--text-secondary);
  white-space: nowrap;
}

.dl-table th.num,
.dl-table td.num {
  text-align: right;
  font-variant-numeric: tabular-nums;
}

.dl-sortable {
  cursor: pointer;
  user-select: none;
}

.dl-sticky-col {
  position: sticky;
  left: 0;
  z-index: 1;
  background: var(--bg-elevated);
  min-width: 240px;
  max-width: 300px;
  border-right: 1px solid var(--border);
}

.dl-table thead .dl-sticky-col {
  z-index: 4;
  background: var(--bg-surface);
}

.dl-sticky-action {
  position: sticky;
  right: 0;
  z-index: 1;
  background: var(--bg-elevated);
  width: 64px;
  text-align: center;
  border-left: 1px solid var(--border);
}

.dl-table thead .dl-sticky-action {
  z-index: 4;
  background: var(--bg-surface);
}

.dl-table td {
  padding: 8px 12px;
  border-bottom: 1px solid var(--border);
  vertical-align: middle;
}

.dl-table tbody tr:hover td {
  background: var(--bg-surface);
}

.dl-table tbody tr.selected td {
  background: rgba(59, 130, 246, 0.08);
}

.dl-cell-main {
  display: flex;
  align-items: center;
  gap: 6px;
}

.dl-name-link {
  border: none;
  background: transparent;
  padding: 0;
  font: inherit;
  font-weight: 600;
  color: var(--text-primary);
  cursor: pointer;
  text-align: left;
}

.dl-name-link:hover {
  color: var(--accent);
  text-decoration: underline;
}

.dl-cell-sub {
  font-size: 11px;
  color: var(--text-tertiary);
}

.dl-tag {
  font-size: 10px;
  font-weight: 600;
  padding: 1px 5px;
  border-radius: 4px;
  background: var(--bg-surface);
  border: 1px solid var(--border);
  color: var(--text-secondary);
}

.dl-lvl-pill {
  font-size: 11px;
  font-weight: 700;
  padding: 2px 6px;
  border-radius: 4px;
  background: var(--bg-surface);
  border: 1px solid var(--border);
}

.pill {
  display: inline-block;
  padding: 2px 8px;
  border-radius: 999px;
  font-size: 11px;
  font-weight: 600;
}

.pill.ok {
  background: #e4f2e9;
  color: #1f5e3b;
}

.pill.warn {
  background: #fff3db;
  color: #7d4c0c;
}

.pill.danger {
  background: #fae7e6;
  color: #8f2622;
}

.muted {
  color: var(--text-tertiary);
}

.conflict-chip {
  display: inline-flex;
  align-items: center;
  gap: 3px;
  padding: 1px 6px;
  border-radius: 4px;
  background: #fae7e6;
  color: #8f2622;
  font-weight: 600;
}

.dl-needs-cell {
  display: flex;
  flex-wrap: wrap;
  gap: 4px;
}

.ok-text {
  display: inline-flex;
  align-items: center;
  gap: 4px;
  color: #1f5e3b;
  font-size: 11.5px;
}

.missing-chip {
  display: inline-flex;
  align-items: center;
  padding: 1px 6px;
  border-radius: 4px;
  background: #fef3c7;
  color: #92400e;
  font-size: 11px;
}

.dl-empty {
  text-align: center;
  padding: 36px;
  color: var(--text-tertiary);
}
</style>
