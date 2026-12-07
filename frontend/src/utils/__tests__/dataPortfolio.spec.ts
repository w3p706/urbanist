import { describe, expect, it } from 'vitest'
import type { CrudCellDto, DataObjectPortfolioItemDto } from '@/types/models'
import {
  buildCrudLookup,
  cellKey,
  countDataNeeds,
  crudCellText,
  dataHeatLegend,
  dataHeatTone,
  dataSortValue,
  filterDataObjects,
  formatPersonalData,
  formatRetention,
  isWriterCell,
  normalizeCrudFlags,
} from '@/utils/dataPortfolio'
import { buildDataGovernanceInversePatch } from '@/utils/undoHelpers'
import { createPortfolioFilterState } from '@/utils/portfolioFilters'

function item(id: string, extra: Partial<DataObjectPortfolioItemDto> = {}): DataObjectPortfolioItemDto {
  return {
    elementId: id,
    packageId: 'p1',
    packagePath: 'Daten',
    elementType: 'ArchiMate_DataObject',
    title: `Objekt ${id}`,
    alias: '',
    description: '',
    isCatalogReference: false,
    systemOfRecordIsExplicit: false,
    writerCount: 0,
    readerCount: 0,
    qualityScore: 80,
    qualityLevel: 'Good',
    qualityIssues: [],
    missingFields: [],
    conflictCodes: [],
    updatedAt: '2026-12-01T00:00:00Z',
    canEdit: true,
    canAssignSteward: true,
    realizingDataObjects: [],
    realizedBusinessObjects: [],
    artifacts: [],
    applications: [],
    processes: [],
    ...extra,
  }
}

describe('data object filters', () => {
  const items = [
    item('a', { classification: 'Secret', containsPersonalData: true, title: 'Patientendaten' }),
    item('b', { classification: 'Public', containsPersonalData: false, missingFields: ['Owner'] }),
    item('c', { elementType: 'ArchiMate_BusinessObject', conflictCodes: ['MasterConflict'], missingFields: ['Classification'] }),
  ]

  it('filters by level, classification, personal data, conflicts and search text', () => {
    const state = createPortfolioFilterState()
    expect(filterDataObjects(items, state)).toHaveLength(3)

    expect(filterDataObjects(items, { ...state, dlevel: 'BO' }).map((i) => i.elementId)).toEqual(['c'])
    expect(filterDataObjects(items, { ...state, dclass: 'Public' }).map((i) => i.elementId)).toEqual(['b'])
    expect(filterDataObjects(items, { ...state, personal: true }).map((i) => i.elementId)).toEqual(['a'])
    expect(filterDataObjects(items, { ...state, conflicts: true }).map((i) => i.elementId)).toEqual(['c'])
    expect(filterDataObjects(items, { ...state, q: 'patient' }).map((i) => i.elementId)).toEqual(['a'])
    expect(filterDataObjects(items, { ...state, missing: true }).map((i) => i.elementId)).toEqual(['b', 'c'])
  })

  it('counts the "Pflegebedarf" without the switch itself and honours the department filter', () => {
    const state = { ...createPortfolioFilterState(), missing: true }
    expect(countDataNeeds(items, state)).toBe(2)
    expect(countDataNeeds(items, state, { matchesDepartment: (id) => id !== 'p1' })).toBe(0)
  })
})

describe('heat colours and display helpers', () => {
  it('colours by classification and keeps unknown values neutral', () => {
    expect(dataHeatTone(item('a', { classification: 'Secret' }), 'classification').rank).toBe(4)
    expect(dataHeatTone(item('b'), 'classification').label).toBe('Offen')
    expect(dataHeatTone(item('c', { protectionLevel: 'VeryHigh' }), 'protection').rank).toBe(4)
    expect(dataHeatTone(item('d', { containsPersonalData: true, isSensitive: true }), 'personal').label).toBe('Besonders schützenswert')
    expect(dataHeatTone(item('e', { conflictCodes: ['MasterConflict'] }), 'conflicts').rank).toBe(4)
    expect(dataHeatTone(item('f', { missingFields: ['SystemOfRecord'] }), 'conflicts').rank).toBe(3)
    expect(dataHeatLegend('classification').length).toBeGreaterThan(3)
  })

  it('formats retention and personal data', () => {
    expect(formatRetention(null)).toBe('–')
    expect(formatRetention(0)).toBe('Nicht aufbewahren')
    expect(formatRetention(12)).toBe('1 Jahr')
    expect(formatRetention(120)).toBe('10 Jahre')
    expect(formatRetention(18)).toBe('18 Monate')
    expect(formatPersonalData({ containsPersonalData: null, isSensitive: null })).toBe('–')
    expect(formatPersonalData({ containsPersonalData: false, isSensitive: null })).toBe('Nein')
    expect(formatPersonalData({ containsPersonalData: true, isSensitive: true })).toBe('Ja, besonders schützenswert')
  })

  it('sorts empty values last independent of the key', () => {
    expect(dataSortValue(item('a', { classification: 'Secret' }), 'classification')).toBe(4)
    expect(dataSortValue(item('b'), 'classification')).toBeNull()
    expect(dataSortValue(item('c', { retentionMonths: 24 }), 'retention')).toBe(24)
  })
})

describe('CRUD cells', () => {
  const cell = (flags: string, extra: Partial<CrudCellDto> = {}): CrudCellDto => ({
    rowId: 'r',
    columnId: 'c',
    effectiveFlags: flags,
    isDerived: false,
    isExplicit: false,
    relationshipIds: [],
    isSystemOfRecord: false,
    ...extra,
  })

  it('normalizes flags to the canonical CRUD order', () => {
    expect(normalizeCrudFlags(['U', 'R', 'U', 'C'])).toBe('CRU')
    expect(normalizeCrudFlags(['D'])).toBe('D')
    expect(normalizeCrudFlags([])).toBeNull()
  })

  it('shows a dot for an access without semantics and finds writers', () => {
    expect(crudCellText(cell(''))).toBe('·')
    expect(crudCellText(cell('RU'))).toBe('RU')
    expect(crudCellText(undefined)).toBe('')
    expect(isWriterCell(cell('R'))).toBe(false)
    expect(isWriterCell(cell('CR'))).toBe(true)
    expect(isWriterCell(cell('RD'))).toBe(true)
  })

  it('builds a lookup by row and column', () => {
    const lookup = buildCrudLookup([cell('R', { rowId: 'a', columnId: 'b' })])
    expect(lookup.get(cellKey('a', 'b'))?.effectiveFlags).toBe('R')
    expect(lookup.get(cellKey('a', 'x'))).toBeUndefined()
  })
})

describe('undo patch of the data governance', () => {
  it('restores each touched field and skips untouched ones', () => {
    const prev = item('a', { classification: 'Internal', retentionMonths: 12, legalBasis: null })
    const inverse = buildDataGovernanceInversePatch(prev, undefined, { classification: 'Secret', retentionMonths: 12 })
    expect(inverse).toMatchObject({ classification: 'Internal', retentionMonths: 12, justification: 'Rückgängig gemacht' })
    expect(inverse).not.toHaveProperty('legalBasis')
  })

  it('returns null when nothing changes and clears a field the object did not have', () => {
    const prev = item('a', { classification: 'Internal' })
    expect(buildDataGovernanceInversePatch(prev, undefined, { classification: 'Internal' })).toBeNull()
    expect(buildDataGovernanceInversePatch(prev, undefined, { residency: 'CH' })).toMatchObject({ residency: null })
  })
})
