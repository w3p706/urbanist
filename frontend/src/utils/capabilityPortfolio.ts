import {
  CAPABILITY_COVERAGE_LABELS,
  CAPABILITY_DECISION_LABELS,
  CAPABILITY_DIFFERENTIATION_LABELS,
  CAPABILITY_DOMAIN_ROLE_LABELS,
  CAPABILITY_PACE_LAYER_LABELS,
  CAPABILITY_SOURCING_LABELS,
  type CapabilityCoverageStatus,
  type CapabilityLineageAppRefDto,
  type CapabilityPlateauDecision,
  type CapabilityPortfolioItemDto,
  type PlateauOptionDto,
  type PortfolioRecommendation,
} from '@/types/models'
import type { CapabilityHeatmapOverlay, CapabilityMatrixAxis, PortfolioFilterState } from '@/utils/portfolioFilters'

export interface CapabilityFilterContext {
  plateauId: string | null
  matchesDepartment?: (packageId: string) => boolean
}

export function capabilityDecisionInPlateau(
  cap: CapabilityPortfolioItemDto,
  plateauId: string | null,
): CapabilityPlateauDecision | null {
  if (!plateauId) return cap.activePlateauDecision ?? null
  return cap.plateauDecisions.find((d) => d.plateauElementId === plateauId)?.decision ?? null
}

/**
 * Projects active applications of a capability either in the current state (`plateauId == null` or `projection === 'current'`)
 * or in a target plateau (`InTarget` / `Transition`).
 */
export function capabilityApplicationsForMode(
  cap: CapabilityPortfolioItemDto,
  plateauId: string | null,
  mode: 'current' | 'target' = 'current',
): CapabilityLineageAppRefDto[] {
  const nonRetired = cap.rollupApplications.filter((a) => a.lifecycleStatus !== 'Retired')
  if (mode === 'current' || !plateauId) return nonRetired
  return nonRetired.filter((a) => {
    const status = a.plateauStatuses.find((p) => p.plateauElementId === plateauId)?.targetStatus ?? null
    return status === 'InTarget' || status === 'Transition'
  })
}

export function capabilityCoverageForMode(
  cap: CapabilityPortfolioItemDto,
  plateauId: string | null,
  mode: 'current' | 'target' = 'current',
): CapabilityCoverageStatus {
  const count = capabilityApplicationsForMode(cap, plateauId, mode).length
  if (count === 0) return 'WhiteSpot'
  if (count === 1) return 'Covered'
  if (count === 2) return 'Overlap'
  return 'Redundant'
}

export function capabilitySearchText(cap: CapabilityPortfolioItemDto): string {
  return [
    cap.title,
    cap.alias,
    cap.description,
    cap.packagePath,
    cap.ownerDisplayName ?? '',
    cap.parentCapabilityTitle ?? '',
    ...cap.rollupApplications.map((a) => a.title),
    ...cap.valueStreams.map((v) => v.title),
  ]
    .join(' ')
    .toLowerCase()
}

export function matchesCapabilityFilters(
  cap: CapabilityPortfolioItemDto,
  state: PortfolioFilterState,
  ctx: CapabilityFilterContext,
  options: { ignoreMissing?: boolean } = {},
): boolean {
  if (ctx.matchesDepartment && !ctx.matchesDepartment(cap.packageId)) return false
  if (state.q.trim()) {
    const q = state.q.trim().toLowerCase()
    if (!capabilitySearchText(cap).includes(q)) return false
  }
  if (state.capDomain && cap.effectiveDomainRole !== state.capDomain) return false
  if (state.capDiff && cap.differentiation !== state.capDiff) return false
  if (state.capCov && cap.coverageStatus !== state.capCov) return false
  if (state.capDecision && capabilityDecisionInPlateau(cap, ctx.plateauId) !== state.capDecision) return false
  if (!options.ignoreMissing && state.missing && cap.missingFields.length === 0) return false
  return true
}

export function filterCapabilities(
  caps: readonly CapabilityPortfolioItemDto[],
  state: PortfolioFilterState,
  ctx: CapabilityFilterContext,
): CapabilityPortfolioItemDto[] {
  return caps.filter((c) => matchesCapabilityFilters(c, state, ctx))
}

export function countCapabilityNeeds(
  caps: readonly CapabilityPortfolioItemDto[],
  state: PortfolioFilterState,
  ctx: CapabilityFilterContext,
): number {
  return caps.filter((c) => matchesCapabilityFilters(c, state, ctx, { ignoreMissing: true }) && c.missingFields.length > 0)
    .length
}

export interface HeatmapTone {
  bucket: string
  label: string
  bg: string
  border: string
  text: string
  badgeBg?: string
}

export function resolveCapabilityHeatmapTone(
  cap: CapabilityPortfolioItemDto,
  overlay: CapabilityHeatmapOverlay,
  plateauId: string | null,
  coverageMode: 'current' | 'target' = 'current',
  maxCost = 0,
): HeatmapTone {
  if (overlay === 'gap') {
    const imp = cap.strategicImportance
    const cur = cap.currentMaturity
    if (imp == null || cur == null) {
      return { bucket: 'unrated', label: 'Unbewertet', bg: 'var(--bg-surface)', border: 'var(--border)', text: 'var(--text-secondary)' }
    }
    const gap = imp - cur
    if (imp >= 4 && gap >= 1.5) {
      return { bucket: 'critical', label: 'Kritische Lücke', bg: '#fae7e6', border: '#d96b66', text: '#8f2622' }
    }
    if (gap >= 0.8) {
      return { bucket: 'attention', label: 'Ausbaubedarf', bg: '#fff3db', border: '#d89b32', text: '#7d4c0c' }
    }
    return { bucket: 'healthy', label: 'Ausgeglichen', bg: '#e4f2e9', border: '#4b9c6e', text: '#1f5e3b' }
  }

  if (overlay === 'coverage') {
    const cov = capabilityCoverageForMode(cap, plateauId, coverageMode)
    switch (cov) {
      case 'WhiteSpot':
        return { bucket: 'WhiteSpot', label: 'White Spot (0)', bg: '#f1f5f9', border: '#94a3b8', text: '#475569' }
      case 'Covered':
        return { bucket: 'Covered', label: 'Zielkonform (1)', bg: '#e4f2e9', border: '#4b9c6e', text: '#1f5e3b' }
      case 'Overlap':
        return { bucket: 'Overlap', label: 'Prüfen (2)', bg: '#fff3db', border: '#d89b32', text: '#7d4c0c' }
      case 'Redundant':
        return { bucket: 'Redundant', label: 'Redundant (3+)', bg: '#fae7e6', border: '#d96b66', text: '#8f2622' }
    }
  }

  if (overlay === 'cost') {
    const cost = cap.rollupAnnualCost
    if (cap.riskApplicationCount > 0 && (cost ?? 0) > 0) {
      return { bucket: 'highRisk', label: 'Hohe Kosten / Risiko', bg: '#fae7e6', border: '#d96b66', text: '#8f2622' }
    }
    if (cap.riskApplicationCount > 0) {
      return { bucket: 'techRisk', label: 'EoL-/Support-Risiko', bg: '#fff3db', border: '#d89b32', text: '#7d4c0c' }
    }
    if (cost == null || cost <= 0) {
      return { bucket: 'noCost', label: 'Ohne Kostendaten', bg: 'var(--bg-surface)', border: 'var(--border)', text: 'var(--text-secondary)' }
    }
    const ratio = maxCost > 0 ? cost / maxCost : 0
    if (ratio >= 0.65) {
      return { bucket: 'costHigh', label: 'Hoher Kostenblock', bg: '#fde8d7', border: '#d97736', text: '#7c3309' }
    }
    if (ratio >= 0.25) {
      return { bucket: 'costMid', label: 'Mittlerer Kostenblock', bg: '#e5eef9', border: '#5484bd', text: '#244b78' }
    }
    return { bucket: 'costLow', label: 'Geringer Kostenblock', bg: '#e4f2e9', border: '#4b9c6e', text: '#1f5e3b' }
  }

  // overlay === 'sourcing'
  switch (cap.differentiation) {
    case 'Differentiating':
      return { bucket: 'Differentiating', label: 'Differenzierend', bg: '#e8e4fa', border: '#7b61d9', text: '#3d258f' }
    case 'Competitive':
      return { bucket: 'Competitive', label: 'Wettbewerbsfähig', bg: '#e5eef9', border: '#4d82bf', text: '#1f4978' }
    case 'Commodity':
      return { bucket: 'Commodity', label: 'Standard (Commodity)', bg: '#f1f5f9', border: '#94a3b8', text: '#475569' }
    default:
      return { bucket: 'unassigned', label: 'Nicht klassifiziert', bg: 'var(--bg-surface)', border: 'var(--border)', text: 'var(--text-secondary)' }
  }
}

export interface LandscapeMatrixColumn {
  key: string
  label: string
  isUnassigned?: boolean
}

export interface LandscapeMatrixCellApp {
  elementId: string
  title: string
  effectiveRecommendation: PortfolioRecommendation
  lifecycleStatus?: string | null
  deltaState: 'retained' | 'added' | 'removed' | 'normal'
}

export type LandscapeMatrixStateMode = 'current' | 'target' | 'delta'

export function buildLandscapeMatrixColumns(
  caps: readonly CapabilityPortfolioItemDto[],
  axis: CapabilityMatrixAxis,
  plateaus: readonly PlateauOptionDto[],
): LandscapeMatrixColumn[] {
  if (axis === 'plateau') {
    return plateaus.map((p) => ({ key: p.elementId, label: p.title }))
  }

  const map = new Map<string, string>()
  let hasUnassigned = false

  if (axis === 'org') {
    for (const cap of caps) {
      let capHasAny = false
      for (const actor of cap.resourcesAndActors) {
        map.set(actor.title, actor.title)
        capHasAny = true
      }
      for (const app of cap.rollupApplications) {
        if (app.organizationalUnit?.trim()) {
          const ou = app.organizationalUnit.trim()
          map.set(ou, ou)
          capHasAny = true
        }
      }
      if (!capHasAny) hasUnassigned = true
    }
  } else {
    for (const cap of caps) {
      if (cap.valueStreams.length === 0) {
        hasUnassigned = true
      } else {
        for (const vs of cap.valueStreams) {
          map.set(vs.elementId, vs.title)
        }
      }
    }
  }

  const cols: LandscapeMatrixColumn[] = Array.from(map.entries())
    .sort((a, b) => a[1].localeCompare(b[1], 'de'))
    .map(([key, label]) => ({ key, label }))

  if (hasUnassigned) {
    cols.push({ key: '__unassigned__', label: 'Ohne Zuordnung', isUnassigned: true })
  }
  return cols
}

export function buildLandscapeMatrixCellApps(
  cap: CapabilityPortfolioItemDto,
  col: LandscapeMatrixColumn,
  axis: CapabilityMatrixAxis,
  stateMode: LandscapeMatrixStateMode,
  selectedPlateauId: string | null,
): LandscapeMatrixCellApp[] {
  // Check whether this capability belongs to this column (for org / valuestream)
  if (axis === 'org') {
    if (!col.isUnassigned) {
      const actorNames = new Set(cap.resourcesAndActors.map((r) => r.title))
      const matchesActor = actorNames.has(col.key)
      const apps = cap.rollupApplications.filter((a) => {
        if (a.organizationalUnit?.trim() === col.key) return true
        return matchesActor
      })
      return projectCellApps(apps, stateMode, selectedPlateauId)
    } else {
      const hasActor = cap.resourcesAndActors.length > 0
      const apps = cap.rollupApplications.filter((a) => !a.organizationalUnit?.trim() && !hasActor)
      return projectCellApps(apps, stateMode, selectedPlateauId)
    }
  }

  if (axis === 'valuestream') {
    const matchesVs = col.isUnassigned
      ? cap.valueStreams.length === 0
      : cap.valueStreams.some((v) => v.elementId === col.key)
    if (!matchesVs) return []
    return projectCellApps(cap.rollupApplications, stateMode, selectedPlateauId)
  }

  // axis === 'plateau': column key is plateauElementId
  const plateauApps = cap.rollupApplications.filter((a) => {
    const st = a.plateauStatuses.find((p) => p.plateauElementId === col.key)?.targetStatus
    return st === 'InTarget' || st === 'Transition'
  })
  return plateauApps.map((a) => ({
    elementId: a.elementId,
    title: a.title,
    effectiveRecommendation: a.effectiveRecommendation,
    lifecycleStatus: a.lifecycleStatus,
    deltaState: 'normal',
  }))
}

function projectCellApps(
  apps: readonly CapabilityLineageAppRefDto[],
  stateMode: LandscapeMatrixStateMode,
  plateauId: string | null,
): LandscapeMatrixCellApp[] {
  const result: LandscapeMatrixCellApp[] = []
  for (const app of apps) {
    const isCurrentActive = app.lifecycleStatus !== 'Retired' && app.lifecycleStatus !== 'Planned'
    const plateauStatus = plateauId
      ? app.plateauStatuses.find((p) => p.plateauElementId === plateauId)?.targetStatus ?? null
      : null
    const isTarget = plateauId ? plateauStatus === 'InTarget' || plateauStatus === 'Transition' : isCurrentActive

    if (stateMode === 'current') {
      if (app.lifecycleStatus === 'Retired') continue
      result.push({
        elementId: app.elementId,
        title: app.title,
        effectiveRecommendation: app.effectiveRecommendation,
        lifecycleStatus: app.lifecycleStatus,
        deltaState: 'normal',
      })
    } else if (stateMode === 'target') {
      if (!isTarget) continue
      result.push({
        elementId: app.elementId,
        title: app.title,
        effectiveRecommendation: app.effectiveRecommendation,
        lifecycleStatus: app.lifecycleStatus,
        deltaState: 'normal',
      })
    } else {
      // delta
      if (!plateauId) {
        if (app.lifecycleStatus !== 'Retired') {
          result.push({
            elementId: app.elementId,
            title: app.title,
            effectiveRecommendation: app.effectiveRecommendation,
            lifecycleStatus: app.lifecycleStatus,
            deltaState: 'normal',
          })
        }
        continue
      }
      if (isCurrentActive && isTarget) {
        result.push({
          elementId: app.elementId,
          title: app.title,
          effectiveRecommendation: app.effectiveRecommendation,
          lifecycleStatus: app.lifecycleStatus,
          deltaState: 'retained',
        })
      } else if (!isCurrentActive && isTarget) {
        result.push({
          elementId: app.elementId,
          title: app.title,
          effectiveRecommendation: app.effectiveRecommendation,
          lifecycleStatus: app.lifecycleStatus,
          deltaState: 'added',
        })
      } else if (isCurrentActive && plateauStatus === 'OutOfTarget') {
        result.push({
          elementId: app.elementId,
          title: app.title,
          effectiveRecommendation: app.effectiveRecommendation,
          lifecycleStatus: app.lifecycleStatus,
          deltaState: 'removed',
        })
      }
    }
  }
  return result
}

const CAPABILITY_MISSING_LABELS: Record<string, string> = {
  Owner: 'Owner fehlt',
  Description: 'Beschreibung fehlt',
  ModelReview: 'Review fehlt',
  DomainRole: 'Domänengruppe fehlt',
  StrategicImportance: 'Wichtigkeit fehlt',
  Maturity: 'Reifegrad fehlt',
  Uncovered: 'White Spot (keine IT/Prozess-Realisierung)',
}

export function formatCapabilityMissingField(code: string): string {
  return CAPABILITY_MISSING_LABELS[code] ?? code
}

export function exportCapabilitiesAsCsv(
  caps: readonly CapabilityPortfolioItemDto[],
  currencyCode: string,
  projectName: string,
): string {
  const escape = (v: string | number | null | undefined) => {
    const s = v === null || v === undefined ? '' : String(v)
    return /[;"\n\r]/.test(s) ? `"${s.replace(/"/g, '""')}"` : s
  }
  const headers = [
    'Ebene',
    'Titel',
    'Alias',
    'Übergeordnete Capability',
    'Domänengruppe',
    'Differenzierung',
    'Pace Layer',
    'Sourcing',
    'Wichtigkeit (1-5)',
    'Reifegrad Ist',
    'Reifegrad Soll',
    'Reifegrad-Lücke',
    'Technologie-Gesundheit',
    'IT-Abdeckung',
    'Aktive Applikationen',
    `Roll-up Kosten (${currencyCode})`,
    'Zielbild-Entscheid',
    'Owner',
    'Letztes Review',
    'Pflegebedarf',
  ]
  const rows = caps.map((c) => [
    `L${c.level}`,
    c.title,
    c.alias,
    c.parentCapabilityTitle ?? '',
    c.effectiveDomainRole ? CAPABILITY_DOMAIN_ROLE_LABELS[c.effectiveDomainRole] : '',
    c.differentiation ? CAPABILITY_DIFFERENTIATION_LABELS[c.differentiation] : '',
    c.paceLayer ? CAPABILITY_PACE_LAYER_LABELS[c.paceLayer] : '',
    c.sourcingStrategy ? CAPABILITY_SOURCING_LABELS[c.sourcingStrategy] : '',
    c.strategicImportance ?? '',
    c.currentMaturity !== null && c.currentMaturity !== undefined ? c.currentMaturity.toFixed(2) : '',
    c.targetMaturity !== null && c.targetMaturity !== undefined ? c.targetMaturity.toFixed(2) : '',
    c.maturityGap !== null && c.maturityGap !== undefined ? c.maturityGap.toFixed(2) : '',
    c.effectiveTechnologyMaturity !== null && c.effectiveTechnologyMaturity !== undefined
      ? c.effectiveTechnologyMaturity.toFixed(1)
      : '',
    CAPABILITY_COVERAGE_LABELS[c.coverageStatus],
    c.activeApplicationCount,
    c.rollupAnnualCost !== null && c.rollupAnnualCost !== undefined ? c.rollupAnnualCost.toFixed(2) : '',
    c.activePlateauDecision ? CAPABILITY_DECISION_LABELS[c.activePlateauDecision] : '',
    c.ownerDisplayName ?? '',
    c.lastReviewedAt ?? '',
    c.missingFields.map(formatCapabilityMissingField).join(', '),
  ])
  const csv = '\uFEFF' + [headers, ...rows].map((r) => r.map(escape).join(';')).join('\r\n')
  const blob = new Blob([csv], { type: 'text/csv;charset=utf-8' })
  const url = URL.createObjectURL(blob)
  const slug = (projectName || 'workspace').toLowerCase().replace(/[^a-z0-9äöü-]+/gi, '-')
  const fileName = `${slug}-capabilities.csv`
  const a = document.createElement('a')
  a.href = url
  a.download = fileName
  a.click()
  URL.revokeObjectURL(url)
  return fileName
}
