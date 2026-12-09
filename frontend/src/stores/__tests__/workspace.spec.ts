import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { createPinia, setActivePinia } from 'pinia'
import type { DiagramViewDto, PackageDto, ProjectWorkspaceDto, ViewpointDto } from '@/types/models'

const storageMock = new Map<string, string>()
Object.defineProperty(globalThis, 'localStorage', {
  value: {
    getItem: (key: string) => storageMock.get(key) ?? null,
    setItem: (key: string, value: string) => {
      storageMock.set(key, value)
    },
    removeItem: (key: string) => {
      storageMock.delete(key)
    },
    clear: () => storageMock.clear(),
  },
  configurable: true,
})

Object.defineProperty(globalThis, 'sessionStorage', {
  value: {
    getItem: () => null,
    setItem: () => undefined,
    removeItem: () => undefined,
    clear: () => undefined,
  },
  configurable: true,
})

const mockUpdateView = vi.fn()
const mockUpdatePackage = vi.fn()
const mockGetWorkspace = vi.fn()
const mockListViewpoints = vi.fn()
const mockGetImpactAnalysis = vi.fn()
const mockGetConsistencyCheck = vi.fn()
const mockGetProjectAccess = vi.fn()
const mockGetMentionableUsers = vi.fn()
const mockBatchUpdateViewLayout = vi.fn()
const mockMoveViewNode = vi.fn()
const mockGetDataPortfolio = vi.fn()
const mockPatchDataGovernance = vi.fn()

vi.mock('@/services/api', () => ({
  ApiError: class ApiError extends Error {},
  api: {
    getWorkspace: (...args: unknown[]) => mockGetWorkspace(...args),
    listWorkspaceViewpoints: (...args: unknown[]) => mockListViewpoints(...args),
    updateView: (...args: unknown[]) => mockUpdateView(...args),
    updatePackage: (...args: unknown[]) => mockUpdatePackage(...args),
    getImpactAnalysis: (...args: unknown[]) => mockGetImpactAnalysis(...args),
    getConsistencyCheck: (...args: unknown[]) => mockGetConsistencyCheck(...args),
    getProjectAccess: (...args: unknown[]) => mockGetProjectAccess(...args),
    getMentionableUsers: (...args: unknown[]) => mockGetMentionableUsers(...args),
    batchUpdateViewLayout: (...args: unknown[]) => mockBatchUpdateViewLayout(...args),
    moveViewNode: (...args: unknown[]) => mockMoveViewNode(...args),
    getDataPortfolio: (...args: unknown[]) => mockGetDataPortfolio(...args),
    patchDataGovernance: (...args: unknown[]) => mockPatchDataGovernance(...args),
  },
}))

vi.mock('@/services/signalr', () => ({
  collaborationClient: {
    connect: vi.fn().mockResolvedValue(undefined),
    disconnect: vi.fn().mockResolvedValue(undefined),
    setActiveView: vi.fn().mockResolvedValue(undefined),
  },
}))

import { useWorkspaceStore } from '@/stores/workspace'
import { useAuthStore } from '@/stores/auth'
import { collaborationClient } from '@/services/signalr'
import { ApiError } from '@/services/api'
import type { ModelElementDto, ModelRelationshipDto, SynchronizationPointDto } from '@/types/models'
import { buildElementInversePatch, buildRelationshipInversePatch } from '@/utils/undoHelpers'
import { visibleAreas } from '@/utils/workspaceAreas'
import { viewEdgeRoutingCache } from '@/utils/edgeRoutingCache'

type CapturedHandlers = {
  onElementUpdated: (el: ModelElementDto) => void
  onViewUpdated: (v: DiagramViewDto) => void
  onViewpointsChanged: () => void
  onElementDeleted: (elementId: string) => void
  onRelationshipCreated: (rel: ModelRelationshipDto) => void
  onRelationshipUpdated: (rel: ModelRelationshipDto) => void
  onViewEdgeRemoved: (payload: { viewId: string; edgeId: string }) => void
  onRelationshipDeleted: (id: string) => void
  onPackageDeleted: (packageId: string) => void
  onSynchronizationPointUpdated: (dto: SynchronizationPointDto) => void
  onSynchronizationPointDeleted: (evt: { id: string; elementId: string; projectId: string }) => void
}

function capturedSignalRHandlers(): CapturedHandlers {
  const calls = (collaborationClient.connect as unknown as { mock: { calls: unknown[][] } }).mock.calls
  return calls[calls.length - 1][2] as CapturedHandlers
}

function createSampleWorkspace(): ProjectWorkspaceDto {
  return {
    project: {
      id: 'proj-1',
      teamId: 'team-ea',
      teamName: 'Enterprise Architecture',
      currentUserRole: 'Editor',
      name: 'Unternehmensmodell',
      description: '',
      createdAt: '2026-11-27T10:00:00Z',
      createdByUserId: 'user-ea',
      isEmpty: false,
      elementCount: 2,
      viewCount: 2,
      defaultViewId: 'view-sales',
      canManageProject: false,
      editableTeamIds: ['team-sales'],
      sharedTeamCount: 2,
    },
    modelRoots: [
      { id: 'root-1', projectId: 'proj-1', name: 'Architektur', notation: 'Mixed', sortOrder: 0 },
    ],
    packages: [
      {
        id: 'pkg-sales',
        projectId: 'proj-1',
        modelRootId: 'root-1',
        parentPackageId: null,
        name: '01 Vertrieb',
        description: '',
        sortOrder: 0,
        ownerTeamId: 'team-sales',
      },
      {
        id: 'pkg-sales-sub',
        projectId: 'proj-1',
        modelRootId: 'root-1',
        parentPackageId: 'pkg-sales',
        name: 'Angebotsprozesse',
        description: '',
        sortOrder: 0,
        ownerTeamId: null,
      },
      {
        id: 'pkg-it',
        projectId: 'proj-1',
        modelRootId: 'root-1',
        parentPackageId: null,
        name: '02 IT-Systeme',
        description: '',
        sortOrder: 1,
        ownerTeamId: 'team-it',
      },
    ],
    elements: [
      {
        id: 'el-sales',
        projectId: 'proj-1',
        packageId: 'pkg-sales-sub',
        elementType: 'ArchiMate_BusinessProcess',
        title: 'Auftragsprüfung',
        alias: '',
        description: '',
        tags: [],
        updatedAt: '2026-11-27T10:00:00Z',
      },
      {
        id: 'el-it',
        projectId: 'proj-1',
        packageId: 'pkg-it',
        elementType: 'ArchiMate_ApplicationComponent',
        title: 'SAP ERP',
        alias: '',
        description: '',
        tags: [],
        updatedAt: '2026-11-27T10:00:00Z',
      },
    ],
    relationships: [
      {
        id: 'rel-cross',
        projectId: 'proj-1',
        sourceElementId: 'el-it',
        targetElementId: 'el-sales',
        relationshipType: 'Serving',
        name: 'unterstützt',
        description: '',
      },
    ],
    views: [
      {
        id: 'view-sales',
        projectId: 'proj-1',
        packageId: 'pkg-sales-sub',
        shortCode: 'abc12345',
        name: 'Vertriebsprozess',
        viewType: 'ArchiMateLayered',
        description: '',
        status: 'Draft',
        isLocked: false,
        nodes: [
          { id: 'node-1', viewId: 'view-sales', elementId: 'el-sales', x: 100, y: 100, width: 180, height: 80 },
        ],
        edges: [],
      },
      {
        id: 'view-it',
        projectId: 'proj-1',
        packageId: 'pkg-it',
        shortCode: 'xyz98765',
        name: 'IT-Landschaft',
        viewType: 'ArchiMateApplication',
        description: '',
        status: 'Approved',
        isLocked: false,
        nodes: [],
        edges: [],
      },
    ],
    comments: [],
    mentionableUsers: [],
    teamShares: [
      { teamId: 'team-sales', teamName: 'Vertrieb', role: 'Editor', createdAt: '2026-11-27T10:00:00Z' },
      { teamId: 'team-it', teamName: 'IT-Plattform', role: 'Editor', createdAt: '2026-11-27T10:00:00Z' },
    ],
    participatingTeams: [
      { id: 'team-ea', name: 'Enterprise Architecture' },
      { id: 'team-sales', name: 'Vertrieb' },
      { id: 'team-it', name: 'IT-Plattform' },
    ],
  }
}

describe('useWorkspaceStore — DTO merges & departmental permissions', () => {
  beforeEach(() => {
    setActivePinia(createPinia())
    storageMock.clear()
    vi.clearAllMocks()
  })

  it('refreshes a shared viewpoint and follows view switches without touching diagram geometry', async () => {
    const model = createSampleWorkspace()
    const view = model.views[0]!
    const viewpoint: ViewpointDto = {
      id: 'vp', name: 'Applikationen', stakeholders: 'Betrieb', concerns: 'Abhängigkeiten',
      description: '', category: 'Custom', isBuiltIn: false,
      elementTypes: ['ArchiMate_ApplicationComponent'], relationshipTypes: ['Serving'],
    }
    model.viewpoints = [viewpoint]
    view.viewpointId = viewpoint.id
    mockGetWorkspace.mockResolvedValue(model)
    const store = useWorkspaceStore()
    await store.loadProject('proj-1')

    expect(store.activeViewpoint?.id).toBe(viewpoint.id)
    expect(store.viewpointElements.map(e => e.id)).toEqual(['el-it'])
    expect(store.activeView?.nodes).toEqual(view.nodes)

    mockListViewpoints.mockResolvedValue([{ ...viewpoint, elementTypes: ['ArchiMate_BusinessProcess'] }])
    capturedSignalRHandlers().onViewpointsChanged()
    await vi.waitFor(() => expect(store.viewpointElements.map(e => e.id)).toEqual(['el-sales']))
    expect(store.activeView?.nodes).toEqual(view.nodes)

    await store.setActiveView('view-it')
    expect(store.activeViewpoint).toBeNull()
    expect(store.viewpointElements).toHaveLength(2)
    await store.setActiveView(view.id)
    capturedSignalRHandlers().onViewUpdated({ ...view, viewpointId: null })
    expect(store.viewpointElements).toHaveLength(2)
    expect(store.activeView?.nodes).toEqual(view.nodes)
  })

  it('keeps adopted elements read-only and ignores stale publication events', async () => {
    const ws = createSampleWorkspace()
    mockGetWorkspace.mockResolvedValue(ws)
    const store = useWorkspaceStore()
    await store.loadProject('proj-1')
    const el = ws.elements[0]
    const catalogReference = { entryId: 'publication', publisher: 'Produktion', version: 2, deprecated: true,
      owner: 'Fachstelle', standardStatus: 'Approved' as const, strategicRecommendation: 'ReplacementPlanned' as const }
    store.upsertCatalogReference({ ...el, title: 'Stand zwei', catalogReference })
    store.upsertCatalogReference({ ...el, catalogReference: { ...catalogReference, version: 1, deprecated: false } })
    store.upsertCatalogReference({ ...el, catalogReference: { ...catalogReference, deprecated: false } })
    expect(store.elementById.get(el.id)?.title).toBe('Stand zwei')
    expect(store.elementById.get(el.id)?.catalogReference).toEqual(catalogReference)
    expect(store.canEditElement(el.id)).toBe(false)
  })

  it('updateView preserves status, isLocked, updatedByDisplayName, existing nodes and any future DTO fields', async () => {
    const ws = createSampleWorkspace()
    mockGetWorkspace.mockResolvedValue(ws)

    const store = useWorkspaceStore()
    await store.loadProject('proj-1')

    const updatedFromApi: DiagramViewDto & { futureFlag?: string } = {
      ...ws.views[0],
      status: 'Approved',
      isLocked: true,
      updatedAt: '2026-11-27T14:00:00Z',
      updatedByUserId: 'user-sales',
      updatedByDisplayName: 'Sven Vertrieb',
      nodes: [], // simulate partial payload without nodes
      futureFlag: 'must-survive-merge',
    }
    mockUpdateView.mockResolvedValue(updatedFromApi)

    await store.updateView('view-sales', { status: 'Approved', isLocked: true })

    const active = store.activeView as (DiagramViewDto & { futureFlag?: string }) | null
    expect(active).not.toBeNull()
    expect(active?.status).toBe('Approved')
    expect(active?.isLocked).toBe(true)
    expect(active?.updatedByDisplayName).toBe('Sven Vertrieb')
    // Existing nodes preserved when payload omits them
    expect(active?.nodes).toHaveLength(1)
    // Spread-first guarantees future DTO properties are never silently dropped
    expect(active?.futureFlag).toBe('must-survive-merge')
    // Locking immediately disables canvas content editing while keeping view management enabled
    expect(store.canManageActiveView).toBe(true)
    expect(store.canEditActiveViewContent).toBe(false)
  })

  it('updatePackage preserves ownerTeamId', async () => {
    const ws = createSampleWorkspace()
    mockGetWorkspace.mockResolvedValue(ws)

    const store = useWorkspaceStore()
    await store.loadProject('proj-1')

    const updatedPkg: PackageDto = {
      ...ws.packages[2],
      ownerTeamId: 'team-sales',
    }
    mockUpdatePackage.mockResolvedValue(updatedPkg)

    await store.updatePackage('pkg-it', { ownerTeamId: 'team-sales' })
    expect(store.packageById.get('pkg-it')?.ownerTeamId).toBe('team-sales')
  })

  it('resolves inherited package ownership and enforces departmental edit permissions', async () => {
    const ws = createSampleWorkspace()
    mockGetWorkspace.mockResolvedValue(ws)

    const store = useWorkspaceStore()
    await store.loadProject('proj-1')

    // Inherited ownership on sub-package
    const subOwner = store.getEffectivePackageOwner('pkg-sales-sub')
    expect(subOwner).toEqual({ teamId: 'team-sales', teamName: 'Vertrieb', isInherited: true })

    // Sales editor can edit own packages/elements/views, but not IT's
    expect(store.canEditPackage('pkg-sales')).toBe(true)
    expect(store.canEditPackage('pkg-sales-sub')).toBe(true)
    expect(store.canEditElement('el-sales')).toBe(true)
    expect(store.canEditViewContent('view-sales')).toBe(true)

    expect(store.canEditPackage('pkg-it')).toBe(false)
    expect(store.canEditElement('el-it')).toBe(false)
    expect(store.canManageView('view-it')).toBe(false)
    expect(store.canEditViewContent('view-it')).toBe(false)

    // Cross-department relationship involving at least one editable endpoint is editable
    expect(store.canEditRelationship('rel-cross')).toBe(true)
  })

  it('merges portfolio config & assessment SignalR updates spread-first and recomputes classification reactively', async () => {
    const ws = createSampleWorkspace()
    mockGetWorkspace.mockResolvedValue(ws)

    const store = useWorkspaceStore()
    await store.loadProject('proj-1')

    // Non-owner editor cannot configure portfolio, and el-it belongs to foreign team-it package
    expect(store.portfolioCanConfigure).toBe(false)
    expect(store.applicationComponentCount).toBe(1)

    store.applyPortfolioConfigUpdated({
      projectId: 'proj-1',
      config: {
        projectId: 'proj-1',
        businessThreshold: 3.0,
        technicalThreshold: 3.0,
        invest: { label: 'Investieren', bgColor: '#e4f2e9', pointColor: '#26764d' },
        migrate: { label: 'Migrieren', bgColor: '#fff1d9', pointColor: '#a66b1e' },
        sustain: { label: 'Weiterbetreiben', bgColor: '#e5eef9', pointColor: '#386da1' },
        retire: { label: 'Ausser Betrieb nehmen', bgColor: '#fae7e6', pointColor: '#ae4444' },
        defaultSizeProperty: 'None',
        defaultColorProperty: 'EffectiveRecommendation',
        visibleProperties: ['AnnualOperatingCost', 'BusinessCriticality'],
        currencyCode: 'CHF',
        reviewIntervalMonths: 12,
        criteria: [
          { id: 'c-biz', dimension: 'Business', name: 'Nutzen', description: '', weight: 1, sortOrder: 0 },
          { id: 'c-tech', dimension: 'Technical', name: 'Wartbarkeit', description: '', weight: 1, sortOrder: 0 },
        ],
        updatedAt: '2026-11-27T12:00:00Z',
      },
    })

    store.applyPortfolioAssessmentUpdated({
      projectId: 'proj-1',
      item: {
        elementId: 'el-it',
        packageId: 'pkg-it',
        packagePath: '02 IT-Systeme',
        title: 'SAP ERP',
        alias: '',
        description: '',
        businessScore: 4,
        technicalScore: 4,
        ratedBusinessCriteriaCount: 1,
        totalBusinessCriteriaCount: 1,
        ratedTechnicalCriteriaCount: 1,
        totalTechnicalCriteriaCount: 1,
        autoRecommendation: 'Invest',
        manualRecommendation: 'Migrate',
        manualJustification: 'Migration auf S/4HANA geplant',
        effectiveRecommendation: 'Migrate',
        hasManualOverride: true,
        annualOperatingCost: 300000,
        businessCriticality: 'VeryHigh',
        lifecycleStatus: 'Active',
        organizationalUnit: 'IT',
        applicationCategory: 'ERP',
        owner: 'IT-Leitung',
        isReviewDue: false,
        canEdit: false,
        scores: [
          { criterionId: 'c-biz', score: 4 },
          { criterionId: 'c-tech', score: 4 },
        ],
      },
    })

    const item = store.getPortfolioItemForElement('el-it')
    expect(item?.autoRecommendation).toBe('Invest')
    expect(item?.manualRecommendation).toBe('Migrate')
    expect(item?.canEdit).toBe(false)
    expect(store.portfolioSummary.migrateCount).toBe(1)

    // Raising business threshold above 4.0 immediately reclassifies Auto -> Sustain while preserving Manual -> Migrate
    store.applyPortfolioConfigUpdated({
      projectId: 'proj-1',
      config: {
        ...store.portfolioConfig!,
        businessThreshold: 4.5,
      },
    })

    const recalculated = store.getPortfolioItemForElement('el-it')
    expect(recalculated?.autoRecommendation).toBe('Sustain')
    expect(recalculated?.manualRecommendation).toBe('Migrate')
    expect(recalculated?.manualJustification).toBe('Migration auf S/4HANA geplant')
  })

  it('reactively switches activePlateauTargetStatus, propagates shared technology updates, and enforces package permissions on technologies and reviews', async () => {
    const ws = createSampleWorkspace()
    ws.elements.push(
      {
        id: 'el-tech-sales',
        projectId: 'proj-1',
        packageId: 'pkg-sales',
        elementType: 'ArchiMate_SystemSoftware',
        title: 'PostgreSQL 16',
        alias: '',
        description: '',
        tags: [],
        updatedAt: '2026-11-27T10:00:00Z',
        vendorSupportEndDate: null,
        technologyStandardStatus: null,
        lastReviewedAt: null,
      },
      {
        id: 'el-tech-it',
        projectId: 'proj-1',
        packageId: 'pkg-it',
        elementType: 'ArchiMate_Node',
        title: 'Core Host',
        alias: '',
        description: '',
        tags: [],
        updatedAt: '2026-11-27T10:00:00Z',
        vendorSupportEndDate: null,
        technologyStandardStatus: null,
        lastReviewedAt: null,
      },
      {
        id: 'el-plateau-1',
        projectId: 'proj-1',
        packageId: 'pkg-it',
        elementType: 'ArchiMate_Plateau',
        title: 'Plateau 2027',
        alias: '',
        description: '',
        tags: [],
        updatedAt: '2026-11-27T10:00:00Z',
      },
      {
        id: 'el-plateau-2',
        projectId: 'proj-1',
        packageId: 'pkg-it',
        elementType: 'ArchiMate_Plateau',
        title: 'Plateau 2029',
        alias: '',
        description: '',
        tags: [],
        updatedAt: '2026-11-27T10:00:00Z',
      },
    )
    mockGetWorkspace.mockResolvedValue(ws)

    const store = useWorkspaceStore()
    await store.loadProject('proj-1')
    expect(store.activeViewId).toBe('view-sales')

    store.applyPortfolioConfigUpdated({
      projectId: 'proj-1',
      config: {
        projectId: 'proj-1',
        businessThreshold: 3.0,
        technicalThreshold: 3.0,
        invest: { label: 'Investieren', bgColor: '#e4f2e9', pointColor: '#26764d' },
        migrate: { label: 'Migrieren', bgColor: '#fff1d9', pointColor: '#a66b1e' },
        sustain: { label: 'Weiterbetreiben', bgColor: '#e5eef9', pointColor: '#386da1' },
        retire: { label: 'Ausser Betrieb nehmen', bgColor: '#fae7e6', pointColor: '#ae4444' },
        defaultSizeProperty: 'None',
        defaultColorProperty: 'EffectiveRecommendation',
        visibleProperties: ['AnnualOperatingCost' as const],
        currencyCode: 'CHF',
        reviewIntervalMonths: 12,
        criteria: [],
        updatedAt: '2026-11-27T12:00:00Z',
        activePlateauElementId: 'el-plateau-1',
        activePlateauTitle: 'Plateau 2027',
      },
    })

    store.applyPortfolioAssessmentUpdated({
      projectId: 'proj-1',
      item: {
        elementId: 'el-it',
        packageId: 'pkg-it',
        packagePath: '02 IT-Systeme',
        title: 'SAP ERP',
        alias: '',
        description: '',
        businessScore: null,
        technicalScore: null,
        ratedBusinessCriteriaCount: 0,
        totalBusinessCriteriaCount: 0,
        ratedTechnicalCriteriaCount: 0,
        totalTechnicalCriteriaCount: 0,
        autoRecommendation: 'Unclassified',
        manualRecommendation: null,
        manualJustification: '',
        effectiveRecommendation: 'Unclassified',
        hasManualOverride: false,
        annualOperatingCost: 150000,
        businessCriticality: 'High',
        lifecycleStatus: 'Active',
        organizationalUnit: 'IT',
        applicationCategory: 'ERP',
        owner: 'IT',
        lastAssessedAt: '2026-11-01T10:00:00Z',
        isReviewDue: false,
        canEdit: false,
        scores: [],
        endOfLifeDate: '2029-12-31',
        plateauStatuses: [
          {
            plateauElementId: 'el-plateau-1',
            plateauTitle: 'Plateau 2027',
            targetStatus: 'InTarget',
            updatedAt: '2026-11-27T10:00:00Z',
          },
          {
            plateauElementId: 'el-plateau-2',
            plateauTitle: 'Plateau 2029',
            targetStatus: 'OutOfTarget',
            updatedAt: '2026-11-27T10:00:00Z',
          },
        ],
        technologies: [
          {
            elementId: 'el-tech-sales',
            title: 'PostgreSQL 16',
            elementType: 'ArchiMate_SystemSoftware',
            vendorSupportEndDate: null,
            technologyStandardStatus: null,
            linkKind: 'DirectServing',
          },
        ],
        capabilities: [],
        exceptions: [],
        applicationInterfaces: [],
        flows: [],
        missingFields: ['capability'],
      },
    })

    // Active plateau 1 -> InTarget
    expect(store.getPortfolioItemForElement('el-it')?.activePlateauTargetStatus).toBe('InTarget')

    // Switching active plateau to Plateau 2029 immediately reflects OutOfTarget
    store.applyPortfolioConfigUpdated({
      projectId: 'proj-1',
      config: {
        ...store.portfolioConfig!,
        activePlateauElementId: 'el-plateau-2',
        activePlateauTitle: 'Plateau 2029',
      },
    })
    expect(store.getPortfolioItemForElement('el-it')?.activePlateauTargetStatus).toBe('OutOfTarget')

    // Shared technology update via SignalR propagates to portfolioTechnologies, semantic element, AND linked application!
    store.applyPortfolioTechnologyUpdated({
      projectId: 'proj-1',
      item: {
        elementId: 'el-tech-sales',
        packageId: 'pkg-sales',
        packagePath: '01 Vertrieb',
        elementType: 'ArchiMate_SystemSoftware',
        title: 'PostgreSQL 16',
        alias: '',
        description: '',
        vendorSupportEndDate: '2028-11-14',
        technologyStandardStatus: 'Approved',
        technologyAnnualCost: 600,
        lastReviewedAt: null,
        updatedAt: '2026-11-27T10:00:00Z',
        canEdit: true,
        linkedApplications: [{ elementId: 'el-it', title: 'SAP ERP', packagePath: '02 IT-Systeme', linkKind: 'DirectServing' }],
        missingFields: [],
      },
    })

    expect(store.elementById.get('el-tech-sales')?.technologyStandardStatus).toBe('Approved')
    expect(store.getTechnologyItemForElement('el-tech-sales')?.vendorSupportEndDate).toBe('2028-11-14')
    expect(store.getPortfolioItemForElement('el-it')?.technologies?.[0].technologyStandardStatus).toBe('Approved')
    expect(store.getPortfolioItemForElement('el-it')?.technologies?.[0].vendorSupportEndDate).toBe('2028-11-14')

    // Technology cost spreads live to the using application (own 150000 + allocated 600) and survives the merge spread-first
    expect(store.elementById.get('el-tech-sales')?.technologyAnnualCost).toBe(600)
    expect(store.getTechnologyItemForElement('el-tech-sales')?.technologyAnnualCost).toBe(600)
    expect(store.getTechnologyItemForElement('el-tech-sales')?.costSharingApplications).toBe(1)
    expect(store.getPortfolioItemForElement('el-it')?.allocatedTechnologyCost).toBe(600)
    expect(store.getPortfolioItemForElement('el-it')?.totalAnnualCost).toBe(150600)
    expect(store.getPortfolioItemForElement('el-it')?.technologyCostShares?.[0]).toMatchObject({ elementId: 'el-tech-sales', sharedByApplications: 1 })

    // Package ownership governs canEdit on technologies & model reviews
    expect(store.getTechnologyItemForElement('el-tech-sales')?.canEdit).toBe(true)
    expect(store.getTechnologyItemForElement('el-tech-it')?.canEdit).toBe(false)
    expect(store.portfolioModelReviews.find((r) => r.elementId === 'el-sales')?.canEdit).toBe(true)
    expect(store.portfolioModelReviews.find((r) => r.elementId === 'el-it')?.canEdit).toBe(false)

    // Model review update updates lastReviewedAt without touching TIME lastAssessedAt or activeViewId
    store.applyPortfolioElementReviewUpdated({
      projectId: 'proj-1',
      item: {
        elementId: 'el-it',
        packageId: 'pkg-it',
        packagePath: '02 IT-Systeme',
        elementType: 'ArchiMate_ApplicationComponent',
        title: 'SAP ERP',
        alias: '',
        lastReviewedAt: '2026-11-27',
        lastReviewedByDisplayName: 'Alice',
        updatedAt: '2026-11-27T10:00:00Z',
        canEdit: false,
      },
    })
    expect(store.getPortfolioItemForElement('el-it')?.lastReviewedAt).toBe('2026-11-27')
    expect(store.getPortfolioItemForElement('el-it')?.lastAssessedAt).toBe('2026-11-01T10:00:00Z')
    // Active view remains preserved for returning from Portfolio -> Diagramme
    expect(store.activeViewId).toBe('view-sales')
  })

  it('tracks element editor requests and comment focus requests, and resets them on unload', async () => {
    const store = useWorkspaceStore()
    await store.loadProject('proj-1')

    expect(store.elementEditorRequest).toBeNull()
    store.openElementEditor('el-it')
    const first = store.elementEditorRequest
    expect(first).toMatchObject({ elementId: 'el-it', tab: null })
    store.openElementEditor('el-it', 'operations')
    expect(store.elementEditorRequest?.seq).toBeGreaterThan(first!.seq)
    expect(store.elementEditorRequest?.tab).toBe('operations')

    store.elementEditorDirty = true
    store.closeElementEditor()
    expect(store.elementEditorRequest).toBeNull()
    expect(store.elementEditorDirty).toBe(false)

    if (store.canComment) {
      const before = store.commentsFocusRequest?.seq ?? 0
      await store.openCommentsForTarget('Element', 'el-it')
      expect(store.commentsFocusRequest?.seq).toBeGreaterThan(before)
      expect(store.inspectorTab).toBe('comments')
    }

    store.openElementEditor('el-it')
    store.elementEditorDirty = true
    await store.unloadProject()
    expect(store.elementEditorRequest).toBeNull()
    expect(store.elementEditorDirty).toBe(false)
  })

  it('saves pending inspector input before unloading the project, while the model is still loaded', async () => {
    const ws = createSampleWorkspace()
    mockGetWorkspace.mockResolvedValue(ws)
    const store = useWorkspaceStore()
    await store.loadProject('proj-1')

    // Nothing pending: the handler is not called
    const handler = vi.fn(async () => true)
    const unregister = store.registerInspectorFlush(handler)
    expect(await store.flushInspector()).toBe(true)
    expect(handler).not.toHaveBeenCalled()

    // Pending input: saved first, with the elements still in the store
    let elementCountDuringFlush = -1
    handler.mockImplementation(async () => {
      elementCountDuringFlush = store.elements.length
      return true
    })
    store.inspectorDirty = true
    await store.unloadProject()
    expect(handler).toHaveBeenCalledTimes(1)
    expect(elementCountDuringFlush).toBe(ws.elements.length)
    expect(store.elements).toHaveLength(0)

    // A failed save is reported, so a navigation guard can stop
    handler.mockResolvedValue(false)
    store.inspectorDirty = true
    expect(await store.flushInspector()).toBe(false)

    // Revoked access: nothing to save any more
    store.accessRevoked = true
    expect(await store.flushInspector()).toBe(true)
    store.accessRevoked = false

    // After unregistering (inspector closed) the flush is a no-op
    unregister()
    handler.mockClear()
    expect(await store.flushInspector()).toBe(true)
    expect(handler).not.toHaveBeenCalled()
  })

  it('merges capability portfolio items spread-first and updates active plateau decision on config change', async () => {
    const store = useWorkspaceStore()
    await store.loadProject('proj-1')

    const baseConfig = {
      projectId: 'proj-1',
      businessThreshold: 3.0,
      technicalThreshold: 3.0,
      invest: { label: 'Investieren', bgColor: '#e4f2e9', pointColor: '#26764d' },
      migrate: { label: 'Migrieren', bgColor: '#fff1d9', pointColor: '#a66b1e' },
      sustain: { label: 'Weiterbetreiben', bgColor: '#e5eef9', pointColor: '#386da1' },
      retire: { label: 'Ausser Betrieb nehmen', bgColor: '#fae7e6', pointColor: '#ae4444' },
      defaultSizeProperty: 'None' as const,
      defaultColorProperty: 'EffectiveRecommendation' as const,
      visibleProperties: ['AnnualOperatingCost' as const],
      currencyCode: 'CHF',
      reviewIntervalMonths: 12,
      criteria: [],
      updatedAt: '2026-12-01T00:00:00Z',
    }

    store.applyPortfolioConfigUpdated({
      projectId: 'proj-1',
      config: {
        ...baseConfig,
        activePlateauElementId: 'el-plateau-1',
        activePlateauTitle: 'Plateau 2027',
      },
    })

    store.applyPortfolioCapabilityUpdated({
      projectId: 'proj-1',
      items: [
        {
          elementId: 'cap-1',
          packageId: 'pkg-sales',
          packagePath: '01 Vertrieb',
          title: 'Kundenmanagement',
          alias: '',
          description: 'Stammdaten',
          isCatalogReference: false,
          level: 2,
          childCapabilityIds: [],
          effectiveDomainRole: 'Core',
          differentiation: 'Differentiating',
          strategicImportance: 5,
          processMaturity: 3,
          currentMaturity: 3.0,
          targetMaturity: 4.5,
          maturityGap: 1.5,
          technologyHealthFactors: [],
          directApplications: [],
          rollupApplications: [],
          activeApplicationCount: 1,
          coverageStatus: 'Covered',
          riskApplicationCount: 0,
          goalsAndOutcomes: [],
          valueStreams: [],
          coursesOfAction: [],
          businessProcesses: [],
          applicationServices: [],
          dataObjects: [],
          resourcesAndActors: [],
          workPackagesAndGaps: [],
          activePlateauDecision: 'Improve',
          plateauDecisions: [
            { plateauElementId: 'el-plateau-1', plateauTitle: 'Plateau 2027', decision: 'Improve', rationale: '', updatedAt: '2026-12-01T00:00:00Z' },
            { plateauElementId: 'el-plateau-2', plateauTitle: 'Plateau 2029', decision: 'Keep', rationale: '', updatedAt: '2026-12-01T00:00:00Z' },
          ],
          updatedAt: '2026-12-01T00:00:00Z',
          canEdit: true,
          missingFields: [],
          hasHowNamingWarning: false,
        },
      ],
      capabilityCoverage: [],
      summary: {
        totalApplications: 0,
        classifiedCount: 0,
        unclassifiedCount: 0,
        investCount: 0,
        migrateCount: 0,
        sustainCount: 0,
        retireCount: 0,
        manualOverrideCount: 0,
        reviewDueCount: 0,
        missingApplicationDataCount: 0,
        missingCapabilityCount: 0,
        openExceptionsCount: 0,
        technologiesCount: 0,
        missingTechnologyDataCount: 0,
        totalModelElementsCount: 0,
        reviewedModelElementsCount: 0,
        unreviewedModelElementsCount: 0,
      },
    })

    expect(store.getCapabilityItemForElement('cap-1')?.strategicImportance).toBe(5)
    expect(store.getCapabilityItemForElement('cap-1')?.activePlateauDecision).toBe('Improve')

    store.applyPortfolioConfigUpdated({
      projectId: 'proj-1',
      config: {
        ...baseConfig,
        activePlateauElementId: 'el-plateau-2',
        activePlateauTitle: 'Plateau 2029',
      },
    })
    expect(store.getCapabilityItemForElement('cap-1')?.activePlateauDecision).toBe('Keep')
  })

  describe('data portfolio (Portfolio › Daten)', () => {
    const dataItem = (extra: Record<string, unknown> = {}) => ({
      elementId: 'do-1',
      packageId: 'pkg-it',
      packagePath: '02 IT-Systeme',
      elementType: 'ArchiMate_DataObject',
      title: 'Kundendaten',
      alias: '',
      description: '',
      isCatalogReference: false,
      classification: 'Internal',
      systemOfRecordIsExplicit: false,
      writerCount: 0,
      readerCount: 0,
      qualityScore: 70,
      qualityLevel: 'NeedsAttention',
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
    })
    const portfolio = (items: unknown[]) => ({
      axis: 'applications',
      items,
      columns: [],
      cells: [],
      conflicts: [],
      summary: {
        totalCount: items.length,
        businessObjectCount: 0,
        dataObjectCount: items.length,
        personalDataCount: 0,
        unclassifiedCount: 0,
        conflictCount: 0,
        missingDataCount: 0,
        withoutSystemOfRecordCount: 0,
      },
    })

    it('loads lazily per project and axis and merges SignalR items spread-first', async () => {
      const store = useWorkspaceStore()
      await store.loadProject('proj-1')
      mockGetDataPortfolio.mockResolvedValue(portfolio([dataItem()]))

      await store.ensureDataPortfolioLoaded()
      await store.ensureDataPortfolioLoaded()
      expect(mockGetDataPortfolio).toHaveBeenCalledTimes(1)
      expect(mockGetDataPortfolio).toHaveBeenCalledWith('proj-1', 'applications')

      await store.ensureDataPortfolioLoaded('processes')
      expect(mockGetDataPortfolio).toHaveBeenCalledTimes(2)
      expect(store.dataPortfolioAxis).toBe('processes')

      // a partial incoming item must not drop fields the store already knows (future DTO fields included)
      store.applyPortfolioDataUpdated({
        projectId: 'proj-1',
        elementId: 'do-1',
        item: { ...dataItem({ retentionMonths: 24 }), futureField: 'kept' } as never,
      })
      const merged = store.getDataItemForElement('do-1') as unknown as Record<string, unknown>
      expect(merged.retentionMonths).toBe(24)
      expect(merged.classification).toBe('Internal')
      expect(merged.futureField).toBe('kept')

      // events of another workspace are ignored
      store.applyPortfolioDataUpdated({ projectId: 'proj-2', elementId: 'do-1', item: dataItem({ title: 'Fremd' }) as never })
      expect(store.getDataItemForElement('do-1')?.title).toBe('Kundendaten')
    })

    it('patches governance fields, mirrors them onto the element and records an undo step', async () => {
      const ws = createSampleWorkspace()
      ws.elements.push({
        id: 'do-1',
        projectId: 'proj-1',
        packageId: 'pkg-it',
        elementType: 'ArchiMate_DataObject',
        title: 'Kundendaten',
        alias: '',
        description: '',
        tags: [],
        updatedAt: '2026-11-27T10:00:00Z',
      })
      mockGetWorkspace.mockResolvedValue(ws)
      const store = useWorkspaceStore()
      await store.loadProject('proj-1')
      mockGetDataPortfolio.mockResolvedValue(portfolio([dataItem()]))
      await store.ensureDataPortfolioLoaded()

      mockPatchDataGovernance.mockResolvedValueOnce(dataItem({ classification: 'Secret', retentionMonths: 12 }))
      await store.patchDataGovernance('do-1', { classification: 'Secret', retentionMonths: 12 })

      expect(mockPatchDataGovernance).toHaveBeenCalledWith('proj-1', 'do-1', { classification: 'Secret', retentionMonths: 12 })
      expect(store.getDataItemForElement('do-1')?.classification).toBe('Secret')
      expect(store.elementById.get('do-1')?.dataGovernance?.classification).toBe('Secret')
      expect(store.elementById.get('do-1')?.dataGovernance?.retentionMonths).toBe(12)

      // undo sends the previous values (explicit null clears a field that was not set before)
      mockPatchDataGovernance.mockResolvedValueOnce(dataItem())
      await store.undoLastAction({ currentArea: 'portfolio' })
      expect(mockPatchDataGovernance).toHaveBeenLastCalledWith('proj-1', 'do-1', {
        classification: 'Internal',
        retentionMonths: null,
        justification: 'Rückgängig gemacht',
      })
    })
  })

  it('passes direction "both" through to the impact analysis API', async () => {
    const store = useWorkspaceStore()
    await store.loadProject('proj-1')
    mockGetImpactAnalysis.mockResolvedValueOnce({
      rootElement: { elementId: 'el-it' },
      direction: 'both',
      impactedElements: [],
      impactedRelationshipIds: [],
    })
    await store.runImpactAnalysis({ elementId: 'el-it', direction: 'both' })
    expect(mockGetImpactAnalysis).toHaveBeenLastCalledWith('proj-1', { elementId: 'el-it', direction: 'both' })
    expect(store.impactAnalysis?.direction).toBe('both')
    store.clearImpactAnalysis()
  })

  it('ignores a slower earlier impact analysis response once a newer request was started', async () => {
    const store = useWorkspaceStore()
    await store.loadProject('proj-1')

    let resolveFirst: (value: unknown) => void = () => {}
    mockGetImpactAnalysis.mockReturnValueOnce(new Promise((resolve) => (resolveFirst = resolve)))
    mockGetImpactAnalysis.mockResolvedValueOnce({
      rootElement: { elementId: 'el-b04' },
      direction: 'upstream',
      impactedElements: [],
      impactedRelationshipIds: [],
    })

    const first = store.runImpactAnalysis({ elementId: 'el-t01', direction: 'downstream' })
    await store.runImpactAnalysis({ elementId: 'el-b04', direction: 'upstream' })
    expect(store.impactLoading).toBe(false)

    resolveFirst({
      rootElement: { elementId: 'el-t01' },
      direction: 'downstream',
      impactedElements: [],
      impactedRelationshipIds: [],
    })
    await first

    expect(store.impactAnalysis?.rootElement.elementId).toBe('el-b04')
    expect(store.impactAnalysis?.direction).toBe('upstream')
    store.clearImpactAnalysis()
  })

  it('computes impact overlay maps, narrows on path focus, and resets on clear/unload', async () => {
    const store = useWorkspaceStore()
    await store.loadProject('proj-1')

    mockGetImpactAnalysis.mockResolvedValueOnce({
      projectId: 'proj-1',
      rootElement: {
        elementId: 'el-it',
        title: 'SAP ERP',
        alias: 'A-01',
        elementType: 'ArchiMate_ApplicationComponent',
        layer: 'Application',
        layerLabel: 'Applikation',
        packageId: 'pkg-it',
        packagePath: '02 IT-Systeme',
      },
      direction: 'downstream',
      activePlateauElementId: null,
      activePlateauTitle: null,
      parameters: {
        direction: 'downstream',
        maxDepth: 12,
        includeInfluence: true,
        includeAssociations: false,
        onlyActiveLifecycle: false,
        targetElementId: null,
      },
      summary: {
        totalAffectedElements: 2,
        maxHopReached: 2,
        affectedApplicationsCount: 0,
        totalApplicationsPopulationCount: 1,
        affectedApplicationsPercent: 0,
        affectedCriticalApplicationsCount: 0,
        totalAnnualCostAtRisk: 0,
        currencyCode: 'CHF',
        affectedProcessesCount: 1,
        totalProcessesPopulationCount: 1,
        affectedCapabilitiesCount: 1,
        totalCapabilitiesPopulationCount: 1,
        violatedMotivationElementsCount: 0,
        slaImpacts: [],
      },
      layerSummaries: [],
      impactedElements: [
        {
          elementId: 'el-sales',
          title: 'Auftragsprüfung',
          alias: 'B-01',
          elementType: 'ArchiMate_BusinessProcess',
          layer: 'Business',
          layerLabel: 'Geschäft',
          packageId: 'pkg-sales-sub',
          packagePath: '01 Vertrieb / Angebotsprozesse',
          minHop: 1,
          derivedRelationship: 'Serving',
          derivedRelationshipLabel: 'Serving',
          impactSeverity: 'high',
          effectiveRecommendation: null,
          businessCriticality: null,
          lifecycleStatus: null,
          annualOperatingCost: null,
          activePlateauTargetStatus: null,
          technologyStandardStatus: null,
          vendorSupportEndDate: null,
          slaTargetPercent: null,
          pathElementIds: ['el-it', 'el-sales'],
          pathRelationshipIds: ['rel-1'],
          views: [],
        },
        {
          elementId: 'el-cap',
          title: 'Vertriebssteuerung',
          alias: 'S-01',
          elementType: 'ArchiMate_Capability',
          layer: 'Strategy',
          layerLabel: 'Strategie',
          packageId: 'pkg-sales',
          packagePath: '01 Vertrieb',
          minHop: 2,
          derivedRelationship: 'Serving',
          derivedRelationshipLabel: 'Serving',
          impactSeverity: 'critical',
          effectiveRecommendation: null,
          businessCriticality: null,
          lifecycleStatus: null,
          annualOperatingCost: null,
          activePlateauTargetStatus: null,
          technologyStandardStatus: null,
          vendorSupportEndDate: null,
          slaTargetPercent: null,
          pathElementIds: ['el-it', 'el-sales', 'el-cap'],
          pathRelationshipIds: ['rel-1', 'rel-2'],
          views: [],
        },
      ],
      impactedRelationshipIds: ['rel-1', 'rel-2', 'rel-extra'],
      highlightedTargetElementId: 'el-cap',
      highlightedChain: [],
    })

    const res = await store.runImpactAnalysis({ elementId: 'el-it', direction: 'downstream' })
    expect(res).not.toBeNull()
    expect(store.hasActiveImpactOverlay).toBe(true)

    // Blast radius mode includes root + all impacted elements & relationships
    expect(store.impactOverlayByElementId.get('el-it')?.role).toBe('root')
    expect(store.impactOverlayByElementId.get('el-sales')?.minHop).toBe(1)
    expect(store.impactOverlayByElementId.get('el-cap')?.minHop).toBe(2)
    expect(store.impactOverlayRelationshipIds.has('rel-1')).toBe(true)
    expect(store.impactOverlayRelationshipIds.has('rel-2')).toBe(true)
    expect(store.impactOverlayRelationshipIds.has('rel-extra')).toBe(true)

    // Focusing a specific target narrows the overlay to only that target's path
    store.setImpactFocusTarget('el-sales')
    expect(store.impactFocusTargetId).toBe('el-sales')
    expect(store.impactOverlayByElementId.has('el-it')).toBe(true)
    expect(store.impactOverlayByElementId.has('el-sales')).toBe(true)
    expect(store.impactOverlayByElementId.has('el-cap')).toBe(false)
    expect(store.impactOverlayRelationshipIds.has('rel-1')).toBe(true)
    expect(store.impactOverlayRelationshipIds.has('rel-2')).toBe(false)
    expect(store.impactOverlayRelationshipIds.has('rel-extra')).toBe(false)

    // Clearing impact analysis removes overlay state
    store.clearImpactAnalysis()
    expect(store.hasActiveImpactOverlay).toBe(false)
    expect(store.impactOverlayByElementId.size).toBe(0)
    expect(store.impactOverlayRelationshipIds.size).toBe(0)

    // Consistency report clears on unloadProject
    mockGetConsistencyCheck.mockResolvedValueOnce({
      projectId: 'proj-1',
      scopePackageId: null,
      scopeViewId: null,
      checkedAtUtc: '2026-11-27T12:00:00Z',
      summary: {
        totalChecks: 7,
        passedCount: 7,
        warningCount: 0,
        errorCount: 0,
        overallStatus: 'pass',
        metrics: {
          elementCount: 2,
          relationshipCount: 1,
          viewCount: 2,
          multiViewReuseCount: 1,
          multiViewReusePercentage: 50,
          semanticOrphanCount: 0,
          visualOrphanCount: 0,
          reviewedCount: 0,
          reviewedPercentage: 0,
        },
      },
      checks: [],
    })
    await store.runConsistencyCheck()
    expect(store.consistencyReport).not.toBeNull()

    await store.unloadProject()
    expect(store.consistencyReport).toBeNull()
    expect(store.impactAnalysis).toBeNull()
  })

  it('grants personal owners content edits in foreign packages but keeps structural rights with the department', async () => {
    const ws = createSampleWorkspace()
    ws.elements[1] = { ...ws.elements[1], ownerUserId: 'user-sales', ownerDisplayName: 'Sven Vertrieb' }
    ws.views[1] = { ...ws.views[1], ownerUserId: 'user-sales', ownerDisplayName: 'Sven Vertrieb' }
    ws.assignableOwners = [
      { userId: 'user-sales', displayName: 'Sven Vertrieb', email: 'sales@example.com', role: 'Editor' },
      { userId: 'user-it', displayName: 'Inga IT', email: 'it@example.com', role: 'Editor' },
    ]
    mockGetWorkspace.mockResolvedValue(ws)

    const auth = useAuthStore()
    auth.user = { id: 'user-sales', email: 'sales@example.com', displayName: 'Sven Vertrieb', isSuperAdmin: false, memberships: [], aiAudience: 'EnterpriseArchitect' }

    const store = useWorkspaceStore()
    await store.loadProject('proj-1')

    expect(store.assignableOwners).toHaveLength(2)

    // Owner privilege: content edits on IT's element & view
    expect(store.canEditElement('el-it')).toBe(true)
    expect(store.canManageView('view-it')).toBe(true)
    expect(store.canEditView('view-it')).toBe(true)
    expect(store.canEditViewContent('view-it')).toBe(true)

    // ... but no structural rights or owner reassignment in the foreign package
    expect(store.canManageElement('el-it')).toBe(false)
    expect(store.canDeleteView('view-it')).toBe(false)
    expect(store.canAssignOwner('pkg-it')).toBe(false)
    expect(store.canAssignOwner('pkg-sales')).toBe(true)

    // Someone else's ownership grants nothing
    auth.user = { id: 'user-it', email: 'it@example.com', displayName: 'Inga IT', isSuperAdmin: false, memberships: [], aiAudience: 'EnterpriseArchitect' }
    expect(store.canEditElement('el-it')).toBe(false)
  })

  it('merges ownerUserId/ownerDisplayName spread-first and resolves missing display names', async () => {
    const ws = createSampleWorkspace()
    ws.assignableOwners = [
      { userId: 'user-it', displayName: 'Inga IT', email: 'it@example.com', role: 'Editor' },
    ]
    mockGetWorkspace.mockResolvedValue(ws)
    const store = useWorkspaceStore()
    await store.loadProject('proj-1')

    const base = store.elementById.get('el-sales')!
    // SignalR payload without display name (e.g. from a path that did not load the navigation)
    capturedSignalRHandlers().onElementUpdated({ ...base, ownerUserId: 'user-it', ownerDisplayName: null })
    const merged = store.elementById.get('el-sales')!
    expect(merged.ownerUserId).toBe('user-it')
    expect(merged.ownerDisplayName).toBe('Inga IT')

    // Explicit clear
    capturedSignalRHandlers().onElementUpdated({ ...merged, ownerUserId: null, ownerDisplayName: null })
    expect(store.elementById.get('el-sales')!.ownerUserId).toBeNull()
    expect(store.elementById.get('el-sales')!.ownerDisplayName).toBeNull()

    // View owner merge keeps nodes and resolves the name
    const view = store.viewById.get('view-sales')!
    capturedSignalRHandlers().onViewUpdated({ ...view, nodes: [], ownerUserId: 'user-it' })
    expect(store.viewById.get('view-sales')!.ownerDisplayName).toBe('Inga IT')
    expect(store.viewById.get('view-sales')!.nodes).toHaveLength(1)
  })

  it('does not expose assignable owners to Viewers', async () => {
    const ws = createSampleWorkspace()
    ws.project = { ...ws.project, currentUserRole: 'Viewer' }
    ws.assignableOwners = [
      { userId: 'user-it', displayName: 'Inga IT', email: 'it@example.com', role: 'Editor' },
    ]
    mockGetWorkspace.mockResolvedValue(ws)
    const store = useWorkspaceStore()
    await store.loadProject('proj-1')
    expect(store.assignableOwners).toEqual([])
    expect(store.canAssignOwner('pkg-sales')).toBe(false)
  })

  it('derives «Löst ab» reactively from predecessor successions and keeps lifecycle fields spread-first', async () => {
    const ws = createSampleWorkspace()
    const base = ws.elements.find((e) => e.id === 'el-it')!
    ws.elements.push(
      { ...base, id: 'el-cloud', title: 'CRM Cloud' },
      { ...base, id: 'el-erp', title: 'ERP Neu' },
    )
    mockGetWorkspace.mockResolvedValue(ws)
    const store = useWorkspaceStore()
    await store.loadProject('proj-1')

    const succ = (id: string, successorElementId: string, scope: string) => ({
      id,
      predecessorElementId: 'el-it',
      predecessorTitle: 'stale title',
      predecessorPackagePath: '',
      successorElementId,
      successorTitle: 'stale',
      successorPackagePath: '',
      scope,
      createdAt: '2026-11-29T10:00:00Z',
      updatedAt: '2026-11-29T10:00:00Z',
    })
    const baseItem = {
      elementId: 'el-it',
      packageId: 'pkg-it',
      packagePath: '02 IT-Systeme',
      title: 'SAP ERP',
      alias: '',
      description: '',
      businessScore: null,
      technicalScore: null,
      ratedBusinessCriteriaCount: 0,
      totalBusinessCriteriaCount: 0,
      ratedTechnicalCriteriaCount: 0,
      totalTechnicalCriteriaCount: 0,
      autoRecommendation: 'Unclassified' as const,
      manualRecommendation: null,
      manualJustification: '',
      effectiveRecommendation: 'Unclassified' as const,
      hasManualOverride: false,
      annualOperatingCost: null,
      businessCriticality: null,
      lifecycleStatus: 'PhaseOut' as const,
      organizationalUnit: '',
      applicationCategory: '',
      owner: '',
      isReviewDue: false,
      canEdit: false,
      scores: [],
      plannedRetirementDate: '2027-12-31',
      retiredWithoutSuccessor: false,
      successors: [succ('s-1', 'el-cloud', 'Kundenstammdaten'), succ('s-2', 'el-erp', 'Fakturierung')],
    }

    store.applyPortfolioAssessmentUpdated({ projectId: 'proj-1', item: baseItem })
    const missingBefore = store.getPortfolioItemForElement('el-cloud')?.missingFields?.length

    const classic = store.getPortfolioItemForElement('el-it')!
    expect(classic.plannedRetirementDate).toBe('2027-12-31')
    // Titles resolved live from the model, not from the stale DTO
    expect(classic.successors?.map((x) => x.successorTitle)).toEqual(['CRM Cloud', 'ERP Neu'])
    const cloudPreds = store.getPortfolioItemForElement('el-cloud')?.predecessors ?? []
    expect(cloudPreds).toHaveLength(1)
    expect(cloudPreds[0].predecessorTitle).toBe('SAP ERP')
    expect(cloudPreds[0].scope).toBe('Kundenstammdaten')

    // Partial update without successors keeps them; actual retirement keeps planned date
    const { successors: _omit, ...withoutSuccessors } = baseItem
    void _omit
    store.applyPortfolioAssessmentUpdated({
      projectId: 'proj-1',
      item: { ...withoutSuccessors, actualRetirementDate: '2028-03-31' },
    })
    expect(store.getPortfolioItemForElement('el-it')?.successors).toHaveLength(2)
    expect(store.getPortfolioItemForElement('el-it')?.plannedRetirementDate).toBe('2027-12-31')

    // Removing a succession at the predecessor immediately clears «Löst ab» at the successor
    store.applyPortfolioAssessmentUpdated({
      projectId: 'proj-1',
      item: { ...baseItem, successors: [succ('s-2', 'el-erp', 'Fakturierung')] },
    })
    expect(store.getPortfolioItemForElement('el-cloud')?.predecessors).toHaveLength(0)
    expect(store.getPortfolioItemForElement('el-erp')?.predecessors?.[0].scope).toBe('Fakturierung')
    // Empty planned dates / open succession never count as missing data
    expect(store.getPortfolioItemForElement('el-cloud')?.missingFields?.length).toBe(missingBefore)
  })

  describe('synchronization points', () => {
    function el(
      id: string,
      elementType: ModelElementDto['elementType'],
      title: string,
      packageId = 'pkg-sales',
    ): ModelElementDto {
      const base = createSampleWorkspace().elements[0]
      return { ...base, id, elementType, title, packageId, ownerUserId: null, ownerDisplayName: null }
    }

    function sampleSyncPoint(overrides: Partial<SynchronizationPointDto> = {}): SynchronizationPointDto {
      return {
        id: 'sp-1',
        projectId: 'proj-1',
        elementId: 'ev-1',
        elementTitle: 'CRM-Cutover',
        sourcePlateauElementId: 'pl-1',
        sourcePlateauTitle: 'Parallelbetrieb',
        targetPlateauElementId: 'pl-2',
        targetPlateauTitle: 'Neubetrieb',
        targetDate: '2027-03-31',
        approverUserId: null,
        approverUserDisplayName: null,
        approverName: 'Lenkungsausschuss',
        criteria: [
          {
            id: 'crit-1',
            synchronizationPointId: 'sp-1',
            condition: 'Betriebsübernahme bestätigt',
            responsibleTeamId: 'team-it',
            responsibleTeamName: 'IT-Plattform',
            responsibleUserId: null,
            responsibleUserDisplayName: null,
            responsibleName: '',
            deliverableElementId: 'dl-1',
            deliverableTitle: 'Betriebshandbuch',
            acceptanceNote: '',
            isFulfilled: false,
            confirmedAt: null,
            confirmedByUserId: null,
            confirmedByDisplayName: null,
            sortOrder: 0,
            createdAt: '2026-11-29T10:00:00Z',
            updatedAt: '2026-11-29T10:00:00Z',
          },
        ],
        createdAt: '2026-11-29T10:00:00Z',
        updatedAt: '2026-11-29T10:00:00Z',
        updatedByDisplayName: 'Elena Architekt',
        ...overrides,
      }
    }

    function workspaceWithCutover(): ProjectWorkspaceDto {
      const ws = createSampleWorkspace()
      ws.elements = [
        ...ws.elements,
        el('pl-1', 'ArchiMate_Plateau', 'Parallelbetrieb'),
        el('pl-2', 'ArchiMate_Plateau', 'Neubetrieb'),
        el('dl-1', 'ArchiMate_Deliverable', 'Betriebshandbuch'),
        el('ev-1', 'ArchiMate_ImplementationEvent', 'CRM-Cutover', 'pkg-it'),
      ]
      ws.synchronizationPoints = [sampleSyncPoint()]
      return ws
    }

    it('initialises from the workspace and resolves the same synchronization point for every view', async () => {
      mockGetWorkspace.mockResolvedValue(workspaceWithCutover())
      const store = useWorkspaceStore()
      await store.loadProject('proj-1')

      expect(store.synchronizationPoints).toHaveLength(1)
      const sp = store.synchronizationPointByElementId.get('ev-1')
      expect(sp?.sourcePlateauTitle).toBe('Parallelbetrieb')
      expect(store.projectPlateaus.map((p) => p.title)).toEqual(['Neubetrieb', 'Parallelbetrieb'])
      expect(store.projectDeliverables.map((d) => d.id)).toEqual(['dl-1'])
      expect(store.synchronizationPointByElementId.get('el-sales')).toBeUndefined()
    })

    it('merges SignalR updates spread-first and handles deletions idempotently', async () => {
      mockGetWorkspace.mockResolvedValue(workspaceWithCutover())
      const store = useWorkspaceStore()
      await store.loadProject('proj-1')
      const handlers = capturedSignalRHandlers()

      const confirmed = sampleSyncPoint({
        criteria: [
          {
            ...sampleSyncPoint().criteria[0],
            isFulfilled: true,
            confirmedAt: '2026-11-29T14:15:00Z',
            confirmedByUserId: 'user-ea',
            confirmedByDisplayName: 'Elena Architekt',
          },
        ],
      })
      // Future DTO fields must survive the merge
      handlers.onSynchronizationPointUpdated({ ...confirmed, futureField: 'x' } as SynchronizationPointDto)
      handlers.onSynchronizationPointUpdated(confirmed)
      expect(store.synchronizationPoints).toHaveLength(1)
      const merged = store.synchronizationPointByElementId.get('ev-1')!
      expect(merged.criteria[0].isFulfilled).toBe(true)
      expect(merged.criteria[0].confirmedByDisplayName).toBe('Elena Architekt')
      expect((merged as SynchronizationPointDto & { futureField?: string }).futureField).toBe('x')

      handlers.onSynchronizationPointDeleted({ id: 'sp-1', elementId: 'ev-1', projectId: 'proj-1' })
      handlers.onSynchronizationPointDeleted({ id: 'sp-1', elementId: 'ev-1', projectId: 'proj-1' })
      expect(store.synchronizationPoints).toHaveLength(0)
    })

    it('cleans up on element and package deletion', async () => {
      mockGetWorkspace.mockResolvedValue(workspaceWithCutover())
      const store = useWorkspaceStore()
      await store.loadProject('proj-1')
      const handlers = capturedSignalRHandlers()

      // Deleting the deliverable clears the reference but keeps the synchronization point
      handlers.onElementDeleted('dl-1')
      const sp = store.synchronizationPointByElementId.get('ev-1')!
      expect(sp.criteria[0].deliverableElementId).toBeNull()
      expect(sp.criteria[0].deliverableTitle).toBeNull()

      // Deleting the package of the event removes the synchronization point
      handlers.onPackageDeleted('pkg-it')
      expect(store.synchronizationPointByElementId.get('ev-1')).toBeUndefined()

      // Event element deletion also removes it
      handlers.onSynchronizationPointUpdated(sampleSyncPoint({ elementId: 'el-sales', id: 'sp-2' }))
      handlers.onElementDeleted('el-sales')
      expect(store.synchronizationPoints).toHaveLength(0)
    })
  })

  describe('live role changes', () => {
    type AccessHandlers = {
      onProjectAccessChanged: (evt: { projectId: string; role: string }) => Promise<void>
      onMentionableUsersChanged: (projectId: string) => Promise<void>
      onReconnected: (projectId: string) => Promise<void>
    }
    const accessHandlers = () => capturedSignalRHandlers() as unknown as AccessHandlers

    const comment = {
      id: 'c-1',
      projectId: 'proj-1',
      targetType: 'Element',
      targetId: 'el-sales',
      parentCommentId: null,
      authorUserId: 'user-a',
      authorDisplayName: 'Alice',
      body: 'Bitte prüfen',
      createdAt: '2026-11-27T10:00:00Z',
      isResolved: false,
    }
    const alice = { id: 'user-a', displayName: 'Alice', email: 'alice@example.com' }
    const bob = { id: 'user-b', displayName: 'Bob', email: 'bob@example.com' }

    function snapshot(role: 'Editor' | 'Commenter' | 'Viewer', overrides: Record<string, unknown> = {}) {
      return {
        projectId: 'proj-1',
        currentUserRole: role,
        canManageProject: false,
        editableTeamIds: role === 'Editor' ? ['team-sales'] : [],
        comments: role === 'Viewer' ? [] : [comment],
        mentionableUsers: role === 'Viewer' ? [] : [alice, bob],
        assignableOwners: role === 'Editor'
          ? [{ userId: 'user-a', displayName: 'Alice', email: 'alice@example.com', role: 'Editor' }]
          : [],
        ...overrides,
      }
    }

    async function loadAs(role: 'Editor' | 'Commenter' | 'Viewer') {
      const ws = createSampleWorkspace()
      ws.project = { ...ws.project, currentUserRole: role }
      Object.assign(ws, snapshot(role))
      ws.project.editableTeamIds = role === 'Editor' ? ['team-sales'] : []
      mockGetWorkspace.mockResolvedValue(ws)
      const store = useWorkspaceStore()
      await store.loadProject('proj-1')
      return store
    }

    it('Editor → Commenter locks modelling but keeps comments without reloading the model', async () => {
      const store = await loadAs('Editor')
      expect(store.canEditPackage('pkg-sales')).toBe(true)
      expect(store.assignableOwners).toHaveLength(1)

      mockGetProjectAccess.mockResolvedValue(snapshot('Commenter'))
      await accessHandlers().onProjectAccessChanged({ projectId: 'proj-1', role: 'Commenter' })

      expect(mockGetProjectAccess).toHaveBeenCalledWith('proj-1')
      expect(mockGetWorkspace).toHaveBeenCalledTimes(1)
      expect(store.canEdit).toBe(false)
      expect(store.canEditPackage('pkg-sales')).toBe(false)
      expect(store.canEditElement('el-sales')).toBe(false)
      expect(store.canComment).toBe(true)
      expect(store.comments.map((c) => c.id)).toEqual(['c-1'])
      expect(store.assignableOwners).toEqual([])
      // Model data stays untouched
      expect(store.elements).toHaveLength(2)
    })

    it('Commenter → Viewer drops loaded comments and mention suggestions and leaves the comments tab', async () => {
      const store = await loadAs('Commenter')
      store.setInspectorTab('comments')
      expect(store.comments).toHaveLength(1)

      mockGetProjectAccess.mockResolvedValue(snapshot('Viewer'))
      await accessHandlers().onProjectAccessChanged({ projectId: 'proj-1', role: 'Viewer' })

      expect(store.canComment).toBe(false)
      expect(store.comments).toEqual([])
      expect(store.mentionableUsers).toEqual([])
      expect(store.inspectorTab).toBe('properties')
      // Late comment events (e.g. racing the group removal) are ignored
      ;(capturedSignalRHandlers() as unknown as { onCommentCreated: (c: unknown) => void })
        .onCommentCreated({ ...comment, id: 'c-2' })
      expect(store.comments).toEqual([])
    })

    it('Viewer → Editor enables editing and loads comments in place', async () => {
      const store = await loadAs('Viewer')
      expect(store.canEditPackage('pkg-sales')).toBe(false)
      expect(store.comments).toEqual([])

      mockGetProjectAccess.mockResolvedValue(snapshot('Editor'))
      await accessHandlers().onProjectAccessChanged({ projectId: 'proj-1', role: 'Editor' })

      expect(store.canEdit).toBe(true)
      expect(store.canEditPackage('pkg-sales')).toBe(true)
      expect(store.canEditPackage('pkg-it')).toBe(false)
      expect(store.comments.map((c) => c.id)).toEqual(['c-1'])
      expect(store.mentionableUsers.map((u) => u.id)).toEqual(['user-a', 'user-b'])
      expect(store.assignableOwners).toHaveLength(1)
    })

    it('updates the visible areas of the rail without reloading (BN-15, A-11)', async () => {
      const store = await loadAs('Editor')
      // Owner-team editor: manage right comes with the snapshot
      mockGetProjectAccess.mockResolvedValue(snapshot('Editor', { canManageProject: true }))
      await accessHandlers().onProjectAccessChanged({ projectId: 'proj-1', role: 'Editor' })
      const areas = () =>
        visibleAreas({ canComment: store.canComment, canManageProject: store.canManageProject }, () => false).map(
          (a) => a.key,
        )
      expect(areas()).toEqual(['model', 'portfolio', 'transformation', 'quality', 'comments', 'settings'])

      mockGetProjectAccess.mockResolvedValue(snapshot('Commenter'))
      await accessHandlers().onProjectAccessChanged({ projectId: 'proj-1', role: 'Commenter' })
      expect(areas()).toEqual(['model', 'portfolio', 'transformation', 'quality', 'comments'])

      mockGetProjectAccess.mockResolvedValue(snapshot('Viewer'))
      await accessHandlers().onProjectAccessChanged({ projectId: 'proj-1', role: 'Viewer' })
      expect(areas()).toEqual(['model', 'portfolio', 'transformation', 'quality'])
      expect(mockGetWorkspace).toHaveBeenCalledTimes(1)
    })

    it('reloads @mention suggestions when another member changes role, but never for Viewers', async () => {
      const store = await loadAs('Commenter')
      expect(store.mentionableUsers).toHaveLength(2)

      mockGetMentionableUsers.mockResolvedValue([alice])
      await accessHandlers().onMentionableUsersChanged('proj-1')
      expect(store.mentionableUsers.map((u) => u.id)).toEqual(['user-a'])

      setActivePinia(createPinia())
      vi.clearAllMocks()
      await loadAs('Viewer')
      await accessHandlers().onMentionableUsersChanged('proj-1')
      expect(mockGetMentionableUsers).not.toHaveBeenCalled()
    })

    it('re-reads effective access after a reconnect and falls back to the revoke flow on 404', async () => {
      const store = await loadAs('Editor')

      mockGetProjectAccess.mockResolvedValueOnce(snapshot('Commenter'))
      await accessHandlers().onReconnected('proj-1')
      expect(store.canEdit).toBe(false)
      expect(store.accessRevoked).toBe(false)

      mockGetProjectAccess.mockRejectedValueOnce(Object.assign(new ApiError('nicht gefunden', 404), { status: 404 }))
      await accessHandlers().onReconnected('proj-1')
      expect(store.accessRevoked).toBe(true)
    })
  })

  describe('area state (BN-13)', () => {
    it('keeps filters while switching areas and discards them for another workspace', async () => {
      mockGetWorkspace.mockResolvedValue(createSampleWorkspace())
      const store = useWorkspaceStore()
      await store.loadProject('proj-1')

      expect(store.areaState.settings.tab).toBe('general')

      store.areaState.comments.status = 'resolved'
      store.areaState.comments.searchQuery = 'Angebot'
      store.areaState.portfolio.filterQuery = { q: 'Billing', missing: '1' }
      store.areaState.quality.tab = 'reviews'
      store.areaState.quality.ownership.quickTab = 'mine'
      store.areaState.settings.tab = 'data'

      // Re-entering the same workspace (e.g. a reload of the model after an import) keeps the state
      await store.loadProject('proj-1')
      expect(store.areaState.comments.status).toBe('resolved')
      expect(store.areaState.comments.searchQuery).toBe('Angebot')
      expect(store.areaState.portfolio.filterQuery).toEqual({ q: 'Billing', missing: '1' })
      expect(store.areaState.quality.tab).toBe('reviews')
      expect(store.areaState.quality.ownership.quickTab).toBe('mine')
      expect(store.areaState.settings.tab).toBe('data')

      // Another workspace starts from the defaults
      mockGetWorkspace.mockResolvedValue({
        ...createSampleWorkspace(),
        project: { ...createSampleWorkspace().project, id: 'proj-2' },
      })
      await store.loadProject('proj-2')
      expect(store.areaState.comments).toEqual({ scope: null, type: 'all', status: 'open', searchQuery: '' })
      expect(store.areaState.portfolio.filterQuery).toEqual({})
      expect(store.areaState.quality.tab).toBe('ownership')
      expect(store.areaState.quality.ownership.quickTabInitialized).toBe(false)
      expect(store.areaState.settings.tab).toBe('general')
    })

    it('resets the state when the workspace is unloaded', async () => {
      mockGetWorkspace.mockResolvedValue(createSampleWorkspace())
      const store = useWorkspaceStore()
      await store.loadProject('proj-1')
      store.areaState.quality.reviews.onlyMissing = true
      store.areaState.settings.tab = 'access'
      await store.unloadProject()
      expect(store.areaState.quality.reviews.onlyMissing).toBe(false)
      expect(store.areaState.settings.tab).toBe('general')
    })
  })

  describe('explorer: expand and collapse by level (REQ-IA-02 MO-05)', () => {
    function loadTree(store: ReturnType<typeof useWorkspaceStore>) {
      const base = (id: string, parentPackageId: string | null) => ({
        id,
        projectId: 'proj-1',
        modelRootId: 'root-1',
        parentPackageId,
        name: id,
        description: '',
        sortOrder: 0,
      })
      store.modelRoots = [
        { id: 'root-1', projectId: 'proj-1', name: 'Architektur', notation: 'Mixed', sortOrder: 0 },
      ]
      store.packages = [base('l2', null), base('l3', 'l2'), base('l4', 'l3')]
      store.elements = [{ id: 'el-1', packageId: 'l4' } as ModelElementDto]
      store.views = []
      store.expandedPackageIds = {}
      store.collapsedModelRootIds = {}
    }

    it('opens one level per click and disables the button when everything is open (A-10)', () => {
      const store = useWorkspaceStore()
      loadTree(store)
      expect(store.canExpandTreeLevel).toBe(true)

      store.expandTreeOneLevel()
      expect(store.expandedPackageIds).toEqual({ l2: true })
      store.expandTreeOneLevel()
      expect(store.expandedPackageIds).toEqual({ l2: true, l3: true })
      store.expandTreeOneLevel()
      expect(store.expandedPackageIds).toEqual({ l2: true, l3: true, l4: true })
      expect(store.canExpandTreeLevel).toBe(false)
    })

    it('closes the lowest level first and keeps the models open until the last click (A-11)', () => {
      const store = useWorkspaceStore()
      loadTree(store)
      store.expandedPackageIds = { l2: true, l3: true }

      store.collapseTreeOneLevel()
      expect(store.expandedPackageIds.l3).toBe(false)
      expect(store.expandedPackageIds.l2).toBe(true)
      store.collapseTreeOneLevel()
      expect(store.expandedPackageIds.l2).toBe(false)
      expect(store.collapsedModelRootIds['root-1']).toBeFalsy()
      expect(store.canCollapseTreeLevel).toBe(true)

      store.collapseTreeOneLevel()
      expect(store.collapsedModelRootIds['root-1']).toBe(true)
      expect(store.canCollapseTreeLevel).toBe(false)
    })

    it('only opens packages that pass the active department filter', () => {
      const store = useWorkspaceStore()
      loadTree(store)
      store.departmentFilter = 'team-nobody'
      expect(store.canExpandTreeLevel).toBe(false)
      store.expandTreeOneLevel()
      expect(store.expandedPackageIds).toEqual({})
    })
  })

  describe('reconnectCollaboration', () => {
    it('reloads workspace in place while preserving selection, expanded tree, and studio error state', async () => {
      mockGetWorkspace.mockResolvedValue(createSampleWorkspace())
      const store = useWorkspaceStore()
      await store.loadProject('proj-1')

      store.selectElement('el-sales', null)
      store.expandedPackageIds = { 'pkg-sales': true }
      store.connectionStatus = 'disconnected'

      // Transient network error keeps studio intact (no fatal workspace.error, stays disconnected for retry)
      mockGetWorkspace.mockRejectedValueOnce(new Error('Network down'))
      const failed = await store.reconnectCollaboration()
      expect(failed).toBe(false)
      expect(store.error).toBeNull()
      expect(store.loading).toBe(false)
      expect(store.connectionStatus).toBe('disconnected')
      expect(store.selectedElementId).toBe('el-sales')
      expect(store.expandedPackageIds).toEqual({ 'pkg-sales': true })

      // Next attempt succeeds and preserves UI state
      mockGetWorkspace.mockResolvedValueOnce(createSampleWorkspace())
      const ok = await store.reconnectCollaboration()
      expect(ok).toBe(true)
      expect(store.selectedElementId).toBe('el-sales')
      expect(store.expandedPackageIds).toEqual({ 'pkg-sales': true })
    })

    it('triggers accessRevoked when workspace returns 404 during reconnect', async () => {
      mockGetWorkspace.mockResolvedValue(createSampleWorkspace())
      const store = useWorkspaceStore()
      await store.loadProject('proj-1')

      mockGetWorkspace.mockRejectedValueOnce(Object.assign(new ApiError('Not Found', 404), { status: 404 }))
      const ok = await store.reconnectCollaboration()
      expect(ok).toBe(false)
      expect(store.accessRevoked).toBe(true)
    })
  })

  describe('commitNodePositions while an AI draft is staged', () => {
    it('keeps draft nodes local but persists moves of existing nodes of the extended view', async () => {
      const ws = createSampleWorkspace()
      mockGetWorkspace.mockResolvedValue(ws)
      mockMoveViewNode.mockImplementation(
        async (_projectId: string, viewId: string, nodeId: string, payload: { x: number; y: number; width?: number; height?: number }) => ({
          ...ws.views[0].nodes.find((n) => n.id === nodeId)!,
          viewId,
          ...payload,
        }),
      )

      const store = useWorkspaceStore()
      await store.loadProject('proj-1')

      const draft = {
        mode: 'extendView',
        notation: 'ArchiMate',
        targetViewId: 'view-sales',
        proposedViewName: 'Vertriebsprozess',
        proposedViewType: 'ArchiMateLayered',
        proposedViewDescription: '',
        targetPackageId: 'pkg-sales-sub',
        suggestedModelRootName: null,
        suggestedModelNotation: null,
        suggestedPackageName: null,
        elements: [
          {
            refId: 'el-sales', isExisting: true, existingElementId: 'el-sales', alreadyOnTargetView: true,
            existingViewNodeId: 'node-1', parentRefId: null, packageId: 'pkg-sales-sub',
            elementType: 'ArchiMate_BusinessProcess', title: 'Auftragsprüfung', alias: '', description: '',
            matchedBy: 'active-view',
          },
          {
            refId: 'new-1', isExisting: false, existingElementId: null, alreadyOnTargetView: false,
            existingViewNodeId: null, parentRefId: null, packageId: 'pkg-sales-sub',
            elementType: 'ArchiMate_ApplicationComponent', title: 'Monitoring', alias: '', description: '',
            matchedBy: null,
          },
        ],
        relationships: [],
        warnings: [],
        stats: { reusedElements: 1, newElements: 1, reusedRelationships: 0, newRelationships: 0, repairAttempts: 0 },
      }
      await store.generateAndStageAiDiagram(
        { prompt: 'x', mode: 'extendView', targetViewId: 'view-sales' } as never,
        draft as never,
      )
      expect(store.hasStagedAiDraft).toBe(true)
      const stagedNode = store.activeView!.nodes.find((n) => n.id !== 'node-1')!
      expect(stagedNode).toBeTruthy()

      await store.commitNodePositions('view-sales', [
        { nodeId: 'node-1', x: 300, y: 220 },
        { nodeId: stagedNode.id, x: 640, y: 220 },
      ])

      // Existing node is persisted (and only that one), the draft node only moves locally
      expect(mockMoveViewNode).toHaveBeenCalledTimes(1)
      expect(mockMoveViewNode).toHaveBeenCalledWith('proj-1', 'view-sales', 'node-1', {
        x: 300,
        y: 220,
        width: 180,
        height: 80,
      })
      expect(store.activeView!.nodes.find((n) => n.id === 'node-1')).toMatchObject({ x: 300, y: 220 })
      expect(store.activeView!.nodes.find((n) => n.id === stagedNode.id)).toMatchObject({ x: 640, y: 220 })
      expect(store.hasStagedAiDraft).toBe(true)
      expect(store.draggingNodeIds.size).toBe(0)
    })
  })

  describe('alignActiveViewRows', () => {
    it('aligns top-level nodes into rows, leaves nested children untouched, resets waypoints, and persists via batchUpdateViewLayout', async () => {
      const ws = createSampleWorkspace()
      ws.views[0] = {
        ...ws.views[0],
        nodes: [
          { id: 'node-top', viewId: 'view-sales', elementId: 'el-sales', parentNodeId: null, x: 500, y: 40, width: 220, height: 98 },
          { id: 'node-left', viewId: 'view-sales', elementId: 'el-sales', parentNodeId: null, x: 80, y: 200, width: 220, height: 98 },
          { id: 'node-right', viewId: 'view-sales', elementId: 'el-sales', parentNodeId: null, x: 400, y: 210, width: 220, height: 98 },
          { id: 'node-child', viewId: 'view-sales', elementId: 'el-sales', parentNodeId: 'node-left', x: 12, y: 24, width: 100, height: 40 },
        ],
        edges: [
          {
            id: 'edge-down',
            viewId: 'view-sales',
            relationshipId: 'rel-cross',
            sourceNodeId: 'node-top',
            targetNodeId: 'node-left',
            sourceHandle: 'left',
            targetHandle: 'right',
            waypoints: [{ x: 100, y: 100 }],
          },
          {
            id: 'edge-row',
            viewId: 'view-sales',
            relationshipId: 'rel-cross',
            sourceNodeId: 'node-left',
            targetNodeId: 'node-right',
            sourceHandle: 'top',
            targetHandle: 'bottom',
            waypoints: [{ x: 250, y: 250 }],
          },
          {
            id: 'edge-child',
            viewId: 'view-sales',
            relationshipId: 'rel-cross',
            sourceNodeId: 'node-child',
            targetNodeId: 'node-right',
            sourceHandle: null,
            targetHandle: null,
            waypoints: [],
          },
        ],
      }
      mockGetWorkspace.mockResolvedValue(ws)

      const store = useWorkspaceStore()
      await store.loadProject('proj-1')
      const versionBefore = store.aiLayoutVersion

      mockBatchUpdateViewLayout.mockImplementation(async (_projectId: string, _viewId: string, payload: {
        nodes: Array<{ nodeId: string; x: number; y: number }>
        edges: Array<{ edgeId: string; sourceHandle: string | null; targetHandle: string | null; waypoints: unknown[] }>
      }) => {
        const nodePos = new Map(payload.nodes.map((n) => [n.nodeId, n]))
        const edgeUpdate = new Map(payload.edges.map((e) => [e.edgeId, e]))
        return {
          ...ws.views[0],
          nodes: ws.views[0].nodes.map((n) => {
            const u = nodePos.get(n.id)
            return u ? { ...n, x: u.x, y: u.y } : n
          }),
          edges: ws.views[0].edges.map((e) => {
            const u = edgeUpdate.get(e.id)
            return u ? { ...e, sourceHandle: u.sourceHandle, targetHandle: u.targetHandle, waypoints: [] } : e
          }),
        }
      })

      const res = await store.alignActiveViewRows()
      expect(res).toEqual({ rowCount: 2, nodeCount: 3, edgeCount: 2 })
      expect(mockBatchUpdateViewLayout).toHaveBeenCalledTimes(1)
      expect(mockBatchUpdateViewLayout).toHaveBeenCalledWith('proj-1', 'view-sales', {
        // Node centres are snapped to the 10px grid (98px-high nodes -> top edge 1px off the grid)
        nodes: [
          { nodeId: 'node-top', x: 200, y: 41 },
          { nodeId: 'node-left', x: 40, y: 271 },
          { nodeId: 'node-right', x: 350, y: 271 },
        ],
        edges: [
          { edgeId: 'edge-down', sourceHandle: 'bottom', targetHandle: 'top', waypoints: [] },
          { edgeId: 'edge-row', sourceHandle: 'right', targetHandle: 'left', waypoints: [] },
        ],
      })

      // Child node stays untouched in store view
      expect(store.activeView?.nodes.find((n) => n.id === 'node-child')).toMatchObject({
        parentNodeId: 'node-left',
        x: 12,
        y: 24,
      })
      expect(store.activeView?.edges.find((e) => e.id === 'edge-down')?.waypoints).toEqual([])
      expect(store.aiLayoutVersion).toBe(versionBefore + 1)
      expect(store.rowLayoutAligning).toBe(false)
    })
  })

  describe('view switching loading state', () => {
    const originalWindow = Object.getOwnPropertyDescriptor(globalThis, 'window')

    function installManualRaf() {
      const queue: FrameRequestCallback[] = []
      Object.defineProperty(globalThis, 'window', {
        value: {
          requestAnimationFrame: (cb: FrameRequestCallback) => {
            queue.push(cb)
            return queue.length
          },
        },
        configurable: true,
      })
      return {
        flushAll: () => {
          while (queue.length > 0) {
            const cb = queue.shift()!
            cb(performance.now())
          }
        },
      }
    }

    afterEach(() => {
      if (originalWindow) {
        Object.defineProperty(globalThis, 'window', originalWindow)
      } else {
        delete (globalThis as { window?: unknown }).window
      }
    })

    function makeHeavyNodes(viewId: string, count: number) {
      return Array.from({ length: count }, (_, idx) => ({
        id: `${viewId}-node-${idx}`,
        viewId,
        elementId: 'el-sales',
        parentNodeId: null,
        x: idx * 40,
        y: 40,
        width: 180,
        height: 80,
      }))
    }

    it('sets viewSwitchingToId immediately and defers activeViewId commit across paint frames for heavy views', async () => {
      const raf = installManualRaf()
      const ws = createSampleWorkspace()
      ws.views.push({
        id: 'view-heavy-b',
        projectId: 'proj-1',
        packageId: 'pkg-sales',
        shortCode: 'heavy-b',
        name: 'Grosse View B',
        viewType: 'ArchiMateLayered',
        description: '',
        nodes: makeHeavyNodes('view-heavy-b', 16),
        edges: [],
      })
      mockGetWorkspace.mockResolvedValue(ws)

      const store = useWorkspaceStore()
      await store.loadProject('proj-1')
      store.registerCanvasMounted(true)

      const switchPromise = store.setActiveView('view-heavy-b')

      // Immediately visible for tree feedback & canvas loading card, activeViewId not yet committed
      expect(store.viewSwitchingToId).toBe('view-heavy-b')
      expect(store.activeViewId).toBe('view-sales')

      // Two rAF ticks commit activeViewId; viewSwitchingToId stays set until finishViewSwitch
      raf.flushAll()
      await switchPromise
      expect(store.activeViewId).toBe('view-heavy-b')
      expect(store.viewSwitchingToId).toBe('view-heavy-b')

      // Mismatched finishViewSwitch is ignored; matching finish clears it
      store.finishViewSwitch('other-view')
      expect(store.viewSwitchingToId).toBe('view-heavy-b')
      store.finishViewSwitch('view-heavy-b')
      expect(store.viewSwitchingToId).toBeNull()
    })

    it('cancels stale deferred switch when clicking another view rapidly or clicking back to active view', async () => {
      const raf = installManualRaf()
      const ws = createSampleWorkspace()
      ws.views.push(
        {
          id: 'view-heavy-b',
          projectId: 'proj-1',
          packageId: 'pkg-sales',
          shortCode: 'heavy-b',
          name: 'Grosse View B',
          viewType: 'ArchiMateLayered',
          description: '',
          nodes: makeHeavyNodes('view-heavy-b', 16),
          edges: [],
        },
        {
          id: 'view-heavy-c',
          projectId: 'proj-1',
          packageId: 'pkg-sales',
          shortCode: 'heavy-c',
          name: 'Grosse View C',
          viewType: 'ArchiMateLayered',
          description: '',
          nodes: makeHeavyNodes('view-heavy-c', 18),
          edges: [],
        },
      )
      mockGetWorkspace.mockResolvedValue(ws)

      const store = useWorkspaceStore()
      await store.loadProject('proj-1')
      store.registerCanvasMounted(true)

      const firstSwitch = store.setActiveView('view-heavy-b')
      expect(store.viewSwitchingToId).toBe('view-heavy-b')

      // Rapidly switch to View C before View B finishes yielding
      const secondSwitch = store.setActiveView('view-heavy-c')
      expect(store.viewSwitchingToId).toBe('view-heavy-c')

      raf.flushAll()
      await Promise.all([firstSwitch, secondSwitch])
      expect(store.activeViewId).toBe('view-heavy-c')
      expect(store.viewSwitchingToId).toBe('view-heavy-c')

      // Clicking a small view cancels a pending heavy switch synchronously without loading card
      const thirdSwitch = store.setActiveView('view-heavy-b')
      expect(store.viewSwitchingToId).toBe('view-heavy-b')
      await store.setActiveView('view-it')
      expect(store.activeViewId).toBe('view-it')
      expect(store.viewSwitchingToId).toBeNull()
      raf.flushAll()
      await thirdSwitch
      expect(store.activeViewId).toBe('view-it')

      // Clicking back onto the currently active view cancels a pending heavy switch
      const fourthSwitch = store.setActiveView('view-heavy-b')
      expect(store.viewSwitchingToId).toBe('view-heavy-b')
      await store.setActiveView('view-it')
      expect(store.viewSwitchingToId).toBeNull()
      raf.flushAll()
      await fourthSwitch
      expect(store.activeViewId).toBe('view-it')
    })

    it('switches small views synchronously and clears loading state on canvas unmount or project unload', async () => {
      installManualRaf()
      const ws = createSampleWorkspace()
      ws.views.push({
        id: 'view-heavy-b',
        projectId: 'proj-1',
        packageId: 'pkg-sales',
        shortCode: 'heavy-b',
        name: 'Grosse View B',
        viewType: 'ArchiMateLayered',
        description: '',
        nodes: makeHeavyNodes('view-heavy-b', 16),
        edges: [],
      })
      mockGetWorkspace.mockResolvedValue(ws)

      const store = useWorkspaceStore()
      await store.loadProject('proj-1')
      store.registerCanvasMounted(true)

      await store.setActiveView('view-it')
      expect(store.activeViewId).toBe('view-it')
      expect(store.viewSwitchingToId).toBeNull()

      store.beginViewLoading('view-heavy-b')
      expect(store.viewSwitchingToId).toBe('view-heavy-b')
      store.registerCanvasMounted(false)
      expect(store.viewSwitchingToId).toBeNull()

      store.beginViewLoading('view-heavy-b')
      await store.unloadProject()
      expect(store.viewSwitchingToId).toBeNull()
    })
  })

  describe('externalUrl SignalR merge & undo inverse patch', () => {
    it('preserves, updates, and clears externalUrl via SignalR onElementUpdated', async () => {
      const ws = createSampleWorkspace()
      mockGetWorkspace.mockResolvedValue(ws)

      const store = useWorkspaceStore()
      await store.loadProject('proj-1')
      const { onElementUpdated } = capturedSignalRHandlers()

      const base = store.elementById.get('el-sales')!
      onElementUpdated({
        ...base,
        externalUrl: 'https://wiki.firma.ch/processes/sales',
      })
      expect(store.elementById.get('el-sales')?.externalUrl).toBe('https://wiki.firma.ch/processes/sales')

      // Partial/other update without clearing keeps externalUrl, explicit null clears it
      onElementUpdated({
        ...store.elementById.get('el-sales')!,
        externalUrl: null,
      })
      expect(store.elementById.get('el-sales')?.externalUrl).toBeNull()
    })

    it('builds exact inverse patches for externalUrl in buildElementInversePatch', () => {
      const base: ModelElementDto = {
        id: 'el-1',
        projectId: 'proj-1',
        packageId: 'pkg-1',
        elementType: 'ArchiMate_ApplicationComponent',
        title: 'SAP ERP',
        alias: '',
        description: '',
        tags: [],
        updatedAt: '2026-12-07T00:00:00Z',
        externalUrl: null,
      }

      // Setting from null -> inverse is null
      expect(buildElementInversePatch(base, { externalUrl: 'https://wiki.firma.ch/sap' })).toEqual({
        externalUrl: null,
      })

      // Updating from existing URL -> inverse is previous URL
      const withUrl: ModelElementDto = { ...base, externalUrl: 'https://wiki.firma.ch/sap' }
      expect(buildElementInversePatch(withUrl, { externalUrl: 'https://cmdb.firma.ch/sap' })).toEqual({
        externalUrl: 'https://wiki.firma.ch/sap',
      })

      // Clearing -> inverse restores previous URL
      expect(buildElementInversePatch(withUrl, { externalUrl: null })).toEqual({
        externalUrl: 'https://wiki.firma.ch/sap',
      })

      // Unchanged -> returns null
      expect(buildElementInversePatch(withUrl, { externalUrl: 'https://wiki.firma.ch/sap' })).toBeNull()
      expect(buildElementInversePatch(base, { externalUrl: null })).toBeNull()

      // Omitted from patch -> omitted from inverse
      expect(buildElementInversePatch(withUrl, { title: 'SAP S/4HANA' })).toEqual({
        title: 'SAP ERP',
      })
    })
  })

  describe('REQ-PERF-01 activeViewNodeById & routing cache lifecycle', () => {
    it('indexes activeView nodes by id in O(1) and clears edge routing cache on unloadProject', async () => {
      const ws = createSampleWorkspace()
      ws.views[0].nodes = [
        {
          id: 'vn-1',
          viewId: ws.views[0].id,
          elementId: 'el-sales',
          parentNodeId: null,
          x: 40,
          y: 40,
          width: 220,
          height: 100,
        },
      ]
      mockGetWorkspace.mockResolvedValue(ws)

      const store = useWorkspaceStore()
      await store.loadProject('proj-1')

      expect(store.activeViewNodeById.get('vn-1')?.elementId).toBe('el-sales')
      expect(store.activeViewNodeById.get('missing')).toBeUndefined()

      viewEdgeRoutingCache.set(ws.views[0].id, 'fp-test', {
        edges: new Map(),
        sequenceBottomY: null,
        autoActivationsByLifeline: new Map(),
      })
      expect(viewEdgeRoutingCache.size).toBe(1)

      await store.unloadProject()
      expect(viewEdgeRoutingCache.size).toBe(0)
      expect(store.activeViewNodeById.size).toBe(0)
    })
  })

  it('merges relationship endpoints and cascades edge removals within the affected view', async () => {
    const ws = createSampleWorkspace()
    const normal: ModelRelationshipDto = {
      id: 'base', projectId: ws.project.id, sourceElementId: 'el-it', targetElementId: 'el-sales',
      name: '', description: '', relationshipType: 'Association',
    }
    const attached: ModelRelationshipDto = {
      ...normal, id: 'attached', targetElementId: null, targetRelationshipId: normal.id,
    }
    ws.relationships = [normal]
    const original = ws.views[0]!
    const second = { ...original, id: 'second-view' }
    ws.views = [original, second].map(view => ({
      ...view,
      edges: [
        { id: `${view.id}-base`, viewId: view.id, relationshipId: normal.id, sourceNodeId: 'n1', targetNodeId: 'n2' },
        { id: `${view.id}-attached`, viewId: view.id, relationshipId: attached.id,
          sourceNodeId: 'n1', targetNodeId: null, targetEdgeId: `${view.id}-base` },
      ],
    }))
    mockGetWorkspace.mockResolvedValue(ws)
    const store = useWorkspaceStore()
    await store.loadProject(ws.project.id)
    const handlers = capturedSignalRHandlers()

    handlers.onRelationshipCreated(attached)
    handlers.onRelationshipUpdated({ ...attached, name: 'Attached' })
    expect(store.relationshipById.get(attached.id)).toMatchObject({ name: 'Attached', targetRelationshipId: normal.id })
    handlers.onViewEdgeRemoved({ viewId: original.id, edgeId: `${original.id}-base` })
    expect(store.viewById.get(original.id)?.edges).toEqual([])
    expect(store.viewById.get(second.id)?.edges).toHaveLength(2)
    expect(store.relationshipById.has(attached.id)).toBe(true)

    handlers.onRelationshipDeleted(normal.id)
    expect(store.relationshipById.has(attached.id)).toBe(false)
    expect(store.viewById.get(second.id)?.edges).toEqual([])
  })

  describe('REQ-AN-01 relationship exchangedObjectIds store merge, element deletion cleanup & undo', () => {
    it('merges exchangedObjectIds spread-first via SignalR and cleans up orphaned IDs on element deletion', async () => {
      const ws = createSampleWorkspace()
      ws.elements.push({
        id: 'el-bo',
        projectId: 'proj-1',
        packageId: 'pkg-it',
        elementType: 'ArchiMate_BusinessObject',
        title: 'Kundenvertrag',
        alias: '',
        description: '',
        tags: [],
        updatedAt: '2026-12-08T00:00:00Z',
      })
      ws.relationships.push({
        id: 'rel-flow',
        projectId: 'proj-1',
        sourceElementId: 'el-it',
        targetElementId: 'el-sales',
        relationshipType: 'Flow',
        name: 'Vertragsdaten',
        description: '',
        exchangedObjectIds: ['el-bo'],
      })
      mockGetWorkspace.mockResolvedValue(ws)

      const store = useWorkspaceStore()
      await store.loadProject('proj-1')
      const handlers = capturedSignalRHandlers()
      const revBefore = store.informationFlowRevision

      // Spread-first merge preserves existing fields & updates exchangedObjectIds
      handlers.onRelationshipUpdated({
        id: 'rel-flow',
        projectId: 'proj-1',
        sourceElementId: 'el-it',
        targetElementId: 'el-sales',
        relationshipType: 'Flow',
        name: 'Vertragsdaten v2',
        description: '',
        exchangedObjectIds: ['el-bo', 'el-sales'],
      })
      expect(store.relationshipById.get('rel-flow')?.exchangedObjectIds).toEqual(['el-bo', 'el-sales'])
      expect(store.relationshipById.get('rel-flow')?.name).toBe('Vertragsdaten v2')
      expect(store.informationFlowRevision).toBeGreaterThan(revBefore)

      // Deleting the BusinessObject removes its ID from remaining Flow relationships
      handlers.onElementDeleted('el-bo')
      expect(store.relationshipById.get('rel-flow')?.exchangedObjectIds).toEqual(['el-sales'])
    })

    it('builds inverse patches for exchangedObjectIds in buildRelationshipInversePatch', () => {
      const flowRel: ModelRelationshipDto = {
        id: 'rel-1',
        projectId: 'proj-1',
        sourceElementId: 'a',
        targetElementId: 'b',
        relationshipType: 'Flow',
        name: '',
        description: '',
        exchangedObjectIds: ['bo-1', 'do-1'],
      }

      // Changing exchangedObjectIds restores previous order
      expect(buildRelationshipInversePatch(flowRel, { exchangedObjectIds: ['bo-1'] })).toEqual({
        exchangedObjectIds: ['bo-1', 'do-1'],
      })

      // Unchanged list -> null
      expect(buildRelationshipInversePatch(flowRel, { exchangedObjectIds: ['bo-1', 'do-1'] })).toBeNull()

      // Changing relationshipType away from Flow restores previous type AND exchangedObjectIds
      expect(buildRelationshipInversePatch(flowRel, { relationshipType: 'Triggering' })).toEqual({
        relationshipType: 'Flow',
        exchangedObjectIds: ['bo-1', 'do-1'],
      })
    })
  })
})
