using System.Text.Json;

namespace EaTool.Api.Contracts;

public sealed record ImportErrorDto(
    string JsonPath,
    string? EntityId,
    string Message);

public sealed record ImportResultDto(
    int ModelRootsImported,
    int PackagesImported,
    int ElementsImported,
    int RelationshipsImported,
    int ViewsImported,
    int NodesImported,
    int EdgesImported,
    IReadOnlyList<string>? Warnings = null);

public sealed record ImportErrorResponse(
    string Message,
    IReadOnlyList<ImportErrorDto> Errors);

public sealed class ImportPayload
{
    public string SchemaVersion { get; set; } = string.Empty;
    public ImportMetadata? Metadata { get; set; }
    public List<ImportModelRoot> ModelRoots { get; set; } = new();
    public List<ImportPackage> Packages { get; set; } = new();
    public List<ImportElement> Elements { get; set; } = new();
    public List<ImportRelationship> Relationships { get; set; } = new();
    public List<ImportView> Views { get; set; } = new();
    public List<ImportViewpoint>? Viewpoints { get; set; }
    public Guid? DefaultViewId { get; set; }
    public ImportApplicationPortfolio? ApplicationPortfolio { get; set; }
    public ImportCapabilityPortfolio? CapabilityPortfolio { get; set; }
    public List<ImportSynchronizationPoint>? SynchronizationPoints { get; set; }
}

public sealed class ImportMetadata
{
    public string? SourceSystem { get; set; }
    public string? ExportedAt { get; set; }
    public string? Description { get; set; }
}

public sealed class ImportModelRoot
{
    public Guid Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public string Notation { get; set; } = string.Empty;
    public int SortOrder { get; set; }
}

public sealed class ImportPackage
{
    public Guid Id { get; set; }
    public Guid ModelRootId { get; set; }
    public Guid? ParentPackageId { get; set; }
    public string Name { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public int SortOrder { get; set; }
    public string? OwnerTeamName { get; set; }
}

public sealed class ImportElement
{
    public Guid Id { get; set; }
    public Guid PackageId { get; set; }
    public string ElementType { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;
    public string Alias { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public string Notes { get; set; } = string.Empty;
    public string? ExternalUrl { get; set; }
    public List<ElementTagDto> Tags { get; set; } = new();
    public string? Stereotype { get; set; }
    public List<string>? Attributes { get; set; }
    public List<string>? Operations { get; set; }
    public string? BpmnEventDefinition { get; set; }
    public bool? BpmnIsInterrupting { get; set; }
    public string? BpmnLoopCharacteristic { get; set; }
    public bool? BpmnIsForCompensation { get; set; }
    public bool? BpmnIsAdHoc { get; set; }
    public bool? BpmnIsExpanded { get; set; }
    public bool? BpmnIsCollection { get; set; }
    public string? BpmnDataState { get; set; }
    public string? VendorSupportEndDate { get; set; }
    public string? TechnologyStandardStatus { get; set; }
    public decimal? TechnologyAnnualCost { get; set; }
    public string? LastReviewedAt { get; set; }
    public string? Owner { get; set; }
    public string? OwnerEmail { get; set; }
    public string? DataStewardEmail { get; set; }
    public string? LastReviewedByEmail { get; set; }
    public ImportDataGovernance? DataGovernance { get; set; }
}

/// <summary>Data-governance attributes of a Business Object / Data Object (owner and steward are not exported).</summary>
public sealed class ImportDataGovernance
{
    public string? Granularity { get; set; }
    public string? Classification { get; set; }
    public bool? ContainsPersonalData { get; set; }
    public bool? IsSensitive { get; set; }
    public string? SensitiveCategory { get; set; }
    public string? LegalBasis { get; set; }
    public int? RetentionMonths { get; set; }
    public string? RetentionTrigger { get; set; }
    public string? DeletionMechanism { get; set; }
    public string? Residency { get; set; }
    public string? Confidentiality { get; set; }
    public string? Integrity { get; set; }
    public string? Availability { get; set; }
    public Guid? SystemOfRecordElementId { get; set; }
}

public sealed class ImportRelationship
{
    public Guid Id { get; set; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public Guid? SourceElementId { get; set; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public Guid? SourceRelationshipId { get; set; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public Guid? TargetElementId { get; set; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public Guid? TargetRelationshipId { get; set; }
    public string RelationshipType { get; set; } = string.Empty;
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
    public bool? IsSystemOfRecord { get; set; }
    public List<Guid>? ExchangedObjectIds { get; set; }
}

public sealed class ImportViewpoint
{
    public Guid Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public string? Stakeholders { get; set; }
    public string? Concerns { get; set; }
    public string? Description { get; set; }
    public List<string>? Purposes { get; set; }
    public List<string>? Contents { get; set; }
    public List<string> ElementTypes { get; set; } = [];
    public List<string> RelationshipTypes { get; set; } = [];
}

public sealed class ImportView
{
    public Guid Id { get; set; }
    public Guid? ViewpointId { get; set; }
    public Guid PackageId { get; set; }
    public string Name { get; set; } = string.Empty;
    public string ViewType { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public string? Status { get; set; }
    public bool? IsLocked { get; set; }
    public string? Owner { get; set; }
    public string? OwnerEmail { get; set; }
    public List<ImportViewNode> Nodes { get; set; } = new();
    public List<ImportViewEdge> Edges { get; set; } = new();
}

public sealed class ImportViewNode
{
    public Guid Id { get; set; }
    public Guid ElementId { get; set; }
    public Guid? ParentNodeId { get; set; }
    public double X { get; set; }
    public double Y { get; set; }
    public double Width { get; set; }
    public double Height { get; set; }
}

public sealed class ImportViewEdge
{
    public Guid Id { get; set; }
    public Guid RelationshipId { get; set; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public Guid? SourceNodeId { get; set; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public Guid? SourceEdgeId { get; set; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public Guid? TargetNodeId { get; set; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public Guid? TargetEdgeId { get; set; }
    public string? SourceHandle { get; set; }
    public string? TargetHandle { get; set; }
    public List<EdgeWaypointDto>? Waypoints { get; set; }
}

public sealed class ImportApplicationPortfolio
{
    public ImportPortfolioConfig Config { get; set; } = new();
    public List<ImportPortfolioAssessment> Assessments { get; set; } = new();
}

public sealed class ImportPortfolioConfig
{
    public decimal BusinessThreshold { get; set; } = 3.0m;
    public decimal TechnicalThreshold { get; set; } = 3.0m;
    public PortfolioCategoryStyleDto? Invest { get; set; }
    public PortfolioCategoryStyleDto? Migrate { get; set; }
    public PortfolioCategoryStyleDto? Sustain { get; set; }
    public PortfolioCategoryStyleDto? Retire { get; set; }
    public string? DefaultSizeProperty { get; set; }
    public string? DefaultColorProperty { get; set; }
    public List<string>? VisibleProperties { get; set; }
    public string? CurrencyCode { get; set; }
    public int? ReviewIntervalMonths { get; set; }
    public Guid? ActivePlateauElementId { get; set; }
    public List<ImportPortfolioCriterion> Criteria { get; set; } = new();
}

public sealed class ImportPortfolioCriterion
{
    public Guid Id { get; set; }
    public string Dimension { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public decimal Weight { get; set; } = 1.0m;
    public int SortOrder { get; set; }
}

public sealed class ImportPortfolioCriterionScore
{
    public Guid CriterionId { get; set; }
    public int Score { get; set; }
}

public sealed class ImportPortfolioPlateauStatus
{
    public Guid PlateauElementId { get; set; }
    public string TargetStatus { get; set; } = string.Empty;
}

public sealed class ImportPortfolioException
{
    public Guid? Id { get; set; }
    public string Title { get; set; } = string.Empty;
    public string Rationale { get; set; } = string.Empty;
    public string? ExpiresAt { get; set; }
    public Guid? LinkedElementId { get; set; }
    public string? ClosedAt { get; set; }
}

public sealed class ImportPortfolioAssessment
{
    public Guid ElementId { get; set; }
    public List<ImportPortfolioCriterionScore> Scores { get; set; } = new();
    public string? ManualRecommendation { get; set; }
    public string ManualJustification { get; set; } = string.Empty;
    public decimal? AnnualOperatingCost { get; set; }
    public string? BusinessCriticality { get; set; }
    public string? LifecycleStatus { get; set; }
    public string OrganizationalUnit { get; set; } = string.Empty;
    public string ApplicationCategory { get; set; } = string.Empty;
    public string Owner { get; set; } = string.Empty;
    public string? EndOfLifeDate { get; set; }
    public string? ActualIntroductionDate { get; set; }
    public string? ActualRetirementDate { get; set; }
    public string? LastAssessedAt { get; set; }
    public string? PlannedIntroductionStartDate { get; set; }
    public string? PlannedGoLiveDate { get; set; }
    public string? PlannedPhaseOutStartDate { get; set; }
    public string? PlannedRetirementDate { get; set; }
    public bool? RetiredWithoutSuccessor { get; set; }
    public List<ImportPortfolioPlateauStatus>? PlateauStatuses { get; set; }
    public List<ImportPortfolioException>? Exceptions { get; set; }
    public List<ImportPortfolioSuccession>? Successors { get; set; }
}

public sealed class ImportPortfolioSuccession
{
    public Guid? Id { get; set; }
    public Guid SuccessorElementId { get; set; }
    public string? Scope { get; set; }
}

public sealed class ImportSynchronizationPoint
{
    public Guid? Id { get; set; }
    public Guid ElementId { get; set; }
    public Guid SourcePlateauElementId { get; set; }
    public Guid TargetPlateauElementId { get; set; }
    public string? TargetDate { get; set; }
    public string? Approver { get; set; }
    public List<ImportSynchronizationPointCriterion> Criteria { get; set; } = new();
}

public sealed class ImportSynchronizationPointCriterion
{
    public Guid? Id { get; set; }
    public string Condition { get; set; } = string.Empty;
    public string? Responsible { get; set; }
    public Guid? DeliverableElementId { get; set; }
    public string AcceptanceNote { get; set; } = string.Empty;
    public bool IsFulfilled { get; set; }
    public string? ConfirmedAt { get; set; }
    public string? ConfirmedByDisplayName { get; set; }
}

public sealed class ImportCapabilityPortfolio
{
    public List<ImportCapabilityAssessment> Assessments { get; set; } = new();
}

public sealed class ImportCapabilityAssessment
{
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
    public string? LastAssessedAt { get; set; }
    public List<ImportCapabilityPlateauDecision>? PlateauDecisions { get; set; }
}

public sealed class ImportCapabilityPlateauDecision
{
    public Guid PlateauElementId { get; set; }
    public string Decision { get; set; } = string.Empty;
    public string Rationale { get; set; } = string.Empty;
}

// --- View-level interchange format (ea-view-v1) ---

public sealed class ExternalEntityRefDto
{
    public Guid Id { get; set; }
    public string ElementType { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;
}

public sealed class ViewImportMetadata
{
    public string? SourceSystem { get; set; }
    public string? ExportedAt { get; set; }
    public string? SourceWorkspaceName { get; set; }
    public string? Description { get; set; }
}

public sealed class ViewImportView
{
    public Guid Id { get; set; }
    public Guid? ViewpointId { get; set; }
    public ImportViewpoint? Viewpoint { get; set; }
    public string Name { get; set; } = string.Empty;
    public string ViewType { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public string? Status { get; set; }
    public bool? IsLocked { get; set; }
    public string? Owner { get; set; }
    public string? OwnerEmail { get; set; }
    public List<ImportViewNode> Nodes { get; set; } = new();
    public List<ImportViewEdge> Edges { get; set; } = new();
}

public sealed class ViewImportElement
{
    public Guid Id { get; set; }
    public string ElementType { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;
    public string Alias { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public string Notes { get; set; } = string.Empty;
    public string? ExternalUrl { get; set; }
    public List<ElementTagDto> Tags { get; set; } = new();
    public string? Stereotype { get; set; }
    public List<string>? Attributes { get; set; }
    public List<string>? Operations { get; set; }
    public string? BpmnEventDefinition { get; set; }
    public bool? BpmnIsInterrupting { get; set; }
    public string? BpmnLoopCharacteristic { get; set; }
    public bool? BpmnIsForCompensation { get; set; }
    public bool? BpmnIsAdHoc { get; set; }
    public bool? BpmnIsExpanded { get; set; }
    public bool? BpmnIsCollection { get; set; }
    public string? BpmnDataState { get; set; }
    public string? VendorSupportEndDate { get; set; }
    public string? TechnologyStandardStatus { get; set; }
    public decimal? TechnologyAnnualCost { get; set; }
    public string? LastReviewedAt { get; set; }
    public string? Owner { get; set; }
    public string? OwnerEmail { get; set; }
    public string? DataStewardEmail { get; set; }
    public string? LastReviewedByEmail { get; set; }
    public ImportDataGovernance? DataGovernance { get; set; }
    public ExternalEntityRefDto? SystemOfRecordRef { get; set; }
}

public sealed class ViewImportRelationship
{
    public Guid Id { get; set; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public Guid? SourceElementId { get; set; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public Guid? SourceRelationshipId { get; set; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public Guid? TargetElementId { get; set; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public Guid? TargetRelationshipId { get; set; }
    public string RelationshipType { get; set; } = string.Empty;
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
    public bool? IsSystemOfRecord { get; set; }
    public List<ExternalEntityRefDto>? ExchangedObjects { get; set; }
}

public sealed class ViewImportPayload
{
    public string Format { get; set; } = string.Empty;
    public string SchemaVersion { get; set; } = string.Empty;
    public ViewImportMetadata? Metadata { get; set; }
    public ViewImportView View { get; set; } = new();
    public List<ViewImportElement> Elements { get; set; } = new();
    public List<ViewImportRelationship> Relationships { get; set; } = new();
}

public sealed record ViewImportResultDto(
    Guid ViewId,
    string ViewName,
    int ElementsReused,
    int ElementsCreated,
    int RelationshipsReused,
    int RelationshipsCreated,
    int NodesImported,
    int EdgesImported,
    IReadOnlyList<string> Warnings);

// --- Atomic workspace creation from JSON (POST /api/projects/import) ---

public sealed record CreateProjectFromImportRequest(
    string Name,
    string? Description,
    Guid TeamId,
    JsonElement Model);

public sealed record CreateProjectFromImportResultDto(
    ProjectSummaryDto Project,
    ImportResultDto ImportResult);

// --- Tenant-level interchange format (urbanist-tenant-v1) ---

public sealed class TenantArchiveMetadata
{
    public string? SourceSystem { get; set; }
    public string? ExportedAt { get; set; }
}

public sealed class TenantArchiveHeader
{
    public Guid Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public bool IsActive { get; set; }
}

public sealed class TenantArchiveTeam
{
    public Guid Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
}

public sealed class TenantArchiveMember
{
    public Guid Id { get; set; }
    public string Email { get; set; } = string.Empty;
    public string? DisplayName { get; set; }
    public bool IsTenantAdmin { get; set; }
}

public sealed class TenantArchiveTeamMember
{
    public Guid TeamId { get; set; }
    public Guid UserId { get; set; }
    public string Role { get; set; } = string.Empty;
}

public sealed class TenantArchiveShare
{
    public Guid ProjectId { get; set; }
    public Guid TeamId { get; set; }
    public string Role { get; set; } = string.Empty;
}

public sealed class TenantArchivePackageOwnership
{
    public Guid PackageId { get; set; }
    public Guid TeamId { get; set; }
}

public sealed class TenantArchiveWorkspace
{
    public Guid Id { get; set; }
    public Guid TeamId { get; set; }
    public string Name { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public Guid? DefaultViewId { get; set; }
    public List<TenantArchivePackageOwnership>? PackageOwnerships { get; set; }
    public JsonElement Model { get; set; }
}

public sealed class TenantArchiveCatalogVersion
{
    public int Number { get; set; }
    public string Title { get; set; } = string.Empty;
    public string Alias { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public string Publisher { get; set; } = string.Empty;
    public string? PublishedByEmail { get; set; }
    public string PublishedAt { get; set; } = string.Empty;
    public string? Owner { get; set; }
    public string? StandardStatus { get; set; }
    public string? StrategicRecommendation { get; set; }
    public string? CapabilityDomainRole { get; set; }
    public string? CapabilityDifferentiation { get; set; }
    public int? CapabilityStrategicImportance { get; set; }
    public string? DataClassification { get; set; }
    public bool? DataContainsPersonalData { get; set; }
    public string? DataGranularity { get; set; }
}

public sealed class TenantArchiveCatalogEntry
{
    public Guid Id { get; set; }
    public Guid ProjectId { get; set; }
    public Guid SourceElementId { get; set; }
    public string Category { get; set; } = string.Empty;
    public string ElementType { get; set; } = string.Empty;
    public string? GlossaryKey { get; set; }
    public bool Deprecated { get; set; }
    public int Version { get; set; }
    public List<TenantArchiveCatalogVersion> Versions { get; set; } = new();
}

public sealed class TenantArchiveCatalogReference
{
    public Guid ProjectId { get; set; }
    public Guid ElementId { get; set; }
    public Guid CatalogEntryId { get; set; }
    public int CatalogVersion { get; set; }
    public bool CatalogDeprecated { get; set; }
    public string CatalogPublisher { get; set; } = string.Empty;
    public string? CatalogOwner { get; set; }
    public string? CatalogStandardStatus { get; set; }
    public string? CatalogStrategicRecommendation { get; set; }
    public string? CatalogCapabilityDomainRole { get; set; }
    public string? CatalogCapabilityDifferentiation { get; set; }
    public int? CatalogCapabilityStrategicImportance { get; set; }
    public string? CatalogDataClassification { get; set; }
    public bool? CatalogDataContainsPersonalData { get; set; }
    public string? CatalogDataGranularity { get; set; }
}

public sealed class TenantArchivePayload
{
    public string Format { get; set; } = string.Empty;
    public string? SchemaVersion { get; set; }
    public TenantArchiveMetadata? Metadata { get; set; }
    public TenantArchiveHeader Tenant { get; set; } = new();
    public List<TenantArchiveTeam> Teams { get; set; } = new();
    public List<TenantArchiveMember> Members { get; set; } = new();
    public List<TenantArchiveTeamMember> TeamMembers { get; set; } = new();
    public List<TenantArchiveShare> Shares { get; set; } = new();
    public List<TenantArchiveWorkspace> Workspaces { get; set; } = new();
    public List<ImportViewpoint>? Viewpoints { get; set; }
    public List<TenantArchiveCatalogEntry>? CatalogEntries { get; set; }
    public List<TenantArchiveCatalogReference>? CatalogReferences { get; set; }
}

public sealed record TenantImportResultDto(
    Guid Id,
    string Name,
    int TeamsImported,
    int MembersImported,
    int DisabledUsersCreated,
    IReadOnlyList<string> DisabledUserEmails,
    int WorkspacesImported,
    int CatalogEntriesImported,
    int CatalogReferencesRestored,
    IReadOnlyList<string> Warnings);

// --- ArchiMate Open Exchange Format (AMEFF) Import ---

public sealed record ImportWarningDto(
    string Code,
    string? XPath,
    string? ExternalId,
    string Message);

public sealed record ArchiMateImportResultDto(
    int ModelRootsImported,
    int PackagesImported,
    int ElementsImported,
    int RelationshipsImported,
    int ViewsImported,
    int NodesImported,
    int EdgesImported,
    int PackagesReused,
    int ElementsMatched,
    int ElementsUpdated,
    int RelationshipsMatched,
    int ViewsUpdated,
    int SkippedElements,
    int SkippedRelationships,
    int SkippedViews,
    int SkippedNodes,
    int SkippedEdges,
    bool DryRun,
    IReadOnlyList<ImportWarningDto> Warnings);

public sealed record TenantImportedWorkspaceDto(
    Guid ProjectId,
    string Name,
    ArchiMateImportResultDto Result);

public sealed record TenantArchiMateImportResultDto(
    bool DryRun,
    Guid TenantId,
    Guid TeamId,
    string WorkspaceMode,
    IReadOnlyList<TenantImportedWorkspaceDto> WorkspacesCreated,
    IReadOnlyList<ImportWarningDto> Warnings);
