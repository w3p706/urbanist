/**
 * Width strategy of `components/ui/DataTable.vue` (REQ-IA-08 PF-32, PF-50, PF-51). Pure functions so that the column
 * prioritisation and the collapsing of empty columns can be tested with fixed container widths.
 */
export type ColumnPriority = 1 | 2 | 3

export interface DataTableColumnDef {
  id: string
  label: string
  /** 1 stays (horizontal scrolling if needed), 2 and 3 are hidden when the container is too narrow (3 first). */
  priority: ColumnPriority
  /** Minimal width in px. */
  width: number
  /** Key of the sort field; columns without one are not sortable. */
  sortKey?: string
  align?: 'left' | 'right'
}

/** Width of a collapsed (empty) column. */
export const COLLAPSED_COLUMN_WIDTH = 48

export interface ColumnLayoutInput<C extends DataTableColumnDef = DataTableColumnDef> {
  columns: readonly C[]
  /** Width of the table container (container query, not the window). */
  containerWidth: number
  /** Width of the fixed first column and of the fixed action column. */
  fixedWidth: number
  /** Ids of columns that are currently collapsed (empty): they only need `COLLAPSED_COLUMN_WIDTH`. */
  collapsedIds?: ReadonlySet<string>
}

export interface ColumnLayout<C extends DataTableColumnDef = DataTableColumnDef> {
  visible: C[]
  hidden: C[]
}

function columnWidth(column: DataTableColumnDef, collapsed: ReadonlySet<string> | undefined): number {
  return collapsed?.has(column.id) ? COLLAPSED_COLUMN_WIDTH : column.width
}

/**
 * Hides columns of priority 3, then 2 – always the right-most first – until the rest fits into the container.
 * Priority 1 is never hidden. A container width of 0 (not measured yet) shows everything.
 */
export function layoutColumns<C extends DataTableColumnDef>(input: ColumnLayoutInput<C>): ColumnLayout<C> {
  const { columns, containerWidth, fixedWidth, collapsedIds } = input
  if (containerWidth <= 0) return { visible: [...columns], hidden: [] }

  const hiddenIds = new Set<string>()
  const used = () =>
    fixedWidth +
    columns.filter((c) => !hiddenIds.has(c.id)).reduce((sum, c) => sum + columnWidth(c, collapsedIds), 0)

  for (const priority of [3, 2] as const) {
    const candidates = columns.filter((c) => c.priority === priority).reverse()
    for (const candidate of candidates) {
      if (used() <= containerWidth) break
      hiddenIds.add(candidate.id)
    }
  }
  return {
    visible: columns.filter((c) => !hiddenIds.has(c.id)),
    hidden: columns.filter((c) => hiddenIds.has(c.id)),
  }
}

/**
 * Ids of columns that are empty for every shown row (PF-32). Columns listed in `keepExpanded` (own selection) and an
 * empty row set (nothing to judge) never collapse.
 */
export function collapsibleEmptyColumns<R>(
  columns: ReadonlyArray<DataTableColumnDef & { isEmpty?: (row: R) => boolean }>,
  rows: readonly R[],
  keepExpanded: ReadonlySet<string> = new Set(),
): Set<string> {
  const result = new Set<string>()
  if (rows.length === 0) return result
  for (const column of columns) {
    if (!column.isEmpty || keepExpanded.has(column.id)) continue
    if (rows.every((row) => column.isEmpty!(row))) result.add(column.id)
  }
  return result
}

export interface SortSpec {
  key: string
  dir: 'asc' | 'desc'
}

export function parseSort(raw: string | null | undefined, fallback: SortSpec): SortSpec {
  const match = /^([A-Za-z]+):(asc|desc)$/.exec(raw ?? '')
  return match ? { key: match[1], dir: match[2] as 'asc' | 'desc' } : fallback
}

export function formatSort(sort: SortSpec): string {
  return `${sort.key}:${sort.dir}`
}

/**
 * The sort stays when switching the column view as long as its column is still visible, otherwise it falls back to
 * the default (PF-34).
 */
export function keepSortForColumns(
  sort: SortSpec,
  visibleSortKeys: ReadonlySet<string>,
  fallback: SortSpec,
): SortSpec {
  return sort.key === fallback.key || visibleSortKeys.has(sort.key) ? sort : fallback
}

/** Compares two values of a column; `null`/empty values always sort last, independent of the direction. */
export function compareSortValues(
  a: string | number | null | undefined,
  b: string | number | null | undefined,
  dir: 'asc' | 'desc',
): number {
  const aEmpty = a === null || a === undefined || a === ''
  const bEmpty = b === null || b === undefined || b === ''
  if (aEmpty && bEmpty) return 0
  if (aEmpty) return 1
  if (bEmpty) return -1
  const mul = dir === 'asc' ? 1 : -1
  if (typeof a === 'number' && typeof b === 'number') return (a - b) * mul
  return String(a).localeCompare(String(b), 'de') * mul
}
