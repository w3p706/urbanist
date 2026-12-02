import { describe, expect, it } from 'vitest'
import {
  COLLAPSED_COLUMN_WIDTH,
  collapsibleEmptyColumns,
  compareSortValues,
  keepSortForColumns,
  layoutColumns,
  parseSort,
  type DataTableColumnDef,
} from '@/utils/dataTableColumns'
import {
  APPLICATION_COLUMN_VIEWS,
  APPLICATION_FIRST_COLUMN_WIDTH,
  ROW_ACTION_COLUMN_WIDTH,
  columnsForApplicationView,
} from '@/utils/portfolioColumns'

const FIXED = APPLICATION_FIRST_COLUMN_WIDTH + ROW_ACTION_COLUMN_WIDTH

describe('column prioritisation by container width (PF-50, A-05)', () => {
  const columns = columnsForApplicationView('assessment')
  const ids = (list: DataTableColumnDef[]) => list.map((c) => c.id)

  it('shows all columns when the container is wide enough', () => {
    const layout = layoutColumns({ columns, containerWidth: 1400, fixedWidth: FIXED })
    expect(ids(layout.visible)).toEqual(ids(columns))
    expect(layout.hidden).toEqual([])
  })

  it('hides priority 3 first (right-most first), then priority 2', () => {
    // fixed 328 + recommendation 176 = 504; priority 2: 96 + 96 + 148 = 340; priority 3: 112 + 148 = 260
    const noP3 = layoutColumns({ columns, containerWidth: 504 + 340 + 10, fixedWidth: FIXED })
    expect(ids(noP3.hidden)).toEqual(['criticality', 'nextReview'])
    expect(ids(noP3.visible)).toEqual(['business', 'technical', 'recommendation', 'owner'])

    const onlyP1 = layoutColumns({ columns, containerWidth: 520, fixedWidth: FIXED })
    expect(ids(onlyP1.visible)).toEqual(['recommendation'])
    expect(ids(onlyP1.hidden)).toHaveLength(5)
  })

  it('never hides priority 1, even if it does not fit (horizontal scrolling)', () => {
    const layout = layoutColumns({ columns, containerWidth: 100, fixedWidth: FIXED })
    expect(ids(layout.visible)).toEqual(['recommendation'])
  })

  it('shows everything while the container is not measured yet', () => {
    expect(layoutColumns({ columns, containerWidth: 0, fixedWidth: FIXED }).hidden).toEqual([])
  })

  it('uses less width for collapsed columns, so a column can come back', () => {
    const width = FIXED + 176 + 96 + 96 + 148 + 112 + 148 - 100 // would hide something
    const normal = layoutColumns({ columns, containerWidth: width, fixedWidth: FIXED })
    expect(normal.hidden.length).toBeGreaterThan(0)
    const collapsed = layoutColumns({
      columns,
      containerWidth: width,
      fixedWidth: FIXED,
      collapsedIds: new Set(['criticality', 'nextReview']),
    })
    expect(collapsed.hidden.length).toBeLessThan(normal.hidden.length)
    expect(COLLAPSED_COLUMN_WIDTH).toBe(48)
  })

  it('every predefined view has a priority 1 column', () => {
    for (const view of Object.keys(APPLICATION_COLUMN_VIEWS) as Array<keyof typeof APPLICATION_COLUMN_VIEWS>) {
      expect(columnsForApplicationView(view).some((c) => c.priority === 1)).toBe(true)
    }
  })
})

describe('collapsing empty columns (PF-32, A-06)', () => {
  const columns = columnsForApplicationView('custom', ['orgUnit', 'owner', 'recommendation'])
  const rows = [
    { organizationalUnit: '', owner: 'M. Steiner' },
    { organizationalUnit: ' ', owner: '' },
  ]
  const typed = columns.map((c) => ({
    ...c,
    isEmpty: (row: (typeof rows)[number]) =>
      c.id === 'orgUnit' ? !row.organizationalUnit.trim() : c.id === 'owner' ? !row.owner : false,
  }))

  it('collapses a column that is empty for all rows', () => {
    expect([...collapsibleEmptyColumns(typed, rows)]).toEqual(['orgUnit'])
  })

  it('does not collapse a column of the own selection or without rows', () => {
    expect(collapsibleEmptyColumns(typed, rows, new Set(['orgUnit'])).size).toBe(0)
    expect(collapsibleEmptyColumns(typed, []).size).toBe(0)
  })
})

describe('sorting (PF-34)', () => {
  it('keeps the sort while its column is visible, otherwise falls back to the application', () => {
    const fallback = { key: 'title', dir: 'asc' as const }
    const sort = { key: 'business', dir: 'desc' as const }
    expect(keepSortForColumns(sort, new Set(['business']), fallback)).toEqual(sort)
    expect(keepSortForColumns(sort, new Set(['lifecycle']), fallback)).toEqual(fallback)
    expect(keepSortForColumns(fallback, new Set(), fallback)).toEqual(fallback)
  })

  it('parses the URL value and falls back on garbage', () => {
    const fallback = { key: 'title', dir: 'asc' as const }
    expect(parseSort('business:desc', fallback)).toEqual({ key: 'business', dir: 'desc' })
    expect(parseSort('???', fallback)).toEqual(fallback)
  })

  it('sorts empty values last in both directions', () => {
    const values = [3, null, 1, 2]
    const asc = [...values].sort((a, b) => compareSortValues(a, b, 'asc'))
    const desc = [...values].sort((a, b) => compareSortValues(a, b, 'desc'))
    expect(asc).toEqual([1, 2, 3, null])
    expect(desc).toEqual([3, 2, 1, null])
  })
})
