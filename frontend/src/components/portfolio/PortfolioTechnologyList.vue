<script setup lang="ts">
import { computed, nextTick, onMounted, ref } from 'vue'
import { MoreHorizontal } from 'lucide-vue-next'
import DataTable from '@/components/ui/DataTable.vue'
import ShellMenu from '@/components/shell/ShellMenu.vue'
import PortfolioFilterBar from '@/components/portfolio/PortfolioFilterBar.vue'
import { useWorkspaceStore } from '@/stores/workspace'
import { usePortfolioFilters } from '@/composables/usePortfolioFilters'
import { usePortfolioNavigation } from '@/composables/usePortfolioNavigation'
import {
  ELEMENT_TYPE_META,
  TECHNOLOGY_STANDARD_STATUS_LABELS,
  type TechnologyPortfolioItemDto,
  type TechnologyStandardStatus,
} from '@/types/models'
import { parseSort } from '@/utils/dataTableColumns'
import { formatPortfolioCurrency } from '@/utils/portfolioCalculator'
import { TECHNOLOGY_COLUMNS, TECHNOLOGY_FIRST_COLUMN_WIDTH } from '@/utils/portfolioColumns'
import { ROW_ACTION_COLUMN_WIDTH } from '@/utils/portfolioColumns'

/**
 * Sub page "Technologien" (REQ-IA-08 PF-35): same pattern as the application list – fixed first column, "Pflegebedarf"
 * switch, row menu and column prioritisation – but without column views, as the number of columns is small.
 */
const emit = defineEmits<{
  'open-impact': [elementId: string]
  'show-in-model': [elementId: string]
}>()

const workspace = useWorkspaceStore()
const filters = usePortfolioFilters()
const nav = usePortfolioNavigation()

const tableRef = ref<{ setScrollTop: (top: number) => void } | null>(null)
const rows = filters.sortedTechnologies
const currencyCode = computed(() => workspace.portfolioConfig?.currencyCode ?? 'CHF')
const sort = computed(() => parseSort(filters.state.value.sort, { key: 'title', dir: 'asc' }))

function rowKey(tech: TechnologyPortfolioItemDto) {
  return tech.elementId
}

function isPast(isoDate: string | null | undefined): boolean {
  if (!isoDate) return false
  return isoDate < new Date().toISOString().slice(0, 10)
}

function statusTone(status: TechnologyStandardStatus | null | undefined): string {
  switch (status) {
    case 'Approved':
      return 'ok'
    case 'Trial':
      return 'info'
    case 'Restricted':
      return 'warn'
    case 'Retired':
      return 'danger'
    default:
      return 'muted'
  }
}

function setSort(next: { key: string; dir: 'asc' | 'desc' }) {
  filters.update({ sort: next.key === 'title' && next.dir === 'asc' ? '' : `${next.key}:${next.dir}` })
}

function formatDate(iso: string | null | undefined): string {
  if (!iso) return '–'
  const d = new Date(iso)
  return Number.isNaN(d.getTime()) ? iso : d.toLocaleDateString('de-CH', { year: 'numeric', month: '2-digit', day: '2-digit' })
}

function runRowAction(action: 'open' | 'impact' | 'model', tech: TechnologyPortfolioItemDto, close: () => void) {
  close()
  if (action === 'open') nav.openTechnology(tech.elementId)
  else if (action === 'impact') emit('open-impact', tech.elementId)
  else emit('show-in-model', tech.elementId)
}

onMounted(async () => {
  await nextTick()
  tableRef.value?.setScrollTop(workspace.areaState.portfolio.listScroll.technologies)
})

function onScroll(top: number) {
  workspace.areaState.portfolio.listScroll.technologies = top
}
</script>

<template>
  <div class="tech-list">
    <PortfolioFilterBar mode="technologies" />

    <DataTable
      ref="tableRef"
      :columns="TECHNOLOGY_COLUMNS"
      :rows="rows"
      :row-key="rowKey"
      :row-label="(tech) => tech.title"
      first-column-label="Technologie"
      :first-column-width="TECHNOLOGY_FIRST_COLUMN_WIDTH"
      :action-column-width="ROW_ACTION_COLUMN_WIDTH"
      :selected-key="workspace.selectedElementId"
      :marked-key="workspace.areaState.portfolio.lastOpenedElementId"
      :sort="sort"
      caption="Technologien"
      empty-text="Keine Technologieelemente (System Software, Node, Technology Service) gefunden."
      @select="workspace.selectElement($event, null)"
      @open="nav.openTechnology($event)"
      @sort="setSort"
      @scroll="onScroll"
    >
      <template #first="{ row, open }">
        <div class="tech-cell">
          <div class="tech-name-row">
            <button type="button" class="tech-name" :title="row.title" @click.stop="open()">{{ row.title }}</button>
            <span v-if="row.alias" class="alias-tag">{{ row.alias }}</span>
          </div>
          <span class="tech-pkg" :title="row.packagePath">{{ row.packagePath || '–' }}</span>
        </div>
      </template>

      <template #cell-type="{ row }">
        <span class="type-pill">{{ ELEMENT_TYPE_META[row.elementType]?.label || row.elementType }}</span>
      </template>
      <template #cell-status="{ row }">
        <span class="pill" :class="statusTone(row.technologyStandardStatus)">
          {{ row.technologyStandardStatus ? TECHNOLOGY_STANDARD_STATUS_LABELS[row.technologyStandardStatus] : 'Ohne Status' }}
        </span>
      </template>
      <template #cell-support="{ row }">
        <span :class="{ danger: isPast(row.vendorSupportEndDate) }">{{ formatDate(row.vendorSupportEndDate) }}</span>
      </template>
      <template #cell-techAnnualCost="{ row }">
        {{ formatPortfolioCurrency(row.technologyAnnualCost, currencyCode) }}
      </template>
      <template #cell-usage="{ row }">
        <span v-if="row.linkedApplications.length === 0" class="muted">Keine Zuordnung</span>
        <span v-else class="ellipsis" :title="row.linkedApplications.map((a) => a.title).join(', ')">
          {{ row.linkedApplications[0].title }}<template v-if="row.linkedApplications.length > 1"> +{{ row.linkedApplications.length - 1 }}</template>
        </span>
      </template>
      <template #cell-review="{ row }">
        <div class="stack">
          <span>{{ row.lastReviewedAt ? formatDate(row.lastReviewedAt) : 'Offen' }}</span>
          <span v-if="row.lastReviewedByDisplayName" class="muted">{{ row.lastReviewedByDisplayName }}</span>
        </div>
      </template>

      <template #actions="{ row }">
        <ShellMenu :label="`Aktionen für ${row.title}`" align="right" trigger-class="row-menu-trigger" floating>
          <template #trigger><MoreHorizontal :size="15" /></template>
          <template #default="{ close }">
            <button type="button" role="menuitem" class="shell-menu-item" @click="runRowAction('open', row, close)">
              {{ row.canEdit ? 'Pflegen' : 'Details' }}
            </button>
            <button type="button" role="menuitem" class="shell-menu-item" @click="runRowAction('impact', row, close)">
              Auswirkung anzeigen
            </button>
            <button type="button" role="menuitem" class="shell-menu-item" @click="runRowAction('model', row, close)">
              Im Modell öffnen
            </button>
          </template>
        </ShellMenu>
      </template>
    </DataTable>
  </div>
</template>

<style scoped>
.tech-list {
  display: flex;
  flex-direction: column;
  gap: 10px;
  flex: 1;
  min-height: 0;
  min-width: 0;
}

.tech-cell {
  display: flex;
  flex-direction: column;
  gap: 2px;
  min-width: 0;
}

.tech-name-row {
  display: flex;
  align-items: flex-start;
  gap: 6px;
}

.tech-name {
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

.tech-name:hover {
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

.tech-pkg {
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
  font-size: 11px;
  color: var(--text-muted);
}

.type-pill {
  display: inline-block;
  max-width: 100%;
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
  padding: 1px 7px;
  border: 1px solid var(--border);
  border-radius: 4px;
  background: var(--bg-subtle);
  font-size: 11px;
}

.pill {
  display: inline-flex;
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

.pill.info {
  background: #e0f2fe;
  color: #075985;
}

.pill.warn {
  background: #fef3c7;
  color: #92400e;
}

.pill.danger {
  background: #fee2e2;
  color: #991b1b;
}

.danger {
  color: #b91c1c;
}

.muted {
  color: var(--text-muted);
  font-size: 11px;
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
}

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
</style>
