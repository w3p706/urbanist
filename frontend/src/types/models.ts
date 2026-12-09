import {
  ARCHIMATE_DEF_BY_TYPE,
  ARCHIMATE_ELEMENT_DEFS,
  ARCHIMATE_LAYER_META,
  getAllowedRelationshipTypes,
  isRelationshipAllowed,
  suggestBestRelationshipType,
  type ArchiMateAspect,
  type ArchiMateLayer,
  type ArchiMateShapeVariant,
} from '@/data/archimate32'
import type { ArchiMateConcept } from '@/data/archimate32Matrix'
import {
  UML_CATEGORY_META,
  UML_CATEGORY_ORDER,
  UML_DEF_BY_TYPE,
  UML_ELEMENT_DEFS,
  UML_MULTIPLICITY_RELATIONSHIPS,
  supportsUmlMultiplicity,
  type UmlCategory,
  type UmlConcept,
  type UmlElementDef,
  type UmlElementType,
  type UmlShapeVariant,
} from '@/data/uml251'
import {
  ALL_BPMN_LOOP_CHARACTERISTICS,
  BPMN_CATEGORY_META,
  BPMN_CATEGORY_ORDER,
  BPMN_DEF_BY_TYPE,
  BPMN_ELEMENT_DEFS,
  BPMN_EVENT_DEFINITION_LABELS,
  BPMN_LOOP_CHARACTERISTIC_LABELS,
  canContainBpmnChild,
  getAllowedBpmnEventDefinitions,
  isBpmnActivityType,
  isBpmnBoundaryHostType,
  isBpmnContainerType,
  isBpmnDataType,
  isBpmnEventType,
  isBpmnResizableType,
  isBpmnSubProcessType,
  type BpmnCategory,
  type BpmnConcept,
  type BpmnElementDef,
  type BpmnElementType,
  type BpmnEventDefinition,
  type BpmnLoopCharacteristic,
  type BpmnShapeVariant,
} from '@/data/bpmn20'

export type {
  ArchiMateAspect,
  ArchiMateLayer,
  ArchiMateShapeVariant,
  ArchiMateConcept,
  UmlCategory,
  UmlConcept,
  UmlElementDef,
  UmlElementType,
  UmlShapeVariant,
  BpmnCategory,
  BpmnConcept,
  BpmnElementDef,
  BpmnElementType,
  BpmnEventDefinition,
  BpmnLoopCharacteristic,
  BpmnShapeVariant,
}
export {
  ARCHIMATE_DEF_BY_TYPE,
  ARCHIMATE_ELEMENT_DEFS,
  ARCHIMATE_LAYER_META,
  UML_CATEGORY_META,
  UML_CATEGORY_ORDER,
  UML_DEF_BY_TYPE,
  UML_ELEMENT_DEFS,
  UML_MULTIPLICITY_RELATIONSHIPS,
  supportsUmlMultiplicity,
  ALL_BPMN_LOOP_CHARACTERISTICS,
  BPMN_CATEGORY_META,
  BPMN_CATEGORY_ORDER,
  BPMN_DEF_BY_TYPE,
  BPMN_ELEMENT_DEFS,
  BPMN_EVENT_DEFINITION_LABELS,
  BPMN_LOOP_CHARACTERISTIC_LABELS,
  canContainBpmnChild,
  getAllowedBpmnEventDefinitions,
  isBpmnActivityType,
  isBpmnBoundaryHostType,
  isBpmnContainerType,
  isBpmnDataType,
  isBpmnEventType,
  isBpmnResizableType,
  isBpmnSubProcessType,
  getAllowedRelationshipTypes,
  isRelationshipAllowed,
}

export type ModelNotation = 'ArchiMate' | 'UML' | 'BPMN' | 'Mixed'

export type ArchiMateElementType = `ArchiMate_${ArchiMateConcept}`
export type ElementType = ArchiMateElementType | UmlElementType | BpmnElementType

export type RelationshipType =
  // ArchiMate 3.2 (Composition, Aggregation, Realization, Association shared with UML)
  | 'Composition'
  | 'Aggregation'
  | 'Assignment'
  | 'Realization'
  | 'Serving'
  | 'Access'
  | 'Influence'
  | 'Association'
  | 'Triggering'
  | 'Flow'
  | 'Specialization'
  // UML 2.5.1 — Structural, Classifier & Dependency
  | 'Dependency'
  | 'Trace'
  | 'Generalization'
  | 'InterfaceRealization'
  | 'Usage'
  | 'Abstraction'
  | 'Substitution'
  | 'Connector'
  | 'CommunicationPath'
  | 'Deployment'
  | 'Manifestation'
  // UML 2.5.1 — Package & Profile
  | 'PackageImport'
  | 'PackageMerge'
  | 'ProfileApplication'
  | 'Extension'
  // UML 2.5.1 — Use Case
  | 'Include'
  | 'Extend'
  // UML 2.5.1 — Activity & State Machine
  | 'ControlFlow'
  | 'ObjectFlow'
  | 'Transition'
  // UML 2.5.1 — Interaction / Sequence / Communication
  | 'SyncMessage'
  | 'AsyncMessage'
  | 'ReplyMessage'
  | 'CreateMessage'
  | 'DestroyMessage'
  // UML 2.5.1 — Common / Annotation
  | 'Anchor'
  // BPMN 2.0.2 — Connecting Objects (Association shared)
  | 'SequenceFlow'
  | 'MessageFlow'
  | 'DataAssociation'

export type AccessType = 'Access' | 'Read' | 'Write' | 'ReadWrite'

export type ArchiMateViewType =
  | 'ArchiMateLayered'
  | 'ArchiMateApplication'
  | 'ArchiMateBusiness'
  | 'ArchiMateTechnology'
  | 'ArchiMateStrategy'
  | 'ArchiMateMotivation'
  | 'ArchiMateImplementationMigration'

export type UmlStructureViewType =
  | 'UmlClass'
  | 'UmlObject'
  | 'UmlComponent'
  | 'UmlCompositeStructure'
  | 'UmlDeployment'
  | 'UmlPackage'
  | 'UmlProfile'

export type UmlBehaviorViewType =
  | 'UmlUseCase'
  | 'UmlActivity'
  | 'UmlStateMachine'
  | 'UmlSequence'
  | 'UmlCommunication'
  | 'UmlInteractionOverview'
  | 'UmlTiming'

export type UmlViewType = UmlStructureViewType | UmlBehaviorViewType
export type BpmnViewType = 'BpmnProcess' | 'BpmnCollaboration'
export type ViewType = ArchiMateViewType | UmlViewType | BpmnViewType

export type TeamRole = 'Editor' | 'Commenter' | 'Viewer'

export const TEAM_ROLE_LABELS: Record<TeamRole, string> = {
  Editor: 'Bearbeiten',
  Commenter: 'Kommentieren',
  Viewer: 'Lesen',
}

export interface UserTeamMembershipDto {
  teamId: string
  teamName: string
  role: TeamRole
}

export interface UserDto {
  id: string
  email: string
  displayName: string
  isSuperAdmin: boolean
  memberships: UserTeamMembershipDto[]
  /** Audience the AI writes for (personal preference, applies to all chats and the dashboard briefing). */
  aiAudience: AiAudience
}

export type AiAudience = 'Executive' | 'Business' | 'EnterpriseArchitect' | 'SolutionArchitect' | 'ProjectManager'

export const DEFAULT_AI_AUDIENCE: AiAudience = 'EnterpriseArchitect'

export const AI_AUDIENCE_OPTIONS: ReadonlyArray<{ key: AiAudience; label: string; description: string }> = [
  { key: 'Executive', label: 'Geschäftsleitung', description: 'Kurz, Nutzen, Risiken und Entscheidungen' },
  { key: 'Business', label: 'Fachbereich', description: 'Fähigkeiten und Abläufe, wenig Fachjargon' },
  { key: 'EnterpriseArchitect', label: 'Enterprise-Architektur', description: 'Volle Fachsprache und Modellqualität' },
  { key: 'SolutionArchitect', label: 'Lösungsarchitektur und Technik', description: 'Schnittstellen, Technologie, Abhängigkeiten' },
  { key: 'ProjectManager', label: 'Projektleitung', description: 'Nächste Schritte, Abhängigkeiten, offene Punkte' },
]

export interface AuthResponse {
  token: string
  user: UserDto
  refreshToken?: string | null
}

export interface InvitationPreviewDto {
  email: string
  teamId: string
  teamName: string
  role: TeamRole
  expiresAt: string
  userAlreadyExists: boolean
}

export interface ResetPasswordPreviewDto {
  email: string
  displayName: string
  expiresAt: string
}

export interface AdminTeamDto {
  id: string
  name: string
  description: string
  createdAt: string
  memberCount: number
  projectCount: number
  pendingInvitationCount: number
}

export interface AdminTeamMemberDto {
  teamId: string
  userId: string
  email: string
  displayName: string
  isActive: boolean
  role: TeamRole
  createdAt: string
}

export interface AdminTenantSummaryDto {
  id: string
  name: string
  isActive: boolean
  teamCount: number
  memberCount: number
  workspaceCount: number
  adminCount: number
}

export interface TenantMemberDto {
  id: string
  displayName: string
  email: string
  isTenantAdmin: boolean
  isActive?: boolean
}

export interface AdminUserTenantDto {
  tenantId: string
  tenantName: string
  isTenantAdmin: boolean
}

export interface AdminUserTeamMembershipDto {
  teamId: string
  teamName: string
  role: TeamRole
  tenantId: string
  tenantName: string
}

export type TenantAdminTab = 'teams' | 'members' | 'settings' | 'viewpoints'
export type PlatformAdminSection = 'tenants' | 'users' | 'ai' | 'mcp'

export interface AdminUserDto {
  id: string
  email: string
  displayName: string
  isSuperAdmin: boolean
  isActive: boolean
  createdAt: string
  memberships: UserTeamMembershipDto[]
  tenants?: AdminUserTenantDto[]
  teamMemberships?: AdminUserTeamMembershipDto[]
}

export interface AdminInvitationDto {
  id: string
  teamId: string
  teamName: string
  email: string
  role: TeamRole
  expiresAt: string
  acceptedAt: string | null
  revokedAt: string | null
  createdAt: string
  status: 'Pending' | 'Accepted' | 'Revoked' | 'Expired'
}

export type AiProviderId = 'OpenAI' | 'Anthropic' | 'Gemini'

export interface DiscoveredAiModelDto {
  modelId: string
  displayName: string
  supportsThinking: boolean
}

export interface AdminAiEnabledModelDto {
  id: string
  provider: string
  modelId: string
  displayName: string
  supportsThinking: boolean
  isDefault: boolean
  sortOrder: number
}

export interface AdminAiProviderConfigDto {
  provider: AiProviderId
  displayName: string
  hasApiKey: boolean
  apiKeyHint: string
  isEnabled: boolean
  updatedAt: string | null
  availableModels: DiscoveredAiModelDto[]
  enabledModels: AdminAiEnabledModelDto[]
}

export type ViewStatus = 'Draft' | 'InReview' | 'Approved' | 'Deprecated'

export const VIEW_STATUS_LABELS: Record<ViewStatus, string> = {
  Draft: 'Entwurf',
  InReview: 'In Prüfung',
  Approved: 'Freigegeben',
  Deprecated: 'Veraltet',
}

export const ALL_VIEW_STATUSES: ViewStatus[] = ['Draft', 'InReview', 'Approved', 'Deprecated']

export interface ProjectTeamShareDto {
  teamId: string
  teamName: string
  role: TeamRole
  createdAt: string
}

export interface ProjectTeamOptionDto {
  id: string
  name: string
}

export interface ProjectSharesResponseDto {
  projectId: string
  ownerTeamId: string
  ownerTeamName: string
  shares: ProjectTeamShareDto[]
}

export interface ProjectSharesUpdatedEventDto {
  projectId: string
  shares: ProjectTeamShareDto[]
  participatingTeams: ProjectTeamOptionDto[]
}

export interface ProjectSummaryDto {
  id: string
  teamId: string
  teamName: string
  currentUserRole: TeamRole
  name: string
  description: string
  createdAt: string
  createdByUserId: string
  isEmpty: boolean
  elementCount: number
  viewCount: number
  defaultViewId?: string | null
  canManageProject?: boolean
  editableTeamIds?: string[]
  sharedTeamCount?: number
}

export interface ProjectUpdatedEventDto {
  id: string
  name: string
  description: string
  defaultViewId: string | null
}

export interface ModelRootDto {
  id: string
  projectId: string
  name: string
  notation: ModelNotation
  sortOrder: number
}

export interface PackageDto {
  id: string
  projectId: string
  modelRootId: string
  parentPackageId: string | null
  name: string
  description: string
  sortOrder: number
  ownerTeamId?: string | null
}

export interface ElementTagDto {
  key: string
  value: string
}

export const publicStandardLabels = {
  Approved: 'Zugelassener Standard',
  Evaluating: 'In Evaluierung',
  PhasingOut: 'Wird abgelöst',
}
export const publicStrategyLabels = {
  Recommended: 'Für neue Vorhaben empfohlen',
  ExistingUse: 'Für bestehende Nutzung vorgesehen',
  ReplacementPlanned: 'Ablösung geplant',
}
export interface PublicPortfolio {
  owner?: string | null
  standardStatus?: keyof typeof publicStandardLabels | null
  strategicRecommendation?: keyof typeof publicStrategyLabels | null
  capabilityDomainRole?: CapabilityDomainRole | null
  capabilityDifferentiation?: CapabilityDifferentiation | null
  capabilityStrategicImportance?: number | null
  dataClassification?: DataClassification | null
  dataContainsPersonalData?: boolean | null
  dataGranularity?: DataGranularity | null
}

export interface ModelElementDto {
  catalogReference?: PublicPortfolio & { entryId: string; publisher: string; version: number; deprecated: boolean } | null
  id: string
  projectId: string
  packageId: string
  elementType: ElementType
  title: string
  alias: string
  description: string
  notes?: string
  externalUrl?: string | null
  tags: ElementTagDto[]
  updatedAt: string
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
  sortOrder?: number
  vendorSupportEndDate?: string | null
  technologyStandardStatus?: TechnologyStandardStatus | null
  /** Annual operating cost of a technology element (Node, System Software, Technology Service). */
  technologyAnnualCost?: number | null
  lastReviewedAt?: string | null
  lastReviewedByDisplayName?: string | null
  ownerUserId?: string | null
  ownerDisplayName?: string | null
  /** Only present on Business Objects and Data Objects. */
  dataGovernance?: DataGovernance | null
}

export interface ModelRelationshipDto {
  id: string
  projectId: string
  sourceElementId: string | null
  sourceRelationshipId?: string | null
  targetElementId: string | null
  targetRelationshipId?: string | null
  relationshipType: RelationshipType
  name: string
  description: string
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
  /** Explicit CRUD flags of an Access relationship (canonical subset of "CRUD"); empty = derived from `accessType`. */
  crudFlags?: string | null
  /** Marks an Access relationship as the leading source (system of record) of the data object. */
  isSystemOfRecord?: boolean
  /** Optional Business/Data Objects explicitly exchanged over a Flow relationship. */
  exchangedObjectIds?: string[]
}

export interface ViewNodeDto {
  id: string
  viewId: string
  elementId: string
  parentNodeId?: string | null
  x: number
  y: number
  width: number
  height: number
}

export type EdgeHandleId = 'top' | 'right' | 'bottom' | 'left'

export interface EdgeWaypointDto {
  x: number
  y: number
}

export interface ViewEdgeDto {
  id: string
  viewId: string
  relationshipId: string
  sourceNodeId: string | null
  sourceEdgeId?: string | null
  targetNodeId: string | null
  targetEdgeId?: string | null
  sourceHandle?: EdgeHandleId | null
  targetHandle?: EdgeHandleId | null
  waypoints?: EdgeWaypointDto[]
}

export interface ViewpointDto {
  id: string
  name: string
  stakeholders: string
  concerns: string
  description: string
  elementTypes: ElementType[]
  relationshipTypes: RelationshipType[]
  isBuiltIn: boolean
  category: string
  section?: string | null
  scope?: string | null
  purposes?: string[] | null
  contents?: string[] | null
  suggestedViewType?: ViewType | null
  viewCount?: number | null
  workspaceCount?: number | null
}

export type SaveViewpoint = Pick<ViewpointDto,
  'name' | 'stakeholders' | 'concerns' | 'description' | 'elementTypes' | 'relationshipTypes' | 'purposes' | 'contents'>

export interface DiagramViewDto {
  viewpointId?: string | null
  id: string
  projectId: string
  packageId: string
  shortCode: string
  name: string
  viewType: ViewType
  description: string
  nodes: ViewNodeDto[]
  edges: ViewEdgeDto[]
  sortOrder?: number
  status?: ViewStatus
  isLocked?: boolean
  updatedAt?: string | null
  updatedByUserId?: string | null
  updatedByDisplayName?: string | null
  ownerUserId?: string | null
  ownerDisplayName?: string | null
}

export type TreeItemType = 'ModelRoot' | 'Package' | 'View' | 'Element'

export interface TreeReorderedEventDto {
  projectId: string
  itemType: TreeItemType
  targetPackageId: string | null
  targetModelRootId: string | null
  orderedIds: string[]
}

export interface ResolvedViewLinkDto {
  tenantId: string
  projectId: string
  viewId: string
  shortCode: string
  viewName: string
  projectName: string
}

export type CommentTargetType = 'View' | 'Element' | 'Relationship'

export interface CommentDto {
  id: string
  projectId: string
  targetType: CommentTargetType
  targetId: string
  parentCommentId: string | null
  authorUserId: string
  authorDisplayName: string
  authorEmail: string
  body: string
  isResolved: boolean
  resolvedAt: string | null
  resolvedByUserId: string | null
  resolvedByDisplayName: string | null
  createdAt: string
  updatedAt: string | null
}

export interface MentionableUserDto {
  id: string
  displayName: string
  email: string
  role: TeamRole
}

export interface ProjectWorkspaceDto {
  viewpoints?: ViewpointDto[]
  tenantId?: string
  canManageViewpoints?: boolean
  project: ProjectSummaryDto
  modelRoots: ModelRootDto[]
  packages: PackageDto[]
  elements: ModelElementDto[]
  relationships: ModelRelationshipDto[]
  views: DiagramViewDto[]
  comments?: CommentDto[]
  mentionableUsers?: MentionableUserDto[]
  teamShares?: ProjectTeamShareDto[]
  participatingTeams?: ProjectTeamOptionDto[]
  /** Only delivered to Editors (data minimisation for Viewers/Commenters). */
  assignableOwners?: AssignableOwnerDto[]
  synchronizationPoints?: SynchronizationPointDto[]
}

/** Effective permissions + role-gated data, reloaded after a live role change or SignalR reconnect. */
export interface ProjectAccessSnapshotDto {
  projectId: string
  currentUserRole: TeamRole
  canManageProject: boolean
  editableTeamIds: string[]
  /** Empty for Viewers. */
  comments: CommentDto[]
  /** Empty for Viewers. */
  mentionableUsers: MentionableUserDto[]
  /** Empty for non-Editors. */
  assignableOwners: AssignableOwnerDto[]
}

export interface ProjectAccessChangedEventDto {
  projectId: string
  role: TeamRole
}

export interface AssignableOwnerDto {
  userId: string
  displayName: string
  email: string
  role: TeamRole
}

export interface ImportErrorDto {
  jsonPath: string
  entityId: string | null
  message: string
}

export interface ImportResultDto {
  modelRootsImported: number
  packagesImported: number
  elementsImported: number
  relationshipsImported: number
  viewsImported: number
  nodesImported: number
  edgesImported: number
  warnings?: string[] | null
}

export type ViewImportElementMatchMode = 'reuseById' | 'alwaysCreateNew'

export interface ViewImportResultDto {
  viewId: string
  viewName: string
  elementsReused: number
  elementsCreated: number
  relationshipsReused: number
  relationshipsCreated: number
  nodesImported: number
  edgesImported: number
  warnings: string[]
}

export interface CreateProjectFromImportResultDto {
  project: ProjectSummaryDto
  importResult: ImportResultDto
}

export type TenantMissingUsersPolicy = 'fail' | 'createDisabled'

export interface TenantImportResultDto {
  id: string
  name: string
  teamsImported: number
  membersImported: number
  disabledUsersCreated: number
  disabledUserEmails: string[]
  workspacesImported: number
  catalogEntriesImported: number
  catalogReferencesRestored: number
  warnings: string[]
}

export type ArchiMateImportMode = 'empty' | 'merge'
export type ArchiMateConflictPolicy = 'keep' | 'update'
export type TenantArchiMateWorkspaceMode = 'split' | 'single'

export interface ImportWarningDto {
  code: string
  xPath: string | null
  externalId: string | null
  message: string
}

export interface ArchiMateImportResultDto {
  modelRootsImported: number
  packagesImported: number
  elementsImported: number
  relationshipsImported: number
  viewsImported: number
  nodesImported: number
  edgesImported: number
  packagesReused: number
  elementsMatched: number
  elementsUpdated: number
  relationshipsMatched: number
  viewsUpdated: number
  skippedElements: number
  skippedRelationships: number
  skippedViews: number
  skippedNodes: number
  skippedEdges: number
  dryRun: boolean
  warnings: ImportWarningDto[]
}

export interface TenantImportedWorkspaceDto {
  projectId: string
  name: string
  result: ArchiMateImportResultDto
}

export interface TenantArchiMateImportResultDto {
  dryRun: boolean
  tenantId: string
  teamId: string
  workspaceMode: TenantArchiMateWorkspaceMode | string
  workspacesCreated: TenantImportedWorkspaceDto[]
  warnings: ImportWarningDto[]
}

// ---------------------------------------------------------------------------
// Inbox (global bar): notifications are events, tasks are computed states
// ---------------------------------------------------------------------------

export type InboxItemKind = 'notification' | 'task'
export type InboxItemType = 'Mention' | 'ThreadReply' | 'AcceptanceCriterion' | 'OverdueReviews'

export interface InboxItemDto {
  /** GUID for notifications, synthetic key (`task-criterion:…` / `task-reviews:…`) for tasks. */
  id: string
  kind: InboxItemKind
  type: InboxItemType
  tenantId: string
  projectId: string
  projectName: string
  targetType: CommentTargetType | null
  targetId: string | null
  targetLabel: string | null
  actorUserId: string | null
  actorDisplayName: string | null
  /** Plain text (Markdown already stripped on the server) – never bind with v-html. */
  excerpt: string | null
  /** ISO date (yyyy-MM-dd) for acceptance criteria. */
  dueDate: string | null
  count: number | null
  createdAt: string
  isRead: boolean
}

export interface InboxTenantSummaryDto {
  tenantId: string
  tenantName: string
  unreadNotifications: number
  openTasks: number
}

export interface InboxSummaryDto {
  tenants: InboxTenantSummaryDto[]
}

export interface InboxPageDto {
  items: InboxItemDto[]
  nextCursor: string | null
}

export interface InboxItemsReadEventDto {
  ids: string[] | null
  tenantId: string | null
  all: boolean
}

export interface PresenceUserDto {
  userId: string
  displayName: string
  email: string
  viewId: string | null
}

export interface CreateRelationshipResponse {
  relationship: ModelRelationshipDto
  viewEdge: ViewEdgeDto | null
}

export interface CreateElementAndNodeResponse {
  element: ModelElementDto
  node: ViewNodeDto
}

export interface PlaceNodeResponse {
  node: ViewNodeDto
  addedEdges: ViewEdgeDto[]
}

export interface ElementTypeMeta {
  type: ElementType
  label: string
  shortLabel: string
  notation: 'ArchiMate' | 'UML' | 'BPMN'
  stereotype: string
  layer?: ArchiMateLayer
  aspect?: ArchiMateAspect
  shape?: ArchiMateShapeVariant
  umlCategory?: UmlCategory
  umlShape?: UmlShapeVariant
  bpmnCategory?: BpmnCategory
  bpmnShape?: BpmnShapeVariant
  isContainer?: boolean
  isResizable?: boolean
  supportsAttributes?: boolean
  attributesLabel?: string
  supportsOperations?: boolean
  operationsLabel?: string
  frameKeyword?: string
  defaultWidth: number
  defaultHeight: number
}

const BPMN_TYPE_META = Object.fromEntries(
  BPMN_ELEMENT_DEFS.map((d) => [
    d.type,
    {
      type: d.type,
      label: d.label,
      shortLabel: d.shortLabel,
      notation: 'BPMN' as const,
      stereotype: d.shortLabel,
      bpmnCategory: d.category,
      bpmnShape: d.shape,
      isContainer: d.isContainer,
      isResizable: d.isResizable,
      defaultWidth: d.defaultWidth,
      defaultHeight: d.defaultHeight,
    },
  ]),
) as Record<BpmnElementType, ElementTypeMeta>

const UML_TYPE_META = Object.fromEntries(
  UML_ELEMENT_DEFS.map((d) => [
    d.type,
    {
      type: d.type,
      label: d.label,
      shortLabel: d.shortLabel,
      notation: 'UML' as const,
      stereotype: d.defaultStereotype,
      umlCategory: d.category,
      umlShape: d.shape,
      supportsAttributes: d.supportsAttributes,
      attributesLabel: d.attributesLabel,
      supportsOperations: d.supportsOperations,
      operationsLabel: d.operationsLabel,
      frameKeyword: d.frameKeyword,
      defaultWidth: d.defaultWidth,
      defaultHeight: d.defaultHeight,
    },
  ]),
) as Record<UmlElementType, ElementTypeMeta>

const ARCHIMATE_TYPE_META = Object.fromEntries(
  ARCHIMATE_ELEMENT_DEFS.map((d) => [
    d.type,
    {
      type: d.type,
      label: d.label,
      shortLabel: d.shortLabel,
      notation: 'ArchiMate' as const,
      stereotype: d.shortLabel,
      layer: d.layer,
      aspect: d.aspect,
      shape: d.shape,
      defaultWidth: d.defaultWidth,
      defaultHeight: d.defaultHeight,
    },
  ]),
) as Record<ArchiMateElementType, ElementTypeMeta>

export const ELEMENT_TYPE_META: Record<ElementType, ElementTypeMeta> = {
  ...ARCHIMATE_TYPE_META,
  ...UML_TYPE_META,
  ...BPMN_TYPE_META,
}

export function getElementDisplayName(element: Pick<ModelElementDto, 'title' | 'elementType'>): string {
  return element.title || ELEMENT_TYPE_META[element.elementType].shortLabel
}

export const ARCHIMATE_ELEMENT_TYPES: ArchiMateElementType[] = ARCHIMATE_ELEMENT_DEFS.map(
  (d) => d.type,
)

export const UML_ELEMENT_TYPES: UmlElementType[] = UML_ELEMENT_DEFS.map((d) => d.type)

export const BPMN_ELEMENT_TYPES: BpmnElementType[] = BPMN_ELEMENT_DEFS.map((d) => d.type)

export const ALL_ELEMENT_TYPES: ElementType[] = [
  ...ARCHIMATE_ELEMENT_TYPES,
  ...UML_ELEMENT_TYPES,
  ...BPMN_ELEMENT_TYPES,
]

export const ARCHIMATE_VIEW_TYPES: ArchiMateViewType[] = [
  'ArchiMateLayered',
  'ArchiMateApplication',
  'ArchiMateBusiness',
  'ArchiMateTechnology',
  'ArchiMateStrategy',
  'ArchiMateMotivation',
  'ArchiMateImplementationMigration',
]

export const UML_STRUCTURE_VIEW_TYPES: UmlStructureViewType[] = [
  'UmlClass',
  'UmlObject',
  'UmlComponent',
  'UmlCompositeStructure',
  'UmlDeployment',
  'UmlPackage',
  'UmlProfile',
]

export const UML_BEHAVIOR_VIEW_TYPES: UmlBehaviorViewType[] = [
  'UmlUseCase',
  'UmlActivity',
  'UmlStateMachine',
  'UmlSequence',
  'UmlCommunication',
  'UmlInteractionOverview',
  'UmlTiming',
]

export const BPMN_VIEW_TYPES: BpmnViewType[] = ['BpmnProcess', 'BpmnCollaboration']

export const VIEW_TYPE_LABELS: Record<ViewType, string> = {
  // ArchiMate 3.2 diagram types (7)
  ArchiMateLayered: 'ArchiMate-Schichtensicht (Alle Layer)',
  ArchiMateApplication: 'ArchiMate-Applikationssicht',
  ArchiMateBusiness: 'ArchiMate-Geschäftssicht',
  ArchiMateTechnology: 'ArchiMate-Technologiesicht',
  ArchiMateStrategy: 'ArchiMate-Strategiesicht',
  ArchiMateMotivation: 'ArchiMate-Motivationssicht',
  ArchiMateImplementationMigration: 'ArchiMate-Implementierung & Migration',
  // UML 2.5.1 Structure Diagrams (7)
  UmlClass: 'UML-Klassendiagramm',
  UmlObject: 'UML-Objektdiagramm',
  UmlComponent: 'UML-Komponentendiagramm',
  UmlCompositeStructure: 'UML-Kompositionsstrukturdiagramm',
  UmlDeployment: 'UML-Verteilungsdiagramm (Deployment)',
  UmlPackage: 'UML-Paketdiagramm',
  UmlProfile: 'UML-Profildiagramm',
  // UML 2.5.1 Behavior Diagrams (7)
  UmlUseCase: 'UML-Anwendungsfalldiagramm (Use Case)',
  UmlActivity: 'UML-Aktivitätsdiagramm',
  UmlStateMachine: 'UML-Zustandsdiagramm (State Machine)',
  UmlSequence: 'UML-Sequenzdiagramm',
  UmlCommunication: 'UML-Kommunikationsdiagramm',
  UmlInteractionOverview: 'UML-Interaktionsübersichtsdiagramm',
  UmlTiming: 'UML-Timing-Diagramm',
  // BPMN 2.0.2 Diagrams (2)
  BpmnProcess: 'BPMN-Prozessdiagramm (Orchestration)',
  BpmnCollaboration: 'BPMN-Kollaborationsdiagramm (Pools & Lanes)',
}

export const ALL_VIEW_TYPES: ViewType[] = [
  ...ARCHIMATE_VIEW_TYPES,
  ...UML_STRUCTURE_VIEW_TYPES,
  ...UML_BEHAVIOR_VIEW_TYPES,
  ...BPMN_VIEW_TYPES,
]

export function isArchiMateViewType(viewType: ViewType): boolean {
  return viewType.startsWith('ArchiMate')
}

export function isUmlViewType(viewType: ViewType): boolean {
  return viewType.startsWith('Uml')
}

export function isBpmnViewType(viewType: ViewType): boolean {
  return viewType.startsWith('Bpmn')
}

export function getViewBadgeClass(viewType: ViewType): string {
  if (isBpmnViewType(viewType)) return 'badge-bpmn'
  if (isUmlViewType(viewType)) return 'badge-uml'
  return 'badge-archi'
}

export const MODEL_NOTATION_LABELS: Record<ModelNotation, string> = {
  ArchiMate: 'ArchiMate',
  UML: 'UML',
  BPMN: 'BPMN',
  Mixed: 'Gemischt (ArchiMate, UML & BPMN)',
}

export const EDGE_HANDLE_LABELS: Record<EdgeHandleId, string> = {
  top: 'Oben',
  right: 'Rechts',
  bottom: 'Unten',
  left: 'Links',
}

export const ALL_EDGE_HANDLES: EdgeHandleId[] = ['top', 'right', 'bottom', 'left']

export const ACCESS_TYPE_LABELS: Record<AccessType, string> = {
  Access: 'Unspezifiziert (Access)',
  Read: 'Lesen (Read ←)',
  Write: 'Schreiben (Write →)',
  ReadWrite: 'Lesen & Schreiben (↔)',
}

export const ALL_ACCESS_TYPES: AccessType[] = ['Access', 'Read', 'Write', 'ReadWrite']

export type RelationshipLineStyle = 'solid' | 'dashed' | 'dotted'

export interface RelationshipTypeMeta {
  label: string
  category: 'Structural' | 'Dependency' | 'Dynamic' | 'Other' | 'UML' | 'BPMN'
  lineStyle: RelationshipLineStyle
  dashed: boolean
  color: string
  isArchiMate: boolean
  defaultStereotype?: string
}

export const RELATIONSHIP_TYPE_META: Record<RelationshipType, RelationshipTypeMeta> = {
  // ArchiMate 3.2 & Shared
  Composition: {
    label: 'Composition (Komposition)',
    category: 'Structural',
    lineStyle: 'solid',
    dashed: false,
    color: '#1e293b',
    isArchiMate: true,
  },
  Aggregation: {
    label: 'Aggregation',
    category: 'Structural',
    lineStyle: 'solid',
    dashed: false,
    color: '#334155',
    isArchiMate: true,
  },
  Assignment: {
    label: 'Assignment (Zuordnung)',
    category: 'Structural',
    lineStyle: 'solid',
    dashed: false,
    color: '#0f172a',
    isArchiMate: true,
  },
  Realization: {
    label: 'Realization (Realisierung)',
    category: 'Structural',
    lineStyle: 'dashed',
    dashed: true,
    color: '#1e293b',
    isArchiMate: true,
  },
  Serving: {
    label: 'Serving (Dienstleistung)',
    category: 'Dependency',
    lineStyle: 'solid',
    dashed: false,
    color: '#0369a1',
    isArchiMate: true,
  },
  Access: {
    label: 'Access (Zugriff)',
    category: 'Dependency',
    lineStyle: 'dotted',
    dashed: true,
    color: '#0f766e',
    isArchiMate: true,
  },
  Influence: {
    label: 'Influence (Einfluss)',
    category: 'Dependency',
    lineStyle: 'dashed',
    dashed: true,
    color: '#6d28d9',
    isArchiMate: true,
  },
  Association: {
    label: 'Association (Assoziation)',
    category: 'Dependency',
    lineStyle: 'solid',
    dashed: false,
    color: '#475569',
    isArchiMate: true,
  },
  Triggering: {
    label: 'Triggering (Auslösung)',
    category: 'Dynamic',
    lineStyle: 'solid',
    dashed: false,
    color: '#b45309',
    isArchiMate: true,
  },
  Flow: {
    label: 'Flow (Daten-/Fluss)',
    category: 'Dynamic',
    lineStyle: 'dashed',
    dashed: true,
    color: '#0e7490',
    isArchiMate: true,
  },
  Specialization: {
    label: 'Specialization (Spezialisierung)',
    category: 'Other',
    lineStyle: 'solid',
    dashed: false,
    color: '#334155',
    isArchiMate: true,
  },

  // UML 2.5.1 — Structural, Classifier & Dependency
  Generalization: {
    label: 'Generalization (Vererbung)',
    category: 'UML',
    lineStyle: 'solid',
    dashed: false,
    color: '#312e81',
    isArchiMate: false,
  },
  InterfaceRealization: {
    label: 'Interface Realization (Schnittstellen-Realisierung)',
    category: 'UML',
    lineStyle: 'dashed',
    dashed: true,
    color: '#4338ca',
    isArchiMate: false,
  },
  Dependency: {
    label: 'Dependency (Abhängigkeit)',
    category: 'UML',
    lineStyle: 'dashed',
    dashed: true,
    color: '#4f46e5',
    isArchiMate: false,
  },
  Usage: {
    label: 'Usage («use»)',
    category: 'UML',
    lineStyle: 'dashed',
    dashed: true,
    color: '#4f46e5',
    isArchiMate: false,
    defaultStereotype: '«use»',
  },
  Abstraction: {
    label: 'Abstraction (Abstraktion)',
    category: 'UML',
    lineStyle: 'dashed',
    dashed: true,
    color: '#6366f1',
    isArchiMate: false,
    defaultStereotype: '«abstraction»',
  },
  Substitution: {
    label: 'Substitution («substitute»)',
    category: 'UML',
    lineStyle: 'dashed',
    dashed: true,
    color: '#6366f1',
    isArchiMate: false,
    defaultStereotype: '«substitute»',
  },
  Trace: {
    label: 'Trace («trace»)',
    category: 'UML',
    lineStyle: 'dashed',
    dashed: true,
    color: '#9333ea',
    isArchiMate: false,
    defaultStereotype: '«trace»',
  },
  Connector: {
    label: 'Connector (Kompositions-Verbinder)',
    category: 'UML',
    lineStyle: 'solid',
    dashed: false,
    color: '#7c3aed',
    isArchiMate: false,
  },
  CommunicationPath: {
    label: 'Communication Path (Kommunikationspfad)',
    category: 'UML',
    lineStyle: 'solid',
    dashed: false,
    color: '#0d9488',
    isArchiMate: false,
  },
  Deployment: {
    label: 'Deployment («deploy»)',
    category: 'UML',
    lineStyle: 'dashed',
    dashed: true,
    color: '#0f766e',
    isArchiMate: false,
    defaultStereotype: '«deploy»',
  },
  Manifestation: {
    label: 'Manifestation («manifest»)',
    category: 'UML',
    lineStyle: 'dashed',
    dashed: true,
    color: '#0d9488',
    isArchiMate: false,
    defaultStereotype: '«manifest»',
  },

  // UML 2.5.1 — Package & Profile
  PackageImport: {
    label: 'Package Import («import»)',
    category: 'UML',
    lineStyle: 'dashed',
    dashed: true,
    color: '#d97706',
    isArchiMate: false,
    defaultStereotype: '«import»',
  },
  PackageMerge: {
    label: 'Package Merge («merge»)',
    category: 'UML',
    lineStyle: 'dashed',
    dashed: true,
    color: '#b45309',
    isArchiMate: false,
    defaultStereotype: '«merge»',
  },
  ProfileApplication: {
    label: 'Profile Application («apply»)',
    category: 'UML',
    lineStyle: 'dashed',
    dashed: true,
    color: '#d97706',
    isArchiMate: false,
    defaultStereotype: '«apply»',
  },
  Extension: {
    label: 'Extension (Metaklassen-Erweiterung)',
    category: 'UML',
    lineStyle: 'solid',
    dashed: false,
    color: '#b45309',
    isArchiMate: false,
  },

  // UML 2.5.1 — Use Case
  Include: {
    label: 'Include («include»)',
    category: 'UML',
    lineStyle: 'dashed',
    dashed: true,
    color: '#0284c7',
    isArchiMate: false,
    defaultStereotype: '«include»',
  },
  Extend: {
    label: 'Extend («extend»)',
    category: 'UML',
    lineStyle: 'dashed',
    dashed: true,
    color: '#0369a1',
    isArchiMate: false,
    defaultStereotype: '«extend»',
  },

  // UML 2.5.1 — Activity & State Machine
  ControlFlow: {
    label: 'Control Flow (Kontrollfluss)',
    category: 'UML',
    lineStyle: 'solid',
    dashed: false,
    color: '#16a34a',
    isArchiMate: false,
  },
  ObjectFlow: {
    label: 'Object Flow (Objektfluss)',
    category: 'UML',
    lineStyle: 'solid',
    dashed: false,
    color: '#15803d',
    isArchiMate: false,
  },
  Transition: {
    label: 'Transition (Zustandsübergang)',
    category: 'UML',
    lineStyle: 'solid',
    dashed: false,
    color: '#ea580c',
    isArchiMate: false,
  },

  // UML 2.5.1 — Interaction / Sequence / Communication
  SyncMessage: {
    label: 'Synchronous Message (Synchroner Aufruf)',
    category: 'UML',
    lineStyle: 'solid',
    dashed: false,
    color: '#be185d',
    isArchiMate: false,
  },
  AsyncMessage: {
    label: 'Asynchronous Message (Asynchrone Nachricht)',
    category: 'UML',
    lineStyle: 'solid',
    dashed: false,
    color: '#db2777',
    isArchiMate: false,
  },
  ReplyMessage: {
    label: 'Reply Message (Antwort)',
    category: 'UML',
    lineStyle: 'dashed',
    dashed: true,
    color: '#9d174d',
    isArchiMate: false,
  },
  CreateMessage: {
    label: 'Create Message («create»)',
    category: 'UML',
    lineStyle: 'dashed',
    dashed: true,
    color: '#be185d',
    isArchiMate: false,
    defaultStereotype: '«create»',
  },
  DestroyMessage: {
    label: 'Destroy Message («destroy»)',
    category: 'UML',
    lineStyle: 'solid',
    dashed: false,
    color: '#dc2626',
    isArchiMate: false,
    defaultStereotype: '«destroy»',
  },

  // UML 2.5.1 — Common / Annotation
  Anchor: {
    label: 'Anchor (Notiz-Verbindung)',
    category: 'UML',
    lineStyle: 'dashed',
    dashed: true,
    color: '#a16207',
    isArchiMate: false,
  },

  // BPMN 2.0.2 — Connecting Objects
  SequenceFlow: {
    label: 'Sequence Flow (Sequenzfluss)',
    category: 'BPMN',
    lineStyle: 'solid',
    dashed: false,
    color: '#1e293b',
    isArchiMate: false,
  },
  MessageFlow: {
    label: 'Message Flow (Nachrichtenfluss)',
    category: 'BPMN',
    lineStyle: 'dashed',
    dashed: true,
    color: '#0369a1',
    isArchiMate: false,
  },
  DataAssociation: {
    label: 'Data Association (Datenassoziation)',
    category: 'BPMN',
    lineStyle: 'dotted',
    dashed: true,
    color: '#0f766e',
    isArchiMate: false,
  },
}

export const ALL_RELATIONSHIP_TYPES: RelationshipType[] = [
  'Composition',
  'Aggregation',
  'Assignment',
  'Realization',
  'Serving',
  'Access',
  'Influence',
  'Triggering',
  'Flow',
  'Specialization',
  'Association',
  'Generalization',
  'InterfaceRealization',
  'Dependency',
  'Usage',
  'Abstraction',
  'Substitution',
  'Trace',
  'Connector',
  'CommunicationPath',
  'Deployment',
  'Manifestation',
  'PackageImport',
  'PackageMerge',
  'ProfileApplication',
  'Extension',
  'Include',
  'Extend',
  'ControlFlow',
  'ObjectFlow',
  'Transition',
  'SyncMessage',
  'AsyncMessage',
  'ReplyMessage',
  'CreateMessage',
  'DestroyMessage',
  'Anchor',
  'SequenceFlow',
  'MessageFlow',
  'DataAssociation',
]

export function isArchiMateElement(type: ElementType): boolean {
  return ELEMENT_TYPE_META[type].notation === 'ArchiMate'
}

export function isUmlElement(type: ElementType): boolean {
  return ELEMENT_TYPE_META[type].notation === 'UML'
}

export function isBpmnElement(type: ElementType): boolean {
  return ELEMENT_TYPE_META[type].notation === 'BPMN'
}

export function getElementPalette(type: ElementType): {
  bg: string
  header: string
  border: string
  text: string
  minimap: string
} {
  const meta = ELEMENT_TYPE_META[type]
  if (meta.notation === 'ArchiMate' && meta.layer) {
    return ARCHIMATE_LAYER_META[meta.layer]
  }
  if (meta.notation === 'UML' && meta.umlCategory) {
    return UML_CATEGORY_META[meta.umlCategory]
  }
  if (meta.notation === 'BPMN' && meta.bpmnCategory) {
    if (type === 'BPMN_EndEvent') {
      return {
        bg: '#fef2f2',
        header: '#fee2e2',
        border: '#b91c1c',
        text: '#7f1d1d',
        minimap: '#dc2626',
      }
    }
    if (
      type === 'BPMN_IntermediateCatchEvent' ||
      type === 'BPMN_IntermediateThrowEvent' ||
      type === 'BPMN_BoundaryEvent'
    ) {
      return {
        bg: '#fffbeb',
        header: '#fef3c7',
        border: '#b45309',
        text: '#78350f',
        minimap: '#d97706',
      }
    }
    return BPMN_CATEGORY_META[meta.bpmnCategory]
  }
  return {
    bg: '#faf9ff',
    header: '#e0e7ff',
    border: '#6366f1',
    text: '#312e81',
    minimap: '#6366f1',
  }
}

export function formatUmlStereotype(raw: string | null | undefined): string {
  const trimmed = raw?.trim()
  if (!trimmed) return ''
  if (
    (trimmed.startsWith('«') && trimmed.endsWith('»')) ||
    (trimmed.startsWith('{') && trimmed.endsWith('}'))
  ) {
    return trimmed
  }
  return `«${trimmed}»`
}

export function isCrossNotationRelationship(
  sourceType: ElementType | undefined,
  targetType: ElementType | undefined,
): boolean {
  if (!sourceType || !targetType) return false
  return ELEMENT_TYPE_META[sourceType].notation !== ELEMENT_TYPE_META[targetType].notation
}

export function suggestRelationshipType(
  sourceType: ElementType | undefined,
  targetType: ElementType | undefined,
): RelationshipType {
  return suggestBestRelationshipType(sourceType, targetType)
}

// =============================================================================
// AI Text-to-Diagram Contracts (ArchiMate 3.2, UML 2.5.1 & BPMN 2.0.2)
// =============================================================================

export type AiDiagramNotation = 'ArchiMate' | 'UML' | 'BPMN'
export type AiDiagramMode = 'createView' | 'extendView'
export type AiReasoningEffort = 'none' | 'low' | 'medium' | 'high' | 'xhigh'

export interface AvailableAiModelDto {
  provider: string
  modelId: string
  displayName: string
  supportsThinking: boolean
  isDefault: boolean
}

export interface AiStatusResponse {
  configured: boolean
  provider: string
  model: string
  defaultProvider?: string | null
  defaultModelId?: string | null
  models?: AvailableAiModelDto[]
  defaultReasoningEffort?: string | null
}

export interface GenerateAiDiagramRequest {
  prompt: string
  mode: AiDiagramMode
  notation?: AiDiagramNotation
  targetViewId?: string | null
  viewType?: ViewType | null
  viewName?: string | null
  targetPackageId?: string | null
  reuseOnly?: boolean
  reasoningEffort?: AiReasoningEffort | null
  provider?: string | null
  modelId?: string | null
}

export interface AiStagedElementDto {
  refId: string
  isExisting: boolean
  existingElementId?: string | null
  alreadyOnTargetView: boolean
  existingViewNodeId?: string | null
  parentRefId?: string | null
  packageId?: string | null
  suggestedPackageName: string
  elementType: ElementType
  title: string
  alias: string
  description: string
  stereotype?: string | null
  attributes?: string[] | null
  operations?: string[] | null
  bpmnEventDefinition?: BpmnEventDefinition | null
  bpmnIsInterrupting?: boolean | null
  bpmnLoopCharacteristic?: BpmnLoopCharacteristic | null
  bpmnIsForCompensation?: boolean | null
  bpmnIsAdHoc?: boolean | null
  bpmnIsExpanded?: boolean | null
  bpmnIsCollection?: boolean | null
  bpmnDataState?: string | null
  matchedBy?: string | null
}

export interface AiStagedRelationshipDto {
  refId: string
  isExisting: boolean
  existingRelationshipId?: string | null
  alreadyOnTargetView: boolean
  sourceRefId: string
  targetRefId: string
  relationshipType: RelationshipType
  name: string
  description: string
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
}

export interface AiDraftStatsDto {
  reusedElements: number
  newElements: number
  reusedRelationships: number
  newRelationships: number
  repairAttempts: number
}

export interface AiDiagramDraftResponse {
  mode: AiDiagramMode
  notation: AiDiagramNotation
  targetViewId?: string | null
  proposedViewName: string
  proposedViewType: ViewType
  proposedViewDescription: string
  targetPackageId?: string | null
  suggestedModelRootName?: string | null
  suggestedModelNotation?: ModelNotation | null
  suggestedPackageName?: string | null
  elements: AiStagedElementDto[]
  relationships: AiStagedRelationshipDto[]
  warnings: string[]
  stats: AiDraftStatsDto
}

export interface ApplyAiNodeRequest {
  refId: string
  isExisting: boolean
  existingElementId?: string | null
  alreadyOnTargetView: boolean
  existingViewNodeId?: string | null
  parentRefId?: string | null
  packageId?: string | null
  elementType: ElementType
  title: string
  alias?: string
  description?: string
  x: number
  y: number
  width: number
  height: number
  stereotype?: string | null
  attributes?: string[] | null
  operations?: string[] | null
  bpmnEventDefinition?: BpmnEventDefinition | null
  bpmnIsInterrupting?: boolean | null
  bpmnLoopCharacteristic?: BpmnLoopCharacteristic | null
  bpmnIsForCompensation?: boolean | null
  bpmnIsAdHoc?: boolean | null
  bpmnIsExpanded?: boolean | null
  bpmnIsCollection?: boolean | null
  bpmnDataState?: string | null
  sortOrder?: number
}

export interface ApplyAiEdgeRequest {
  refId: string
  isExisting: boolean
  existingRelationshipId?: string | null
  alreadyOnTargetView: boolean
  sourceRefId: string
  targetRefId: string
  relationshipType: RelationshipType
  name?: string
  description?: string
  sourceHandle?: EdgeHandleId | null
  targetHandle?: EdgeHandleId | null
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
}

export interface ApplyAiDiagramRequest {
  mode: AiDiagramMode
  targetViewId?: string | null
  viewName: string
  viewType: ViewType
  viewDescription?: string
  targetPackageId?: string | null
  suggestedModelRootName?: string | null
  suggestedModelNotation?: ModelNotation | null
  suggestedPackageName?: string | null
  nodes: ApplyAiNodeRequest[]
  edges: ApplyAiEdgeRequest[]
}

export interface ApplyAiDiagramResponse {
  view: DiagramViewDto
  createdModelRoots: ModelRootDto[]
  createdPackages: PackageDto[]
  createdElements: ModelElementDto[]
  createdRelationships: ModelRelationshipDto[]
  createdViewNodes: ViewNodeDto[]
  createdViewEdges: ViewEdgeDto[]
}

export interface AiJobLogEntryDto {
  timestampUtc: string
  stage: string
  message: string
}

export type AiJobStatus = 'queued' | 'running' | 'completed' | 'failed' | 'cancelled'
export type AiJobStage =
  | 'queued'
  | 'loading_context'
  | 'thinking'
  | 'generating'
  | 'validating'
  | 'repairing'
  | 'completed'
  | 'failed'
  | 'cancelled'

export interface AiDiagramJobStatusResponse {
  jobId: string
  status: AiJobStatus
  stage: AiJobStage
  statusMessage: string
  startedAtUtc: string
  updatedAtUtc: string
  elapsedMs: number
  thinkingPreview?: string | null
  discoveredTitles: string[]
  receivedChars: number
  repairAttempt: number
  steps: AiJobLogEntryDto[]
  result?: AiDiagramDraftResponse | null
  error?: string | null
}

// Step 2: AI Semantic Grid Layout Optimizer
export interface AiLayoutNodeInput {
  nodeId: string
  elementType: ElementType
  title: string
  alias?: string | null
  parentNodeId?: string | null
}

export interface AiLayoutEdgeInput {
  edgeId: string
  sourceNodeId: string
  targetNodeId: string
  relationshipType: RelationshipType
  name?: string | null
}

export interface OptimizeAiLayoutRequest {
  viewType: ViewType
  viewName?: string | null
  nodes: AiLayoutNodeInput[]
  edges: AiLayoutEdgeInput[]
  reasoningEffort?: AiReasoningEffort | null
  provider?: string | null
  modelId?: string | null
}

export interface AiGridPlacementDto {
  nodeId: string
  row: number
  col: number
  colSpan: number
  bandLabel?: string | null
}

export interface AiEdgeHandlePlanDto {
  edgeId: string
  sourceHandle?: EdgeHandleId | null
  targetHandle?: EdgeHandleId | null
}

export interface AiLayoutPlanResponse {
  strategy: string
  rationale: string
  placements: AiGridPlacementDto[]
  edgeHandles: AiEdgeHandlePlanDto[]
}

export interface AiLayoutJobStatusResponse {
  jobId: string
  status: AiJobStatus
  stage: AiJobStage
  statusMessage: string
  startedAtUtc: string
  updatedAtUtc: string
  elapsedMs: number
  thinkingPreview?: string | null
  steps: AiJobLogEntryDto[]
  result?: AiLayoutPlanResponse | null
  error?: string | null
}

export interface BatchUpdateViewLayoutRequest {
  nodes: Array<{
    nodeId: string
    x: number
    y: number
    width?: number
    height?: number
  }>
  edges: Array<{
    edgeId: string
    sourceHandle?: EdgeHandleId | null
    targetHandle?: EdgeHandleId | null
    waypoints?: EdgeWaypointDto[]
  }>
}

// Step 3: Talk with your Model (AI Model Chat)
export type AiChatToolKind = 'read' | 'edit' | 'comment' | 'diagram'
export type AiChatTargetType = 'Element' | 'Relationship' | 'View' | 'Package' | 'Comment'

export interface AiChatToolCallDto {
  toolName: string
  kind: AiChatToolKind
  summary: string
  success: boolean
  targetType?: AiChatTargetType | null
  targetId?: string | null
  targetLabel?: string | null
  error?: string | null
  /** Workspace the tool ran in (tenant chat: deep link target). */
  projectId?: string | null
}

/** Live-resolved entity card under an assistant message; `entity` is null when `unavailable`. */
export interface AiChatEntityCardDto {
  projectId: string
  entityKind: OwnedEntityKind
  entityId: string
  reason?: string | null
  projectName: string
  entity: OwnedEntityItemDto | null
  unavailable: boolean
  /** Element without owner/quality relevance: title, type and path only. */
  minimal?: boolean
}

export interface AiChatMessageDto {
  id: string
  threadId: string
  role: 'user' | 'assistant'
  content: string
  toolCalls: AiChatToolCallDto[]
  createdAt: string
  thinkingContent?: string | null
  modelLabel?: string | null
  cards?: AiChatEntityCardDto[] | null
}

export interface AiChatThreadSummaryDto {
  id: string
  /** Null for tenant threads (home page chat). */
  projectId: string | null
  title: string
  allowMutations: boolean
  messageCount: number
  createdAt: string
  updatedAt: string
  preferredProvider?: string | null
  preferredModelId?: string | null
  reasoningEffort?: AiReasoningEffort | null
  /** Audience override of this thread; null/absent = personal default of the user. */
  aiAudience?: AiAudience | null
}

export interface AiChatThreadDetailDto {
  id: string
  projectId: string | null
  title: string
  allowMutations: boolean
  createdAt: string
  updatedAt: string
  messages: AiChatMessageDto[]
  preferredProvider?: string | null
  preferredModelId?: string | null
  reasoningEffort?: AiReasoningEffort | null
  aiAudience?: AiAudience | null
}

export type AiChatFocusSource = 'dashboard-card' | 'finding' | 'owned-entity' | 'workspace'

/** Reference the tenant chat was opened from (card/row with the AI icon). */
export interface AiChatFocusDto {
  source: AiChatFocusSource
  label: string
  projectId?: string | null
  entityId?: string | null
  dashboardFilter?: string | null
}

export interface AiChatUiContextDto {
  activeViewId?: string | null
  selectedElementId?: string | null
  selectedRelationshipId?: string | null
  focus?: AiChatFocusDto | null
}

export interface SendAiChatMessageRequest {
  message: string
  allowMutations?: boolean
  context?: AiChatUiContextDto | null
  reasoningEffort?: AiReasoningEffort | null
  provider?: string | null
  modelId?: string | null
}

export type AiChatJobStage =
  | 'queued'
  | 'loading_context'
  | 'thinking'
  | 'tool_calling'
  | 'responding'
  | 'completed'
  | 'failed'
  | 'cancelled'

export interface AiChatJobStatusResponse {
  jobId: string
  threadId: string
  status: AiJobStatus
  stage: AiChatJobStage
  statusMessage: string
  startedAtUtc: string
  updatedAtUtc: string
  elapsedMs: number
  thinkingPreview?: string | null
  thinkingContent?: string | null
  streamingAnswerPreview?: string | null
  toolCalls: AiChatToolCallDto[]
  steps: AiJobLogEntryDto[]
  userMessage?: AiChatMessageDto | null
  assistantMessage?: AiChatMessageDto | null
  threadTitle?: string | null
  error?: string | null
  stagedDiagramDraft?: AiDiagramDraftResponse | null
  stagedDiagramPrompt?: string | null
  cards?: AiChatEntityCardDto[] | null
}

// ============================================================================
// Integrated MCP Server & Personal Access Tokens (PAT)
// ============================================================================

export type McpScope = 'read' | 'comment' | 'write'

export type McpTokenStatus = 'Active' | 'Expired' | 'Revoked'

export const MCP_SCOPE_LABELS: Record<McpScope, string> = {
  read: 'Lesen (read)',
  comment: 'Kommentieren (comment)',
  write: 'Schreiben (write)',
}

export interface PersonalAccessTokenDto {
  id: string
  name: string
  tokenHint: string
  scopes: McpScope[]
  effectiveMaxScopes: McpScope[]
  scopedProjectId?: string | null
  scopedProjectName?: string | null
  createdAt: string
  expiresAt?: string | null
  lastUsedAt?: string | null
  revokedAt?: string | null
  status: McpTokenStatus
  tenantId?: string
  tenantName?: string
}

export interface PersonalAccessTokensOverviewDto {
  allowedScopes: McpScope[]
  tokens: PersonalAccessTokenDto[]
}

export interface CreatePersonalAccessTokenRequest {
  name: string
  scopes: McpScope[]
  scopedProjectId?: string | null
  expiresInDays?: number | null
}

export interface CreatePersonalAccessTokenResponse {
  rawToken: string
  token: PersonalAccessTokenDto
}

export interface AdminPersonalAccessTokenDto {
  id: string
  userId: string
  userDisplayName: string
  userEmail: string
  userIsActive: boolean
  name: string
  tokenHint: string
  scopes: McpScope[]
  scopedProjectId?: string | null
  scopedProjectName?: string | null
  createdAt: string
  expiresAt?: string | null
  lastUsedAt?: string | null
  revokedAt?: string | null
  status: McpTokenStatus
  tenantId?: string
  tenantName?: string
}

export interface McpViewExportSnapshotDto {
  projectId: string
  projectName: string
  view: DiagramViewDto
  modelRoots: ModelRootDto[]
  packages: PackageDto[]
  elements: ModelElementDto[]
  relationships: ModelRelationshipDto[]
  expiresAtUtc: string
}

// =============================================================================
// Applikationsportfolio-Bewertung (Schweizer Hochdeutsch)
// =============================================================================

export type PortfolioDimension = 'Business' | 'Technical'

export type PortfolioAssignableRecommendation = 'Invest' | 'Migrate' | 'Sustain' | 'Retire'

export type PortfolioRecommendation = PortfolioAssignableRecommendation | 'Unclassified'

export type PortfolioCriticality = 'VeryLow' | 'Low' | 'Medium' | 'High' | 'VeryHigh'

export type PortfolioLifecycleStatus = 'Planned' | 'Introduction' | 'Active' | 'PhaseOut' | 'Retired'

export type PortfolioSizeProperty = 'None' | 'AnnualOperatingCost' | 'BusinessCriticality'

export type PortfolioColorProperty =
  | 'AutoRecommendation'
  | 'EffectiveRecommendation'
  | 'BusinessCriticality'
  | 'LifecycleStatus'
  | 'OrganizationalUnit'
  | 'ApplicationCategory'
  | 'Owner'

export type PortfolioOptionalProperty =
  | 'AnnualOperatingCost'
  | 'BusinessCriticality'
  | 'LifecycleStatus'
  | 'OrganizationalUnit'
  | 'ApplicationCategory'
  | 'Owner'

export type PortfolioHistoryChangeType =
  | 'ScoresUpdated'
  | 'ManualRecommendationUpdated'
  | 'MetadataUpdated'
  | 'ConfigurationUpdated'
  | 'AutoReclassifiedByConfig'
  | 'Imported'
  | 'ActivePlateauUpdated'
  | 'TargetStatusUpdated'
  | 'ExceptionCreated'
  | 'ExceptionUpdated'
  | 'ExceptionClosed'
  | 'ExceptionDeleted'
  | 'TechnologyUpdated'
  | 'ModelReviewUpdated'
  | 'SuccessionCreated'
  | 'SuccessionUpdated'
  | 'SuccessionDeleted'
  | 'CapabilityAssessmentUpdated'
  | 'CapabilityPlateauDecisionUpdated'
  | 'DataGovernanceUpdated'

export type TechnologyStandardStatus = 'Approved' | 'Trial' | 'Restricted' | 'Retired'

export type PortfolioTargetStatus = 'InTarget' | 'Transition' | 'OutOfTarget'

export const TECHNOLOGY_ELEMENT_TYPES: ElementType[] = [
  'ArchiMate_SystemSoftware',
  'ArchiMate_Node',
  'ArchiMate_TechnologyService',
]

export function isTechnologyElementType(elementType: string | null | undefined): boolean {
  return (
    elementType === 'ArchiMate_SystemSoftware' ||
    elementType === 'ArchiMate_Node' ||
    elementType === 'ArchiMate_TechnologyService'
  )
}

export const TECHNOLOGY_STANDARD_STATUS_LABELS: Record<TechnologyStandardStatus, string> = {
  Approved: 'Freigegeben',
  Trial: 'Erprobung',
  Restricted: 'Eingeschränkt',
  Retired: 'Ausgemustert',
}

export const ALL_TECHNOLOGY_STANDARD_STATUSES: TechnologyStandardStatus[] = [
  'Approved',
  'Trial',
  'Restricted',
  'Retired',
]

export const PORTFOLIO_TARGET_STATUS_LABELS: Record<PortfolioTargetStatus, string> = {
  InTarget: 'Im Zielbild',
  Transition: 'Übergang',
  OutOfTarget: 'Ausserhalb',
}

export const ALL_PORTFOLIO_TARGET_STATUSES: PortfolioTargetStatus[] = [
  'InTarget',
  'Transition',
  'OutOfTarget',
]

export const PORTFOLIO_MISSING_FIELD_LABELS: Record<string, string> = {
  BusinessCriticality: 'Kritikalität',
  LifecycleStatus: 'Lebenszyklus',
  Owner: 'Verantwortung',
  AnnualOperatingCost: 'Betriebskosten',
  EndOfLifeDate: 'EoL-Datum',
  Capability: 'Capability-Zuordnung',
  TargetStatus: 'Zielbildstatus',
  ModelReview: 'Review',
  VendorSupportEndDate: 'Supportende',
  TechnologyStandardStatus: 'Standardstatus',
  Classification: 'Klassifikation',
  ContainsPersonalData: 'Personendaten',
  LegalBasis: 'Rechtsgrundlage',
  RetentionMonths: 'Aufbewahrungsfrist',
  SystemOfRecord: 'Führendes System',
}

export const PORTFOLIO_SCALE_OPTIONS: Array<{ value: number; label: string }> = [
  { value: 1, label: 'Sehr gering' },
  { value: 2, label: 'Gering' },
  { value: 3, label: 'Mittel' },
  { value: 4, label: 'Hoch' },
  { value: 5, label: 'Sehr hoch' },
]

export const PORTFOLIO_SCALE_LABELS: Record<number, string> = {
  1: 'Sehr gering',
  2: 'Gering',
  3: 'Mittel',
  4: 'Hoch',
  5: 'Sehr hoch',
}

export const PORTFOLIO_CRITICALITY_LABELS: Record<PortfolioCriticality, string> = {
  VeryLow: 'Sehr gering',
  Low: 'Gering',
  Medium: 'Mittel',
  High: 'Hoch',
  VeryHigh: 'Geschäftskritisch',
}

export const ALL_PORTFOLIO_CRITICALITIES: PortfolioCriticality[] = [
  'VeryLow',
  'Low',
  'Medium',
  'High',
  'VeryHigh',
]

export const PORTFOLIO_LIFECYCLE_LABELS: Record<PortfolioLifecycleStatus, string> = {
  Planned: 'Geplant',
  Introduction: 'In Einführung',
  Active: 'Aktiv (Produktion)',
  PhaseOut: 'Auslaufend',
  Retired: 'Abgelöst',
}

export const ALL_PORTFOLIO_LIFECYCLE_STATUSES: PortfolioLifecycleStatus[] = [
  'Planned',
  'Introduction',
  'Active',
  'PhaseOut',
  'Retired',
]

export const PORTFOLIO_SIZE_PROPERTY_LABELS: Record<PortfolioSizeProperty, string> = {
  None: 'Einheitlich',
  AnnualOperatingCost: 'Jährliche Betriebskosten',
  BusinessCriticality: 'Geschäftskritikalität',
}

export const PORTFOLIO_COLOR_PROPERTY_LABELS: Record<PortfolioColorProperty, string> = {
  EffectiveRecommendation: 'Effektive Handlungsempfehlung',
  AutoRecommendation: 'Automatische Handlungsempfehlung',
  BusinessCriticality: 'Geschäftskritikalität',
  LifecycleStatus: 'Lebenszyklusstatus',
  OrganizationalUnit: 'Organisationseinheit',
  ApplicationCategory: 'Applikationskategorie',
  Owner: 'Owner',
}

export const PORTFOLIO_OPTIONAL_PROPERTY_LABELS: Record<PortfolioOptionalProperty, string> = {
  AnnualOperatingCost: 'Jährliche Betriebskosten',
  BusinessCriticality: 'Geschäftskritikalität',
  LifecycleStatus: 'Lebenszyklusstatus',
  OrganizationalUnit: 'Organisationseinheit',
  ApplicationCategory: 'Applikationskategorie',
  Owner: 'Owner',
}

export const ALL_PORTFOLIO_OPTIONAL_PROPERTIES: PortfolioOptionalProperty[] = [
  'AnnualOperatingCost',
  'BusinessCriticality',
  'LifecycleStatus',
  'OrganizationalUnit',
  'ApplicationCategory',
  'Owner',
]

export const PORTFOLIO_HISTORY_TYPE_LABELS: Record<PortfolioHistoryChangeType, string> = {
  ScoresUpdated: 'Bewertung',
  ManualRecommendationUpdated: 'Manuelle Empfehlung',
  MetadataUpdated: 'Eigenschaften',
  ConfigurationUpdated: 'Konfiguration',
  AutoReclassifiedByConfig: 'Neuberechnung (Konfiguration)',
  Imported: 'JSON-Import',
  ActivePlateauUpdated: 'Aktives Plateau',
  TargetStatusUpdated: 'Zielbildstatus',
  ExceptionCreated: 'Ausnahme erfasst',
  ExceptionUpdated: 'Ausnahme aktualisiert',
  ExceptionClosed: 'Ausnahme abgeschlossen',
  ExceptionDeleted: 'Ausnahme gelöscht',
  TechnologyUpdated: 'Technologiedaten',
  ModelReviewUpdated: 'Review',
  SuccessionCreated: 'Nachfolger zugeordnet',
  SuccessionUpdated: 'Nachfolge aktualisiert',
  SuccessionDeleted: 'Nachfolge entfernt',
  CapabilityAssessmentUpdated: 'Capability-Bewertung',
  CapabilityPlateauDecisionUpdated: 'Steuerungsentscheid (Capability)',
  DataGovernanceUpdated: 'Datenangaben',
}

export const PORTFOLIO_RECOMMENDATION_GUIDANCE: Record<
  PortfolioAssignableRecommendation,
  { summary: string; actions: string[] }
> = {
  Sustain: {
    summary: 'Die Applikation weist eine geringe fachliche, jedoch eine hohe technische Eignung auf.',
    actions: [
      'Bestehenden Betrieb sicherstellen',
      'Investitionen auf das notwendige Mass beschränken',
      'Fachlichen Nutzen regelmässig überprüfen',
      'Möglichkeiten zur Konsolidierung prüfen',
    ],
  },
  Invest: {
    summary: 'Die Applikation weist eine hohe fachliche und technische Eignung auf.',
    actions: [
      'Applikation gezielt weiterentwickeln',
      'Funktionalität ausbauen',
      'Langfristige Nutzung sicherstellen',
      'Strategische Investitionen priorisieren',
    ],
  },
  Migrate: {
    summary: 'Die Applikation weist eine hohe fachliche, jedoch eine geringe technische Eignung auf.',
    actions: [
      'Technologische Modernisierung prüfen',
      'Technische Schulden reduzieren',
      'Migration oder Ersatz vorbereiten',
      'Fachliche Funktionalität sicherstellen',
    ],
  },
  Retire: {
    summary: 'Die Applikation weist eine geringe fachliche und technische Eignung auf.',
    actions: [
      'Ausserbetriebnahme prüfen',
      'Abhängigkeiten identifizieren',
      'Datenmigration und Archivierung sicherstellen',
      'Bestehende Funktionen bei Bedarf durch andere Applikationen abdecken',
    ],
  },
}

export interface PortfolioCriterionDto {
  id: string
  dimension: PortfolioDimension
  name: string
  description: string
  weight: number
  sortOrder: number
}

export interface PortfolioCategoryStyleDto {
  label: string
  bgColor: string
  pointColor: string
}

export interface PortfolioConfigDto {
  projectId: string
  businessThreshold: number
  technicalThreshold: number
  invest: PortfolioCategoryStyleDto
  migrate: PortfolioCategoryStyleDto
  sustain: PortfolioCategoryStyleDto
  retire: PortfolioCategoryStyleDto
  defaultSizeProperty: PortfolioSizeProperty
  defaultColorProperty: PortfolioColorProperty
  visibleProperties: PortfolioOptionalProperty[]
  currencyCode: string
  reviewIntervalMonths: number | null
  criteria: PortfolioCriterionDto[]
  updatedAt: string
  updatedByUserId?: string | null
  updatedByDisplayName?: string | null
  activePlateauElementId?: string | null
  activePlateauTitle?: string | null
}

export interface ApplicationCriterionScoreDto {
  criterionId: string
  score: number
}

export interface LinkedModelElementRefDto {
  elementId: string
  title: string
  elementType: ElementType
  packagePath: string
}

export interface LinkedTechnologyRefDto {
  elementId: string
  title: string
  elementType: ElementType
  vendorSupportEndDate?: string | null
  technologyStandardStatus?: TechnologyStandardStatus | null
  linkKind: 'DirectServing' | 'ViaTechnologyService' | string
  viaTechnologyServiceId?: string | null
  viaTechnologyServiceTitle?: string | null
  technologyAnnualCost?: number | null
}

/** Share of one technology element's annual cost that is allocated to a single application. */
export interface TechnologyCostShareDto {
  elementId: string
  title: string
  elementType: ElementType
  linkKind: 'DirectServing' | 'ViaTechnologyService' | 'Derived' | string
  annualCost: number
  sharedByApplications: number
  share: number
}

export interface LinkedFlowRefDto {
  relationshipId: string
  direction: 'Outgoing' | 'Incoming' | string
  name: string
  otherElementId: string
  otherElementTitle: string
  otherElementType: ElementType
}

export interface ApplicationPlateauStatusDto {
  plateauElementId: string
  plateauTitle: string
  targetStatus: PortfolioTargetStatus
  updatedAt: string
  updatedByDisplayName?: string | null
}

export interface ApplicationExceptionDto {
  id: string
  elementId: string
  title: string
  rationale: string
  expiresAt?: string | null
  linkedElementId?: string | null
  linkedElementTitle?: string | null
  linkedElementType?: ElementType | null
  closedAt?: string | null
  isOpen: boolean
  createdAt: string
  updatedAt: string
  updatedByDisplayName?: string | null
}

export interface PlateauOptionDto {
  elementId: string
  title: string
  packagePath: string
}

export interface ExceptionLinkTargetOptionDto {
  elementId: string
  title: string
  elementType: ElementType
  packagePath: string
}

export interface TechnologyLinkedApplicationDto {
  elementId: string
  title: string
  packagePath: string
  linkKind: 'DirectServing' | 'ViaTechnologyService' | string
  viaTechnologyServiceId?: string | null
  viaTechnologyServiceTitle?: string | null
}

export interface TechnologyPortfolioItemDto {
  elementId: string
  packageId: string
  packagePath: string
  elementType: ElementType
  title: string
  alias: string
  description: string
  vendorSupportEndDate?: string | null
  technologyStandardStatus?: TechnologyStandardStatus | null
  lastReviewedAt?: string | null
  lastReviewedByDisplayName?: string | null
  updatedAt: string
  canEdit: boolean
  linkedApplications: TechnologyLinkedApplicationDto[]
  missingFields: string[]
  ownerUserId?: string | null
  ownerDisplayName?: string | null
  technologyAnnualCost?: number | null
  /** Number of non-retired applications the cost is distributed across (0 = not allocated). */
  costSharingApplications?: number
}

export interface CapabilityCoverageItemDto {
  elementId: string
  title: string
  packagePath: string
  realizingApplications: LinkedModelElementRefDto[]
  isRedundant: boolean
  isUncovered: boolean
}

export interface ModelElementReviewItemDto {
  elementId: string
  packageId: string
  packagePath: string
  elementType: ElementType
  title: string
  alias: string
  lastReviewedAt?: string | null
  lastReviewedByDisplayName?: string | null
  updatedAt: string
  canEdit: boolean
}

export interface ApplicationPortfolioItemDto {
  elementId: string
  packageId: string
  packagePath: string
  title: string
  alias: string
  description: string
  businessScore: number | null
  technicalScore: number | null
  ratedBusinessCriteriaCount: number
  totalBusinessCriteriaCount: number
  ratedTechnicalCriteriaCount: number
  totalTechnicalCriteriaCount: number
  autoRecommendation: PortfolioRecommendation
  manualRecommendation: PortfolioAssignableRecommendation | null
  manualJustification: string
  manualUpdatedAt?: string | null
  manualUpdatedByDisplayName?: string | null
  effectiveRecommendation: PortfolioRecommendation
  hasManualOverride: boolean
  annualOperatingCost: number | null
  businessCriticality: PortfolioCriticality | null
  lifecycleStatus: PortfolioLifecycleStatus | null
  organizationalUnit: string
  applicationCategory: string
  owner: string
  lastAssessedAt?: string | null
  lastAssessedByDisplayName?: string | null
  nextReviewDueAt?: string | null
  isReviewDue: boolean
  canEdit: boolean
  scores: ApplicationCriterionScoreDto[]
  endOfLifeDate?: string | null
  actualIntroductionDate?: string | null
  actualRetirementDate?: string | null
  lastReviewedAt?: string | null
  lastReviewedByDisplayName?: string | null
  activePlateauTargetStatus?: PortfolioTargetStatus | null
  plateauStatuses?: ApplicationPlateauStatusDto[]
  exceptions?: ApplicationExceptionDto[]
  capabilities?: LinkedModelElementRefDto[]
  technologies?: LinkedTechnologyRefDto[]
  applicationInterfaces?: LinkedModelElementRefDto[]
  flows?: LinkedFlowRefDto[]
  missingFields?: string[]
  ownerUserId?: string | null
  /** Unresolved legacy free-text owner (only when no personal owner is set). */
  legacyOwner?: string | null
  plannedIntroductionStartDate?: string | null
  plannedGoLiveDate?: string | null
  plannedPhaseOutStartDate?: string | null
  plannedRetirementDate?: string | null
  /** «Ersatzlose Stilllegung»; mutually exclusive with successors. */
  retiredWithoutSuccessor?: boolean
  /** «Wird abgelöst durch» — stored at this (predecessor) application. */
  successors?: ApplicationSuccessionDto[]
  /** «Löst ab» — derived from other applications' successors. */
  predecessors?: ApplicationSuccessionDto[]
  /** Technology cost allocated to this application (null = none). */
  allocatedTechnologyCost?: number | null
  /** Own operating cost + allocated technology cost (null = neither is known). */
  totalAnnualCost?: number | null
  technologyCostShares?: TechnologyCostShareDto[]
}

export interface ApplicationSuccessionDto {
  id: string
  predecessorElementId: string
  predecessorTitle: string
  predecessorPackagePath: string
  successorElementId: string
  successorTitle: string
  successorPackagePath: string
  scope: string
  createdAt: string
  updatedAt: string
  updatedByDisplayName?: string | null
}

export interface CreateApplicationSuccessionRequest {
  successorElementId: string
  scope?: string | null
  justification?: string | null
}

export interface PatchApplicationSuccessionRequest {
  successorElementId?: string
  scope?: string | null
  justification?: string | null
}

export interface PortfolioSummaryCountsDto {
  totalApplications: number
  classifiedCount: number
  unclassifiedCount: number
  investCount: number
  migrateCount: number
  sustainCount: number
  retireCount: number
  manualOverrideCount: number
  reviewDueCount: number
  missingApplicationDataCount?: number
  missingCapabilityCount?: number
  openExceptionsCount?: number
  technologiesCount?: number
  missingTechnologyDataCount?: number
  totalModelElementsCount?: number
  reviewedModelElementsCount?: number
  unreviewedModelElementsCount?: number
  totalCapabilities?: number
  uncoveredCapabilitiesCount?: number
  redundantCapabilitiesCount?: number
  missingCapabilityPortfolioDataCount?: number
}

export type CapabilityDomainRole = 'Strategic' | 'Core' | 'Supporting'
export type CapabilityDifferentiation = 'Differentiating' | 'Competitive' | 'Commodity'
export type CapabilityPaceLayer = 'Innovation' | 'Differentiation' | 'SystemOfRecord'
export type CapabilitySourcingStrategy = 'Inhouse' | 'StrategicPartner' | 'BuySaaS' | 'Outsource'
export type CapabilityPlateauDecision = 'Start' | 'Improve' | 'Keep' | 'Stop'
export type CapabilityCoverageStatus = 'WhiteSpot' | 'Covered' | 'Overlap' | 'Redundant'

export const ALL_CAPABILITY_DOMAIN_ROLES: readonly CapabilityDomainRole[] = ['Strategic', 'Core', 'Supporting']
export const ALL_CAPABILITY_DIFFERENTIATIONS: readonly CapabilityDifferentiation[] = [
  'Differentiating',
  'Competitive',
  'Commodity',
]
export const ALL_CAPABILITY_PACE_LAYERS: readonly CapabilityPaceLayer[] = [
  'Innovation',
  'Differentiation',
  'SystemOfRecord',
]
export const ALL_CAPABILITY_SOURCING_STRATEGIES: readonly CapabilitySourcingStrategy[] = [
  'Inhouse',
  'StrategicPartner',
  'BuySaaS',
  'Outsource',
]
export const ALL_CAPABILITY_DECISIONS: readonly CapabilityPlateauDecision[] = ['Start', 'Improve', 'Keep', 'Stop']
export const ALL_CAPABILITY_COVERAGE_STATUSES: readonly CapabilityCoverageStatus[] = [
  'WhiteSpot',
  'Covered',
  'Overlap',
  'Redundant',
]

export const CAPABILITY_DOMAIN_ROLE_LABELS: Record<CapabilityDomainRole, string> = {
  Strategic: 'Strategisch',
  Core: 'Kernleistung',
  Supporting: 'Unterstützend',
}

export const CAPABILITY_DIFFERENTIATION_LABELS: Record<CapabilityDifferentiation, string> = {
  Differentiating: 'Differenzierend',
  Competitive: 'Wettbewerbsfähig',
  Commodity: 'Standard (Commodity)',
}

export const CAPABILITY_PACE_LAYER_LABELS: Record<CapabilityPaceLayer, string> = {
  Innovation: 'Innovation',
  Differentiation: 'Differenzierung',
  SystemOfRecord: 'System of Record',
}

export const CAPABILITY_SOURCING_LABELS: Record<CapabilitySourcingStrategy, string> = {
  Inhouse: 'Eigenentwicklung',
  StrategicPartner: 'Strategischer Partner',
  BuySaaS: 'Standardsoftware / SaaS',
  Outsource: 'Auslagern (Outsourcing)',
}

export const CAPABILITY_DECISION_LABELS: Record<CapabilityPlateauDecision, string> = {
  Start: 'Start (Neu aufbauen)',
  Improve: 'Improve (Investieren)',
  Keep: 'Keep (Halten)',
  Stop: 'Stop (Auslaufen lassen)',
}

export const CAPABILITY_COVERAGE_LABELS: Record<CapabilityCoverageStatus, string> = {
  WhiteSpot: 'White Spot (0)',
  Covered: 'Abgedeckt (1)',
  Overlap: 'Prüfen (2)',
  Redundant: 'Redundant (3+)',
}

export interface CapabilityLineageAppRefDto {
  elementId: string
  title: string
  packagePath: string
  effectiveRecommendation: PortfolioRecommendation
  lifecycleStatus?: PortfolioLifecycleStatus | null
  activePlateauTargetStatus?: PortfolioTargetStatus | null
  totalAnnualCost?: number | null
  hasEolOrTechRisk: boolean
  plateauStatuses: ApplicationPlateauStatusDto[]
  organizationalUnit?: string | null
}

export interface CapabilityPlateauDecisionDto {
  plateauElementId: string
  plateauTitle: string
  decision: CapabilityPlateauDecision
  rationale: string
  updatedAt: string
  updatedByDisplayName?: string | null
}

export interface CapabilityTechHealthFactorDto {
  elementId: string
  title: string
  elementType: ElementType
  reason: string
}

export interface CapabilityPortfolioItemDto {
  elementId: string
  packageId: string
  packagePath: string
  title: string
  alias: string
  description: string
  isCatalogReference: boolean
  catalogPublisher?: string | null
  level: number
  parentCapabilityId?: string | null
  parentCapabilityTitle?: string | null
  childCapabilityIds: string[]
  domainRole?: CapabilityDomainRole | null
  effectiveDomainRole?: CapabilityDomainRole | null
  differentiation?: CapabilityDifferentiation | null
  paceLayer?: CapabilityPaceLayer | null
  sourcingStrategy?: CapabilitySourcingStrategy | null
  strategicImportance?: number | null
  processMaturity?: number | null
  targetProcessMaturity?: number | null
  dataQualityMaturity?: number | null
  targetDataQualityMaturity?: number | null
  skillsPeopleMaturity?: number | null
  targetSkillsPeopleMaturity?: number | null
  automationMaturity?: number | null
  targetAutomationMaturity?: number | null
  measurabilityMaturity?: number | null
  targetMeasurabilityMaturity?: number | null
  derivedTechnologyHealth?: number | null
  technologyMaturityOverride?: number | null
  effectiveTechnologyMaturity?: number | null
  targetTechnologyMaturity?: number | null
  technologyHealthFactors: CapabilityTechHealthFactorDto[]
  currentMaturity?: number | null
  targetMaturity?: number | null
  maturityGap?: number | null
  strategicGap?: number | null
  directApplications: CapabilityLineageAppRefDto[]
  rollupApplications: CapabilityLineageAppRefDto[]
  activeApplicationCount: number
  coverageStatus: CapabilityCoverageStatus
  rollupAnnualCost?: number | null
  riskApplicationCount: number
  goalsAndOutcomes: LinkedModelElementRefDto[]
  valueStreams: LinkedModelElementRefDto[]
  coursesOfAction: LinkedModelElementRefDto[]
  businessProcesses: LinkedModelElementRefDto[]
  applicationServices: LinkedModelElementRefDto[]
  dataObjects: LinkedModelElementRefDto[]
  resourcesAndActors: LinkedModelElementRefDto[]
  workPackagesAndGaps: LinkedModelElementRefDto[]
  activePlateauDecision?: CapabilityPlateauDecision | null
  plateauDecisions: CapabilityPlateauDecisionDto[]
  ownerUserId?: string | null
  ownerDisplayName?: string | null
  lastReviewedAt?: string | null
  lastReviewedByDisplayName?: string | null
  lastAssessedAt?: string | null
  lastAssessedByDisplayName?: string | null
  updatedAt: string
  canEdit: boolean
  missingFields: string[]
  hasHowNamingWarning: boolean
  howNamingHint?: string | null
}

export interface PatchCapabilityPortfolioRequest {
  domainRole?: CapabilityDomainRole | null
  differentiation?: CapabilityDifferentiation | null
  paceLayer?: CapabilityPaceLayer | null
  sourcingStrategy?: CapabilitySourcingStrategy | null
  strategicImportance?: number | null
  processMaturity?: number | null
  targetProcessMaturity?: number | null
  dataQualityMaturity?: number | null
  targetDataQualityMaturity?: number | null
  skillsPeopleMaturity?: number | null
  targetSkillsPeopleMaturity?: number | null
  automationMaturity?: number | null
  targetAutomationMaturity?: number | null
  measurabilityMaturity?: number | null
  targetMeasurabilityMaturity?: number | null
  technologyMaturityOverride?: number | null
  targetTechnologyMaturity?: number | null
  ownerUserId?: string | null
  justification?: string | null
}

export interface SetCapabilityPlateauDecisionRequest {
  decision: CapabilityPlateauDecision | null
  rationale?: string | null
  justification?: string | null
}

export interface PortfolioCapabilityUpdatedEventDto {
  projectId: string
  items: CapabilityPortfolioItemDto[]
  capabilityCoverage: CapabilityCoverageItemDto[]
  summary: PortfolioSummaryCountsDto
}

export interface PortfolioOverviewDto {
  config: PortfolioConfigDto
  items: ApplicationPortfolioItemDto[]
  summary: PortfolioSummaryCountsDto
  canConfigure: boolean
  plateaus?: PlateauOptionDto[]
  exceptionLinkTargets?: ExceptionLinkTargetOptionDto[]
  technologies?: TechnologyPortfolioItemDto[]
  capabilityCoverage?: CapabilityCoverageItemDto[]
  modelReviews?: ModelElementReviewItemDto[]
  capabilities?: CapabilityPortfolioItemDto[]
}

export interface PortfolioHistoryEntryDto {
  id: string
  projectId: string
  elementId?: string | null
  elementTitleSnapshot: string
  changeType: PortfolioHistoryChangeType
  changedAt: string
  changedByUserId?: string | null
  changedByDisplayName: string
  summary: string
  previousValueJson: string
  newValueJson: string
  justification?: string | null
}

export interface UpsertPortfolioCriterionRequest {
  id?: string | null
  dimension: PortfolioDimension
  name: string
  description?: string
  weight: number
  sortOrder: number
}

export interface UpdatePortfolioConfigRequest {
  businessThreshold: number
  technicalThreshold: number
  invest: PortfolioCategoryStyleDto
  migrate: PortfolioCategoryStyleDto
  sustain: PortfolioCategoryStyleDto
  retire: PortfolioCategoryStyleDto
  defaultSizeProperty: PortfolioSizeProperty
  defaultColorProperty: PortfolioColorProperty
  visibleProperties: PortfolioOptionalProperty[]
  currencyCode: string
  reviewIntervalMonths: number | null
  criteria: UpsertPortfolioCriterionRequest[]
  justification?: string | null
}

export interface UpdateApplicationAssessmentRequest {
  scores: Array<{ criterionId: string; score: number | null }>
  justification?: string | null
}

export interface UpdateManualRecommendationRequest {
  manualRecommendation: PortfolioAssignableRecommendation | null
  justification?: string | null
}

export interface PatchPortfolioMetadataRequest {
  annualOperatingCost?: number | null
  businessCriticality?: PortfolioCriticality | null
  lifecycleStatus?: PortfolioLifecycleStatus | null
  organizationalUnit?: string
  applicationCategory?: string
  /** Legacy free text; prefer ownerUserId. */
  owner?: string
  ownerUserId?: string | null
  endOfLifeDate?: string | null
  actualIntroductionDate?: string | null
  actualRetirementDate?: string | null
  plannedIntroductionStartDate?: string | null
  plannedGoLiveDate?: string | null
  plannedPhaseOutStartDate?: string | null
  plannedRetirementDate?: string | null
  retiredWithoutSuccessor?: boolean | null
  justification?: string | null
}

export interface UpdateActivePlateauRequest {
  plateauElementId: string | null
  justification?: string | null
}

export interface SetApplicationPlateauStatusRequest {
  targetStatus: PortfolioTargetStatus | null
  justification?: string | null
}

export interface CreateApplicationExceptionRequest {
  title: string
  rationale: string
  expiresAt?: string | null
  linkedElementId?: string | null
  closedAt?: string | null
  justification?: string | null
}

export interface PatchApplicationExceptionRequest {
  title?: string
  rationale?: string
  expiresAt?: string | null
  linkedElementId?: string | null
  closedAt?: string | null
  justification?: string | null
}

export interface CloseApplicationExceptionRequest {
  closedAt?: string | null
  justification?: string | null
}

export interface PatchTechnologyGovernanceRequest {
  vendorSupportEndDate?: string | null
  technologyStandardStatus?: TechnologyStandardStatus | null
  technologyAnnualCost?: number | null
  justification?: string | null
}

// =========================================================================
// Data architecture (Portfolio › Daten)
// =========================================================================

export type DataGranularity = 'CoreBusinessObject' | 'BusinessObject' | 'InformationObject'
export type DataClassification = 'Public' | 'Internal' | 'Confidential' | 'Secret'
export type DataLegalBasis =
  | 'Contract'
  | 'LegalObligation'
  | 'Consent'
  | 'LegitimateInterest'
  | 'VitalInterest'
  | 'PublicTask'
export type DataResidency = 'CH' | 'EU_EEA' | 'Global' | 'Other'
export type ProtectionLevel = 'Normal' | 'High' | 'VeryHigh'
export type DataAxis = 'applications' | 'processes'
export type DataLevel = 'BO' | 'DO'
export type DataConflictCode = 'MasterConflict' | 'SystemOfRecordRetiring' | 'SystemOfRecordMismatch'

export const ALL_DATA_GRANULARITIES: DataGranularity[] = ['CoreBusinessObject', 'BusinessObject', 'InformationObject']
export const DATA_GRANULARITY_LABELS: Record<DataGranularity, string> = {
  CoreBusinessObject: 'Kern-Geschäftsobjekt',
  BusinessObject: 'Geschäftsobjekt',
  InformationObject: 'Informationsobjekt',
}

export const ALL_DATA_CLASSIFICATIONS: DataClassification[] = ['Public', 'Internal', 'Confidential', 'Secret']
export const DATA_CLASSIFICATION_LABELS: Record<DataClassification, string> = {
  Public: 'Öffentlich',
  Internal: 'Intern',
  Confidential: 'Vertraulich',
  Secret: 'Geheim',
}

export const ALL_DATA_LEGAL_BASES: DataLegalBasis[] = [
  'Contract',
  'LegalObligation',
  'Consent',
  'LegitimateInterest',
  'VitalInterest',
  'PublicTask',
]
export const DATA_LEGAL_BASIS_LABELS: Record<DataLegalBasis, string> = {
  Contract: 'Vertragserfüllung',
  LegalObligation: 'Gesetzliche Pflicht',
  Consent: 'Einwilligung',
  LegitimateInterest: 'Berechtigtes Interesse',
  VitalInterest: 'Lebenswichtiges Interesse',
  PublicTask: 'Öffentliche Aufgabe',
}

export const ALL_DATA_RESIDENCIES: DataResidency[] = ['CH', 'EU_EEA', 'Global', 'Other']
export const DATA_RESIDENCY_LABELS: Record<DataResidency, string> = {
  CH: 'Schweiz',
  EU_EEA: 'EU / EWR',
  Global: 'Global',
  Other: 'Andere',
}

export const ALL_PROTECTION_LEVELS: ProtectionLevel[] = ['Normal', 'High', 'VeryHigh']
export const PROTECTION_LEVEL_LABELS: Record<ProtectionLevel, string> = {
  Normal: 'Normal',
  High: 'Hoch',
  VeryHigh: 'Sehr hoch',
}

export const DATA_CONFLICT_LABELS: Record<DataConflictCode, string> = {
  MasterConflict: 'Mehrere Schreiber ohne führendes System',
  SystemOfRecordRetiring: 'Führendes System wird abgelöst',
  SystemOfRecordMismatch: 'Widersprüchliche führende Quelle',
}

export const DATA_ELEMENT_TYPES: ElementType[] = ['ArchiMate_BusinessObject', 'ArchiMate_DataObject']

export function isDataElementType(elementType: string | null | undefined): boolean {
  return elementType === 'ArchiMate_BusinessObject' || elementType === 'ArchiMate_DataObject'
}

export function dataLevelOf(elementType: string | null | undefined): DataLevel | null {
  if (elementType === 'ArchiMate_BusinessObject') return 'BO'
  if (elementType === 'ArchiMate_DataObject') return 'DO'
  return null
}

/** Data-governance attributes of a Business Object / Data Object. */
export interface DataGovernance {
  granularity?: DataGranularity | null
  classification?: DataClassification | null
  containsPersonalData?: boolean | null
  isSensitive?: boolean | null
  sensitiveCategory?: string | null
  legalBasis?: DataLegalBasis | null
  retentionMonths?: number | null
  retentionTrigger?: string | null
  deletionMechanism?: string | null
  residency?: DataResidency | null
  confidentiality?: ProtectionLevel | null
  integrity?: ProtectionLevel | null
  availability?: ProtectionLevel | null
  stewardUserId?: string | null
  systemOfRecordElementId?: string | null
}

export interface DataAccessorRefDto {
  elementId: string
  title: string
  elementType: ElementType
  packagePath: string
  flags: string
  isDerived: boolean
  isSystemOfRecord: boolean
}

export interface DataArtifactRefDto {
  elementId: string
  title: string
  packagePath: string
  nodes: LinkedModelElementRefDto[]
}

export interface DataObjectPortfolioItemDto {
  elementId: string
  packageId: string
  packagePath: string
  elementType: ElementType
  title: string
  alias: string
  description: string
  isCatalogReference: boolean
  granularity?: DataGranularity | null
  classification?: DataClassification | null
  containsPersonalData?: boolean | null
  isSensitive?: boolean | null
  sensitiveCategory?: string | null
  legalBasis?: DataLegalBasis | null
  retentionMonths?: number | null
  retentionTrigger?: string | null
  deletionMechanism?: string | null
  residency?: DataResidency | null
  confidentiality?: ProtectionLevel | null
  integrity?: ProtectionLevel | null
  availability?: ProtectionLevel | null
  /** Highest of confidentiality / integrity / availability. */
  protectionLevel?: ProtectionLevel | null
  ownerUserId?: string | null
  ownerDisplayName?: string | null
  stewardUserId?: string | null
  stewardDisplayName?: string | null
  systemOfRecordElementId?: string | null
  systemOfRecordTitle?: string | null
  systemOfRecordIsExplicit: boolean
  writerCount: number
  readerCount: number
  qualityScore: number
  qualityLevel: QualityLevel
  qualityIssues: QualityIssueDto[]
  missingFields: string[]
  conflictCodes: DataConflictCode[]
  lastReviewedAt?: string | null
  updatedAt: string
  canEdit: boolean
  canAssignSteward: boolean
  realizingDataObjects: LinkedModelElementRefDto[]
  realizedBusinessObjects: LinkedModelElementRefDto[]
  artifacts: DataArtifactRefDto[]
  applications: DataAccessorRefDto[]
  processes: DataAccessorRefDto[]
}

export interface DataMatrixColumnDto {
  elementId: string
  title: string
  elementType: ElementType
  packagePath: string
  isCatalogReference: boolean
  isRetiring: boolean
  effectiveRecommendation?: string | null
  endOfLifeDate?: string | null
}

export interface CrudCellDto {
  rowId: string
  columnId: string
  effectiveFlags: string
  isDerived: boolean
  isExplicit: boolean
  relationshipIds: string[]
  isSystemOfRecord: boolean
}

export interface DataConflictDto {
  code: DataConflictCode
  elementId: string
  elementTitle: string
  applicationElementId?: string | null
  applicationTitle?: string | null
  message: string
}

export interface DataPortfolioSummaryDto {
  totalCount: number
  businessObjectCount: number
  dataObjectCount: number
  personalDataCount: number
  unclassifiedCount: number
  conflictCount: number
  missingDataCount: number
  withoutSystemOfRecordCount: number
}

export interface DataPortfolioDto {
  axis: DataAxis
  items: DataObjectPortfolioItemDto[]
  columns: DataMatrixColumnDto[]
  cells: CrudCellDto[]
  conflicts: DataConflictDto[]
  summary: DataPortfolioSummaryDto
}

export interface PortfolioDataUpdatedEventDto {
  projectId: string
  elementId: string
  item?: DataObjectPortfolioItemDto | null
}

export interface PatchDataGovernanceRequest {
  granularity?: DataGranularity | null
  classification?: DataClassification | null
  containsPersonalData?: boolean | null
  isSensitive?: boolean | null
  sensitiveCategory?: string | null
  legalBasis?: DataLegalBasis | null
  retentionMonths?: number | null
  retentionTrigger?: string | null
  deletionMechanism?: string | null
  residency?: DataResidency | null
  confidentiality?: ProtectionLevel | null
  integrity?: ProtectionLevel | null
  availability?: ProtectionLevel | null
  stewardUserId?: string | null
  systemOfRecordElementId?: string | null
  justification?: string | null
}

export interface PatchElementReviewRequest {
  lastReviewedAt?: string | null
  justification?: string | null
}

export interface ConfirmElementReviewRequest {
  reviewedAt?: string | null
  justification?: string | null
}

export interface PortfolioConfigUpdatedEventDto {
  projectId: string
  config: PortfolioConfigDto
}

export interface PortfolioAssessmentUpdatedEventDto {
  projectId: string
  item: ApplicationPortfolioItemDto
}

export interface PortfolioTechnologyUpdatedEventDto {
  projectId: string
  item: TechnologyPortfolioItemDto
}

export interface PortfolioElementReviewUpdatedEventDto {
  projectId: string
  item: ModelElementReviewItemDto
}

// =============================================================================
// Live Impact Analysis & Model Consistency Check
// =============================================================================

export type ImpactAnalysisDirection = 'downstream' | 'upstream' | 'both'

export type ImpactSeverity = 'Critical' | 'High' | 'Medium'

export type ConsistencyRuleStatus = 'Passed' | 'Warning' | 'Error'

export type ConsistencyOverallStatus = 'Passed' | 'Warnings' | 'IssuesFound'

export type ConsistencyFindingSeverity = 'Info' | 'Warning' | 'Error'

export interface ImpactViewRefDto {
  viewId: string
  name: string
  viewType: ViewType
  shortCode: string
}

export interface ImpactElementSummaryDto {
  elementId: string
  title: string
  alias: string
  elementType: ElementType
  layer: string
  layerLabel: string
  packageId: string
  packagePath: string
  effectiveRecommendation?: PortfolioRecommendation | null
  businessCriticality?: PortfolioCriticality | null
  lifecycleStatus?: PortfolioLifecycleStatus | null
  annualOperatingCost?: number | null
  activePlateauTargetStatus?: PortfolioTargetStatus | null
  technologyStandardStatus?: TechnologyStandardStatus | null
  vendorSupportEndDate?: string | null
  slaTargetPercent?: number | null
  views?: ImpactViewRefDto[]
}

export interface SlaBudgetImpactDto {
  elementId: string
  elementTitle: string
  elementAlias: string
  elementType: ElementType
  targetPercent: number
  maxDowntimeHoursPerYear: number
  maxDowntimeMinutesPerYear: number
}

export interface ImpactAnalysisParametersDto {
  direction: ImpactAnalysisDirection
  maxDepth: number
  includeInfluence: boolean
  includeAssociations: boolean
  onlyActiveLifecycle: boolean
  targetElementId?: string | null
}

export interface ImpactAnalysisSummaryDto {
  totalAffectedElements: number
  maxHopReached: number
  affectedApplicationsCount: number
  totalApplicationsPopulationCount: number
  affectedApplicationsPercent: number
  affectedCriticalApplicationsCount: number
  totalAnnualCostAtRisk: number
  currencyCode: string
  affectedProcessesCount: number
  totalProcessesPopulationCount: number
  affectedCapabilitiesCount: number
  totalCapabilitiesPopulationCount: number
  violatedMotivationElementsCount: number
  slaImpacts: SlaBudgetImpactDto[]
}

export interface ImpactLayerSummaryDto {
  layerKey: string
  layerLabel: string
  affectedCount: number
  totalPopulationCount: number
  affectedPercentage: number
  affectedElementIds: string[]
}

export interface ImpactedElementDto {
  elementId: string
  title: string
  alias: string
  elementType: ElementType
  layer: string
  layerLabel: string
  packageId: string
  packagePath: string
  minHop: number
  derivedRelationship: string
  derivedRelationshipLabel: string
  impactSeverity: ImpactSeverity
  effectiveRecommendation?: PortfolioRecommendation | null
  businessCriticality?: PortfolioCriticality | null
  lifecycleStatus?: PortfolioLifecycleStatus | null
  annualOperatingCost?: number | null
  activePlateauTargetStatus?: PortfolioTargetStatus | null
  technologyStandardStatus?: TechnologyStandardStatus | null
  vendorSupportEndDate?: string | null
  slaTargetPercent?: number | null
  pathElementIds: string[]
  pathRelationshipIds: string[]
  views: ImpactViewRefDto[]
}

export interface ImpactChainHopDto {
  hop: number
  sourceElementId: string
  sourceTitle: string
  sourceAlias: string
  sourceElementType: ElementType
  sourceLayer: string
  relationshipId: string
  relationshipType: RelationshipType
  relationshipName: string
  targetElementId: string
  targetTitle: string
  targetAlias: string
  targetElementType: ElementType
  targetLayer: string
  derivedWeakestLink: string
  derivedWeakestLinkLabel: string
  explanation: string
}

export interface ImpactAnalysisResponseDto {
  linkedWorkspacePaths?: { steps: { projectId: string; workspace: string; elementId: string; title: string; via: string | null }[] }[] | null
  projectId: string
  rootElement: ImpactElementSummaryDto
  direction: ImpactAnalysisDirection
  activePlateauElementId?: string | null
  activePlateauTitle?: string | null
  parameters: ImpactAnalysisParametersDto
  summary: ImpactAnalysisSummaryDto
  layerSummaries: ImpactLayerSummaryDto[]
  impactedElements: ImpactedElementDto[]
  impactedRelationshipIds: string[]
  highlightedTargetElementId?: string | null
  highlightedChain: ImpactChainHopDto[]
}

export interface ConsistencyMetricsDto {
  elementCount: number
  relationshipCount: number
  viewCount: number
  multiViewReuseCount: number
  multiViewReusePercentage: number
  semanticOrphanCount: number
  visualOrphanCount: number
  reviewedCount: number
  reviewedPercentage: number
}

export interface ConsistencyFindingDto {
  severity: ConsistencyFindingSeverity
  code: string
  message: string
  elementId?: string | null
  elementTitle?: string | null
  elementAlias?: string | null
  elementType?: ElementType | null
  relationshipId?: string | null
  viewId?: string | null
  viewName?: string | null
  hint?: string | null
  canRunImpactAnalysis: boolean
}

export interface ConsistencyRuleResultDto {
  ruleId: string
  category: string
  title: string
  status: ConsistencyRuleStatus
  summary: string
  findingCount: number
  findings: ConsistencyFindingDto[]
}

export interface ConsistencySummaryDto {
  totalChecks: number
  passedCount: number
  warningCount: number
  errorCount: number
  overallStatus: ConsistencyOverallStatus
  metrics: ConsistencyMetricsDto
}

export interface ConsistencyCheckResponseDto {
  projectId: string
  scopePackageId?: string | null
  scopeViewId?: string | null
  checkedAtUtc: string
  summary: ConsistencySummaryDto
  checks: ConsistencyRuleResultDto[]
}

// =========================================================================
// Ownership & entity quality (owner cockpit)
// =========================================================================

export type OwnerCategory =
  | 'Applications'
  | 'Technologies'
  | 'Capabilities'
  | 'Processes'
  | 'Data'
  | 'Transformation'
  | 'Views'

export const OWNER_CATEGORY_LABELS: Record<OwnerCategory, string> = {
  Applications: 'Applikationen & Services',
  Technologies: 'Technologien & Infrastruktur',
  Capabilities: 'Capabilities & Strategie',
  Processes: 'Prozesse & Fachservices',
  Data: 'Daten- & Fachobjekte',
  Transformation: 'Zielbild & Transformation',
  Views: 'Views',
}

/** Curated governance element types carrying a personal owner (mirrors backend OwnerRelevantElementTypes). */
export const OWNER_RELEVANT_ELEMENT_TYPES: Record<string, OwnerCategory> = {
  ArchiMate_ApplicationComponent: 'Applications',
  ArchiMate_ApplicationService: 'Applications',
  ArchiMate_ApplicationInterface: 'Applications',
  UML_Component: 'Applications',
  UML_Interface: 'Applications',
  ArchiMate_SystemSoftware: 'Technologies',
  ArchiMate_Node: 'Technologies',
  ArchiMate_TechnologyService: 'Technologies',
  ArchiMate_Device: 'Technologies',
  ArchiMate_CommunicationNetwork: 'Technologies',
  ArchiMate_Capability: 'Capabilities',
  ArchiMate_ValueStream: 'Capabilities',
  ArchiMate_CourseOfAction: 'Capabilities',
  ArchiMate_Resource: 'Capabilities',
  ArchiMate_BusinessProcess: 'Processes',
  ArchiMate_BusinessFunction: 'Processes',
  ArchiMate_BusinessService: 'Processes',
  BPMN_Pool: 'Processes',
  BPMN_SubProcess: 'Processes',
  BPMN_CallActivity: 'Processes',
  ArchiMate_DataObject: 'Data',
  ArchiMate_BusinessObject: 'Data',
  ArchiMate_Artifact: 'Data',
  BPMN_DataStore: 'Data',
  UML_Class: 'Data',
  ArchiMate_Plateau: 'Transformation',
  ArchiMate_WorkPackage: 'Transformation',
  ArchiMate_Deliverable: 'Transformation',
}

export function isOwnerRelevantElementType(elementType: string | null | undefined): boolean {
  return !!elementType && Object.prototype.hasOwnProperty.call(OWNER_RELEVANT_ELEMENT_TYPES, elementType)
}

export type QualitySeverity = 'Error' | 'Warning' | 'Info'
export type QualityLevel = 'Good' | 'NeedsAttention' | 'Critical'
export type QualityQuickFixKind =
  | 'AssignOwner'
  | 'EditDescription'
  | 'MarkReviewed'
  | 'ApplicationAssessment'
  | 'ApplicationMetadata'
  | 'ApplicationStewardship'
  | 'TechnologyGovernance'
  | 'CapabilityPortfolio'
  | 'DataGovernance'
  | 'EditViewStatus'
  | 'OpenModel'

export const QUALITY_LEVEL_LABELS: Record<QualityLevel, string> = {
  Good: 'Gut',
  NeedsAttention: 'Handlungsbedarf',
  Critical: 'Kritisch',
}

export interface QualityIssueDto {
  code: string
  severity: QualitySeverity
  message: string
  quickFixKind?: QualityQuickFixKind | null
}

export type OwnedEntityKind = 'Element' | 'View'

export interface OwnedEntityItemDto {
  entityKind: OwnedEntityKind
  entityId: string
  projectId: string
  packageId: string
  packagePath: string
  title: string
  typeKey: string
  category: OwnerCategory | ''
  description: string
  ownerUserId: string | null
  ownerDisplayName: string | null
  qualityScore: number
  qualityLevel: QualityLevel
  issues: QualityIssueDto[]
  lastReviewedAt: string | null
  lastReviewedByDisplayName: string | null
  canEdit: boolean
  canAssignOwner: boolean
  viewStatus?: ViewStatus | null
  nodeCount?: number | null
  vendorSupportEndDate?: string | null
  technologyStandardStatus?: TechnologyStandardStatus | null
  effectiveOwnerTeamId?: string | null
  projectName?: string | null
  teamName?: string | null
  dataClassification?: DataClassification | null
  dataContainsPersonalData?: boolean | null
}

export interface OwnershipKpiDto {
  totalEntities: number
  averageQuality: number
  unassignedEntities: number
  criticalEntities: number
  myEntities: number
  myAverageQuality: number
  myOverdueReviews: number
  myOpenIssues: number
}

export interface OwnerDistributionItemDto {
  ownerUserId: string | null
  displayName: string
  entityCount: number
  averageQuality: number
  criticalCount: number
}

export interface ProjectOwnershipOverviewDto {
  projectId: string
  generatedAt: string
  reviewIntervalMonths: number
  kpis: OwnershipKpiDto
  owners: OwnerDistributionItemDto[]
  items: OwnedEntityItemDto[]
}

export interface MyOwnedProjectRefDto {
  projectId: string
  projectName: string
  teamName: string
  entityCount: number
  openIssueCount: number
}

export interface MyOwnedEntitiesDto {
  generatedAt: string
  totalCount: number
  criticalCount: number
  openIssueCount: number
  averageQuality: number
  projects: MyOwnedProjectRefDto[]
  items: OwnedEntityItemDto[]
}

// ---------------------------------------------------------------------------
// Synchronization points (ArchiMate Implementation Event → plateau transition)
// ---------------------------------------------------------------------------

export interface SynchronizationPointCriterionDto {
  id: string
  synchronizationPointId: string
  condition: string
  responsibleTeamId: string | null
  responsibleTeamName: string | null
  responsibleUserId: string | null
  responsibleUserDisplayName: string | null
  responsibleName: string
  deliverableElementId: string | null
  deliverableTitle: string | null
  acceptanceNote: string
  isFulfilled: boolean
  confirmedAt: string | null
  confirmedByUserId: string | null
  confirmedByDisplayName: string | null
  sortOrder: number
  createdAt: string
  updatedAt: string
}

export interface SynchronizationPointDto {
  id: string
  projectId: string
  elementId: string
  elementTitle: string
  sourcePlateauElementId: string
  sourcePlateauTitle: string
  targetPlateauElementId: string
  targetPlateauTitle: string
  /** ISO date (YYYY-MM-DD) or null */
  targetDate: string | null
  approverUserId: string | null
  approverUserDisplayName: string | null
  approverName: string
  criteria: SynchronizationPointCriterionDto[]
  createdAt: string
  updatedAt: string
  updatedByDisplayName: string | null
}

export interface SynchronizationPointDeletedEventDto {
  id: string
  elementId: string
  projectId: string
}

export interface UpsertSynchronizationPointRequest {
  sourcePlateauElementId: string
  targetPlateauElementId: string
  targetDate?: string | null
  approverUserId?: string | null
  approverName?: string | null
  /** Optional rename of the Implementation Event in the same request */
  title?: string | null
}

export interface CreateSynchronizationPointCriterionRequest {
  condition: string
  responsibleTeamId?: string | null
  responsibleUserId?: string | null
  responsibleName?: string | null
  deliverableElementId?: string | null
  acceptanceNote?: string | null
}

/** Partial PATCH: omitted = keep, explicit null = clear. */
export interface PatchSynchronizationPointCriterionRequest {
  condition?: string
  responsibleTeamId?: string | null
  responsibleUserId?: string | null
  responsibleName?: string | null
  deliverableElementId?: string | null
  acceptanceNote?: string | null
  sortOrder?: number
}

export interface ConfirmSynchronizationPointCriterionRequest {
  isFulfilled: boolean
  acceptanceNote?: string | null
}

// ---------------------------------------------------------------------------
// Mandanten-Übersicht (dashboard across all readable workspaces of the tenant)
// ---------------------------------------------------------------------------

export type DashboardScope = 'tenant' | 'team' | 'mine'
export type DashboardTrafficLight = 'green' | 'yellow' | 'red' | 'none'
export type DashboardCategory = 'portfolio' | 'transformation' | 'risk' | 'governance'

export interface DashboardFilterDto {
  scope: DashboardScope
  teamId: string | null
  projectId: string | null
  plateauId: string | null
}

export interface DashboardTeamOptionDto {
  id: string
  name: string
}

export interface DashboardWorkspaceOptionDto {
  id: string
  name: string
  teamName: string
}

export interface DashboardPlateauOptionDto {
  elementId: string
  title: string
}

export interface DashboardTimeCountsDto {
  invest: number
  migrate: number
  sustain: number
  retire: number
  unclassified: number
}

/** Annual operating cost per currency; currencies are never converted into each other. */
export interface DashboardCostDto {
  currencyCode: string
  totalCost: number
  costAtRisk: number
  applicationsWithCost: number
}

export interface DashboardApplicationDto {
  projectId: string
  projectName: string
  elementId: string
  title: string
  recommendation: PortfolioRecommendation
  businessCriticality: string | null
  annualOperatingCost: number | null
  /** Own cost + allocated technology cost. */
  totalAnnualCost?: number | null
  currencyCode: string
  atRisk: boolean
}

export interface DashboardPortfolioDto {
  totalApplications: number
  time: DashboardTimeCountsDto
  costs: DashboardCostDto[]
  uncoveredCapabilities: number
  redundantCapabilities: number
  inTarget: number
  transition: number
  outOfTarget: number
  noTargetStatus: number
  applicationsNeedingMaintenance: number
  applications: DashboardApplicationDto[]
}

export interface DashboardTransformationDto {
  syncPoints: { total: number; overdue: number; open: number; criteriaTotal: number; criteriaFulfilled: number }
  successions: {
    replaced: number
    withoutSuccessor: number
    openSuccession: number
    gaps: number
    incompleteDates: number
  }
  exceptions: { open: number; expired: number; expiringSoon: number }
}

export interface DashboardRuleDto {
  ruleId: string
  category: string
  title: string
  workspacesAffected: number
  errorCount: number
  warningCount: number
}

export interface DashboardRiskDto {
  spofCount: number
  spofWithSlaCount: number
  slaDowntimeBudgetHours: number
  techSupportExpired: number
  techSupportExpiringSoon: number
  consistencyErrors: number
  consistencyWarnings: number
  rules: DashboardRuleDto[]
}

export interface DashboardGovernanceDto {
  totalEntities: number
  averageQuality: number
  qualityLight: DashboardTrafficLight
  good: number
  needsAttention: number
  critical: number
  missingOwner: number
  inactiveOwner: number
  overdueReviews: number
  emptyViews: number
  notApprovedViews: number
}

export interface DashboardWorkspaceHealthDto {
  projectId: string
  name: string
  teamName: string
  applicationCount: number
  entityCount: number
  averageQuality: number
  portfolio: DashboardTrafficLight
  transformation: DashboardTrafficLight
  risk: DashboardTrafficLight
  governance: DashboardTrafficLight
  errors: number
  warnings: number
  /** Numbers behind every KPI of this workspace, keyed by `DashboardKpiKey`. */
  counts: Record<string, number>
}

export interface DashboardFindingDto {
  category: DashboardCategory
  severity: 'Error' | 'Warning' | 'Info'
  code: string
  message: string
  projectId: string
  projectName: string
  elementId: string | null
  elementTitle: string | null
  /** `area/tab?query`, e.g. `quality/ownership?issue=MISSING_OWNER`. */
  drilldown: string
}

export interface TenantDashboardDto {
  generatedAt: string
  filter: DashboardFilterDto
  workspaceCount: number
  teams: DashboardTeamOptionDto[]
  workspaces: DashboardWorkspaceOptionDto[]
  plateaus: DashboardPlateauOptionDto[]
  portfolio: DashboardPortfolioDto
  transformation: DashboardTransformationDto
  risk: DashboardRiskDto
  governance: DashboardGovernanceDto
  workspaceHealth: DashboardWorkspaceHealthDto[]
  findings: DashboardFindingDto[]
  actions: InboxItemDto[]
}

export interface DashboardFilterRequest {
  scope?: DashboardScope
  teamId?: string | null
  projectId?: string | null
  plateauId?: string | null
}

export interface DashboardBriefingDto {
  markdown: string
  generatedAt: string
  model: string
}

// =========================================================================
// Automatic Information Flow Graph (REQ-AN-01)
// =========================================================================

export type InformationFlowCouplingType =
  | 'ViaPlatform'
  | 'ViaService'
  | 'ViaInterface'
  | 'DirectPointToPoint'
  | 'DerivedFromCrud'

export type InformationFlowSource = 'ExplicitFlow' | 'InterfaceOrService' | 'CrudDerived'

export type InformationFlowHubClassification =
  | 'DeclaredHub'
  | 'HiddenHub'
  | 'HighFanInSink'
  | 'HighFanOutSource'
  | 'None'

export type InformationFlowSeverity = 'None' | 'Info' | 'Warning' | 'Error'

export type InformationFlowP2pReasonCode =
  | 'BIDIRECTIONAL_P2P'
  | 'RETIRING_ENDPOINT_P2P'
  | 'SENSITIVE_UNMANAGED_P2P'
  | 'HIGH_P2P_MESH'
  | 'UNDOCUMENTED_DIRECT_FLOW'

export type InformationFlowDerivationKind =
  | 'ExplicitFlowObject'
  | 'CrudAccess'
  | 'RealizedBusinessObject'

export type InformationFlowTargetKind = 'Node' | 'Edge' | 'DataObject'

export interface InformationFlowParametersDto {
  includeFlow: boolean
  includeInterfacesAndServices: boolean
  includeCrudDerived: boolean
  includeCollaborations: boolean
  onlyActiveLifecycle: boolean
  includeLinkedWorkspaces: boolean
  minHubPartners: number
  minHubBetweenness: number
  focusElementId: string | null
  hops: number
}

export interface InformationFlowSummaryDto {
  applicationCount: number
  edgeCount: number
  exchangedObjectCount: number
  declaredHubCount: number
  hiddenHubCount: number
  fragileP2pCount: number
  p2pEdgeCount: number
  p2pRatioPercent: number
  decouplingRatioPercent: number
}

export interface InformationFlowNodeDto {
  elementId: string
  title: string
  alias: string
  elementType: ElementType
  packageId: string
  packagePath: string
  workspaceId: string
  workspaceName: string
  isExternalWorkspace: boolean
  isDeclaredIntegrationPlatform: boolean
  hubClassification: InformationFlowHubClassification
  hubSeverity: InformationFlowSeverity
  hubReasons: string[]
  incomingFlowCount: number
  outgoingFlowCount: number
  distinctPartnerCount: number
  p2pPartnerCount: number
  betweennessCentrality: number
  effectiveRecommendation: PortfolioRecommendation | null
  businessCriticality: PortfolioCriticality | null
  lifecycleStatus: PortfolioLifecycleStatus | null
  endOfLifeDate: string | null
  organizationalUnit: string | null
  applicationCategory: string | null
  ownerDisplayName: string | null
  viewIds: ImpactViewRefDto[]
}

export interface InformationFlowMediatedViaDto {
  elementId: string
  title: string
  elementType: ElementType
  workspaceId: string
}

export interface InformationFlowObjectRefDto {
  elementId: string
  title: string
  elementType: ElementType
  realizedBusinessObjectIds: string[]
  classification: DataClassification | null
  containsPersonalData: boolean | null
  isSensitive: boolean | null
  systemOfRecordElementId: string | null
  systemOfRecordTitle: string | null
  hasConflicts: boolean
  derivationKind: InformationFlowDerivationKind
}

export interface InformationFlowEdgeDto {
  edgeKey: string
  sourceElementId: string
  targetElementId: string
  couplingType: InformationFlowCouplingType
  sources: InformationFlowSource[]
  isBidirectional: boolean
  isFragileP2p: boolean
  p2pSeverity: InformationFlowSeverity
  p2pReasons: InformationFlowP2pReasonCode[] | string[]
  relationshipCount: number
  relationshipIds: string[]
  mediatedVia: InformationFlowMediatedViaDto[]
  exchangedObjects: InformationFlowObjectRefDto[]
  titleMatchHints?: string[] | null
}

export interface InformationFlowFindingDto {
  code: string
  severity: InformationFlowSeverity
  title: string
  message: string
  recommendation: string
  targetKind: InformationFlowTargetKind
  elementId?: string | null
  sourceElementId?: string | null
  targetElementId?: string | null
  affectedObjectIds?: string[] | null
}

export interface InformationFlowResponseDto {
  projectId: string
  generatedAtUtc: string
  parameters: InformationFlowParametersDto
  summary: InformationFlowSummaryDto
  nodes: InformationFlowNodeDto[]
  edges: InformationFlowEdgeDto[]
  findings: InformationFlowFindingDto[]
}

export interface SaveInformationFlowViewRequest {
  name: string
  targetPackageId: string
  includeIntermediates?: boolean
  includeFlow?: boolean
  includeInterfacesAndServices?: boolean
  includeCrudDerived?: boolean
  includeCollaborations?: boolean
  onlyActiveLifecycle?: boolean
  focusElementId?: string | null
  hops?: number
  filterElementIds?: string[] | null
}

export interface SaveInformationFlowViewResponseDto {
  view: DiagramViewDto
  placedNodeCount: number
  placedEdgeCount: number
  skippedExternalNodeCount: number
  warnings: string[]
}
