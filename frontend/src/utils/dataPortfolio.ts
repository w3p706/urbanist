import {
  DATA_CLASSIFICATION_LABELS,
  DATA_GRANULARITY_LABELS,
  DATA_LEGAL_BASIS_LABELS,
  DATA_RESIDENCY_LABELS,
  ELEMENT_TYPE_META,
  PROTECTION_LEVEL_LABELS,
  dataLevelOf,
  type CrudCellDto,
  type DataClassification,
  type DataObjectPortfolioItemDto,
  type InformationFlowCouplingType,
  type InformationFlowEdgeDto,
  type InformationFlowHubClassification,
  type InformationFlowNodeDto,
  type InformationFlowObjectRefDto,
  type InformationFlowSeverity,
  type InformationFlowSource,
  type ProtectionLevel,
} from '@/types/models'
import type { DataHeatOverlay, PortfolioFilterState } from '@/utils/portfolioFilters'
import { sanitizeFileName, triggerDownload } from '@/utils/portfolioExport'

/**
 * Pure helpers of the data view (Portfolio › Daten): filters, counters, heat colours, CRUD display and CSV export.
 * Everything here works on DTOs only, so that it can be tested without a DOM.
 */

export interface DataFilterContext {
  /** Department filter of the global bar (stays outside of the URL state). */
  matchesDepartment?: (packageId: string) => boolean
}

const DATA_MISSING_LABELS: Record<string, string> = {
  Classification: 'Klassifikation fehlt',
  ContainsPersonalData: 'Angabe zu Personendaten fehlt',
  RetentionMonths: 'Aufbewahrungsfrist fehlt',
  LegalBasis: 'Rechtsgrundlage fehlt',
  Owner: 'Owner fehlt',
  SystemOfRecord: 'Führendes System fehlt',
}

export function formatDataMissingField(code: string): string {
  return DATA_MISSING_LABELS[code] ?? code
}

export function dataSearchText(item: DataObjectPortfolioItemDto): string {
  return [
    item.title,
    item.alias,
    item.packagePath,
    item.ownerDisplayName,
    item.stewardDisplayName,
    item.systemOfRecordTitle,
    ...item.applications.map((a) => a.title),
    ...item.processes.map((p) => p.title),
  ]
    .join(' ')
    .toLowerCase()
}

export function matchesDataFilters(
  item: DataObjectPortfolioItemDto,
  state: PortfolioFilterState,
  ctx: DataFilterContext = {},
  options: { ignoreMissing?: boolean } = {},
): boolean {
  if (ctx.matchesDepartment && !ctx.matchesDepartment(item.packageId)) return false
  if (state.dlevel && dataLevelOf(item.elementType) !== state.dlevel) return false
  if (state.dclass && item.classification !== state.dclass) return false
  if (state.personal && item.containsPersonalData !== true) return false
  if (state.conflicts && item.conflictCodes.length === 0) return false
  if (!options.ignoreMissing && state.missing && item.missingFields.length === 0) return false
  const q = state.q.trim().toLowerCase()
  if (q && !dataSearchText(item).includes(q)) return false
  return true
}

export function filterDataObjects(
  items: readonly DataObjectPortfolioItemDto[],
  state: PortfolioFilterState,
  ctx: DataFilterContext = {},
): DataObjectPortfolioItemDto[] {
  return items.filter((i) => matchesDataFilters(i, state, ctx))
}

/** "Pflegebedarf (n)": objects of the current list with open fields – without the switch itself. */
export function countDataNeeds(
  items: readonly DataObjectPortfolioItemDto[],
  state: PortfolioFilterState,
  ctx: DataFilterContext = {},
): number {
  return items.filter((i) => matchesDataFilters(i, state, ctx, { ignoreMissing: true }) && i.missingFields.length > 0)
    .length
}

export function hasActiveDataFilter(state: PortfolioFilterState): boolean {
  return Boolean(state.q.trim() || state.dlevel || state.dclass || state.personal || state.conflicts || state.missing)
}

// ─── Heat colours ───────────────────────────────────────────────────────────────────────────────

export interface DataHeatTone {
  bg: string
  fg: string
  label: string
  /** 0 = neutral/unknown … 4 = critical; used for the legend order and as a sort value. */
  rank: number
}

const NEUTRAL: DataHeatTone = { bg: '#f1f5f9', fg: '#475569', label: 'Offen', rank: 0 }

const CLASSIFICATION_TONES: Record<DataClassification, DataHeatTone> = {
  Public: { bg: '#e4f2e9', fg: '#1f5e3b', label: DATA_CLASSIFICATION_LABELS.Public, rank: 1 },
  Internal: { bg: '#e3effa', fg: '#1d4f82', label: DATA_CLASSIFICATION_LABELS.Internal, rank: 2 },
  Confidential: { bg: '#fff3db', fg: '#7d4c0c', label: DATA_CLASSIFICATION_LABELS.Confidential, rank: 3 },
  Secret: { bg: '#fae7e6', fg: '#8f2622', label: DATA_CLASSIFICATION_LABELS.Secret, rank: 4 },
}

const PROTECTION_TONES: Record<ProtectionLevel, DataHeatTone> = {
  Normal: { bg: '#e4f2e9', fg: '#1f5e3b', label: PROTECTION_LEVEL_LABELS.Normal, rank: 1 },
  High: { bg: '#fff3db', fg: '#7d4c0c', label: PROTECTION_LEVEL_LABELS.High, rank: 3 },
  VeryHigh: { bg: '#fae7e6', fg: '#8f2622', label: PROTECTION_LEVEL_LABELS.VeryHigh, rank: 4 },
}

export function dataHeatTone(item: DataObjectPortfolioItemDto, overlay: DataHeatOverlay): DataHeatTone {
  switch (overlay) {
    case 'classification':
      return item.classification ? CLASSIFICATION_TONES[item.classification] : NEUTRAL
    case 'protection':
      return item.protectionLevel ? PROTECTION_TONES[item.protectionLevel] : NEUTRAL
    case 'personal':
      if (item.containsPersonalData === true) {
        return item.isSensitive === true
          ? { bg: '#fae7e6', fg: '#8f2622', label: 'Besonders schützenswert', rank: 4 }
          : { bg: '#fff3db', fg: '#7d4c0c', label: 'Personendaten', rank: 3 }
      }
      if (item.containsPersonalData === false) return { bg: '#e4f2e9', fg: '#1f5e3b', label: 'Keine Personendaten', rank: 1 }
      return NEUTRAL
    case 'conflicts':
      if (item.conflictCodes.length > 0) return { bg: '#fae7e6', fg: '#8f2622', label: 'Konflikt', rank: 4 }
      if (item.missingFields.includes('SystemOfRecord')) return { bg: '#fff3db', fg: '#7d4c0c', label: 'Ohne führendes System', rank: 3 }
      return { bg: '#e4f2e9', fg: '#1f5e3b', label: 'Unauffällig', rank: 1 }
  }
}

export function dataHeatLegend(overlay: DataHeatOverlay): DataHeatTone[] {
  switch (overlay) {
    case 'classification':
      return [NEUTRAL, ...Object.values(CLASSIFICATION_TONES)]
    case 'protection':
      return [NEUTRAL, ...Object.values(PROTECTION_TONES)]
    case 'personal':
      return [
        NEUTRAL,
        { bg: '#e4f2e9', fg: '#1f5e3b', label: 'Keine Personendaten', rank: 1 },
        { bg: '#fff3db', fg: '#7d4c0c', label: 'Personendaten', rank: 3 },
        { bg: '#fae7e6', fg: '#8f2622', label: 'Besonders schützenswert', rank: 4 },
      ]
    case 'conflicts':
      return [
        { bg: '#e4f2e9', fg: '#1f5e3b', label: 'Unauffällig', rank: 1 },
        { bg: '#fff3db', fg: '#7d4c0c', label: 'Ohne führendes System', rank: 3 },
        { bg: '#fae7e6', fg: '#8f2622', label: 'Konflikt', rank: 4 },
      ]
  }
}

// ─── CRUD ───────────────────────────────────────────────────────────────────────────────────────

export const CRUD_FLAG_OPTIONS: ReadonlyArray<{ flag: string; label: string }> = [
  { flag: 'C', label: 'Erstellen' },
  { flag: 'R', label: 'Lesen' },
  { flag: 'U', label: 'Ändern' },
  { flag: 'D', label: 'Löschen' },
]

/** Canonical flag string (`CRUD` order, no duplicates); empty selection = `null` (derive from the access type). */
export function normalizeCrudFlags(flags: readonly string[]): string | null {
  const set = new Set(flags)
  const text = CRUD_FLAG_OPTIONS.map((o) => o.flag).filter((f) => set.has(f)).join('')
  return text === '' ? null : text
}

export function cellKey(rowId: string, columnId: string): string {
  return `${rowId}|${columnId}`
}

export function buildCrudLookup(cells: readonly CrudCellDto[]): Map<string, CrudCellDto> {
  const map = new Map<string, CrudCellDto>()
  for (const cell of cells) map.set(cellKey(cell.rowId, cell.columnId), cell)
  return map
}

/** Letters shown in a matrix cell; empty flags (a plain access without semantics) show a dot. */
export function crudCellText(cell: CrudCellDto | undefined): string {
  if (!cell) return ''
  return cell.effectiveFlags || '·'
}

export function crudCellTitle(cell: CrudCellDto | undefined): string {
  if (!cell) return ''
  const parts: string[] = []
  const flags = cell.effectiveFlags
  if (!flags) parts.push('Zugriff ohne CRUD-Angabe')
  else {
    const names: string[] = []
    if (flags.includes('C')) names.push('Erstellen')
    if (flags.includes('R')) names.push('Lesen')
    if (flags.includes('U')) names.push('Ändern')
    if (flags.includes('D')) names.push('Löschen')
    parts.push(names.join(', '))
  }
  parts.push(
    cell.isExplicit
      ? 'explizit gepflegt'
      : cell.isDerived
        ? 'über Realisierung oder Zwischenschritte abgeleitet'
        : 'aus der Zugriffsrichtung abgeleitet',
  )
  if (cell.isSystemOfRecord) parts.push('führende Quelle')
  return parts.filter(Boolean).join(' · ')
}

/** Whether the cell writes (create/update/delete) – used to highlight writers in the matrix. */
export function isWriterCell(cell: CrudCellDto | undefined): boolean {
  return Boolean(cell && /[CUD]/.test(cell.effectiveFlags))
}

// ─── Sorting ────────────────────────────────────────────────────────────────────────────────────

export const DEFAULT_DATA_SORT = { key: 'title', dir: 'asc' } as const

export function dataSortValue(item: DataObjectPortfolioItemDto, key: string): string | number | null {
  switch (key) {
    case 'level':
      return dataLevelOf(item.elementType)
    case 'classification':
      return item.classification ? CLASSIFICATION_TONES[item.classification].rank : null
    case 'protection':
      return item.protectionLevel ? PROTECTION_TONES[item.protectionLevel].rank : null
    case 'personal':
      return item.containsPersonalData === null || item.containsPersonalData === undefined
        ? null
        : item.containsPersonalData
          ? 1
          : 0
    case 'retention':
      return item.retentionMonths ?? null
    case 'residency':
      return item.residency ? DATA_RESIDENCY_LABELS[item.residency] : null
    case 'owner':
      return item.ownerDisplayName?.toLowerCase() ?? null
    case 'steward':
      return item.stewardDisplayName?.toLowerCase() ?? null
    case 'systemOfRecord':
      return item.systemOfRecordTitle?.toLowerCase() ?? null
    case 'writers':
      return item.writerCount
    case 'readers':
      return item.readerCount
    case 'quality':
      return item.qualityScore
    case 'needs':
      return item.missingFields.length
    case 'conflicts':
      return item.conflictCodes.length
    default:
      return item.title.toLowerCase()
  }
}

// ─── Display helpers ────────────────────────────────────────────────────────────────────────────

export function formatRetention(months: number | null | undefined): string {
  if (months === null || months === undefined) return '–'
  if (months === 0) return 'Nicht aufbewahren'
  if (months % 12 === 0) {
    const years = months / 12
    return years === 1 ? '1 Jahr' : `${years} Jahre`
  }
  return `${months} Monate`
}

export function formatPersonalData(item: Pick<DataObjectPortfolioItemDto, 'containsPersonalData' | 'isSensitive'>): string {
  if (item.containsPersonalData === null || item.containsPersonalData === undefined) return '–'
  if (!item.containsPersonalData) return 'Nein'
  return item.isSensitive ? 'Ja, besonders schützenswert' : 'Ja'
}

// ─── CSV ────────────────────────────────────────────────────────────────────────────────────────

function escapeCsv(value: string | number | null | undefined): string {
  const s = value === null || value === undefined ? '' : String(value)
  return /[;"\n\r]/.test(s) ? `"${s.replace(/"/g, '""')}"` : s
}

function formatCsv(rows: ReadonlyArray<ReadonlyArray<string | number | null | undefined>>): string {
  return '\uFEFF' + rows.map((r) => r.map(escapeCsv).join(';')).join('\r\n')
}

function downloadCsv(rows: ReadonlyArray<ReadonlyArray<string | number | null | undefined>>, fileName: string): string {
  const csv = formatCsv(rows)
  triggerDownload(new Blob([csv], { type: 'text/csv;charset=utf-8' }), fileName)
  return fileName
}

/** Dateninventar: one row per business/data object with all attributes (the register for the data-protection office). */
export function exportDataInventoryAsCsv(items: readonly DataObjectPortfolioItemDto[], projectName: string): string {
  const headers = [
    'Ebene',
    'Titel',
    'Alias',
    'Package',
    'Granularität',
    'Klassifikation',
    'Personendaten',
    'Besonders schützenswert',
    'Kategorie',
    'Rechtsgrundlage',
    'Aufbewahrung',
    'Frist-Auslöser',
    'Löschmechanismus',
    'Datenhaltung',
    'Vertraulichkeit',
    'Integrität',
    'Verfügbarkeit',
    'Owner',
    'Steward',
    'Führendes System',
    'Schreibende Applikationen',
    'Lesende Applikationen',
    'Konflikte',
    'Pflegebedarf',
  ]
  const rows = items.map((i) => [
    dataLevelOf(i.elementType) === 'BO' ? 'Business Object' : 'Data Object',
    i.title,
    i.alias,
    i.packagePath,
    i.granularity ? DATA_GRANULARITY_LABELS[i.granularity] : '',
    i.classification ? DATA_CLASSIFICATION_LABELS[i.classification] : '',
    i.containsPersonalData === null || i.containsPersonalData === undefined ? '' : i.containsPersonalData ? 'Ja' : 'Nein',
    i.isSensitive === null || i.isSensitive === undefined ? '' : i.isSensitive ? 'Ja' : 'Nein',
    i.sensitiveCategory ?? '',
    i.legalBasis ? DATA_LEGAL_BASIS_LABELS[i.legalBasis] : '',
    i.retentionMonths === null || i.retentionMonths === undefined ? '' : formatRetention(i.retentionMonths),
    i.retentionTrigger ?? '',
    i.deletionMechanism ?? '',
    i.residency ? DATA_RESIDENCY_LABELS[i.residency] : '',
    i.confidentiality ? PROTECTION_LEVEL_LABELS[i.confidentiality] : '',
    i.integrity ? PROTECTION_LEVEL_LABELS[i.integrity] : '',
    i.availability ? PROTECTION_LEVEL_LABELS[i.availability] : '',
    i.ownerDisplayName ?? '',
    i.stewardDisplayName ?? '',
    i.systemOfRecordTitle ?? '',
    i.applications.filter((a) => /[CUD]/.test(a.flags)).map((a) => a.title).join(', '),
    i.applications.filter((a) => !/[CUD]/.test(a.flags)).map((a) => a.title).join(', '),
    i.conflictCodes.length,
    i.missingFields.map(formatDataMissingField).join(', '),
  ])
  return downloadCsv([headers, ...rows], `${sanitizeFileName(projectName)}-dateninventar.csv`)
}

/** CRUD matrix as a table: rows = objects, columns = accessors, cells = flags. */
export function exportCrudMatrixAsCsv(
  rows: ReadonlyArray<Pick<DataObjectPortfolioItemDto, 'elementId' | 'title'>>,
  columns: ReadonlyArray<{ elementId: string; title: string }>,
  cells: ReadonlyArray<CrudCellDto>,
  projectName: string,
): string {
  const lookup = buildCrudLookup(cells)
  const headers = ['Objekt', ...columns.map((c) => c.title)]
  const body = rows.map((r) => [
    r.title,
    ...columns.map((c) => {
      const cell = lookup.get(cellKey(r.elementId, c.elementId))
      return cell ? crudCellText(cell) + (cell.isSystemOfRecord ? ' *' : '') : ''
    }),
  ])
  return downloadCsv([headers, ...body], `${sanitizeFileName(projectName)}-crud-matrix.csv`)
}

// ─── Information Flow (REQ-AN-01) ───────────────────────────────────────────────────────────────

export const INFORMATION_FLOW_COUPLING_LABELS: Record<InformationFlowCouplingType, string> = {
  ViaPlatform: 'Über Integrationsplattform',
  ViaService: 'Über Application Service',
  ViaInterface: 'Über Application Interface',
  DirectPointToPoint: 'Direkte Punkt-zu-Punkt-Kopplung',
  DerivedFromCrud: 'Abgeleitet aus CRUD-Zugriffen',
}

export const INFORMATION_FLOW_SOURCE_LABELS: Record<InformationFlowSource, string> = {
  ExplicitFlow: 'Expliziter Flow',
  InterfaceOrService: 'Schnittstelle / Service',
  CrudDerived: 'CRUD-abgeleitet',
}

export const INFORMATION_FLOW_HUB_LABELS: Record<InformationFlowHubClassification, string> = {
  DeclaredHub: 'Plattform',
  HiddenHub: 'Versteckter Hub',
  HighFanInSink: 'Datensenke',
  HighFanOutSource: 'Datenquelle',
  None: 'Normal',
}

export const INFORMATION_FLOW_SEVERITY_LABELS: Record<InformationFlowSeverity, string> = {
  None: 'Keines',
  Info: 'Hinweis',
  Warning: 'Warnung',
  Error: 'Fehler',
}

export const INFORMATION_FLOW_P2P_REASON_LABELS: Record<string, string> = {
  BIDIRECTIONAL_P2P: 'Bidirektionale Direktkopplung',
  RETIRING_ENDPOINT_P2P: 'Auslaufender Endpunkt (Retire / EoL ≤ 12 Mon.)',
  SENSITIVE_UNMANAGED_P2P: 'Sensible/personenbezogene Daten ohne führendes System',
  HIGH_P2P_MESH: 'Überfrachteter P2P-Partner (≥ 3 Direktkopplungen)',
  UNDOCUMENTED_DIRECT_FLOW: 'Undokumentierter direkter Flow',
}

const CLASSIFICATION_RANK: Record<DataClassification, number> = {
  Public: 1,
  Internal: 2,
  Confidential: 3,
  Secret: 4,
}

export function maxClassificationOfObjects(objects: readonly InformationFlowObjectRefDto[]): DataClassification | null {
  let best: DataClassification | null = null
  let bestRank = 0
  for (const obj of objects) {
    if (!obj.classification) continue
    const rank = CLASSIFICATION_RANK[obj.classification] ?? 0
    if (rank > bestRank) {
      bestRank = rank
      best = obj.classification
    }
  }
  return best
}

export function edgeMatchesObjectFilters(
  edge: InformationFlowEdgeDto,
  state: Pick<PortfolioFilterState, 'dlevel' | 'dclass' | 'personal' | 'conflicts'>,
): boolean {
  const hasObjFilter = Boolean(state.dlevel || state.dclass || state.personal || state.conflicts)
  if (!hasObjFilter) return true
  return edge.exchangedObjects.some((obj) => {
    if (state.dlevel && dataLevelOf(obj.elementType) !== state.dlevel) return false
    if (state.dclass && obj.classification !== state.dclass) return false
    if (state.personal && obj.containsPersonalData !== true) return false
    if (state.conflicts && !obj.hasConflicts) return false
    return true
  })
}

export function hasActiveFlowFilter(state: PortfolioFilterState): boolean {
  return Boolean(
    hasActiveDataFilter(state) ||
      state.ifdiag !== 'all' ||
      state.iflife ||
      state.iflinked ||
      state.focus ||
      state.ifsrc.length < 3,
  )
}

export function buildInformationFlowCsvContent(
  edges: readonly InformationFlowEdgeDto[],
  nodesById: ReadonlyMap<string, InformationFlowNodeDto>,
): string {
  const headers = [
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
  ]

  const rows = edges.map((edge) => {
    const src = nodesById.get(edge.sourceElementId)
    const tgt = nodesById.get(edge.targetElementId)
    const srcTypeLabel = src ? (ELEMENT_TYPE_META[src.elementType]?.shortLabel ?? src.elementType) : ''
    const tgtTypeLabel = tgt ? (ELEMENT_TYPE_META[tgt.elementType]?.shortLabel ?? tgt.elementType) : ''
    const maxClass = maxClassificationOfObjects(edge.exchangedObjects)
    const hasPersonal = edge.exchangedObjects.some((o) => o.containsPersonalData === true)
    const hasExplicitNonPersonal = !hasPersonal && edge.exchangedObjects.some((o) => o.containsPersonalData === false)

    return [
      src?.title ?? edge.sourceElementId,
      srcTypeLabel,
      INFORMATION_FLOW_HUB_LABELS[src?.hubClassification ?? 'None'],
      tgt?.title ?? edge.targetElementId,
      tgtTypeLabel,
      INFORMATION_FLOW_HUB_LABELS[tgt?.hubClassification ?? 'None'],
      INFORMATION_FLOW_COUPLING_LABELS[edge.couplingType] ?? edge.couplingType,
      edge.sources.map((s) => INFORMATION_FLOW_SOURCE_LABELS[s] ?? s).join(', '),
      edge.isBidirectional ? 'Ja' : 'Nein',
      edge.isFragileP2p ? INFORMATION_FLOW_SEVERITY_LABELS[edge.p2pSeverity] : 'Keines',
      edge.p2pReasons.map((r) => INFORMATION_FLOW_P2P_REASON_LABELS[r] ?? r).join(', '),
      edge.exchangedObjects.map((o) => o.title).join(', '),
      hasPersonal ? 'Ja' : hasExplicitNonPersonal ? 'Nein' : '',
      maxClass ? DATA_CLASSIFICATION_LABELS[maxClass] : '',
      edge.mediatedVia.map((m) => m.title).join(', '),
      edge.relationshipCount,
    ]
  })

  return formatCsv([headers, ...rows])
}

export function exportInformationFlowAsCsv(
  edges: readonly InformationFlowEdgeDto[],
  nodesById: ReadonlyMap<string, InformationFlowNodeDto>,
  projectName: string,
): string {
  const csv = buildInformationFlowCsvContent(edges, nodesById)
  const fileName = `${sanitizeFileName(projectName)}-informationsfluss.csv`
  triggerDownload(new Blob([csv], { type: 'text/csv;charset=utf-8' }), fileName)
  return fileName
}
