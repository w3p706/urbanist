namespace EaTool.Api.Domain;

public sealed class AppUser
{
    public Guid Id { get; set; }
    public string Email { get; set; } = string.Empty;
    public string DisplayName { get; set; } = string.Empty;
    public string PasswordHash { get; set; } = string.Empty;
    public bool IsSuperAdmin { get; set; }
    public bool IsActive { get; set; } = true;
    public string AiAudience { get; set; } = AiAudiences.Default;
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    public ICollection<TeamMember> TeamMemberships { get; set; } = new List<TeamMember>();
}

public sealed class Tenant
{
    public bool IsActive { get; set; } = true;
    public static readonly Guid InitialTenantId = Guid.Parse("2dd11f47-7b97-43bc-91cc-a85b863ffc79");
    public Guid Id { get; set; }
    public string Name { get; set; } = string.Empty;
}

public sealed class TenantMembership
{
    public Guid TenantId { get; set; }
    public Guid UserId { get; set; }
    public bool IsTenantAdmin { get; set; }
}

public sealed class Team
{
    public Guid TenantId { get; set; }
    public Guid Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    public ICollection<TeamMember> Members { get; set; } = new List<TeamMember>();
    public ICollection<Project> Projects { get; set; } = new List<Project>();
    public ICollection<UserInvitation> Invitations { get; set; } = new List<UserInvitation>();
}

public sealed class TeamMember
{
    public Guid TenantId { get; set; }
    public Guid TeamId { get; set; }
    public Guid UserId { get; set; }
    public string Role { get; set; } = TeamRoles.Viewer;
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    public Team? Team { get; set; }
    public AppUser? User { get; set; }
}

public sealed class UserInvitation
{
    public Guid Id { get; set; }
    public Guid TeamId { get; set; }
    public string Email { get; set; } = string.Empty;
    public string Role { get; set; } = TeamRoles.Viewer;
    public string TokenHash { get; set; } = string.Empty;
    public Guid InvitedByUserId { get; set; }
    public DateTime ExpiresAt { get; set; }
    public DateTime? AcceptedAt { get; set; }
    public DateTime? RevokedAt { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    public Team? Team { get; set; }
    public AppUser? InvitedByUser { get; set; }
}

public sealed class PasswordResetToken
{
    public Guid Id { get; set; }
    public Guid UserId { get; set; }
    public string TokenHash { get; set; } = string.Empty;
    public DateTime ExpiresAt { get; set; }
    public DateTime? UsedAt { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    public AppUser? User { get; set; }
}

public sealed class UserSession
{
    public Guid Id { get; set; }
    public Guid UserId { get; set; }
    public string RefreshTokenHash { get; set; } = string.Empty;
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime ExpiresAt { get; set; }
    public DateTime? LastRefreshedAt { get; set; }
    public DateTime? RevokedAt { get; set; }

    public AppUser? User { get; set; }
}

public sealed class EmailOutboxMessage
{
    public Guid? CommentProjectId { get; set; }
    public Guid? CommentRecipientId { get; set; }
    public Guid Id { get; set; }
    public string ToEmail { get; set; } = string.Empty;
    public string ToName { get; set; } = string.Empty;
    public string Subject { get; set; } = string.Empty;
    public string HtmlBody { get; set; } = string.Empty;
    public string TextBody { get; set; } = string.Empty;
    public string Status { get; set; } = EmailOutboxStatuses.Pending;
    public int AttemptCount { get; set; }
    public int MaxAttempts { get; set; } = 6;
    public DateTime NextAttemptAt { get; set; } = DateTime.UtcNow;
    public DateTime? LockedUntil { get; set; }
    public string? LockedBy { get; set; }
    public string? LastError { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime? SentAt { get; set; }
}

public sealed class Project
{
    public Guid TenantId { get; set; }
    public Guid Id { get; set; }
    public Guid TeamId { get; set; }
    public string Name { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public Guid? DefaultViewId { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public Guid CreatedByUserId { get; set; }

    public Team? Team { get; set; }
    public AppUser? CreatedByUser { get; set; }
    public ICollection<ProjectTeamShare> TeamShares { get; set; } = new List<ProjectTeamShare>();
    public ICollection<ModelRoot> ModelRoots { get; set; } = new List<ModelRoot>();
    public ICollection<Package> Packages { get; set; } = new List<Package>();
    public ICollection<ModelElement> Elements { get; set; } = new List<ModelElement>();
    public ICollection<ModelRelationship> Relationships { get; set; } = new List<ModelRelationship>();
    public ICollection<DiagramView> Views { get; set; } = new List<DiagramView>();
    public ICollection<ModelComment> Comments { get; set; } = new List<ModelComment>();
    public ICollection<ModelChatThread> ChatThreads { get; set; } = new List<ModelChatThread>();
    public PortfolioConfig? PortfolioConfig { get; set; }
    public ICollection<PortfolioCriterion> PortfolioCriteria { get; set; } = new List<PortfolioCriterion>();
    public ICollection<ApplicationAssessment> ApplicationAssessments { get; set; } = new List<ApplicationAssessment>();
    public ICollection<ApplicationPlateauStatus> ApplicationPlateauStatuses { get; set; } = new List<ApplicationPlateauStatus>();
    public ICollection<ApplicationExceptionRecord> ApplicationExceptions { get; set; } = new List<ApplicationExceptionRecord>();
    public ICollection<ApplicationSuccessionRecord> ApplicationSuccessions { get; set; } = new List<ApplicationSuccessionRecord>();
    public ICollection<CapabilityAssessment> CapabilityAssessments { get; set; } = new List<CapabilityAssessment>();
    public ICollection<CapabilityPlateauDecision> CapabilityPlateauDecisions { get; set; } = new List<CapabilityPlateauDecision>();
    public ICollection<PortfolioHistoryEntry> PortfolioHistoryEntries { get; set; } = new List<PortfolioHistoryEntry>();
    public ICollection<SynchronizationPoint> SynchronizationPoints { get; set; } = new List<SynchronizationPoint>();
}

public sealed class ProjectTeamShare
{
    public Guid TenantId { get; set; }
    public Guid ProjectId { get; set; }
    public Guid TeamId { get; set; }
    public string Role { get; set; } = TeamRoles.Viewer;
    public Guid GrantedByUserId { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    public Project? Project { get; set; }
    public Team? Team { get; set; }
    public AppUser? GrantedByUser { get; set; }
}

public sealed class ModelRoot
{
    public Guid Id { get; set; }
    public Guid ProjectId { get; set; }
    public string Name { get; set; } = string.Empty;
    public string Notation { get; set; } = ModelNotations.ArchiMate;
    public int SortOrder { get; set; }

    public Project? Project { get; set; }
    public ICollection<Package> Packages { get; set; } = new List<Package>();
}

public sealed class Package
{
    public Guid Id { get; set; }
    public Guid ProjectId { get; set; }
    public Guid ModelRootId { get; set; }
    public Guid? ParentPackageId { get; set; }
    public Guid? OwnerTeamId { get; set; }
    public string Name { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public int SortOrder { get; set; }

    public Project? Project { get; set; }
    public ModelRoot? ModelRoot { get; set; }
    public Package? ParentPackage { get; set; }
    public Team? OwnerTeam { get; set; }
    public ICollection<Package> ChildPackages { get; set; } = new List<Package>();
    public ICollection<ModelElement> Elements { get; set; } = new List<ModelElement>();
    public ICollection<DiagramView> Views { get; set; } = new List<DiagramView>();
}

public sealed class CatalogEntry
{
    public Guid Id { get; set; }
    public Guid TenantId { get; set; }
    public Guid ProjectId { get; set; }
    public Guid SourceElementId { get; set; }
    public string Category { get; set; } = string.Empty;
    public string ElementType { get; set; } = string.Empty;
    public string? GlossaryKey { get; set; }
    public bool Deprecated { get; set; }
    public int Version { get; set; }
    public ICollection<CatalogVersion> Versions { get; set; } = [];
}

public sealed class CatalogVersion
{
    public string? Owner { get; set; }
    public string? StandardStatus { get; set; }
    public string? StrategicRecommendation { get; set; }
    public string? CapabilityDomainRole { get; set; }
    public string? CapabilityDifferentiation { get; set; }
    public int? CapabilityStrategicImportance { get; set; }
    public string? DataClassification { get; set; }
    public bool? DataContainsPersonalData { get; set; }
    public string? DataGranularity { get; set; }
    public Guid EntryId { get; set; }
    public int Number { get; set; }
    public string Title { get; set; } = string.Empty;
    public string Alias { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public string Publisher { get; set; } = string.Empty;
    public Guid PublishedBy { get; set; }
    public DateTime PublishedAt { get; set; }
}

public sealed class ModelElement
{
    public string? CatalogOwner { get; set; }
    public string? CatalogStandardStatus { get; set; }
    public string? CatalogStrategicRecommendation { get; set; }
    public string? CatalogCapabilityDomainRole { get; set; }
    public string? CatalogCapabilityDifferentiation { get; set; }
    public int? CatalogCapabilityStrategicImportance { get; set; }
    public string? CatalogDataClassification { get; set; }
    public bool? CatalogDataContainsPersonalData { get; set; }
    public string? CatalogDataGranularity { get; set; }
    public Guid? CatalogEntryId { get; set; }
    public Guid? CatalogTenantId { get; set; }
    public string? CatalogPublisher { get; set; }
    public int? CatalogVersion { get; set; }
    public bool CatalogDeprecated { get; set; }
    public Guid Id { get; set; }
    public Guid ProjectId { get; set; }
    public Guid PackageId { get; set; }
    public string ElementType { get; set; } = ElementTypes.ArchiMateApplicationComponent;
    public string Title { get; set; } = string.Empty;
    public string Alias { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public string Notes { get; set; } = string.Empty;
    public string? ExternalUrl { get; set; }
    public string? Stereotype { get; set; }
    public string? AttributesJson { get; set; }
    public string? OperationsJson { get; set; }
    public string? BpmnEventDefinition { get; set; }
    public bool? BpmnIsInterrupting { get; set; }
    public string? BpmnLoopCharacteristic { get; set; }
    public bool? BpmnIsForCompensation { get; set; }
    public bool? BpmnIsAdHoc { get; set; }
    public bool? BpmnIsExpanded { get; set; }
    public bool? BpmnIsCollection { get; set; }
    public string? BpmnDataState { get; set; }
    public DateOnly? VendorSupportEndDate { get; set; }
    public decimal? TechnologyAnnualCost { get; set; }
    public string? TechnologyStandardStatus { get; set; }
    public string? DataGranularity { get; set; }
    public string? DataClassification { get; set; }
    public bool? DataContainsPersonalData { get; set; }
    public bool? DataIsSensitive { get; set; }
    public string? DataSensitiveCategory { get; set; }
    public string? DataLegalBasis { get; set; }
    public int? DataRetentionMonths { get; set; }
    public string? DataRetentionTrigger { get; set; }
    public string? DataDeletionMechanism { get; set; }
    public string? DataResidency { get; set; }
    public string? DataConfidentiality { get; set; }
    public string? DataIntegrity { get; set; }
    public string? DataAvailability { get; set; }
    public Guid? DataStewardUserId { get; set; }
    public Guid? DataSystemOfRecordElementId { get; set; }
    public DateOnly? LastReviewedAt { get; set; }
    public Guid? LastReviewedByUserId { get; set; }
    public Guid? OwnerUserId { get; set; }
    public int SortOrder { get; set; }
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;

    public Project? Project { get; set; }
    public Package? Package { get; set; }
    public AppUser? LastReviewedByUser { get; set; }
    public AppUser? OwnerUser { get; set; }
    public AppUser? DataStewardUser { get; set; }
    public ModelElement? DataSystemOfRecordElement { get; set; }
    public ICollection<ElementTag> Tags { get; set; } = new List<ElementTag>();
    public ICollection<ViewNode> ViewNodes { get; set; } = new List<ViewNode>();
    public ICollection<ModelRelationship> OutgoingRelationships { get; set; } = new List<ModelRelationship>();
    public ICollection<ModelRelationship> IncomingRelationships { get; set; } = new List<ModelRelationship>();
}

public sealed class ElementTag
{
    public Guid Id { get; set; }
    public Guid ElementId { get; set; }
    public string Key { get; set; } = string.Empty;
    public string Value { get; set; } = string.Empty;
    public int SortOrder { get; set; }

    public ModelElement? Element { get; set; }
}

public sealed class ModelRelationship
{
    public Guid Id { get; set; }
    public Guid ProjectId { get; set; }
    public Guid? SourceElementId { get; set; }
    public Guid? SourceRelationshipId { get; set; }
    public Guid? TargetElementId { get; set; }
    public Guid? TargetRelationshipId { get; set; }
    public string RelationshipType { get; set; } = RelationshipTypes.Association;
    public string Name { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public string? AccessType { get; set; }
    public string? InfluenceModifier { get; set; }
    public bool? IsDirected { get; set; }
    public string? SourceMultiplicity { get; set; }
    public string? TargetMultiplicity { get; set; }
    public string? SourceRole { get; set; }
    public string? TargetRole { get; set; }
    public string? Stereotype { get; set; }
    public bool? IsDefaultFlow { get; set; }
    public string? ConditionExpression { get; set; }
    public string? CrudFlags { get; set; }
    public bool IsSystemOfRecord { get; set; }

    public Project? Project { get; set; }
    public ModelElement? SourceElement { get; set; }
    public ModelElement? TargetElement { get; set; }
    public ICollection<ViewEdge> ViewEdges { get; set; } = new List<ViewEdge>();
    public ICollection<RelationshipExchangedObject> ExchangedObjects { get; set; } = new List<RelationshipExchangedObject>();
    public ModelRelationship? SourceRelationship { get; set; }
    public ModelRelationship? TargetRelationship { get; set; }
}

public sealed class RelationshipExchangedObject
{
    public Guid RelationshipId { get; set; }
    public Guid ElementId { get; set; }
    public int SortOrder { get; set; }

    public ModelRelationship? Relationship { get; set; }
    public ModelElement? Element { get; set; }
}

public sealed class DiagramView
{
    public Guid Id { get; set; }
    public Guid ProjectId { get; set; }
    public Guid PackageId { get; set; }
    public string ShortCode { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string ViewType { get; set; } = ViewTypes.ArchiMateApplication;
    public string Description { get; set; } = string.Empty;
    public string Status { get; set; } = ViewStatuses.Draft;
    public bool IsLocked { get; set; }
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
    public Guid? UpdatedByUserId { get; set; }
    public Guid? OwnerUserId { get; set; }
    public Guid? ViewpointId { get; set; }
    public int SortOrder { get; set; }

    public Project? Project { get; set; }
    public Package? Package { get; set; }
    public AppUser? UpdatedByUser { get; set; }
    public AppUser? OwnerUser { get; set; }
    public ICollection<ViewNode> Nodes { get; set; } = new List<ViewNode>();
    public ICollection<ViewEdge> Edges { get; set; } = new List<ViewEdge>();
}

public sealed class Viewpoint
{
    public Guid Id { get; set; }
    public Guid TenantId { get; set; }
    public string Name { get; set; } = string.Empty;
    public string NormalizedName { get; set; } = string.Empty;
    public string Stakeholders { get; set; } = string.Empty;
    public string Concerns { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public string PurposesJson { get; set; } = "[]";
    public string ContentsJson { get; set; } = "[]";
    public string ElementTypesJson { get; set; } = "[]";
    public string RelationshipTypesJson { get; set; } = "[]";
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
    public Guid? UpdatedByUserId { get; set; }

    public Tenant? Tenant { get; set; }
    public AppUser? UpdatedByUser { get; set; }
}

public sealed class ViewNode
{
    public Guid Id { get; set; }
    public Guid ViewId { get; set; }
    public Guid ElementId { get; set; }
    public Guid? ParentNodeId { get; set; }
    public double X { get; set; }
    public double Y { get; set; }
    public double Width { get; set; } = 180;
    public double Height { get; set; } = 80;

    public DiagramView? View { get; set; }
    public ModelElement? Element { get; set; }
    public ViewNode? ParentNode { get; set; }
    public ICollection<ViewNode> ChildNodes { get; set; } = new List<ViewNode>();
    public ICollection<ViewEdge> OutgoingEdges { get; set; } = new List<ViewEdge>();
    public ICollection<ViewEdge> IncomingEdges { get; set; } = new List<ViewEdge>();
}

public sealed class ViewEdge
{
    public Guid Id { get; set; }
    public Guid ViewId { get; set; }
    public Guid RelationshipId { get; set; }
    public Guid? SourceNodeId { get; set; }
    public Guid? SourceEdgeId { get; set; }
    public Guid? TargetNodeId { get; set; }
    public Guid? TargetEdgeId { get; set; }
    public string? SourceHandle { get; set; }
    public string? TargetHandle { get; set; }
    public string? WaypointsJson { get; set; }

    public DiagramView? View { get; set; }
    public ModelRelationship? Relationship { get; set; }
    public ViewNode? SourceNode { get; set; }
    public ViewNode? TargetNode { get; set; }
    public ViewEdge? SourceEdge { get; set; }
    public ViewEdge? TargetEdge { get; set; }
}

public sealed class ModelComment
{
    public Guid Id { get; set; }
    public Guid ProjectId { get; set; }
    public string TargetType { get; set; } = CommentTargetTypes.Element;
    public Guid TargetId { get; set; }
    public Guid? ParentCommentId { get; set; }
    public Guid AuthorUserId { get; set; }
    public string Body { get; set; } = string.Empty;
    public bool IsResolved { get; set; }
    public DateTime? ResolvedAt { get; set; }
    public Guid? ResolvedByUserId { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime? UpdatedAt { get; set; }

    public Project? Project { get; set; }
    public ModelComment? ParentComment { get; set; }
    public ICollection<ModelComment> Replies { get; set; } = new List<ModelComment>();
    public AppUser? AuthorUser { get; set; }
    public AppUser? ResolvedByUser { get; set; }
}

public sealed class PendingCommentNotification
{
    public Guid Id { get; set; }
    public Guid ProjectId { get; set; }
    public Guid CommentId { get; set; }
    public Guid RecipientUserId { get; set; }
    public string Reason { get; set; } = CommentNotificationReasons.ThreadReply;
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime ScheduledSendAt { get; set; } = DateTime.UtcNow;
    public DateTime? ProcessedAt { get; set; }

    public Project? Project { get; set; }
    public ModelComment? Comment { get; set; }
    public AppUser? RecipientUser { get; set; }
}

/// <summary>
/// In-app inbox entry for a mention / thread reply. Separate from <see cref="PendingCommentNotification"/>
/// (e-mail digest) so that the digest can be delayed or disabled without affecting the inbox.
/// </summary>
public sealed class InboxNotification
{
    public Guid Id { get; set; }
    public Guid RecipientUserId { get; set; }
    public Guid ProjectId { get; set; }
    public Guid CommentId { get; set; }
    public string Reason { get; set; } = CommentNotificationReasons.ThreadReply;
    public Guid ActorUserId { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime? ReadAt { get; set; }

    public Project? Project { get; set; }
    public ModelComment? Comment { get; set; }
    public AppUser? RecipientUser { get; set; }
    public AppUser? ActorUser { get; set; }
}

public sealed class ModelChatThread
{
    public Guid Id { get; set; }
    /// <summary>Null for tenant-wide threads (chat on the home page); set for workspace threads (studio chat).</summary>
    public Guid? ProjectId { get; set; }
    public Guid TenantId { get; set; }
    public Guid UserId { get; set; }
    public string Title { get; set; } = "Neuer Modell-Chat";
    public bool AllowMutations { get; set; } = true;
    public string? PreferredProvider { get; set; }
    public string? PreferredModelId { get; set; }
    public string? ReasoningEffort { get; set; }
    /// <summary>Audience override for this thread. Null means the personal default of the user (<see cref="AppUser.AiAudience"/>).</summary>
    public string? AiAudience { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;

    public Project? Project { get; set; }
    public AppUser? User { get; set; }
    public ICollection<ModelChatMessage> Messages { get; set; } = new List<ModelChatMessage>();
}

public sealed class ModelChatMessage
{
    public Guid Id { get; set; }
    public Guid ThreadId { get; set; }
    public string Role { get; set; } = "user"; // "user" | "assistant"
    public string Content { get; set; } = string.Empty;
    public string? ThinkingContent { get; set; }
    public string? ModelLabel { get; set; }
    public string? ToolCallsJson { get; set; }
    /// <summary>References (projectId, entityKind, entityId, reason) of presented entity cards; resolved live on read.</summary>
    public string? CardsJson { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    public ModelChatThread? Thread { get; set; }
}

public sealed class AiProviderConfig
{
    public Guid Id { get; set; }
    public string Provider { get; set; } = string.Empty; // "OpenAI" | "Anthropic" | "Gemini"
    public string EncryptedApiKey { get; set; } = string.Empty;
    public string ApiKeyHint { get; set; } = string.Empty;
    public bool IsEnabled { get; set; } = true;
    public string? CachedModelsJson { get; set; }
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;

    public ICollection<AiEnabledModel> EnabledModels { get; set; } = new List<AiEnabledModel>();
}

public sealed class AiEnabledModel
{
    public Guid Id { get; set; }
    public Guid ProviderConfigId { get; set; }
    public string Provider { get; set; } = string.Empty;
    public string ModelId { get; set; } = string.Empty;
    public string DisplayName { get; set; } = string.Empty;
    public bool SupportsThinking { get; set; }
    public bool IsDefault { get; set; }
    public int SortOrder { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    public AiProviderConfig? ProviderConfig { get; set; }
}

public sealed class PersonalAccessToken
{
    public Guid TenantId { get; set; }
    public Guid Id { get; set; }
    public Guid UserId { get; set; }
    public string Name { get; set; } = string.Empty;
    public string TokenHash { get; set; } = string.Empty;
    public string TokenHint { get; set; } = string.Empty;
    public string Scopes { get; set; } = McpScopes.Read;
    public Guid? ScopedProjectId { get; set; }
    public DateTime? ExpiresAt { get; set; }
    public DateTime? LastUsedAt { get; set; }
    public DateTime? RevokedAt { get; set; }
    public Guid? RevokedByUserId { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    public AppUser? User { get; set; }
    public Project? ScopedProject { get; set; }
    public AppUser? RevokedByUser { get; set; }
}

public sealed class PortfolioConfig
{
    public Guid ProjectId { get; set; }
    public decimal BusinessThreshold { get; set; } = PortfolioDefaults.DefaultThreshold;
    public decimal TechnicalThreshold { get; set; } = PortfolioDefaults.DefaultThreshold;
    public string InvestLabel { get; set; } = PortfolioDefaults.InvestLabel;
    public string MigrateLabel { get; set; } = PortfolioDefaults.MigrateLabel;
    public string SustainLabel { get; set; } = PortfolioDefaults.SustainLabel;
    public string RetireLabel { get; set; } = PortfolioDefaults.RetireLabel;
    public string InvestBgColor { get; set; } = PortfolioDefaults.InvestBgColor;
    public string InvestPointColor { get; set; } = PortfolioDefaults.InvestPointColor;
    public string MigrateBgColor { get; set; } = PortfolioDefaults.MigrateBgColor;
    public string MigratePointColor { get; set; } = PortfolioDefaults.MigratePointColor;
    public string SustainBgColor { get; set; } = PortfolioDefaults.SustainBgColor;
    public string SustainPointColor { get; set; } = PortfolioDefaults.SustainPointColor;
    public string RetireBgColor { get; set; } = PortfolioDefaults.RetireBgColor;
    public string RetirePointColor { get; set; } = PortfolioDefaults.RetirePointColor;
    public string DefaultSizeProperty { get; set; } = PortfolioSizeProperties.None;
    public string DefaultColorProperty { get; set; } = PortfolioColorProperties.EffectiveRecommendation;
    public string? VisiblePropertiesJson { get; set; }
    public string CurrencyCode { get; set; } = PortfolioDefaults.DefaultCurrencyCode;
    public int? ReviewIntervalMonths { get; set; } = PortfolioDefaults.DefaultReviewIntervalMonths;
    public Guid? ActivePlateauElementId { get; set; }
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
    public Guid? UpdatedByUserId { get; set; }

    public Project? Project { get; set; }
    public ModelElement? ActivePlateauElement { get; set; }
    public AppUser? UpdatedByUser { get; set; }
}

public sealed class PortfolioCriterion
{
    public Guid Id { get; set; }
    public Guid ProjectId { get; set; }
    public string Dimension { get; set; } = PortfolioDimensions.Business;
    public string Name { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public decimal Weight { get; set; } = 1.0m;
    public int SortOrder { get; set; }

    public Project? Project { get; set; }
    public ICollection<ApplicationCriterionScore> Scores { get; set; } = new List<ApplicationCriterionScore>();
}

public sealed class ApplicationAssessment
{
    public Guid Id { get; set; }
    public Guid ProjectId { get; set; }
    public Guid ElementId { get; set; }
    public string? ManualRecommendation { get; set; }
    public string ManualJustification { get; set; } = string.Empty;
    public DateTime? ManualUpdatedAt { get; set; }
    public Guid? ManualUpdatedByUserId { get; set; }
    public decimal? AnnualOperatingCost { get; set; }
    public string? BusinessCriticality { get; set; }
    public string? LifecycleStatus { get; set; }
    public string OrganizationalUnit { get; set; } = string.Empty;
    public string ApplicationCategory { get; set; } = string.Empty;
    /// <summary>
    /// Legacy free-text owner (pre <see cref="ModelElement.OwnerUserId"/>). No longer written by the API;
    /// kept read-only as a hint for values the ownership backfill could not resolve to a project member.
    /// </summary>
    public string Owner { get; set; } = string.Empty;
    public DateOnly? EndOfLifeDate { get; set; }
    public DateOnly? ActualIntroductionDate { get; set; }
    public DateOnly? ActualRetirementDate { get; set; }
    public DateOnly? PlannedIntroductionStartDate { get; set; }
    public DateOnly? PlannedGoLiveDate { get; set; }
    public DateOnly? PlannedPhaseOutStartDate { get; set; }
    public DateOnly? PlannedRetirementDate { get; set; }
    public bool RetiredWithoutSuccessor { get; set; }
    public DateTime? LastAssessedAt { get; set; }
    public Guid? LastAssessedByUserId { get; set; }
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;

    public Project? Project { get; set; }
    public ModelElement? Element { get; set; }
    public AppUser? ManualUpdatedByUser { get; set; }
    public AppUser? LastAssessedByUser { get; set; }
    public ICollection<ApplicationCriterionScore> CriterionScores { get; set; } = new List<ApplicationCriterionScore>();
}

public sealed class ApplicationPlateauStatus
{
    public Guid Id { get; set; }
    public Guid ProjectId { get; set; }
    public Guid ElementId { get; set; }
    public Guid PlateauElementId { get; set; }
    public string TargetStatus { get; set; } = PortfolioTargetStatuses.InTarget;
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
    public Guid? UpdatedByUserId { get; set; }

    public Project? Project { get; set; }
    public ModelElement? Element { get; set; }
    public ModelElement? PlateauElement { get; set; }
    public AppUser? UpdatedByUser { get; set; }
}

public sealed class ApplicationExceptionRecord
{
    public Guid Id { get; set; }
    public Guid ProjectId { get; set; }
    public Guid ElementId { get; set; }
    public string Title { get; set; } = string.Empty;
    public string Rationale { get; set; } = string.Empty;
    public DateOnly? ExpiresAt { get; set; }
    public Guid? LinkedElementId { get; set; }
    public DateOnly? ClosedAt { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public Guid? CreatedByUserId { get; set; }
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
    public Guid? UpdatedByUserId { get; set; }

    public Project? Project { get; set; }
    public ModelElement? Element { get; set; }
    public ModelElement? LinkedElement { get; set; }
    public AppUser? CreatedByUser { get; set; }
    public AppUser? UpdatedByUser { get; set; }
}

public sealed class ApplicationSuccessionRecord
{
    public Guid Id { get; set; }
    public Guid ProjectId { get; set; }
    public Guid PredecessorElementId { get; set; }
    public Guid SuccessorElementId { get; set; }
    public string Scope { get; set; } = string.Empty;
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public Guid? CreatedByUserId { get; set; }
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
    public Guid? UpdatedByUserId { get; set; }

    public Project? Project { get; set; }
    public ModelElement? PredecessorElement { get; set; }
    public ModelElement? SuccessorElement { get; set; }
    public AppUser? CreatedByUser { get; set; }
    public AppUser? UpdatedByUser { get; set; }
}

public sealed class ApplicationCriterionScore
{
    public Guid Id { get; set; }
    public Guid AssessmentId { get; set; }
    public Guid CriterionId { get; set; }
    public int Score { get; set; }

    public ApplicationAssessment? Assessment { get; set; }
    public PortfolioCriterion? Criterion { get; set; }
}

public sealed class PortfolioHistoryEntry
{
    public Guid Id { get; set; }
    public Guid ProjectId { get; set; }
    public Guid? ElementId { get; set; }
    public string ElementTitleSnapshot { get; set; } = string.Empty;
    public string ChangeType { get; set; } = PortfolioHistoryChangeTypes.ScoresUpdated;
    public DateTime ChangedAt { get; set; } = DateTime.UtcNow;
    public Guid? ChangedByUserId { get; set; }
    public string ChangedByDisplayName { get; set; } = string.Empty;
    public string Summary { get; set; } = string.Empty;
    public string PreviousValueJson { get; set; } = "{}";
    public string NewValueJson { get; set; } = "{}";
    public string? Justification { get; set; }

    public Project? Project { get; set; }
    public ModelElement? Element { get; set; }
    public AppUser? ChangedByUser { get; set; }
}

/// <summary>
/// Synchronization point documented on an ArchiMate Implementation Event: the planned plateau transition
/// (source -> target), optional target date, approver and acceptance criteria.
/// </summary>
public sealed class SynchronizationPoint
{
    public Guid Id { get; set; }
    public Guid ProjectId { get; set; }
    public Guid ElementId { get; set; }
    public Guid SourcePlateauElementId { get; set; }
    public Guid TargetPlateauElementId { get; set; }
    public DateOnly? TargetDate { get; set; }
    public Guid? ApproverUserId { get; set; }
    public string ApproverName { get; set; } = string.Empty;
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
    public Guid? UpdatedByUserId { get; set; }

    public Project? Project { get; set; }
    public ModelElement? Element { get; set; }
    public ModelElement? SourcePlateauElement { get; set; }
    public ModelElement? TargetPlateauElement { get; set; }
    public AppUser? ApproverUser { get; set; }
    public AppUser? UpdatedByUser { get; set; }
    public ICollection<SynchronizationPointCriterion> Criteria { get; set; } = new List<SynchronizationPointCriterion>();
}

public sealed class SynchronizationPointCriterion
{
    public Guid Id { get; set; }
    public Guid SynchronizationPointId { get; set; }
    public Guid ProjectId { get; set; }
    public string Condition { get; set; } = string.Empty;
    public Guid? ResponsibleTeamId { get; set; }
    public Guid? ResponsibleUserId { get; set; }
    public string ResponsibleName { get; set; } = string.Empty;
    public Guid? DeliverableElementId { get; set; }
    public string AcceptanceNote { get; set; } = string.Empty;
    public bool IsFulfilled { get; set; }
    public DateTime? ConfirmedAt { get; set; }
    public Guid? ConfirmedByUserId { get; set; }
    public string ConfirmedByDisplayNameSnapshot { get; set; } = string.Empty;
    public int SortOrder { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;

    public SynchronizationPoint? SynchronizationPoint { get; set; }
    public Project? Project { get; set; }
    public Team? ResponsibleTeam { get; set; }
    public AppUser? ResponsibleUser { get; set; }
    public ModelElement? DeliverableElement { get; set; }
    public AppUser? ConfirmedByUser { get; set; }
}

public sealed class CapabilityAssessment
{
    public Guid Id { get; set; }
    public Guid ProjectId { get; set; }
    public Guid ElementId { get; set; }
    public string? DomainRole { get; set; }
    public string? Differentiation { get; set; }
    public string? PaceLayer { get; set; }
    public string? SourcingStrategy { get; set; }
    public int? StrategicImportance { get; set; }
    public int? ProcessMaturity { get; set; }
    public int? TargetProcessMaturity { get; set; }
    public int? DataQualityMaturity { get; set; }
    public int? TargetDataQualityMaturity { get; set; }
    public int? SkillsPeopleMaturity { get; set; }
    public int? TargetSkillsPeopleMaturity { get; set; }
    public int? AutomationMaturity { get; set; }
    public int? TargetAutomationMaturity { get; set; }
    public int? MeasurabilityMaturity { get; set; }
    public int? TargetMeasurabilityMaturity { get; set; }
    public int? TechnologyMaturityOverride { get; set; }
    public int? TargetTechnologyMaturity { get; set; }
    public DateTime? LastAssessedAt { get; set; }
    public Guid? LastAssessedByUserId { get; set; }
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;

    public Project? Project { get; set; }
    public ModelElement? Element { get; set; }
    public AppUser? LastAssessedByUser { get; set; }
}

public sealed class CapabilityPlateauDecision
{
    public Guid Id { get; set; }
    public Guid ProjectId { get; set; }
    public Guid ElementId { get; set; }
    public Guid PlateauElementId { get; set; }
    public string Decision { get; set; } = CapabilityPlateauDecisions.Keep;
    public string Rationale { get; set; } = string.Empty;
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
    public Guid? UpdatedByUserId { get; set; }

    public Project? Project { get; set; }
    public ModelElement? Element { get; set; }
    public ModelElement? PlateauElement { get; set; }
    public AppUser? UpdatedByUser { get; set; }
}
