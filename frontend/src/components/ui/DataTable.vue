<script setup lang="ts" generic="T">
import { computed, nextTick, onBeforeUnmount, onMounted, ref, watch } from 'vue'
import { ArrowDown, ArrowUp, ArrowUpDown, ChevronsLeftRight } from 'lucide-vue-next'
import {
  COLLAPSED_COLUMN_WIDTH,
  collapsibleEmptyColumns,
  layoutColumns,
  type DataTableColumnDef,
  type SortSpec,
} from '@/utils/dataTableColumns'

/**
 * Table with a width strategy instead of silently cut-off columns (REQ-IA-08 PF-31, PF-32, PF-50, PF-51):
 * - the first column is fixed on the left, the action column on the right,
 * - columns of priority 3, then 2 are hidden (with a hint) when the *container* is too narrow (not the window),
 * - columns that are empty for every row collapse to an icon and expand again with a click,
 * - long text is shortened by the cells themselves (ellipsis + tooltip).
 */
type Column = DataTableColumnDef & { isEmpty?: (row: T) => boolean }

const props = withDefaults(
  defineProps<{
    columns: readonly Column[]
    rows: readonly T[]
    rowKey: (row: T) => string
    rowLabel?: (row: T) => string
    firstColumnLabel: string
    firstColumnWidth?: number
    actionColumnWidth?: number
    selectedKey?: string | null
    /** Row marked after coming back from the detail page (PF-46). */
    markedKey?: string | null
    sort: SortSpec
    /** First column sort key. */
    firstSortKey?: string
    /** Columns of an own selection never collapse automatically (PF-32). */
    keepExpanded?: readonly string[]
    emptyText?: string
    caption?: string
  }>(),
  {
    rowLabel: undefined,
    firstColumnWidth: 280,
    actionColumnWidth: 48,
    selectedKey: null,
    markedKey: null,
    firstSortKey: 'title',
    keepExpanded: () => [],
    emptyText: 'Keine Einträge entsprechen den aktuellen Filterkriterien.',
    caption: '',
  },
)

const emit = defineEmits<{
  select: [key: string]
  open: [key: string]
  sort: [sort: SortSpec]
  'customize-columns': []
  scroll: [top: number]
}>()

const root = ref<HTMLElement | null>(null)
const scroller = ref<HTMLElement | null>(null)
const containerWidth = ref(0)

let observer: ResizeObserver | null = null
onMounted(() => {
  if (!root.value) return
  containerWidth.value = root.value.clientWidth
  if (typeof ResizeObserver !== 'undefined') {
    observer = new ResizeObserver((entries) => {
      const width = entries[0]?.contentRect.width
      if (typeof width === 'number') containerWidth.value = Math.round(width)
    })
    observer.observe(root.value)
  }
})
onBeforeUnmount(() => observer?.disconnect())

/** Columns the person expanded by hand although they are empty. */
const expandedByHand = ref(new Set<string>())

const keepExpandedSet = computed(() => new Set([...props.keepExpanded, ...expandedByHand.value]))
const collapsedIds = computed(() => collapsibleEmptyColumns(props.columns, props.rows, keepExpandedSet.value))

const layout = computed(() =>
  layoutColumns({
    columns: props.columns,
    containerWidth: containerWidth.value,
    fixedWidth: props.firstColumnWidth + props.actionColumnWidth,
    collapsedIds: collapsedIds.value,
  }),
)

const visibleColumns = computed(() => layout.value.visible)
const hiddenCount = computed(() => layout.value.hidden.length)

const tableMinWidth = computed(
  () =>
    props.firstColumnWidth +
    props.actionColumnWidth +
    visibleColumns.value.reduce(
      (sum, c) => sum + (collapsedIds.value.has(c.id) ? COLLAPSED_COLUMN_WIDTH : c.width),
      0,
    ),
)

function widthOf(column: Column): number {
  return collapsedIds.value.has(column.id) ? COLLAPSED_COLUMN_WIDTH : column.width
}

function toggleSort(sortKey: string, initialDir: 'asc' | 'desc' = 'asc') {
  if (props.sort.key === sortKey) {
    emit('sort', { key: sortKey, dir: props.sort.dir === 'asc' ? 'desc' : 'asc' })
  } else {
    emit('sort', { key: sortKey, dir: initialDir })
  }
}

function sortIcon(sortKey: string) {
  if (props.sort.key !== sortKey) return ArrowUpDown
  return props.sort.dir === 'asc' ? ArrowUp : ArrowDown
}

function ariaSort(sortKey?: string): 'ascending' | 'descending' | 'none' | undefined {
  if (!sortKey) return undefined
  if (props.sort.key !== sortKey) return 'none'
  return props.sort.dir === 'asc' ? 'ascending' : 'descending'
}

function expand(columnId: string) {
  expandedByHand.value = new Set([...expandedByHand.value, columnId])
}

// ─── Keyboard (NF-02) ───────────────────────────────────────────────────────────────────────────

const rowElements = ref(new Map<string, HTMLElement>())

function setRowRef(key: string, el: unknown) {
  if (el instanceof HTMLElement) rowElements.value.set(key, el)
  else rowElements.value.delete(key)
}

async function moveSelection(fromIndex: number, delta: number) {
  const next = props.rows[fromIndex + delta]
  if (!next) return
  const key = props.rowKey(next)
  emit('select', key)
  await nextTick()
  rowElements.value.get(key)?.focus()
}

function onRowKeydown(event: KeyboardEvent, row: T, index: number) {
  if (event.target !== event.currentTarget) return
  if (event.key === 'ArrowDown') {
    event.preventDefault()
    void moveSelection(index, 1)
  } else if (event.key === 'ArrowUp') {
    event.preventDefault()
    void moveSelection(index, -1)
  } else if (event.key === 'Enter') {
    event.preventDefault()
    emit('open', props.rowKey(row))
  } else if (event.key === ' ') {
    event.preventDefault()
    emit('select', props.rowKey(row))
  }
}

// ─── Scroll position (PF-46) ────────────────────────────────────────────────────────────────────

function onScroll() {
  emit('scroll', scroller.value?.scrollTop ?? 0)
}

function setScrollTop(top: number) {
  if (scroller.value) scroller.value.scrollTop = top
}

function scrollRowIntoView(key: string) {
  rowElements.value.get(key)?.scrollIntoView({ block: 'nearest' })
}

defineExpose({ setScrollTop, scrollRowIntoView })

watch(
  () => props.markedKey,
  async (key) => {
    if (!key) return
    await nextTick()
    scrollRowIntoView(key)
  },
)
</script>

<template>
  <div ref="root" class="data-table">
    <div v-if="hiddenCount > 0" class="dt-hint" role="status">
      <button type="button" class="dt-hint-btn" @click="emit('customize-columns')">
        <ChevronsLeftRight :size="12" />
        +{{ hiddenCount }} {{ hiddenCount === 1 ? 'Spalte' : 'Spalten' }} ausgeblendet
      </button>
    </div>

    <div ref="scroller" class="dt-scroll" @scroll.passive="onScroll">
      <div v-if="rows.length === 0" class="dt-empty">{{ emptyText }}</div>
      <table v-else class="dt-table" :style="{ minWidth: `${tableMinWidth}px` }">
        <caption v-if="caption" class="dt-caption">{{ caption }}</caption>
        <colgroup>
          <col :style="{ width: `${firstColumnWidth}px` }" />
          <col v-for="column in visibleColumns" :key="column.id" :style="{ width: `${widthOf(column)}px` }" />
          <col :style="{ width: `${actionColumnWidth}px` }" />
        </colgroup>
        <thead>
          <tr>
            <th class="dt-first dt-sticky-left" scope="col" :aria-sort="ariaSort(firstSortKey)">
              <button type="button" class="dt-sort-btn" @click="toggleSort(firstSortKey)">
                {{ firstColumnLabel }}
                <component :is="sortIcon(firstSortKey)" :size="12" />
              </button>
            </th>
            <th
              v-for="column in visibleColumns"
              :key="column.id"
              scope="col"
              :class="{ 'dt-collapsed': collapsedIds.has(column.id), 'dt-right': column.align === 'right' }"
              :aria-sort="collapsedIds.has(column.id) ? undefined : ariaSort(column.sortKey)"
            >
              <button
                v-if="collapsedIds.has(column.id)"
                type="button"
                class="dt-expand-btn"
                :title="`${column.label} – keine Angaben`"
                :aria-label="`${column.label} – keine Angaben, Spalte aufklappen`"
                @click="expand(column.id)"
              >
                <ChevronsLeftRight :size="13" />
              </button>
              <button
                v-else-if="column.sortKey"
                type="button"
                class="dt-sort-btn"
                :title="column.label"
                @click="toggleSort(column.sortKey, 'asc')"
              >
                <span class="dt-th-label">{{ column.label }}</span>
                <component :is="sortIcon(column.sortKey)" :size="12" />
              </button>
              <span v-else class="dt-th-label" :title="column.label">{{ column.label }}</span>
            </th>
            <th class="dt-actions dt-sticky-right" scope="col">
              <span class="sr-only">Aktionen</span>
            </th>
          </tr>
        </thead>
        <tbody>
          <tr
            v-for="(row, index) in rows"
            :key="rowKey(row)"
            :ref="(el) => setRowRef(rowKey(row), el)"
            class="dt-row"
            :class="{ selected: rowKey(row) === selectedKey, marked: rowKey(row) === markedKey }"
            tabindex="0"
            :aria-selected="rowKey(row) === selectedKey"
            :aria-label="rowLabel ? rowLabel(row) : undefined"
            @click="emit('select', rowKey(row))"
            @dblclick="emit('open', rowKey(row))"
            @keydown="onRowKeydown($event, row, index)"
          >
            <td class="dt-first dt-sticky-left">
              <slot name="first" :row="row" :open="() => emit('open', rowKey(row))" />
            </td>
            <td
              v-for="column in visibleColumns"
              :key="column.id"
              :class="{ 'dt-collapsed': collapsedIds.has(column.id), 'dt-right': column.align === 'right' }"
            >
              <slot v-if="!collapsedIds.has(column.id)" :name="`cell-${column.id}`" :row="row" />
            </td>
            <td class="dt-actions dt-sticky-right" @click.stop @dblclick.stop>
              <slot name="actions" :row="row" />
            </td>
          </tr>
        </tbody>
      </table>
    </div>
  </div>
</template>

<style scoped>
.data-table {
  display: flex;
  flex-direction: column;
  flex: 1;
  min-width: 0;
  min-height: 0;
  background: var(--bg-surface);
  border: 1px solid var(--border);
  border-radius: var(--radius-lg);
  overflow: hidden;
}

.dt-hint {
  display: flex;
  justify-content: flex-end;
  padding: 4px 10px;
  border-bottom: 1px solid var(--border);
  background: var(--bg-subtle);
}

.dt-hint-btn {
  display: inline-flex;
  align-items: center;
  gap: 5px;
  padding: 2px 6px;
  border: 0;
  border-radius: var(--radius-sm);
  background: transparent;
  color: var(--text-secondary);
  font: inherit;
  font-size: 11.5px;
  font-weight: 600;
  cursor: pointer;
}

.dt-hint-btn:hover {
  background: var(--bg-hover);
  color: var(--text-primary);
}

.dt-scroll {
  flex: 1;
  min-height: 0;
  overflow: auto;
}

.dt-empty {
  padding: 28px;
  text-align: center;
  color: var(--text-muted);
  font-size: 13px;
}

.dt-caption {
  position: absolute;
  width: 1px;
  height: 1px;
  overflow: hidden;
  clip: rect(0, 0, 0, 0);
}

.dt-table {
  width: 100%;
  table-layout: fixed;
  border-collapse: separate;
  border-spacing: 0;
  font-size: 12.5px;
}

.dt-table th,
.dt-table td {
  padding: 8px 10px;
  border-bottom: 1px solid var(--border);
  text-align: left;
  vertical-align: middle;
  overflow: hidden;
  text-overflow: ellipsis;
  background: var(--bg-surface);
}

.dt-table th {
  position: sticky;
  top: 0;
  z-index: 3;
  background: var(--bg-subtle);
  color: var(--text-secondary);
  font-weight: 600;
  white-space: nowrap;
}

.dt-right {
  text-align: right !important;
}

.dt-sticky-left {
  position: sticky;
  left: 0;
  z-index: 2;
  box-shadow: 1px 0 0 var(--border);
}

.dt-sticky-right {
  position: sticky;
  right: 0;
  z-index: 2;
  box-shadow: -1px 0 0 var(--border);
}

.dt-table th.dt-sticky-left,
.dt-table th.dt-sticky-right {
  z-index: 4;
}

.dt-collapsed {
  padding-left: 4px !important;
  padding-right: 4px !important;
  text-align: center !important;
}

.dt-row {
  cursor: pointer;
  outline: none;
}

.dt-row:hover td {
  background: var(--bg-hover);
}

.dt-row:focus-visible td {
  background: var(--bg-hover);
}

.dt-row:focus-visible td:first-child {
  box-shadow: inset 2px 0 0 var(--accent), 1px 0 0 var(--border);
}

.dt-row.selected td {
  background: var(--accent-soft);
}

.dt-row.marked td:first-child {
  box-shadow: inset 3px 0 0 var(--accent), 1px 0 0 var(--border);
}

.dt-sort-btn,
.dt-expand-btn {
  display: inline-flex;
  align-items: center;
  gap: 4px;
  max-width: 100%;
  padding: 0;
  border: 0;
  background: none;
  color: inherit;
  font: inherit;
  cursor: pointer;
}

.dt-sort-btn:hover,
.dt-expand-btn:hover {
  color: var(--text-primary);
}

.dt-th-label {
  overflow: hidden;
  text-overflow: ellipsis;
}

.dt-actions {
  text-align: center !important;
  padding: 4px !important;
}

.sr-only {
  position: absolute;
  width: 1px;
  height: 1px;
  overflow: hidden;
  clip: rect(0, 0, 0, 0);
}
</style>
