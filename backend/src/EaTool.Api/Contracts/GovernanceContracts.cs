namespace EaTool.Api.Contracts;

public static class QualitySeverities
{
    public const string Error = "Error";
    public const string Warning = "Warning";
    public const string Info = "Info";
}

public static class QualityLevels
{
    public const string Good = "Good";
    public const string NeedsAttention = "NeedsAttention";
    public const string Critical = "Critical";
}

/// <summary>Client hint describing how a quality issue can be fixed directly from the owner cockpit.</summary>
public static class QualityQuickFixKinds
{
    public const string AssignOwner = "AssignOwner";
    public const string EditDescription = "EditDescription";
    public const string MarkReviewed = "MarkReviewed";
    public const string ApplicationAssessment = "ApplicationAssessment";
    public const string ApplicationMetadata = "ApplicationMetadata";
    public const string ApplicationStewardship = "ApplicationStewardship";
    public const string TechnologyGovernance = "TechnologyGovernance";
    public const string CapabilityPortfolio = "CapabilityPortfolio";
    public const string DataGovernance = "DataGovernance";
    public const string EditViewStatus = "EditViewStatus";
    public const string OpenModel = "OpenModel";
}

public static class OwnedEntityKinds
{
    public const string Element = "Element";
    public const string View = "View";
}

public sealed record QualityIssueDto(
    string Code,
    string Severity,
    string Message,
    string? QuickFixKind = null);

public sealed record OwnedEntityItemDto(
    string EntityKind,
    Guid EntityId,
    Guid ProjectId,
    Guid PackageId,
    string PackagePath,
    string Title,
    string TypeKey,
    string Category,
    string Description,
    Guid? OwnerUserId,
    string? OwnerDisplayName,
    int QualityScore,
    string QualityLevel,
    IReadOnlyList<QualityIssueDto> Issues,
    DateOnly? LastReviewedAt,
    string? LastReviewedByDisplayName,
    bool CanEdit,
    bool CanAssignOwner,
    string? ViewStatus = null,
    int? NodeCount = null,
    DateOnly? VendorSupportEndDate = null,
    string? TechnologyStandardStatus = null,
    Guid? EffectiveOwnerTeamId = null,
    string? ProjectName = null,
    string? TeamName = null,
    string? DataClassification = null,
    bool? DataContainsPersonalData = null);

public sealed record OwnershipKpiDto(
    int TotalEntities,
    int AverageQuality,
    int UnassignedEntities,
    int CriticalEntities,
    int MyEntities,
    int MyAverageQuality,
    int MyOverdueReviews,
    int MyOpenIssues);

public sealed record OwnerDistributionItemDto(
    Guid? OwnerUserId,
    string DisplayName,
    int EntityCount,
    int AverageQuality,
    int CriticalCount);

public sealed record ProjectOwnershipOverviewDto(
    Guid ProjectId,
    DateTime GeneratedAt,
    int ReviewIntervalMonths,
    OwnershipKpiDto Kpis,
    IReadOnlyList<OwnerDistributionItemDto> Owners,
    IReadOnlyList<OwnedEntityItemDto> Items);

public sealed record MyOwnedProjectRefDto(
    Guid ProjectId,
    string ProjectName,
    string TeamName,
    int EntityCount,
    int OpenIssueCount);

public sealed record MyOwnedEntitiesDto(
    DateTime GeneratedAt,
    int TotalCount,
    int CriticalCount,
    int OpenIssueCount,
    int AverageQuality,
    IReadOnlyList<MyOwnedProjectRefDto> Projects,
    IReadOnlyList<OwnedEntityItemDto> Items);
