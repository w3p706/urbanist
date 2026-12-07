<script setup lang="ts">
import { computed, nextTick, onBeforeUnmount, onMounted, ref, watch } from 'vue'
import { Check, ChevronDown, Clock, Columns3, MoreHorizontal, ShieldAlert, X } from 'lucide-vue-next'
import DataTable from '@/components/ui/DataTable.vue'
import ShellMenu from '@/components/shell/ShellMenu.vue'
import PortfolioFilterBar from '@/components/portfolio/PortfolioFilterBar.vue'
import { useWorkspaceStore } from '@/stores/workspace'
import { usePortfolioFilters } from '@/composables/usePortfolioFilters'
import { usePortfolioNavigation } from '@/composables/usePortfolioNavigation'
import { usePortfolioPreferences } from '@/composables/usePortfolioPreferences'
import {
  PORTFOLIO_CRITICALITY_LABELS,
  PORTFOLIO_LIFECYCLE_LABELS,
  PORTFOLIO_MISSING_FIELD_LABELS,
  PORTFOLIO_TARGET_STATUS_LABELS,
  type ApplicationPortfolioItemDto,
} from '@/types/models'
import { formatPortfolioCurrency, formatPortfolioScore, getRecommendationStyle } from '@/utils/portfolioCalculator'
import {
  APPLICATION_COLUMNS,
  APPLICATION_COLUMN_VIEW_LABELS,
  APPLICATION_FIRST_COLUMN_WIDTH,
  DEFAULT_APPLICATION_SORT,
  PREDEFINED_COLUMN_VIEWS,
  ROW_ACTION_COLUMN_WIDTH,
  columnsForApplicationView,
  type ApplicationColumn,
  type ApplicationColumnViewId,
} from '@/utils/portfolioColumns'
import { keepSortForColumns } from '@/utils/dataTableColumns'

/**
 * Sub page "Applikationen" (REQ-IA-08 PF-30 … PF-34): one list with predefined column views instead of the two tables
 * "Bewertung" and "Datenpflege". A click selects (the context panel shows the application), a double click or Enter opens
 * the detail page; the row menu replaces the three buttons per row.
 */
const emit = defineEmits<{
  'open-impact': [elementId: string]
  'show-in-model': [elementId: string]
}>()

const workspace = useWorkspaceStore()
const filters = usePortfolioFilters()
const nav = usePortfolioNavigation()
const prefs = usePortfolioPreferences()
const { state } = filters

const tableRef = ref<{ setScrollTop: (top: number) => void } | null>(null)
const config = computed(() => workspace.portfolioConfig)

// ─── Column views ───────────────────────────────────────────────────────────────────────────────

const view = computed(() => prefs.columnView)
const hasCustomColumns = computed(() => prefs.customColumns.length > 0)

const columns = computed<ApplicationColumn[]>(() => {
  const base = columnsForApplicationView(view.value, prefs.customColumns)
  const plateau = filters.plateauTitle.value
  // PF-04: the header of the column "Zielbild" names the chosen plateau
  return base.map((c) => (c.id === 'target' && plateau ? { ...c, label: `Zielbild (${plateau})` } : c))
})

/** Columns of an own selection never collapse automatically (PF-32). */
const keepExpanded = computed(() => (view.value === 'custom' ? columns.value.map((c) => c.id) : []))

function setView(next: ApplicationColumnViewId) {
  prefs.columnView = next
}

// Keep the sort when its column is still visible after switching the view, otherwise sort by application (PF-34).
watch(columns, (list) => {
  const keys = new Set(list.map((c) => c.sortKey).filter((k): k is string => Boolean(k)))
  const next = keepSortForColumns(filters.sort.value, keys, DEFAULT_APPLICATION_SORT)
  if (next !== filters.sort.value) filters.setSort(next)
})

// PF-21: "Pflegebedarf" switches to the column view with the open fields and back again.
let viewBeforeNeeds: ApplicationColumnViewId | null = null
watch(
  () => state.value.missing,
  (missing, was) => {
    if (missing && !was) {
      if (prefs.columnView !== 'needs') {
        viewBeforeNeeds = prefs.columnView
        prefs.columnView = 'needs'
      }
    } else if (!missing && was && viewBeforeNeeds) {
      prefs.columnView = viewBeforeNeeds
      viewBeforeNeeds = null
    }
  },
)

// ─── "Spalten anpassen …" ───────────────────────────────────────────────────────────────────────

const columnsDialogOpen = ref(false)
const draftColumns = ref<string[]>([])

function openColumnsDialog() {
  draftColumns.value = hasCustomColumns.value ? [...prefs.customColumns] : columns.value.map((c) => c.id)
  columnsDialogOpen.value = true
}

function toggleDraftColumn(id: string, checked: boolean) {
  draftColumns.value = checked ? [...draftColumns.value, id] : draftColumns.value.filter((c) => c !== id)
}

function applyColumns() {
  prefs.customColumns = APPLICATION_COLUMNS.filter((c) => draftColumns.value.includes(c.id)).map((c) => c.id)
  prefs.columnView = prefs.customColumns.length > 0 ? 'custom' : 'assessment'
  columnsDialogOpen.value = false
}

function onDialogKeydown(event: KeyboardEvent) {
  if (event.key === 'Escape') {
    event.stopPropagation()
    columnsDialogOpen.value = false
  }
}

// ─── Rows ───────────────────────────────────────────────────────────────────────────────────────

const rows = filters.sortedApplications

function rowKey(item: ApplicationPortfolioItemDto) {
  return item.elementId
}

function selectRow(elementId: string) {
  workspace.selectElement(elementId, null)
}

function shortPath(path: string): { text: string; full: string } {
  const parts = path.split(/\s*\/\s*/).filter(Boolean)
  if (parts.length <= 1) return { text: path || '–', full: path }
  return { text: `… / ${parts[parts.length - 1]}`, full: path }
}

function formatDate(iso: string | null | undefined): string {
  if (!iso) return '–'
  const d = new Date(iso)
  if (Number.isNaN(d.getTime())) return iso
  return d.toLocaleDateString('de-CH', { year: 'numeric', month: '2-digit', day: '2-digit' })
}

function isPast(isoDate: string | null | undefined): boolean {
  if (!isoDate) return false
  return isoDate < new Date().toISOString().slice(0, 10)
}

function targetLabel(item: ApplicationPortfolioItemDto): { text: string; tone: string } {
  const plateau = filters.plateauId.value
  if (!plateau) return { text: '–', tone: 'muted' }
  const status = item.plateauStatuses?.find((p) => p.plateauElementId === plateau)?.targetStatus
  if (!status) return { text: 'Offen', tone: 'muted' }
  return {
    text: PORTFOLIO_TARGET_STATUS_LABELS[status],
    tone: status === 'InTarget' ? 'ok' : status === 'Transition' ? 'warn' : 'danger',
  }
}

function openExceptions(item: ApplicationPortfolioItemDto): number {
  return (item.exceptions ?? []).filter((e) => e.isOpen).length
}

// ─── Row menu (PF-33) ───────────────────────────────────────────────────────────────────────────

type RowAction = 'assess' | 'impact' | 'history' | 'model'

function runRowAction(action: RowAction, item: ApplicationPortfolioItemDto, close: () => void) {
  close()
  if (action === 'assess') nav.openApplication(item.elementId, 'assessment')
  else if (action === 'history') nav.openApplication(item.elementId, 'history')
  else if (action === 'impact') emit('open-impact', item.elementId)
  else emit('show-in-model', item.elementId)
}

// ─── Scroll position (PF-46) ────────────────────────────────────────────────────────────────────

onMounted(async () => {
  await nextTick()
  tableRef.value?.setScrollTop(workspace.areaState.portfolio.listScroll.applications)
})

function onScroll(top: number) {
  workspace.areaState.portfolio.listScroll.applications = top
}

onBeforeUnmount(() => {
  columnsDialogOpen.value = false
})
</script>

<template>
  <div class="app-list">
    <PortfolioFilterBar mode="applications">
      <template #right>
        <ShellMenu label="Spaltenansicht wählen" trigger-class="btn btn-secondary btn-sm" align="right">
          <template #trigger>
            <Columns3 :size="13" />
            <span>Spalten: {{ APPLICATION_COLUMN_VIEW_LABELS[view] }}</span>
            <ChevronDown :size="12" />
          </template>
          <template #default="{ close }">
            <button
              v-for="id in PREDEFINED_COLUMN_VIEWS"
              :key="id"
              type="button"
              role="menuitem"
              class="shell-menu-item"
              :aria-current="view === id ? 'true' : undefined"
              @click="setView(id); close()"
            >
              {{ APPLICATION_COLUMN_VIEW_LABELS[id] }}
              <Check v-if="view === id" :size="13" class="shell-menu-check" />
            </button>
            <button
              v-if="hasCustomColumns"
              type="button"
              role="menuitem"
              class="shell-menu-item"
              :aria-current="view === 'custom' ? 'true' : undefined"
              @click="setView('custom'); close()"
            >
              {{ APPLICATION_COLUMN_VIEW_LABELS.custom }}
              <Check v-if="view === 'custom'" :size="13" class="shell-menu-check" />
            </button>
            <div class="shell-menu-sep" role="separator" />
            <button type="button" role="menuitem" class="shell-menu-item" @click="close(); openColumnsDialog()">
              Spalten anpassen …
            </button>
          </template>
        </ShellMenu>
      </template>
    </PortfolioFilterBar>

    <DataTable
      v-if="config"
      ref="tableRef"
      :columns="columns"
      :rows="rows"
      :row-key="rowKey"
      :row-label="(item) => item.title"
      first-column-label="Applikation"
      :first-column-width="APPLICATION_FIRST_COLUMN_WIDTH"
      :action-column-width="ROW_ACTION_COLUMN_WIDTH"
      :selected-key="workspace.selectedElementId"
      :marked-key="workspace.areaState.portfolio.lastOpenedElementId"
      :sort="filters.sort.value"
      :keep-expanded="keepExpanded"
      caption="Applikationen"
      empty-text="Keine Applikationen entsprechen den aktuellen Filterkriterien."
      @select="selectRow"
      @open="nav.openApplication($event)"
      @sort="filters.setSort"
      @customize-columns="openColumnsDialog"
      @scroll="onScroll"
    >
      <template #first="{ row, open }">
        <div class="app-cell">
          <div class="app-name-row">
            <button type="button" class="app-name" :title="row.title" @click.stop="open()">{{ row.title }}</button>
            <span v-if="row.alias" class="alias-tag">{{ row.alias }}</span>
          </div>
          <span class="app-pkg" :title="shortPath(row.packagePath).full">{{ shortPath(row.packagePath).text }}</span>
        </div>
      </template>

      <template #cell-business="{ row }">
        <div class="score-cell">
          <strong>{{ formatPortfolioScore(row.businessScore) }}</strong>
          <span class="muted">{{ row.ratedBusinessCriteriaCount }}/{{ row.totalBusinessCriteriaCount }}</span>
        </div>
      </template>
      <template #cell-technical="{ row }">
        <div class="score-cell">
          <strong>{{ formatPortfolioScore(row.technicalScore) }}</strong>
          <span class="muted">{{ row.ratedTechnicalCriteriaCount }}/{{ row.totalTechnicalCriteriaCount }}</span>
        </div>
      </template>
      <template #cell-recommendation="{ row }">
        <div v-if="config" class="rec-cell">
          <span
            class="rec-badge"
            :style="{
              background: getRecommendationStyle(row.autoRecommendation, config).bgColor,
              color: getRecommendationStyle(row.autoRecommendation, config).pointColor,
              borderColor: getRecommendationStyle(row.autoRecommendation, config).pointColor,
            }"
          >
            {{ getRecommendationStyle(row.autoRecommendation, config).label }}
          </span>
          <span
            v-if="row.hasManualOverride && row.manualRecommendation"
            class="rec-badge manual"
            :title="`Manuelle Abweichung: ${row.manualJustification}`"
            :style="{
              background: getRecommendationStyle(row.manualRecommendation, config).pointColor,
              borderColor: getRecommendationStyle(row.manualRecommendation, config).pointColor,
            }"
          >
            <ShieldAlert :size="11" /> {{ getRecommendationStyle(row.manualRecommendation, config).label }}
          </span>
        </div>
      </template>
      <template #cell-criticality="{ row }">
        {{ row.businessCriticality ? PORTFOLIO_CRITICALITY_LABELS[row.businessCriticality] : '–' }}
      </template>
      <template #cell-owner="{ row }">
        <span class="ellipsis" :title="row.owner">{{ row.owner || '–' }}</span>
      </template>
      <template #cell-nextReview="{ row }">
        <div class="stack">
          <span>{{ formatDate(row.nextReviewDueAt ?? row.lastAssessedAt) }}</span>
          <span v-if="row.isReviewDue" class="due-badge" :title="`Überprüfung fällig seit ${formatDate(row.nextReviewDueAt)}`">
            <Clock :size="11" /> Fällig
          </span>
        </div>
      </template>

      <template #cell-lifecycle="{ row }">
        {{ row.lifecycleStatus ? PORTFOLIO_LIFECYCLE_LABELS[row.lifecycleStatus] : '–' }}
      </template>
      <template #cell-eol="{ row }">
        <span :class="{ danger: isPast(row.endOfLifeDate) }">{{ formatDate(row.endOfLifeDate) }}</span>
      </template>
      <template #cell-golive="{ row }">{{ formatDate(row.plannedGoLiveDate) }}</template>
      <template #cell-retire="{ row }">{{ formatDate(row.plannedRetirementDate) }}</template>
      <template #cell-cost="{ row }">
        {{ config ? formatPortfolioCurrency(row.annualOperatingCost, config.currencyCode) : '–' }}
      </template>
      <template #cell-techCost="{ row }">
        {{ config ? formatPortfolioCurrency(row.allocatedTechnologyCost, config.currencyCode) : '–' }}
      </template>
      <template #cell-totalCost="{ row }">
        <strong>{{ config ? formatPortfolioCurrency(row.totalAnnualCost, config.currencyCode) : '–' }}</strong>
      </template>
      <template #cell-target="{ row }">
        <span class="pill" :class="targetLabel(row).tone">{{ targetLabel(row).text }}</span>
      </template>

      <template #cell-capabilities="{ row }">
        <span v-if="(row.capabilities?.length ?? 0) === 0" class="pill warn" title="Keine direkte Realization-Beziehung zu einer ArchiMate Capability vorhanden.">
          Capability fehlt
        </span>
        <span v-else class="ellipsis" :title="row.capabilities!.map((c) => c.title).join(', ')">
          {{ row.capabilities![0].title }}<template v-if="row.capabilities!.length > 1"> +{{ row.capabilities!.length - 1 }}</template>
        </span>
      </template>
      <template #cell-technologies="{ row }">{{ row.technologies?.length ?? 0 }}</template>
      <template #cell-flows="{ row }">{{ row.flows?.length ?? 0 }}</template>
      <template #cell-interfaces="{ row }">{{ row.applicationInterfaces?.length ?? 0 }}</template>
      <template #cell-exceptions="{ row }">
        <span v-if="openExceptions(row) > 0" class="pill warn"><ShieldAlert :size="11" /> {{ openExceptions(row) }} offen</span>
        <span v-else class="muted">0 offen</span>
      </template>

      <template #cell-needs="{ row }">
        <span v-if="(row.missingFields?.length ?? 0) === 0" class="pill ok">Vollständig</span>
        <div v-else class="chips">
          <span v-for="field in row.missingFields!.slice(0, 3)" :key="field" class="chip">
            {{ PORTFOLIO_MISSING_FIELD_LABELS[field] || field }}
          </span>
          <span v-if="row.missingFields!.length > 3" class="chip">+{{ row.missingFields!.length - 3 }}</span>
        </div>
      </template>
      <template #cell-review="{ row }">
        <div class="stack">
          <span>{{ row.lastReviewedAt ? formatDate(row.lastReviewedAt) : 'Offen' }}</span>
          <span v-if="row.lastReviewedByDisplayName" class="muted">{{ row.lastReviewedByDisplayName }}</span>
        </div>
      </template>
      <template #cell-orgUnit="{ row }">
        <span class="ellipsis" :title="row.organizationalUnit">{{ row.organizationalUnit || '–' }}</span>
      </template>
      <template #cell-category="{ row }">
        <span class="ellipsis" :title="row.applicationCategory">{{ row.applicationCategory || '–' }}</span>
      </template>

      <template #actions="{ row }">
        <ShellMenu :label="`Aktionen für ${row.title}`" align="right" trigger-class="row-menu-trigger" floating>
          <template #trigger><MoreHorizontal :size="15" /></template>
          <template #default="{ close }">
            <button type="button" role="menuitem" class="shell-menu-item" @click="runRowAction('assess', row, close)">
              {{ row.canEdit ? 'Bewerten' : 'Details' }}
            </button>
            <button type="button" role="menuitem" class="shell-menu-item" @click="runRowAction('impact', row, close)">
              Auswirkung anzeigen
            </button>
            <button type="button" role="menuitem" class="shell-menu-item" @click="runRowAction('history', row, close)">
              Historie
            </button>
            <button type="button" role="menuitem" class="shell-menu-item" @click="runRowAction('model', row, close)">
              Im Modell öffnen
            </button>
          </template>
        </ShellMenu>
      </template>
    </DataTable>

    <!-- "Spalten anpassen …" (PF-30) -->
    <div v-if="columnsDialogOpen" class="columns-backdrop" @mousedown.self="columnsDialogOpen = false">
      <div class="columns-dialog" role="dialog" aria-modal="true" aria-labelledby="columns-title" tabindex="-1" @keydown="onDialogKeydown">
        <header class="columns-head">
          <h2 id="columns-title">Spalten anpassen</h2>
          <button type="button" class="icon-btn" aria-label="Schliessen" @click="columnsDialogOpen = false"><X :size="15" /></button>
        </header>
        <p class="columns-hint">Die Auswahl erscheint als Ansicht „Eigene“ und wird pro Person und Workspace gemerkt.</p>
        <ul class="columns-list">
          <li v-for="column in APPLICATION_COLUMNS" :key="column.id">
            <label>
              <input
                type="checkbox"
                :checked="draftColumns.includes(column.id)"
                @change="toggleDraftColumn(column.id, ($event.target as HTMLInputElement).checked)"
              />
              {{ column.label }}
            </label>
          </li>
        </ul>
        <footer class="columns-foot">
          <button type="button" class="btn btn-ghost btn-sm" @click="columnsDialogOpen = false">Abbrechen</button>
          <button type="button" class="btn btn-primary btn-sm" @click="applyColumns">Übernehmen</button>
        </footer>
      </div>
    </div>
  </div>
</template>

<style scoped>
.app-list {
  display: flex;
  flex-direction: column;
  gap: 10px;
  flex: 1;
  min-height: 0;
  min-width: 0;
}

.app-cell {
  display: flex;
  flex-direction: column;
  gap: 2px;
  min-width: 0;
}

.app-name-row {
  display: flex;
  align-items: flex-start;
  gap: 6px;
  min-width: 0;
}

.app-name {
  padding: 0;
  border: 0;
  background: none;
  color: var(--accent);
  font: inherit;
  font-weight: 700;
  text-align: left;
  cursor: pointer;
  display: -webkit-box;
  -webkit-line-clamp: 2;
  -webkit-box-orient: vertical;
  overflow: hidden;
  word-break: break-word;
}

.app-name:hover {
  text-decoration: underline;
}

.alias-tag {
  flex: none;
  padding: 1px 5px;
  border: 1px solid var(--border);
  border-radius: 4px;
  background: var(--bg-subtle);
  color: var(--text-muted);
  font-size: 10.5px;
}

.app-pkg {
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
  font-size: 11px;
  color: var(--text-muted);
}

.score-cell {
  display: flex;
  align-items: baseline;
  gap: 6px;
  white-space: nowrap;
}

.muted {
  color: var(--text-muted);
  font-size: 11px;
}

.danger {
  color: #b91c1c;
}

.ellipsis {
  display: block;
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
}

.stack {
  display: flex;
  flex-direction: column;
  gap: 3px;
  white-space: nowrap;
}

.rec-cell {
  display: flex;
  flex-direction: column;
  align-items: flex-start;
  gap: 4px;
}

.rec-badge {
  display: inline-flex;
  align-items: center;
  gap: 4px;
  max-width: 100%;
  padding: 2px 8px;
  border: 1px solid transparent;
  border-radius: 999px;
  font-size: 11px;
  font-weight: 600;
  white-space: nowrap;
}

.rec-badge.manual {
  color: #fff;
}

.due-badge {
  display: inline-flex;
  align-items: center;
  gap: 4px;
  width: fit-content;
  padding: 1px 6px;
  border-radius: 999px;
  background: #fee2e2;
  color: #991b1b;
  font-size: 10.5px;
  font-weight: 600;
}

.pill {
  display: inline-flex;
  align-items: center;
  gap: 4px;
  padding: 1px 8px;
  border-radius: 999px;
  background: var(--bg-subtle);
  color: var(--text-secondary);
  font-size: 11px;
  font-weight: 600;
  white-space: nowrap;
}

.pill.ok {
  background: #dcfce7;
  color: #166534;
}

.pill.warn {
  background: #fef3c7;
  color: #92400e;
}

.pill.danger {
  background: #fee2e2;
  color: #991b1b;
}

.chips {
  display: flex;
  flex-wrap: wrap;
  gap: 4px;
}

.chip {
  padding: 1px 7px;
  border: 1px solid #fcd34d;
  border-radius: 999px;
  background: #fffbeb;
  color: #92400e;
  font-size: 10.5px;
  font-weight: 600;
  white-space: nowrap;
}

/* The row menu shows on hover and focus, but stays reachable by keyboard (PF-33) */
:deep(.row-menu-trigger) {
  opacity: 0;
  padding: 4px;
  color: var(--text-secondary);
}

:deep(.dt-row:hover .row-menu-trigger),
:deep(.dt-row:focus-within .row-menu-trigger),
:deep(.dt-row.selected .row-menu-trigger),
:deep(.row-menu-trigger[aria-expanded='true']) {
  opacity: 1;
}

.columns-backdrop {
  position: fixed;
  inset: 0;
  z-index: 950;
  display: flex;
  align-items: center;
  justify-content: center;
  background: rgba(15, 23, 42, 0.35);
}

.columns-dialog {
  width: min(380px, calc(100vw - 32px));
  max-height: calc(100vh - 64px);
  display: flex;
  flex-direction: column;
  background: var(--bg-surface);
  border: 1px solid var(--border);
  border-radius: var(--radius-lg);
  box-shadow: var(--shadow-lg);
}

.columns-head,
.columns-foot {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 8px;
  padding: 12px 16px;
}

.columns-foot {
  justify-content: flex-end;
  border-top: 1px solid var(--border);
}

.columns-head h2 {
  margin: 0;
  font-size: 15px;
}

.columns-hint {
  margin: 0;
  padding: 0 16px 8px;
  font-size: 12px;
  color: var(--text-muted);
}

.columns-list {
  margin: 0;
  padding: 0 16px 10px;
  list-style: none;
  overflow-y: auto;
}

.columns-list label {
  display: flex;
  align-items: center;
  gap: 8px;
  padding: 4px 0;
  font-size: 13px;
}
</style>
