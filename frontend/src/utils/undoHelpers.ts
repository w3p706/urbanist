import type {
  AccessType,
  ApplicationPortfolioItemDto,
  BatchUpdateViewLayoutRequest,
  BpmnEventDefinition,
  BpmnLoopCharacteristic,
  CapabilityPortfolioItemDto,
  DataObjectPortfolioItemDto,
  DiagramViewDto,
  ElementTagDto,
  ElementType,
  ModelElementDto,
  ModelRelationshipDto,
  PackageDto,
  PatchCapabilityPortfolioRequest,
  PatchDataGovernanceRequest,
  PatchPortfolioMetadataRequest,
  PatchTechnologyGovernanceRequest,
  ProjectSummaryDto,
  RelationshipType,
  TechnologyPortfolioItemDto,
  ViewStatus,
} from '@/types/models'
import { isMacPlatform } from '@/utils/workspaceAreas'

export function undoShortcutLabel(direction: 'undo' | 'redo', mac = isMacPlatform()): string {
  if (mac) {
    return direction === 'undo' ? '⌘Z' : '⌘⇧Z'
  }
  return direction === 'undo' ? 'Strg+Z' : 'Strg+Y'
}

export function captureViewLayoutSnapshot(view: DiagramViewDto): BatchUpdateViewLayoutRequest {
  return {
    nodes: view.nodes.map((n) => ({
      nodeId: n.id,
      x: Math.round(n.x),
      y: Math.round(n.y),
      width: Math.round(n.width),
      height: Math.round(n.height),
    })),
    edges: view.edges.map((e) => ({
      edgeId: e.id,
      sourceHandle: e.sourceHandle ?? null,
      targetHandle: e.targetHandle ?? null,
      waypoints: (e.waypoints ?? []).map((wp) => ({
        x: Math.round(wp.x),
        y: Math.round(wp.y),
      })),
    })),
  }
}

export function areViewLayoutsEqual(
  a: BatchUpdateViewLayoutRequest,
  b: BatchUpdateViewLayoutRequest,
): boolean {
  if (a.nodes.length !== b.nodes.length || a.edges.length !== b.edges.length) return false

  const bNodes = new Map(b.nodes.map((n) => [n.nodeId, n]))
  for (const na of a.nodes) {
    const nb = bNodes.get(na.nodeId)
    if (!nb) return false
    if (
      Math.round(na.x) !== Math.round(nb.x) ||
      Math.round(na.y) !== Math.round(nb.y) ||
      Math.round(na.width ?? 0) !== Math.round(nb.width ?? 0) ||
      Math.round(na.height ?? 0) !== Math.round(nb.height ?? 0)
    ) {
      return false
    }
  }

  const bEdges = new Map(b.edges.map((e) => [e.edgeId, e]))
  for (const ea of a.edges) {
    const eb = bEdges.get(ea.edgeId)
    if (!eb) return false
    if ((ea.sourceHandle ?? null) !== (eb.sourceHandle ?? null)) return false
    if ((ea.targetHandle ?? null) !== (eb.targetHandle ?? null)) return false
    const wpa = ea.waypoints ?? []
    const wpb = eb.waypoints ?? []
    if (wpa.length !== wpb.length) return false
    for (let i = 0; i < wpa.length; i++) {
      if (Math.round(wpa[i].x) !== Math.round(wpb[i].x) || Math.round(wpa[i].y) !== Math.round(wpb[i].y)) {
        return false
      }
    }
  }

  return true
}

export interface UpdateElementPayload {
  title?: string
  alias?: string
  description?: string
  notes?: string
  externalUrl?: string | null
  packageId?: string
  elementType?: ElementType
  tags?: ElementTagDto[]
  stereotype?: string | null
  attributes?: string[]
  operations?: string[]
  bpmnEventDefinition?: BpmnEventDefinition | null
  bpmnIsInterrupting?: boolean | null
  bpmnLoopCharacteristic?: BpmnLoopCharacteristic | null
  bpmnIsForCompensation?: boolean | null
  bpmnIsAdHoc?: boolean | null
  bpmnIsExpanded?: boolean | null
  bpmnIsCollection?: boolean | null
  bpmnDataState?: string | null
  ownerUserId?: string | null
}

function sameStringArray(a: readonly string[] | undefined, b: readonly string[] | undefined): boolean {
  const la = a ?? []
  const lb = b ?? []
  if (la.length !== lb.length) return false
  for (let i = 0; i < la.length; i++) {
    if (la[i] !== lb[i]) return false
  }
  return true
}

function sameTags(a: readonly ElementTagDto[] | undefined, b: readonly ElementTagDto[] | undefined): boolean {
  const ta = a ?? []
  const tb = b ?? []
  if (ta.length !== tb.length) return false
  for (let i = 0; i < ta.length; i++) {
    if (ta[i].key !== tb[i].key || ta[i].value !== tb[i].value) return false
  }
  return true
}

export function buildElementInversePatch(
  prev: ModelElementDto,
  patch: UpdateElementPayload,
): UpdateElementPayload | null {
  const inverse: UpdateElementPayload = {}
  let changed = false

  if ('title' in patch && patch.title !== undefined) {
    inverse.title = prev.title
    if (patch.title.trim() !== prev.title) changed = true
  }
  if ('alias' in patch && patch.alias !== undefined) {
    inverse.alias = prev.alias ?? ''
    if (patch.alias !== (prev.alias ?? '')) changed = true
  }
  if ('description' in patch && patch.description !== undefined) {
    inverse.description = prev.description ?? ''
    if (patch.description !== (prev.description ?? '')) changed = true
  }
  if ('notes' in patch && patch.notes !== undefined) {
    inverse.notes = prev.notes ?? ''
    if (patch.notes !== (prev.notes ?? '')) changed = true
  }
  if ('externalUrl' in patch) {
    inverse.externalUrl = prev.externalUrl ?? null
    if ((patch.externalUrl ?? null) !== (prev.externalUrl ?? null)) changed = true
  }
  if ('packageId' in patch && patch.packageId !== undefined) {
    inverse.packageId = prev.packageId
    if (patch.packageId !== prev.packageId) changed = true
  }
  const typeChanged = 'elementType' in patch && patch.elementType !== undefined && patch.elementType !== prev.elementType
  if ('elementType' in patch && patch.elementType !== undefined) {
    inverse.elementType = prev.elementType
    if (typeChanged) changed = true
  }
  if ('tags' in patch && patch.tags !== undefined) {
    inverse.tags = (prev.tags ?? []).map((t) => ({ key: t.key, value: t.value }))
    if (!sameTags(patch.tags, prev.tags)) changed = true
  }
  if ('stereotype' in patch) {
    inverse.stereotype = prev.stereotype ?? null
    if ((patch.stereotype ?? null) !== (prev.stereotype ?? null)) changed = true
  }
  if ('attributes' in patch && patch.attributes !== undefined) {
    inverse.attributes = [...(prev.attributes ?? [])]
    if (!sameStringArray(patch.attributes, prev.attributes)) changed = true
  }
  if ('operations' in patch && patch.operations !== undefined) {
    inverse.operations = [...(prev.operations ?? [])]
    if (!sameStringArray(patch.operations, prev.operations)) changed = true
  }
  if ('bpmnEventDefinition' in patch || typeChanged) {
    inverse.bpmnEventDefinition = prev.bpmnEventDefinition ?? null
    if ('bpmnEventDefinition' in patch && (patch.bpmnEventDefinition ?? null) !== (prev.bpmnEventDefinition ?? null)) {
      changed = true
    }
  }
  if ('bpmnIsInterrupting' in patch || typeChanged) {
    inverse.bpmnIsInterrupting = prev.bpmnIsInterrupting ?? null
    if ('bpmnIsInterrupting' in patch && (patch.bpmnIsInterrupting ?? null) !== (prev.bpmnIsInterrupting ?? null)) {
      changed = true
    }
  }
  if ('bpmnLoopCharacteristic' in patch || typeChanged) {
    inverse.bpmnLoopCharacteristic = prev.bpmnLoopCharacteristic ?? null
    if (
      'bpmnLoopCharacteristic' in patch &&
      (patch.bpmnLoopCharacteristic ?? null) !== (prev.bpmnLoopCharacteristic ?? null)
    ) {
      changed = true
    }
  }
  if ('bpmnIsForCompensation' in patch || typeChanged) {
    inverse.bpmnIsForCompensation = prev.bpmnIsForCompensation ?? null
    if (
      'bpmnIsForCompensation' in patch &&
      (patch.bpmnIsForCompensation ?? null) !== (prev.bpmnIsForCompensation ?? null)
    ) {
      changed = true
    }
  }
  if ('bpmnIsAdHoc' in patch || typeChanged) {
    inverse.bpmnIsAdHoc = prev.bpmnIsAdHoc ?? null
    if ('bpmnIsAdHoc' in patch && (patch.bpmnIsAdHoc ?? null) !== (prev.bpmnIsAdHoc ?? null)) changed = true
  }
  if ('bpmnIsExpanded' in patch || typeChanged) {
    inverse.bpmnIsExpanded = prev.bpmnIsExpanded ?? null
    if ('bpmnIsExpanded' in patch && (patch.bpmnIsExpanded ?? null) !== (prev.bpmnIsExpanded ?? null)) changed = true
  }
  if ('bpmnIsCollection' in patch || typeChanged) {
    inverse.bpmnIsCollection = prev.bpmnIsCollection ?? null
    if ('bpmnIsCollection' in patch && (patch.bpmnIsCollection ?? null) !== (prev.bpmnIsCollection ?? null)) {
      changed = true
    }
  }
  if ('bpmnDataState' in patch || typeChanged) {
    inverse.bpmnDataState = prev.bpmnDataState ?? null
    if ('bpmnDataState' in patch && (patch.bpmnDataState ?? null) !== (prev.bpmnDataState ?? null)) changed = true
  }
  if ('ownerUserId' in patch || typeChanged) {
    inverse.ownerUserId = prev.ownerUserId ?? null
    if ('ownerUserId' in patch && (patch.ownerUserId ?? null) !== (prev.ownerUserId ?? null)) changed = true
  }

  return changed ? inverse : null
}

export interface UpdateRelationshipPayload {
  relationshipType?: RelationshipType
  name?: string
  description?: string
  accessType?: AccessType | null
  influenceModifier?: string | null
  isDirected?: boolean | null
  sourceMultiplicity?: string | null
  targetMultiplicity?: string | null
  sourceRole?: string | null
  targetRole?: string | null
  stereotype?: string | null
  isDefaultFlow?: boolean | null
  conditionExpression?: string | null
  crudFlags?: string | null
  isSystemOfRecord?: boolean | null
  exchangedObjectIds?: string[] | null
}

export function buildRelationshipInversePatch(
  prev: ModelRelationshipDto,
  patch: UpdateRelationshipPayload,
): UpdateRelationshipPayload | null {
  const inverse: UpdateRelationshipPayload = {}
  let changed = false

  if ('relationshipType' in patch && patch.relationshipType !== undefined) {
    inverse.relationshipType = prev.relationshipType
    if (patch.relationshipType !== prev.relationshipType) changed = true
  }
  if ('name' in patch && patch.name !== undefined) {
    inverse.name = prev.name ?? ''
    if (patch.name !== (prev.name ?? '')) changed = true
  }
  if ('description' in patch && patch.description !== undefined) {
    inverse.description = prev.description ?? ''
    if (patch.description !== (prev.description ?? '')) changed = true
  }
  if ('accessType' in patch) {
    inverse.accessType = prev.accessType ?? null
    if ((patch.accessType ?? null) !== (prev.accessType ?? null)) changed = true
  }
  if ('influenceModifier' in patch) {
    inverse.influenceModifier = prev.influenceModifier ?? null
    if ((patch.influenceModifier ?? null) !== (prev.influenceModifier ?? null)) changed = true
  }
  if ('isDirected' in patch) {
    inverse.isDirected = prev.isDirected ?? null
    if ((patch.isDirected ?? null) !== (prev.isDirected ?? null)) changed = true
  }
  if ('sourceMultiplicity' in patch) {
    inverse.sourceMultiplicity = prev.sourceMultiplicity ?? null
    if ((patch.sourceMultiplicity ?? null) !== (prev.sourceMultiplicity ?? null)) changed = true
  }
  if ('targetMultiplicity' in patch) {
    inverse.targetMultiplicity = prev.targetMultiplicity ?? null
    if ((patch.targetMultiplicity ?? null) !== (prev.targetMultiplicity ?? null)) changed = true
  }
  if ('sourceRole' in patch) {
    inverse.sourceRole = prev.sourceRole ?? null
    if ((patch.sourceRole ?? null) !== (prev.sourceRole ?? null)) changed = true
  }
  if ('targetRole' in patch) {
    inverse.targetRole = prev.targetRole ?? null
    if ((patch.targetRole ?? null) !== (prev.targetRole ?? null)) changed = true
  }
  if ('stereotype' in patch) {
    inverse.stereotype = prev.stereotype ?? null
    if ((patch.stereotype ?? null) !== (prev.stereotype ?? null)) changed = true
  }
  if ('isDefaultFlow' in patch) {
    inverse.isDefaultFlow = prev.isDefaultFlow ?? null
    if ((patch.isDefaultFlow ?? null) !== (prev.isDefaultFlow ?? null)) changed = true
  }
  if ('conditionExpression' in patch) {
    inverse.conditionExpression = prev.conditionExpression ?? null
    if ((patch.conditionExpression ?? null) !== (prev.conditionExpression ?? null)) changed = true
  }
  if ('crudFlags' in patch) {
    inverse.crudFlags = prev.crudFlags ?? null
    if ((patch.crudFlags ?? null) !== (prev.crudFlags ?? null)) changed = true
  }
  if ('isSystemOfRecord' in patch) {
    inverse.isSystemOfRecord = prev.isSystemOfRecord ?? false
    if (Boolean(patch.isSystemOfRecord) !== Boolean(prev.isSystemOfRecord)) changed = true
  }
  const prevExchanged = prev.exchangedObjectIds ?? []
  const typeChangedFromFlow =
    'relationshipType' in patch &&
    patch.relationshipType !== undefined &&
    patch.relationshipType !== 'Flow' &&
    prev.relationshipType === 'Flow' &&
    prevExchanged.length > 0
  if ('exchangedObjectIds' in patch || typeChangedFromFlow) {
    if (prev.relationshipType === 'Flow') {
      inverse.exchangedObjectIds = [...prevExchanged]
    } else if ('exchangedObjectIds' in patch) {
      inverse.exchangedObjectIds = []
    }
    const nextExchanged = patch.exchangedObjectIds ?? []
    if (typeChangedFromFlow || ('exchangedObjectIds' in patch && !sameStringArray(nextExchanged, prevExchanged))) {
      changed = true
    }
  }

  return changed ? inverse : null
}

export interface UpdateViewPayload {
  name?: string
  description?: string
  packageId?: string
  sortOrder?: number
  status?: ViewStatus
  isLocked?: boolean
  ownerUserId?: string | null
  viewpointId?: string | null
}

export function buildViewInversePatch(
  prev: DiagramViewDto,
  patch: UpdateViewPayload,
): UpdateViewPayload | null {
  const inverse: UpdateViewPayload = {}
  let changed = false

  if ('name' in patch && patch.name !== undefined) {
    inverse.name = prev.name
    if (patch.name.trim() !== prev.name) changed = true
  }
  if ('description' in patch && patch.description !== undefined) {
    inverse.description = prev.description ?? ''
    if (patch.description !== (prev.description ?? '')) changed = true
  }
  if ('packageId' in patch && patch.packageId !== undefined) {
    inverse.packageId = prev.packageId
    if (patch.packageId !== prev.packageId) changed = true
  }
  if ('sortOrder' in patch && patch.sortOrder !== undefined) {
    inverse.sortOrder = prev.sortOrder ?? 0
    if (patch.sortOrder !== (prev.sortOrder ?? 0)) changed = true
  }
  if ('status' in patch && patch.status !== undefined) {
    inverse.status = prev.status ?? 'Draft'
    if (patch.status !== (prev.status ?? 'Draft')) changed = true
  }
  if ('isLocked' in patch && patch.isLocked !== undefined) {
    inverse.isLocked = Boolean(prev.isLocked)
    if (Boolean(patch.isLocked) !== Boolean(prev.isLocked)) changed = true
  }
  if (patch.viewpointId !== undefined) {
    inverse.viewpointId = prev.viewpointId ?? null
    if (patch.viewpointId !== inverse.viewpointId) changed = true
  }
  if ('ownerUserId' in patch) {
    inverse.ownerUserId = prev.ownerUserId ?? null
    if ((patch.ownerUserId ?? null) !== (prev.ownerUserId ?? null)) changed = true
  }

  return changed ? inverse : null
}

export interface UpdatePackagePayload {
  name?: string
  description?: string
  parentPackageId?: string | null
  ownerTeamId?: string | null
}

export function buildPackageInversePatch(
  prev: PackageDto,
  patch: UpdatePackagePayload,
): UpdatePackagePayload | null {
  const inverse: UpdatePackagePayload = {}
  let changed = false

  if ('name' in patch && patch.name !== undefined) {
    inverse.name = prev.name
    if (patch.name.trim() !== prev.name) changed = true
  }
  if ('description' in patch && patch.description !== undefined) {
    inverse.description = prev.description ?? ''
    if (patch.description !== (prev.description ?? '')) changed = true
  }
  if ('parentPackageId' in patch) {
    inverse.parentPackageId = prev.parentPackageId ?? null
    if ((patch.parentPackageId ?? null) !== (prev.parentPackageId ?? null)) changed = true
  }
  if ('ownerTeamId' in patch) {
    inverse.ownerTeamId = prev.ownerTeamId ?? null
    if ((patch.ownerTeamId ?? null) !== (prev.ownerTeamId ?? null)) changed = true
  }

  return changed ? inverse : null
}

export interface UpdateProjectPayload {
  name?: string
  description?: string
  defaultViewId?: string | null
}

export function buildProjectInversePatch(
  prev: ProjectSummaryDto,
  patch: UpdateProjectPayload,
): UpdateProjectPayload | null {
  const inverse: UpdateProjectPayload = {}
  let changed = false

  if ('name' in patch && patch.name !== undefined) {
    inverse.name = prev.name
    if (patch.name.trim() !== prev.name) changed = true
  }
  if ('description' in patch && patch.description !== undefined) {
    inverse.description = prev.description ?? ''
    if (patch.description !== (prev.description ?? '')) changed = true
  }
  if ('defaultViewId' in patch) {
    inverse.defaultViewId = prev.defaultViewId ?? null
    if ((patch.defaultViewId ?? null) !== (prev.defaultViewId ?? null)) changed = true
  }

  return changed ? inverse : null
}

export function buildPortfolioMetadataInversePatch(
  prev: ApplicationPortfolioItemDto | null,
  prevEl: ModelElementDto | undefined,
  patch: PatchPortfolioMetadataRequest,
): PatchPortfolioMetadataRequest | null {
  const inverse: PatchPortfolioMetadataRequest = {}
  let changed = false

  if ('annualOperatingCost' in patch) {
    const oldVal = prev?.annualOperatingCost ?? null
    inverse.annualOperatingCost = oldVal
    if ((patch.annualOperatingCost ?? null) !== oldVal) changed = true
  }
  if ('businessCriticality' in patch) {
    const oldVal = prev?.businessCriticality ?? null
    inverse.businessCriticality = oldVal
    if ((patch.businessCriticality ?? null) !== oldVal) changed = true
  }
  if ('lifecycleStatus' in patch) {
    const oldVal = prev?.lifecycleStatus ?? null
    inverse.lifecycleStatus = oldVal
    if ((patch.lifecycleStatus ?? null) !== oldVal) changed = true
  }
  if ('organizationalUnit' in patch && patch.organizationalUnit !== undefined) {
    const oldVal = prev?.organizationalUnit ?? ''
    inverse.organizationalUnit = oldVal
    if (patch.organizationalUnit.trim() !== oldVal) changed = true
  }
  if ('applicationCategory' in patch && patch.applicationCategory !== undefined) {
    const oldVal = prev?.applicationCategory ?? ''
    inverse.applicationCategory = oldVal
    if (patch.applicationCategory.trim() !== oldVal) changed = true
  }
  if ('ownerUserId' in patch) {
    const oldVal = prev?.ownerUserId ?? prevEl?.ownerUserId ?? null
    inverse.ownerUserId = oldVal
    if ((patch.ownerUserId ?? null) !== oldVal) changed = true
  } else if ('owner' in patch && patch.owner !== undefined) {
    const oldVal = prev?.owner ?? ''
    inverse.owner = oldVal
    if (patch.owner.trim() !== oldVal) changed = true
  }
  if ('endOfLifeDate' in patch) {
    const oldVal = prev?.endOfLifeDate ?? null
    inverse.endOfLifeDate = oldVal
    if ((patch.endOfLifeDate ?? null) !== oldVal) changed = true
  }
  if ('actualIntroductionDate' in patch) {
    const oldVal = prev?.actualIntroductionDate ?? null
    inverse.actualIntroductionDate = oldVal
    if ((patch.actualIntroductionDate ?? null) !== oldVal) changed = true
  }
  if ('actualRetirementDate' in patch) {
    const oldVal = prev?.actualRetirementDate ?? null
    inverse.actualRetirementDate = oldVal
    if ((patch.actualRetirementDate ?? null) !== oldVal) changed = true
  }
  if ('plannedIntroductionStartDate' in patch) {
    const oldVal = prev?.plannedIntroductionStartDate ?? null
    inverse.plannedIntroductionStartDate = oldVal
    if ((patch.plannedIntroductionStartDate ?? null) !== oldVal) changed = true
  }
  if ('plannedGoLiveDate' in patch) {
    const oldVal = prev?.plannedGoLiveDate ?? null
    inverse.plannedGoLiveDate = oldVal
    if ((patch.plannedGoLiveDate ?? null) !== oldVal) changed = true
  }
  if ('plannedPhaseOutStartDate' in patch) {
    const oldVal = prev?.plannedPhaseOutStartDate ?? null
    inverse.plannedPhaseOutStartDate = oldVal
    if ((patch.plannedPhaseOutStartDate ?? null) !== oldVal) changed = true
  }
  if ('plannedRetirementDate' in patch) {
    const oldVal = prev?.plannedRetirementDate ?? null
    inverse.plannedRetirementDate = oldVal
    if ((patch.plannedRetirementDate ?? null) !== oldVal) changed = true
  }
  if ('retiredWithoutSuccessor' in patch) {
    const oldVal = Boolean(prev?.retiredWithoutSuccessor)
    inverse.retiredWithoutSuccessor = oldVal
    if (Boolean(patch.retiredWithoutSuccessor) !== oldVal) changed = true
  }

  if (!changed) return null
  inverse.justification = 'Rückgängig gemacht'
  return inverse
}

export function buildTechnologyGovernanceInversePatch(
  prevTech: TechnologyPortfolioItemDto | null,
  prevEl: ModelElementDto | undefined,
  patch: PatchTechnologyGovernanceRequest,
): PatchTechnologyGovernanceRequest | null {
  const inverse: PatchTechnologyGovernanceRequest = {}
  let changed = false

  if ('vendorSupportEndDate' in patch) {
    const oldVal = prevTech?.vendorSupportEndDate ?? prevEl?.vendorSupportEndDate ?? null
    inverse.vendorSupportEndDate = oldVal
    if ((patch.vendorSupportEndDate ?? null) !== oldVal) changed = true
  }
  if ('technologyStandardStatus' in patch) {
    const oldVal = prevTech?.technologyStandardStatus ?? prevEl?.technologyStandardStatus ?? null
    inverse.technologyStandardStatus = oldVal
    if ((patch.technologyStandardStatus ?? null) !== oldVal) changed = true
  }
  if ('technologyAnnualCost' in patch) {
    const oldVal = prevTech?.technologyAnnualCost ?? prevEl?.technologyAnnualCost ?? null
    inverse.technologyAnnualCost = oldVal
    if ((patch.technologyAnnualCost ?? null) !== oldVal) changed = true
  }

  if (!changed) return null
  inverse.justification = 'Rückgängig gemacht'
  return inverse
}

const DATA_GOVERNANCE_KEYS = [
  'granularity',
  'classification',
  'containsPersonalData',
  'isSensitive',
  'sensitiveCategory',
  'legalBasis',
  'retentionMonths',
  'retentionTrigger',
  'deletionMechanism',
  'residency',
  'confidentiality',
  'integrity',
  'availability',
  'stewardUserId',
  'systemOfRecordElementId',
] as const

/** Inverse of a data-governance PATCH: restores each touched field to its previous value (null = clear). */
export function buildDataGovernanceInversePatch(
  prevItem: DataObjectPortfolioItemDto | null,
  prevEl: ModelElementDto | undefined,
  patch: PatchDataGovernanceRequest,
): PatchDataGovernanceRequest | null {
  const inverse: Record<string, unknown> = {}
  let changed = false
  for (const key of DATA_GOVERNANCE_KEYS) {
    if (!(key in patch)) continue
    const oldVal = prevItem?.[key] ?? prevEl?.dataGovernance?.[key] ?? null
    inverse[key] = oldVal
    if (((patch[key] as unknown) ?? null) !== oldVal) changed = true
  }
  if (!changed) return null
  inverse.justification = 'Rückgängig gemacht'
  return inverse as PatchDataGovernanceRequest
}

export function buildCapabilityPortfolioInversePatch(
  prevCap: CapabilityPortfolioItemDto | null,
  prevEl: ModelElementDto | undefined,
  patch: PatchCapabilityPortfolioRequest,
): PatchCapabilityPortfolioRequest | null {
  const inverse: PatchCapabilityPortfolioRequest = {}
  let changed = false

  const checkField = <K extends keyof PatchCapabilityPortfolioRequest & keyof CapabilityPortfolioItemDto>(
    key: K,
    fallback: PatchCapabilityPortfolioRequest[K] = null,
  ) => {
    if (key in patch) {
      const oldVal = (prevCap?.[key] ?? fallback) as PatchCapabilityPortfolioRequest[K]
      inverse[key] = oldVal
      if ((patch[key] ?? null) !== (oldVal ?? null)) changed = true
    }
  }

  checkField('domainRole')
  checkField('differentiation')
  checkField('paceLayer')
  checkField('sourcingStrategy')
  checkField('strategicImportance')
  checkField('processMaturity')
  checkField('targetProcessMaturity')
  checkField('dataQualityMaturity')
  checkField('targetDataQualityMaturity')
  checkField('skillsPeopleMaturity')
  checkField('targetSkillsPeopleMaturity')
  checkField('automationMaturity')
  checkField('targetAutomationMaturity')
  checkField('measurabilityMaturity')
  checkField('targetMeasurabilityMaturity')
  checkField('technologyMaturityOverride')
  checkField('targetTechnologyMaturity')

  if ('ownerUserId' in patch) {
    const oldVal = prevCap?.ownerUserId ?? prevEl?.ownerUserId ?? null
    inverse.ownerUserId = oldVal
    if ((patch.ownerUserId ?? null) !== oldVal) changed = true
  }

  if (!changed) return null
  inverse.justification = 'Rückgängig gemacht'
  return inverse
}
