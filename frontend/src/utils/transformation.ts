import type {
  ApplicationExceptionDto,
  ApplicationPortfolioItemDto,
  PortfolioLifecycleStatus,
  PortfolioTargetStatus,
  SynchronizationPointDto,
  TeamRole,
} from '@/types/models'

/**
 * Pure logic of the area "Transformation" (REQ-IA-06): phase boundaries of the roadmap (TR-11), order of the plateaus
 * (TR-05), comparison of two plateaus (TR-21), gaps between predecessor and successor (TR-31), focus rules (TR-16),
 * lanes (TR-15), status of synchronization points (TR-13, TR-40) and exceptions (TR-50). No DOM, no store, so that
 * everything can be tested with Vitest.
 *
 * All dates are handled as whole days since 1970-01-01 (UTC) so that daylight saving time never shifts a boundary.
 */

// ---------------------------------------------------------------------------
// Tabs and URL state (TR-02)
// ---------------------------------------------------------------------------

export type TransformationTab = 'roadmap' | 'target' | 'successions' | 'transitions' | 'exceptions'

export const TRANSFORMATION_TABS: readonly TransformationTab[] = [
  'roadmap',
  'target',
  'successions',
  'transitions',
  'exceptions',
]

export const TRANSFORMATION_TAB_LABELS: Record<TransformationTab, string> = {
  roadmap: 'Roadmap',
  target: 'Zielbild',
  successions: 'Ablösungen',
  transitions: 'Übergänge',
  exceptions: 'Ausnahmen',
}

export function resolveTransformationTab(value: unknown): TransformationTab {
  return TRANSFORMATION_TABS.includes(value as TransformationTab) ? (value as TransformationTab) : 'roadmap'
}

export type Horizon = '12m' | '3y'
export type RoadmapFocus = 'all' | 'successions' | 'introductions'
export type Perspective = 'department' | 'capability'
export type TargetMode = 'matrix' | 'compare'
export type TransitionFilter = 'all' | 'open' | 'overdue' | 'mine'

export const HORIZON_LABELS: Record<Horizon, string> = { '12m': '12 Monate', '3y': '3 Jahre' }
export const FOCUS_LABELS: Record<RoadmapFocus, string> = {
  all: 'Alle',
  successions: 'Ablösungen',
  introductions: 'Neueinführungen',
}
export const PERSPECTIVE_LABELS: Record<Perspective, string> = { department: 'Abteilung', capability: 'Capability' }
export const TRANSITION_FILTER_LABELS: Record<TransitionFilter, string> = {
  all: 'Alle',
  open: 'Offen',
  overdue: 'Überfällig',
  mine: 'Mir zugeordnet',
}

export interface TransformationQueryState {
  horizon: Horizon
  /** Number of half horizons the period is moved away from "today" (negative = past). */
  offset: number
  focus: RoadmapFocus
  perspective: Perspective
  q: string
  showSuccessions: boolean
  mode: TargetMode
  /** Plateau element ids of the comparison (`null` = default, TR-21). */
  from: string | null
  to: string | null
  transitionFilter: TransitionFilter
  /** Exceptions grouped by department instead of one list (TR-50). */
  exceptionsByDepartment: boolean
}

export function createTransformationQueryState(): TransformationQueryState {
  return {
    horizon: '12m',
    offset: 0,
    focus: 'all',
    perspective: 'department',
    q: '',
    showSuccessions: true,
    mode: 'matrix',
    from: null,
    to: null,
    transitionFilter: 'all',
    exceptionsByDepartment: false,
  }
}

/** Query keys owned by the area state; everything else in the URL (e.g. `syncPointId`) stays untouched. */
export const TRANSFORMATION_QUERY_KEYS = [
  'horizon',
  'offset',
  'focus',
  'perspective',
  'q',
  'links',
  'mode',
  'from',
  'to',
  'show',
  'exdept',
] as const

type RawQuery = Record<string, string | null | undefined | Array<string | null>>

function one(value: string | null | undefined | Array<string | null>): string {
  if (Array.isArray(value)) return value[0] ?? ''
  return value ?? ''
}

export function parseTransformationQuery(query: RawQuery): TransformationQueryState {
  const state = createTransformationQueryState()
  if (one(query.horizon) === '3y') state.horizon = '3y'
  const offset = Number.parseInt(one(query.offset), 10)
  if (Number.isFinite(offset)) state.offset = Math.max(-40, Math.min(40, offset))
  const focus = one(query.focus)
  if (focus === 'successions' || focus === 'introductions') state.focus = focus
  if (one(query.perspective) === 'capability') state.perspective = 'capability'
  state.q = one(query.q).trim()
  if (one(query.links) === '0') state.showSuccessions = false
  if (one(query.mode) === 'compare') state.mode = 'compare'
  state.from = one(query.from) || null
  state.to = one(query.to) || null
  const show = one(query.show)
  if (show === 'open' || show === 'overdue' || show === 'mine') state.transitionFilter = show
  if (one(query.exdept) === '1') state.exceptionsByDepartment = true
  return state
}

/** Serializes the state to URL parameters; only what differs from the default is written. */
export function serializeTransformationQuery(state: TransformationQueryState): Record<string, string> {
  const query: Record<string, string> = {}
  if (state.horizon !== '12m') query.horizon = state.horizon
  if (state.offset !== 0) query.offset = String(state.offset)
  if (state.focus !== 'all') query.focus = state.focus
  if (state.perspective !== 'department') query.perspective = state.perspective
  if (state.q.trim()) query.q = state.q.trim()
  if (!state.showSuccessions) query.links = '0'
  if (state.mode !== 'matrix') query.mode = state.mode
  if (state.from) query.from = state.from
  if (state.to) query.to = state.to
  if (state.transitionFilter !== 'all') query.show = state.transitionFilter
  if (state.exceptionsByDepartment) query.exdept = '1'
  return query
}

/** Replaces the keys owned by the state in the current query and keeps all others. */
export function mergeTransformationQuery(current: RawQuery, state: TransformationQueryState): Record<string, string> {
  const next: Record<string, string> = {}
  for (const [key, raw] of Object.entries(current)) {
    if ((TRANSFORMATION_QUERY_KEYS as readonly string[]).includes(key)) continue
    const value = one(raw)
    if (value) next[key] = value
  }
  return { ...next, ...serializeTransformationQuery(state) }
}

export function hasTransformationQuery(query: RawQuery): boolean {
  return TRANSFORMATION_QUERY_KEYS.some((k) => one(query[k]) !== '')
}

// ---------------------------------------------------------------------------
// Dates (NF-06: TT.MM.JJJJ, Q1 2027)
// ---------------------------------------------------------------------------

const DAY_MS = 86_400_000

/** `YYYY-MM-DD` (or an ISO timestamp) → day number; `null` for empty or invalid values. */
export function toDay(iso: string | null | undefined): number | null {
  if (!iso) return null
  const match = /^(\d{4})-(\d{2})-(\d{2})/.exec(iso)
  if (!match) return null
  return Math.floor(Date.UTC(Number(match[1]), Number(match[2]) - 1, Number(match[3])) / DAY_MS)
}

/** Day number of the local calendar day of `date` (the user's "today"). */
export function dayOfDate(date: Date): number {
  return Math.floor(Date.UTC(date.getFullYear(), date.getMonth(), date.getDate()) / DAY_MS)
}

export function ymdOfDay(day: number): { y: number; m: number; d: number } {
  const date = new Date(day * DAY_MS)
  return { y: date.getUTCFullYear(), m: date.getUTCMonth(), d: date.getUTCDate() }
}

export function monthStartDay(year: number, monthIndex: number): number {
  return Math.floor(Date.UTC(year, monthIndex, 1) / DAY_MS)
}

export function dayToIso(day: number): string {
  const { y, m, d } = ymdOfDay(day)
  return `${y}-${String(m + 1).padStart(2, '0')}-${String(d).padStart(2, '0')}`
}

/** `TT.MM.JJJJ` */
export function formatDay(day: number | null | undefined): string {
  if (day === null || day === undefined) return ''
  const { y, m, d } = ymdOfDay(day)
  return `${String(d).padStart(2, '0')}.${String(m + 1).padStart(2, '0')}.${y}`
}

export function formatIsoDate(iso: string | null | undefined): string {
  return formatDay(toDay(iso))
}

const MONTH_NAMES = ['Jan', 'Feb', 'Mär', 'Apr', 'Mai', 'Jun', 'Jul', 'Aug', 'Sep', 'Okt', 'Nov', 'Dez']

// ---------------------------------------------------------------------------
// Time axis (TR-10)
// ---------------------------------------------------------------------------

export interface TimeRange {
  /** First day (inclusive). */
  start: number
  /** First day after the range (exclusive). */
  end: number
  horizon: Horizon
}

/**
 * Period of the roadmap: starts at the beginning of the current month (12 months) or quarter (3 years). "‹" / "›" move
 * it by half a horizon (`offset` ±1), "Heute" resets `offset` to 0.
 */
export function computeRange(horizon: Horizon, offset: number, today: number): TimeRange {
  const { y, m } = ymdOfDay(today)
  const baseMonth = horizon === '3y' ? Math.floor(m / 3) * 3 : m
  const halfHorizonMonths = horizon === '3y' ? 18 : 6
  const lengthMonths = horizon === '3y' ? 36 : 12
  const startMonth = baseMonth + offset * halfHorizonMonths
  return {
    start: monthStartDay(y, startMonth),
    end: monthStartDay(y, startMonth + lengthMonths),
    horizon,
  }
}

export interface AxisCell {
  start: number
  end: number
  label: string
}

/** Grid of the axis: one cell per month (12 months) or per quarter (3 years). */
export function axisCells(range: TimeRange): AxisCell[] {
  const cells: AxisCell[] = []
  const { y, m } = ymdOfDay(range.start)
  const stepMonths = range.horizon === '3y' ? 3 : 1
  let monthOffset = 0
  for (;;) {
    const start = monthStartDay(y, m + monthOffset)
    if (start >= range.end) break
    const end = monthStartDay(y, m + monthOffset + stepMonths)
    const cellYmd = ymdOfDay(start)
    let label: string
    if (range.horizon === '3y') {
      label = `Q${Math.floor(cellYmd.m / 3) + 1} ${cellYmd.y}`
    } else {
      label = monthOffset === 0 || cellYmd.m === 0 ? `${MONTH_NAMES[cellYmd.m]} ${cellYmd.y}` : MONTH_NAMES[cellYmd.m]
    }
    cells.push({ start, end, label })
    monthOffset += stepMonths
  }
  return cells
}

export function describeRange(range: TimeRange): string {
  return `${formatDay(range.start)} – ${formatDay(range.end - 1)}`
}

export function isDayInRange(day: number | null, range: TimeRange): boolean {
  return day !== null && day >= range.start && day < range.end
}

// ---------------------------------------------------------------------------
// Phases of an application (TR-11)
// ---------------------------------------------------------------------------

export type LifecyclePhase = 'planned' | 'introduction' | 'active' | 'phaseOut'

export const PHASE_LABELS: Record<LifecyclePhase, string> = {
  planned: 'Geplant',
  introduction: 'Einführung',
  active: 'Aktiv',
  phaseOut: 'Auslaufend',
}

export interface LifecycleDatesSource {
  lifecycleStatus?: PortfolioLifecycleStatus | null
  plannedIntroductionStartDate?: string | null
  plannedGoLiveDate?: string | null
  plannedPhaseOutStartDate?: string | null
  plannedRetirementDate?: string | null
  actualIntroductionDate?: string | null
  actualRetirementDate?: string | null
  endOfLifeDate?: string | null
}

export interface PhaseBoundaries {
  introStart: number | null
  goLive: number | null
  phaseOutStart: number | null
  retirement: number | null
  plannedGoLive: number | null
  plannedRetirement: number | null
  actualGoLive: number | null
  actualRetirement: number | null
  endOfLife: number | null
}

/**
 * Ist vor Plan: an actual date decides the boundary. The "actual introduction date" of the portfolio is the actual
 * go-live ("Produktivstart"), the "actual retirement date" is the actual retirement.
 */
export function phaseBoundaries(src: LifecycleDatesSource): PhaseBoundaries {
  const plannedGoLive = toDay(src.plannedGoLiveDate)
  const actualGoLive = toDay(src.actualIntroductionDate)
  const plannedRetirement = toDay(src.plannedRetirementDate)
  const actualRetirement = toDay(src.actualRetirementDate)
  return {
    introStart: toDay(src.plannedIntroductionStartDate),
    goLive: actualGoLive ?? plannedGoLive,
    phaseOutStart: toDay(src.plannedPhaseOutStartDate),
    retirement: actualRetirement ?? plannedRetirement,
    plannedGoLive,
    plannedRetirement,
    actualGoLive,
    actualRetirement,
    endOfLife: toDay(src.endOfLifeDate),
  }
}

export interface PhaseSegment {
  phase: LifecyclePhase
  /** `null` = open to the left (unknown start). */
  start: number | null
  /** `null` = open to the right (unknown end). */
  end: number | null
}

export interface PlanDeviation {
  boundary: 'goLive' | 'retirement'
  planned: number
  actual: number
}

export interface PhaseBar {
  segments: PhaseSegment[]
  /** Light "Aktiv" bar for an application with lifecycle "Aktiv" but without any plan or actual date. */
  light: boolean
  deviations: PlanDeviation[]
}

/** Plan or actual date known (EoL does not count; it only produces a marker). */
export function hasPhaseDates(b: PhaseBoundaries): boolean {
  return (
    b.introStart !== null ||
    b.goLive !== null ||
    b.phaseOutStart !== null ||
    b.retirement !== null
  )
}

/** TR-17: applications without plan, actual and EoL dates are listed apart. */
export function hasAnyDates(b: PhaseBoundaries): boolean {
  return hasPhaseDates(b) || b.endOfLife !== null
}

/**
 * Bar of up to four phases. A phase starts at its own boundary and runs to the next known boundary; a missing boundary
 * therefore never hides an application, the adjacent phase simply continues (to the edge if nothing follows).
 */
export function computePhaseBar(src: LifecycleDatesSource): PhaseBar {
  const b = phaseBoundaries(src)
  const deviations: PlanDeviation[] = []
  if (b.actualGoLive !== null && b.plannedGoLive !== null && b.actualGoLive !== b.plannedGoLive) {
    deviations.push({ boundary: 'goLive', planned: b.plannedGoLive, actual: b.actualGoLive })
  }
  if (b.actualRetirement !== null && b.plannedRetirement !== null && b.actualRetirement !== b.plannedRetirement) {
    deviations.push({ boundary: 'retirement', planned: b.plannedRetirement, actual: b.actualRetirement })
  }

  if (!hasPhaseDates(b)) {
    const light = src.lifecycleStatus === 'Active'
    return {
      segments: light ? [{ phase: 'active', start: null, end: null }] : [],
      light,
      deviations,
    }
  }

  const starts: Array<{ phase: LifecyclePhase; day: number | null }> = []
  const hasPlannedPart = b.introStart !== null || b.goLive !== null
  if (hasPlannedPart) starts.push({ phase: 'planned', day: null })
  if (b.introStart !== null) starts.push({ phase: 'introduction', day: b.introStart })
  if (b.goLive !== null) starts.push({ phase: 'active', day: b.goLive })
  else if (!hasPlannedPart) starts.push({ phase: 'active', day: null })
  if (b.phaseOutStart !== null) starts.push({ phase: 'phaseOut', day: b.phaseOutStart })

  const segments: PhaseSegment[] = []
  starts.forEach((entry, index) => {
    const next = starts[index + 1]
    let end: number | null = next ? next.day : b.retirement
    if (end !== null && entry.day !== null && end < entry.day) end = entry.day
    if (end !== null && entry.day !== null && end === entry.day) return
    segments.push({ phase: entry.phase, start: entry.day, end })
  })
  return { segments, light: false, deviations }
}

export interface SegmentSpan {
  start: number
  end: number
  /** The segment continues beyond the visible period on this side. */
  cutLeft: boolean
  cutRight: boolean
  /** The date is unknown on this side, the bar fades out (TR-11). */
  openLeft: boolean
  openRight: boolean
}

/** Visible part of a segment in the period, `null` if it lies completely outside. */
export function clipSegment(segment: PhaseSegment, range: TimeRange): SegmentSpan | null {
  const start = segment.start ?? Number.NEGATIVE_INFINITY
  const end = segment.end ?? Number.POSITIVE_INFINITY
  if (end <= range.start || start >= range.end) return null
  return {
    start: Math.max(start, range.start),
    end: Math.min(end, range.end),
    cutLeft: start < range.start,
    cutRight: end > range.end,
    openLeft: segment.start === null,
    openRight: segment.end === null,
  }
}

export function phaseAtDay(bar: PhaseBar, day: number): LifecyclePhase | null {
  for (const s of bar.segments) {
    if ((s.start === null || s.start <= day) && (s.end === null || day < s.end)) return s.phase
  }
  return null
}

/** Start of the first visible bar of a row (sort key inside a lane, TR-15). */
export function firstVisibleStart(bar: PhaseBar, range: TimeRange): number {
  let best = Number.POSITIVE_INFINITY
  for (const segment of bar.segments) {
    const span = clipSegment(segment, range)
    if (span) best = Math.min(best, span.start)
  }
  return best
}

// ---------------------------------------------------------------------------
// Fixed dates: EoL and vendor support end (TR-12)
// ---------------------------------------------------------------------------

export interface RoadmapMarker {
  kind: 'eol' | 'support'
  day: number
  /** Tooltip lines (technology names for support ends on the same day). */
  lines: string[]
  /** The date lies before the planned end of "Aktiv" resp. "Auslaufend": a deadline that forces the replacement. */
  highlighted: boolean
}

export interface MarkerTechnology {
  title: string
  vendorSupportEndDate?: string | null
}

export function buildMarkers(
  boundaries: PhaseBoundaries,
  technologies: readonly MarkerTechnology[],
): RoadmapMarker[] {
  const forcedEnd = boundaries.retirement ?? boundaries.phaseOutStart
  const highlight = (day: number) => forcedEnd !== null && day < forcedEnd
  const markers: RoadmapMarker[] = []
  if (boundaries.endOfLife !== null) {
    markers.push({
      kind: 'eol',
      day: boundaries.endOfLife,
      lines: [`End of Life ${formatDay(boundaries.endOfLife)}`],
      highlighted: highlight(boundaries.endOfLife),
    })
  }
  const byDay = new Map<number, string[]>()
  for (const tech of technologies) {
    const day = toDay(tech.vendorSupportEndDate)
    if (day === null) continue
    const names = byDay.get(day) ?? []
    if (!names.includes(tech.title)) names.push(tech.title)
    byDay.set(day, names)
  }
  for (const [day, names] of [...byDay.entries()].sort((a, b) => a[0] - b[0])) {
    markers.push({
      kind: 'support',
      day,
      lines: names.map((name) => `Supportende ${name}: ${formatDay(day)}`),
      highlighted: highlight(day),
    })
  }
  return markers
}

// ---------------------------------------------------------------------------
// Focus and search (TR-16)
// ---------------------------------------------------------------------------

export function matchesSearch(item: { title: string; alias?: string | null }, query: string): boolean {
  const q = query.trim().toLocaleLowerCase('de-CH')
  if (!q) return true
  return (
    item.title.toLocaleLowerCase('de-CH').includes(q) || (item.alias ?? '').toLocaleLowerCase('de-CH').includes(q)
  )
}

export interface FocusSource extends LifecycleDatesSource {
  retiredWithoutSuccessor?: boolean
  successors?: readonly unknown[]
}

export function matchesFocus(src: FocusSource, focus: RoadmapFocus, range: TimeRange): boolean {
  if (focus === 'all') return true
  const b = phaseBoundaries(src)
  if (focus === 'successions') {
    return (
      isDayInRange(b.phaseOutStart, range) ||
      isDayInRange(b.retirement, range) ||
      src.lifecycleStatus === 'PhaseOut' ||
      (src.successors?.length ?? 0) > 0 ||
      Boolean(src.retiredWithoutSuccessor)
    )
  }
  return (
    isDayInRange(b.introStart, range) ||
    isDayInRange(b.goLive, range) ||
    src.lifecycleStatus === 'Planned' ||
    src.lifecycleStatus === 'Introduction'
  )
}

// ---------------------------------------------------------------------------
// Lanes (TR-15)
// ---------------------------------------------------------------------------

export interface LaneDef {
  key: string
  label: string
}

export interface LaneEntry<T> {
  row: T
  /** Other lanes the row appears in (capability perspective: "auch in …"). */
  alsoIn: string[]
}

export interface Lane<T> {
  key: string
  label: string
  entries: LaneEntry<T>[]
}

/**
 * Groups rows into lanes. A row can belong to several lanes (capabilities) and appears in each of them; rows without a
 * lane go to `fallback`, which is always the last lane.
 */
export function groupIntoLanes<T>(
  rows: readonly T[],
  keysOf: (row: T) => LaneDef[],
  fallback: LaneDef,
  compareRows: (a: T, b: T) => number,
): Lane<T>[] {
  const lanes = new Map<string, Lane<T>>()
  for (const row of rows) {
    const defs = keysOf(row)
    const unique = defs.length > 0 ? defs.filter((d, i) => defs.findIndex((x) => x.key === d.key) === i) : [fallback]
    for (const def of unique) {
      let lane = lanes.get(def.key)
      if (!lane) {
        lane = { key: def.key, label: def.label, entries: [] }
        lanes.set(def.key, lane)
      }
      lane.entries.push({ row, alsoIn: unique.filter((d) => d.key !== def.key).map((d) => d.label) })
    }
  }
  for (const lane of lanes.values()) lane.entries.sort((a, b) => compareRows(a.row, b.row))
  return [...lanes.values()].sort((a, b) => {
    if (a.key === fallback.key) return 1
    if (b.key === fallback.key) return -1
    return a.label.localeCompare(b.label, 'de-CH')
  })
}

// ---------------------------------------------------------------------------
// Plateaus (TR-05, TR-20, TR-21)
// ---------------------------------------------------------------------------

export interface PlateauLike {
  elementId: string
  title: string
}

export interface PlateauChainLink {
  sourcePlateauElementId: string
  targetPlateauElementId: string
}

/**
 * Order of the plateaus: plateaus chained by synchronization points first (source before target, topologically sorted;
 * ties alphabetical), then all others alphabetically. A cycle makes the order purely alphabetical.
 */
export function orderPlateaus<T extends PlateauLike>(plateaus: readonly T[], links: readonly PlateauChainLink[]): T[] {
  const byTitle = (a: T, b: T) => a.title.localeCompare(b.title, 'de-CH') || a.elementId.localeCompare(b.elementId)
  const alphabetical = [...plateaus].sort(byTitle)
  const byId = new Map(plateaus.map((p) => [p.elementId, p]))

  const edges = new Map<string, Set<string>>()
  const chained = new Set<string>()
  for (const link of links) {
    const from = link.sourcePlateauElementId
    const to = link.targetPlateauElementId
    if (from === to || !byId.has(from) || !byId.has(to)) continue
    chained.add(from)
    chained.add(to)
    const out = edges.get(from) ?? new Set<string>()
    out.add(to)
    edges.set(from, out)
  }
  if (chained.size === 0) return alphabetical

  const indegree = new Map<string, number>([...chained].map((id) => [id, 0]))
  for (const targets of edges.values()) for (const t of targets) indegree.set(t, (indegree.get(t) ?? 0) + 1)

  const ordered: T[] = []
  const available = [...chained].map((id) => byId.get(id)!).filter((p) => indegree.get(p.elementId) === 0)
  while (available.length > 0) {
    available.sort(byTitle)
    const next = available.shift()!
    ordered.push(next)
    for (const target of edges.get(next.elementId) ?? []) {
      const remaining = (indegree.get(target) ?? 0) - 1
      indegree.set(target, remaining)
      if (remaining === 0) available.push(byId.get(target)!)
    }
  }
  if (ordered.length < chained.size) return alphabetical // cycle

  return [...ordered, ...alphabetical.filter((p) => !chained.has(p.elementId))]
}

export interface PlateauStatusSource {
  plateauStatuses?: ReadonlyArray<{ plateauElementId: string; targetStatus: PortfolioTargetStatus }>
}

export function plateauStatusOf(item: PlateauStatusSource, plateauId: string | null): PortfolioTargetStatus | null {
  if (!plateauId) return null
  return item.plateauStatuses?.find((s) => s.plateauElementId === plateauId)?.targetStatus ?? null
}

export const TARGET_STATUS_SHORT: Record<PortfolioTargetStatus, string> = {
  InTarget: 'Z',
  Transition: 'Ü',
  OutOfTarget: 'A',
}

export interface PlateauCounts {
  inTarget: number
  transition: number
  outOfTarget: number
}

export function plateauCounts(items: readonly PlateauStatusSource[], plateauId: string): PlateauCounts {
  const counts: PlateauCounts = { inTarget: 0, transition: 0, outOfTarget: 0 }
  for (const item of items) {
    const status = plateauStatusOf(item, plateauId)
    if (status === 'InTarget') counts.inTarget++
    else if (status === 'Transition') counts.transition++
    else if (status === 'OutOfTarget') counts.outOfTarget++
  }
  return counts
}

export function describePlateauCounts(counts: PlateauCounts): string {
  return `${counts.inTarget} im Zielbild · ${counts.transition} im Übergang · ${counts.outOfTarget} ausserhalb`
}

export type CompareGroupKey = 'comesIn' | 'transition' | 'drops' | 'unchanged'

export const COMPARE_GROUP_LABELS: Record<CompareGroupKey, string> = {
  comesIn: 'Kommt ins Zielbild',
  transition: 'Im Übergang',
  drops: 'Fällt weg',
  unchanged: 'Unverändert',
}

export interface CompareResult<T> {
  groups: Record<CompareGroupKey, T[]>
  /** Applications without a status in both plateaus: they are not listed, only counted. */
  withoutStatus: number
}

export function compareGroupOf(from: PortfolioTargetStatus | null, to: PortfolioTargetStatus | null): CompareGroupKey | null {
  if (!from && !to) return null
  if (to === 'InTarget' && from !== 'InTarget') return 'comesIn'
  if (to === 'Transition') return 'transition'
  if ((from === 'InTarget' || from === 'Transition') && to === 'OutOfTarget') return 'drops'
  return 'unchanged'
}

export function comparePlateaus<T extends PlateauStatusSource>(
  items: readonly T[],
  fromId: string | null,
  toId: string | null,
): CompareResult<T> {
  const groups: Record<CompareGroupKey, T[]> = { comesIn: [], transition: [], drops: [], unchanged: [] }
  let withoutStatus = 0
  for (const item of items) {
    const group = compareGroupOf(plateauStatusOf(item, fromId), plateauStatusOf(item, toId))
    if (group) groups[group].push(item)
    else withoutStatus++
  }
  return { groups, withoutStatus }
}

/** Default of the comparison: the active plateau and the next one in the order of TR-05. */
export function defaultComparePlateaus(
  ordered: readonly PlateauLike[],
  activePlateauId: string | null | undefined,
): { from: string | null; to: string | null } {
  if (ordered.length === 0) return { from: null, to: null }
  const activeIndex = activePlateauId ? ordered.findIndex((p) => p.elementId === activePlateauId) : -1
  const fromIndex = activeIndex >= 0 ? activeIndex : 0
  const toIndex = fromIndex + 1 < ordered.length ? fromIndex + 1 : fromIndex > 0 ? 0 : fromIndex
  return { from: ordered[fromIndex].elementId, to: ordered[toIndex]?.elementId ?? null }
}

// ---------------------------------------------------------------------------
// Successions (TR-14, TR-30, TR-31)
// ---------------------------------------------------------------------------

export type SuccessionGap =
  | { kind: 'ok' }
  | { kind: 'gap'; successorGoLive: number }
  | { kind: 'incomplete' }

/** The successor must be productive when the predecessor is retired (dates: actual before plan). */
export function successionGap(predecessorRetirement: number | null, successorGoLive: number | null): SuccessionGap {
  if (predecessorRetirement === null || successorGoLive === null) return { kind: 'incomplete' }
  if (successorGoLive > predecessorRetirement) return { kind: 'gap', successorGoLive }
  return { kind: 'ok' }
}

export function describeSuccessionGap(gap: SuccessionGap): string | null {
  if (gap.kind === 'gap') return `Lücke: Nachfolger erst ab ${formatDay(gap.successorGoLive)} produktiv`
  if (gap.kind === 'incomplete') return 'Termine unvollständig'
  return null
}

export interface SuccessionSource extends LifecycleDatesSource {
  elementId: string
  title: string
  retiredWithoutSuccessor?: boolean
  successors?: ReadonlyArray<{ successorElementId: string; successorTitle: string; scope: string }>
}

export interface SuccessionLine<T extends SuccessionSource> {
  successorId: string
  successorTitle: string
  scope: string
  successor: T | null
  successorGoLive: number | null
  gap: SuccessionGap
}

export interface SuccessionRow<T extends SuccessionSource> {
  predecessor: T
  retirement: number | null
  lines: SuccessionLine<T>[]
}

export interface SuccessionGroups<T extends SuccessionSource> {
  replaced: Array<SuccessionRow<T>>
  open: T[]
  withoutSuccessor: T[]
}

export function retirementDayOf(src: LifecycleDatesSource): number | null {
  return phaseBoundaries(src).retirement
}

/** Sorted by retirement date, earliest first, rows without a date at the end. */
function byRetirement<T extends SuccessionSource>(a: T, b: T): number {
  const da = retirementDayOf(a)
  const db = retirementDayOf(b)
  if (da === null && db === null) return a.title.localeCompare(b.title, 'de-CH')
  if (da === null) return 1
  if (db === null) return -1
  return da - db || a.title.localeCompare(b.title, 'de-CH')
}

export function buildSuccessionGroups<T extends SuccessionSource>(items: readonly T[]): SuccessionGroups<T> {
  const byId = new Map(items.map((i) => [i.elementId, i]))
  const replaced: Array<SuccessionRow<T>> = []
  const open: T[] = []
  const withoutSuccessor: T[] = []

  for (const item of items) {
    const successors = item.successors ?? []
    if (successors.length > 0) {
      const retirement = retirementDayOf(item)
      replaced.push({
        predecessor: item,
        retirement,
        lines: successors.map((s) => {
          const successor = byId.get(s.successorElementId) ?? null
          const goLive = successor ? phaseBoundaries(successor).goLive : null
          return {
            successorId: s.successorElementId,
            successorTitle: s.successorTitle,
            scope: s.scope,
            successor,
            successorGoLive: goLive,
            gap: successionGap(retirement, goLive),
          }
        }),
      })
    } else if (item.retiredWithoutSuccessor) {
      withoutSuccessor.push(item)
    } else if (
      item.lifecycleStatus === 'PhaseOut' ||
      toDay(item.plannedPhaseOutStartDate) !== null ||
      toDay(item.plannedRetirementDate) !== null
    ) {
      open.push(item)
    }
  }

  replaced.sort((a, b) => byRetirement(a.predecessor, b.predecessor))
  open.sort(byRetirement)
  withoutSuccessor.sort(byRetirement)
  return { replaced, open, withoutSuccessor }
}

export interface SuccessionLink {
  predecessorId: string
  successorId: string
  /** Day the predecessor ends / the successor begins; the line is only drawn if both are known. */
  fromDay: number
  toDay: number
}

export function buildSuccessionLinks(items: readonly SuccessionSource[]): SuccessionLink[] {
  const byId = new Map(items.map((i) => [i.elementId, i]))
  const links: SuccessionLink[] = []
  for (const item of items) {
    const from = phaseBoundaries(item).retirement
    if (from === null) continue
    for (const s of item.successors ?? []) {
      const successor = byId.get(s.successorElementId)
      if (!successor) continue
      const sb = phaseBoundaries(successor)
      const to = sb.introStart ?? sb.goLive
      if (to === null) continue
      links.push({ predecessorId: item.elementId, successorId: s.successorElementId, fromDay: from, toDay: to })
    }
  }
  return links
}

// ---------------------------------------------------------------------------
// Synchronization points (TR-13, TR-40, TR-41)
// ---------------------------------------------------------------------------

export type SyncStatus = 'fulfilled' | 'open' | 'overdue'

export const SYNC_STATUS_LABELS: Record<SyncStatus, string> = {
  fulfilled: 'Erfüllt',
  open: 'Offen',
  overdue: 'Überfällig',
}

export function syncProgress(sp: Pick<SynchronizationPointDto, 'criteria'>): { done: number; total: number } {
  return { done: sp.criteria.filter((c) => c.isFulfilled).length, total: sp.criteria.length }
}

/** Fulfilled = at least one criterion and all fulfilled; overdue = target date passed and not fulfilled. */
export function syncPointStatus(
  sp: Pick<SynchronizationPointDto, 'criteria' | 'targetDate'>,
  today: number,
): SyncStatus {
  const { done, total } = syncProgress(sp)
  if (total > 0 && done === total) return 'fulfilled'
  const target = toDay(sp.targetDate)
  if (target !== null && target < today) return 'overdue'
  return 'open'
}

export function compareSyncPoints(
  a: Pick<SynchronizationPointDto, 'targetDate' | 'elementTitle'>,
  b: Pick<SynchronizationPointDto, 'targetDate' | 'elementTitle'>,
): number {
  const da = toDay(a.targetDate)
  const db = toDay(b.targetDate)
  if (da === null && db === null) return a.elementTitle.localeCompare(b.elementTitle, 'de-CH')
  if (da === null) return 1
  if (db === null) return -1
  return da - db || a.elementTitle.localeCompare(b.elementTitle, 'de-CH')
}

/** Approver of the synchronization point or responsible person of a criterion, directly or via a team. */
export function isAssignedTo(sp: SynchronizationPointDto, userId: string | null, teamIds: ReadonlySet<string>): boolean {
  if (!userId) return false
  if (sp.approverUserId === userId) return true
  return sp.criteria.some(
    (c) => c.responsibleUserId === userId || (c.responsibleTeamId !== null && teamIds.has(c.responsibleTeamId)),
  )
}

export function filterSyncPoints(
  points: readonly SynchronizationPointDto[],
  filter: TransitionFilter,
  today: number,
  userId: string | null,
  teamIds: ReadonlySet<string>,
): SynchronizationPointDto[] {
  const filtered = points.filter((sp) => {
    switch (filter) {
      case 'open':
        return syncPointStatus(sp, today) !== 'fulfilled'
      case 'overdue':
        return syncPointStatus(sp, today) === 'overdue'
      case 'mine':
        return isAssignedTo(sp, userId, teamIds)
      default:
        return true
    }
  })
  return filtered.sort(compareSyncPoints)
}

/** Only editors confirm criteria, here as in the inspector (R-02). */
export function canConfirmCriteria(role: TeamRole | null | undefined): boolean {
  return role === 'Editor'
}

// ---------------------------------------------------------------------------
// Exceptions (TR-50)
// ---------------------------------------------------------------------------

export type ExceptionGroupKey = 'expired' | 'expiring' | 'open' | 'closed'

export const EXCEPTION_GROUP_LABELS: Record<ExceptionGroupKey, string> = {
  expired: 'Abgelaufen',
  expiring: 'Läuft in 90 Tagen ab',
  open: 'Offen',
  closed: 'Abgeschlossen',
}

export const EXCEPTION_GROUP_ORDER: readonly ExceptionGroupKey[] = ['expired', 'expiring', 'open', 'closed']

export const EXCEPTION_EXPIRY_WINDOW_DAYS = 90

export function exceptionGroupOf(exception: Pick<ApplicationExceptionDto, 'isOpen' | 'expiresAt'>, today: number): ExceptionGroupKey {
  if (!exception.isOpen) return 'closed'
  const expires = toDay(exception.expiresAt)
  if (expires === null) return 'open'
  if (expires < today) return 'expired'
  if (expires <= today + EXCEPTION_EXPIRY_WINDOW_DAYS) return 'expiring'
  return 'open'
}

export function compareExceptionsByExpiry(
  a: Pick<ApplicationExceptionDto, 'expiresAt' | 'title'>,
  b: Pick<ApplicationExceptionDto, 'expiresAt' | 'title'>,
): number {
  const da = toDay(a.expiresAt)
  const db = toDay(b.expiresAt)
  if (da === null && db === null) return a.title.localeCompare(b.title, 'de-CH')
  if (da === null) return 1
  if (db === null) return -1
  return da - db || a.title.localeCompare(b.title, 'de-CH')
}

export function groupExceptions<T extends Pick<ApplicationExceptionDto, 'isOpen' | 'expiresAt' | 'title'>>(
  exceptions: readonly T[],
  today: number,
): Record<ExceptionGroupKey, T[]> {
  const groups: Record<ExceptionGroupKey, T[]> = { expired: [], expiring: [], open: [], closed: [] }
  for (const e of exceptions) groups[exceptionGroupOf(e, today)].push(e)
  for (const key of EXCEPTION_GROUP_ORDER) groups[key].sort(compareExceptionsByExpiry)
  return groups
}

// ---------------------------------------------------------------------------
// Application rows (roadmap, matrix)
// ---------------------------------------------------------------------------

export interface RoadmapRow {
  item: ApplicationPortfolioItemDto
  elementId: string
  title: string
  boundaries: PhaseBoundaries
  bar: PhaseBar
  markers: RoadmapMarker[]
}

export function buildRoadmapRow(item: ApplicationPortfolioItemDto): RoadmapRow {
  const boundaries = phaseBoundaries(item)
  return {
    item,
    elementId: item.elementId,
    title: item.title,
    boundaries,
    bar: computePhaseBar(item),
    markers: buildMarkers(boundaries, item.technologies ?? []),
  }
}

/** Rows ordered by the start of the first visible bar, then alphabetically (TR-15). */
export function compareRowsByVisibleStart(range: TimeRange): (a: RoadmapRow, b: RoadmapRow) => number {
  return (a, b) => {
    const sa = firstVisibleStart(a.bar, range)
    const sb = firstVisibleStart(b.bar, range)
    if (sa !== sb) return sa < sb ? -1 : 1
    return a.title.localeCompare(b.title, 'de-CH')
  }
}

// ---------------------------------------------------------------------------
// Descriptions for tooltips, aria labels and the table for screen readers (TR-11, NF-04)
// ---------------------------------------------------------------------------

/** Design tokens of the phases (TR-11); the pattern distinguishes "Geplant" and "Auslaufend" without colour. */
export const PHASE_TOKENS: Record<LifecyclePhase, { color: string; pattern: 'hatch' | 'dots' | null }> = {
  planned: { color: '--purple', pattern: 'hatch' },
  introduction: { color: '--accent', pattern: null },
  active: { color: '--success', pattern: null },
  phaseOut: { color: '--warning', pattern: 'dots' },
}

export const ALL_PHASES: readonly LifecyclePhase[] = ['planned', 'introduction', 'active', 'phaseOut']

export function describeSegment(segment: PhaseSegment): string {
  const from = segment.start === null ? '' : ` ab ${formatDay(segment.start)}`
  const to = segment.end === null ? '' : ` bis ${formatDay(segment.end)}`
  return `${PHASE_LABELS[segment.phase]}${from}${to}`
}

export function describeBar(bar: PhaseBar): string {
  if (bar.segments.length === 0) return 'keine Phasen'
  if (bar.light) return 'Aktiv (ohne Termine)'
  return bar.segments.map(describeSegment).join(', ')
}

export function describeDeviation(deviation: PlanDeviation): string {
  const what = deviation.boundary === 'goLive' ? 'Produktivstart' : 'Stilllegung'
  return `${what} geplant ${formatDay(deviation.planned)}, erfolgt ${formatDay(deviation.actual)}`
}

/** Dates of an application as "Label: date" lines (tooltip and table). */
export function describeDates(b: PhaseBoundaries): string[] {
  const lines: string[] = []
  if (b.introStart !== null) lines.push(`Beginn der Einführung: ${formatDay(b.introStart)}`)
  if (b.goLive !== null) lines.push(`Produktivstart: ${formatDay(b.goLive)}`)
  if (b.phaseOutStart !== null) lines.push(`Beginn des Phase-outs: ${formatDay(b.phaseOutStart)}`)
  if (b.retirement !== null) lines.push(`Stilllegung: ${formatDay(b.retirement)}`)
  if (b.endOfLife !== null) lines.push(`End of Life: ${formatDay(b.endOfLife)}`)
  return lines
}

/** Tooltip of a bar: name, phases, all dates, deviations and the recommendation (TIME). */
export function buildBarTooltip(row: RoadmapRow, recommendationLabel: string | null): string {
  const lines = [row.title, describeBar(row.bar)]
  lines.push(...describeDates(row.boundaries))
  for (const dev of row.bar.deviations) lines.push(describeDeviation(dev))
  if (recommendationLabel) lines.push(`Handlungsempfehlung: ${recommendationLabel}`)
  return lines.join('\n')
}

export function buildBarAriaLabel(row: RoadmapRow): string {
  const dates = describeDates(row.boundaries)
  const parts = [`${row.title}: ${describeBar(row.bar)}`]
  if (dates.length > 0) parts.push(`Termine: ${dates.join('; ')}`)
  for (const dev of row.bar.deviations) parts.push(describeDeviation(dev))
  return parts.join('. ')
}

// ---------------------------------------------------------------------------
// Modelled gaps between two plateaus (TR-22)
// ---------------------------------------------------------------------------

export interface GapElementLike {
  id: string
  elementType: string
  title: string
  description?: string
}

export interface GapRelationshipLike {
  sourceElementId: string
  targetElementId: string
}

/** ArchiMate `Gap` elements that are connected (in either direction) to both plateaus. */
export function findGapsBetween<E extends GapElementLike>(
  elements: readonly E[],
  relationships: readonly GapRelationshipLike[],
  fromPlateauId: string | null,
  toPlateauId: string | null,
): E[] {
  if (!fromPlateauId || !toPlateauId || fromPlateauId === toPlateauId) return []
  const neighbours = new Map<string, Set<string>>()
  const link = (a: string, b: string) => {
    const set = neighbours.get(a) ?? new Set<string>()
    set.add(b)
    neighbours.set(a, set)
  }
  for (const r of relationships) {
    link(r.sourceElementId, r.targetElementId)
    link(r.targetElementId, r.sourceElementId)
  }
  return elements
    .filter((e) => e.elementType === 'ArchiMate_Gap')
    .filter((gap) => {
      const near = neighbours.get(gap.id)
      return !!near && near.has(fromPlateauId) && near.has(toPlateauId)
    })
    .sort((a, b) => a.title.localeCompare(b.title, 'de-CH'))
}
