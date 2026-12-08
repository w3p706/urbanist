import { describe, expect, it } from 'vitest'
import type {
  CrudCellDto,
  DataObjectPortfolioItemDto,
  InformationFlowEdgeDto,
  InformationFlowNodeDto,
} from '@/types/models'
import {
  buildCrudLookup,
  buildInformationFlowCsvContent,
  cellKey,
  countDataNeeds,
  crudCellText,
  dataHeatLegend,
  dataHeatTone,
  dataSortValue,
  edgeMatchesObjectFilters,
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

describe('information flow CSV export and object filters (IF-12)', () => {
  const node = (id: string, title: string, extra: Partial<InformationFlowNodeDto> = {}): InformationFlowNodeDto => ({
    elementId: id,
    title,
    alias: '',
    elementType: 'ArchiMate_ApplicationComponent',
    packageId: 'pkg-1',
    packagePath: 'Applikationen',
    workspaceId: 'ws-1',
    workspaceName: 'Workspace',
    isExternalWorkspace: false,
    isDeclaredIntegrationPlatform: false,
    hubClassification: 'None',
    hubSeverity: 'None',
    hubReasons: [],
    incomingFlowCount: 1,
    outgoingFlowCount: 1,
    distinctPartnerCount: 2,
    p2pPartnerCount: 1,
    betweennessCentrality: 0.1,
    effectiveRecommendation: 'Sustain',
    businessCriticality: 'Medium',
    lifecycleStatus: 'Active',
    endOfLifeDate: null,
    organizationalUnit: null,
    applicationCategory: null,
    ownerDisplayName: null,
    viewIds: [],
    ...extra,
  })

  it('builds UTF-8 BOM semicolon-separated CSV with exact 16 columns and proper escaping', () => {
    const nodes = new Map<string, InformationFlowNodeDto>([
      ['a', node('a', 'Portal; "Web"', { hubClassification: 'None' })],
      ['b', node('b', 'Kern-ERP', { hubClassification: 'HiddenHub', hubSeverity: 'Error' })],
    ])
    const edge: InformationFlowEdgeDto = {
      edgeKey: 'a->b',
      sourceElementId: 'a',
      targetElementId: 'b',
      couplingType: 'DirectPointToPoint',
      sources: ['ExplicitFlow', 'CrudDerived'],
      isBidirectional: true,
      isFragileP2p: true,
      p2pSeverity: 'Error',
      p2pReasons: ['BIDIRECTIONAL_P2P', 'SENSITIVE_UNMANAGED_P2P'],
      relationshipCount: 2,
      relationshipIds: ['r1', 'r2'],
      mediatedVia: [{ elementId: 'if-1', title: 'REST API', elementType: 'ArchiMate_ApplicationInterface', workspaceId: 'ws-1' }],
      exchangedObjects: [
        {
          elementId: 'bo-1',
          title: 'Kundenstamm',
          elementType: 'ArchiMate_BusinessObject',
          realizedBusinessObjectIds: [],
          classification: 'Confidential',
          containsPersonalData: true,
          isSensitive: false,
          systemOfRecordElementId: null,
          systemOfRecordTitle: null,
          hasConflicts: true,
          derivationKind: 'ExplicitFlowObject',
        },
      ],
    }

    const csv = buildInformationFlowCsvContent([edge], nodes)
    expect(csv.startsWith('\uFEFF')).toBe(true)
    const lines = csv.slice(1).split('\r\n')
    expect(lines).toHaveLength(2)
    expect(lines[0].split(';')).toEqual([
      'Quelle',
      'Quelle Typ',
      'Quelle Hub-Status',
      'Ziel',
      'Ziel Typ',
      'Ziel Hub-Status',
      'Kopplungsart',
      'Quellen',
      'Bidirektional',
      'P2P-Risiko',
      'Risikofaktoren',
      'Ausgetauschte Objekte',
      'Personendaten',
      'Max. Klassifikation',
      'Vermittelt über',
      'Anzahl Beziehungen',
    ])
    expect(lines[1]).toContain('"Portal; ""Web"""')
    expect(lines[1]).toContain(';Versteckter Hub;')
    expect(lines[1]).toContain(';Direkte Punkt-zu-Punkt-Kopplung;')
    expect(lines[1]).toContain(';Expliziter Flow, CRUD-abgeleitet;')
    expect(lines[1]).toContain(';Ja;Fehler;')
    expect(lines[1]).toContain(';Kundenstamm;Ja;Vertraulich;REST API;2')
  })

  it('filters edges by exchanged object level, classification, personal data and conflicts', () => {
    const edge: InformationFlowEdgeDto = {
      edgeKey: 'a->b',
      sourceElementId: 'a',
      targetElementId: 'b',
      couplingType: 'DirectPointToPoint',
      sources: ['ExplicitFlow'],
      isBidirectional: false,
      isFragileP2p: false,
      p2pSeverity: 'None',
      p2pReasons: [],
      relationshipCount: 1,
      relationshipIds: ['r1'],
      mediatedVia: [],
      exchangedObjects: [
        {
          elementId: 'do-1',
          title: 'Vertrag',
          elementType: 'ArchiMate_DataObject',
          realizedBusinessObjectIds: [],
          classification: 'Secret',
          containsPersonalData: true,
          isSensitive: true,
          systemOfRecordElementId: null,
          systemOfRecordTitle: null,
          hasConflicts: true,
          derivationKind: 'CrudAccess',
        },
      ],
    }
    expect(edgeMatchesObjectFilters(edge, { dlevel: 'DO', dclass: 'Secret', personal: true, conflicts: true })).toBe(true)
    expect(edgeMatchesObjectFilters(edge, { dlevel: 'BO', dclass: null, personal: false, conflicts: false })).toBe(false)
    expect(edgeMatchesObjectFilters(edge, { dlevel: null, dclass: 'Public', personal: false, conflicts: false })).toBe(false)
  })
})
