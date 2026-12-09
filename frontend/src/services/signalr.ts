import {
  HubConnection,
  HubConnectionBuilder,
  HubConnectionState,
  LogLevel,
} from '@microsoft/signalr'
import type {
  CommentDto,
  DiagramViewDto,
  ImportResultDto,
  ModelElementDto,
  ModelRelationshipDto,
  ModelRootDto,
  PackageDto,
  PortfolioAssessmentUpdatedEventDto,
  PortfolioCapabilityUpdatedEventDto,
  PortfolioDataUpdatedEventDto,
  PortfolioConfigUpdatedEventDto,
  PortfolioElementReviewUpdatedEventDto,
  PortfolioTechnologyUpdatedEventDto,
  PresenceUserDto,
  ProjectAccessChangedEventDto,
  ProjectSharesUpdatedEventDto,
  SynchronizationPointDeletedEventDto,
  SynchronizationPointDto,
  ProjectUpdatedEventDto,
  TreeReorderedEventDto,
  ViewEdgeDto,
  ViewNodeDto,
} from '@/types/models'

export type ConnectionStatus = 'disconnected' | 'connecting' | 'connected' | 'reconnecting'

interface EntityDeletedPayload {
  id: string
  projectId: string
}

interface ViewItemRemovedPayload {
  id: string
  viewId: string
  projectId: string
}

interface ProjectImportedPayload {
  projectId: string
  result: ImportResultDto
}

export interface CollaborationHandlers {
  onStatusChange: (status: ConnectionStatus) => void
  onPresenceUpdated: (users: PresenceUserDto[]) => void
  onModelRootCreated: (modelRoot: ModelRootDto) => void
  onModelRootDeleted: (modelRootId: string) => void
  onPackageCreated: (pkg: PackageDto) => void
  onPackageUpdated: (pkg: PackageDto) => void
  onPackageDeleted: (packageId: string) => void
  onElementCreated: (element: ModelElementDto) => void
  onElementUpdated: (element: ModelElementDto) => void
  onElementDeleted: (elementId: string) => void
  onRelationshipCreated: (relationship: ModelRelationshipDto) => void
  onRelationshipUpdated: (relationship: ModelRelationshipDto) => void
  onRelationshipDeleted: (relationshipId: string) => void
  onViewCreated: (view: DiagramViewDto) => void
  onViewUpdated: (view: DiagramViewDto) => void
  onViewDeleted: (viewId: string) => void
  onViewNodeAdded: (node: ViewNodeDto) => void
  onViewNodeMoved: (node: ViewNodeDto) => void
  onViewNodeRemoved: (payload: { viewId: string; nodeId: string }) => void
  onViewEdgeAdded: (edge: ViewEdgeDto) => void
  onViewEdgeUpdated: (edge: ViewEdgeDto) => void
  onViewEdgeRemoved: (payload: { viewId: string; edgeId: string }) => void
  onProjectUpdated?: (project: ProjectUpdatedEventDto) => void
  onProjectSharesUpdated?: (evt: ProjectSharesUpdatedEventDto) => void
  onTreeReordered?: (evt: TreeReorderedEventDto) => void
  onViewpointsChanged?: () => void
  onCatalogChanged?: () => void
  onProjectImported: (projectId: string) => void
  onAccessRevoked?: (projectId: string) => void
  /** Own effective role in a still-readable workspace changed (up- or downgrade). */
  onProjectAccessChanged?: (evt: ProjectAccessChangedEventDto) => void
  /** Another member's role/membership changed; @mention suggestions must be reloaded. */
  onMentionableUsersChanged?: (projectId: string) => void
  /** Connection was re-established and the workspace room re-joined (events may have been missed). */
  onReconnected?: (projectId: string) => void
  onCommentCreated?: (comment: CommentDto) => void
  onCommentUpdated?: (comment: CommentDto) => void
  onCommentDeleted?: (commentId: string) => void
  onPortfolioConfigUpdated?: (evt: PortfolioConfigUpdatedEventDto) => void
  onPortfolioAssessmentUpdated?: (evt: PortfolioAssessmentUpdatedEventDto) => void
  onPortfolioTechnologyUpdated?: (evt: PortfolioTechnologyUpdatedEventDto) => void
  onPortfolioElementReviewUpdated?: (evt: PortfolioElementReviewUpdatedEventDto) => void
  onPortfolioCapabilityUpdated?: (evt: PortfolioCapabilityUpdatedEventDto) => void
  onPortfolioDataUpdated?: (evt: PortfolioDataUpdatedEventDto) => void
  onSynchronizationPointUpdated?: (dto: SynchronizationPointDto) => void
  onSynchronizationPointDeleted?: (evt: SynchronizationPointDeletedEventDto) => void
}

const RECONNECT_DELAYS_MS = [0, 1500, 3000, 5000, 10000, 15000, 30000]

class CollaborationClient {
  private connection: HubConnection | null = null
  private currentProjectId: string | null = null
  private currentViewId: string | null = null

  async connect(
    projectId: string,
    getToken: () => string | Promise<string>,
    handlers: CollaborationHandlers,
    initialViewId: string | null = null,
  ): Promise<boolean> {
    await this.disconnect()

    this.currentProjectId = projectId
    this.currentViewId = initialViewId
    handlers.onStatusChange('connecting')

    const tenantId = sessionStorage.getItem('ea_active_tenant_id')
    const connection = new HubConnectionBuilder()
      .withUrl(tenantId ? `/hubs/collaboration?tenantId=${encodeURIComponent(tenantId)}` : '/hubs/collaboration', {
        accessTokenFactory: () => getToken(),
      })
      .withAutomaticReconnect({
        nextRetryDelayInMilliseconds(retryContext) {
          if (
            !sessionStorage.getItem('ea_auth_token') &&
            !sessionStorage.getItem('ea_refresh_token')
          ) {
            return null
          }
          return RECONNECT_DELAYS_MS[retryContext.previousRetryCount] ?? null
        },
      })
      .configureLogging(LogLevel.Warning)
      .build()

    connection.on('PresenceUpdated', (users: PresenceUserDto[]) => {
      handlers.onPresenceUpdated(users)
    })
    connection.on('ModelRootCreated', (modelRoot: ModelRootDto) => {
      handlers.onModelRootCreated(modelRoot)
    })
    connection.on('ModelRootDeleted', (payload: EntityDeletedPayload) => {
      handlers.onModelRootDeleted(payload.id)
    })
    connection.on('PackageCreated', (pkg: PackageDto) => {
      handlers.onPackageCreated(pkg)
    })
    connection.on('PackageUpdated', (pkg: PackageDto) => {
      handlers.onPackageUpdated(pkg)
    })
    connection.on('PackageDeleted', (payload: EntityDeletedPayload) => {
      handlers.onPackageDeleted(payload.id)
    })
    connection.on('ElementCreated', (element: ModelElementDto) => {
      handlers.onElementCreated(element)
    })
    connection.on('ElementUpdated', (element: ModelElementDto) => {
      handlers.onElementUpdated(element)
    })
    connection.on('ElementDeleted', (payload: EntityDeletedPayload) => {
      handlers.onElementDeleted(payload.id)
    })
    connection.on('RelationshipCreated', (relationship: ModelRelationshipDto) => {
      handlers.onRelationshipCreated(relationship)
    })
    connection.on('RelationshipUpdated', (relationship: ModelRelationshipDto) => {
      handlers.onRelationshipUpdated(relationship)
    })
    connection.on('RelationshipDeleted', (payload: EntityDeletedPayload) => {
      handlers.onRelationshipDeleted(payload.id)
    })
    connection.on('ViewCreated', (view: DiagramViewDto) => {
      handlers.onViewCreated(view)
    })
    connection.on('ViewUpdated', (view: DiagramViewDto) => {
      handlers.onViewUpdated(view)
    })
    connection.on('ViewDeleted', (payload: EntityDeletedPayload) => {
      handlers.onViewDeleted(payload.id)
    })
    connection.on('ViewNodeAdded', (node: ViewNodeDto) => {
      handlers.onViewNodeAdded(node)
    })
    connection.on('ViewNodeMoved', (node: ViewNodeDto) => {
      handlers.onViewNodeMoved(node)
    })
    connection.on('ViewNodeRemoved', (payload: ViewItemRemovedPayload) => {
      handlers.onViewNodeRemoved({ viewId: payload.viewId, nodeId: payload.id })
    })
    connection.on('ViewEdgeAdded', (edge: ViewEdgeDto) => {
      handlers.onViewEdgeAdded(edge)
    })
    connection.on('ViewEdgeUpdated', (edge: ViewEdgeDto) => {
      handlers.onViewEdgeUpdated(edge)
    })
    connection.on('ViewEdgeRemoved', (payload: ViewItemRemovedPayload) => {
      handlers.onViewEdgeRemoved({ viewId: payload.viewId, edgeId: payload.id })
    })
    connection.on('ProjectUpdated', (project: ProjectUpdatedEventDto) => {
      handlers.onProjectUpdated?.(project)
    })
    connection.on('ProjectSharesUpdated', (evt: ProjectSharesUpdatedEventDto) => {
      handlers.onProjectSharesUpdated?.(evt)
    })
    connection.on('TreeReordered', (evt: TreeReorderedEventDto) => {
      handlers.onTreeReordered?.(evt)
    })
    connection.on('ViewpointsChanged', () => handlers.onViewpointsChanged?.())
    connection.on('CatalogChanged', () => handlers.onCatalogChanged?.())
    connection.on('ProjectImported', (payload: ProjectImportedPayload) => {
      handlers.onProjectImported(payload.projectId)
    })
    connection.on('AccessRevoked', (payload: { projectId: string }) => {
      handlers.onAccessRevoked?.(payload.projectId)
    })
    connection.on('ProjectAccessChanged', (evt: ProjectAccessChangedEventDto) => {
      handlers.onProjectAccessChanged?.(evt)
    })
    connection.on('MentionableUsersChanged', (payload: { projectId: string }) => {
      handlers.onMentionableUsersChanged?.(payload.projectId)
    })
    connection.on('CommentCreated', (comment: CommentDto) => {
      handlers.onCommentCreated?.(comment)
    })
    connection.on('CommentUpdated', (comment: CommentDto) => {
      handlers.onCommentUpdated?.(comment)
    })
    connection.on('CommentDeleted', (payload: EntityDeletedPayload) => {
      handlers.onCommentDeleted?.(payload.id)
    })
    connection.on('PortfolioConfigUpdated', (evt: PortfolioConfigUpdatedEventDto) => {
      handlers.onPortfolioConfigUpdated?.(evt)
    })
    connection.on('PortfolioAssessmentUpdated', (evt: PortfolioAssessmentUpdatedEventDto) => {
      handlers.onPortfolioAssessmentUpdated?.(evt)
    })
    connection.on('PortfolioTechnologyUpdated', (evt: PortfolioTechnologyUpdatedEventDto) => {
      handlers.onPortfolioTechnologyUpdated?.(evt)
    })
    connection.on('PortfolioElementReviewUpdated', (evt: PortfolioElementReviewUpdatedEventDto) => {
      handlers.onPortfolioElementReviewUpdated?.(evt)
    })
    connection.on('PortfolioCapabilityUpdated', (evt: PortfolioCapabilityUpdatedEventDto) => {
      handlers.onPortfolioCapabilityUpdated?.(evt)
    })
    connection.on('PortfolioDataUpdated', (evt: PortfolioDataUpdatedEventDto) => {
      handlers.onPortfolioDataUpdated?.(evt)
    })
    connection.on('SynchronizationPointUpdated', (dto: SynchronizationPointDto) => {
      handlers.onSynchronizationPointUpdated?.(dto)
    })
    connection.on('SynchronizationPointDeleted', (evt: SynchronizationPointDeletedEventDto) => {
      handlers.onSynchronizationPointDeleted?.(evt)
    })

    connection.onreconnecting(() => {
      if (this.connection === connection) {
        handlers.onStatusChange('reconnecting')
      }
    })

    connection.onreconnected(async () => {
      if (this.connection !== connection) return
      if (this.currentProjectId) {
        try {
          await connection.invoke('JoinProject', this.currentProjectId)
          if (this.currentViewId) {
            await connection.invoke('SetActiveView', this.currentProjectId, this.currentViewId)
          }
        } catch {
          // Room re-join failed: close connection so the disconnected state is accurate and can be retried cleanly.
          try {
            await connection.stop()
          } catch {
            // Ignore stop errors
          }
          return
        }
        if (this.connection !== connection) return
        handlers.onStatusChange('connected')
        // Role changes may have happened while disconnected: let the store re-read effective access.
        handlers.onReconnected?.(this.currentProjectId)
      } else {
        handlers.onStatusChange('connected')
      }
    })

    connection.onclose(() => {
      if (this.connection === connection) {
        handlers.onStatusChange('disconnected')
      }
    })

    this.connection = connection

    try {
      await connection.start()
      await connection.invoke('JoinProject', projectId)
      if (this.currentViewId) {
        await connection.invoke('SetActiveView', projectId, this.currentViewId)
      }
      if (this.connection === connection) {
        handlers.onStatusChange('connected')
      }
      return true
    } catch (err) {
      if (this.connection === connection) {
        this.connection = null
        handlers.onStatusChange('disconnected')
      }
      try {
        await connection.stop()
      } catch {
        // Ignore cleanup errors
      }
      console.error('SignalR connection failed:', err)
      return false
    }
  }

  async setActiveView(viewId: string | null): Promise<void> {
    this.currentViewId = viewId
    if (
      this.connection &&
      this.currentProjectId &&
      this.connection.state === HubConnectionState.Connected
    ) {
      try {
        await this.connection.invoke('SetActiveView', this.currentProjectId, viewId)
      } catch {
        // Ignore if connection is transitioning
      }
    }
  }

  async disconnect(): Promise<void> {
    const conn = this.connection
    const projId = this.currentProjectId
    this.connection = null
    this.currentProjectId = null
    this.currentViewId = null

    if (!conn) return

    try {
      if (projId && conn.state === HubConnectionState.Connected) {
        await conn.invoke('LeaveProject', projId)
      }
    } catch {
      // Ignore leave errors during teardown
    }

    try {
      await conn.stop()
    } catch {
      // Ignore stop errors
    }
  }
}

export const collaborationClient = new CollaborationClient()
