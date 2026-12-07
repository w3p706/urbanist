<script setup lang="ts">
import { computed, onBeforeUnmount, onMounted } from 'vue'
import { AlertTriangle, Star } from 'lucide-vue-next'
import { dataExportSource } from '@/composables/portfolioExportBridge'
import { usePortfolioFilters } from '@/composables/usePortfolioFilters'
import { usePortfolioNavigation } from '@/composables/usePortfolioNavigation'
import { useWorkspaceStore } from '@/stores/workspace'
import {
  buildCrudLookup,
  cellKey,
  crudCellText,
  crudCellTitle,
  exportCrudMatrixAsCsv,
  isWriterCell,
} from '@/utils/dataPortfolio'
import { exportCrudMatrix } from '@/utils/dataPortfolioExport'
import type { CrudCellDto, DataAxis } from '@/types/models'

/**
 * CRUD matrix (Portfolio › Daten): objects as rows, accessors (applications or processes) as columns, the cells show
 * Create / Read / Update / Delete. Letters in italics are derived (from the access direction or via the realization chain), bold ones are maintained
 * on the relationship. A star marks the system of record.
 */
const workspace = useWorkspaceStore()
const filters = usePortfolioFilters()
const nav = usePortfolioNavigation()

const AXIS_LABELS: Record<DataAxis, string> = { applications: 'Applikationen', processes: 'Prozesse' }
const AXES: DataAxis[] = ['applications', 'processes']

const axis = computed(() => filters.state.value.daxis)
const portfolio = computed(() => workspace.dataPortfolio)
const rows = computed(() => filters.sortedDataObjects.value)
const lookup = computed(() => buildCrudLookup(portfolio.value?.cells ?? []))

/** Columns without any cell in the visible rows are hidden – a matrix full of empty columns helps nobody. */
const columns = computed(() => {
  const all = portfolio.value?.columns ?? []
  const rowIds = rows.value.map((r) => r.elementId)
  const used = all.filter((col) => rowIds.some((id) => lookup.value.has(cellKey(id, col.elementId))))
  return used.length > 0 ? used : all
})

function cellOf(rowId: string, columnId: string): CrudCellDto | undefined {
  return lookup.value.get(cellKey(rowId, columnId))
}

function rowConflict(rowId: string): boolean {
  return (portfolio.value?.conflicts ?? []).some((c) => c.elementId === rowId)
}

function selectCell(rowId: string, cell: CrudCellDto | undefined) {
  if (cell && cell.relationshipIds.length === 1 && cell.isExplicit) {
    workspace.selectRelationship(cell.relationshipIds[0])
    return
  }
  workspace.selectElement(rowId, null)
}

function setAxis(next: DataAxis) {
  filters.update({ daxis: next })
}

const axisLabel = computed(() => AXIS_LABELS[axis.value])

onMounted(() => {
  dataExportSource.value = {
    kind: 'crud',
    label: 'CRUD-Matrix',
    exportImage: (format) =>
      exportCrudMatrix({
        format,
        projectName: workspace.project?.name || 'Workspace',
        axisLabel: axisLabel.value,
        rows: rows.value,
        columns: columns.value,
        cells: portfolio.value?.cells ?? [],
      }),
    exportCsv: () =>
      exportCrudMatrixAsCsv(rows.value, columns.value, portfolio.value?.cells ?? [], workspace.project?.name || 'Workspace'),
  }
})

onBeforeUnmount(() => {
  if (dataExportSource.value?.kind === 'crud') dataExportSource.value = null
})
</script>

<template>
  <div class="crud-root">
    <div class="crud-toolbar">
      <div class="crud-axis-group" role="group" aria-label="Achse der Matrix">
        <button
          v-for="a in AXES"
          :key="a"
          type="button"
          class="crud-axis-btn"
          :class="{ active: axis === a }"
          :aria-pressed="axis === a"
          @click="setAxis(a)"
        >
          {{ AXIS_LABELS[a] }}
        </button>
      </div>
      <div class="crud-legend" aria-label="Legende">
        <span><b>C</b> Erstellen</span>
        <span><b>R</b> Lesen</span>
        <span><b>U</b> Ändern</span>
        <span><b>D</b> Löschen</span>
        <span><i>kursiv</i> = abgeleitet</span>
        <span><Star :size="11" /> führende Quelle</span>
      </div>
      <span class="crud-counter">{{ rows.length }} Objekte × {{ columns.length }} {{ axisLabel }}</span>
    </div>

    <div v-if="rows.length === 0 || columns.length === 0" class="crud-empty">
      Für diese Auswahl gibt es noch keine Zugriffe. Verbinde {{ axisLabel }} über «Zugriff»-Beziehungen mit Business
      Objects oder Data Objects, damit sie hier erscheinen.
    </div>

    <div v-else class="crud-scroll">
      <table class="crud-table">
        <thead>
          <tr>
            <th class="crud-sticky crud-corner">Objekt</th>
            <th v-for="col in columns" :key="col.elementId" class="crud-col-head" :title="col.packagePath">
              <button type="button" class="crud-col-btn" :class="{ retiring: col.isRetiring }" @click="workspace.selectElement(col.elementId, null)">
                <span class="crud-col-label">{{ col.title }}</span>
                <AlertTriangle v-if="col.isRetiring" :size="11" class="crud-col-warn" aria-label="Wird abgelöst" />
              </button>
            </th>
          </tr>
        </thead>
        <tbody>
          <tr v-for="row in rows" :key="row.elementId" :class="{ selected: workspace.selectedElementId === row.elementId }">
            <th class="crud-sticky crud-row-head">
              <button type="button" class="crud-row-link" @click="nav.openDataObject(row.elementId)">{{ row.title }}</button>
              <AlertTriangle v-if="rowConflict(row.elementId)" :size="12" class="crud-row-warn" aria-label="Konflikt" />
              <span class="crud-row-level">{{ row.elementType === 'ArchiMate_BusinessObject' ? 'BO' : 'DO' }}</span>
            </th>
            <td
              v-for="col in columns"
              :key="col.elementId"
              class="crud-cell"
              :class="{ writer: isWriterCell(cellOf(row.elementId, col.elementId)), empty: !cellOf(row.elementId, col.elementId) }"
              :title="crudCellTitle(cellOf(row.elementId, col.elementId))"
              @click="selectCell(row.elementId, cellOf(row.elementId, col.elementId))"
            >
              <template v-if="cellOf(row.elementId, col.elementId)">
                <span :class="{ derived: !cellOf(row.elementId, col.elementId)?.isExplicit }">
                  {{ crudCellText(cellOf(row.elementId, col.elementId)) }}
                </span>
                <Star v-if="cellOf(row.elementId, col.elementId)?.isSystemOfRecord" :size="10" class="crud-star" />
              </template>
            </td>
          </tr>
        </tbody>
      </table>
    </div>
  </div>
</template>

<style scoped>
.crud-root {
  display: flex;
  flex-direction: column;
  gap: 10px;
  padding: 14px 20px 24px;
  min-height: 0;
}

.crud-toolbar {
  display: flex;
  align-items: center;
  gap: 14px;
  flex-wrap: wrap;
}

.crud-axis-group {
  display: inline-flex;
  background: var(--bg-surface);
  border: 1px solid var(--border);
  border-radius: 8px;
  padding: 2px;
  gap: 2px;
}

.crud-axis-btn {
  border: none;
  background: transparent;
  padding: 5px 11px;
  border-radius: 6px;
  font-size: 12px;
  font-weight: 500;
  color: var(--text-secondary);
  cursor: pointer;
}

.crud-axis-btn.active {
  background: var(--accent);
  color: #fff;
}

.crud-legend {
  display: flex;
  flex-wrap: wrap;
  gap: 4px 12px;
  flex: 1;
  font-size: 11.5px;
  color: var(--text-secondary);
}

.crud-legend span {
  display: inline-flex;
  align-items: center;
  gap: 4px;
}

.crud-counter {
  font-size: 12px;
  color: var(--text-tertiary);
}

.crud-empty {
  padding: 40px 20px;
  text-align: center;
  color: var(--text-tertiary);
  border: 1px dashed var(--border);
  border-radius: 10px;
}

.crud-scroll {
  overflow: auto;
  border: 1px solid var(--border);
  border-radius: 10px;
  background: var(--bg-elevated);
  max-height: calc(100vh - 260px);
}

.crud-table {
  border-collapse: separate;
  border-spacing: 0;
  font-size: 12px;
}

.crud-table th,
.crud-table td {
  border-bottom: 1px solid var(--border);
  border-right: 1px solid var(--border);
}

.crud-col-head {
  position: sticky;
  top: 0;
  z-index: 2;
  background: var(--bg-surface);
  height: 150px;
  min-width: 38px;
  max-width: 38px;
  padding: 0;
  vertical-align: bottom;
}

.crud-col-btn {
  display: flex;
  flex-direction: column;
  align-items: center;
  justify-content: flex-end;
  gap: 4px;
  width: 100%;
  height: 100%;
  border: none;
  background: transparent;
  padding: 6px 2px;
  cursor: pointer;
  color: var(--text-secondary);
  font: inherit;
  font-weight: 600;
}

.crud-col-btn:hover {
  color: var(--accent);
}

.crud-col-btn.retiring {
  color: #8f2622;
}

.crud-col-label {
  writing-mode: vertical-rl;
  transform: rotate(180deg);
  max-height: 120px;
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
}

.crud-sticky {
  position: sticky;
  left: 0;
  z-index: 1;
  background: var(--bg-elevated);
  text-align: left;
  min-width: 230px;
  max-width: 280px;
}

.crud-corner {
  top: 0;
  z-index: 4;
  background: var(--bg-surface);
  padding: 8px 12px;
  color: var(--text-secondary);
  vertical-align: bottom;
}

.crud-row-head {
  padding: 6px 12px;
  white-space: nowrap;
}

.crud-row-link {
  border: none;
  background: transparent;
  padding: 0;
  font: inherit;
  font-weight: 600;
  color: var(--text-primary);
  cursor: pointer;
  text-align: left;
}

.crud-row-link:hover {
  color: var(--accent);
  text-decoration: underline;
}

.crud-row-warn {
  margin-left: 6px;
  color: #b91c1c;
  vertical-align: middle;
}

.crud-row-level {
  margin-left: 6px;
  font-size: 10px;
  font-weight: 700;
  padding: 0 4px;
  border-radius: 3px;
  background: var(--bg-surface);
  border: 1px solid var(--border);
  color: var(--text-secondary);
}

.crud-table tbody tr.selected .crud-row-head {
  background: rgba(59, 130, 246, 0.08);
}

.crud-cell {
  text-align: center;
  min-width: 38px;
  height: 30px;
  font-weight: 700;
  font-variant-numeric: tabular-nums;
  cursor: pointer;
  position: relative;
}

.crud-cell:not(.empty) {
  background: #e3effa;
  color: #1d4f82;
}

.crud-cell.writer {
  background: #fff3db;
  color: #7d4c0c;
}

.crud-cell .derived {
  font-style: italic;
  font-weight: 500;
}

.crud-star {
  position: absolute;
  top: 2px;
  right: 2px;
  color: #b7791f;
}
</style>
