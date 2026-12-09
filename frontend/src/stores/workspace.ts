import type { ViewpointDto } from '@/types/models'
import { getIncompleteJunctionIds } from '@/utils/junctionRules'
import { defineStore } from 'pinia'
import { computed, reactive, ref, shallowRef, watch } from 'vue'
import { ApiError, api } from '@/services/api'
import { collaborationClient, type CollaborationHandlers, type ConnectionStatus } from '@/services/signalr'
import { useAppUpdateStore } from '@/stores/appUpdate'
import { useAuthStore } from '@/stores/auth'
import { useInboxStore } from '@/stores/inbox'
import { useToastStore } from '@/stores/toast'
import { useUndoStore, type UndoEntry } from '@/stores/undo'
import {
  areViewLayoutsEqual,
  buildCapabilityPortfolioInversePatch,
  buildElementInversePatch,
  buildPackageInversePatch,
  buildPortfolioMetadataInversePatch,
  buildProjectInversePatch,
  buildRelationshipInversePatch,
  buildDataGovernanceInversePatch,
  buildTechnologyGovernanceInversePatch,
  buildViewInversePatch,
  captureViewLayoutSnapshot,
} from '@/utils/undoHelpers'
import {
  computeAiDraftLayout,
  computeRowAlignedLayout,
  projectSemanticGridLayout,
} from '@/utils/diagramAutoLayout'
import { canYieldToPaint, shouldDeferViewSwitch, waitForNextPaint } from '@/utils/viewLoading'
import { viewEdgeRoutingCache } from '@/utils/edgeRoutingCache'
import type { SettingsTab } from '@/utils/workspaceAreas'
import { allocateTechnologyCosts } from '@/utils/technologyCostAllocation'
import {
  computeVisiblePackageIds,
  planTreeLevels,
  type ExplorerFilterEnv,
  type ExplorerFilters,
  type TreeLevelPlan,
} from '@/utils/explorerTree'
import {
  calculatePortfolioAssessment,
  computePortfolioSummary,
} from '@/utils/portfolioCalculator'
import {
  ELEMENT_TYPE_META,
  isBpmnElement,
  isCrossNotationRelationship,
  isOwnerRelevantElementType,
  isTechnologyElementType,
  TEAM_ROLE_LABELS,
  type AccessType,
  type AssignableOwnerDto,
  type OwnedEntityItemDto,
  type ProjectOwnershipOverviewDto,
  type AiDiagramDraftResponse,
  type AiLayoutJobStatusResponse,
  type AiLayoutPlanResponse,
  type AiReasoningEffort,
  type ApplicationPortfolioItemDto,
  type ApplyAiDiagramResponse,
  type ApplyAiEdgeRequest,
  type ApplyAiNodeRequest,
  type BpmnEventDefinition,
  type BpmnLoopCharacteristic,
  type CapabilityCoverageItemDto,
  type CapabilityPortfolioItemDto,
  type CloseApplicationExceptionRequest,
  type CommentDto,
  type CommentTargetType,
  type OwnerCategory,
  type QualityLevel,
  type ConfirmElementReviewRequest,
  type ConsistencyCheckResponseDto,
  type CreateApplicationExceptionRequest,
  type CreateApplicationSuccessionRequest,
  type ApplicationSuccessionDto,
  type DiagramViewDto,
  type EdgeHandleId,
  type EdgeWaypointDto,
  type ElementTagDto,
  type ElementType,
  type ExceptionLinkTargetOptionDto,
  type GenerateAiDiagramRequest,
  type ImpactAnalysisDirection,
  type ImpactAnalysisResponseDto,
  type ImpactSeverity,
  type McpViewExportSnapshotDto,
  type MentionableUserDto,
  type ProjectAccessSnapshotDto,
  type ModelElementDto,
  type ModelElementReviewItemDto,
  type ModelNotation,
  type ModelRelationshipDto,
  type ModelRootDto,
  type PackageDto,
  type PatchApplicationExceptionRequest,
  type PatchApplicationSuccessionRequest,
  type PatchCapabilityPortfolioRequest,
  type PatchElementReviewRequest,
  type PatchPortfolioMetadataRequest,
  type DataAxis,
  type DataObjectPortfolioItemDto,
  type DataPortfolioDto,
  type PatchDataGovernanceRequest,
  type PatchTechnologyGovernanceRequest,
  type PlateauOptionDto,
  type PortfolioAssessmentUpdatedEventDto,
  type PortfolioCapabilityUpdatedEventDto,
  type PortfolioConfigDto,
  type PortfolioConfigUpdatedEventDto,
  type PortfolioElementReviewUpdatedEventDto,
  type PortfolioHistoryChangeType,
  type PortfolioHistoryEntryDto,
  type PortfolioOverviewDto,
  type PortfolioSummaryCountsDto,
  type PortfolioDataUpdatedEventDto,
  type PortfolioTechnologyUpdatedEventDto,
  type PresenceUserDto,
  type SynchronizationPointDto,
  type SynchronizationPointDeletedEventDto,
  type UpsertSynchronizationPointRequest,
  type CreateSynchronizationPointCriterionRequest,
  type PatchSynchronizationPointCriterionRequest,
  type ProjectSharesUpdatedEventDto,
  type ProjectSummaryDto,
  type ProjectTeamOptionDto,
  type ProjectTeamShareDto,
  type ProjectUpdatedEventDto,
  type RelationshipType,
  type SaveInformationFlowViewRequest,
  type SaveInformationFlowViewResponseDto,
  type SetApplicationPlateauStatusRequest,
  type SetCapabilityPlateauDecisionRequest,
  type TechnologyPortfolioItemDto,
  type TreeItemType,
  type TreeReorderedEventDto,
  type UpdateActivePlateauRequest,
  type UpdateApplicationAssessmentRequest,
  type UpdateManualRecommendationRequest,
  type UpdatePortfolioConfigRequest,
  type ViewEdgeDto,
  type ViewNodeDto,
  type ViewStatus,
  type ViewType,
  isDataElementType,
} from '@/types/models'

export interface StagedAiDraftState {
  prompt: string
  reuseOnly: boolean
  reasoningEffort: AiReasoningEffort | null
  draft: AiDiagramDraftResponse
  previousActiveViewId: string | null
  stagedViewId: string
  stagedElements: ModelElementDto[]
  stagedRelationships: ModelRelationshipDto[]
  stagedNodes: ViewNodeDto[]
  stagedEdges: ViewEdgeDto[]
  nodeMetaById: Record<string, { refId: string; isExisting: boolean; matchedBy: string | null }>
  nodeIdByRef: Record<string, string>
  edgeRefById: Record<string, string>
}

export interface EnrichedRelationship {
  relationship: ModelRelationshipDto
  direction: 'outgoing' | 'incoming'
  otherElement: ModelElementDto | undefined
  isCrossNotation: boolean
  otherElementViews: DiagramViewDto[]
}

export interface ImpactOverlayNodeState {
  role: 'root' | 'impacted'
  minHop: number
  derivedRelationship: string
  derivedRelationshipLabel: string
  impactSeverity: ImpactSeverity | 'Root'
}

/** UI state of the studio areas that is kept while switching areas (REQ-IA-03 BN-13). */
export interface AreaState {
  portfolio: {
    /** Last filter state of the lists as URL query (REQ-IA-08 PF-20): restores search and filters when the area is reopened. */
    filterQuery: Record<string, string>
    /** Last visited sub page: the rail link reopens it (BN-13). */
    lastSubpage: 'overview' | 'capabilities' | 'applications' | 'technologies' | 'data'
    /** Scroll position of the lists, restored by "← Liste" (PF-46). */
    listScroll: { applications: number; technologies: number; capabilities: number; overview: number; data: number }
    /** Last opened element per list, marked after coming back from the detail page (PF-46). */
    lastOpenedElementId: string | null
  }
  transformation: {
    /** Last selected tab; the rail link of the area reopens it (REQ-IA-06 TR-02). */
    tab: 'roadmap' | 'target' | 'successions' | 'transitions' | 'exceptions'
    /** Last period, focus and filters as URL query: restored when the area is reopened without parameters. */
    query: Record<string, string>
  }
  quality: {
    /** Last selected tab; the rail link of the area reopens it. */
    tab: 'ownership' | 'consistency' | 'reviews'
    ownership: {
      quickTab: 'mine' | 'unassigned' | 'all'
      /** True once the default tab was chosen from the data (or by the user); keeps a restored choice. */
      quickTabInitialized: boolean
      ownerFilter: 'all' | string
      categoryFilter: 'all' | OwnerCategory
      qualityFilter: 'all' | 'issues' | QualityLevel
      /** `all` or the code of a defect (e.g. `REVIEW_OVERDUE`, `MISSING_OWNER`). */
      issueFilter: 'all' | string
      searchQuery: string
    }
    reviews: { typeFilter: 'all' | string; onlyMissing: boolean; searchQuery: string }
    consistency: { scope: 'project' | 'activeView' }
  }
  comments: {
    scope: 'activeView' | 'project' | null
    type: 'all' | CommentTargetType
    status: 'open' | 'resolved' | 'all'
    searchQuery: string
  }
  settings: {
    /** Last selected tab; the rail link of the area reopens it (REQ-IA-10 WS-06). */
    tab: SettingsTab
  }
}

export function createAreaState(): AreaState {
  return {
    portfolio: {
      filterQuery: {},
      lastSubpage: 'overview',
      listScroll: { applications: 0, technologies: 0, capabilities: 0, overview: 0, data: 0 },
      lastOpenedElementId: null,
    },
    transformation: { tab: 'roadmap', query: {} },
    quality: {
      tab: 'ownership',
      ownership: {
        quickTab: 'all',
        quickTabInitialized: false,
        ownerFilter: 'all',
        categoryFilter: 'all',
        qualityFilter: 'all',
        issueFilter: 'all',
        searchQuery: '',
      },
      reviews: { typeFilter: 'all', onlyMissing: false, searchQuery: '' },
      consistency: { scope: 'project' },
    },
    comments: { scope: null, type: 'all', status: 'open', searchQuery: '' },
    settings: { tab: 'general' },
  }
}

function collectDependents<T extends { id: string }>(
  entries: T[], roots: string[], endpoint: (entry: T) => string | null | undefined,
): T[] {
  const byId = new Map(entries.map((entry) => [entry.id, entry]))
  const children = new Map<string, T[]>()
  for (const entry of entries) {
    const parentId = endpoint(entry)
    if (!parentId) continue
    const dependents = children.get(parentId)
    if (dependents) dependents.push(entry)
    else children.set(parentId, [entry])
  }
  const ids = new Set(roots)
  for (const id of ids) {
    for (const dependent of children.get(id) ?? []) ids.add(dependent.id)
  }
  const ordered: T[] = []
  const added = new Set<string>()
  function add(id: string) {
    const entry = byId.get(id)
    if (!entry || added.has(id)) return
    added.add(id)
    const parent = endpoint(entry)
    if (parent && ids.has(parent)) add(parent)
    ordered.push(entry)
  }
  for (const id of ids) add(id)
  return ordered
}

function dependentViewEdges(view: DiagramViewDto, roots: string[]): ViewEdgeDto[] {
  return collectDependents(view.edges, roots, (edge) => edge.sourceEdgeId ?? edge.targetEdgeId)
}

function hasNodeEndpoints(edge: ViewEdgeDto): edge is ViewEdgeDto & { sourceNodeId: string; targetNodeId: string } {
  return edge.sourceNodeId !== null && edge.targetNodeId !== null
}

export const useWorkspaceStore = defineStore('workspace', () => {
  const undo = useUndoStore()
  const project = ref<ProjectSummaryDto | null>(null)
  const modelRoots = ref<ModelRootDto[]>([])
  const packages = ref<PackageDto[]>([])
  const elements = ref<ModelElementDto[]>([])
  const relationships = ref<ModelRelationshipDto[]>([])
  const views = ref<DiagramViewDto[]>([])
  const viewpoints = ref<ViewpointDto[]>([])
  const viewpointTenantId = ref<string | null>(null)
  const canManageViewpoints = ref(false)
  const comments = ref<CommentDto[]>([])
  const mentionableUsers = ref<MentionableUserDto[]>([])
  const teamShares = ref<ProjectTeamShareDto[]>([])
  const participatingTeams = ref<ProjectTeamOptionDto[]>([])
  /** Active project members eligible as personal owners (only loaded for Editors). */
  const assignableOwners = ref<AssignableOwnerDto[]>([])
  /** Synchronization points documented on ArchiMate Implementation Events (all roles). */
  const synchronizationPoints = ref<SynchronizationPointDto[]>([])
  /** Explorer filter: only show entities owned by the current user. */
  const ownedByMeFilter = ref(false)
  /** Bumped whenever ownership/quality relevant data changes so the owner cockpit can refresh. */
  const ownershipRevision = ref(0)
  /** Bumped whenever model elements, relationships, portfolio assessments, catalog, or imports change. */
  const informationFlowRevision = ref(0)
  const departmentFilter = ref<string>('all') // 'all' | 'mine' | teamId
  const viewStatusFilter = ref<'all' | ViewStatus>('all')

  // Application Portfolio & Data Stewardship state (synced live via REST + SignalR)
  const portfolioConfig = ref<PortfolioConfigDto | null>(null)
  const portfolioItemsByElementId = ref<Record<string, ApplicationPortfolioItemDto>>({})
  const portfolioTechnologiesByElementId = ref<Record<string, TechnologyPortfolioItemDto>>({})
  const portfolioModelReviewsByElementId = ref<Record<string, ModelElementReviewItemDto>>({})
  const portfolioCapabilityCoverage = ref<CapabilityCoverageItemDto[]>([])
  const portfolioCapabilitiesByElementId = ref<Record<string, CapabilityPortfolioItemDto>>({})
  const portfolioLoading = ref(false)
  // Data view (Portfolio › Daten): lazily loaded per axis, refetched debounced on model changes
  const dataPortfolio = ref<DataPortfolioDto | null>(null)
  const dataPortfolioAxis = ref<DataAxis>('applications')
  const dataPortfolioLoading = ref(false)
  const dataPortfolioLoadedProjectId = ref<string | null>(null)
  let dataPortfolioSeq = 0
  let dataPortfolioRefreshTimer: ReturnType<typeof setTimeout> | null = null
  const portfolioLoadedProjectId = ref<string | null>(null)
  const portfolioCanConfigure = computed(() => canManageProject.value)

  const applicationComponents = computed(() =>
    elements.value
      .filter((el) => el.elementType === 'ArchiMate_ApplicationComponent')
      .sort((a, b) => a.title.localeCompare(b.title)),
  )

  const applicationComponentCount = computed(() => applicationComponents.value.length)

  const portfolioPlateaus = computed<PlateauOptionDto[]>(() =>
    elements.value
      .filter((el) => el.elementType === 'ArchiMate_Plateau')
      .map((el) => ({
        elementId: el.id,
        title: el.title,
        packagePath: getPackagePathLabel(el.packageId),
      }))
      .sort((a, b) => a.title.localeCompare(b.title)),
  )

  const portfolioExceptionLinkTargets = computed<ExceptionLinkTargetOptionDto[]>(() =>
    elements.value
      .filter(
        (el) =>
          el.elementType === 'ArchiMate_Constraint' || el.elementType === 'ArchiMate_Assessment',
      )
      .map((el) => ({
        elementId: el.id,
        title: el.title,
        elementType: el.elementType,
        packagePath: getPackagePathLabel(el.packageId),
      }))
      .sort((a, b) => a.title.localeCompare(b.title)),
  )

  function computeApplicationMissingFieldsLocal(
    item: ApplicationPortfolioItemDto,
    activePlateauElementId: string | null | undefined,
    activePlateauTargetStatus: ApplicationPortfolioItemDto['activePlateauTargetStatus'],
    lastReviewedAt: string | null | undefined,
  ): string[] {
    const missing: string[] = []
    if (!item.businessCriticality) missing.push('BusinessCriticality')
    if (!item.lifecycleStatus) missing.push('LifecycleStatus')
    if (!item.owner || !item.owner.trim()) missing.push('Owner')
    if (item.annualOperatingCost === null || item.annualOperatingCost === undefined) {
      missing.push('AnnualOperatingCost')
    }
    if (!item.endOfLifeDate) missing.push('EndOfLifeDate')
    if ((item.capabilities?.length ?? 0) === 0) missing.push('Capability')
    if (activePlateauElementId && !activePlateauTargetStatus) missing.push('TargetStatus')
    if (!lastReviewedAt) missing.push('ModelReview')
    return missing
  }

  function computeTechnologyMissingFieldsLocal(
    vendorSupportEndDate: string | null | undefined,
    technologyStandardStatus: string | null | undefined,
    lastReviewedAt: string | null | undefined,
  ): string[] {
    const missing: string[] = []
    if (!vendorSupportEndDate) missing.push('VendorSupportEndDate')
    if (!technologyStandardStatus) missing.push('TechnologyStandardStatus')
    if (!lastReviewedAt) missing.push('ModelReview')
    return missing
  }

  /** Resolves live titles / package paths of both succession endpoints from the loaded model. */
  function resolveSuccessionLive(s: ApplicationSuccessionDto): ApplicationSuccessionDto {
    const pred = elementById.value.get(s.predecessorElementId)
    const succ = elementById.value.get(s.successorElementId)
    return {
      ...s,
      predecessorTitle: pred?.title ?? s.predecessorTitle,
      predecessorPackagePath: pred ? getPackagePathLabel(pred.packageId) || s.predecessorPackagePath : s.predecessorPackagePath,
      successorTitle: succ?.title ?? s.successorTitle,
      successorPackagePath: succ ? getPackagePathLabel(succ.packageId) || s.successorPackagePath : s.successorPackagePath,
    }
  }

  /**
   * Successions are owned by the predecessor. «Löst ab» (predecessors) is derived reactively from all loaded
   * items' successors so edits at the predecessor show up at the successor without a reload.
   */
  const portfolioPredecessorsBySuccessorId = computed(() => {
    const map = new Map<string, ApplicationSuccessionDto[]>()
    for (const item of Object.values(portfolioItemsByElementId.value)) {
      if (!elementById.value.has(item.elementId)) continue
      for (const s of item.successors ?? []) {
        if (!elementById.value.has(s.successorElementId)) continue
        const list = map.get(s.successorElementId) ?? []
        list.push(resolveSuccessionLive(s))
        map.set(s.successorElementId, list)
      }
    }
    for (const list of map.values()) {
      list.sort((a, b) => a.predecessorTitle.localeCompare(b.predecessorTitle, 'de'))
    }
    return map
  })

  function recomputeItemAgainstConfig(
    item: ApplicationPortfolioItemDto,
    cfg: PortfolioConfigDto | null,
    el?: ModelElementDto,
  ): ApplicationPortfolioItemDto {
    const title = el?.title ?? item.title
    const alias = el?.alias ?? item.alias
    const description = el?.description ?? item.description
    const packageId = el?.packageId ?? item.packageId
    const packagePath = getPackagePathLabel(packageId) || item.packagePath
    const editable = canEditPackage(packageId)
    const lastReviewedAt = el?.lastReviewedAt !== undefined ? el.lastReviewedAt : (item.lastReviewedAt ?? null)
    const lastReviewedByDisplayName =
      el?.lastReviewedByDisplayName !== undefined
        ? el.lastReviewedByDisplayName
        : (item.lastReviewedByDisplayName ?? null)

    const plateauStatuses = (item.plateauStatuses ?? []).map((ps) => {
      const plateauEl = elementById.value.get(ps.plateauElementId)
      return plateauEl ? { ...ps, plateauTitle: plateauEl.title } : { ...ps }
    })
    const activePlateauId = cfg?.activePlateauElementId ?? null
    const activePlateauTargetStatus = activePlateauId
      ? (plateauStatuses.find((ps) => ps.plateauElementId === activePlateauId)?.targetStatus ?? null)
      : null

    const technologies = (item.technologies ?? []).map((tech) => {
      const techEl = elementById.value.get(tech.elementId)
      const storedTech = portfolioTechnologiesByElementId.value[tech.elementId]
      return {
        ...tech,
        title: techEl?.title ?? storedTech?.title ?? tech.title,
        vendorSupportEndDate:
          storedTech?.vendorSupportEndDate !== undefined
            ? storedTech.vendorSupportEndDate
            : techEl?.vendorSupportEndDate !== undefined
              ? techEl.vendorSupportEndDate
              : tech.vendorSupportEndDate ?? null,
        technologyStandardStatus:
          storedTech?.technologyStandardStatus !== undefined
            ? storedTech.technologyStandardStatus
            : techEl?.technologyStandardStatus !== undefined
              ? techEl.technologyStandardStatus
              : tech.technologyStandardStatus ?? null,
      }
    })

    const missingFields = computeApplicationMissingFieldsLocal(
      item,
      activePlateauId,
      activePlateauTargetStatus,
      lastReviewedAt,
    )

    const successors = (item.successors ?? [])
      .filter((s) => elementById.value.has(s.successorElementId))
      .map(resolveSuccessionLive)
    const predecessors = portfolioPredecessorsBySuccessorId.value.get(item.elementId) ?? []

    if (!cfg) {
      return {
        ...item,
        successors,
        predecessors,
        title,
        alias,
        description,
        packageId,
        packagePath,
        canEdit: editable,
        lastReviewedAt,
        lastReviewedByDisplayName,
        activePlateauTargetStatus,
        plateauStatuses,
        technologies,
        missingFields,
      }
    }

    const validIds = new Set(cfg.criteria.map((c) => c.id))
    const filteredScores = item.scores.filter((s) => validIds.has(s.criterionId))
    const calc = calculatePortfolioAssessment(
      cfg.criteria,
      filteredScores,
      cfg.businessThreshold,
      cfg.technicalThreshold,
    )

    const manualRec = item.manualRecommendation ?? null
    const effectiveRec = manualRec ?? calc.autoRecommendation
    let nextReviewDueAt = item.nextReviewDueAt ?? null
    let isReviewDue = item.isReviewDue
    if (cfg.reviewIntervalMonths && cfg.reviewIntervalMonths > 0 && item.lastAssessedAt) {
      const assessed = new Date(item.lastAssessedAt)
      if (!Number.isNaN(assessed.getTime())) {
        const due = new Date(assessed.getTime())
        due.setUTCMonth(due.getUTCMonth() + cfg.reviewIntervalMonths)
        nextReviewDueAt = due.toISOString()
        isReviewDue = Date.now() >= due.getTime()
      }
    } else {
      nextReviewDueAt = null
      isReviewDue = false
    }

    return {
      ...item,
      title,
      alias,
      description,
      packageId,
      packagePath,
      businessScore: calc.businessScore,
      technicalScore: calc.technicalScore,
      ratedBusinessCriteriaCount: calc.ratedBusinessCount,
      totalBusinessCriteriaCount: calc.totalBusinessCount,
      ratedTechnicalCriteriaCount: calc.ratedTechnicalCount,
      totalTechnicalCriteriaCount: calc.totalTechnicalCount,
      autoRecommendation: calc.autoRecommendation,
      effectiveRecommendation: effectiveRec,
      hasManualOverride: manualRec !== null,
      nextReviewDueAt,
      isReviewDue,
      canEdit: editable,
      scores: filteredScores,
      lastReviewedAt,
      lastReviewedByDisplayName,
      activePlateauTargetStatus,
      plateauStatuses,
      technologies,
      missingFields,
      successors,
      predecessors,
    }
  }

  const portfolioItemsBase = computed<ApplicationPortfolioItemDto[]>(() => {
    const cfg = portfolioConfig.value
    const bizTotal = cfg?.criteria.filter((c) => c.dimension === 'Business').length ?? 0
    const techTotal = cfg?.criteria.filter((c) => c.dimension === 'Technical').length ?? 0

    return applicationComponents.value.map((el) => {
      const stored = portfolioItemsByElementId.value[el.id]
      if (stored) {
        return recomputeItemAgainstConfig(stored, cfg, el)
      }
      const fallbackItem: ApplicationPortfolioItemDto = {
        elementId: el.id,
        packageId: el.packageId,
        packagePath: getPackagePathLabel(el.packageId),
        title: el.title,
        alias: el.alias,
        description: el.description,
        businessScore: null,
        technicalScore: null,
        ratedBusinessCriteriaCount: 0,
        totalBusinessCriteriaCount: bizTotal,
        ratedTechnicalCriteriaCount: 0,
        totalTechnicalCriteriaCount: techTotal,
        autoRecommendation: 'Unclassified',
        manualRecommendation: null,
        manualJustification: '',
        manualUpdatedAt: null,
        manualUpdatedByDisplayName: null,
        effectiveRecommendation: 'Unclassified',
        hasManualOverride: false,
        annualOperatingCost: null,
        businessCriticality: null,
        lifecycleStatus: null,
        organizationalUnit: '',
        applicationCategory: '',
        owner: '',
        lastAssessedAt: null,
        lastAssessedByDisplayName: null,
        nextReviewDueAt: null,
        isReviewDue: false,
        canEdit: canEditPackage(el.packageId),
        scores: [],
        endOfLifeDate: null,
        actualIntroductionDate: null,
        actualRetirementDate: null,
        lastReviewedAt: el.lastReviewedAt ?? null,
        lastReviewedByDisplayName: el.lastReviewedByDisplayName ?? null,
        activePlateauTargetStatus: null,
        plateauStatuses: [],
        exceptions: [],
        capabilities: [],
        technologies: [],
        applicationInterfaces: [],
        flows: [],
        missingFields: [],
        plannedIntroductionStartDate: null,
        plannedGoLiveDate: null,
        plannedPhaseOutStartDate: null,
        plannedRetirementDate: null,
        retiredWithoutSuccessor: false,
        successors: [],
        predecessors: portfolioPredecessorsBySuccessorId.value.get(el.id) ?? [],
      }
      fallbackItem.missingFields = computeApplicationMissingFieldsLocal(
        fallbackItem,
        cfg?.activePlateauElementId,
        null,
        el.lastReviewedAt ?? null,
      )
      return fallbackItem
    })
  })

  /** Technology cost per element: portfolio item (PATCH/SignalR) first, then the semantic element. */
  const technologyCostByElementId = computed(() => {
    const map = new Map<string, number | null>()
    for (const el of elements.value) {
      if (!isTechnologyElementType(el.elementType)) continue
      const stored = portfolioTechnologiesByElementId.value[el.id]
      map.set(
        el.id,
        stored?.technologyAnnualCost !== undefined
          ? stored.technologyAnnualCost
          : (el.technologyAnnualCost ?? null),
      )
    }
    return map
  })

  const technologyCostAllocation = computed(() =>
    allocateTechnologyCosts(portfolioItemsBase.value, technologyCostByElementId.value),
  )

  /** Application portfolio items incl. live technology cost allocation («Eigene», «Anteilige», «Total»). */
  const portfolioItems = computed<ApplicationPortfolioItemDto[]>(() =>
    portfolioItemsBase.value.map((item) => {
      const alloc = technologyCostAllocation.value.byApp.get(item.elementId)
      return alloc
        ? {
            ...item,
            allocatedTechnologyCost: alloc.allocatedTechnologyCost,
            totalAnnualCost: alloc.totalAnnualCost,
            technologyCostShares: alloc.technologyCostShares,
            technologies: (item.technologies ?? []).map((t) => ({
              ...t,
              technologyAnnualCost: technologyCostByElementId.value.get(t.elementId) ?? null,
            })),
          }
        : item
    }),
  )

  const portfolioItemByElementId = computed(() => {
    const map = new Map<string, ApplicationPortfolioItemDto>()
    for (const item of portfolioItems.value) {
      map.set(item.elementId, item)
    }
    return map
  })

  const portfolioTechnologies = computed<TechnologyPortfolioItemDto[]>(() => {
    return elements.value
      .filter((el) => isTechnologyElementType(el.elementType))
      .map((el) => {
        const stored = portfolioTechnologiesByElementId.value[el.id]
        const vendorSupportEndDate =
          stored?.vendorSupportEndDate !== undefined
            ? stored.vendorSupportEndDate
            : (el.vendorSupportEndDate ?? null)
        const technologyStandardStatus =
          stored?.technologyStandardStatus !== undefined
            ? stored.technologyStandardStatus
            : (el.technologyStandardStatus ?? null)
        const lastReviewedAt =
          el.lastReviewedAt !== undefined
            ? el.lastReviewedAt
            : (stored?.lastReviewedAt ?? null)
        const lastReviewedByDisplayName =
          el.lastReviewedByDisplayName !== undefined
            ? el.lastReviewedByDisplayName
            : (stored?.lastReviewedByDisplayName ?? null)

        return {
          ...(stored ?? {}),
          elementId: el.id,
          packageId: el.packageId,
          packagePath: getPackagePathLabel(el.packageId) || stored?.packagePath || '',
          elementType: el.elementType,
          title: el.title,
          alias: el.alias,
          description: el.description,
          vendorSupportEndDate,
          technologyStandardStatus,
          technologyAnnualCost: technologyCostByElementId.value.get(el.id) ?? null,
          costSharingApplications: technologyCostAllocation.value.sharingByTech.get(el.id) ?? 0,
          lastReviewedAt,
          lastReviewedByDisplayName,
          updatedAt: el.updatedAt,
          canEdit: canEditPackage(el.packageId),
          linkedApplications: stored?.linkedApplications ?? [],
          missingFields: computeTechnologyMissingFieldsLocal(
            vendorSupportEndDate,
            technologyStandardStatus,
            lastReviewedAt,
          ),
        }
      })
      .sort((a, b) => a.title.localeCompare(b.title))
  })

  const portfolioTechnologyByElementId = computed(() => {
    const map = new Map<string, TechnologyPortfolioItemDto>()
    for (const item of portfolioTechnologies.value) {
      map.set(item.elementId, item)
    }
    return map
  })

  const portfolioModelReviews = computed<ModelElementReviewItemDto[]>(() => {
    return elements.value
      .map((el) => {
        const stored = portfolioModelReviewsByElementId.value[el.id]
        const lastReviewedAt =
          el.lastReviewedAt !== undefined
            ? el.lastReviewedAt
            : (stored?.lastReviewedAt ?? null)
        const lastReviewedByDisplayName =
          el.lastReviewedByDisplayName !== undefined
            ? el.lastReviewedByDisplayName
            : (stored?.lastReviewedByDisplayName ?? null)
        return {
          ...(stored ?? {}),
          elementId: el.id,
          packageId: el.packageId,
          packagePath: getPackagePathLabel(el.packageId) || stored?.packagePath || '',
          elementType: el.elementType,
          title: el.title,
          alias: el.alias,
          lastReviewedAt,
          lastReviewedByDisplayName,
          updatedAt: el.updatedAt,
          canEdit: canEditPackage(el.packageId),
        }
      })
      .sort((a, b) => a.title.localeCompare(b.title))
  })

  const portfolioCapabilities = computed<CapabilityPortfolioItemDto[]>(() => {
    const cfg = portfolioConfig.value
    const activePlateauId = cfg?.activePlateauElementId ?? null
    return Object.values(portfolioCapabilitiesByElementId.value)
      .map((item) => {
        if (!cfg) return item
        const decision = activePlateauId
          ? item.plateauDecisions?.find((d) => d.plateauElementId === activePlateauId)?.decision ?? null
          : null
        if (decision === (item.activePlateauDecision ?? null)) return item
        return { ...item, activePlateauDecision: decision }
      })
      .sort((a, b) => a.title.localeCompare(b.title))
  })

  const portfolioCapabilityByElementId = computed(() => {
    const map = new Map<string, CapabilityPortfolioItemDto>()
    for (const item of portfolioCapabilities.value) {
      map.set(item.elementId, item)
    }
    return map
  })

  function getCapabilityItemForElement(elementId: string | null | undefined): CapabilityPortfolioItemDto | null {
    if (!elementId) return null
    return portfolioCapabilityByElementId.value.get(elementId) ?? null
  }

  const portfolioSummary = computed<PortfolioSummaryCountsDto>(() =>
    computePortfolioSummary(
      portfolioItems.value,
      portfolioTechnologies.value,
      portfolioModelReviews.value,
      portfolioCapabilities.value,
    ),
  )

  function getPortfolioItemForElement(elementId: string | null | undefined): ApplicationPortfolioItemDto | null {
    if (!elementId) return null
    return portfolioItemByElementId.value.get(elementId) ?? null
  }

  function getTechnologyItemForElement(elementId: string | null | undefined): TechnologyPortfolioItemDto | null {
    if (!elementId) return null
    return portfolioTechnologyByElementId.value.get(elementId) ?? null
  }

  function applyPortfolioOverview(overview: PortfolioOverviewDto) {
    portfolioConfig.value = {
      ...overview.config,
      visibleProperties: [...overview.config.visibleProperties],
      criteria: overview.config.criteria.map((c) => ({ ...c })),
    }
    const nextMap: Record<string, ApplicationPortfolioItemDto> = {}
    for (const item of overview.items) {
      nextMap[item.elementId] = {
        ...item,
        scores: item.scores.map((s) => ({ ...s })),
        plateauStatuses: (item.plateauStatuses ?? []).map((p) => ({ ...p })),
        exceptions: (item.exceptions ?? []).map((e) => ({ ...e })),
        capabilities: (item.capabilities ?? []).map((c) => ({ ...c })),
        technologies: (item.technologies ?? []).map((t) => ({ ...t })),
        applicationInterfaces: (item.applicationInterfaces ?? []).map((i) => ({ ...i })),
        flows: (item.flows ?? []).map((f) => ({ ...f })),
        missingFields: [...(item.missingFields ?? [])],
        successors: (item.successors ?? []).map((x) => ({ ...x })),
        predecessors: (item.predecessors ?? []).map((x) => ({ ...x })),
      }
    }
    portfolioItemsByElementId.value = nextMap

    const nextTechMap: Record<string, TechnologyPortfolioItemDto> = {}
    for (const tech of overview.technologies ?? []) {
      nextTechMap[tech.elementId] = {
        ...tech,
        linkedApplications: tech.linkedApplications.map((a) => ({ ...a })),
        missingFields: [...tech.missingFields],
      }
    }
    portfolioTechnologiesByElementId.value = nextTechMap

    const nextReviewMap: Record<string, ModelElementReviewItemDto> = {}
    for (const rev of overview.modelReviews ?? []) {
      nextReviewMap[rev.elementId] = { ...rev }
    }
    portfolioModelReviewsByElementId.value = nextReviewMap

    portfolioCapabilityCoverage.value = (overview.capabilityCoverage ?? []).map((c) => ({
      ...c,
      realizingApplications: c.realizingApplications.map((a) => ({ ...a })),
    }))

    const nextCapMap: Record<string, CapabilityPortfolioItemDto> = {}
    for (const cap of overview.capabilities ?? []) {
      nextCapMap[cap.elementId] = {
        ...cap,
        childCapabilityIds: [...cap.childCapabilityIds],
        technologyHealthFactors: cap.technologyHealthFactors.map((f) => ({ ...f })),
        directApplications: cap.directApplications.map((a) => ({ ...a })),
        rollupApplications: cap.rollupApplications.map((a) => ({ ...a })),
        goalsAndOutcomes: cap.goalsAndOutcomes.map((g) => ({ ...g })),
        valueStreams: cap.valueStreams.map((v) => ({ ...v })),
        coursesOfAction: cap.coursesOfAction.map((c) => ({ ...c })),
        businessProcesses: cap.businessProcesses.map((b) => ({ ...b })),
        applicationServices: cap.applicationServices.map((s) => ({ ...s })),
        dataObjects: cap.dataObjects.map((d) => ({ ...d })),
        resourcesAndActors: cap.resourcesAndActors.map((r) => ({ ...r })),
        workPackagesAndGaps: cap.workPackagesAndGaps.map((w) => ({ ...w })),
        plateauDecisions: cap.plateauDecisions.map((d) => ({ ...d })),
        missingFields: [...cap.missingFields],
      }
    }
    portfolioCapabilitiesByElementId.value = nextCapMap

    portfolioLoadedProjectId.value = overview.config.projectId
  }

  function applyPortfolioCapabilityUpdated(evt: PortfolioCapabilityUpdatedEventDto) {
    if (project.value?.id !== evt.projectId) return
    const nextCapMap: Record<string, CapabilityPortfolioItemDto> = {}
    for (const cap of evt.items) {
      const existing = portfolioCapabilitiesByElementId.value[cap.elementId]
      nextCapMap[cap.elementId] = {
        ...(existing ?? {}),
        ...cap,
        childCapabilityIds: [...cap.childCapabilityIds],
        technologyHealthFactors: cap.technologyHealthFactors.map((f) => ({ ...f })),
        directApplications: cap.directApplications.map((a) => ({ ...a })),
        rollupApplications: cap.rollupApplications.map((a) => ({ ...a })),
        goalsAndOutcomes: cap.goalsAndOutcomes.map((g) => ({ ...g })),
        valueStreams: cap.valueStreams.map((v) => ({ ...v })),
        coursesOfAction: cap.coursesOfAction.map((c) => ({ ...c })),
        businessProcesses: cap.businessProcesses.map((b) => ({ ...b })),
        applicationServices: cap.applicationServices.map((s) => ({ ...s })),
        dataObjects: cap.dataObjects.map((d) => ({ ...d })),
        resourcesAndActors: cap.resourcesAndActors.map((r) => ({ ...r })),
        workPackagesAndGaps: cap.workPackagesAndGaps.map((w) => ({ ...w })),
        plateauDecisions: cap.plateauDecisions.map((d) => ({ ...d })),
        missingFields: [...cap.missingFields],
      }
    }
    portfolioCapabilitiesByElementId.value = nextCapMap
    if (evt.capabilityCoverage) {
      portfolioCapabilityCoverage.value = evt.capabilityCoverage.map((c) => ({
        ...c,
        realizingApplications: c.realizingApplications.map((a) => ({ ...a })),
      }))
    }
  }

  function applyPortfolioConfigUpdated(evt: PortfolioConfigUpdatedEventDto) {
    if (project.value?.id !== evt.projectId) return
    portfolioConfig.value = {
      ...evt.config,
      visibleProperties: [...evt.config.visibleProperties],
      criteria: evt.config.criteria.map((c) => ({ ...c })),
    }
    portfolioLoadedProjectId.value = evt.projectId
    informationFlowRevision.value++
  }

  function applyPortfolioAssessmentUpdated(evt: PortfolioAssessmentUpdatedEventDto) {
    if (project.value?.id !== evt.projectId) return
    const existing = portfolioItemsByElementId.value[evt.item.elementId]
    portfolioItemsByElementId.value = {
      ...portfolioItemsByElementId.value,
      [evt.item.elementId]: {
        ...(existing ?? {}),
        ...evt.item,
        scores: evt.item.scores.map((s) => ({ ...s })),
        plateauStatuses:
          evt.item.plateauStatuses !== undefined
            ? evt.item.plateauStatuses.map((p) => ({ ...p }))
            : existing?.plateauStatuses ?? [],
        exceptions:
          evt.item.exceptions !== undefined
            ? evt.item.exceptions.map((e) => ({ ...e }))
            : existing?.exceptions ?? [],
        capabilities:
          evt.item.capabilities !== undefined
            ? evt.item.capabilities.map((c) => ({ ...c }))
            : existing?.capabilities ?? [],
        technologies:
          evt.item.technologies !== undefined
            ? evt.item.technologies.map((t) => ({ ...t }))
            : existing?.technologies ?? [],
        applicationInterfaces:
          evt.item.applicationInterfaces !== undefined
            ? evt.item.applicationInterfaces.map((i) => ({ ...i }))
            : existing?.applicationInterfaces ?? [],
        flows:
          evt.item.flows !== undefined
            ? evt.item.flows.map((f) => ({ ...f }))
            : existing?.flows ?? [],
        missingFields:
          evt.item.missingFields !== undefined
            ? [...evt.item.missingFields]
            : existing?.missingFields ?? [],
        successors:
          evt.item.successors !== undefined
            ? evt.item.successors.map((x) => ({ ...x }))
            : existing?.successors ?? [],
        predecessors:
          evt.item.predecessors !== undefined
            ? evt.item.predecessors.map((x) => ({ ...x }))
            : existing?.predecessors ?? [],
      },
    }
    informationFlowRevision.value++
  }

  function applyPortfolioTechnologyUpdated(evt: PortfolioTechnologyUpdatedEventDto) {
    if (project.value?.id !== evt.projectId) return
    const existing = portfolioTechnologiesByElementId.value[evt.item.elementId]
    portfolioTechnologiesByElementId.value = {
      ...portfolioTechnologiesByElementId.value,
      [evt.item.elementId]: {
        ...(existing ?? {}),
        ...evt.item,
        linkedApplications: evt.item.linkedApplications.map((a) => ({ ...a })),
        missingFields: [...evt.item.missingFields],
      },
    }
    // Keep semantic element in sync as well if ElementUpdated hasn't arrived yet
    const idx = elements.value.findIndex((e) => e.id === evt.item.elementId)
    if (idx >= 0) {
      elements.value[idx] = {
        ...elements.value[idx],
        vendorSupportEndDate: evt.item.vendorSupportEndDate ?? null,
        technologyStandardStatus: evt.item.technologyStandardStatus ?? null,
        technologyAnnualCost: evt.item.technologyAnnualCost ?? null,
        lastReviewedAt: evt.item.lastReviewedAt ?? null,
        lastReviewedByDisplayName: evt.item.lastReviewedByDisplayName ?? null,
      }
    }
  }

  function applyPortfolioElementReviewUpdated(evt: PortfolioElementReviewUpdatedEventDto) {
    if (project.value?.id !== evt.projectId) return
    const existing = portfolioModelReviewsByElementId.value[evt.item.elementId]
    portfolioModelReviewsByElementId.value = {
      ...portfolioModelReviewsByElementId.value,
      [evt.item.elementId]: {
        ...(existing ?? {}),
        ...evt.item,
      },
    }
    const idx = elements.value.findIndex((e) => e.id === evt.item.elementId)
    if (idx >= 0) {
      elements.value[idx] = {
        ...elements.value[idx],
        lastReviewedAt: evt.item.lastReviewedAt ?? null,
        lastReviewedByDisplayName: evt.item.lastReviewedByDisplayName ?? null,
      }
    }
  }

  function getDataItemForElement(elementId: string | null | undefined): DataObjectPortfolioItemDto | null {
    if (!elementId || !dataPortfolio.value) return null
    return dataPortfolio.value.items.find((i) => i.elementId === elementId) ?? null
  }

  async function ensureDataPortfolioLoaded(
    axis: DataAxis = dataPortfolioAxis.value,
    force = false,
  ): Promise<DataPortfolioDto | null> {
    if (!project.value) return null
    const pid = project.value.id
    if (
      !force &&
      dataPortfolio.value &&
      dataPortfolioLoadedProjectId.value === pid &&
      dataPortfolioAxis.value === axis
    ) {
      return dataPortfolio.value
    }
    const seq = ++dataPortfolioSeq
    dataPortfolioLoading.value = true
    try {
      const dto = await api.getDataPortfolio(pid, axis)
      if (seq === dataPortfolioSeq && project.value?.id === pid) {
        dataPortfolio.value = dto
        dataPortfolioAxis.value = axis
        dataPortfolioLoadedProjectId.value = pid
      }
      return dto
    } finally {
      if (seq === dataPortfolioSeq) dataPortfolioLoading.value = false
    }
  }

  function scheduleDataPortfolioRefresh() {
    if (!project.value || dataPortfolioLoadedProjectId.value !== project.value.id) return
    if (dataPortfolioRefreshTimer) clearTimeout(dataPortfolioRefreshTimer)
    dataPortfolioRefreshTimer = setTimeout(() => {
      dataPortfolioRefreshTimer = null
      if (project.value && dataPortfolioLoadedProjectId.value === project.value.id) {
        void ensureDataPortfolioLoaded(dataPortfolioAxis.value, true).catch(() => {})
      }
    }, 400)
  }

  function applyDataItem(item: DataObjectPortfolioItemDto) {
    const current = dataPortfolio.value
    if (!current) return
    const idx = current.items.findIndex((i) => i.elementId === item.elementId)
    const items = [...current.items]
    // Spread-first so new DTO fields are never silently dropped
    if (idx >= 0) items[idx] = { ...items[idx], ...item }
    else items.push(item)
    dataPortfolio.value = { ...current, items }
  }

  function applyPortfolioDataUpdated(evt: PortfolioDataUpdatedEventDto) {
    if (project.value?.id !== evt.projectId) return
    if (evt.item) applyDataItem(evt.item)
    // Matrix cells, conflicts and the summary depend on other rows → refetch (debounced).
    scheduleDataPortfolioRefresh()
    informationFlowRevision.value++
  }

  async function patchDataGovernance(
    elementId: string,
    payload: PatchDataGovernanceRequest,
  ): Promise<DataObjectPortfolioItemDto> {
    const pid = requireProjectId()
    const prevItem = getDataItemForElement(elementId)
    const prevEl = elementById.value.get(elementId)
    const elTitle = prevEl?.title ?? prevItem?.title ?? 'Datenobjekt'
    const inverse = buildDataGovernanceInversePatch(prevItem, prevEl, payload)

    const updated = await api.patchDataGovernance(pid, elementId, payload)
    applyDataItem(updated)
    const idx = elements.value.findIndex((e) => e.id === elementId)
    if (idx >= 0) {
      const el = elements.value[idx]
      elements.value[idx] = {
        ...el,
        dataGovernance: {
          ...(el.dataGovernance ?? {}),
          granularity: updated.granularity ?? null,
          classification: updated.classification ?? null,
          containsPersonalData: updated.containsPersonalData ?? null,
          isSensitive: updated.isSensitive ?? null,
          sensitiveCategory: updated.sensitiveCategory ?? null,
          legalBasis: updated.legalBasis ?? null,
          retentionMonths: updated.retentionMonths ?? null,
          retentionTrigger: updated.retentionTrigger ?? null,
          deletionMechanism: updated.deletionMechanism ?? null,
          residency: updated.residency ?? null,
          confidentiality: updated.confidentiality ?? null,
          integrity: updated.integrity ?? null,
          availability: updated.availability ?? null,
          stewardUserId: updated.stewardUserId ?? null,
          systemOfRecordElementId: updated.systemOfRecordElementId ?? null,
        },
      }
    }
    scheduleDataPortfolioRefresh()

    if (inverse) {
      undo.record({
        projectId: pid,
        label: `Datenangaben von „${elTitle}“ geändert`,
        context: { area: 'portfolio', elementId },
        undo: async () => {
          await patchDataGovernance(elementId, inverse)
        },
        redo: async () => {
          await patchDataGovernance(elementId, payload)
        },
      })
    }
    return updated
  }

  async function ensurePortfolioLoaded(force = false): Promise<PortfolioOverviewDto | null> {
    if (!project.value) return null
    const pid = project.value.id
    if (!force && portfolioLoadedProjectId.value === pid && portfolioConfig.value) {
      return {
        config: portfolioConfig.value,
        items: portfolioItems.value,
        summary: portfolioSummary.value,
        canConfigure: portfolioCanConfigure.value,
        plateaus: portfolioPlateaus.value,
        exceptionLinkTargets: portfolioExceptionLinkTargets.value,
        technologies: portfolioTechnologies.value,
        capabilityCoverage: portfolioCapabilityCoverage.value,
        modelReviews: portfolioModelReviews.value,
        capabilities: portfolioCapabilities.value,
      }
    }
    portfolioLoading.value = true
    try {
      const overview = await api.getPortfolioOverview(pid)
      if (project.value?.id === pid) {
        applyPortfolioOverview(overview)
      }
      return overview
    } finally {
      portfolioLoading.value = false
    }
  }

  async function updatePortfolioConfig(
    payload: UpdatePortfolioConfigRequest,
  ): Promise<PortfolioOverviewDto> {
    const pid = requireProjectId()
    const prevCfg = portfolioConfig.value
    const prevPayload: UpdatePortfolioConfigRequest | null = prevCfg
      ? {
          businessThreshold: prevCfg.businessThreshold,
          technicalThreshold: prevCfg.technicalThreshold,
          invest: { ...prevCfg.invest },
          migrate: { ...prevCfg.migrate },
          sustain: { ...prevCfg.sustain },
          retire: { ...prevCfg.retire },
          defaultSizeProperty: prevCfg.defaultSizeProperty,
          defaultColorProperty: prevCfg.defaultColorProperty,
          visibleProperties: [...prevCfg.visibleProperties],
          currencyCode: prevCfg.currencyCode,
          reviewIntervalMonths: prevCfg.reviewIntervalMonths,
          criteria: prevCfg.criteria.map((c) => ({
            id: c.id,
            dimension: c.dimension,
            name: c.name,
            description: c.description,
            weight: c.weight,
            sortOrder: c.sortOrder,
          })),
          justification: 'Rückgängig gemacht',
        }
      : null

    const overview = await api.updatePortfolioConfig(pid, payload)
    applyPortfolioOverview(overview)

    if (prevPayload) {
      undo.record({
        projectId: pid,
        label: 'Portfolio-Konfiguration geändert',
        context: { area: 'portfolio' },
        undo: async () => {
          await updatePortfolioConfig(prevPayload)
        },
        redo: async () => {
          await updatePortfolioConfig(payload)
        },
      })
    }
    return overview
  }

  async function updatePortfolioActivePlateau(
    payload: UpdateActivePlateauRequest,
  ): Promise<PortfolioOverviewDto> {
    const pid = requireProjectId()
    const prevPlateauId = portfolioConfig.value?.activePlateauElementId ?? null
    const overview = await api.updatePortfolioActivePlateau(pid, payload)
    applyPortfolioOverview(overview)

    if (prevPlateauId !== (payload.plateauElementId ?? null)) {
      undo.record({
        projectId: pid,
        label: 'Aktives Zielbild-Plateau geändert',
        context: { area: 'portfolio' },
        undo: async () => {
          await updatePortfolioActivePlateau({
            plateauElementId: prevPlateauId,
            justification: 'Rückgängig gemacht',
          })
        },
        redo: async () => {
          await updatePortfolioActivePlateau(payload)
        },
      })
    }
    return overview
  }

  async function updateApplicationAssessment(
    elementId: string,
    payload: UpdateApplicationAssessmentRequest,
  ): Promise<ApplicationPortfolioItemDto> {
    const pid = requireProjectId()
    const prevItem = getPortfolioItemForElement(elementId)
    const cfg = portfolioConfig.value
    const elTitle = elementById.value.get(elementId)?.title ?? prevItem?.title ?? 'Applikation'
    const prevScoresMap = new Map((prevItem?.scores ?? []).map((s) => [s.criterionId, s.score]))
    const criteriaIds = cfg?.criteria.map((c) => c.id) ?? payload.scores.map((s) => s.criterionId)
    const beforeScores = criteriaIds.map((criterionId) => ({
      criterionId,
      score: prevScoresMap.get(criterionId) ?? null,
    }))
    const scoresChanged = payload.scores.some(
      (s) => (s.score ?? null) !== (prevScoresMap.get(s.criterionId) ?? null),
    )

    const updated = await api.updateApplicationAssessment(pid, elementId, payload)
    applyPortfolioAssessmentUpdated({ projectId: pid, item: updated })

    if (scoresChanged) {
      const nextPayload: UpdateApplicationAssessmentRequest = {
        ...payload,
        scores: payload.scores.map((s) => ({ ...s })),
      }
      undo.record({
        projectId: pid,
        label: `Bewertung von „${elTitle}“`,
        context: { area: 'portfolio', elementId },
        undo: async () => {
          await updateApplicationAssessment(elementId, {
            scores: beforeScores,
            justification: 'Rückgängig gemacht',
          })
        },
        redo: async () => {
          await updateApplicationAssessment(elementId, nextPayload)
        },
      })
    }
    return updated
  }

  async function updateApplicationManualRecommendation(
    elementId: string,
    payload: UpdateManualRecommendationRequest,
  ): Promise<ApplicationPortfolioItemDto> {
    const pid = requireProjectId()
    const prevItem = getPortfolioItemForElement(elementId)
    const elTitle = elementById.value.get(elementId)?.title ?? prevItem?.title ?? 'Applikation'
    const prevRec = prevItem?.manualRecommendation ?? null
    const prevJust = prevItem?.manualJustification ?? ''
    const nextRec = payload.manualRecommendation ?? null
    const nextJust = (payload.justification ?? '').trim()
    const changed = prevRec !== nextRec || (nextRec !== null && prevJust !== nextJust)

    const updated = await api.updateApplicationManualRecommendation(pid, elementId, payload)
    applyPortfolioAssessmentUpdated({ projectId: pid, item: updated })

    if (changed) {
      undo.record({
        projectId: pid,
        label: `Handlungsempfehlung von „${elTitle}“`,
        context: { area: 'portfolio', elementId },
        undo: async () => {
          await updateApplicationManualRecommendation(elementId, {
            manualRecommendation: prevRec,
            justification: prevRec ? prevJust || 'Rückgängig gemacht' : 'Rückgängig gemacht',
          })
        },
        redo: async () => {
          await updateApplicationManualRecommendation(elementId, payload)
        },
      })
    }
    return updated
  }

  async function patchApplicationPortfolioMetadata(
    elementId: string,
    payload: PatchPortfolioMetadataRequest,
  ): Promise<ApplicationPortfolioItemDto> {
    const pid = requireProjectId()
    const prevItem = getPortfolioItemForElement(elementId)
    const prevEl = elementById.value.get(elementId)
    const elTitle = prevEl?.title ?? prevItem?.title ?? 'Applikation'
    const inversePatch = buildPortfolioMetadataInversePatch(prevItem, prevEl, payload)

    const updated = await api.patchApplicationPortfolioMetadata(pid, elementId, payload)
    applyPortfolioAssessmentUpdated({ projectId: pid, item: updated })

    if (inversePatch) {
      const forwardPatch: PatchPortfolioMetadataRequest = { ...payload }
      undo.record({
        projectId: pid,
        label: `Eigenschaften von „${elTitle}“`,
        context: { area: 'portfolio', elementId },
        undo: async () => {
          await patchApplicationPortfolioMetadata(elementId, inversePatch)
        },
        redo: async () => {
          await patchApplicationPortfolioMetadata(elementId, forwardPatch)
        },
      })
    }
    return updated
  }

  async function patchCapabilityPortfolio(
    elementId: string,
    payload: PatchCapabilityPortfolioRequest,
  ): Promise<CapabilityPortfolioItemDto> {
    const pid = requireProjectId()
    const prevCap = getCapabilityItemForElement(elementId)
    const prevEl = elementById.value.get(elementId)
    const elTitle = prevEl?.title ?? prevCap?.title ?? 'Capability'
    const inverse = buildCapabilityPortfolioInversePatch(prevCap, prevEl, payload)

    const updated = await api.patchCapabilityPortfolio(pid, elementId, payload)
    portfolioCapabilitiesByElementId.value = {
      ...portfolioCapabilitiesByElementId.value,
      [updated.elementId]: {
        ...(prevCap ?? {}),
        ...updated,
      },
    }
    if (updated.ownerUserId !== undefined) {
      const idx = elements.value.findIndex((e) => e.id === elementId)
      if (idx >= 0) {
        elements.value[idx] = {
          ...elements.value[idx],
          ownerUserId: updated.ownerUserId ?? null,
          ownerDisplayName: updated.ownerDisplayName ?? null,
        }
      }
    }
    schedulePortfolioRefresh()

    if (inverse) {
      undo.record({
        projectId: pid,
        label: `Capability „${elTitle}“ aktualisiert`,
        context: { area: 'portfolio', elementId },
        undo: async () => {
          await patchCapabilityPortfolio(elementId, inverse)
        },
        redo: async () => {
          await patchCapabilityPortfolio(elementId, payload)
        },
      })
    }
    return updated
  }

  async function setCapabilityPlateauDecision(
    elementId: string,
    plateauElementId: string,
    payload: SetCapabilityPlateauDecisionRequest,
  ): Promise<CapabilityPortfolioItemDto> {
    const pid = requireProjectId()
    const prevCap = getCapabilityItemForElement(elementId)
    const elTitle = elementById.value.get(elementId)?.title ?? prevCap?.title ?? 'Capability'
    const prevEntry = prevCap?.plateauDecisions.find((d) => d.plateauElementId === plateauElementId)
    const prevDecision = prevEntry?.decision ?? null
    const prevRationale = prevEntry?.rationale ?? ''
    const nextDecision = payload.decision ?? null
    const nextRationale = (payload.rationale ?? '').trim()

    const updated = await api.setCapabilityPlateauDecision(pid, elementId, plateauElementId, payload)
    portfolioCapabilitiesByElementId.value = {
      ...portfolioCapabilitiesByElementId.value,
      [updated.elementId]: {
        ...(prevCap ?? {}),
        ...updated,
      },
    }
    schedulePortfolioRefresh()

    if (prevDecision !== nextDecision || prevRationale !== nextRationale) {
      undo.record({
        projectId: pid,
        label: `Steuerungsentscheid von „${elTitle}“`,
        context: { area: 'portfolio', elementId },
        undo: async () => {
          await setCapabilityPlateauDecision(elementId, plateauElementId, {
            decision: prevDecision,
            rationale: prevRationale,
            justification: 'Rückgängig gemacht',
          })
        },
        redo: async () => {
          await setCapabilityPlateauDecision(elementId, plateauElementId, payload)
        },
      })
    }
    return updated
  }

  async function setApplicationPlateauStatus(
    elementId: string,
    plateauElementId: string,
    payload: SetApplicationPlateauStatusRequest,
  ): Promise<ApplicationPortfolioItemDto> {
    const pid = requireProjectId()
    const prevItem = getPortfolioItemForElement(elementId)
    const elTitle = elementById.value.get(elementId)?.title ?? prevItem?.title ?? 'Applikation'
    const prevStatus =
      prevItem?.plateauStatuses?.find((p) => p.plateauElementId === plateauElementId)?.targetStatus ?? null
    const nextStatus = payload.targetStatus ?? null

    const updated = await api.setApplicationPlateauStatus(pid, elementId, plateauElementId, payload)
    applyPortfolioAssessmentUpdated({ projectId: pid, item: updated })

    if (prevStatus !== nextStatus) {
      undo.record({
        projectId: pid,
        label: `Zielbildstatus von „${elTitle}“`,
        context: { area: 'portfolio', elementId },
        undo: async () => {
          await setApplicationPlateauStatus(elementId, plateauElementId, {
            targetStatus: prevStatus,
            justification: 'Rückgängig gemacht',
          })
        },
        redo: async () => {
          await setApplicationPlateauStatus(elementId, plateauElementId, payload)
        },
      })
    }
    return updated
  }

  async function createApplicationException(
    elementId: string,
    payload: CreateApplicationExceptionRequest,
  ): Promise<ApplicationPortfolioItemDto> {
    const pid = requireProjectId()
    const prevItem = getPortfolioItemForElement(elementId)
    const prevIds = new Set((prevItem?.exceptions ?? []).map((e) => e.id))
    const elTitle = elementById.value.get(elementId)?.title ?? prevItem?.title ?? 'Applikation'

    const updated = await api.createApplicationException(pid, elementId, payload)
    applyPortfolioAssessmentUpdated({ projectId: pid, item: updated })

    const created = (updated.exceptions ?? []).find((e) => !prevIds.has(e.id))
    let currentExceptionId = created?.id ?? null
    if (currentExceptionId) {
      undo.record({
        projectId: pid,
        label: `Ausnahme für „${elTitle}“ erfasst`,
        context: { area: 'portfolio', elementId },
        undo: async () => {
          if (currentExceptionId) {
            await deleteApplicationException(elementId, currentExceptionId)
          }
        },
        redo: async () => {
          const beforeIds = new Set((getPortfolioItemForElement(elementId)?.exceptions ?? []).map((e) => e.id))
          const recreated = await createApplicationException(elementId, payload)
          const match = (recreated.exceptions ?? []).find((e) => !beforeIds.has(e.id))
          if (match) currentExceptionId = match.id
        },
      })
    }
    return updated
  }

  async function patchApplicationException(
    elementId: string,
    exceptionId: string,
    payload: PatchApplicationExceptionRequest,
  ): Promise<ApplicationPortfolioItemDto> {
    const pid = requireProjectId()
    const prevItem = getPortfolioItemForElement(elementId)
    const prevEx = (prevItem?.exceptions ?? []).find((e) => e.id === exceptionId)
    const elTitle = elementById.value.get(elementId)?.title ?? prevItem?.title ?? 'Applikation'

    const updated = await api.patchApplicationException(pid, elementId, exceptionId, payload)
    applyPortfolioAssessmentUpdated({ projectId: pid, item: updated })

    if (prevEx) {
      const inverse: PatchApplicationExceptionRequest = {}
      let changed = false
      if ('title' in payload && payload.title !== undefined) {
        inverse.title = prevEx.title
        if (payload.title.trim() !== prevEx.title) changed = true
      }
      if ('rationale' in payload && payload.rationale !== undefined) {
        inverse.rationale = prevEx.rationale
        if (payload.rationale.trim() !== prevEx.rationale) changed = true
      }
      if ('expiresAt' in payload) {
        inverse.expiresAt = prevEx.expiresAt ?? null
        if ((payload.expiresAt ?? null) !== (prevEx.expiresAt ?? null)) changed = true
      }
      if ('linkedElementId' in payload) {
        inverse.linkedElementId = prevEx.linkedElementId ?? null
        if ((payload.linkedElementId ?? null) !== (prevEx.linkedElementId ?? null)) changed = true
      }
      if ('closedAt' in payload) {
        inverse.closedAt = prevEx.closedAt ?? null
        if ((payload.closedAt ?? null) !== (prevEx.closedAt ?? null)) changed = true
      }
      if (changed) {
        inverse.justification = 'Rückgängig gemacht'
        undo.record({
          projectId: pid,
          label: `Ausnahme bei „${elTitle}“ geändert`,
          context: { area: 'portfolio', elementId },
          undo: async () => {
            await patchApplicationException(elementId, exceptionId, inverse)
          },
          redo: async () => {
            await patchApplicationException(elementId, exceptionId, payload)
          },
        })
      }
    }
    return updated
  }

  async function closeApplicationException(
    elementId: string,
    exceptionId: string,
    payload: CloseApplicationExceptionRequest = {},
  ): Promise<ApplicationPortfolioItemDto> {
    const pid = requireProjectId()
    const prevItem = getPortfolioItemForElement(elementId)
    const prevEx = (prevItem?.exceptions ?? []).find((e) => e.id === exceptionId)
    const prevClosedAt = prevEx?.closedAt ?? null
    const elTitle = elementById.value.get(elementId)?.title ?? prevItem?.title ?? 'Applikation'

    const updated = await api.closeApplicationException(pid, elementId, exceptionId, payload)
    applyPortfolioAssessmentUpdated({ projectId: pid, item: updated })

    if (prevEx && !prevClosedAt) {
      undo.record({
        projectId: pid,
        label: `Ausnahme bei „${elTitle}“ abgeschlossen`,
        context: { area: 'portfolio', elementId },
        undo: async () => {
          await patchApplicationException(elementId, exceptionId, {
            closedAt: null,
            justification: 'Rückgängig gemacht',
          })
        },
        redo: async () => {
          await closeApplicationException(elementId, exceptionId, payload)
        },
      })
    }
    return updated
  }

  async function deleteApplicationException(
    elementId: string,
    exceptionId: string,
  ): Promise<ApplicationPortfolioItemDto> {
    const pid = requireProjectId()
    const prevItem = getPortfolioItemForElement(elementId)
    const prevEx = (prevItem?.exceptions ?? []).find((e) => e.id === exceptionId)
    const elTitle = elementById.value.get(elementId)?.title ?? prevItem?.title ?? 'Applikation'

    const updated = await api.deleteApplicationException(pid, elementId, exceptionId)
    applyPortfolioAssessmentUpdated({ projectId: pid, item: updated })

    if (prevEx) {
      let currentExceptionId = exceptionId
      undo.record({
        projectId: pid,
        label: `Ausnahme bei „${elTitle}“ gelöscht`,
        context: { area: 'portfolio', elementId },
        undo: async () => {
          const beforeIds = new Set((getPortfolioItemForElement(elementId)?.exceptions ?? []).map((e) => e.id))
          const recreated = await createApplicationException(elementId, {
            title: prevEx.title,
            rationale: prevEx.rationale,
            expiresAt: prevEx.expiresAt ?? null,
            linkedElementId: prevEx.linkedElementId ?? null,
            closedAt: prevEx.closedAt ?? null,
            justification: 'Rückgängig gemacht',
          })
          const match = (recreated.exceptions ?? []).find((e) => !beforeIds.has(e.id))
          if (match) currentExceptionId = match.id
        },
        redo: async () => {
          await deleteApplicationException(elementId, currentExceptionId)
        },
      })
    }
    return updated
  }

  async function createApplicationSuccession(
    elementId: string,
    payload: CreateApplicationSuccessionRequest,
  ): Promise<ApplicationPortfolioItemDto> {
    const pid = requireProjectId()
    const prevItem = getPortfolioItemForElement(elementId)
    const prevIds = new Set((prevItem?.successors ?? []).map((s) => s.id))
    const elTitle = elementById.value.get(elementId)?.title ?? prevItem?.title ?? 'Applikation'

    const updated = await api.createApplicationSuccession(pid, elementId, payload)
    applyPortfolioAssessmentUpdated({ projectId: pid, item: updated })

    const created = (updated.successors ?? []).find((s) => !prevIds.has(s.id))
    let currentSuccessionId = created?.id ?? null
    if (currentSuccessionId) {
      undo.record({
        projectId: pid,
        label: `Nachfolge für „${elTitle}“ zugeordnet`,
        context: { area: 'portfolio', elementId },
        undo: async () => {
          if (currentSuccessionId) {
            await deleteApplicationSuccession(elementId, currentSuccessionId, 'Rückgängig gemacht')
          }
        },
        redo: async () => {
          const beforeIds = new Set((getPortfolioItemForElement(elementId)?.successors ?? []).map((s) => s.id))
          const recreated = await createApplicationSuccession(elementId, payload)
          const match = (recreated.successors ?? []).find((s) => !beforeIds.has(s.id))
          if (match) currentSuccessionId = match.id
        },
      })
    }
    return updated
  }

  async function patchApplicationSuccession(
    elementId: string,
    successionId: string,
    payload: PatchApplicationSuccessionRequest,
  ): Promise<ApplicationPortfolioItemDto> {
    const pid = requireProjectId()
    const prevItem = getPortfolioItemForElement(elementId)
    const prevSucc = (prevItem?.successors ?? []).find((s) => s.id === successionId)
    const elTitle = elementById.value.get(elementId)?.title ?? prevItem?.title ?? 'Applikation'

    const updated = await api.patchApplicationSuccession(pid, elementId, successionId, payload)
    applyPortfolioAssessmentUpdated({ projectId: pid, item: updated })

    if (
      prevSucc &&
      ((payload.successorElementId !== undefined && payload.successorElementId !== prevSucc.successorElementId) ||
        (payload.scope !== undefined && (payload.scope ?? '').trim() !== prevSucc.scope))
    ) {
      undo.record({
        projectId: pid,
        label: `Nachfolge bei „${elTitle}“ geändert`,
        context: { area: 'portfolio', elementId },
        undo: async () => {
          await patchApplicationSuccession(elementId, successionId, {
            successorElementId: prevSucc.successorElementId,
            scope: prevSucc.scope,
            justification: 'Rückgängig gemacht',
          })
        },
        redo: async () => {
          await patchApplicationSuccession(elementId, successionId, payload)
        },
      })
    }
    return updated
  }

  async function deleteApplicationSuccession(
    elementId: string,
    successionId: string,
    justification?: string | null,
  ): Promise<ApplicationPortfolioItemDto> {
    const pid = requireProjectId()
    const prevItem = getPortfolioItemForElement(elementId)
    const prevSucc = (prevItem?.successors ?? []).find((s) => s.id === successionId)
    const elTitle = elementById.value.get(elementId)?.title ?? prevItem?.title ?? 'Applikation'

    const updated = await api.deleteApplicationSuccession(pid, elementId, successionId, justification)
    applyPortfolioAssessmentUpdated({ projectId: pid, item: updated })

    if (prevSucc) {
      let currentSuccessionId = successionId
      undo.record({
        projectId: pid,
        label: `Nachfolge bei „${elTitle}“ entfernt`,
        context: { area: 'portfolio', elementId },
        undo: async () => {
          const beforeIds = new Set((getPortfolioItemForElement(elementId)?.successors ?? []).map((s) => s.id))
          const recreated = await createApplicationSuccession(elementId, {
            successorElementId: prevSucc.successorElementId,
            scope: prevSucc.scope,
            justification: 'Rückgängig gemacht',
          })
          const match = (recreated.successors ?? []).find((s) => !beforeIds.has(s.id))
          if (match) currentSuccessionId = match.id
        },
        redo: async () => {
          await deleteApplicationSuccession(elementId, currentSuccessionId, justification)
        },
      })
    }
    return updated
  }

  async function patchTechnologyGovernance(
    elementId: string,
    payload: PatchTechnologyGovernanceRequest,
  ): Promise<TechnologyPortfolioItemDto> {
    const pid = requireProjectId()
    const prevTech = getTechnologyItemForElement(elementId)
    const prevEl = elementById.value.get(elementId)
    const elTitle = prevEl?.title ?? prevTech?.title ?? 'Technologie'
    const inversePatch = buildTechnologyGovernanceInversePatch(prevTech, prevEl, payload)

    const updated = await api.patchTechnologyGovernance(pid, elementId, payload)
    applyPortfolioTechnologyUpdated({ projectId: pid, item: updated })

    if (inversePatch) {
      const forwardPatch: PatchTechnologyGovernanceRequest = { ...payload }
      undo.record({
        projectId: pid,
        label: `Technologiedaten von „${elTitle}“`,
        context: { area: 'portfolio', elementId },
        undo: async () => {
          await patchTechnologyGovernance(elementId, inversePatch)
        },
        redo: async () => {
          await patchTechnologyGovernance(elementId, forwardPatch)
        },
      })
    }
    return updated
  }

  async function patchElementReview(
    elementId: string,
    payload: PatchElementReviewRequest,
  ): Promise<ModelElementReviewItemDto> {
    const pid = requireProjectId()
    const prevEl = elementById.value.get(elementId)
    const prevRev = portfolioModelReviewsByElementId.value[elementId]
    const prevDate = prevEl?.lastReviewedAt ?? prevRev?.lastReviewedAt ?? null
    const elTitle = prevEl?.title ?? prevRev?.title ?? 'Element'

    const updated = await api.patchElementReview(pid, elementId, payload)
    applyPortfolioElementReviewUpdated({ projectId: pid, item: updated })

    const nextDate = updated.lastReviewedAt ?? null
    if (prevDate !== nextDate) {
      undo.record({
        projectId: pid,
        label: `Review von „${elTitle}“`,
        context: { area: 'quality', elementId },
        undo: async () => {
          await patchElementReview(elementId, {
            lastReviewedAt: prevDate,
            justification: 'Rückgängig gemacht',
          })
        },
        redo: async () => {
          await patchElementReview(elementId, {
            lastReviewedAt: nextDate,
          })
        },
      })
    }
    return updated
  }

  async function confirmElementReview(
    elementId: string,
    payload: ConfirmElementReviewRequest = {},
  ): Promise<ModelElementReviewItemDto> {
    const pid = requireProjectId()
    const prevEl = elementById.value.get(elementId)
    const prevRev = portfolioModelReviewsByElementId.value[elementId]
    const prevDate = prevEl?.lastReviewedAt ?? prevRev?.lastReviewedAt ?? null
    const elTitle = prevEl?.title ?? prevRev?.title ?? 'Element'

    const updated = await api.confirmElementReview(pid, elementId, payload)
    applyPortfolioElementReviewUpdated({ projectId: pid, item: updated })

    const nextDate = updated.lastReviewedAt ?? null
    if (prevDate !== nextDate) {
      undo.record({
        projectId: pid,
        label: `Review von „${elTitle}“`,
        context: { area: 'quality', elementId },
        undo: async () => {
          await patchElementReview(elementId, {
            lastReviewedAt: prevDate,
            justification: 'Rückgängig gemacht',
          })
        },
        redo: async () => {
          await patchElementReview(elementId, {
            lastReviewedAt: nextDate,
          })
        },
      })
    }
    return updated
  }

  // ---------------------------------------------------------------------
  // Ownership & entity quality (owner cockpit / inspector quality panel)
  // ---------------------------------------------------------------------
  const ownershipOverview = ref<ProjectOwnershipOverviewDto | null>(null)
  const ownershipLoading = ref(false)
  const ownershipError = ref<string | null>(null)
  let ownershipRefreshTimer: ReturnType<typeof setTimeout> | null = null

  const ownershipItemById = computed(() => {
    const map = new Map<string, OwnedEntityItemDto>()
    for (const it of ownershipOverview.value?.items ?? []) map.set(it.entityId, it)
    return map
  })

  function getQualityItem(entityId: string | null | undefined): OwnedEntityItemDto | null {
    if (!entityId) return null
    return ownershipItemById.value.get(entityId) ?? null
  }

  async function loadOwnershipOverview(force = false): Promise<ProjectOwnershipOverviewDto | null> {
    const pid = project.value?.id
    if (!pid) return null
    if (ownershipOverview.value && !force && ownershipOverview.value.projectId === pid) {
      return ownershipOverview.value
    }
    ownershipLoading.value = true
    ownershipError.value = null
    try {
      const data = await api.getOwnershipOverview(pid)
      if (project.value?.id === pid) ownershipOverview.value = data
      return data
    } catch (err) {
      ownershipError.value = err instanceof Error ? err.message : 'Owner konnten nicht geladen werden.'
      return null
    } finally {
      ownershipLoading.value = false
    }
  }

  /** Debounced live refresh of quality scores after REST/SignalR mutations (only once loaded). */
  watch(ownershipRevision, () => {
    if (!ownershipOverview.value) return
    if (ownershipRefreshTimer) clearTimeout(ownershipRefreshTimer)
    ownershipRefreshTimer = setTimeout(() => {
      ownershipRefreshTimer = null
      void loadOwnershipOverview(true)
    }, 900)
  })

  async function loadPortfolioHistory(params?: {
    elementId?: string
    changeType?: PortfolioHistoryChangeType
    limit?: number
  }): Promise<PortfolioHistoryEntryDto[]> {
    const pid = requireProjectId()
    return api.getPortfolioHistory(pid, params)
  }

  const activeViewId = ref<string | null>(null)
  const viewSwitchingToId = ref<string | null>(null)
  const canvasMounted = ref(false)
  let viewSwitchSeq = 0
  const catalogRevision = ref(0)
  const selectedElementId = ref<string | null>(null)
  const selectedNodeId = ref<string | null>(null)
  const elementFocus = shallowRef<{ viewId: string; nodeId: string } | null>(null)
  const selectedEdgeId = ref<string | null>(null)
  const selectedRelationshipId = ref<string | null>(null)
  const inspectorTab = ref<'properties' | 'comments' | 'ai' | 'analysis'>('properties')

  // Shared AI model selection (persisted in localStorage, shared between KI-Chat and KI-Layout)
  const selectedAiProvider = ref<string | null>(localStorage.getItem('ea_ai_provider') || null)
  const selectedAiModelId = ref<string | null>(localStorage.getItem('ea_ai_model_id') || null)
  const aiChatFocusRequest = ref<{ seq: number; prefill?: string } | null>(null)
  let aiChatFocusSeq = 0

  const analysisTabRequest = ref<{
    seq: number
    tab: 'impact'
    elementId?: string | null
  } | null>(null)
  let analysisTabSeq = 0

  /**
   * Asks the context panel to open a section of the properties tab, e.g. "Verantwortung" from the portfolio detail page
   * (REQ-IA-08 PF-43). The panel opens itself if it is collapsed to its icon bar (PF-42).
   */
  const inspectorSectionRequest = shallowRef<{ seq: number; section: string } | null>(null)
  let inspectorSectionSeq = 0
  function requestInspectorSection(section: string) {
    inspectorTab.value = 'properties'
    inspectorSectionRequest.value = { seq: ++inspectorSectionSeq, section }
  }

  /**
   * Per-area UI state (REQ-IA-03 BN-13): survives switching between areas of the same workspace and is discarded when
   * the workspace changes. Links with query parameters take precedence over this state.
   */
  const areaState = reactive<AreaState>(createAreaState())

  function resetAreaState() {
    Object.assign(areaState, createAreaState())
  }

  function setSelectedAiModel(provider: string | null, modelId: string | null) {
    selectedAiProvider.value = provider
    selectedAiModelId.value = modelId
    if (provider && modelId) {
      localStorage.setItem('ea_ai_provider', provider)
      localStorage.setItem('ea_ai_model_id', modelId)
    } else {
      localStorage.removeItem('ea_ai_provider')
      localStorage.removeItem('ea_ai_model_id')
    }
  }

  /**
   * Request to open the context-sensitive element editor popup (radial menu pencil). WorkspaceView mounts the modal
   * while this is set; `seq` remounts it for repeated requests.
   */
  const elementEditorRequest = shallowRef<{ seq: number; elementId: string; tab: string | null } | null>(null)
  let elementEditorSeq = 0
  /** True while the element editor popup holds unsaved input (guards tenant/workspace switches). */
  const elementEditorDirty = ref(false)
  function openElementEditor(elementId: string, tab: string | null = null) {
    elementEditorRequest.value = { seq: ++elementEditorSeq, elementId, tab }
  }
  function closeElementEditor() {
    elementEditorRequest.value = null
    elementEditorDirty.value = false
  }

  /** Bumped whenever comments are opened programmatically, so a collapsed context panel can open itself. */
  const commentsFocusRequest = ref<{ seq: number } | null>(null)
  let commentsFocusSeq = 0

  function openAiChat(prefill?: string) {
    inspectorTab.value = 'ai'
    aiChatFocusRequest.value = { seq: ++aiChatFocusSeq, prefill }
  }

  function openAnalysisPanel(
    tab: 'impact' = 'impact',
    elementId?: string | null,
  ) {
    inspectorTab.value = 'analysis'
    analysisTabRequest.value = {
      seq: ++analysisTabSeq,
      tab,
      elementId: elementId ?? selectedElementId.value ?? impactAnalysis.value?.rootElement.elementId ?? null,
    }
  }

  const loading = ref(false)
  const error = ref<string | null>(null)
  const accessRevoked = ref(false)
  /** True while the element/view/relationship inspector holds unsaved input (guards tenant/workspace switches). */
  const inspectorDirty = ref(false)
  let inspectorFlushHandler: (() => Promise<boolean>) | null = null
  /** The mounted inspector registers how to save its pending input; returns the unregister function. */
  function registerInspectorFlush(handler: () => Promise<boolean>): () => void {
    inspectorFlushHandler = handler
    return () => {
      if (inspectorFlushHandler === handler) inspectorFlushHandler = null
    }
  }
  /**
   * Saves pending inspector input before leaving the workspace. The input is taken synchronously, so callers may clear
   * state right after starting this. Resolves false if a save failed (the input is then still in the inspector).
   */
  function flushInspector(): Promise<boolean> {
    if (!inspectorDirty.value || !inspectorFlushHandler || accessRevoked.value) return Promise.resolve(true)
    return inspectorFlushHandler()
  }

  const canEdit = computed(() => project.value?.currentUserRole === 'Editor')
  const canManageProject = computed(() => Boolean(project.value?.canManageProject))
  const editableTeamIdSet = computed(() => new Set(project.value?.editableTeamIds ?? []))
  const participatingTeamById = computed(() => {
    const map = new Map<string, ProjectTeamOptionDto>()
    for (const t of participatingTeams.value) {
      map.set(t.id, t)
    }
    return map
  })
  const canComment = computed(
    () =>
      project.value?.currentUserRole === 'Editor' ||
      project.value?.currentUserRole === 'Commenter',
  )

  function getEffectivePackageOwner(packageId: string): {
    teamId: string | null
    teamName: string | null
    isInherited: boolean
  } {
    const visited = new Set<string>()
    let cursor = packageById.value.get(packageId)
    let depth = 0
    while (cursor && !visited.has(cursor.id)) {
      visited.add(cursor.id)
      if (cursor.ownerTeamId) {
        const teamName = participatingTeamById.value.get(cursor.ownerTeamId)?.name ?? null
        return { teamId: cursor.ownerTeamId, teamName, isInherited: depth > 0 }
      }
      cursor = cursor.parentPackageId ? packageById.value.get(cursor.parentPackageId) : undefined
      depth++
    }
    return { teamId: null, teamName: null, isInherited: false }
  }

  function canEditPackage(packageId: string | null | undefined): boolean {
    if (!canEdit.value || !packageId) return false
    if (canManageProject.value) return true
    const eff = getEffectivePackageOwner(packageId)
    if (!eff.teamId) return true
    return editableTeamIdSet.value.has(eff.teamId)
  }

  const currentUserId = computed(() => useAuthStore().user?.id ?? null)

  /** True when the current Editor is registered as personal owner of the given entity owner id. */
  function isOwnedByCurrentUser(ownerUserId: string | null | undefined): boolean {
    return canEdit.value && !!ownerUserId && !!currentUserId.value && ownerUserId === currentUserId.value
  }

  /** Content edits: department package authority OR personal ownership (mirrors backend CanEditEntityContent). */
  function canEditElement(elementId: string | null | undefined): boolean {
    if (!canEdit.value || !elementId) return false
    const el = elementById.value.get(elementId)
    if (!el) return false
    return !el.catalogReference && (canEditPackage(el.packageId) || isOwnedByCurrentUser(el.ownerUserId))
  }

  /** Structural element edits (move package, change type, delete) require package authority. */
  function canManageElement(elementId: string | null | undefined): boolean {
    if (!canEdit.value || !elementId) return false
    const el = elementById.value.get(elementId)
    if (!el) return false
    return !el.catalogReference && canEditPackage(el.packageId)
  }

  /** Assigning/changing the personal owner requires package authority. */
  function canAssignOwner(packageId: string | null | undefined): boolean {
    return canEditPackage(packageId)
  }

  function resolveOwnerDisplayName(
    ownerUserId: string | null | undefined,
    fallback?: string | null,
  ): string | null {
    if (!ownerUserId) return null
    return (
      fallback ??
      assignableOwners.value.find((o) => o.userId === ownerUserId)?.displayName ??
      mentionableUsers.value.find((u) => u.id === ownerUserId)?.displayName ??
      null
    )
  }

  function isEntityOwnedByMe(ownerUserId: string | null | undefined): boolean {
    return !!ownerUserId && !!currentUserId.value && ownerUserId === currentUserId.value
  }

  function canEditRelationship(relationshipId: string | null | undefined): boolean {
    if (!canEdit.value || !relationshipId) return false
    let next: string | null | undefined = relationshipId
    const visited = new Set<string>()
    while (next && !visited.has(next) && visited.size < 17) {
      visited.add(next)
      const rel = relationshipById.value.get(next)
      if (!rel) return false
      if (canEditElement(rel.sourceElementId) || canEditElement(rel.targetElementId)) return true
      next = rel.sourceRelationshipId ?? rel.targetRelationshipId
    }
    return false
  }

  /** View metadata/status/lock & node maintenance: package authority OR personal view ownership. */
  function canManageView(viewId: string | null | undefined): boolean {
    if (!canEdit.value || !viewId) return false
    const v = viewById.value.get(viewId)
    if (!v) return false
    return canEditPackage(v.packageId) || isOwnedByCurrentUser(v.ownerUserId)
  }

  function canEditView(viewId: string | null | undefined): boolean {
    return canManageView(viewId)
  }

  /** Deleting / moving a view requires package authority. */
  function canDeleteView(viewId: string | null | undefined): boolean {
    if (!canEdit.value || !viewId) return false
    const v = viewById.value.get(viewId)
    if (!v) return false
    return canEditPackage(v.packageId)
  }

  function canEditViewContent(viewId: string | null | undefined): boolean {
    if (!viewId) return false
    const v = viewById.value.get(viewId)
    if (!v) return false
    return canManageView(viewId) && !v.isLocked
  }

  const canManageActiveView = computed(() => canManageView(activeViewId.value))
  const canEditActiveViewContent = computed(() => canEditViewContent(activeViewId.value))

  const connectionStatus = ref<ConnectionStatus>('disconnected')
  const reconnecting = ref(false)
  const presenceUsers = ref<PresenceUserDto[]>([])

  // Track active local drags (supports single & multi-select) so updates don't fight the pointer
  const draggingNodeIds = ref<Set<string>>(new Set())
  const draggingNodeId = computed<string | null>(() => {
    const first = draggingNodeIds.value.values().next()
    return first.done ? null : first.value
  })
  const draggingEdgeId = ref<string | null>(null)
  const draggingTreeElementId = ref<string | null>(null)
  const draggingTreeItem = ref<{
    type: 'Package' | 'View' | 'Element'
    id: string
    sourcePackageId: string | null
    sourceModelRootId?: string
  } | null>(null)

  // Shared sidebar tree expansion & reveal state (packages collapsed by default)
  const expandedPackageIds = ref<Record<string, boolean>>({})
  const collapsedModelRootIds = ref<Record<string, boolean>>({})
  /** Model or package last clicked in the explorer; "+ Neu" pre-fills its dialogs with it (REQ-IA-02 MO-02). */
  const explorerAnchor = ref<{ type: 'Root' | 'Package'; id: string } | null>(null)
  const revealedTreeItem = ref<{
    type: 'Package' | 'View' | 'Element'
    id: string
    seq: number
  } | null>(null)
  let revealSeq = 0

  // Local ephemeral AI diagram draft rendered directly on the canvas before Accept/Discard
  const stagedAiDraft = ref<StagedAiDraftState | null>(null)
  const hasStagedAiDraft = computed(() => stagedAiDraft.value !== null)
  const aiLayoutOptimizing = ref(false)
  const rowLayoutAligning = ref(false)
  const aiLayoutStatusMessage = ref<string | null>(null)
  const aiLayoutVersion = ref(0)

  // Maps for O(1) lookup
  const modelRootById = computed(() => {
    const map = new Map<string, ModelRootDto>()
    for (const root of modelRoots.value) map.set(root.id, root)
    return map
  })

  const packageById = computed(() => {
    const map = new Map<string, PackageDto>()
    for (const pkg of packages.value) map.set(pkg.id, pkg)
    return map
  })

  const elementById = computed(() => {
    const map = new Map<string, ModelElementDto>()
    for (const el of elements.value) map.set(el.id, el)
    if (stagedAiDraft.value) {
      for (const stagedEl of stagedAiDraft.value.stagedElements) {
        map.set(stagedEl.id, stagedEl)
      }
    }
    return map
  })

  const incompleteJunctionIds = computed(() => getIncompleteJunctionIds(elementById.value, relationships.value))

  /** One synchronization point per Implementation Event – identical in every view / tree selection. */
  const synchronizationPointByElementId = computed(() => {
    const map = new Map<string, SynchronizationPointDto>()
    for (const sp of synchronizationPoints.value) map.set(sp.elementId, sp)
    return map
  })

  function elementOptionsOfType(elementType: string) {
    return elements.value
      .filter((e) => e.elementType === elementType)
      .map((e) => ({ id: e.id, title: e.title, packagePath: getPackagePathLabel(e.packageId) }))
      .sort((a, b) => a.title.localeCompare(b.title, 'de'))
  }

  const projectPlateaus = computed(() => elementOptionsOfType('ArchiMate_Plateau'))
  const projectDeliverables = computed(() => elementOptionsOfType('ArchiMate_Deliverable'))

  function upsertSynchronizationPoint(dto: SynchronizationPointDto) {
    const idx = synchronizationPoints.value.findIndex(
      (s) => s.id === dto.id || s.elementId === dto.elementId,
    )
    const prev = idx >= 0 ? synchronizationPoints.value[idx] : undefined
    // Spread-first so new DTO fields are never silently dropped
    const merged: SynchronizationPointDto = {
      ...(prev ?? {}),
      ...dto,
      criteria: (dto.criteria ?? [])
        .map((c) => ({ ...c }))
        .sort((a, b) => a.sortOrder - b.sortOrder || a.createdAt.localeCompare(b.createdAt)),
    }
    if (idx >= 0) synchronizationPoints.value[idx] = merged
    else synchronizationPoints.value.push(merged)
  }

  function removeSynchronizationPointLocal(evt: Pick<SynchronizationPointDeletedEventDto, 'id' | 'elementId'>) {
    synchronizationPoints.value = synchronizationPoints.value.filter(
      (s) => s.id !== evt.id && s.elementId !== evt.elementId,
    )
  }

  /** Mirrors the backend cleanup when elements are deleted (event, plateau or deliverable). */
  function cleanupSynchronizationPointsForElements(removedElementIds: Set<string>) {
    if (removedElementIds.size === 0 || synchronizationPoints.value.length === 0) return
    synchronizationPoints.value = synchronizationPoints.value
      .filter(
        (s) =>
          !removedElementIds.has(s.elementId) &&
          !removedElementIds.has(s.sourcePlateauElementId) &&
          !removedElementIds.has(s.targetPlateauElementId),
      )
      .map((s) =>
        s.criteria.some((c) => c.deliverableElementId && removedElementIds.has(c.deliverableElementId))
          ? {
              ...s,
              criteria: s.criteria.map((c) =>
                c.deliverableElementId && removedElementIds.has(c.deliverableElementId)
                  ? { ...c, deliverableElementId: null, deliverableTitle: null }
                  : c,
              ),
            }
          : s,
      )
  }

  async function saveSynchronizationPoint(
    elementId: string,
    payload: UpsertSynchronizationPointRequest,
  ): Promise<SynchronizationPointDto> {
    const pid = requireProjectId()
    const prevSp = synchronizationPointByElementId.value.get(elementId)
    const prevTitle = elementById.value.get(elementId)?.title
    const dto = await api.upsertSynchronizationPoint(pid, elementId, payload)
    upsertSynchronizationPoint(dto)
    if (payload.title) {
      const el = elements.value.find((e) => e.id === elementId)
      if (el && el.title !== payload.title.trim()) upsertElement({ ...el, title: payload.title.trim() })
    }

    if (prevSp) {
      const prevPayload: UpsertSynchronizationPointRequest = {
        sourcePlateauElementId: prevSp.sourcePlateauElementId,
        targetPlateauElementId: prevSp.targetPlateauElementId,
        targetDate: prevSp.targetDate ?? null,
        approverUserId: prevSp.approverUserId ?? null,
        approverName: prevSp.approverName ?? null,
        title: prevTitle,
      }
      undo.record({
        projectId: pid,
        label: 'Synchronisationspunkt geändert',
        context: { area: 'transformation', elementId },
        undo: async () => {
          await saveSynchronizationPoint(elementId, prevPayload)
        },
        redo: async () => {
          await saveSynchronizationPoint(elementId, payload)
        },
      })
    } else {
      undo.record({
        projectId: pid,
        label: 'Synchronisationspunkt angelegt',
        context: { area: 'transformation', elementId },
        undo: async () => {
          await removeSynchronizationPoint(elementId)
        },
        redo: async () => {
          await saveSynchronizationPoint(elementId, payload)
        },
      })
    }
    return dto
  }

  async function removeSynchronizationPoint(elementId: string): Promise<void> {
    const pid = requireProjectId()
    const existing = synchronizationPointByElementId.value.get(elementId)
    await api.deleteSynchronizationPoint(pid, elementId)
    if (existing) {
      removeSynchronizationPointLocal(existing)
      const restorePayload: UpsertSynchronizationPointRequest = {
        sourcePlateauElementId: existing.sourcePlateauElementId,
        targetPlateauElementId: existing.targetPlateauElementId,
        targetDate: existing.targetDate ?? null,
        approverUserId: existing.approverUserId ?? null,
        approverName: existing.approverName ?? null,
      }
      const prevCriteria = existing.criteria.map((c) => ({ ...c }))
      undo.record({
        projectId: pid,
        label: 'Synchronisationspunkt entfernt',
        context: { area: 'transformation', elementId },
        undo: async () => {
          await saveSynchronizationPoint(elementId, restorePayload)
          for (const c of prevCriteria) {
            const added = await addSynchronizationPointCriterion(elementId, {
              condition: c.condition,
              responsibleTeamId: c.responsibleTeamId ?? null,
              responsibleUserId: c.responsibleUserId ?? null,
              responsibleName: c.responsibleName ?? null,
              deliverableElementId: c.deliverableElementId ?? null,
              acceptanceNote: c.acceptanceNote ?? null,
            })
            if (c.isFulfilled) {
              const created = added.criteria.find((x) => x.condition === c.condition)
              if (created) {
                await setSynchronizationPointCriterionFulfilled(elementId, created.id, true)
              }
            }
          }
        },
        redo: async () => {
          await removeSynchronizationPoint(elementId)
        },
      })
    }
  }

  async function addSynchronizationPointCriterion(
    elementId: string,
    payload: CreateSynchronizationPointCriterionRequest,
  ): Promise<SynchronizationPointDto> {
    const pid = requireProjectId()
    const prevIds = new Set((synchronizationPointByElementId.value.get(elementId)?.criteria ?? []).map((c) => c.id))
    const dto = await api.addSynchronizationPointCriterion(pid, elementId, payload)
    upsertSynchronizationPoint(dto)

    const created = dto.criteria.find((c) => !prevIds.has(c.id))
    let currentCriterionId = created?.id ?? null
    if (currentCriterionId) {
      undo.record({
        projectId: pid,
        label: 'Abnahmekriterium hinzugefügt',
        context: { area: 'transformation', elementId },
        undo: async () => {
          if (currentCriterionId) {
            await deleteSynchronizationPointCriterion(elementId, currentCriterionId)
          }
        },
        redo: async () => {
          const beforeIds = new Set(
            (synchronizationPointByElementId.value.get(elementId)?.criteria ?? []).map((c) => c.id),
          )
          const recreated = await addSynchronizationPointCriterion(elementId, payload)
          const match = recreated.criteria.find((c) => !beforeIds.has(c.id))
          if (match) currentCriterionId = match.id
        },
      })
    }
    return dto
  }

  async function patchSynchronizationPointCriterion(
    elementId: string,
    criterionId: string,
    payload: PatchSynchronizationPointCriterionRequest,
  ): Promise<SynchronizationPointDto> {
    const pid = requireProjectId()
    const prevCrit = synchronizationPointByElementId.value
      .get(elementId)
      ?.criteria.find((c) => c.id === criterionId)
    const dto = await api.patchSynchronizationPointCriterion(
      pid,
      elementId,
      criterionId,
      payload,
    )
    upsertSynchronizationPoint(dto)

    if (prevCrit) {
      const inverse: PatchSynchronizationPointCriterionRequest = {}
      let changed = false
      if ('condition' in payload && payload.condition !== undefined) {
        inverse.condition = prevCrit.condition
        if (payload.condition.trim() !== prevCrit.condition) changed = true
      }
      if ('responsibleTeamId' in payload) {
        inverse.responsibleTeamId = prevCrit.responsibleTeamId ?? null
        if ((payload.responsibleTeamId ?? null) !== (prevCrit.responsibleTeamId ?? null)) changed = true
      }
      if ('responsibleUserId' in payload) {
        inverse.responsibleUserId = prevCrit.responsibleUserId ?? null
        if ((payload.responsibleUserId ?? null) !== (prevCrit.responsibleUserId ?? null)) changed = true
      }
      if ('responsibleName' in payload) {
        inverse.responsibleName = prevCrit.responsibleName ?? null
        if ((payload.responsibleName ?? null) !== (prevCrit.responsibleName ?? null)) changed = true
      }
      if ('deliverableElementId' in payload) {
        inverse.deliverableElementId = prevCrit.deliverableElementId ?? null
        if ((payload.deliverableElementId ?? null) !== (prevCrit.deliverableElementId ?? null)) changed = true
      }
      if ('acceptanceNote' in payload) {
        inverse.acceptanceNote = prevCrit.acceptanceNote ?? null
        if ((payload.acceptanceNote ?? null) !== (prevCrit.acceptanceNote ?? null)) changed = true
      }
      if ('sortOrder' in payload && payload.sortOrder !== undefined) {
        inverse.sortOrder = prevCrit.sortOrder
        if (payload.sortOrder !== prevCrit.sortOrder) changed = true
      }
      if (changed) {
        undo.record({
          projectId: pid,
          label: 'Abnahmekriterium geändert',
          context: { area: 'transformation', elementId },
          undo: async () => {
            await patchSynchronizationPointCriterion(elementId, criterionId, inverse)
          },
          redo: async () => {
            await patchSynchronizationPointCriterion(elementId, criterionId, payload)
          },
        })
      }
    }
    return dto
  }

  async function setSynchronizationPointCriterionFulfilled(
    elementId: string,
    criterionId: string,
    isFulfilled: boolean,
  ): Promise<SynchronizationPointDto> {
    const pid = requireProjectId()
    const prevFulfilled = synchronizationPointByElementId.value
      .get(elementId)
      ?.criteria.find((c) => c.id === criterionId)?.isFulfilled
    const dto = await api.confirmSynchronizationPointCriterion(
      pid,
      elementId,
      criterionId,
      { isFulfilled },
    )
    upsertSynchronizationPoint(dto)

    if (prevFulfilled !== undefined && prevFulfilled !== isFulfilled) {
      undo.record({
        projectId: pid,
        label: isFulfilled ? 'Abnahmekriterium bestätigt' : 'Abnahme zurückgenommen',
        context: { area: 'transformation', elementId },
        undo: async () => {
          await setSynchronizationPointCriterionFulfilled(elementId, criterionId, prevFulfilled)
        },
        redo: async () => {
          await setSynchronizationPointCriterionFulfilled(elementId, criterionId, isFulfilled)
        },
      })
    }
    return dto
  }

  async function deleteSynchronizationPointCriterion(
    elementId: string,
    criterionId: string,
  ): Promise<SynchronizationPointDto> {
    const pid = requireProjectId()
    const prevCrit = synchronizationPointByElementId.value
      .get(elementId)
      ?.criteria.find((c) => c.id === criterionId)
    const dto = await api.deleteSynchronizationPointCriterion(
      pid,
      elementId,
      criterionId,
    )
    upsertSynchronizationPoint(dto)

    if (prevCrit) {
      let currentCriterionId = criterionId
      undo.record({
        projectId: pid,
        label: 'Abnahmekriterium entfernt',
        context: { area: 'transformation', elementId },
        undo: async () => {
          const beforeIds = new Set(
            (synchronizationPointByElementId.value.get(elementId)?.criteria ?? []).map((c) => c.id),
          )
          const recreated = await addSynchronizationPointCriterion(elementId, {
            condition: prevCrit.condition,
            responsibleTeamId: prevCrit.responsibleTeamId ?? null,
            responsibleUserId: prevCrit.responsibleUserId ?? null,
            responsibleName: prevCrit.responsibleName ?? null,
            deliverableElementId: prevCrit.deliverableElementId ?? null,
            acceptanceNote: prevCrit.acceptanceNote ?? null,
          })
          const match = recreated.criteria.find((c) => !beforeIds.has(c.id))
          if (match) {
            currentCriterionId = match.id
            if (prevCrit.isFulfilled) {
              await setSynchronizationPointCriterionFulfilled(elementId, currentCriterionId, true)
            }
          }
        },
        redo: async () => {
          await deleteSynchronizationPointCriterion(elementId, currentCriterionId)
        },
      })
    }
    return dto
  }

  const relationshipById = computed(() => {
    const map = new Map<string, ModelRelationshipDto>()
    for (const rel of relationships.value) map.set(rel.id, rel)
    if (stagedAiDraft.value) {
      for (const stagedRel of stagedAiDraft.value.stagedRelationships) {
        map.set(stagedRel.id, stagedRel)
      }
    }
    return map
  })

  const viewById = computed(() => {
    const map = new Map<string, DiagramViewDto>()
    for (const v of views.value) map.set(v.id, v)
    return map
  })

  const activeView = computed<DiagramViewDto | null>(() => {
    const staged = stagedAiDraft.value
    if (staged) {
      if (staged.draft.mode === 'createView') {
        return {
          id: staged.stagedViewId,
          projectId: project.value?.id ?? '',
          packageId: staged.draft.targetPackageId ?? '',
          shortCode: '',
          name: staged.draft.proposedViewName,
          viewType: staged.draft.proposedViewType,
          description: staged.draft.proposedViewDescription,
          nodes: staged.stagedNodes,
          edges: staged.stagedEdges,
        }
      }
      const base = viewById.value.get(staged.stagedViewId)
      if (base) {
        return {
          ...base,
          nodes: [...base.nodes, ...staged.stagedNodes],
          edges: [...base.edges, ...staged.stagedEdges],
        }
      }
    }
    if (!activeViewId.value) return null
    return viewById.value.get(activeViewId.value) ?? null
  })

  function getViewpointForView(viewId?: string | null) {
    const id = viewId ? viewById.value.get(viewId)?.viewpointId : null
    return viewpoints.value.find((viewpoint) => viewpoint.id === id) ?? null
  }
  const activeViewpoint = computed(() => getViewpointForView(activeViewId.value))
  const highlightViewpointDeviations = ref(localStorage.getItem('ea_viewpoint_deviation_highlight') === 'true')
  watch(highlightViewpointDeviations, (enabled) => {
    localStorage.setItem('ea_viewpoint_deviation_highlight', String(enabled))
  })
  const viewpointElementTypes = computed(() =>
    activeViewpoint.value ? new Set(activeViewpoint.value.elementTypes) : null,
  )
  function allowsViewpointElement(type: ElementType): boolean {
    return viewpointElementTypes.value?.has(type) ?? true
  }
  const viewpointElements = computed(() => elements.value.filter((el) => allowsViewpointElement(el.elementType)))

  let viewpointRefresh = 0
  async function refreshViewpoints(projectId: string) {
    const revision = ++viewpointRefresh
    const definitions = await api.listWorkspaceViewpoints(projectId)
    if (revision === viewpointRefresh && project.value?.id === projectId) viewpoints.value = definitions
  }


  const activeViewNodeById = computed(() => {
    const map = new Map<string, ViewNodeDto>()
    const view = activeView.value
    if (!view) return map
    for (const node of view.nodes) {
      map.set(node.id, node)
    }
    return map
  })

  function getAiDraftNodeStatus(nodeId: string): 'existing' | 'new' | null {
    const meta = stagedAiDraft.value?.nodeMetaById[nodeId]
    if (!meta) return null
    return meta.isExisting ? 'existing' : 'new'
  }

  const selectedElement = computed<ModelElementDto | null>(() => {
    if (!selectedElementId.value) return null
    return elementById.value.get(selectedElementId.value) ?? null
  })

  const selectedNode = computed<ViewNodeDto | null>(() => {
    if (!selectedNodeId.value) return null
    return activeViewNodeById.value.get(selectedNodeId.value) ?? null
  })

  const selectedEdge = computed<ViewEdgeDto | null>(() => {
    if (!activeView.value || !selectedEdgeId.value) return null
    return activeView.value.edges.find((e) => e.id === selectedEdgeId.value) ?? null
  })

  const selectedRelationship = computed<ModelRelationshipDto | null>(() => {
    if (selectedEdge.value) {
      return relationshipById.value.get(selectedEdge.value.relationshipId) ?? null
    }
    if (selectedRelationshipId.value) {
      return relationshipById.value.get(selectedRelationshipId.value) ?? null
    }
    return null
  })

  function commentTargetKey(targetType: CommentTargetType, targetId: string): string {
    return `${targetType}:${targetId}`
  }

  const openCommentCountByTarget = computed(() => {
    const map = new Map<string, number>()
    if (!canComment.value) return map
    for (const c of comments.value) {
      if (c.parentCommentId === null && !c.isResolved) {
        const k = commentTargetKey(c.targetType, c.targetId)
        map.set(k, (map.get(k) ?? 0) + 1)
      }
    }
    return map
  })

  const totalCommentCountByTarget = computed(() => {
    const map = new Map<string, number>()
    if (!canComment.value) return map
    for (const c of comments.value) {
      if (c.parentCommentId === null) {
        const k = commentTargetKey(c.targetType, c.targetId)
        map.set(k, (map.get(k) ?? 0) + 1)
      }
    }
    return map
  })

  const openProjectCommentCount = computed(() => {
    if (!canComment.value) return 0
    return comments.value.filter((c) => c.parentCommentId === null && !c.isResolved).length
  })

  const openActiveViewCommentCount = computed(() => {
    if (!canComment.value || !activeView.value) return 0
    const view = activeView.value
    const elIds = new Set(view.nodes.map((n) => n.elementId))
    const relIds = new Set(view.edges.map((e) => e.relationshipId))
    return comments.value.filter((c) => {
      if (c.parentCommentId !== null || c.isResolved) return false
      if (c.targetType === 'View') return c.targetId === view.id
      if (c.targetType === 'Element') return elIds.has(c.targetId)
      if (c.targetType === 'Relationship') return relIds.has(c.targetId)
      return false
    }).length
  })

  function getOpenCommentCount(targetType: CommentTargetType, targetId: string): number {
    if (!canComment.value) return 0
    return openCommentCountByTarget.value.get(commentTargetKey(targetType, targetId)) ?? 0
  }

  function getTotalCommentCount(targetType: CommentTargetType, targetId: string): number {
    if (!canComment.value) return 0
    return totalCommentCountByTarget.value.get(commentTargetKey(targetType, targetId)) ?? 0
  }

  function getCommentsForTarget(targetType: CommentTargetType, targetId: string): CommentDto[] {
    if (!canComment.value) return []
    return comments.value
      .filter((c) => c.targetType === targetType && c.targetId === targetId)
      .sort((a, b) => a.createdAt.localeCompare(b.createdAt) || a.id.localeCompare(b.id))
  }

  const isEmpty = computed(() => {
    return (
      modelRoots.value.length === 0 &&
      packages.value.length === 0 &&
      elements.value.length === 0 &&
      views.value.length === 0
    )
  })

  const collaboratorsInActiveView = computed(() => {
    if (!activeViewId.value) return []
    return presenceUsers.value.filter((u) => u.viewId === activeViewId.value)
  })

  function getModelRootForPackage(packageId: string): ModelRootDto | undefined {
    const pkg = packageById.value.get(packageId)
    if (!pkg) return undefined
    return modelRootById.value.get(pkg.modelRootId)
  }

  function getPackagePathSegments(packageId: string): string[] {
    const segments: string[] = []
    let current = packageById.value.get(packageId)
    const visited = new Set<string>()
    while (current && !visited.has(current.id)) {
      visited.add(current.id)
      segments.unshift(current.name)
      current = current.parentPackageId
        ? packageById.value.get(current.parentPackageId)
        : undefined
    }
    const root = getModelRootForPackage(packageId)
    if (root) {
      segments.unshift(root.name)
    }
    return segments
  }

  function getPackagePathLabel(packageId: string): string {
    return getPackagePathSegments(packageId).join(' / ')
  }

  function getViewsForElement(elementId: string): DiagramViewDto[] {
    return views.value.filter((v) => v.nodes.some((n) => n.elementId === elementId))
  }

  function getRelationshipsForElement(elementId: string): EnrichedRelationship[] {
    const el = elementById.value.get(elementId)
    const result: EnrichedRelationship[] = []

    for (const rel of relationships.value) {
      if (rel.sourceElementId === elementId) {
        const target = elementById.value.get(rel.targetElementId ?? '')
        result.push({
          relationship: rel,
          direction: 'outgoing',
          otherElement: target,
          isCrossNotation: isCrossNotationRelationship(el?.elementType, target?.elementType),
          otherElementViews: target ? getViewsForElement(target.id) : [],
        })
      } else if (rel.targetElementId === elementId) {
        const source = elementById.value.get(rel.sourceElementId ?? '')
        result.push({
          relationship: rel,
          direction: 'incoming',
          otherElement: source,
          isCrossNotation: isCrossNotationRelationship(source?.elementType, el?.elementType),
          otherElementViews: source ? getViewsForElement(source.id) : [],
        })
      }
    }

    return result
  }

  function hasCrossNotationLinks(elementId: string): boolean {
    const el = elementById.value.get(elementId)
    if (!el) return false
    return relationships.value.some((rel) => {
      if (rel.sourceElementId === elementId) {
        const target = elementById.value.get(rel.targetElementId ?? '')
        return isCrossNotationRelationship(el.elementType, target?.elementType)
      }
      if (rel.targetElementId === elementId) {
        const source = elementById.value.get(rel.sourceElementId ?? '')
        return isCrossNotationRelationship(source?.elementType, el.elementType)
      }
      return false
    })
  }

  function nextPlacementCoords(viewId: string): { x: number; y: number } {
    const view = viewById.value.get(viewId)
    if (!view || view.nodes.length === 0) {
      return { x: 100, y: 100 }
    }
    const idx = view.nodes.length
    const col = idx % 3
    const row = Math.floor(idx / 3)
    const baseX = 90 + col * 290
    const baseY = 90 + row * 170

    // Avoid exact overlap with existing node positions
    let x = baseX
    let y = baseY
    let guard = 0
    while (
      guard < 25 &&
      view.nodes.some((n) => Math.abs(n.x - x) < 40 && Math.abs(n.y - y) < 40)
    ) {
      x += 45
      y += 35
      guard++
    }
    return { x, y }
  }

  // Upsert helpers (idempotent across REST + SignalR)
  function upsertModelRoot(root: ModelRootDto) {
    const idx = modelRoots.value.findIndex((r) => r.id === root.id)
    if (idx >= 0) modelRoots.value[idx] = root
    else modelRoots.value.push(root)
    modelRoots.value.sort((a, b) => a.sortOrder - b.sortOrder || a.name.localeCompare(b.name))
  }

  function removeModelRootLocal(modelRootId: string) {
    modelRoots.value = modelRoots.value.filter((r) => r.id !== modelRootId)
    const removedPkgIds = new Set(
      packages.value.filter((p) => p.modelRootId === modelRootId).map((p) => p.id),
    )
    packages.value = packages.value.filter((p) => p.modelRootId !== modelRootId)
    const removedElIds = new Set(
      elements.value.filter((e) => removedPkgIds.has(e.packageId)).map((e) => e.id),
    )
    elements.value = elements.value.filter((e) => !removedPkgIds.has(e.packageId))
    const removedRelIds = relationshipIdsIncludingDependents(
      relationships.value
        .filter((r) => removedElIds.has(r.sourceElementId ?? '') || removedElIds.has(r.targetElementId ?? ''))
        .map((r) => r.id),
    )
    const removedViewIds = new Set(
      views.value.filter((v) => removedPkgIds.has(v.packageId)).map((v) => v.id),
    )
    relationships.value = relationships.value.filter(
      (r) => !removedRelIds.has(r.id),
    )
    views.value = views.value.filter((v) => !removedPkgIds.has(v.packageId))
    comments.value = comments.value.filter(
      (c) =>
        !(c.targetType === 'Element' && removedElIds.has(c.targetId)) &&
        !(c.targetType === 'Relationship' && removedRelIds.has(c.targetId)) &&
        !(c.targetType === 'View' && removedViewIds.has(c.targetId)),
    )
    if (selectedRelationshipId.value && removedRelIds.has(selectedRelationshipId.value)) {
      selectedRelationshipId.value = null
    }
    for (const v of views.value) {
      const removedNodeIds = new Set(
        v.nodes.filter((n) => removedElIds.has(n.elementId)).map((n) => n.id),
      )
      v.nodes = v.nodes.filter((n) => !removedElIds.has(n.elementId))
      removeViewEdgesLocal(v, v.edges.filter((edge) =>
        removedRelIds.has(edge.relationshipId) || removedNodeIds.has(edge.sourceNodeId ?? '') ||
        removedNodeIds.has(edge.targetNodeId ?? ''),
      ).map((edge) => edge.id))
    }
    if (project.value?.defaultViewId && removedViewIds.has(project.value.defaultViewId)) {
      project.value = { ...project.value, defaultViewId: null }
    }
    if (activeViewId.value && !views.value.some((v) => v.id === activeViewId.value)) {
      const defId = project.value?.defaultViewId
      activeViewId.value =
        defId && views.value.some((v) => v.id === defId) ? defId : (views.value[0]?.id ?? null)
    }
    if (selectedElementId.value && removedElIds.has(selectedElementId.value)) {
      selectedElementId.value = null
      selectedNodeId.value = null
    }
  }

  function upsertPackage(pkg: PackageDto) {
    const idx = packages.value.findIndex((p) => p.id === pkg.id)
    if (idx >= 0) packages.value[idx] = pkg
    else packages.value.push(pkg)
    packages.value.sort((a, b) => a.sortOrder - b.sortOrder || a.name.localeCompare(b.name))
  }

  function removePackageLocal(packageId: string) {
    // Collect descendant package IDs as well
    const toRemove = new Set<string>([packageId])
    let added = true
    while (added) {
      added = false
      for (const p of packages.value) {
        if (p.parentPackageId && toRemove.has(p.parentPackageId) && !toRemove.has(p.id)) {
          toRemove.add(p.id)
          added = true
        }
      }
    }
    packages.value = packages.value.filter((p) => !toRemove.has(p.id))
    const removedElIds = new Set(
      elements.value.filter((e) => toRemove.has(e.packageId)).map((e) => e.id),
    )
    elements.value = elements.value.filter((e) => !toRemove.has(e.packageId))
    cleanupSynchronizationPointsForElements(removedElIds)
    const removedRelIds = relationshipIdsIncludingDependents(
      relationships.value
        .filter((r) => removedElIds.has(r.sourceElementId ?? '') || removedElIds.has(r.targetElementId ?? ''))
        .map((r) => r.id),
    )
    const removedViewIds = new Set(
      views.value.filter((v) => toRemove.has(v.packageId)).map((v) => v.id),
    )
    relationships.value = relationships.value.filter(
      (r) => !removedRelIds.has(r.id),
    )
    views.value = views.value.filter((v) => !toRemove.has(v.packageId))
    comments.value = comments.value.filter(
      (c) =>
        !(c.targetType === 'Element' && removedElIds.has(c.targetId)) &&
        !(c.targetType === 'Relationship' && removedRelIds.has(c.targetId)) &&
        !(c.targetType === 'View' && removedViewIds.has(c.targetId)),
    )
    if (selectedRelationshipId.value && removedRelIds.has(selectedRelationshipId.value)) {
      selectedRelationshipId.value = null
    }
    for (const v of views.value) {
      const removedNodeIds = new Set(
        v.nodes.filter((n) => removedElIds.has(n.elementId)).map((n) => n.id),
      )
      v.nodes = v.nodes.filter((n) => !removedElIds.has(n.elementId))
      removeViewEdgesLocal(v, v.edges.filter((edge) =>
        removedRelIds.has(edge.relationshipId) || removedNodeIds.has(edge.sourceNodeId ?? '') ||
        removedNodeIds.has(edge.targetNodeId ?? ''),
      ).map((edge) => edge.id))
    }
    if (project.value?.defaultViewId && removedViewIds.has(project.value.defaultViewId)) {
      project.value = { ...project.value, defaultViewId: null }
    }
    if (activeViewId.value && !views.value.some((v) => v.id === activeViewId.value)) {
      const defId = project.value?.defaultViewId
      activeViewId.value =
        defId && views.value.some((v) => v.id === defId) ? defId : (views.value[0]?.id ?? null)
    }
    if (selectedElementId.value && removedElIds.has(selectedElementId.value)) {
      selectedElementId.value = null
      selectedNodeId.value = null
    }
  }

  function upsertElement(element: ModelElementDto) {
    const prev = elements.value.find((e) => e.id === element.id)
    const previousReference = prev?.catalogReference
    const incomingReference = element.catalogReference
    if (previousReference && incomingReference && previousReference.entryId === incomingReference.entryId) {
      if (incomingReference.version < previousReference.version ||
          (incomingReference.version === previousReference.version && previousReference.deprecated && !incomingReference.deprecated)) return
    }
    const normalized: ModelElementDto = {
      // Spread-first so new DTO fields are never silently dropped
      ...(prev ?? {}),
      ...element,
      ownerUserId: element.ownerUserId ?? null,
      ownerDisplayName: element.ownerUserId
        ? (element.ownerDisplayName ??
          (prev?.ownerUserId === element.ownerUserId ? prev?.ownerDisplayName : null) ??
          resolveOwnerDisplayName(element.ownerUserId))
        : null,
      notes: element.notes ?? '',
      tags: [...(element.tags || [])],
      stereotype: element.stereotype ?? null,
      attributes: [...(element.attributes || [])],
      operations: [...(element.operations || [])],
      sortOrder: element.sortOrder ?? 0,
    }
    ownershipRevision.value++
    informationFlowRevision.value++
    const idx = elements.value.findIndex((e) => e.id === element.id)
    if (idx >= 0) {
      // Update semantic element in-place without touching any ViewNode coordinates
      elements.value[idx] = normalized
    } else {
      elements.value.push(normalized)
    }
    elements.value.sort(
      (a, b) => (a.sortOrder ?? 0) - (b.sortOrder ?? 0) || a.title.localeCompare(b.title),
    )
    if (isDataElementType(normalized.elementType) || prev?.elementType !== normalized.elementType || normalized.elementType === 'ArchiMate_ApplicationComponent') {
      scheduleDataPortfolioRefresh()
    }
  }

  function relationshipIdsIncludingDependents(roots: string[]): Set<string> {
    return new Set(collectDependents(
      relationships.value, roots, (relationship) => relationship.sourceRelationshipId ?? relationship.targetRelationshipId,
    ).map((relationship) => relationship.id))
  }

  function removeViewEdgesLocal(view: DiagramViewDto, roots: string[]) {
    const removedIds = new Set(dependentViewEdges(view, roots).map((edge) => edge.id))
    view.edges = view.edges.filter((edge) => !removedIds.has(edge.id))
    if (selectedEdgeId.value && removedIds.has(selectedEdgeId.value)) selectedEdgeId.value = null
  }

  function removeElementLocal(elementId: string) {
    ownershipRevision.value++
    informationFlowRevision.value++
    scheduleDataPortfolioRefresh()
    elements.value = elements.value.filter((e) => e.id !== elementId)
    cleanupSynchronizationPointsForElements(new Set([elementId]))
    const removedRelIds = relationshipIdsIncludingDependents(
      relationships.value
        .filter((r) => r.sourceElementId === elementId || r.targetElementId === elementId)
        .map((r) => r.id),
    )
    relationships.value = relationships.value
      .filter((r) => !removedRelIds.has(r.id))
      .map((r) =>
        r.exchangedObjectIds?.includes(elementId)
          ? { ...r, exchangedObjectIds: r.exchangedObjectIds.filter((id) => id !== elementId) }
          : r,
      )
    for (const v of views.value) {
      const removedNodeIds = new Set(
        v.nodes.filter((n) => n.elementId === elementId).map((n) => n.id),
      )
      v.nodes = v.nodes.filter((n) => n.elementId !== elementId)
      removeViewEdgesLocal(v, v.edges.filter((edge) =>
        removedRelIds.has(edge.relationshipId) || removedNodeIds.has(edge.sourceNodeId ?? '') ||
        removedNodeIds.has(edge.targetNodeId ?? ''),
      ).map((edge) => edge.id))
    }
    comments.value = comments.value.filter(
      (c) =>
        !(c.targetType === 'Element' && c.targetId === elementId) &&
        !(c.targetType === 'Relationship' && removedRelIds.has(c.targetId)),
    )
    if (selectedElementId.value === elementId) {
      selectedElementId.value = null
      selectedNodeId.value = null
    }
    if (selectedRelationshipId.value && removedRelIds.has(selectedRelationshipId.value)) {
      selectedRelationshipId.value = null
    }
  }

  let portfolioRefreshTimer: ReturnType<typeof setTimeout> | null = null

  function schedulePortfolioRefresh() {
    scheduleDataPortfolioRefresh()
    if (!project.value || portfolioLoadedProjectId.value !== project.value.id) return
    if (portfolioRefreshTimer) clearTimeout(portfolioRefreshTimer)
    portfolioRefreshTimer = setTimeout(() => {
      portfolioRefreshTimer = null
      if (project.value && portfolioLoadedProjectId.value === project.value.id) {
        void ensurePortfolioLoaded(true).catch(() => {})
      }
    }, 250)
  }

  function upsertRelationship(rel: ModelRelationshipDto) {
    ownershipRevision.value++
    informationFlowRevision.value++
    const idx = relationships.value.findIndex((r) => r.id === rel.id)
    if (idx >= 0) {
      const existing = relationships.value[idx]
      // Spread-first so future DTO fields are never silently dropped
      relationships.value[idx] = {
        ...existing,
        ...rel,
        exchangedObjectIds:
          rel.exchangedObjectIds !== undefined
            ? [...rel.exchangedObjectIds]
            : [...(existing.exchangedObjectIds ?? [])],
      }
    } else {
      relationships.value.push({
        ...rel,
        exchangedObjectIds: [...(rel.exchangedObjectIds ?? [])],
      })
    }
    schedulePortfolioRefresh()
  }

  function removeRelationshipLocal(relationshipId: string) {
    ownershipRevision.value++
    informationFlowRevision.value++
    const removedIds = relationshipIdsIncludingDependents([relationshipId])
    relationships.value = relationships.value.filter((rel) => !removedIds.has(rel.id))
    comments.value = comments.value.filter(
      (comment) => !(comment.targetType === 'Relationship' && removedIds.has(comment.targetId)),
    )
    if (selectedRelationshipId.value && removedIds.has(selectedRelationshipId.value)) {
      selectedRelationshipId.value = null
    }
    for (const view of views.value) {
      removeViewEdgesLocal(view, view.edges.filter((edge) => removedIds.has(edge.relationshipId)).map((edge) => edge.id))
    }
    schedulePortfolioRefresh()
  }

  function upsertView(view: DiagramViewDto) {
    ownershipRevision.value++
    const idx = views.value.findIndex((v) => v.id === view.id)
    if (idx >= 0) {
      const existing = views.value[idx]
      // Spread-first so future DTO fields are never silently dropped on partial/SignalR updates
      views.value[idx] = {
        ...existing,
        ...view,
        ownerUserId: view.ownerUserId ?? null,
        ownerDisplayName: view.ownerUserId
          ? (view.ownerDisplayName ??
            (existing.ownerUserId === view.ownerUserId ? existing.ownerDisplayName : null) ??
            resolveOwnerDisplayName(view.ownerUserId))
          : null,
        shortCode: view.shortCode || existing.shortCode,
        sortOrder: view.sortOrder ?? existing.sortOrder ?? 0,
        status: view.status ?? existing.status ?? 'Draft',
        isLocked: view.isLocked ?? existing.isLocked ?? false,
        // Preserve existing nodes/edges if update payload omits or has them
        nodes: Array.isArray(view.nodes) && view.nodes.length > 0 ? view.nodes : existing.nodes,
        edges: Array.isArray(view.edges) && view.edges.length > 0 ? view.edges : existing.edges,
      }
    } else {
      views.value.push({
        ...view,
        sortOrder: view.sortOrder ?? 0,
        status: view.status ?? 'Draft',
        isLocked: view.isLocked ?? false,
        nodes: view.nodes ?? [],
        edges: view.edges ?? [],
      })
    }
    views.value.sort(
      (a, b) => (a.sortOrder ?? 0) - (b.sortOrder ?? 0) || a.name.localeCompare(b.name),
    )
  }

  function removeViewLocal(viewId: string) {
    ownershipRevision.value++
    views.value = views.value.filter((v) => v.id !== viewId)
    comments.value = comments.value.filter(
      (c) => !(c.targetType === 'View' && c.targetId === viewId),
    )
    if (project.value?.defaultViewId === viewId) {
      project.value = { ...project.value, defaultViewId: null }
    }
    if (activeViewId.value === viewId) {
      const defId = project.value?.defaultViewId
      activeViewId.value =
        defId && views.value.some((v) => v.id === defId) ? defId : (views.value[0]?.id ?? null)
      selectedNodeId.value = null
      selectedEdgeId.value = null
      void collaborationClient.setActiveView(activeViewId.value)
    }
  }

  function upsertComment(comment: CommentDto) {
    if (!canComment.value) return
    const idx = comments.value.findIndex((c) => c.id === comment.id)
    if (idx >= 0) {
      comments.value[idx] = comment
    } else {
      comments.value.push(comment)
    }
  }

  function removeCommentLocal(commentId: string) {
    comments.value = comments.value.filter(
      (c) => c.id !== commentId && c.parentCommentId !== commentId,
    )
  }

  function upsertViewNode(node: ViewNodeDto) {
    const view = views.value.find((v) => v.id === node.viewId)
    if (!view) return
    const normalized: ViewNodeDto = {
      ...node,
      parentNodeId: node.parentNodeId ?? null,
    }
    const idx = view.nodes.findIndex((n) => n.id === node.id)
    if (idx >= 0) {
      view.nodes[idx] = { ...view.nodes[idx], ...normalized }
    } else {
      view.nodes.push(normalized)
      ownershipRevision.value++
    }
  }

  function applyRemoteNodeMove(node: ViewNodeDto) {
    // Do not fight an active local drag on the same node
    if (draggingNodeIds.value.has(node.id)) return
    const view = views.value.find((v) => v.id === node.viewId)
    if (!view) return
    const existing = view.nodes.find((n) => n.id === node.id)
    if (existing) {
      existing.x = node.x
      existing.y = node.y
      if (node.width) existing.width = node.width
      if (node.height) existing.height = node.height
      if ('parentNodeId' in node) existing.parentNodeId = node.parentNodeId ?? null
    } else {
      view.nodes.push({ ...node, parentNodeId: node.parentNodeId ?? null })
    }
  }

  function removeViewNodeLocal(viewId: string, nodeId: string) {
    ownershipRevision.value++
    const view = views.value.find((v) => v.id === viewId)
    if (!view) return
    const removed = view.nodes.find((n) => n.id === nodeId)
    if (removed) {
      // Promote any direct children locally preserving visual coordinates
      for (const child of view.nodes) {
        if (child.parentNodeId === nodeId) {
          child.parentNodeId = removed.parentNodeId ?? null
          child.x += removed.x
          child.y += removed.y
        }
      }
    }
    view.nodes = view.nodes.filter((n) => n.id !== nodeId)
    removeViewEdgesLocal(view, view.edges
      .filter((edge) => edge.sourceNodeId === nodeId || edge.targetNodeId === nodeId)
      .map((edge) => edge.id))
    if (selectedNodeId.value === nodeId) {
      selectedNodeId.value = null
    }
  }

  function upsertViewEdge(edge: ViewEdgeDto) {
    const view = views.value.find((v) => v.id === edge.viewId)
    if (!view) return
    const normalized: ViewEdgeDto = {
      ...edge,
      sourceHandle: edge.sourceHandle ?? null,
      targetHandle: edge.targetHandle ?? null,
      waypoints: edge.waypoints ? edge.waypoints.map((wp) => ({ x: wp.x, y: wp.y })) : [],
    }
    const idx = view.edges.findIndex((e) => e.id === edge.id)
    if (idx >= 0) view.edges[idx] = { ...view.edges[idx], ...normalized }
    else view.edges.push(normalized)
  }

  function applyRemoteEdgeUpdate(edge: ViewEdgeDto) {
    if (draggingEdgeId.value === edge.id) return
    upsertViewEdge(edge)
  }

  function removeViewEdgeLocal(viewId: string, edgeId: string) {
    const view = views.value.find((v) => v.id === viewId)
    if (!view) return
    removeViewEdgesLocal(view, [edgeId])
  }

  function applyProjectUpdated(updated: ProjectUpdatedEventDto) {
    if (!project.value || project.value.id !== updated.id) return
    project.value = {
      ...project.value,
      name: updated.name,
      description: updated.description,
      defaultViewId: updated.defaultViewId ?? null,
    }
  }

  function applyTreeReordered(evt: TreeReorderedEventDto) {
    if (!project.value || project.value.id !== evt.projectId) return
    const orderIndex = new Map<string, number>()
    evt.orderedIds.forEach((id, idx) => orderIndex.set(id, idx))

    if (evt.itemType === 'ModelRoot') {
      for (const root of modelRoots.value) {
        const idx = orderIndex.get(root.id)
        if (idx !== undefined) root.sortOrder = idx
      }
      modelRoots.value.sort((a, b) => a.sortOrder - b.sortOrder || a.name.localeCompare(b.name))
      return
    }

    if (evt.itemType === 'Package') {
      const targetRootId =
        evt.targetModelRootId ??
        (evt.targetPackageId ? packageById.value.get(evt.targetPackageId)?.modelRootId ?? null : null)

      for (const pkg of packages.value) {
        const idx = orderIndex.get(pkg.id)
        if (idx !== undefined) {
          const rootChanged = Boolean(targetRootId && pkg.modelRootId !== targetRootId)
          pkg.parentPackageId = evt.targetPackageId ?? null
          pkg.sortOrder = idx
          if (rootChanged && targetRootId) {
            // Update modelRootId for pkg and all its descendants
            const queue = [pkg.id]
            const seen = new Set<string>(queue)
            pkg.modelRootId = targetRootId
            while (queue.length > 0) {
              const cur = queue.shift()!
              for (const child of packages.value) {
                if (child.parentPackageId === cur && !seen.has(child.id)) {
                  seen.add(child.id)
                  child.modelRootId = targetRootId
                  queue.push(child.id)
                }
              }
            }
          }
        }
      }
      packages.value.sort((a, b) => a.sortOrder - b.sortOrder || a.name.localeCompare(b.name))
      return
    }

    if (evt.itemType === 'View' && evt.targetPackageId) {
      for (const view of views.value) {
        const idx = orderIndex.get(view.id)
        if (idx !== undefined) {
          view.packageId = evt.targetPackageId
          view.sortOrder = idx
        }
      }
      views.value.sort(
        (a, b) => (a.sortOrder ?? 0) - (b.sortOrder ?? 0) || a.name.localeCompare(b.name),
      )
      return
    }

    if (evt.itemType === 'Element' && evt.targetPackageId) {
      for (const el of elements.value) {
        const idx = orderIndex.get(el.id)
        if (idx !== undefined) {
          el.packageId = evt.targetPackageId
          el.sortOrder = idx
        }
      }
      elements.value.sort(
        (a, b) => (a.sortOrder ?? 0) - (b.sortOrder ?? 0) || a.title.localeCompare(b.title),
      )
    }
  }

  function setExplorerAnchor(anchor: { type: 'Root' | 'Package'; id: string } | null) {
    explorerAnchor.value = anchor
  }

  function toggleModelRootCollapsed(modelRootId: string) {
    collapsedModelRootIds.value[modelRootId] = !collapsedModelRootIds.value[modelRootId]
  }

  function togglePackageExpanded(packageId: string) {
    expandedPackageIds.value[packageId] = !expandedPackageIds.value[packageId]
  }

  function setPackageExpanded(packageId: string, isOpen: boolean) {
    expandedPackageIds.value[packageId] = isOpen
  }

  /** Explorer filters in the shape the pure tree rules need (REQ-IA-02 MO-05). */
  const explorerFilters = computed<ExplorerFilters>(() => ({
    departmentFilter: departmentFilter.value,
    viewStatusFilter: viewStatusFilter.value,
    ownedByMe: ownedByMeFilter.value,
    viewpointActive: activeViewpoint.value !== null,
  }))

  const explorerFilterEnv = computed<ExplorerFilterEnv>(() => ({
    effectiveOwnerTeamId: (packageId) => getEffectivePackageOwner(packageId).teamId,
    editableTeamIds: editableTeamIdSet.value,
    canEdit: canEdit.value,
    isOwnedByMe: isEntityOwnedByMe,
  }))

  /** Packages the explorer shows with the active filters (MO-01); nodes only check membership. */
  const visibleExplorerPackageIds = computed(() =>
    computeVisiblePackageIds(
      { modelRoots: modelRoots.value, packages: packages.value, views: views.value, elements: viewpointElements.value },
      explorerFilters.value,
      explorerFilterEnv.value,
    ),
  )

  /** What the next click on "Eine Ebene aufklappen / zuklappen" would do, taking the active filters into account. */
  const treeLevelPlan = computed<TreeLevelPlan>(() =>
    planTreeLevels(
      {
        modelRoots: modelRoots.value,
        packages: packages.value,
        views: views.value,
        elements: viewpointElements.value,
      },
      {
        collapsedModelRootIds: collapsedModelRootIds.value,
        expandedPackageIds: expandedPackageIds.value,
      },
      explorerFilters.value,
      explorerFilterEnv.value,
    ),
  )
  const canExpandTreeLevel = computed(() => treeLevelPlan.value.expandLevel !== null)
  const canCollapseTreeLevel = computed(() => treeLevelPlan.value.collapseLevel !== null)

  /** Opens all closed nodes of the topmost level that still has closed visible nodes (MO-05). */
  function expandTreeOneLevel() {
    const { expand } = treeLevelPlan.value
    for (const id of expand.rootIds) collapsedModelRootIds.value[id] = false
    for (const id of expand.packageIds) expandedPackageIds.value[id] = true
  }

  /** Closes all open nodes of the lowest level that still has open visible nodes (MO-05). */
  function collapseTreeOneLevel() {
    const { collapse } = treeLevelPlan.value
    for (const id of collapse.rootIds) collapsedModelRootIds.value[id] = true
    for (const id of collapse.packageIds) expandedPackageIds.value[id] = false
  }

  function expandPackageAncestors(packageId: string, includeSelf = true) {
    let cur = packageById.value.get(packageId)
    const visited = new Set<string>()
    let isFirst = true
    while (cur && !visited.has(cur.id)) {
      visited.add(cur.id)
      collapsedModelRootIds.value[cur.modelRootId] = false
      if (!isFirst || includeSelf) {
        expandedPackageIds.value[cur.id] = true
      }
      isFirst = false
      cur = cur.parentPackageId ? packageById.value.get(cur.parentPackageId) : undefined
    }
  }

  function revealInTree(type: 'Package' | 'View' | 'Element', id: string) {
    if (type === 'Package') {
      expandPackageAncestors(id, true)
    } else if (type === 'View') {
      const view = viewById.value.get(id)
      if (view) expandPackageAncestors(view.packageId, true)
    } else if (type === 'Element') {
      const el = elementById.value.get(id)
      if (el) expandPackageAncestors(el.packageId, true)
    }
    revealedTreeItem.value = { type, id, seq: ++revealSeq }
  }

  function isPackageDescendantOf(candidateId: string, ancestorId: string): boolean {
    let cur = packageById.value.get(candidateId)
    const visited = new Set<string>()
    while (cur && !visited.has(cur.id)) {
      if (cur.id === ancestorId) return true
      visited.add(cur.id)
      cur = cur.parentPackageId ? packageById.value.get(cur.parentPackageId) : undefined
    }
    return false
  }

  // Selection & navigation helpers
  function registerCanvasMounted(mounted: boolean) {
    canvasMounted.value = mounted
    if (!mounted) {
      viewSwitchSeq++
      viewSwitchingToId.value = null
    }
  }

  function beginViewLoading(viewId: string | null) {
    viewSwitchingToId.value = viewId
  }

  function finishViewSwitch(viewId?: string | null) {
    if (viewId === undefined || viewId === null || viewSwitchingToId.value === viewId) {
      viewSwitchingToId.value = null
    }
  }

  async function setActiveView(viewId: string | null) {
    const seq = ++viewSwitchSeq
    elementFocus.value = null
    if (viewId === activeViewId.value) {
      viewSwitchingToId.value = null
      if (stagedAiDraft.value && viewId !== stagedAiDraft.value.stagedViewId) {
        stagedAiDraft.value = null
      }
      return
    }

    const targetView = viewId ? viewById.value.get(viewId) : null
    const shouldDefer =
      Boolean(viewId) &&
      canvasMounted.value &&
      canYieldToPaint() &&
      shouldDeferViewSwitch(targetView, activeView.value)

    if (shouldDefer) {
      viewSwitchingToId.value = viewId
      await waitForNextPaint()
      if (seq !== viewSwitchSeq) return
    } else {
      viewSwitchingToId.value = null
    }

    if (stagedAiDraft.value && viewId !== stagedAiDraft.value.stagedViewId) {
      stagedAiDraft.value = null
    }
    activeViewId.value = viewId
    selectedEdgeId.value = null
    selectedRelationshipId.value = null
    if (viewId && selectedElementId.value) {
      const view = viewById.value.get(viewId)
      const keepSelectedNode =
        selectedNodeId.value &&
        view?.nodes.some((n) => n.id === selectedNodeId.value && n.elementId === selectedElementId.value)
      if (!keepSelectedNode) {
        const matchingNode = view?.nodes.find((n) => n.elementId === selectedElementId.value)
        selectedNodeId.value = matchingNode?.id ?? null
      }
    } else {
      selectedNodeId.value = null
    }
    await collaborationClient.setActiveView(viewId)
  }

  function selectElement(elementId: string | null, nodeId?: string | null) {
    selectedElementId.value = elementId
    selectedEdgeId.value = null
    selectedRelationshipId.value = null
    if (nodeId !== undefined) {
      selectedNodeId.value = nodeId
    } else if (elementId && activeView.value) {
      const matching = activeView.value.nodes.find((n) => n.elementId === elementId)
      selectedNodeId.value = matching?.id ?? null
    } else {
      selectedNodeId.value = null
    }
  }

  function selectEdge(edgeId: string | null) {
    selectedEdgeId.value = edgeId
    if (edgeId) {
      selectedElementId.value = null
      selectedNodeId.value = null
      const edge = activeView.value?.edges.find((e) => e.id === edgeId)
      selectedRelationshipId.value = edge?.relationshipId ?? null
    } else {
      selectedRelationshipId.value = null
    }
  }

  function selectRelationship(relationshipId: string | null) {
    if (!relationshipId) {
      selectedRelationshipId.value = null
      selectedEdgeId.value = null
      return
    }
    selectedElementId.value = null
    selectedNodeId.value = null
    selectedRelationshipId.value = relationshipId
    const matchingEdge = activeView.value?.edges.find((e) => e.relationshipId === relationshipId)
    selectedEdgeId.value = matchingEdge?.id ?? null
  }

  function clearSelection() {
    selectedElementId.value = null
    selectedNodeId.value = null
    selectedEdgeId.value = null
    selectedRelationshipId.value = null
  }

  function setInspectorTab(tab: 'properties' | 'comments' | 'ai' | 'analysis') {
    if (tab === 'comments' && !canComment.value) {
      inspectorTab.value = 'properties'
      return
    }
    inspectorTab.value = tab
  }

  async function openCommentsForTarget(targetType: CommentTargetType, targetId: string) {
    if (!canComment.value) return
    commentsFocusRequest.value = { seq: ++commentsFocusSeq }
    if (targetType === 'View') {
      if (viewById.value.has(targetId)) {
        await setActiveView(targetId)
      }
      clearSelection()
      inspectorTab.value = 'comments'
      return
    }
    if (targetType === 'Element') {
      const nodeInActive = activeView.value?.nodes.find((n) => n.elementId === targetId)
      if (nodeInActive) {
        selectElement(targetId, nodeInActive.id)
      } else {
        const viewsWithEl = getViewsForElement(targetId)
        if (viewsWithEl.length > 0) {
          await jumpToElementInView(viewsWithEl[0].id, targetId)
        } else {
          selectElement(targetId, null)
        }
      }
      inspectorTab.value = 'comments'
      return
    }
    if (targetType === 'Relationship') {
      const edgeInActive = activeView.value?.edges.find((e) => e.relationshipId === targetId)
      if (edgeInActive) {
        selectEdge(edgeInActive.id)
      } else {
        let foundViewId: string | null = null
        let foundEdgeId: string | null = null
        for (const v of views.value) {
          const match = v.edges.find((e) => e.relationshipId === targetId)
          if (match) {
            foundViewId = v.id
            foundEdgeId = match.id
            break
          }
        }
        if (foundViewId && foundEdgeId) {
          await setActiveView(foundViewId)
          selectEdge(foundEdgeId)
        } else {
          selectRelationship(targetId)
        }
      }
      inspectorTab.value = 'comments'
    }
  }

  async function jumpToElementInView(viewId: string, elementId: string) {
    const node = viewById.value.get(viewId)?.nodes.find((n) => n.elementId === elementId)
    if (!node) return

    const viewChange = setActiveView(viewId)
    selectElement(elementId, node.id)
    elementFocus.value = { viewId, nodeId: node.id }
    await viewChange
  }

  async function focusModelTarget(
    targetType: 'View' | 'Element' | 'Relationship',
    targetId: string,
    openComments = false,
  ) {
    if (openComments && canComment.value) {
      await openCommentsForTarget(targetType, targetId)
      return
    }

    if (targetType === 'View') {
      if (viewById.value.has(targetId)) {
        await setActiveView(targetId)
        clearSelection()
        inspectorTab.value = 'properties'
      }
      return
    }

    if (targetType === 'Element') {
      const nodeInActive = activeView.value?.nodes.find((n) => n.elementId === targetId)
      if (nodeInActive) {
        selectElement(targetId, nodeInActive.id)
      } else {
        const viewsWithEl = getViewsForElement(targetId)
        if (viewsWithEl.length > 0) {
          await jumpToElementInView(viewsWithEl[0].id, targetId)
        } else {
          selectElement(targetId, null)
        }
      }
      inspectorTab.value = 'properties'
      return
    }

    if (targetType === 'Relationship') {
      const edgeInActive = activeView.value?.edges.find((e) => e.relationshipId === targetId)
      if (edgeInActive) {
        selectEdge(edgeInActive.id)
      } else {
        let foundViewId: string | null = null
        let foundEdgeId: string | null = null
        for (const v of views.value) {
          const match = v.edges.find((e) => e.relationshipId === targetId)
          if (match) {
            foundViewId = v.id
            foundEdgeId = match.id
            break
          }
        }
        if (foundViewId && foundEdgeId) {
          await setActiveView(foundViewId)
          selectEdge(foundEdgeId)
        } else {
          selectRelationship(targetId)
        }
      }
      inspectorTab.value = 'properties'
    }
  }

  // Load workspace & connect SignalR
  async function fetchWorkspaceData(
    projectId: string,
    preserveSelection = false,
    preferredViewId?: string | null,
  ) {
    const ws = await api.getWorkspace(projectId)
    project.value = ws.project
    viewpoints.value = ws.viewpoints ?? []
    viewpointTenantId.value = ws.tenantId ?? null
    canManageViewpoints.value = ws.canManageViewpoints ?? false
    const auth = useAuthStore()
    if (
      ws.project.teamId &&
      auth.activeTeamId !== ws.project.teamId &&
      auth.memberships.some((m) => m.teamId === ws.project.teamId)
    ) {
      auth.setActiveTeamId(ws.project.teamId)
    }
    modelRoots.value = [...ws.modelRoots].sort(
      (a, b) => a.sortOrder - b.sortOrder || a.name.localeCompare(b.name),
    )
    packages.value = [...ws.packages].sort(
      (a, b) => a.sortOrder - b.sortOrder || a.name.localeCompare(b.name),
    )
    elements.value = ws.elements
      .map((e) => ({
        ...e,
        notes: e.notes ?? '',
        tags: [...(e.tags || [])],
        stereotype: e.stereotype ?? null,
        attributes: [...(e.attributes || [])],
        operations: [...(e.operations || [])],
        sortOrder: e.sortOrder ?? 0,
      }))
      .sort((a, b) => (a.sortOrder ?? 0) - (b.sortOrder ?? 0) || a.title.localeCompare(b.title))
    relationships.value = [...ws.relationships]
    views.value = ws.views
      .map((v) => ({
        ...v,
        shortCode: v.shortCode ?? '',
        sortOrder: v.sortOrder ?? 0,
        nodes: [...(v.nodes || [])],
        edges: (v.edges || []).map((e) => ({
          ...e,
          sourceHandle: e.sourceHandle ?? null,
          targetHandle: e.targetHandle ?? null,
          waypoints: e.waypoints ? e.waypoints.map((wp) => ({ x: wp.x, y: wp.y })) : [],
        })),
      }))
      .sort((a, b) => (a.sortOrder ?? 0) - (b.sortOrder ?? 0) || a.name.localeCompare(b.name))
    comments.value = canComment.value ? [...(ws.comments ?? [])] : []
    mentionableUsers.value = canComment.value ? [...(ws.mentionableUsers ?? [])] : []
    teamShares.value = [...(ws.teamShares ?? [])]
    participatingTeams.value = [...(ws.participatingTeams ?? [])]
    assignableOwners.value = canEdit.value ? [...(ws.assignableOwners ?? [])] : []
    synchronizationPoints.value = []
    for (const sp of ws.synchronizationPoints ?? []) upsertSynchronizationPoint(sp)
    ownershipRevision.value++
    if (!canComment.value) {
      inspectorTab.value = 'properties'
    }

    if (preferredViewId && views.value.some((v) => v.id === preferredViewId)) {
      activeViewId.value = preferredViewId
    } else if (
      !preserveSelection ||
      !activeViewId.value ||
      !views.value.some((v) => v.id === activeViewId.value)
    ) {
      const defaultViewId = project.value?.defaultViewId
      if (defaultViewId && views.value.some((v) => v.id === defaultViewId)) {
        activeViewId.value = defaultViewId
      } else {
        activeViewId.value = views.value[0]?.id ?? null
      }
    }
    if (!preserveSelection) {
      selectedElementId.value = null
      selectedNodeId.value = null
      selectedEdgeId.value = null
      selectedRelationshipId.value = null
      expandedPackageIds.value = {}
      collapsedModelRootIds.value = {}
      explorerAnchor.value = null
      revealedTreeItem.value = null
    }
  }

  /**
   * Applies a live effective-permission change without reloading the model: role-derived computed flags
   * (canEdit/canComment/canEditPackage) follow `project.currentUserRole`, role-gated data is replaced or dropped.
   */
  function applyAccessSnapshot(snapshot: ProjectAccessSnapshotDto) {
    if (!project.value || project.value.id !== snapshot.projectId) return
    const wasEditor = canEdit.value
    const previousRole = project.value.currentUserRole
    project.value = {
      ...project.value,
      currentUserRole: snapshot.currentUserRole,
      canManageProject: snapshot.canManageProject,
      editableTeamIds: [...snapshot.editableTeamIds],
    }
    comments.value = canComment.value ? [...snapshot.comments] : []
    mentionableUsers.value = canComment.value ? [...snapshot.mentionableUsers] : []
    assignableOwners.value = canEdit.value ? [...snapshot.assignableOwners] : []
    if (!canComment.value && inspectorTab.value === 'comments') {
      inspectorTab.value = 'properties'
    }
    if (wasEditor && !canEdit.value) {
      discardAiDraft()
      undo.clear()
    }
    if (previousRole !== snapshot.currentUserRole) {
      useToastStore().push(
        `Deine Rolle in diesem Workspace wurde geändert: ${TEAM_ROLE_LABELS[snapshot.currentUserRole] ?? snapshot.currentUserRole}.`,
        'info',
        6000,
      )
    }
  }

  let accessRefreshSeq = 0

  /** Re-reads the current user's effective workspace access (after `ProjectAccessChanged` or a reconnect). */
  async function refreshProjectAccess(projectId: string) {
    if (project.value?.id !== projectId) return
    const seq = ++accessRefreshSeq
    try {
      const snapshot = await api.getProjectAccess(projectId)
      if (seq !== accessRefreshSeq) return
      applyAccessSnapshot(snapshot)
    } catch (err) {
      if (seq !== accessRefreshSeq) return
      if (err instanceof ApiError && err.status === 404 && project.value?.id === projectId) {
        // Access was removed entirely (e.g. while disconnected): reuse the existing revoke flow.
        accessRevoked.value = true
      }
      // Other errors are transient; the next event or reconnect retries.
    }
    // Team role badges in the header/team switcher derive from the session user.
    void useAuthStore().refreshMe().catch(() => {})
  }

  let mentionRefreshSeq = 0

  /** Reloads @mention suggestions after another member's role or membership changed. */
  async function refreshMentionableUsers(projectId: string) {
    if (project.value?.id !== projectId || !canComment.value) return
    const seq = ++mentionRefreshSeq
    try {
      const users = await api.getMentionableUsers(projectId)
      if (seq !== mentionRefreshSeq || project.value?.id !== projectId || !canComment.value) return
      mentionableUsers.value = users
    } catch {
      // Ignore: a 403/404 here is followed by ProjectAccessChanged / AccessRevoked for this user.
    }
  }

  function buildCollaborationHandlers(): CollaborationHandlers {
    return {
      onStatusChange: (status) => {
        connectionStatus.value = status
      },
      onPresenceUpdated: (users) => {
        presenceUsers.value = users
      },
      onModelRootCreated: (root) => upsertModelRoot(root),
      onModelRootDeleted: (id) => removeModelRootLocal(id),
      onPackageCreated: (pkg) => upsertPackage(pkg),
      onPackageUpdated: (pkg) => upsertPackage(pkg),
      onPackageDeleted: (id) => removePackageLocal(id),
      onElementCreated: (el) => upsertElement(el),
      onElementUpdated: (el) => upsertElement(el),
      onElementDeleted: (id) => removeElementLocal(id),
      onRelationshipCreated: (rel) => upsertRelationship(rel),
      onRelationshipUpdated: (rel) => upsertRelationship(rel),
      onRelationshipDeleted: (id) => removeRelationshipLocal(id),
      onViewCreated: (v) => upsertView(v),
      onViewUpdated: (v) => upsertView(v),
      onViewDeleted: (id) => removeViewLocal(id),
      onViewNodeAdded: (node) => upsertViewNode(node),
      onViewNodeMoved: (node) => applyRemoteNodeMove(node),
      onViewNodeRemoved: ({ viewId, nodeId }) => removeViewNodeLocal(viewId, nodeId),
      onViewEdgeAdded: (edge) => upsertViewEdge(edge),
      onViewEdgeUpdated: (edge) => applyRemoteEdgeUpdate(edge),
      onViewEdgeRemoved: ({ viewId, edgeId }) => removeViewEdgeLocal(viewId, edgeId),
      onProjectUpdated: (updated) => applyProjectUpdated(updated),
      onProjectSharesUpdated: async (evt: ProjectSharesUpdatedEventDto) => {
        if (project.value?.id !== evt.projectId) return
        teamShares.value = [...evt.shares]
        participatingTeams.value = [...evt.participatingTeams]
        try {
          await fetchWorkspaceData(evt.projectId, true)
        } catch {
          // Ignore transient refresh failure
        }
      },
      onTreeReordered: (evt) => applyTreeReordered(evt),
      onViewpointsChanged: () => {
        const id = project.value?.id
        if (id) void refreshViewpoints(id).catch(() => {})
      },
      onCatalogChanged: () => {
        catalogRevision.value++
        informationFlowRevision.value++
      },
      onProjectImported: async (importedProjectId) => {
        if (project.value?.id === importedProjectId) {
          undo.clear()
          await fetchWorkspaceData(importedProjectId, false)
          await collaborationClient.setActiveView(activeViewId.value)
          if (portfolioLoadedProjectId.value === importedProjectId) {
            await ensurePortfolioLoaded(true).catch(() => {})
          }
          informationFlowRevision.value++
        }
      },
      onAccessRevoked: (revokedProjectId) => {
        if (project.value?.id === revokedProjectId) {
          undo.clear()
          accessRevoked.value = true
        }
      },
      onProjectAccessChanged: (evt) => {
        void refreshProjectAccess(evt.projectId)
        // Mentions of a workspace disappear when downgraded to Viewer and reappear on upgrade (R-01).
        useInboxStore().applyAccessChange(evt)
      },
      onMentionableUsersChanged: (changedProjectId) => refreshMentionableUsers(changedProjectId),
      onReconnected: (reconnectedProjectId) => {
        // A deployment restarts the backend: check whether a newer frontend is available (REQ-SYS-01).
        useAppUpdateStore().requestCheck()
        void refreshViewpoints(reconnectedProjectId).catch(() => {})
        return refreshProjectAccess(reconnectedProjectId)
      },
      onCommentCreated: (comment) => upsertComment(comment),
      onCommentUpdated: (comment) => upsertComment(comment),
      onCommentDeleted: (commentId) => removeCommentLocal(commentId),
      onPortfolioConfigUpdated: (evt) => applyPortfolioConfigUpdated(evt),
      onPortfolioAssessmentUpdated: (evt) => applyPortfolioAssessmentUpdated(evt),
      onPortfolioTechnologyUpdated: (evt) => applyPortfolioTechnologyUpdated(evt),
      onPortfolioElementReviewUpdated: (evt) => applyPortfolioElementReviewUpdated(evt),
      onPortfolioCapabilityUpdated: (evt) => applyPortfolioCapabilityUpdated(evt),
      onPortfolioDataUpdated: (evt) => applyPortfolioDataUpdated(evt),
      onSynchronizationPointUpdated: (dto) => {
        upsertSynchronizationPoint(dto)
        useInboxStore().invalidateTasks()
      },
      onSynchronizationPointDeleted: (evt) => {
        removeSynchronizationPointLocal(evt)
        useInboxStore().invalidateTasks()
      },
    }
  }

  async function loadProject(projectId: string, initialViewId?: string | null) {
    if (project.value?.id !== projectId) {
      resetAreaState()
      undo.clear()
    }
    loading.value = true
    error.value = null
    accessRevoked.value = false
    try {
      await fetchWorkspaceData(projectId, false, initialViewId)

      const auth = useAuthStore()
      await collaborationClient.connect(
        projectId,
        () => auth.getValidHubTicket(),
        buildCollaborationHandlers(),
        activeViewId.value,
      )
    } catch (err) {
      error.value = err instanceof Error ? err.message : 'Workspace konnte nicht geladen werden.'
      throw err
    } finally {
      loading.value = false
    }
  }

  let reconnectInFlight: Promise<boolean> | null = null

  /**
   * Non-destructive "Neu verbinden": refreshes workspace data in place (keeping active view, selection,
   * expanded explorer tree, and mounted studio) and re-joins the real-time SignalR room.
   */
  async function reconnectCollaboration(options: { silent?: boolean } = {}): Promise<boolean> {
    const id = project.value?.id
    if (!id) return false
    if (reconnectInFlight) return reconnectInFlight

    reconnectInFlight = (async () => {
      reconnecting.value = true
      connectionStatus.value = 'connecting'
      try {
        await fetchWorkspaceData(id, true, activeViewId.value)
      } catch (err) {
        if (err instanceof ApiError && err.status === 401) {
          // Session expiration is handled globally (clean logout + redirect to login).
          connectionStatus.value = 'disconnected'
          return false
        }
        if (err instanceof ApiError && err.status === 404 && project.value?.id === id) {
          accessRevoked.value = true
          connectionStatus.value = 'disconnected'
          return false
        }
        connectionStatus.value = 'disconnected'
        if (!options.silent) {
          useToastStore().error(
            'Verbindung konnte nicht wiederhergestellt werden. Bitte prüfe deine Netzwerkverbindung und versuche es erneut.',
          )
        }
        return false
      }

      if (project.value?.id !== id) {
        return false
      }

      const auth = useAuthStore()
      const connected = await collaborationClient.connect(
        id,
        () => auth.getValidHubTicket(),
        buildCollaborationHandlers(),
        activeViewId.value,
      )

      if (connected === false) {
        connectionStatus.value = 'disconnected'
        if (!options.silent) {
          useToastStore().error(
            'Echtzeit-Synchronisation konnte nicht wiederhergestellt werden. Bitte versuche es erneut.',
          )
        }
        return false
      }

      if (portfolioLoadedProjectId.value === id) {
        void ensurePortfolioLoaded(true).catch(() => {})
      }
      void useInboxStore().ensureConnected().catch(() => {})
      void auth.refreshMe().catch(() => {})
      return true
    })().finally(() => {
      reconnecting.value = false
      reconnectInFlight = null
    })

    return reconnectInFlight
  }

  async function loadProjectByViewCode(shortCode: string) {
    const normalized = shortCode.trim().toLowerCase()
    const loadedView = views.value.find((v) => v.shortCode.toLowerCase() === normalized)
    if (project.value && loadedView) {
      if (activeViewId.value !== loadedView.id) {
        await setActiveView(loadedView.id)
      }
      return
    }

    loading.value = true
    error.value = null
    accessRevoked.value = false
    try {
      const resolved = await api.resolveViewLink(normalized)
      const currentTenant = sessionStorage.getItem('ea_active_tenant_id')
      if (currentTenant && resolved.tenantId !== currentTenant) {
        if (!window.confirm('Diese Ansicht gehört zu einem anderen Mandanten. Mandanten wechseln?')) return
        useAuthStore().setActiveTenantId(resolved.tenantId)
        window.location.reload()
        return
      }
      useAuthStore().setActiveTenantId(resolved.tenantId)
      if (project.value?.id === resolved.projectId && viewById.value.has(resolved.viewId)) {
        if (activeViewId.value !== resolved.viewId) {
          await setActiveView(resolved.viewId)
        }
        loading.value = false
        return
      }
      await loadProject(resolved.projectId, resolved.viewId)
    } catch (err) {
      await unloadProject()
      if (err instanceof ApiError && err.status === 404) {
        error.value =
          'Diese View wurde nicht gefunden oder du hast keine Berechtigung (mind. Rolle Lesen im zugehörigen Team erforderlich).'
      } else {
        error.value = err instanceof Error ? err.message : 'View konnte nicht geladen werden.'
      }
      loading.value = false
      throw err
    }
  }

  async function unloadProject() {
    // Safety net for every way out of a workspace: pending inspector input is saved, never dropped
    await flushInspector()
    undo.clear()
    viewEdgeRoutingCache.clear()
    await collaborationClient.disconnect()
    resetAreaState()
    project.value = null
    viewpoints.value = []
    viewpointTenantId.value = null
    canManageViewpoints.value = false
    modelRoots.value = []
    packages.value = []
    elements.value = []
    relationships.value = []
    views.value = []
    comments.value = []
    mentionableUsers.value = []
    assignableOwners.value = []
    synchronizationPoints.value = []
    ownedByMeFilter.value = false
    ownershipOverview.value = null
    viewSwitchSeq++
    viewSwitchingToId.value = null
    activeViewId.value = null
    elementFocus.value = null
    selectedElementId.value = null
    selectedNodeId.value = null
    selectedEdgeId.value = null
    selectedRelationshipId.value = null
    inspectorTab.value = 'properties'
    presenceUsers.value = []
    connectionStatus.value = 'disconnected'
    inspectorDirty.value = false
    elementEditorRequest.value = null
    elementEditorDirty.value = false
    draggingNodeIds.value = new Set()
    draggingEdgeId.value = null
    draggingTreeElementId.value = null
    draggingTreeItem.value = null
    expandedPackageIds.value = {}
    collapsedModelRootIds.value = {}
    explorerAnchor.value = null
    revealedTreeItem.value = null
    stagedAiDraft.value = null
    portfolioConfig.value = null
    portfolioItemsByElementId.value = {}
    portfolioTechnologiesByElementId.value = {}
    portfolioModelReviewsByElementId.value = {}
    portfolioCapabilityCoverage.value = []
    portfolioCapabilitiesByElementId.value = {}
    if (portfolioRefreshTimer) {
      clearTimeout(portfolioRefreshTimer)
      portfolioRefreshTimer = null
    }
    portfolioLoadedProjectId.value = null
    portfolioLoading.value = false
    dataPortfolio.value = null
    dataPortfolioAxis.value = 'applications'
    dataPortfolioLoadedProjectId.value = null
    dataPortfolioLoading.value = false
    dataPortfolioSeq++
    if (dataPortfolioRefreshTimer) {
      clearTimeout(dataPortfolioRefreshTimer)
      dataPortfolioRefreshTimer = null
    }
    impactRequestSeq++
    impactAnalysis.value = null
    impactLoading.value = false
    impactFocusTargetId.value = null
    consistencyReport.value = null
    consistencyLoading.value = false
  }

  // CRUD actions
  function requireProjectId(): string {
    if (!project.value) throw new Error('Kein Workspace geladen')
    return project.value.id
  }

  async function updateProject(payload: {
    name?: string
    description?: string
    defaultViewId?: string | null
  }): Promise<ProjectSummaryDto> {
    const pid = requireProjectId()
    const prev = project.value
    const inversePatch = prev ? buildProjectInversePatch(prev, payload) : null
    const updated = await api.updateProject(pid, payload)
    project.value = updated

    if (inversePatch) {
      const onlyDefaultView = 'defaultViewId' in payload && Object.keys(payload).length === 1
      const forwardPatch = { ...payload }
      undo.record({
        projectId: pid,
        label: onlyDefaultView ? 'Standard-View geändert' : 'Workspace-Einstellungen geändert',
        context: { area: 'settings' },
        undo: async () => {
          await updateProject(inversePatch)
        },
        redo: async () => {
          await updateProject(forwardPatch)
        },
      })
    }
    return updated
  }

  async function setDefaultView(viewId: string | null): Promise<ProjectSummaryDto> {
    return updateProject({ defaultViewId: viewId })
  }

  async function createModelRoot(name: string, notation: ModelNotation): Promise<ModelRootDto> {
    const created = await api.createModelRoot(requireProjectId(), { name, notation })
    upsertModelRoot(created)
    return created
  }

  async function deleteModelRoot(modelRootId: string): Promise<void> {
    await api.deleteModelRoot(requireProjectId(), modelRootId)
    removeModelRootLocal(modelRootId)
  }

  async function createPackage(payload: {
    modelRootId: string
    parentPackageId?: string | null
    name: string
    description?: string
    ownerTeamId?: string | null
  }): Promise<PackageDto> {
    const created = await api.createPackage(requireProjectId(), payload)
    upsertPackage(created)
    return created
  }

  async function updatePackage(
    packageId: string,
    payload: {
      name?: string
      description?: string
      parentPackageId?: string | null
      ownerTeamId?: string | null
    },
  ): Promise<PackageDto> {
    const pid = requireProjectId()
    const prev = packageById.value.get(packageId)
    const inversePatch = prev ? buildPackageInversePatch(prev, payload) : null
    const updated = await api.updatePackage(pid, packageId, payload)
    upsertPackage(updated)

    if (inversePatch && prev) {
      const forwardPatch = { ...payload }
      undo.record({
        projectId: pid,
        label: `Package „${prev.name}“ geändert`,
        context: { area: 'model' },
        undo: async () => {
          await updatePackage(packageId, inversePatch)
        },
        redo: async () => {
          await updatePackage(packageId, forwardPatch)
        },
      })
    }
    return updated
  }

  async function deletePackage(packageId: string): Promise<void> {
    await api.deletePackage(requireProjectId(), packageId)
    removePackageLocal(packageId)
  }

  async function createElement(payload: {
    packageId: string
    elementType: ElementType
    title: string
    alias?: string
    description?: string
    notes?: string
    externalUrl?: string | null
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
  }): Promise<ModelElementDto> {
    const created = await api.createElement(requireProjectId(), payload)
    upsertElement(created)
    selectElement(created.id, null)
    return created
  }

  async function updateElement(
    elementId: string,
    payload: {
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
    },
  ): Promise<ModelElementDto> {
    const pid = requireProjectId()
    const prev = elementById.value.get(elementId)
    const inversePatch = prev ? buildElementInversePatch(prev, payload) : null
    const updated = await api.updateElement(pid, elementId, payload)
    upsertElement(updated)

    if (inversePatch && prev) {
      const forwardPatch = { ...payload }
      undo.record({
        projectId: pid,
        label: `Eigenschaften von „${prev.title}“`,
        context: { elementId },
        undo: async () => {
          await updateElement(elementId, inversePatch)
        },
        redo: async () => {
          await updateElement(elementId, forwardPatch)
        },
      })
    }
    return updated
  }

  async function deleteElement(elementId: string): Promise<void> {
    await api.deleteElement(requireProjectId(), elementId)
    removeElementLocal(elementId)
  }

  async function createRelationship(payload: {
    sourceElementId?: string
    targetElementId?: string
    sourceRelationshipId?: string
    sourceEdgeId?: string
    targetRelationshipId?: string
    targetEdgeId?: string
    relationshipType: RelationshipType
    name?: string
    description?: string
    viewId?: string
    sourceNodeId?: string
    targetNodeId?: string
    sourceHandle?: EdgeHandleId | null
    targetHandle?: EdgeHandleId | null
    waypoints?: EdgeWaypointDto[]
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
  }) {
    const res = await api.createRelationship(requireProjectId(), payload)
    upsertRelationship(res.relationship)
    if (res.viewEdge) {
      upsertViewEdge(res.viewEdge)
    }
    return res
  }

  async function updateRelationship(
    relationshipId: string,
    payload: {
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
    },
  ): Promise<ModelRelationshipDto> {
    const pid = requireProjectId()
    const prev = relationshipById.value.get(relationshipId)
    const inversePatch = prev ? buildRelationshipInversePatch(prev, payload) : null
    const updated = await api.updateRelationship(pid, relationshipId, payload)
    upsertRelationship(updated)

    if (inversePatch) {
      const forwardPatch = { ...payload }
      undo.record({
        projectId: pid,
        label: 'Beziehung geändert',
        context: { area: 'model' },
        undo: async () => {
          await updateRelationship(relationshipId, inversePatch)
        },
        redo: async () => {
          await updateRelationship(relationshipId, forwardPatch)
        },
      })
    }
    return updated
  }

  async function deleteRelationship(relationshipId: string): Promise<void> {
    await api.deleteRelationship(requireProjectId(), relationshipId)
    removeRelationshipLocal(relationshipId)
  }

  async function createView(payload: {
    packageId: string
    name: string
    viewType: ViewType
    description?: string
    status?: ViewStatus
    viewpointId?: string | null
  }): Promise<DiagramViewDto> {
    const created = await api.createView(requireProjectId(), payload)
    upsertView(created)
    await setActiveView(created.id)
    return created
  }

  async function saveInformationFlowView(
    payload: SaveInformationFlowViewRequest,
  ): Promise<SaveInformationFlowViewResponseDto> {
    const res = await api.saveInformationFlowView(requireProjectId(), payload)
    upsertView(res.view)
    informationFlowRevision.value++
    return res
  }

  async function updateView(
    viewId: string,
    payload: {
      name?: string
      description?: string
      packageId?: string
      sortOrder?: number
      status?: ViewStatus
      isLocked?: boolean
      ownerUserId?: string | null
      viewpointId?: string | null
    },
  ): Promise<DiagramViewDto> {
    const pid = requireProjectId()
    const prev = viewById.value.get(viewId)
    const inversePatch = prev ? buildViewInversePatch(prev, payload) : null
    const updated = await api.updateView(pid, viewId, payload)
    upsertView(updated)

    if (inversePatch && prev) {
      const keys = Object.keys(payload)
      const label =
        keys.length === 1 && 'isLocked' in payload
          ? 'Schreibschutz der View geändert'
          : keys.length === 1 && 'status' in payload
            ? 'View-Status geändert'
            : `View „${prev.name}“ geändert`
      const forwardPatch = { ...payload }
      undo.record({
        projectId: pid,
        label,
        context: { area: 'model', viewId },
        undo: async () => {
          await updateView(viewId, inversePatch)
        },
        redo: async () => {
          await updateView(viewId, forwardPatch)
        },
      })
    }
    return updated
  }

  async function duplicateView(
    viewId: string,
    payload?: { name?: string; packageId?: string },
  ): Promise<DiagramViewDto> {
    const created = await api.duplicateView(requireProjectId(), viewId, payload)
    upsertView(created)
    expandPackageAncestors(created.packageId, true)
    await setActiveView(created.id)
    return created
  }

  async function reorderTreeItems(payload: {
    itemType: TreeItemType
    orderedIds: string[]
    targetPackageId?: string | null
    targetModelRootId?: string | null
  }): Promise<TreeReorderedEventDto> {
    const pid = requireProjectId()
    const capturePreviousReorder = (): Array<{
      itemType: TreeItemType
      orderedIds: string[]
      targetPackageId?: string | null
      targetModelRootId?: string | null
    }> => {
      if (payload.itemType === 'ModelRoot') {
        return [{ itemType: 'ModelRoot', orderedIds: modelRoots.value.map((r) => r.id) }]
      }
      if (payload.itemType === 'Package') {
        const targetPkgId = payload.targetPackageId ?? null
        const targetRootId =
          payload.targetModelRootId ??
          (targetPkgId ? packageById.value.get(targetPkgId)?.modelRootId ?? null : null)
        const prevTargetIds = packages.value
          .filter(
            (p) =>
              (p.parentPackageId ?? null) === targetPkgId &&
              (targetRootId === null || p.modelRootId === targetRootId),
          )
          .map((p) => p.id)

        const movedFromOther = payload.orderedIds
          .map((id) => packageById.value.get(id))
          .find(
            (p) =>
              p &&
              ((p.parentPackageId ?? null) !== targetPkgId ||
                (targetRootId !== null && p.modelRootId !== targetRootId)),
          )

        const steps: Array<{
          itemType: TreeItemType
          orderedIds: string[]
          targetPackageId?: string | null
          targetModelRootId?: string | null
        }> = []
        if (movedFromOther) {
          const srcParent = movedFromOther.parentPackageId ?? null
          const srcRoot = movedFromOther.modelRootId
          const prevSrcIds = packages.value
            .filter((p) => (p.parentPackageId ?? null) === srcParent && p.modelRootId === srcRoot)
            .map((p) => p.id)
          if (prevSrcIds.length > 0) {
            steps.push({
              itemType: 'Package',
              orderedIds: prevSrcIds,
              targetPackageId: srcParent,
              targetModelRootId: srcRoot,
            })
          }
        }
        if (prevTargetIds.length > 0) {
          steps.push({
            itemType: 'Package',
            orderedIds: prevTargetIds,
            targetPackageId: targetPkgId,
            targetModelRootId: targetRootId,
          })
        }
        return steps
      }
      if (payload.itemType === 'View' && payload.targetPackageId) {
        const targetPkgId = payload.targetPackageId
        const prevTargetIds = views.value.filter((v) => v.packageId === targetPkgId).map((v) => v.id)
        const movedFromOther = payload.orderedIds
          .map((id) => viewById.value.get(id))
          .find((v) => v && v.packageId !== targetPkgId)
        const steps: Array<{
          itemType: TreeItemType
          orderedIds: string[]
          targetPackageId?: string | null
        }> = []
        if (movedFromOther) {
          const srcPkgId = movedFromOther.packageId
          const prevSrcIds = views.value.filter((v) => v.packageId === srcPkgId).map((v) => v.id)
          if (prevSrcIds.length > 0) {
            steps.push({ itemType: 'View', orderedIds: prevSrcIds, targetPackageId: srcPkgId })
          }
        }
        if (prevTargetIds.length > 0) {
          steps.push({ itemType: 'View', orderedIds: prevTargetIds, targetPackageId: targetPkgId })
        }
        return steps
      }
      if (payload.itemType === 'Element' && payload.targetPackageId) {
        const targetPkgId = payload.targetPackageId
        const prevTargetIds = elements.value.filter((e) => e.packageId === targetPkgId).map((e) => e.id)
        const movedFromOther = payload.orderedIds
          .map((id) => elementById.value.get(id))
          .find((e) => e && e.packageId !== targetPkgId)
        const steps: Array<{
          itemType: TreeItemType
          orderedIds: string[]
          targetPackageId?: string | null
        }> = []
        if (movedFromOther) {
          const srcPkgId = movedFromOther.packageId
          const prevSrcIds = elements.value.filter((e) => e.packageId === srcPkgId).map((e) => e.id)
          if (prevSrcIds.length > 0) {
            steps.push({ itemType: 'Element', orderedIds: prevSrcIds, targetPackageId: srcPkgId })
          }
        }
        if (prevTargetIds.length > 0) {
          steps.push({ itemType: 'Element', orderedIds: prevTargetIds, targetPackageId: targetPkgId })
        }
        return steps
      }
      return []
    }

    const undoSteps = undo.isSuppressed() ? [] : capturePreviousReorder()
    const evt = await api.reorderTreeItems(pid, payload)
    applyTreeReordered(evt)

    if (undoSteps.length > 0) {
      const forwardPayload = { ...payload, orderedIds: [...payload.orderedIds] }
      undo.record({
        projectId: pid,
        label: 'Reihenfolge im Modell-Explorer geändert',
        context: { area: 'model' },
        undo: async () => {
          for (const step of undoSteps) {
            await reorderTreeItems(step)
          }
        },
        redo: async () => {
          await reorderTreeItems(forwardPayload)
        },
      })
    }
    return evt
  }

  async function deleteView(viewId: string): Promise<void> {
    await api.deleteView(requireProjectId(), viewId)
    removeViewLocal(viewId)
  }

  async function createElementInActiveView(payload: {
    packageId: string
    elementType: ElementType
    title: string
    alias?: string
    description?: string
    notes?: string
    externalUrl?: string | null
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
    parentNodeId?: string | null
    x?: number
    y?: number
  }) {
    if (!activeViewId.value) throw new Error('Keine aktive View geöffnet')
    const coords =
      payload.x !== undefined && payload.y !== undefined
        ? { x: payload.x, y: payload.y }
        : nextPlacementCoords(activeViewId.value)
    const meta = ELEMENT_TYPE_META[payload.elementType]
    const res = await api.createElementInView(requireProjectId(), activeViewId.value, {
      packageId: payload.packageId,
      elementType: payload.elementType,
      title: payload.title,
      alias: payload.alias,
      description: payload.description,
      notes: payload.notes,
      externalUrl: payload.externalUrl,
      tags: payload.tags,
      stereotype: payload.stereotype,
      attributes: payload.attributes,
      operations: payload.operations,
      bpmnEventDefinition: payload.bpmnEventDefinition,
      bpmnIsInterrupting: payload.bpmnIsInterrupting,
      bpmnLoopCharacteristic: payload.bpmnLoopCharacteristic,
      bpmnIsForCompensation: payload.bpmnIsForCompensation,
      bpmnIsAdHoc: payload.bpmnIsAdHoc,
      bpmnIsExpanded: payload.bpmnIsExpanded,
      bpmnIsCollection: payload.bpmnIsCollection,
      bpmnDataState: payload.bpmnDataState,
      parentNodeId: payload.parentNodeId,
      x: Math.round(coords.x),
      y: Math.round(coords.y),
      width: meta.defaultWidth,
      height: meta.defaultHeight,
    })
    upsertElement(res.element)
    upsertViewNode(res.node)
    selectElement(res.element.id, res.node.id)
    return res
  }

  async function adoptCatalogReference(entryId: string, packageId: string, place: boolean) {
    const projectId = requireProjectId()
    if (place) {
      const viewId = activeViewId.value
      if (!viewId) throw new Error('Keine aktive View.')
      const { element, node } = await api.placeCatalogReference(projectId, entryId, packageId, viewId, nextPlacementCoords(viewId))
      upsertElement(element)
      upsertViewNode(node)
      selectElement(element.id, node.id)
    } else {
      const element = await api.adoptReference(projectId, entryId, packageId)
      upsertElement(element)
      selectElement(element.id, null)
    }
  }

  async function placeExistingElementInActiveView(
    elementId: string,
    coords?: { x: number; y: number },
    parentNodeId?: string | null,
  ) {
    const viewId = activeViewId.value
    if (!viewId) throw new Error('Keine aktive View geöffnet')
    const pid = requireProjectId()
    const el = elementById.value.get(elementId)
    if (el && !allowsViewpointElement(el.elementType)) {
      throw new Error('Der Viewpoint sieht diesen Elementtyp nicht vor.')
    }
    const meta = el ? ELEMENT_TYPE_META[el.elementType] : null
    const pos = coords ?? nextPlacementCoords(viewId)
    const res = await api.placeElementInView(pid, viewId, {
      elementId,
      parentNodeId: parentNodeId ?? undefined,
      x: Math.round(pos.x),
      y: Math.round(pos.y),
      width: meta?.defaultWidth ?? 220,
      height: meta?.defaultHeight ?? 100,
      autoConnectExistingRelationships: true,
    })
    upsertViewNode(res.node)
    for (const edge of res.addedEdges || []) {
      upsertViewEdge(edge)
    }
    selectElement(elementId, res.node.id)

    const createdNode: ViewNodeDto = { ...res.node }
    const createdEdges: ViewEdgeDto[] = (res.addedEdges || []).map((e) => ({
      ...e,
      waypoints: (e.waypoints ?? []).map((wp) => ({ ...wp })),
    }))
    const elTitle = el?.title ?? 'Element'
    undo.record({
      projectId: pid,
      label: `„${elTitle}“ in View platziert`,
      context: { area: 'model', viewId, elementId },
      undo: async () => {
        await removeNodeFromView(viewId, createdNode.id)
      },
      redo: async () => {
        const currentView = viewById.value.get(viewId)
        const resolvedParent =
          createdNode.parentNodeId && currentView?.nodes.some((n) => n.id === createdNode.parentNodeId)
            ? createdNode.parentNodeId
            : undefined
        const placed = await api.placeElementInView(pid, viewId, {
          id: createdNode.id,
          elementId: createdNode.elementId,
          parentNodeId: resolvedParent,
          x: Math.round(createdNode.x),
          y: Math.round(createdNode.y),
          width: Math.round(createdNode.width),
          height: Math.round(createdNode.height),
          autoConnectExistingRelationships: false,
        })
        upsertViewNode(placed.node)
        const viewAfter = viewById.value.get(viewId)
        for (const edge of createdEdges) {
          if (
            viewAfter &&
            viewAfter.nodes.some((n) => n.id === edge.sourceNodeId) &&
            viewAfter.nodes.some((n) => n.id === edge.targetNodeId) &&
            relationshipById.value.has(edge.relationshipId) &&
            !viewAfter.edges.some((e) => e.id === edge.id)
          ) {
            const restoredEdge = await api.createViewEdge(pid, viewId, {
              id: edge.id,
              relationshipId: edge.relationshipId,
              sourceNodeId: edge.sourceNodeId,
              targetNodeId: edge.targetNodeId,
              sourceHandle: edge.sourceHandle ?? null,
              targetHandle: edge.targetHandle ?? null,
              waypoints: edge.waypoints ?? [],
            })
            upsertViewEdge(restoredEdge)
          }
        }
      },
    })
    return res
  }

  function startDraggingNode(nodeId: string) {
    const next = new Set(draggingNodeIds.value)
    next.add(nodeId)
    draggingNodeIds.value = next
  }

  function startDraggingNodes(nodeIds: Iterable<string>) {
    const next = new Set(draggingNodeIds.value)
    for (const id of nodeIds) {
      if (id) next.add(id)
    }
    draggingNodeIds.value = next
  }

  function stopDraggingNode(nodeId: string) {
    if (!draggingNodeIds.value.has(nodeId)) return
    const next = new Set(draggingNodeIds.value)
    next.delete(nodeId)
    draggingNodeIds.value = next
  }

  function stopDraggingNodes(nodeIds: Iterable<string>) {
    const next = new Set(draggingNodeIds.value)
    let changed = false
    for (const id of nodeIds) {
      if (next.delete(id)) changed = true
    }
    if (changed) {
      draggingNodeIds.value = next
    }
  }

  function isDraggingNode(nodeId: string): boolean {
    return draggingNodeIds.value.has(nodeId)
  }

  function setDraggingTreeElement(elementId: string | null) {
    draggingTreeElementId.value = elementId
    if (!elementId && draggingTreeItem.value?.type === 'Element') {
      draggingTreeItem.value = null
    }
  }

  function setDraggingTreeItem(
    item: {
      type: 'Package' | 'View' | 'Element'
      id: string
      sourcePackageId: string | null
      sourceModelRootId?: string
    } | null,
  ) {
    draggingTreeItem.value = item
    draggingTreeElementId.value = item?.type === 'Element' ? item.id : null
  }

  async function commitNodePosition(
    viewId: string,
    nodeId: string,
    x: number,
    y: number,
    width?: number,
    height?: number,
    opts?: { parentNodeId?: string | null; updateParent?: boolean },
  ) {
    const roundedX = Math.round(x)
    const roundedY = Math.round(y)

    // Handle local drag/resize on staged AI preview nodes without writing to DB yet
    if (stagedAiDraft.value) {
      const stagedNode = stagedAiDraft.value.stagedNodes.find((n) => n.id === nodeId)
      if (stagedNode) {
        const before = {
          x: Math.round(stagedNode.x),
          y: Math.round(stagedNode.y),
          width: Math.round(stagedNode.width),
          height: Math.round(stagedNode.height),
          parentNodeId: stagedNode.parentNodeId ?? null,
        }
        stagedNode.x = roundedX
        stagedNode.y = roundedY
        if (width !== undefined) stagedNode.width = Math.round(width)
        if (height !== undefined) stagedNode.height = Math.round(height)
        if (opts?.updateParent) {
          stagedNode.parentNodeId = opts.parentNodeId ?? null
        }
        const after = {
          x: Math.round(stagedNode.x),
          y: Math.round(stagedNode.y),
          width: Math.round(stagedNode.width),
          height: Math.round(stagedNode.height),
          parentNodeId: stagedNode.parentNodeId ?? null,
        }
        if (
          project.value &&
          (before.x !== after.x ||
            before.y !== after.y ||
            before.width !== after.width ||
            before.height !== after.height ||
            before.parentNodeId !== after.parentNodeId)
        ) {
          const elTitle = elementById.value.get(stagedNode.elementId)?.title ?? 'Darstellung'
          undo.record({
            projectId: project.value.id,
            label: `„${elTitle}“ im Entwurf angepasst`,
            context: { area: 'model', viewId, stagedDraftOnly: true },
            undo: async () => {
              await commitNodePosition(viewId, nodeId, before.x, before.y, before.width, before.height, {
                parentNodeId: before.parentNodeId,
                updateParent: before.parentNodeId !== after.parentNodeId,
              })
            },
            redo: async () => {
              await commitNodePosition(viewId, nodeId, after.x, after.y, after.width, after.height, {
                parentNodeId: after.parentNodeId,
                updateParent: before.parentNodeId !== after.parentNodeId,
              })
            },
          })
        }
        stopDraggingNode(nodeId)
        return
      }
    }

    // Optimistically update local store position first
    const pid = requireProjectId()
    const view = views.value.find((v) => v.id === viewId)
    const node = view?.nodes.find((n) => n.id === nodeId)
    const snapshot = node ? { ...node } : null
    if (node) {
      node.x = roundedX
      node.y = roundedY
      if (width !== undefined) node.width = Math.round(width)
      if (height !== undefined) node.height = Math.round(height)
      if (opts?.updateParent) {
        node.parentNodeId = opts.parentNodeId ?? null
      }
    }
    const payload: {
      x: number
      y: number
      width?: number
      height?: number
      parentNodeId?: string | null
    } = {
      x: roundedX,
      y: roundedY,
      width: width !== undefined ? Math.round(width) : node?.width,
      height: height !== undefined ? Math.round(height) : node?.height,
    }
    if (opts?.updateParent) {
      payload.parentNodeId = opts.parentNodeId ?? null
    }
    try {
      const saved = await api.moveViewNode(pid, viewId, nodeId, payload)
      upsertViewNode(saved)
      if (snapshot) {
        const beforeParent = snapshot.parentNodeId ?? null
        const afterParent = saved.parentNodeId ?? null
        const sizeChanged =
          Math.round(snapshot.width) !== Math.round(saved.width) ||
          Math.round(snapshot.height) !== Math.round(saved.height)
        const movedOrChanged =
          Math.round(snapshot.x) !== Math.round(saved.x) ||
          Math.round(snapshot.y) !== Math.round(saved.y) ||
          sizeChanged ||
          beforeParent !== afterParent
        if (movedOrChanged) {
          const elTitle = elementById.value.get(saved.elementId)?.title ?? 'Darstellung'
          const parentChanged = beforeParent !== afterParent
          undo.record({
            projectId: pid,
            label: sizeChanged ? `Grösse von „${elTitle}“ geändert` : `„${elTitle}“ verschoben`,
            context: { area: 'model', viewId },
            undo: async () => {
              await commitNodePosition(
                viewId,
                nodeId,
                snapshot.x,
                snapshot.y,
                snapshot.width,
                snapshot.height,
                parentChanged ? { parentNodeId: beforeParent, updateParent: true } : undefined,
              )
            },
            redo: async () => {
              await commitNodePosition(
                viewId,
                nodeId,
                saved.x,
                saved.y,
                saved.width,
                saved.height,
                parentChanged ? { parentNodeId: afterParent, updateParent: true } : undefined,
              )
            },
          })
        }
      }
    } catch (err) {
      if (snapshot) {
        upsertViewNode(snapshot)
      }
      throw err
    } finally {
      stopDraggingNode(nodeId)
    }
  }

  async function commitNodePositions(
    viewId: string,
    updates: Array<{
      nodeId: string
      x: number
      y: number
      width?: number
      height?: number
    }>,
  ) {
    if (updates.length === 0) return

    const ids = updates.map((u) => u.nodeId)
    startDraggingNodes(ids)

    const view = views.value.find((v) => v.id === viewId)

    // While an AI draft is staged, its preview nodes only move locally (they are not persisted yet).
    // Existing nodes of the extended view are still persisted right away, otherwise the user's
    // adjustments during the preview would be dropped and reverted when the draft is applied.
    if (stagedAiDraft.value) {
      const persisted: typeof updates = []
      const beforeStaged: Array<{ nodeId: string; x: number; y: number; width: number; height: number }> = []
      const afterStaged: Array<{ nodeId: string; x: number; y: number; width: number; height: number }> = []
      for (const u of updates) {
        const stagedNode = stagedAiDraft.value.stagedNodes.find((n) => n.id === u.nodeId)
        if (!stagedNode) {
          if (view?.nodes.some((n) => n.id === u.nodeId)) persisted.push(u)
          continue
        }
        const bx = Math.round(stagedNode.x)
        const by = Math.round(stagedNode.y)
        const bw = Math.round(stagedNode.width)
        const bh = Math.round(stagedNode.height)
        stagedNode.x = Math.round(u.x)
        stagedNode.y = Math.round(u.y)
        if (u.width !== undefined) stagedNode.width = Math.round(u.width)
        if (u.height !== undefined) stagedNode.height = Math.round(u.height)
        if (
          bx !== stagedNode.x ||
          by !== stagedNode.y ||
          bw !== stagedNode.width ||
          bh !== stagedNode.height
        ) {
          beforeStaged.push({ nodeId: stagedNode.id, x: bx, y: by, width: bw, height: bh })
          afterStaged.push({
            nodeId: stagedNode.id,
            x: stagedNode.x,
            y: stagedNode.y,
            width: stagedNode.width,
            height: stagedNode.height,
          })
        }
      }
      if (project.value && beforeStaged.length > 0 && persisted.length === 0) {
        undo.record({
          projectId: project.value.id,
          label:
            beforeStaged.length === 1
              ? 'Darstellung im Entwurf verschoben'
              : `${beforeStaged.length} Darstellungen im Entwurf verschoben`,
          context: { area: 'model', viewId, stagedDraftOnly: true },
          undo: async () => {
            await commitNodePositions(viewId, beforeStaged)
          },
          redo: async () => {
            await commitNodePositions(viewId, afterStaged)
          },
        })
      }
      const persistedIds = new Set(persisted.map((u) => u.nodeId))
      stopDraggingNodes(ids.filter((id) => !persistedIds.has(id)))
      if (persisted.length === 0) return
      updates = persisted
    }

    // Optimistically update ALL moved nodes synchronously in one pass so Vue watchers never revert siblings
    const snapshots = new Map<string, ViewNodeDto>()
    const requests: Array<{
      nodeId: string
      payload: { x: number; y: number; width?: number; height?: number }
    }> = []

    for (const u of updates) {
      const roundedX = Math.round(u.x)
      const roundedY = Math.round(u.y)
      const node = view?.nodes.find((n) => n.id === u.nodeId)
      if (node) {
        snapshots.set(u.nodeId, { ...node })
        node.x = roundedX
        node.y = roundedY
        if (u.width !== undefined) node.width = Math.round(u.width)
        if (u.height !== undefined) node.height = Math.round(u.height)
      }
      requests.push({
        nodeId: u.nodeId,
        payload: {
          x: roundedX,
          y: roundedY,
          width: u.width !== undefined ? Math.round(u.width) : node?.width,
          height: u.height !== undefined ? Math.round(u.height) : node?.height,
        },
      })
    }

    const projectId = requireProjectId()
    try {
      const settled = await Promise.allSettled(
        requests.map(async (req) => {
          const saved = await api.moveViewNode(projectId, viewId, req.nodeId, req.payload)
          return { nodeId: req.nodeId, saved }
        }),
      )

      const beforeChanged: Array<{ nodeId: string; x: number; y: number; width: number; height: number }> = []
      const afterChanged: Array<{ nodeId: string; x: number; y: number; width: number; height: number }> = []
      let firstError: unknown = null
      settled.forEach((result, idx) => {
        const nodeId = requests[idx].nodeId
        const snap = snapshots.get(nodeId)
        if (result.status === 'fulfilled') {
          const saved = result.value.saved
          upsertViewNode(saved)
          if (
            snap &&
            (Math.round(snap.x) !== Math.round(saved.x) ||
              Math.round(snap.y) !== Math.round(saved.y) ||
              Math.round(snap.width) !== Math.round(saved.width) ||
              Math.round(snap.height) !== Math.round(saved.height))
          ) {
            beforeChanged.push({
              nodeId,
              x: Math.round(snap.x),
              y: Math.round(snap.y),
              width: Math.round(snap.width),
              height: Math.round(snap.height),
            })
            afterChanged.push({
              nodeId,
              x: Math.round(saved.x),
              y: Math.round(saved.y),
              width: Math.round(saved.width),
              height: Math.round(saved.height),
            })
          }
        } else {
          if (snap) upsertViewNode(snap)
          if (!firstError) firstError = result.reason
        }
      })

      if (beforeChanged.length > 0) {
        undo.record({
          projectId,
          label:
            beforeChanged.length === 1
              ? 'Darstellung verschoben'
              : `${beforeChanged.length} Darstellungen verschoben`,
          context: { area: 'model', viewId },
          undo: async () => {
            const updated = await api.batchUpdateViewLayout(projectId, viewId, {
              nodes: beforeChanged,
              edges: [],
            })
            upsertView(updated)
          },
          redo: async () => {
            const updated = await api.batchUpdateViewLayout(projectId, viewId, {
              nodes: afterChanged,
              edges: [],
            })
            upsertView(updated)
          },
        })
      }

      if (firstError) throw firstError
    } finally {
      stopDraggingNodes(ids)
    }
  }

  async function removeNodeFromView(viewId: string, nodeId: string): Promise<void> {
    const pid = requireProjectId()
    const view = viewById.value.get(viewId)
    const targetNode = view?.nodes.find((n) => n.id === nodeId)
    const removedNode = targetNode ? { ...targetNode } : null
    const directChildren = removedNode
      ? (view?.nodes ?? [])
          .filter((c) => c.parentNodeId === nodeId)
          .map((c) => ({
            id: c.id,
            x: Math.round(c.x),
            y: Math.round(c.y),
            width: Math.round(c.width),
            height: Math.round(c.height),
          }))
      : []
    const incidentEdges = view ? dependentViewEdges(view, view.edges
      .filter((edge) => edge.sourceNodeId === nodeId || edge.targetNodeId === nodeId)
      .map((edge) => edge.id)) : []

    await api.removeViewNode(pid, viewId, nodeId)
    removeViewNodeLocal(viewId, nodeId)

    if (removedNode) {
      const elTitle = elementById.value.get(removedNode.elementId)?.title ?? 'Element'
      undo.record({
        projectId: pid,
        label: `Darstellung „${elTitle}“ aus View entfernt`,
        context: { area: 'model', viewId },
        undo: async () => {
          const curView = viewById.value.get(viewId)
          const parentNodeId =
            removedNode.parentNodeId && curView?.nodes.some((n) => n.id === removedNode.parentNodeId)
              ? removedNode.parentNodeId
              : undefined
          const placed = await api.placeElementInView(pid, viewId, {
            id: removedNode.id,
            elementId: removedNode.elementId,
            parentNodeId,
            x: Math.round(removedNode.x),
            y: Math.round(removedNode.y),
            width: Math.round(removedNode.width),
            height: Math.round(removedNode.height),
            autoConnectExistingRelationships: false,
          })
          upsertViewNode(placed.node)

          for (const child of directChildren) {
            if (viewById.value.get(viewId)?.nodes.some((n) => n.id === child.id)) {
              await commitNodePosition(viewId, child.id, child.x, child.y, child.width, child.height, {
                parentNodeId: removedNode.id,
                updateParent: true,
              })
            }
          }

          const latestView = viewById.value.get(viewId)
          for (const edge of incidentEdges) {
            if (
              latestView &&
              (edge.sourceEdgeId ? latestView.edges.some((e) => e.id === edge.sourceEdgeId) : latestView.nodes.some((n) => n.id === edge.sourceNodeId)) &&
              (edge.targetEdgeId ? latestView.edges.some((e) => e.id === edge.targetEdgeId) : latestView.nodes.some((n) => n.id === edge.targetNodeId)) &&
              relationshipById.value.has(edge.relationshipId) &&
              !latestView.edges.some((e) => e.id === edge.id)
            ) {
              const restoredEdge = await api.createViewEdge(pid, viewId, {
                id: edge.id,
                relationshipId: edge.relationshipId,
                sourceNodeId: edge.sourceNodeId,
                targetNodeId: edge.targetNodeId,
                sourceEdgeId: edge.sourceEdgeId,
                targetEdgeId: edge.targetEdgeId,
                sourceHandle: edge.sourceHandle ?? null,
                targetHandle: edge.targetHandle ?? null,
                waypoints: edge.waypoints ?? [],
              })
              upsertViewEdge(restoredEdge)
            }
          }
        },
        redo: async () => {
          await removeNodeFromView(viewId, removedNode.id)
        },
      })
    }
  }

  function startDraggingEdge(edgeId: string) {
    draggingEdgeId.value = edgeId
  }

  function stopDraggingEdge(edgeId: string) {
    if (draggingEdgeId.value === edgeId) {
      draggingEdgeId.value = null
    }
  }

  async function updateViewEdge(
    viewId: string,
    edgeId: string,
    payload: {
      sourceHandle?: EdgeHandleId | null
      targetHandle?: EdgeHandleId | null
      waypoints?: EdgeWaypointDto[] | null
    },
  ): Promise<ViewEdgeDto> {
    const view = views.value.find((v) => v.id === viewId)
    if (stagedAiDraft.value) {
      const stagedEdge = stagedAiDraft.value.stagedEdges.find((e) => e.id === edgeId)
      if (stagedEdge) {
        if ('sourceHandle' in payload) stagedEdge.sourceHandle = payload.sourceHandle ?? null
        if ('targetHandle' in payload) stagedEdge.targetHandle = payload.targetHandle ?? null
        if ('waypoints' in payload) {
          stagedEdge.waypoints = payload.waypoints
            ? payload.waypoints.map((wp) => ({ x: Math.round(wp.x), y: Math.round(wp.y) }))
            : []
        }
        if (draggingEdgeId.value === edgeId) {
          draggingEdgeId.value = null
        }
        return stagedEdge
      }
    }
    const existing = view?.edges.find((e) => e.id === edgeId)
    const snapshot = existing
      ? {
          ...existing,
          waypoints: existing.waypoints ? existing.waypoints.map((wp) => ({ ...wp })) : [],
        }
      : null

    if (existing) {
      if ('sourceHandle' in payload) existing.sourceHandle = payload.sourceHandle ?? null
      if ('targetHandle' in payload) existing.targetHandle = payload.targetHandle ?? null
      if ('waypoints' in payload) {
        existing.waypoints = payload.waypoints
          ? payload.waypoints.map((wp) => ({ x: Math.round(wp.x), y: Math.round(wp.y) }))
          : []
      }
    }

    const sanitizedPayload: {
      sourceHandle?: EdgeHandleId | null
      targetHandle?: EdgeHandleId | null
      waypoints?: EdgeWaypointDto[] | null
    } = {}
    if ('sourceHandle' in payload) sanitizedPayload.sourceHandle = payload.sourceHandle ?? null
    if ('targetHandle' in payload) sanitizedPayload.targetHandle = payload.targetHandle ?? null
    if ('waypoints' in payload) {
      sanitizedPayload.waypoints = payload.waypoints
        ? payload.waypoints.map((wp) => ({ x: Math.round(wp.x), y: Math.round(wp.y) }))
        : []
    }

    const pid = requireProjectId()
    try {
      const saved = await api.updateViewEdge(pid, viewId, edgeId, sanitizedPayload)
      upsertViewEdge(saved)
      if (snapshot) {
        const wpBefore = snapshot.waypoints ?? []
        const wpAfter = saved.waypoints ?? []
        const wpChanged =
          wpBefore.length !== wpAfter.length ||
          wpBefore.some(
            (wp, idx) =>
              Math.round(wp.x) !== Math.round(wpAfter[idx].x) ||
              Math.round(wp.y) !== Math.round(wpAfter[idx].y),
          )
        const changed =
          (snapshot.sourceHandle ?? null) !== (saved.sourceHandle ?? null) ||
          (snapshot.targetHandle ?? null) !== (saved.targetHandle ?? null) ||
          wpChanged
        if (changed) {
          undo.record({
            projectId: pid,
            label: `Linienführung in „${view?.name ?? 'View'}“ angepasst`,
            context: { area: 'model', viewId },
            undo: async () => {
              await updateViewEdge(viewId, edgeId, {
                sourceHandle: snapshot.sourceHandle ?? null,
                targetHandle: snapshot.targetHandle ?? null,
                waypoints: wpBefore.map((wp) => ({ ...wp })),
              })
            },
            redo: async () => {
              await updateViewEdge(viewId, edgeId, {
                sourceHandle: saved.sourceHandle ?? null,
                targetHandle: saved.targetHandle ?? null,
                waypoints: wpAfter.map((wp) => ({ ...wp })),
              })
            },
          })
        }
      }
      return saved
    } catch (err) {
      if (snapshot) {
        upsertViewEdge(snapshot)
      }
      throw err
    } finally {
      if (draggingEdgeId.value === edgeId) {
        draggingEdgeId.value = null
      }
    }
  }

  async function removeEdgeFromView(viewId: string, edgeId: string): Promise<void> {
    const pid = requireProjectId()
    const view = viewById.value.get(viewId)
    const removedEdges = view ? dependentViewEdges(view, [edgeId]) : []

    await api.removeViewEdge(pid, viewId, edgeId)
    removeViewEdgeLocal(viewId, edgeId)

    if (removedEdges.length) {
      undo.record({
        projectId: pid,
        label: 'Beziehung aus View entfernt',
        context: { area: 'model', viewId },
        undo: async () => {
          for (const removed of removedEdges) {
            const restored = await api.createViewEdge(pid, viewId, removed)
            upsertViewEdge(restored)
          }
        },
        redo: async () => {
          await removeEdgeFromView(viewId, edgeId)
        },
      })
    }
  }

  async function reloadAfterImport() {
    if (!project.value) return
    undo.clear()
    await fetchWorkspaceData(project.value.id, false)
    await collaborationClient.setActiveView(activeViewId.value)
  }

  // =========================================================================
  // AI Text-to-Diagram: Generate -> Stage on Canvas -> Accept or Discard
  // =========================================================================

  async function generateAndStageAiDiagram(
    request: GenerateAiDiagramRequest,
    precomputedDraft?: AiDiagramDraftResponse,
  ): Promise<AiDiagramDraftResponse> {
    const projectId = requireProjectId()
    const baseView =
      request.mode === 'extendView' && request.targetViewId
        ? viewById.value.get(request.targetViewId) ?? null
        : null

    const draft = precomputedDraft ?? (await api.generateAiDiagram(projectId, request))
    const computedLayout = await computeAiDraftLayout(draft, baseView)

    const previousActiveViewId = stagedAiDraft.value?.previousActiveViewId ?? activeViewId.value
    const stagedViewId =
      draft.mode === 'extendView' && draft.targetViewId
        ? draft.targetViewId
        : '__ai_draft_view__'

    const stagedElements: ModelElementDto[] = []
    const stagedRelationships: ModelRelationshipDto[] = []
    const stagedNodes: ViewNodeDto[] = []
    const stagedEdges: ViewEdgeDto[] = []
    const nodeMetaById: Record<string, { refId: string; isExisting: boolean; matchedBy: string | null }> = {}
    const nodeIdByRef: Record<string, string> = {}
    const elementIdByRef: Record<string, string> = {}
    const edgeRefById: Record<string, string> = {}

    const nowIso = new Date().toISOString()

    // 1. Create temporary ModelElementDtos for new elements & reserve node IDs
    for (const el of draft.elements) {
      const resolvedElementId =
        el.isExisting && el.existingElementId ? el.existingElementId : `__ai_el_${el.refId}`
      elementIdByRef[el.refId] = resolvedElementId

      if (!el.isExisting) {
        stagedElements.push({
          id: resolvedElementId,
          projectId,
          packageId: el.packageId ?? draft.targetPackageId ?? '',
          elementType: el.elementType,
          title: el.title,
          alias: el.alias ?? '',
          description: el.description ?? '',
          tags: [],
          updatedAt: nowIso,
          stereotype: el.stereotype ?? null,
          attributes: el.attributes ?? [],
          operations: el.operations ?? [],
          bpmnEventDefinition: el.bpmnEventDefinition ?? null,
          bpmnIsInterrupting: el.bpmnIsInterrupting ?? null,
          bpmnLoopCharacteristic: el.bpmnLoopCharacteristic ?? null,
          bpmnIsForCompensation: el.bpmnIsForCompensation ?? null,
          bpmnIsAdHoc: el.bpmnIsAdHoc ?? null,
          bpmnIsExpanded: el.bpmnIsExpanded ?? null,
          bpmnIsCollection: el.bpmnIsCollection ?? null,
          bpmnDataState: el.bpmnDataState ?? null,
        })
      }

      if (el.alreadyOnTargetView && el.existingViewNodeId) {
        nodeIdByRef[el.refId] = el.existingViewNodeId
      } else {
        const tempNodeId = `__ai_node_${el.refId}`
        nodeIdByRef[el.refId] = tempNodeId
        nodeMetaById[tempNodeId] = {
          refId: el.refId,
          isExisting: el.isExisting,
          matchedBy: el.matchedBy ?? null,
        }
      }
    }

    // 2. Build staged ViewNodeDtos with computed coordinates & resolved parentNodeId
    for (const el of draft.elements) {
      if (el.alreadyOnTargetView && el.existingViewNodeId) {
        continue
      }
      const pos = computedLayout.nodesByRef.get(el.refId)
      const nodeId = nodeIdByRef[el.refId]
      const effectiveParentRef = pos !== undefined ? pos.parentRefId : (el.parentRefId ?? null)
      const parentNodeId =
        effectiveParentRef && nodeIdByRef[effectiveParentRef]
          ? nodeIdByRef[effectiveParentRef]
          : null

      stagedNodes.push({
        id: nodeId,
        viewId: stagedViewId,
        elementId: elementIdByRef[el.refId],
        parentNodeId,
        x: pos?.x ?? 100,
        y: pos?.y ?? 100,
        width: pos?.width ?? ELEMENT_TYPE_META[el.elementType]?.defaultWidth ?? 220,
        height: pos?.height ?? ELEMENT_TYPE_META[el.elementType]?.defaultHeight ?? 100,
      })
    }

    // 3. Build staged ModelRelationshipDtos & ViewEdgeDtos
    for (const rel of draft.relationships) {
      if (rel.alreadyOnTargetView) continue

      const srcNodeId = nodeIdByRef[rel.sourceRefId]
      const tgtNodeId = nodeIdByRef[rel.targetRefId]
      const srcElementId = elementIdByRef[rel.sourceRefId]
      const tgtElementId = elementIdByRef[rel.targetRefId]
      if (!srcNodeId || !tgtNodeId || !srcElementId || !tgtElementId) continue

      const relId =
        rel.isExisting && rel.existingRelationshipId
          ? rel.existingRelationshipId
          : `__ai_rel_${rel.refId}`

      if (!rel.isExisting) {
        stagedRelationships.push({
          id: relId,
          projectId,
          sourceElementId: srcElementId,
          targetElementId: tgtElementId,
          relationshipType: rel.relationshipType,
          name: rel.name ?? '',
          description: rel.description ?? '',
          accessType: rel.accessType ?? null,
          influenceModifier: rel.influenceModifier ?? null,
          isDirected: rel.isDirected ?? null,
          sourceMultiplicity: rel.sourceMultiplicity ?? null,
          targetMultiplicity: rel.targetMultiplicity ?? null,
          sourceRole: rel.sourceRole ?? null,
          targetRole: rel.targetRole ?? null,
          stereotype: rel.stereotype ?? null,
          isDefaultFlow: rel.isDefaultFlow ?? null,
          conditionExpression: rel.conditionExpression ?? null,
        })
      }

      const handles = computedLayout.edgesByRef.get(rel.refId)
      const edgeId = `__ai_edge_${rel.refId}`
      edgeRefById[edgeId] = rel.refId
      stagedEdges.push({
        id: edgeId,
        viewId: stagedViewId,
        relationshipId: relId,
        sourceNodeId: srcNodeId,
        targetNodeId: tgtNodeId,
        sourceHandle: handles?.sourceHandle ?? null,
        targetHandle: handles?.targetHandle ?? null,
        waypoints: [],
      })
    }

    clearSelection()
    stagedAiDraft.value = {
      prompt: request.prompt,
      reuseOnly: Boolean(request.reuseOnly),
      reasoningEffort: request.reasoningEffort ?? null,
      draft,
      previousActiveViewId,
      stagedViewId,
      stagedElements,
      stagedRelationships,
      stagedNodes,
      stagedEdges,
      nodeMetaById,
      nodeIdByRef,
      edgeRefById,
    }

    return draft
  }

  async function acceptAiDraft(): Promise<ApplyAiDiagramResponse> {
    const staged = stagedAiDraft.value
    if (!staged) {
      throw new Error('Kein aktiver KI-Entwurf vorhanden.')
    }

    const projectId = requireProjectId()
    const stagedNodeById = new Map(staged.stagedNodes.map((n) => [n.id, n]))
    const stagedEdgeByRef = new Map<string, ViewEdgeDto>()
    for (const edge of staged.stagedEdges) {
      const refId = staged.edgeRefById[edge.id]
      if (refId) stagedEdgeByRef.set(refId, edge)
    }

    // Reverse lookup nodeId -> refId so reparented BPMN nodes preserve ParentRefId
    const refByNodeId = new Map<string, string>()
    for (const [refId, nId] of Object.entries(staged.nodeIdByRef)) {
      refByNodeId.set(nId, refId)
    }

    const baseView =
      staged.draft.mode === 'extendView' && staged.draft.targetViewId
        ? viewById.value.get(staged.draft.targetViewId)
        : null

    const applyNodes: ApplyAiNodeRequest[] = staged.draft.elements.map((el) => {
      const nodeId = staged.nodeIdByRef[el.refId]
      const stagedNode = nodeId ? stagedNodeById.get(nodeId) : undefined
      const baseNode =
        el.alreadyOnTargetView && el.existingViewNodeId && baseView
          ? baseView.nodes.find((n) => n.id === el.existingViewNodeId)
          : undefined

      const resolvedParentRef = stagedNode
        ? stagedNode.parentNodeId && refByNodeId.has(stagedNode.parentNodeId)
          ? refByNodeId.get(stagedNode.parentNodeId)!
          : null
        : (el.parentRefId ?? null)

      return {
        refId: el.refId,
        isExisting: el.isExisting,
        existingElementId: el.existingElementId ?? null,
        alreadyOnTargetView: el.alreadyOnTargetView,
        existingViewNodeId: el.existingViewNodeId ?? null,
        parentRefId: resolvedParentRef,
        packageId: el.packageId ?? null,
        elementType: el.elementType,
        title: el.title,
        alias: el.alias,
        description: el.description,
        x: stagedNode?.x ?? baseNode?.x ?? 100,
        y: stagedNode?.y ?? baseNode?.y ?? 100,
        width: stagedNode?.width ?? baseNode?.width ?? 220,
        height: stagedNode?.height ?? baseNode?.height ?? 100,
        stereotype: el.stereotype ?? null,
        attributes: el.attributes ?? null,
        operations: el.operations ?? null,
        bpmnEventDefinition: el.bpmnEventDefinition ?? null,
        bpmnIsInterrupting: el.bpmnIsInterrupting ?? null,
        bpmnLoopCharacteristic: el.bpmnLoopCharacteristic ?? null,
        bpmnIsForCompensation: el.bpmnIsForCompensation ?? null,
        bpmnIsAdHoc: el.bpmnIsAdHoc ?? null,
        bpmnIsExpanded: el.bpmnIsExpanded ?? null,
        bpmnIsCollection: el.bpmnIsCollection ?? null,
        bpmnDataState: el.bpmnDataState ?? null,
      }
    })

    const applyEdges: ApplyAiEdgeRequest[] = staged.draft.relationships.map((rel) => {
      const edge = stagedEdgeByRef.get(rel.refId)
      return {
        refId: rel.refId,
        isExisting: rel.isExisting,
        existingRelationshipId: rel.existingRelationshipId ?? null,
        alreadyOnTargetView: rel.alreadyOnTargetView,
        sourceRefId: rel.sourceRefId,
        targetRefId: rel.targetRefId,
        relationshipType: rel.relationshipType,
        name: rel.name,
        description: rel.description,
        sourceHandle: edge?.sourceHandle ?? null,
        targetHandle: edge?.targetHandle ?? null,
        accessType: rel.accessType ?? null,
        influenceModifier: rel.influenceModifier ?? null,
        isDirected: rel.isDirected ?? null,
        sourceMultiplicity: rel.sourceMultiplicity ?? null,
        targetMultiplicity: rel.targetMultiplicity ?? null,
        sourceRole: rel.sourceRole ?? null,
        targetRole: rel.targetRole ?? null,
        stereotype: rel.stereotype ?? null,
        isDefaultFlow: rel.isDefaultFlow ?? null,
        conditionExpression: rel.conditionExpression ?? null,
      }
    })

    const res = await api.applyAiDiagram(projectId, {
      mode: staged.draft.mode,
      targetViewId: staged.draft.targetViewId ?? null,
      viewName: staged.draft.proposedViewName,
      viewType: staged.draft.proposedViewType,
      viewDescription: staged.draft.proposedViewDescription,
      targetPackageId: staged.draft.targetPackageId ?? null,
      suggestedModelRootName: staged.draft.suggestedModelRootName ?? null,
      suggestedModelNotation: staged.draft.suggestedModelNotation ?? null,
      suggestedPackageName: staged.draft.suggestedPackageName ?? null,
      nodes: applyNodes,
      edges: applyEdges,
    })

    for (const root of res.createdModelRoots) upsertModelRoot(root)
    for (const pkg of res.createdPackages) upsertPackage(pkg)
    for (const el of res.createdElements) upsertElement(el)
    for (const rel of res.createdRelationships) upsertRelationship(rel)
    upsertView(res.view)

    stagedAiDraft.value = null
    undo.clearStagedDraftEntries()
    clearSelection()
    await setActiveView(res.view.id)
    return res
  }

  function discardAiDraft() {
    if (!stagedAiDraft.value) return
    const prevViewId = stagedAiDraft.value.previousActiveViewId
    stagedAiDraft.value = null
    undo.clearStagedDraftEntries()
    clearSelection()
    if (prevViewId && viewById.value.has(prevViewId)) {
      activeViewId.value = prevViewId
    }
  }

  async function optimizeActiveViewLayoutWithAi(opts?: {
    measuredSizes?: Map<string, { width: number; height: number }>
    reasoningEffort?: AiReasoningEffort | null
    onProgress?: (job: AiLayoutJobStatusResponse) => void
  }): Promise<AiLayoutPlanResponse> {
    const view = activeView.value
    if (!view) {
      throw new Error('Keine aktive View zum Optimieren geöffnet.')
    }
    if (view.nodes.length < 2) {
      throw new Error('Die View enthält weniger als 2 Darstellungen.')
    }

    const projectId = requireProjectId()
    aiLayoutOptimizing.value = true
    aiLayoutStatusMessage.value = 'Starte KI-Layout-Optimierung …'

    try {
      const nodeInputs = view.nodes.map((n) => {
        const el = elementById.value.get(n.elementId)
        return {
          nodeId: n.id,
          elementType: el?.elementType ?? 'ArchiMate_ApplicationComponent',
          title: el?.title ?? 'Element',
          alias: el?.alias ?? null,
          parentNodeId: n.parentNodeId ?? null,
        }
      })

      const edgeInputs = view.edges.filter(hasNodeEndpoints).map((e) => {
        const rel = relationshipById.value.get(e.relationshipId)
        return {
          edgeId: e.id,
          sourceNodeId: e.sourceNodeId,
          targetNodeId: e.targetNodeId,
          relationshipType: rel?.relationshipType ?? 'Association',
          name: rel?.name ?? null,
        }
      })

      let job = await api.startAiLayoutJob(projectId, {
        viewType: view.viewType,
        viewName: view.name,
        nodes: nodeInputs,
        edges: edgeInputs,
        reasoningEffort: opts?.reasoningEffort ?? null,
        provider: selectedAiProvider.value,
        modelId: selectedAiModelId.value,
      })

      aiLayoutStatusMessage.value = job.statusMessage
      opts?.onProgress?.(job)

      while (job.status === 'queued' || job.status === 'running') {
        await new Promise((resolve) => setTimeout(resolve, 750))
        job = await api.getAiLayoutJob(projectId, job.jobId)
        aiLayoutStatusMessage.value = job.statusMessage
        opts?.onProgress?.(job)
      }

      if (job.status !== 'completed' || !job.result) {
        throw new Error(job.error || 'KI-Layout-Optimierung fehlgeschlagen.')
      }

      const plan = job.result
      const nodeIds = new Set(view.nodes.map((n) => n.id))
      const topLevelNodes = view.nodes.filter(
        (n) => !n.parentNodeId || !nodeIds.has(n.parentNodeId),
      )

      const solverNodes = topLevelNodes.map((n) => {
        const el = elementById.value.get(n.elementId)
        const measured = opts?.measuredSizes?.get(n.id)
        const isBpmn = Boolean(el && isBpmnElement(el.elementType))
        return {
          nodeId: n.id,
          width: measured?.width && measured.width > 0 ? measured.width : n.width,
          height: measured?.height && measured.height > 0 ? measured.height : n.height,
          isBpmn,
        }
      })

      const topIds = new Set(topLevelNodes.map((n) => n.id))
      const solverEdges = view.edges.filter(hasNodeEndpoints)
        .filter((e) => topIds.has(e.sourceNodeId) && topIds.has(e.targetNodeId))
        .map((e) => ({
          edgeId: e.id,
          sourceNodeId: e.sourceNodeId,
          targetNodeId: e.targetNodeId,
        }))

      const solved = projectSemanticGridLayout(plan, solverNodes, solverEdges, view.viewType)

      if (stagedAiDraft.value) {
        // Apply locally on the staged AI draft without persisting yet
        const beforeStaged = captureViewLayoutSnapshot({
          ...view,
          nodes: stagedAiDraft.value.stagedNodes,
          edges: stagedAiDraft.value.stagedEdges,
        })
        const posById = new Map(solved.nodes.map((n) => [n.nodeId, n]))
        const handleById = new Map(solved.edges.map((e) => [e.edgeId, e]))

        for (const sn of stagedAiDraft.value.stagedNodes) {
          const p = posById.get(sn.id)
          if (p) {
            sn.x = p.x
            sn.y = p.y
          }
        }
        for (const se of stagedAiDraft.value.stagedEdges) {
          const h = handleById.get(se.id)
          if (h) {
            se.sourceHandle = h.sourceHandle
            se.targetHandle = h.targetHandle
            se.waypoints = []
          }
        }
        const afterStaged = captureViewLayoutSnapshot({
          ...view,
          nodes: stagedAiDraft.value.stagedNodes,
          edges: stagedAiDraft.value.stagedEdges,
        })
        if (!areViewLayoutsEqual(beforeStaged, afterStaged)) {
          const applyStagedSnapshot = (snap: typeof beforeStaged) => {
            const draft = stagedAiDraft.value
            if (!draft) return
            const nodePos = new Map(snap.nodes.map((n) => [n.nodeId, n]))
            const edgeMeta = new Map(snap.edges.map((e) => [e.edgeId, e]))
            for (const sn of draft.stagedNodes) {
              const p = nodePos.get(sn.id)
              if (p) {
                sn.x = p.x
                sn.y = p.y
              }
            }
            for (const se of draft.stagedEdges) {
              const e = edgeMeta.get(se.id)
              if (e) {
                se.sourceHandle = e.sourceHandle ?? null
                se.targetHandle = e.targetHandle ?? null
                se.waypoints = (e.waypoints ?? []).map((wp) => ({ ...wp }))
              }
            }
            aiLayoutVersion.value++
          }
          undo.record({
            projectId,
            label: 'KI-Layout im Entwurf',
            context: { area: 'model', viewId: view.id, stagedDraftOnly: true },
            undo: async () => applyStagedSnapshot(beforeStaged),
            redo: async () => applyStagedSnapshot(afterStaged),
          })
        }
        aiLayoutVersion.value++
      } else {
        // Persist atomically for saved views and broadcast via SignalR
        const beforeLayout = captureViewLayoutSnapshot(view)
        const updatedView = await api.batchUpdateViewLayout(projectId, view.id, {
          nodes: solved.nodes.map((n) => ({
            nodeId: n.nodeId,
            x: n.x,
            y: n.y,
          })),
          edges: solved.edges.map((e) => ({
            edgeId: e.edgeId,
            sourceHandle: e.sourceHandle,
            targetHandle: e.targetHandle,
            waypoints: [],
          })),
        })
        upsertView(updatedView)
        const afterLayout = captureViewLayoutSnapshot(updatedView)
        if (!areViewLayoutsEqual(beforeLayout, afterLayout)) {
          const viewId = view.id
          undo.record({
            projectId,
            label: `KI-Layout in „${view.name}“`,
            context: { area: 'model', viewId },
            undo: async () => {
              const restored = await api.batchUpdateViewLayout(projectId, viewId, beforeLayout)
              upsertView(restored)
              aiLayoutVersion.value++
            },
            redo: async () => {
              const reapplied = await api.batchUpdateViewLayout(projectId, viewId, afterLayout)
              upsertView(reapplied)
              aiLayoutVersion.value++
            },
          })
        }
        aiLayoutVersion.value++
      }

      return plan
    } finally {
      aiLayoutOptimizing.value = false
      aiLayoutStatusMessage.value = null
    }
  }

  async function alignActiveViewRows(opts?: {
    measuredSizes?: Map<string, { width: number; height: number }>
  }): Promise<{ rowCount: number; nodeCount: number; edgeCount: number }> {
    const view = activeView.value
    if (!view) {
      throw new Error('Keine aktive View zum Ausrichten geöffnet.')
    }
    if (view.nodes.length < 2) {
      throw new Error('Die View enthält weniger als 2 Darstellungen.')
    }

    const nodeIds = new Set(view.nodes.map((n) => n.id))
    const topLevelNodes = view.nodes.filter(
      (n) => !n.parentNodeId || !nodeIds.has(n.parentNodeId),
    )
    if (topLevelNodes.length === 0) {
      throw new Error('Keine ausrichtbaren Darstellungen auf oberster Ebene vorhanden.')
    }

    const alignNodes = topLevelNodes.map((n) => {
      const measured = opts?.measuredSizes?.get(n.id)
      return {
        nodeId: n.id,
        x: n.x,
        y: n.y,
        width: measured?.width && measured.width > 0 ? measured.width : n.width || 220,
        height: measured?.height && measured.height > 0 ? measured.height : n.height || 100,
      }
    })

    const topIds = new Set(topLevelNodes.map((n) => n.id))
    const alignEdges = view.edges.filter(hasNodeEndpoints)
      .filter(
        (e) =>
          e.sourceNodeId !== e.targetNodeId &&
          topIds.has(e.sourceNodeId) &&
          topIds.has(e.targetNodeId),
      )
      .map((e) => ({
        edgeId: e.id,
        sourceNodeId: e.sourceNodeId,
        targetNodeId: e.targetNodeId,
      }))

    const solved = computeRowAlignedLayout(alignNodes, alignEdges)
    const projectId = requireProjectId()

    rowLayoutAligning.value = true
    try {
      if (stagedAiDraft.value) {
        const beforeStaged = captureViewLayoutSnapshot({
          ...view,
          nodes: stagedAiDraft.value.stagedNodes,
          edges: stagedAiDraft.value.stagedEdges,
        })
        const posById = new Map(solved.nodes.map((n) => [n.nodeId, n]))
        const handleById = new Map(solved.edges.map((e) => [e.edgeId, e]))

        for (const sn of stagedAiDraft.value.stagedNodes) {
          const p = posById.get(sn.id)
          if (p) {
            sn.x = p.x
            sn.y = p.y
          }
        }
        for (const se of stagedAiDraft.value.stagedEdges) {
          const h = handleById.get(se.id)
          if (h) {
            se.sourceHandle = h.sourceHandle
            se.targetHandle = h.targetHandle
            se.waypoints = []
          }
        }
        const afterStaged = captureViewLayoutSnapshot({
          ...view,
          nodes: stagedAiDraft.value.stagedNodes,
          edges: stagedAiDraft.value.stagedEdges,
        })
        if (!areViewLayoutsEqual(beforeStaged, afterStaged)) {
          const applyStagedSnapshot = (snap: typeof beforeStaged) => {
            const draft = stagedAiDraft.value
            if (!draft) return
            const nodePos = new Map(snap.nodes.map((n) => [n.nodeId, n]))
            const edgeMeta = new Map(snap.edges.map((e) => [e.edgeId, e]))
            for (const sn of draft.stagedNodes) {
              const p = nodePos.get(sn.id)
              if (p) {
                sn.x = p.x
                sn.y = p.y
              }
            }
            for (const se of draft.stagedEdges) {
              const e = edgeMeta.get(se.id)
              if (e) {
                se.sourceHandle = e.sourceHandle ?? null
                se.targetHandle = e.targetHandle ?? null
                se.waypoints = (e.waypoints ?? []).map((wp) => ({ ...wp }))
              }
            }
            aiLayoutVersion.value++
          }
          undo.record({
            projectId,
            label: 'Zeilen ausrichten im Entwurf',
            context: { area: 'model', viewId: view.id, stagedDraftOnly: true },
            undo: async () => applyStagedSnapshot(beforeStaged),
            redo: async () => applyStagedSnapshot(afterStaged),
          })
        }
        aiLayoutVersion.value++
      } else {
        const beforeLayout = captureViewLayoutSnapshot(view)
        const updatedView = await api.batchUpdateViewLayout(projectId, view.id, {
          nodes: solved.nodes.map((n) => ({
            nodeId: n.nodeId,
            x: n.x,
            y: n.y,
          })),
          edges: solved.edges.map((e) => ({
            edgeId: e.edgeId,
            sourceHandle: e.sourceHandle,
            targetHandle: e.targetHandle,
            waypoints: [],
          })),
        })
        upsertView(updatedView)
        const afterLayout = captureViewLayoutSnapshot(updatedView)
        if (!areViewLayoutsEqual(beforeLayout, afterLayout)) {
          const viewId = view.id
          undo.record({
            projectId,
            label: `Zeilen ausrichten in „${view.name}“`,
            context: { area: 'model', viewId },
            undo: async () => {
              const restored = await api.batchUpdateViewLayout(projectId, viewId, beforeLayout)
              upsertView(restored)
              aiLayoutVersion.value++
            },
            redo: async () => {
              const reapplied = await api.batchUpdateViewLayout(projectId, viewId, afterLayout)
              upsertView(reapplied)
              aiLayoutVersion.value++
            },
          })
        }
        aiLayoutVersion.value++
      }

      return {
        rowCount: solved.rowCount,
        nodeCount: solved.nodes.length,
        edgeCount: solved.edges.length,
      }
    } finally {
      rowLayoutAligning.value = false
    }
  }

  async function createComment(payload: {
    targetType: CommentTargetType
    targetId: string
    body: string
    parentCommentId?: string | null
    mentionedUserIds?: string[]
  }): Promise<CommentDto> {
    const created = await api.createComment(requireProjectId(), payload)
    upsertComment(created)
    return created
  }

  async function updateComment(
    commentId: string,
    body: string,
    mentionedUserIds?: string[],
  ): Promise<CommentDto> {
    const updated = await api.updateComment(requireProjectId(), commentId, {
      body,
      mentionedUserIds,
    })
    upsertComment(updated)
    return updated
  }

  async function resolveComment(commentId: string, isResolved: boolean): Promise<CommentDto> {
    const updated = await api.resolveComment(requireProjectId(), commentId, isResolved)
    upsertComment(updated)
    return updated
  }

  async function deleteComment(commentId: string): Promise<void> {
    await api.deleteComment(requireProjectId(), commentId)
    removeCommentLocal(commentId)
  }

  // =========================================================================
  // Live Impact Analysis & Model Consistency Check
  // =========================================================================

  const impactAnalysis = ref<ImpactAnalysisResponseDto | null>(null)
  const impactLoading = ref(false)
  const impactFocusTargetId = ref<string | null>(null)
  // Incremented per impact request and on reset; stale responses are discarded (see runImpactAnalysis)
  let impactRequestSeq = 0
  const consistencyReport = ref<ConsistencyCheckResponseDto | null>(null)
  const consistencyLoading = ref(false)

  const hasActiveImpactOverlay = computed(() => impactAnalysis.value !== null)

  const impactOverlayByElementId = computed(() => {
    const map = new Map<string, ImpactOverlayNodeState>()
    const analysis = impactAnalysis.value
    if (!analysis) return map

    map.set(analysis.rootElement.elementId, {
      role: 'root',
      minHop: 0,
      derivedRelationship: 'Root',
      derivedRelationshipLabel: analysis.direction === 'upstream' ? 'Fokus' : 'Ursprung',
      impactSeverity: 'Root',
    })

    const focusedTarget = impactFocusTargetId.value
      ? analysis.impactedElements.find((e) => e.elementId === impactFocusTargetId.value) ?? null
      : null
    const allowedIds = focusedTarget ? new Set(focusedTarget.pathElementIds) : null

    for (const item of analysis.impactedElements) {
      if (allowedIds && !allowedIds.has(item.elementId)) continue
      map.set(item.elementId, {
        role: 'impacted',
        minHop: item.minHop,
        derivedRelationship: item.derivedRelationship,
        derivedRelationshipLabel: item.derivedRelationshipLabel,
        impactSeverity: item.impactSeverity,
      })
    }

    return map
  })

  const impactOverlayRelationshipIds = computed(() => {
    const analysis = impactAnalysis.value
    if (!analysis) return new Set<string>()

    if (impactFocusTargetId.value) {
      const focused = analysis.impactedElements.find(
        (e) => e.elementId === impactFocusTargetId.value,
      )
      if (focused) {
        return new Set(focused.pathRelationshipIds)
      }
    }

    return new Set(analysis.impactedRelationshipIds)
  })

  async function runImpactAnalysis(params: {
    elementId: string
    direction?: ImpactAnalysisDirection
    targetElementId?: string | null
    maxDepth?: number
    includeInfluence?: boolean
    includeAssociations?: boolean
    includeLinkedWorkspaces?: boolean
    onlyActiveLifecycle?: boolean
  }): Promise<ImpactAnalysisResponseDto> {
    const pid = requireProjectId()
    // Only the latest request may update the overlay; a slower earlier response must not
    // overwrite the result of a newer one (e.g. after quickly switching start element or options).
    const seq = ++impactRequestSeq
    impactLoading.value = true
    try {
      const res = await api.getImpactAnalysis(pid, params)
      if (seq === impactRequestSeq) {
        impactAnalysis.value = res
        impactFocusTargetId.value = params.targetElementId ?? null
      }
      return res
    } finally {
      if (seq === impactRequestSeq) {
        impactLoading.value = false
      }
    }
  }

  function setImpactFocusTarget(elementId: string | null) {
    impactFocusTargetId.value = elementId
  }

  function clearImpactAnalysis() {
    impactRequestSeq++
    impactLoading.value = false
    impactAnalysis.value = null
    impactFocusTargetId.value = null
  }

  async function runConsistencyCheck(params?: {
    packageId?: string | null
    viewId?: string | null
  }): Promise<ConsistencyCheckResponseDto> {
    const pid = requireProjectId()
    consistencyLoading.value = true
    try {
      const res = await api.getConsistencyCheck(pid, params)
      consistencyReport.value = res
      return res
    } finally {
      consistencyLoading.value = false
    }
  }

  function clearConsistencyReport() {
    consistencyReport.value = null
  }

  const canUndo = computed(() => canEdit.value && undo.canUndo)
  const canRedo = computed(() => canEdit.value && undo.canRedo)
  const undoBusy = computed(() => undo.busy !== null)
  const nextUndoLabel = computed(() => undo.nextUndoLabel)
  const nextRedoLabel = computed(() => undo.nextRedoLabel)
  const lastUndoEntryId = computed(() => undo.lastRecordedId)

  async function revealUndoContext(entry: UndoEntry, currentArea?: string) {
    if (
      currentArea === 'model' &&
      !stagedAiDraft.value &&
      entry.context?.viewId &&
      viewById.value.has(entry.context.viewId) &&
      activeViewId.value !== entry.context.viewId
    ) {
      await setActiveView(entry.context.viewId)
    }
  }

  async function undoLastAction(opts?: { currentArea?: string; silent?: boolean }): Promise<boolean> {
    if (!canEdit.value) return false
    return undo.undo({
      silent: opts?.silent,
      onApplied: (entry) => revealUndoContext(entry, opts?.currentArea),
    })
  }

  async function redoLastAction(opts?: { currentArea?: string; silent?: boolean }): Promise<boolean> {
    if (!canEdit.value) return false
    return undo.redo({
      silent: opts?.silent,
      onApplied: (entry) => revealUndoContext(entry, opts?.currentArea),
    })
  }

  async function runUndoGroup<T>(
    label: string,
    fn: () => Promise<T>,
    context?: UndoEntry['context'],
  ): Promise<{ result: T; entryId: number | null }> {
    const pid = project.value?.id
    if (!pid) {
      const result = await fn()
      return { result, entryId: null }
    }
    return undo.runGroup({ projectId: pid, label, context }, fn)
  }

  function makeUndoToastAction(entryId: number | null | undefined = undo.lastRecordedId) {
    return undo.makeToastAction(entryId, (entry) => revealUndoContext(entry, 'model'))
  }

  function consumeUndoToastAction(prevEntryId: number | null | undefined) {
    const cur = undo.lastRecordedId
    if (!cur || cur === prevEntryId) return undefined
    return makeUndoToastAction(cur)
  }

  return {
    canUndo,
    canRedo,
    undoBusy,
    nextUndoLabel,
    nextRedoLabel,
    lastUndoEntryId,
    undoLastAction,
    redoLastAction,
    runUndoGroup,
    makeUndoToastAction,
    consumeUndoToastAction,
    project,
    modelRoots,
    packages,
    elements,
    relationships,
    views,
    comments,
    mentionableUsers,
    teamShares,
    participatingTeams,
    assignableOwners,
    synchronizationPoints,
    synchronizationPointByElementId,
    projectPlateaus,
    projectDeliverables,
    upsertSynchronizationPoint,
    removeSynchronizationPointLocal,
    saveSynchronizationPoint,
    removeSynchronizationPoint,
    addSynchronizationPointCriterion,
    patchSynchronizationPointCriterion,
    setSynchronizationPointCriterionFulfilled,
    deleteSynchronizationPointCriterion,
    ownedByMeFilter,
    ownershipRevision,
    informationFlowRevision,
    ownershipOverview,
    ownershipLoading,
    ownershipError,
    loadOwnershipOverview,
    getQualityItem,
    currentUserId,
    isOwnedByCurrentUser,
    isEntityOwnedByMe,
    resolveOwnerDisplayName,
    canManageElement,
    canAssignOwner,
    canEditView,
    canDeleteView,
    isOwnerRelevantElementType,
    departmentFilter,
    viewStatusFilter,
    activeViewId,
    viewSwitchingToId,
    selectedElementId,
    selectedNodeId,
    elementFocus,
    selectedEdgeId,
    selectedRelationshipId,
    inspectorTab,
    selectedAiProvider,
    selectedAiModelId,
    aiChatFocusRequest,
    analysisTabRequest,
    inspectorSectionRequest,
    requestInspectorSection,
    areaState,
    resetAreaState,
    setSelectedAiModel,
    openAiChat,
    elementEditorRequest,
    elementEditorDirty,
    openElementEditor,
    closeElementEditor,
    commentsFocusRequest,
    openAnalysisPanel,
    loading,
    error,
    accessRevoked,
    inspectorDirty,
    registerInspectorFlush,
    flushInspector,
    canEdit,
    canManageProject,
    editableTeamIdSet,
    participatingTeamById,
    canComment,
    getEffectivePackageOwner,
    canEditPackage,
    catalogRevision,
    upsertCatalogReference: upsertElement,
    removeCatalogReference: removeElementLocal,
    canEditElement,
    canEditRelationship,
    canManageView,
    canEditViewContent,
    canManageActiveView,
    canEditActiveViewContent,
    connectionStatus,
    reconnecting,
    reconnectCollaboration,
    presenceUsers,
    draggingNodeId,
    draggingNodeIds,
    draggingEdgeId,
    draggingTreeElementId,
    draggingTreeItem,
    expandedPackageIds,
    collapsedModelRootIds,
    revealedTreeItem,
    modelRootById,
    packageById,
    elementById,
    incompleteJunctionIds,
    relationshipById,
    viewById,
    activeView,
    viewpoints,
    viewpointTenantId,
    canManageViewpoints,
    activeViewpoint,
    getViewpointForView,
    highlightViewpointDeviations,
    viewpointElements,
    allowsViewpointElement,
    activeViewNodeById,
    selectedElement,
    selectedNode,
    selectedEdge,
    selectedRelationship,
    openCommentCountByTarget,
    totalCommentCountByTarget,
    openProjectCommentCount,
    openActiveViewCommentCount,
    getOpenCommentCount,
    getTotalCommentCount,
    getCommentsForTarget,
    isEmpty,
    collaboratorsInActiveView,
    getModelRootForPackage,
    getPackagePathSegments,
    getPackagePathLabel,
    getViewsForElement,
    getRelationshipsForElement,
    hasCrossNotationLinks,
    nextPlacementCoords,
    setActiveView,
    registerCanvasMounted,
    beginViewLoading,
    finishViewSwitch,
    selectElement,
    selectEdge,
    selectRelationship,
    clearSelection,
    setInspectorTab,
    openCommentsForTarget,
    jumpToElementInView,
    focusModelTarget,
    loadProject,
    loadProjectByViewCode,
    loadReadOnlyExportSnapshot(snapshot: McpViewExportSnapshotDto) {
      project.value = {
        id: snapshot.projectId,
        teamId: '',
        teamName: '',
        currentUserRole: 'Viewer',
        name: snapshot.projectName,
        description: '',
        createdAt: snapshot.expiresAtUtc,
        createdByUserId: '',
        isEmpty: snapshot.elements.length === 0 && snapshot.view.nodes.length === 0,
        elementCount: snapshot.elements.length,
        viewCount: 1,
        defaultViewId: snapshot.view.id,
      }
      modelRoots.value = snapshot.modelRoots
      packages.value = snapshot.packages
      elements.value = snapshot.elements
      relationships.value = snapshot.relationships
      views.value = [snapshot.view]
      comments.value = []
      mentionableUsers.value = []
      activeViewId.value = snapshot.view.id
      selectedElementId.value = null
      selectedNodeId.value = null
      selectedEdgeId.value = null
      selectedRelationshipId.value = null
      stagedAiDraft.value = null
      accessRevoked.value = false
      loading.value = false
      error.value = null
    },
    unloadProject,
    updateProject,
    setDefaultView,
    createModelRoot,
    deleteModelRoot,
    createPackage,
    updatePackage,
    deletePackage,
    createElement,
    updateElement,
    deleteElement,
    createRelationship,
    updateRelationship,
    deleteRelationship,
    createView,
    saveInformationFlowView,
    updateView,
    duplicateView,
    reorderTreeItems,
    deleteView,
    createComment,
    updateComment,
    resolveComment,
    deleteComment,
    createElementInActiveView,
    adoptCatalogReference,
    placeExistingElementInActiveView,
    startDraggingNode,
    startDraggingNodes,
    stopDraggingNode,
    stopDraggingNodes,
    isDraggingNode,
    setDraggingTreeElement,
    setDraggingTreeItem,
    toggleModelRootCollapsed,
    togglePackageExpanded,
    explorerAnchor,
    setExplorerAnchor,
    expandTreeOneLevel,
    collapseTreeOneLevel,
    canExpandTreeLevel,
    canCollapseTreeLevel,
    explorerFilters,
    explorerFilterEnv,
    visibleExplorerPackageIds,
    setPackageExpanded,
    expandPackageAncestors,
    revealInTree,
    isPackageDescendantOf,
    commitNodePosition,
    commitNodePositions,
    removeNodeFromView,
    startDraggingEdge,
    stopDraggingEdge,
    updateViewEdge,
    removeEdgeFromView,
    reloadAfterImport,
    stagedAiDraft,
    hasStagedAiDraft,
    aiLayoutOptimizing,
    rowLayoutAligning,
    aiLayoutStatusMessage,
    aiLayoutVersion,
    getAiDraftNodeStatus,
    generateAndStageAiDiagram,
    optimizeActiveViewLayoutWithAi,
    alignActiveViewRows,
    acceptAiDraft,
    discardAiDraft,
    portfolioConfig,
    portfolioItems,
    portfolioTechnologies,
    portfolioModelReviews,
    portfolioPlateaus,
    portfolioExceptionLinkTargets,
    portfolioCapabilityCoverage,
    portfolioCapabilities,
    portfolioSummary,
    portfolioLoading,
    portfolioCanConfigure,
    applicationComponents,
    applicationComponentCount,
    getPortfolioItemForElement,
    getTechnologyItemForElement,
    getCapabilityItemForElement,
    dataPortfolio,
    dataPortfolioAxis,
    dataPortfolioLoading,
    getDataItemForElement,
    ensureDataPortfolioLoaded,
    patchDataGovernance,
    applyPortfolioDataUpdated,
    ensurePortfolioLoaded,
    updatePortfolioConfig,
    updatePortfolioActivePlateau,
    updateApplicationAssessment,
    updateApplicationManualRecommendation,
    patchApplicationPortfolioMetadata,
    setApplicationPlateauStatus,
    patchCapabilityPortfolio,
    setCapabilityPlateauDecision,
    createApplicationException,
    patchApplicationException,
    closeApplicationException,
    deleteApplicationException,
    createApplicationSuccession,
    patchApplicationSuccession,
    deleteApplicationSuccession,
    patchTechnologyGovernance,
    patchElementReview,
    confirmElementReview,
    loadPortfolioHistory,
    applyPortfolioConfigUpdated,
    applyPortfolioAssessmentUpdated,
    applyPortfolioTechnologyUpdated,
    applyPortfolioElementReviewUpdated,
    applyPortfolioCapabilityUpdated,
    impactAnalysis,
    impactLoading,
    impactFocusTargetId,
    hasActiveImpactOverlay,
    impactOverlayByElementId,
    impactOverlayRelationshipIds,
    consistencyReport,
    consistencyLoading,
    runImpactAnalysis,
    setImpactFocusTarget,
    clearImpactAnalysis,
    runConsistencyCheck,
    clearConsistencyReport,
  }
})
