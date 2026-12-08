import {
  ALL_CAPABILITY_COVERAGE_STATUSES,
  ALL_DATA_CLASSIFICATIONS,
  ALL_CAPABILITY_DECISIONS,
  ALL_CAPABILITY_DIFFERENTIATIONS,
  ALL_CAPABILITY_DOMAIN_ROLES,
  ALL_PORTFOLIO_CRITICALITIES,
  ALL_PORTFOLIO_LIFECYCLE_STATUSES,
  ALL_PORTFOLIO_TARGET_STATUSES,
  ALL_TECHNOLOGY_STANDARD_STATUSES,
  type ApplicationPortfolioItemDto,
  type CapabilityCoverageItemDto,
  type CapabilityCoverageStatus,
  type CapabilityDifferentiation,
  type CapabilityDomainRole,
  type CapabilityPlateauDecision,
  type DataAxis,
  type DataClassification,
  type DataLevel,
  type PortfolioCriticality,
  type PortfolioLifecycleStatus,
  type PortfolioRecommendation,
  type PortfolioTargetStatus,
  type TechnologyPortfolioItemDto,
  type TechnologyStandardStatus,
} from '@/types/models'

/**
 * Filter state shared by the pages "Übersicht" and "Applikationen" and – for the technology keys – "Technologien"
 * (REQ-IA-08 PF-20 … PF-22). The state lives in the URL (`?q=…&rec=Invest&crit=…&missing=1`) so that filtered lists are
 * shareable; everything here is pure so that URL ↔ state, the filter logic and the counters can be tested.
 */
export type PortfolioRecommendationFilter = PortfolioRecommendation
export type PortfolioTargetFilter = PortfolioTargetStatus | 'open'
export type PortfolioFlag = 'manual' | 'due' | 'nocap' | 'redundant'

export const PORTFOLIO_FLAGS: readonly PortfolioFlag[] = ['manual', 'due', 'nocap', 'redundant']

export const PORTFOLIO_FLAG_LABELS: Record<PortfolioFlag, string> = {
  manual: 'Manuelle Abweichung',
  due: 'Review fällig',
  nocap: 'Ohne Capability',
  redundant: 'Redundante Capability',
}

export const PORTFOLIO_RECOMMENDATION_FILTERS: readonly PortfolioRecommendation[] = [
  'Invest',
  'Migrate',
  'Sustain',
  'Retire',
  'Unclassified',
]

export const PORTFOLIO_TARGET_FILTER_LABELS: Record<PortfolioTargetFilter, string> = {
  InTarget: 'Im Zielbild',
  Transition: 'Übergang',
  OutOfTarget: 'Ausserhalb',
  open: 'Offen',
}

export type TechnologyStatusFilter = TechnologyStandardStatus | 'unassigned'

export type CapabilitySubViewMode = 'heatmap' | 'matrix' | 'list'
export type CapabilityHeatmapOverlay = 'gap' | 'coverage' | 'cost' | 'sourcing'
export type CapabilityMatrixAxis = 'org' | 'valuestream' | 'plateau'

export const CAPABILITY_SUBVIEW_MODES: readonly CapabilitySubViewMode[] = ['heatmap', 'matrix', 'list']
export const CAPABILITY_HEATMAP_OVERLAYS: readonly CapabilityHeatmapOverlay[] = ['gap', 'coverage', 'cost', 'sourcing']
export const CAPABILITY_MATRIX_AXES: readonly CapabilityMatrixAxis[] = ['org', 'valuestream', 'plateau']

export type DataSubViewMode = 'map' | 'crud' | 'list' | 'flow'
export type DataHeatOverlay = 'classification' | 'protection' | 'personal' | 'conflicts'
export type InformationFlowSourceFilter = 'flow' | 'iface' | 'crud'
export type InformationFlowDiagFilter = 'all' | 'hubs' | 'p2p' | 'risks'
export type InformationFlowLayoutMode = 'lr' | 'hub'

export const DATA_SUBVIEW_MODES: readonly DataSubViewMode[] = ['map', 'crud', 'list', 'flow']
export const DATA_HEAT_OVERLAYS: readonly DataHeatOverlay[] = ['classification', 'protection', 'personal', 'conflicts']
export const DATA_LEVELS: readonly DataLevel[] = ['BO', 'DO']
export const DATA_AXES: readonly DataAxis[] = ['applications', 'processes']
export const INFORMATION_FLOW_SOURCES: readonly InformationFlowSourceFilter[] = ['flow', 'iface', 'crud']
export const INFORMATION_FLOW_DIAG_FILTERS: readonly InformationFlowDiagFilter[] = ['all', 'hubs', 'p2p', 'risks']
export const INFORMATION_FLOW_LAYOUTS: readonly InformationFlowLayoutMode[] = ['lr', 'hub']

export interface PortfolioFilterState {
  q: string
  rec: PortfolioRecommendation | null
  crit: PortfolioCriticality | null
  life: PortfolioLifecycleStatus | null
  /** Plateau of the target-state filter; `null` = the active target state of the workspace. */
  plateau: string | null
  target: PortfolioTargetFilter | null
  flags: PortfolioFlag[]
  /** "Pflegebedarf": only objects with at least one open field (of the current list). */
  missing: boolean
  // Technologies
  techType: string | null
  techStatus: TechnologyStatusFilter | null
  techSupport: boolean
  // Capabilities
  cview: CapabilitySubViewMode
  heatmap: CapabilityHeatmapOverlay
  matrixAxis: CapabilityMatrixAxis
  capDomain: CapabilityDomainRole | null
  capDiff: CapabilityDifferentiation | null
  capCov: CapabilityCoverageStatus | null
  capDecision: CapabilityPlateauDecision | null
  // Data (Portfolio › Daten)
  dview: DataSubViewMode
  dheat: DataHeatOverlay
  /** Business objects (`BO`) or data objects (`DO`); `null` = both. */
  dlevel: DataLevel | null
  /** Accessor axis of the CRUD matrix: applications or processes. */
  daxis: DataAxis
  dclass: DataClassification | null
  personal: boolean
  conflicts: boolean
  // Information flow (Portfolio › Daten › Informationsfluss)
  ifsrc: InformationFlowSourceFilter[]
  ifdiag: InformationFlowDiagFilter
  iflife: boolean
  iflinked: boolean
  iflayout: InformationFlowLayoutMode
  focus: string | null
  /** Sort of the list as `field:asc|desc`; empty = default sort. */
  sort: string
}

export function createPortfolioFilterState(): PortfolioFilterState {
  return {
    q: '',
    rec: null,
    crit: null,
    life: null,
    plateau: null,
    target: null,
    flags: [],
    missing: false,
    techType: null,
    techStatus: null,
    techSupport: false,
    cview: 'heatmap',
    heatmap: 'gap',
    matrixAxis: 'org',
    capDomain: null,
    capDiff: null,
    capCov: null,
    capDecision: null,
    dview: 'map',
    dheat: 'classification',
    dlevel: null,
    daxis: 'applications',
    dclass: null,
    personal: false,
    conflicts: false,
    ifsrc: [...INFORMATION_FLOW_SOURCES],
    ifdiag: 'all',
    iflife: false,
    iflinked: false,
    iflayout: 'lr',
    focus: null,
    sort: '',
  }
}

type RawQuery = Record<string, string | null | undefined | Array<string | null>>

function one(value: string | null | undefined | Array<string | null>): string {
  if (Array.isArray(value)) return value[0] ?? ''
  return value ?? ''
}

function isOneOf<T extends string>(value: string, allowed: readonly T[]): value is T {
  return (allowed as readonly string[]).includes(value)
}

/** Reads the filter state from the URL query; unknown values are dropped. */
export function parsePortfolioFilters(query: RawQuery): PortfolioFilterState {
  const state = createPortfolioFilterState()
  state.q = one(query.q).trim()

  const rec = one(query.rec)
  if (isOneOf(rec, PORTFOLIO_RECOMMENDATION_FILTERS)) state.rec = rec

  const crit = one(query.crit)
  if (isOneOf(crit, ALL_PORTFOLIO_CRITICALITIES)) state.crit = crit

  const life = one(query.life)
  if (isOneOf(life, ALL_PORTFOLIO_LIFECYCLE_STATUSES)) state.life = life

  state.plateau = one(query.plateau) || null

  const target = one(query.target)
  if (target === 'open' || isOneOf(target, ALL_PORTFOLIO_TARGET_STATUSES)) state.target = target

  const flags = one(query.flags)
    .split(',')
    .map((f) => f.trim())
    .filter((f): f is PortfolioFlag => isOneOf(f, PORTFOLIO_FLAGS))
  state.flags = PORTFOLIO_FLAGS.filter((f) => flags.includes(f))

  const missing = one(query.missing)
  state.missing = missing === '1' || missing === 'true'

  state.techType = one(query.type) || null
  const std = one(query.std)
  if (std === 'unassigned' || isOneOf(std, ALL_TECHNOLOGY_STANDARD_STATUSES)) state.techStatus = std
  const support = one(query.support)
  state.techSupport = support === '1' || support === 'true'

  const cview = one(query.cview)
  if (isOneOf(cview, CAPABILITY_SUBVIEW_MODES)) state.cview = cview
  const heatmap = one(query.heatmap)
  if (isOneOf(heatmap, CAPABILITY_HEATMAP_OVERLAYS)) state.heatmap = heatmap
  const matrixAxis = one(query.matrixAxis)
  if (isOneOf(matrixAxis, CAPABILITY_MATRIX_AXES)) state.matrixAxis = matrixAxis
  const capDomain = one(query.domain)
  if (isOneOf(capDomain, ALL_CAPABILITY_DOMAIN_ROLES)) state.capDomain = capDomain
  const capDiff = one(query.diff)
  if (isOneOf(capDiff, ALL_CAPABILITY_DIFFERENTIATIONS)) state.capDiff = capDiff
  const capCov = one(query.cov)
  if (isOneOf(capCov, ALL_CAPABILITY_COVERAGE_STATUSES)) state.capCov = capCov
  const capDecision = one(query.decision)
  if (isOneOf(capDecision, ALL_CAPABILITY_DECISIONS)) state.capDecision = capDecision

  const dview = one(query.dview)
  if (isOneOf(dview, DATA_SUBVIEW_MODES)) state.dview = dview
  const dheat = one(query.dheat)
  if (isOneOf(dheat, DATA_HEAT_OVERLAYS)) state.dheat = dheat
  const dlevel = one(query.level)
  if (isOneOf(dlevel, DATA_LEVELS)) state.dlevel = dlevel
  const daxis = one(query.axis)
  if (isOneOf(daxis, DATA_AXES)) state.daxis = daxis
  const dclass = one(query.class)
  if (isOneOf(dclass, ALL_DATA_CLASSIFICATIONS)) state.dclass = dclass
  const personal = one(query.personal)
  state.personal = personal === '1' || personal === 'true'
  const conflicts = one(query.conflicts)
  state.conflicts = conflicts === '1' || conflicts === 'true'

  const ifsrcRaw = one(query.ifsrc).trim()
  if (ifsrcRaw === 'none') {
    state.ifsrc = []
  } else if (ifsrcRaw) {
    const parsedSrc = ifsrcRaw
      .split(',')
      .map((s) => s.trim())
      .filter((s): s is InformationFlowSourceFilter => isOneOf(s, INFORMATION_FLOW_SOURCES))
    if (parsedSrc.length > 0) {
      state.ifsrc = INFORMATION_FLOW_SOURCES.filter((s) => parsedSrc.includes(s))
    }
  }
  const ifdiag = one(query.ifdiag)
  if (isOneOf(ifdiag, INFORMATION_FLOW_DIAG_FILTERS)) state.ifdiag = ifdiag
  const iflife = one(query.iflife)
  state.iflife = iflife === '1' || iflife === 'true'
  const iflinked = one(query.iflinked)
  state.iflinked = iflinked === '1' || iflinked === 'true'
  const iflayout = one(query.iflayout)
  if (isOneOf(iflayout, INFORMATION_FLOW_LAYOUTS)) state.iflayout = iflayout
  const focus = one(query.focus).trim()
  state.focus = focus || null

  const sort = one(query.sort)
  state.sort = /^[A-Za-z]+:(asc|desc)$/.test(sort) ? sort : ''
  return state
}

/** Serializes the state to URL query parameters (only what differs from the default). */
export function serializePortfolioFilters(state: PortfolioFilterState): Record<string, string> {
  const query: Record<string, string> = {}
  if (state.q.trim()) query.q = state.q.trim()
  if (state.rec) query.rec = state.rec
  if (state.crit) query.crit = state.crit
  if (state.life) query.life = state.life
  if (state.plateau) query.plateau = state.plateau
  if (state.target) query.target = state.target
  if (state.flags.length > 0) query.flags = PORTFOLIO_FLAGS.filter((f) => state.flags.includes(f)).join(',')
  if (state.missing) query.missing = '1'
  if (state.techType) query.type = state.techType
  if (state.techStatus) query.std = state.techStatus
  if (state.techSupport) query.support = '1'
  if (state.cview !== 'heatmap') query.cview = state.cview
  if (state.heatmap !== 'gap') query.heatmap = state.heatmap
  if (state.matrixAxis !== 'org') query.matrixAxis = state.matrixAxis
  if (state.capDomain) query.domain = state.capDomain
  if (state.capDiff) query.diff = state.capDiff
  if (state.capCov) query.cov = state.capCov
  if (state.capDecision) query.decision = state.capDecision
  if (state.dview !== 'map') query.dview = state.dview
  if (state.dheat !== 'classification') query.dheat = state.dheat
  if (state.dlevel) query.level = state.dlevel
  if (state.daxis !== 'applications') query.axis = state.daxis
  if (state.dclass) query.class = state.dclass
  if (state.personal) query.personal = '1'
  if (state.conflicts) query.conflicts = '1'
  const canonicalIfsrc = INFORMATION_FLOW_SOURCES.filter((s) => state.ifsrc.includes(s))
  if (canonicalIfsrc.length === 0) {
    query.ifsrc = 'none'
  } else if (canonicalIfsrc.length < INFORMATION_FLOW_SOURCES.length) {
    query.ifsrc = canonicalIfsrc.join(',')
  }
  if (state.ifdiag !== 'all') query.ifdiag = state.ifdiag
  if (state.iflife) query.iflife = '1'
  if (state.iflinked) query.iflinked = '1'
  if (state.iflayout !== 'lr') query.iflayout = state.iflayout
  if (state.focus) query.focus = state.focus
  if (state.sort) query.sort = state.sort
  return query
}

/** Query keys owned by the filter state (everything else in the URL stays untouched). */
export const PORTFOLIO_FILTER_QUERY_KEYS = [
  'q',
  'rec',
  'crit',
  'life',
  'plateau',
  'target',
  'flags',
  'missing',
  'type',
  'std',
  'support',
  'cview',
  'heatmap',
  'matrixAxis',
  'domain',
  'diff',
  'cov',
  'decision',
  'dview',
  'dheat',
  'level',
  'axis',
  'class',
  'personal',
  'conflicts',
  'ifsrc',
  'ifdiag',
  'iflife',
  'iflinked',
  'iflayout',
  'focus',
  'sort',
] as const

/** Merges the serialized filter state into an URL query, replacing the filter keys and keeping all others. */
export function mergePortfolioFilterQuery(
  current: RawQuery,
  state: PortfolioFilterState,
): Record<string, string> {
  const next: Record<string, string> = {}
  for (const [key, raw] of Object.entries(current)) {
    if ((PORTFOLIO_FILTER_QUERY_KEYS as readonly string[]).includes(key)) continue
    const value = one(raw)
    if (value) next[key] = value
  }
  return { ...next, ...serializePortfolioFilters(state) }
}

/** Number of active filters of the application pages (search, chips); the plateau alone is no filter. */
export function activeApplicationFilterCount(state: PortfolioFilterState): number {
  let n = 0
  if (state.q.trim()) n++
  if (state.rec) n++
  if (state.crit) n++
  if (state.life) n++
  if (state.target) n++
  n += state.flags.length
  return n
}

export function activeTechnologyFilterCount(state: PortfolioFilterState): number {
  let n = 0
  if (state.q.trim()) n++
  if (state.techType) n++
  if (state.techStatus) n++
  if (state.techSupport) n++
  return n
}

export interface ApplicationFilterContext {
  /** Plateau used for the target-state filter (the chosen one, otherwise the active target state). */
  plateauId: string | null
  /** Capabilities that are realized by more than one application. */
  redundantCapabilityIds: ReadonlySet<string>
  /** Department filter of the global bar (stays outside of the URL state). */
  matchesDepartment?: (packageId: string) => boolean
}

export function redundantCapabilityIdSet(coverage: readonly CapabilityCoverageItemDto[]): Set<string> {
  return new Set(coverage.filter((c) => c.isRedundant).map((c) => c.elementId))
}

/** Target status of an application in a plateau (`null` = not assigned / "Offen"). */
export function targetStatusInPlateau(
  item: ApplicationPortfolioItemDto,
  plateauId: string | null,
): PortfolioTargetStatus | null {
  if (!plateauId) return null
  return item.plateauStatuses?.find((p) => p.plateauElementId === plateauId)?.targetStatus ?? null
}

export function hasRedundantCapability(
  item: ApplicationPortfolioItemDto,
  redundantIds: ReadonlySet<string>,
): boolean {
  return (item.capabilities ?? []).some((c) => redundantIds.has(c.elementId))
}

function applicationSearchText(item: ApplicationPortfolioItemDto): string {
  return [
    item.title,
    item.alias,
    item.packagePath,
    item.owner,
    item.organizationalUnit,
    item.applicationCategory,
    ...(item.capabilities ?? []).map((c) => c.title),
    ...(item.technologies ?? []).map((t) => t.title),
    ...(item.successors ?? []).flatMap((s) => [s.successorTitle, s.scope]),
    ...(item.predecessors ?? []).flatMap((p) => [p.predecessorTitle, p.scope]),
  ]
    .join(' ')
    .toLowerCase()
}

/**
 * Whether an application matches the state. `ignoreMissing` is used to count the "Pflegebedarf" of the current list
 * without the switch itself (PF-21).
 */
export function matchesApplicationFilters(
  item: ApplicationPortfolioItemDto,
  state: PortfolioFilterState,
  ctx: ApplicationFilterContext,
  options: { ignoreMissing?: boolean } = {},
): boolean {
  if (ctx.matchesDepartment && !ctx.matchesDepartment(item.packageId)) return false
  if (state.rec && item.effectiveRecommendation !== state.rec) return false
  if (state.crit && item.businessCriticality !== state.crit) return false
  if (state.life && item.lifecycleStatus !== state.life) return false

  if (state.target) {
    const status = targetStatusInPlateau(item, ctx.plateauId)
    if (state.target === 'open') {
      if (status) return false
    } else if (status !== state.target) {
      return false
    }
  }

  for (const flag of state.flags) {
    if (flag === 'manual' && !item.hasManualOverride) return false
    if (flag === 'due' && !item.isReviewDue) return false
    if (flag === 'nocap' && (item.capabilities?.length ?? 0) > 0) return false
    if (flag === 'redundant' && !hasRedundantCapability(item, ctx.redundantCapabilityIds)) return false
  }

  if (!options.ignoreMissing && state.missing && (item.missingFields?.length ?? 0) === 0) return false

  const q = state.q.trim().toLowerCase()
  if (q && !applicationSearchText(item).includes(q)) return false
  return true
}

export function filterApplications(
  items: readonly ApplicationPortfolioItemDto[],
  state: PortfolioFilterState,
  ctx: ApplicationFilterContext,
): ApplicationPortfolioItemDto[] {
  return items.filter((item) => matchesApplicationFilters(item, state, ctx))
}

/** Applications of the current list with at least one open field – without the "Pflegebedarf" switch (PF-21). */
export function countApplicationNeeds(
  items: readonly ApplicationPortfolioItemDto[],
  state: PortfolioFilterState,
  ctx: ApplicationFilterContext,
): number {
  return items.filter(
    (item) =>
      matchesApplicationFilters(item, state, ctx, { ignoreMissing: true }) && (item.missingFields?.length ?? 0) > 0,
  ).length
}

export interface TechnologyFilterContext {
  matchesDepartment?: (packageId: string) => boolean
  /** Reference date (`yyyy-MM-dd`) for the vendor support window; injectable for tests. */
  today?: string
}

/** Vendor support ends within the next twelve months or has already ended (PF-16). */
export function isSupportEndingSoon(vendorSupportEndDate: string | null | undefined, today: string): boolean {
  if (!vendorSupportEndDate) return false
  const limit = addMonthsIso(today, 12)
  return vendorSupportEndDate <= limit
}

/** `yyyy-MM-dd` + n months (calendar arithmetic, day clamped to the month length). */
export function addMonthsIso(iso: string, months: number): string {
  const [y, m, d] = iso.split('-').map(Number)
  const index = (m - 1) + months
  const year = y + Math.floor(index / 12)
  const month = ((index % 12) + 12) % 12
  const lastDay = new Date(Date.UTC(year, month + 1, 0)).getUTCDate()
  const day = Math.min(d, lastDay)
  return `${String(year).padStart(4, '0')}-${String(month + 1).padStart(2, '0')}-${String(day).padStart(2, '0')}`
}

export function localIsoDate(date: Date = new Date()): string {
  const y = date.getFullYear()
  const m = String(date.getMonth() + 1).padStart(2, '0')
  const d = String(date.getDate()).padStart(2, '0')
  return `${y}-${m}-${d}`
}

export function matchesTechnologyFilters(
  tech: TechnologyPortfolioItemDto,
  state: PortfolioFilterState,
  ctx: TechnologyFilterContext = {},
  options: { ignoreMissing?: boolean } = {},
): boolean {
  if (ctx.matchesDepartment && !ctx.matchesDepartment(tech.packageId)) return false
  if (!options.ignoreMissing && state.missing && tech.missingFields.length === 0) return false
  if (state.techType && tech.elementType !== state.techType) return false
  if (state.techStatus === 'unassigned') {
    if (tech.technologyStandardStatus) return false
  } else if (state.techStatus && tech.technologyStandardStatus !== state.techStatus) {
    return false
  }
  if (state.techSupport && !isSupportEndingSoon(tech.vendorSupportEndDate, ctx.today ?? localIsoDate())) return false

  const q = state.q.trim().toLowerCase()
  if (q) {
    const hay = [tech.title, tech.alias, tech.packagePath, ...tech.linkedApplications.map((a) => a.title)]
      .join(' ')
      .toLowerCase()
    if (!hay.includes(q)) return false
  }
  return true
}

export function filterTechnologies(
  items: readonly TechnologyPortfolioItemDto[],
  state: PortfolioFilterState,
  ctx: TechnologyFilterContext = {},
): TechnologyPortfolioItemDto[] {
  return items.filter((t) => matchesTechnologyFilters(t, state, ctx))
}

export function countTechnologyNeeds(
  items: readonly TechnologyPortfolioItemDto[],
  state: PortfolioFilterState,
  ctx: TechnologyFilterContext = {},
): number {
  return items.filter((t) => matchesTechnologyFilters(t, state, ctx, { ignoreMissing: true }) && t.missingFields.length > 0)
    .length
}

export interface TechnologyTileCounts {
  total: number
  byStatus: Record<TechnologyStandardStatus, number>
  unassigned: number
  supportEnding: number
}

/** Counts for the technology tile row of the overview (PF-16): always all technologies of the workspace. */
export function countTechnologyTiles(
  items: readonly TechnologyPortfolioItemDto[],
  today: string = localIsoDate(),
): TechnologyTileCounts {
  const byStatus = Object.fromEntries(ALL_TECHNOLOGY_STANDARD_STATUSES.map((s) => [s, 0])) as Record<
    TechnologyStandardStatus,
    number
  >
  let unassigned = 0
  let supportEnding = 0
  for (const tech of items) {
    if (tech.technologyStandardStatus) byStatus[tech.technologyStandardStatus]++
    else unassigned++
    if (isSupportEndingSoon(tech.vendorSupportEndDate, today)) supportEnding++
  }
  return { total: items.length, byStatus, unassigned, supportEnding }
}

/** Id of the previous / next element in the (filtered and sorted) list; `null` at the ends or if not in the list. */
export function adjacentElementId(
  orderedIds: readonly string[],
  currentId: string,
  direction: 'prev' | 'next',
): string | null {
  const index = orderedIds.indexOf(currentId)
  if (index < 0) return null
  const target = direction === 'prev' ? index - 1 : index + 1
  return orderedIds[target] ?? null
}

/** Applications grouped by effective recommendation for the short list of the overview (PF-12). */
export function groupByRecommendation(
  items: readonly ApplicationPortfolioItemDto[],
): Array<{ recommendation: PortfolioRecommendation; items: ApplicationPortfolioItemDto[] }> {
  const groups: Array<{ recommendation: PortfolioRecommendation; items: ApplicationPortfolioItemDto[] }> = []
  for (const recommendation of PORTFOLIO_RECOMMENDATION_FILTERS) {
    const members = items
      .filter((i) => i.effectiveRecommendation === recommendation)
      .sort((a, b) => a.title.localeCompare(b.title, 'de'))
    if (members.length > 0) groups.push({ recommendation, items: members })
  }
  return groups
}
