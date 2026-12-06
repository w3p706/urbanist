import { beforeEach, describe, expect, it, vi } from 'vitest'
import { createPinia, setActivePinia } from 'pinia'
import type {
  ApplicationPortfolioItemDto,
  BatchUpdateViewLayoutRequest,
  PatchPortfolioMetadataRequest,
  PortfolioTargetStatus,
  ProjectWorkspaceDto,
  SetApplicationPlateauStatusRequest,
  ViewEdgeDto,
  ViewNodeDto,
} from '@/types/models'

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

const mockGetWorkspace = vi.fn()
const mockGetProjectAccess = vi.fn()
const mockGetMentionableUsers = vi.fn()
const mockBatchUpdateViewLayout = vi.fn()
const mockMoveViewNode = vi.fn()
const mockPlaceElementInView = vi.fn()
const mockRemoveViewNode = vi.fn()
const mockCreateViewEdge = vi.fn()
const mockRemoveViewEdge = vi.fn()
const mockUpdateViewEdge = vi.fn()
const mockGetPortfolioOverview = vi.fn()
const mockPatchApplicationPortfolioMetadata = vi.fn()
const mockSetApplicationPlateauStatus = vi.fn()
const mockUpdateElement = vi.fn()

vi.mock('@/services/api', () => {
  class MockApiError extends Error {
    status: number
    constructor(status: number, message: string) {
      super(message)
      this.status = status
    }
  }
  return {
    ApiError: MockApiError,
    api: {
      getWorkspace: (...args: unknown[]) => mockGetWorkspace(...args),
      getProjectAccess: (...args: unknown[]) => mockGetProjectAccess(...args),
      getMentionableUsers: (...args: unknown[]) => mockGetMentionableUsers(...args),
      batchUpdateViewLayout: (...args: unknown[]) => mockBatchUpdateViewLayout(...args),
      moveViewNode: (...args: unknown[]) => mockMoveViewNode(...args),
      placeElementInView: (...args: unknown[]) => mockPlaceElementInView(...args),
      removeViewNode: (...args: unknown[]) => mockRemoveViewNode(...args),
      createViewEdge: (...args: unknown[]) => mockCreateViewEdge(...args),
      removeViewEdge: (...args: unknown[]) => mockRemoveViewEdge(...args),
      updateViewEdge: (...args: unknown[]) => mockUpdateViewEdge(...args),
      getPortfolioOverview: (...args: unknown[]) => mockGetPortfolioOverview(...args),
      patchApplicationPortfolioMetadata: (...args: unknown[]) =>
        mockPatchApplicationPortfolioMetadata(...args),
      setApplicationPlateauStatus: (...args: unknown[]) => mockSetApplicationPlateauStatus(...args),
      updateElement: (...args: unknown[]) => mockUpdateElement(...args),
    },
  }
})

vi.mock('@/services/signalr', () => ({
  collaborationClient: {
    connect: vi.fn().mockResolvedValue(undefined),
    disconnect: vi.fn().mockResolvedValue(undefined),
    setActiveView: vi.fn().mockResolvedValue(undefined),
  },
}))

import { ApiError } from '@/services/api'
import { collaborationClient } from '@/services/signalr'
import { useUndoStore } from '@/stores/undo'
import { useWorkspaceStore } from '@/stores/workspace'

function capturedSignalRHandlers() {
  const calls = (collaborationClient.connect as unknown as { mock: { calls: unknown[][] } }).mock.calls
  return calls[calls.length - 1][2] as {
    onProjectImported: (projectId: string) => Promise<void>
    onAccessRevoked: (projectId: string) => void
    onProjectAccessChanged: (evt: { projectId: string }) => void
  }
}

function createSampleWorkspace(projectId = 'proj-1'): ProjectWorkspaceDto {
  return {
    project: {
      id: projectId,
      teamId: 'team-ea',
      teamName: 'Enterprise Architecture',
      currentUserRole: 'Editor',
      name: 'Unternehmensmodell',
      description: '',
      createdAt: '2026-12-01T10:00:00Z',
      createdByUserId: 'user-1',
      isEmpty: false,
      elementCount: 3,
      viewCount: 1,
      defaultViewId: 'view-1',
      canManageProject: true,
      editableTeamIds: ['team-ea'],
      sharedTeamCount: 1,
    },
    modelRoots: [
      { id: 'root-1', projectId, name: 'Architektur', notation: 'ArchiMate', sortOrder: 0 },
    ],
    packages: [
      {
        id: 'pkg-1',
        projectId,
        modelRootId: 'root-1',
        parentPackageId: null,
        name: 'Applikationen',
        description: '',
        sortOrder: 0,
        ownerTeamId: null,
      },
    ],
    elements: [
      {
        id: 'el-app',
        projectId,
        packageId: 'pkg-1',
        elementType: 'ArchiMate_ApplicationComponent',
        title: 'CRM Core',
        alias: '',
        description: 'Kundenverwaltung',
        tags: [],
        updatedAt: '2026-12-01T10:00:00Z',
      },
      {
        id: 'el-svc',
        projectId,
        packageId: 'pkg-1',
        elementType: 'ArchiMate_ApplicationService',
        title: 'Kunden-API',
        alias: '',
        description: '',
        tags: [],
        updatedAt: '2026-12-01T10:00:00Z',
      },
      {
        id: 'el-db',
        projectId,
        packageId: 'pkg-1',
        elementType: 'ArchiMate_TechnologyService',
        title: 'Postgres DB',
        alias: '',
        description: '',
        tags: [],
        updatedAt: '2026-12-01T10:00:00Z',
      },
    ],
    relationships: [
      {
        id: 'rel-1',
        projectId,
        sourceElementId: 'el-app',
        targetElementId: 'el-svc',
        relationshipType: 'Realization',
        name: 'realisiert',
        description: '',
      },
      {
        id: 'rel-2',
        projectId,
        sourceElementId: 'el-db',
        targetElementId: 'el-app',
        relationshipType: 'Serving',
        name: 'dient',
        description: '',
      },
    ],
    views: [
      {
        id: 'view-1',
        projectId,
        packageId: 'pkg-1',
        shortCode: 'v1',
        name: 'Applikationslandschaft',
        viewType: 'ArchiMateApplication',
        description: '',
        status: 'Draft',
        isLocked: false,
        nodes: [
          {
            id: 'node-app',
            viewId: 'view-1',
            elementId: 'el-app',
            x: 100,
            y: 80,
            width: 300,
            height: 200,
            parentNodeId: null,
          },
          {
            id: 'node-svc',
            viewId: 'view-1',
            elementId: 'el-svc',
            x: 20,
            y: 40,
            width: 180,
            height: 80,
            parentNodeId: 'node-app',
          },
          {
            id: 'node-db',
            viewId: 'view-1',
            elementId: 'el-db',
            x: 500,
            y: 120,
            width: 200,
            height: 90,
            parentNodeId: null,
          },
        ],
        edges: [
          {
            id: 'edge-1',
            viewId: 'view-1',
            relationshipId: 'rel-1',
            sourceNodeId: 'node-app',
            targetNodeId: 'node-svc',
            sourceHandle: 'bottom',
            targetHandle: 'top',
            waypoints: [{ x: 240, y: 150 }],
          },
          {
            id: 'edge-2',
            viewId: 'view-1',
            relationshipId: 'rel-2',
            sourceNodeId: 'node-db',
            targetNodeId: 'node-app',
            sourceHandle: 'left',
            targetHandle: 'right',
            waypoints: [{ x: 420, y: 140 }],
          },
        ],
      },
    ],
    comments: [],
    mentionableUsers: [],
    teamShares: [
      { teamId: 'team-ea', teamName: 'Enterprise Architecture', role: 'Editor', createdAt: '2026-12-01T10:00:00Z' },
    ],
    participatingTeams: [{ id: 'team-ea', name: 'Enterprise Architecture' }],
  }
}

function createPortfolioItem(overrides: Partial<ApplicationPortfolioItemDto> = {}): ApplicationPortfolioItemDto {
  return {
    elementId: 'el-app',
    packageId: 'pkg-1',
    packagePath: 'Applikationen',
    title: 'CRM Core',
    alias: '',
    description: 'Kundenverwaltung',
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
    annualOperatingCost: 50000,
    businessCriticality: 'High',
    lifecycleStatus: 'Active',
    organizationalUnit: 'Vertrieb',
    applicationCategory: 'CRM',
    owner: '',
    isReviewDue: false,
    canEdit: true,
    ownerUserId: null,
    endOfLifeDate: null,
    actualIntroductionDate: null,
    actualRetirementDate: null,
    plannedIntroductionStartDate: null,
    plannedGoLiveDate: null,
    plannedPhaseOutStartDate: null,
    plannedRetirementDate: null,
    retiredWithoutSuccessor: false,
    scores: [],
    exceptions: [],
    predecessors: [],
    successors: [],
    plateauStatuses: [],
    ...overrides,
  }
}

describe('useUndoStore & useWorkspaceStore Undo/Redo', () => {
  beforeEach(() => {
    setActivePinia(createPinia())
    storageMock.clear()
    vi.clearAllMocks()
    mockGetProjectAccess.mockResolvedValue({
      projectId: 'proj-1',
      teamId: 'team-ea',
      teamName: 'Enterprise Architecture',
      currentUserRole: 'Editor',
      canManageProject: true,
      editableTeamIds: ['team-ea'],
      teamShares: [],
      participatingTeams: [],
    })
    mockGetMentionableUsers.mockResolvedValue([])
  })

  it('enforces MAX_UNDO_STEPS=50, clears redo on new record, and supports runGroup & undoIfTop', async () => {
    const undo = useUndoStore()
    let counter = 0

    for (let i = 1; i <= 55; i++) {
      const n = i
      undo.record({
        projectId: 'proj-1',
        label: `Schritt ${n}`,
        undo: async () => {
          counter = n - 1
        },
        redo: async () => {
          counter = n
        },
      })
      counter = n
    }

    expect(undo.undoStack.length).toBe(50)
    expect(undo.nextUndoLabel).toBe('Schritt 55')

    const topId = undo.lastRecordedId
    expect(await undo.undoIfTop((topId ?? 0) - 1)).toBe(false)
    expect(await undo.undoIfTop(topId)).toBe(true)
    expect(counter).toBe(54)
    expect(undo.canRedo).toBe(true)

    // New recording invalidates redo stack
    undo.record({
      projectId: 'proj-1',
      label: 'Neuer Zweig',
      undo: async () => {
        counter = 54
      },
      redo: async () => {
        counter = 99
      },
    })
    counter = 99
    expect(undo.canRedo).toBe(false)

    // Group executes undo in reverse order and suppresses makeToastAction inside activeGroup
    const log: string[] = []
    let leakedToastAction: unknown = 'not-checked'
    const { entryId } = await undo.runGroup(
      { projectId: 'proj-1', label: 'Gruppe' },
      async () => {
        undo.record({
          projectId: 'proj-1',
          label: 'Teil 1',
          undo: async () => {
            log.push('undo-1')
          },
          redo: async () => {
            log.push('redo-1')
          },
        })
        undo.record({
          projectId: 'proj-1',
          label: 'Teil 2',
          undo: async () => {
            log.push('undo-2')
          },
          redo: async () => {
            log.push('redo-2')
          },
        })
        leakedToastAction = undo.makeToastAction(undo.lastRecordedId)
      },
    )

    expect(leakedToastAction).toBeUndefined()
    expect(entryId).not.toBeNull()
    expect(undo.makeToastAction(entryId)).toBeDefined()

    await undo.undo({ silent: true })
    expect(log).toEqual(['undo-2', 'undo-1'])
    await undo.redo({ silent: true })
    expect(log).toEqual(['undo-2', 'undo-1', 'redo-1', 'redo-2'])
  })

  it('drops non-recoverable ApiError undo entries without leaving corrupted stack state', async () => {
    const undo = useUndoStore()
    undo.record({
      projectId: 'proj-1',
      label: 'Konflikt-Schritt',
      undo: async () => {
        throw new (ApiError as unknown as new (status: number, message: string) => Error)(
          404,
          'Objekt nicht mehr vorhanden',
        )
      },
      redo: async () => undefined,
    })

    expect(await undo.undo({ silent: true })).toBe(false)
    expect(undo.canUndo).toBe(false)
    expect(undo.canRedo).toBe(false)
  })

  it('records single and multi-node drag/move undo with no-op guard and restores previous coordinates & redo', async () => {
    const ws = createSampleWorkspace()
    mockGetWorkspace.mockResolvedValue(ws)

    mockMoveViewNode.mockImplementation(
      async (_pid: string, viewId: string, nodeId: string, payload: Record<string, unknown>) => {
        const view = ws.views.find((v) => v.id === viewId)!
        const node = view.nodes.find((n) => n.id === nodeId)!
        Object.assign(node, payload)
        return { ...node }
      },
    )
    mockBatchUpdateViewLayout.mockImplementation(
      async (_pid: string, viewId: string, req: BatchUpdateViewLayoutRequest) => {
        const view = ws.views.find((v) => v.id === viewId)!
        for (const n of req.nodes) {
          const target = view.nodes.find((x) => x.id === n.nodeId)
          if (target) {
            target.x = n.x
            target.y = n.y
          }
        }
        return structuredClone(view)
      },
    )

    const store = useWorkspaceStore()
    await store.loadProject('proj-1')

    // No-op commit at exact same position must NOT record an undo step
    await store.commitNodePosition('view-1', 'node-db', 500, 120)
    expect(store.canUndo).toBe(false)

    // Real single move records undo step
    await store.commitNodePosition('view-1', 'node-db', 640, 260)
    expect(store.canUndo).toBe(true)
    expect(store.activeView?.nodes.find((n) => n.id === 'node-db')?.x).toBe(640)

    await store.undoLastAction({ silent: true })
    expect(store.activeView?.nodes.find((n) => n.id === 'node-db')).toMatchObject({ x: 500, y: 120 })
    expect(store.canRedo).toBe(true)

    await store.redoLastAction({ silent: true })
    expect(store.activeView?.nodes.find((n) => n.id === 'node-db')).toMatchObject({ x: 640, y: 260 })

    // Multi-node drag/move records one undo step for both nodes
    await store.commitNodePositions('view-1', [
      { nodeId: 'node-app', x: 140, y: 120 },
      { nodeId: 'node-db', x: 700, y: 300 },
    ])
    expect(store.activeView?.nodes.find((n) => n.id === 'node-app')).toMatchObject({ x: 140, y: 120 })
    expect(store.activeView?.nodes.find((n) => n.id === 'node-db')).toMatchObject({ x: 700, y: 300 })

    await store.undoLastAction({ silent: true })
    expect(store.activeView?.nodes.find((n) => n.id === 'node-app')).toMatchObject({ x: 100, y: 80 })
    expect(store.activeView?.nodes.find((n) => n.id === 'node-db')).toMatchObject({ x: 640, y: 260 })
  })

  it('undoes alignActiveViewRows including previous node geometry and edge handles/waypoints', async () => {
    const ws = createSampleWorkspace()
    mockGetWorkspace.mockResolvedValue(ws)

    mockBatchUpdateViewLayout.mockImplementation(
      async (_pid: string, viewId: string, req: BatchUpdateViewLayoutRequest) => {
        const view = ws.views.find((v) => v.id === viewId)!
        for (const n of req.nodes) {
          const target = view.nodes.find((x) => x.id === n.nodeId)
          if (target) {
            target.x = n.x
            target.y = n.y
            if (n.width !== undefined) target.width = n.width
            if (n.height !== undefined) target.height = n.height
          }
        }
        for (const e of req.edges ?? []) {
          const target = view.edges.find((x) => x.id === e.edgeId)
          if (target) {
            if (e.sourceHandle !== undefined) target.sourceHandle = e.sourceHandle
            if (e.targetHandle !== undefined) target.targetHandle = e.targetHandle
            if (e.waypoints !== undefined) target.waypoints = e.waypoints
          }
        }
        return structuredClone(view)
      },
    )

    const store = useWorkspaceStore()
    await store.loadProject('proj-1')

    await store.alignActiveViewRows()
    expect(store.canUndo).toBe(true)
    expect(store.activeView?.edges.find((e) => e.id === 'edge-2')?.waypoints).toEqual([])

    await store.undoLastAction({ silent: true })
    const restoredEdge = store.activeView?.edges.find((e) => e.id === 'edge-2')
    expect(restoredEdge?.sourceHandle).toBe('left')
    expect(restoredEdge?.targetHandle).toBe('right')
    expect(restoredEdge?.waypoints).toEqual([{ x: 420, y: 140 }])
    expect(store.activeView?.nodes.find((n) => n.id === 'node-db')).toMatchObject({ x: 500, y: 120 })
  })

  it('supports undo/redo on staged AI drafts locally and clears staged entries on discardAiDraft', async () => {
    const ws = createSampleWorkspace()
    mockGetWorkspace.mockResolvedValue(ws)
    mockMoveViewNode.mockImplementation(
      async (_pid: string, viewId: string, nodeId: string, payload: Record<string, unknown>) => {
        const view = ws.views.find((v) => v.id === viewId)!
        const node = view.nodes.find((n) => n.id === nodeId)!
        Object.assign(node, payload)
        return { ...node }
      },
    )

    const store = useWorkspaceStore()
    await store.loadProject('proj-1')

    // Saved move on normal view stays in stack after discarding staged draft
    await store.commitNodePosition('view-1', 'node-db', 560, 120)
    expect(useUndoStore().undoStack.length).toBe(1)

    store.stagedAiDraft = {
      prompt: 'Test',
      reuseOnly: false,
      reasoningEffort: null,
      stagedViewId: 'preview-1',
      previousActiveViewId: 'view-1',
      draft: {
        mode: 'createView',
        notation: 'ArchiMate',
        targetViewId: null,
        proposedViewName: 'KI-Entwurf',
        proposedViewType: 'ArchiMateLayered',
        proposedViewDescription: '',
        targetPackageId: 'pkg-1',
        suggestedModelRootName: null,
        suggestedModelNotation: null,
        suggestedPackageName: null,
        warnings: [],
        elements: [],
        relationships: [],
        stats: {
          reusedElements: 0,
          newElements: 1,
          reusedRelationships: 0,
          newRelationships: 0,
          repairAttempts: 0,
        },
      },
      stagedElements: [],
      stagedRelationships: [],
      stagedNodes: [
        {
          id: 'staged-node-1',
          viewId: 'preview-1',
          elementId: 'el-app',
          x: 100,
          y: 100,
          width: 220,
          height: 100,
          parentNodeId: null,
        },
      ],
      stagedEdges: [],
      nodeMetaById: {},
      nodeIdByRef: {},
      edgeRefById: {},
    }

    mockMoveViewNode.mockClear()
    await store.commitNodePosition('preview-1', 'staged-node-1', 260, 180)
    expect(mockMoveViewNode).not.toHaveBeenCalled()
    expect(store.stagedAiDraft?.stagedNodes[0]).toMatchObject({ x: 260, y: 180 })
    expect(useUndoStore().undoStack.length).toBe(2)

    await store.undoLastAction({ silent: true })
    expect(store.stagedAiDraft?.stagedNodes[0]).toMatchObject({ x: 100, y: 100 })

    store.discardAiDraft()
    expect(store.stagedAiDraft).toBeNull()
    expect(useUndoStore().undoStack.length).toBe(1)
    expect(store.nextUndoLabel).toContain('Postgres DB')
  })

  it('removes container node from view and restores exact nodeId, child parentNodeId, and edgeIds on undo', async () => {
    const ws = createSampleWorkspace()
    mockGetWorkspace.mockResolvedValue(ws)

    mockRemoveViewNode.mockImplementation(async (_pid: string, viewId: string, nodeId: string) => {
      const view = ws.views.find((v) => v.id === viewId)!
      for (const n of view.nodes) {
        if (n.parentNodeId === nodeId) n.parentNodeId = null
      }
      view.nodes = view.nodes.filter((n) => n.id !== nodeId)
      view.edges = view.edges.filter((e) => e.sourceNodeId !== nodeId && e.targetNodeId !== nodeId)
    })

    mockPlaceElementInView.mockImplementation(
      async (
        _pid: string,
        viewId: string,
        payload: {
          id?: string
          elementId: string
          x: number
          y: number
          width?: number
          height?: number
          parentNodeId?: string | null
        },
      ) => {
        const view = ws.views.find((v) => v.id === viewId)!
        const node: ViewNodeDto = {
          id: payload.id ?? `gen-node-${view.nodes.length + 1}`,
          viewId,
          elementId: payload.elementId,
          x: payload.x,
          y: payload.y,
          width: payload.width ?? 200,
          height: payload.height ?? 100,
          parentNodeId: payload.parentNodeId ?? null,
        }
        view.nodes.push(node)
        return { node, addedEdges: [] }
      },
    )

    mockCreateViewEdge.mockImplementation(
      async (
        _pid: string,
        viewId: string,
        payload: {
          id?: string
          relationshipId: string
          sourceNodeId: string
          targetNodeId: string
          sourceHandle?: ViewEdgeDto['sourceHandle']
          targetHandle?: ViewEdgeDto['targetHandle']
          waypoints?: ViewEdgeDto['waypoints']
        },
      ) => {
        const view = ws.views.find((v) => v.id === viewId)!
        const edge: ViewEdgeDto = {
          id: payload.id ?? `gen-edge-${view.edges.length + 1}`,
          viewId,
          relationshipId: payload.relationshipId,
          sourceNodeId: payload.sourceNodeId,
          targetNodeId: payload.targetNodeId,
          sourceHandle: payload.sourceHandle ?? null,
          targetHandle: payload.targetHandle ?? null,
          waypoints: payload.waypoints ?? [],
        }
        view.edges.push(edge)
        return edge
      },
    )

    mockMoveViewNode.mockImplementation(
      async (_pid: string, viewId: string, nodeId: string, payload: Record<string, unknown>) => {
        const view = ws.views.find((v) => v.id === viewId)!
        const node = view.nodes.find((n) => n.id === nodeId)!
        Object.assign(node, payload)
        return { ...node }
      },
    )

    const store = useWorkspaceStore()
    await store.loadProject('proj-1')

    await store.removeNodeFromView('view-1', 'node-app')
    expect(store.activeView?.nodes.map((n) => n.id)).toEqual(['node-svc', 'node-db'])
    expect(store.activeView?.nodes.find((n) => n.id === 'node-svc')?.parentNodeId).toBeNull()
    expect(store.activeView?.edges).toEqual([])

    await store.undoLastAction({ silent: true })
    expect(mockPlaceElementInView).toHaveBeenCalledWith(
      'proj-1',
      'view-1',
      expect.objectContaining({ id: 'node-app', elementId: 'el-app' }),
    )
    expect(store.activeView?.nodes.find((n) => n.id === 'node-app')).toMatchObject({
      id: 'node-app',
      x: 100,
      y: 80,
      width: 300,
      height: 200,
    })
    expect(store.activeView?.nodes.find((n) => n.id === 'node-svc')?.parentNodeId).toBe('node-app')
    expect(store.activeView?.edges.map((e) => e.id).sort()).toEqual(['edge-1', 'edge-2'])
  })

  it('reverts only changed fields in patchApplicationPortfolioMetadata without clobbering concurrent SignalR updates', async () => {
    const ws = createSampleWorkspace()
    mockGetWorkspace.mockResolvedValue(ws)

    let serverItem = createPortfolioItem()
    mockGetPortfolioOverview.mockResolvedValue({
      config: { projectId: 'proj-1', activePlateauElementId: null, visibleProperties: [], criteria: [], thresholds: [] },
      items: [serverItem],
      technologies: [],
      summary: { totalApplications: 1, assessedApplications: 0, manualOverrideCount: 0, countsByRecommendation: {} },
    })

    mockPatchApplicationPortfolioMetadata.mockImplementation(
      async (_pid: string, _elId: string, payload: PatchPortfolioMetadataRequest) => {
        serverItem = {
          ...serverItem,
          ...(payload.annualOperatingCost !== undefined
            ? { annualOperatingCost: payload.annualOperatingCost }
            : {}),
          ...(payload.organizationalUnit !== undefined
            ? { organizationalUnit: payload.organizationalUnit ?? '' }
            : {}),
        }
        return { ...serverItem }
      },
    )

    const store = useWorkspaceStore()
    await store.loadProject('proj-1')
    await store.ensurePortfolioLoaded()

    // User A edits annualOperatingCost
    await store.patchApplicationPortfolioMetadata('el-app', { annualOperatingCost: 75000 })
    expect(store.getPortfolioItemForElement('el-app')?.annualOperatingCost).toBe(75000)

    // User B concurrently updates organizationalUnit via SignalR
    serverItem = { ...serverItem, organizationalUnit: 'Finanzen' }
    store.applyPortfolioAssessmentUpdated({ projectId: 'proj-1', item: { ...serverItem } })
    expect(store.getPortfolioItemForElement('el-app')?.organizationalUnit).toBe('Finanzen')

    // User A undoes: only annualOperatingCost returns to 50000; Finanzen stays untouched
    await store.undoLastAction({ silent: true })
    const afterUndo = store.getPortfolioItemForElement('el-app')
    expect(afterUndo?.annualOperatingCost).toBe(50000)
    expect(afterUndo?.organizationalUnit).toBe('Finanzen')
  })

  it('groups multiple plateau status updates into a single undo/redo step', async () => {
    const ws = createSampleWorkspace()
    mockGetWorkspace.mockResolvedValue(ws)

    let serverItem = createPortfolioItem({
      plateauStatuses: [
        { plateauElementId: 'plat-1', plateauTitle: '2027', targetStatus: 'InTarget', updatedAt: '2026-12-01T10:00:00Z', updatedByDisplayName: null },
        { plateauElementId: 'plat-2', plateauTitle: '2028', targetStatus: 'OutOfTarget', updatedAt: '2026-12-01T10:00:00Z', updatedByDisplayName: null },
      ],
    })
    mockGetPortfolioOverview.mockResolvedValue({
      config: { projectId: 'proj-1', activePlateauElementId: null, visibleProperties: [], criteria: [], thresholds: [] },
      items: [serverItem],
      technologies: [],
      summary: { totalApplications: 1, assessedApplications: 0, manualOverrideCount: 0, countsByRecommendation: {} },
    })

    mockSetApplicationPlateauStatus.mockImplementation(
      async (
        _pid: string,
        _elId: string,
        plateauId: string,
        payload: SetApplicationPlateauStatusRequest,
      ) => {
        serverItem = {
          ...serverItem,
          plateauStatuses: (serverItem.plateauStatuses ?? [])
            .filter((ps) => ps.plateauElementId !== plateauId || payload.targetStatus !== null)
            .map((ps) =>
              ps.plateauElementId === plateauId && payload.targetStatus
                ? { ...ps, targetStatus: payload.targetStatus as PortfolioTargetStatus }
                : ps,
            ),
        }
        return { ...serverItem }
      },
    )

    const store = useWorkspaceStore()
    await store.loadProject('proj-1')
    await store.ensurePortfolioLoaded()

    await store.runUndoGroup('Zielbildstatus für „CRM Core“ geändert', async () => {
      await store.setApplicationPlateauStatus('el-app', 'plat-1', { targetStatus: 'Transition' })
      await store.setApplicationPlateauStatus('el-app', 'plat-2', { targetStatus: 'InTarget' })
    })

    expect((store.getPortfolioItemForElement('el-app')?.plateauStatuses ?? []).map((p) => p.targetStatus)).toEqual([
      'Transition',
      'InTarget',
    ])

    await store.undoLastAction({ silent: true })
    expect((store.getPortfolioItemForElement('el-app')?.plateauStatuses ?? []).map((p) => p.targetStatus)).toEqual([
      'InTarget',
      'OutOfTarget',
    ])

    await store.redoLastAction({ silent: true })
    expect((store.getPortfolioItemForElement('el-app')?.plateauStatuses ?? []).map((p) => p.targetStatus)).toEqual([
      'Transition',
      'InTarget',
    ])
  })

  it('clears the undo stack on unloadProject, JSON import event, and access downgrade/revocation', async () => {
    const ws = createSampleWorkspace()
    mockGetWorkspace.mockResolvedValue(ws)
    mockMoveViewNode.mockImplementation(
      async (_pid: string, viewId: string, nodeId: string, payload: Record<string, unknown>) => {
        const view = ws.views.find((v) => v.id === viewId)!
        const node = view.nodes.find((n) => n.id === nodeId)!
        Object.assign(node, payload)
        return { ...node }
      },
    )

    const store = useWorkspaceStore()
    await store.loadProject('proj-1')

    const makeMove = async (x: number) => {
      await store.commitNodePosition('view-1', 'node-db', x, 120)
    }

    // 1. JSON import clears undo stack (via SignalR handler & reloadAfterImport)
    await makeMove(550)
    expect(store.canUndo).toBe(true)
    await capturedSignalRHandlers().onProjectImported('proj-1')
    expect(store.canUndo).toBe(false)

    await makeMove(580)
    expect(store.canUndo).toBe(true)
    await store.reloadAfterImport()
    expect(store.canUndo).toBe(false)

    // 2. Role downgrade to Viewer clears undo stack
    await makeMove(600)
    expect(store.canUndo).toBe(true)
    mockGetProjectAccess.mockResolvedValueOnce({
      projectId: 'proj-1',
      teamId: 'team-ea',
      teamName: 'Enterprise Architecture',
      currentUserRole: 'Viewer',
      canManageProject: false,
      editableTeamIds: [],
      teamShares: [],
      participatingTeams: [],
    })
    capturedSignalRHandlers().onProjectAccessChanged({ projectId: 'proj-1' })
    await vi.waitFor(() => {
      expect(useUndoStore().canUndo).toBe(false)
    })

    // 3. Upgrade back to Editor, make move, then onAccessRevoked clears undo stack
    mockGetProjectAccess.mockResolvedValueOnce({
      projectId: 'proj-1',
      teamId: 'team-ea',
      teamName: 'Enterprise Architecture',
      currentUserRole: 'Editor',
      canManageProject: true,
      editableTeamIds: ['team-ea'],
      teamShares: [],
      participatingTeams: [],
    })
    capturedSignalRHandlers().onProjectAccessChanged({ projectId: 'proj-1' })
    await vi.waitFor(() => {
      expect(store.canEdit).toBe(true)
    })

    await makeMove(650)
    expect(store.canUndo).toBe(true)
    capturedSignalRHandlers().onAccessRevoked('proj-1')
    expect(useUndoStore().canUndo).toBe(false)

    // 4. unloadProject clears undo stack
    store.accessRevoked = false
    await makeMove(700)
    expect(store.canUndo).toBe(true)
    await store.unloadProject()
    expect(useUndoStore().canUndo).toBe(false)
  })
})
