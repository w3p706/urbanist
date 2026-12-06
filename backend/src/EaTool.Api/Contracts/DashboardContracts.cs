namespace EaTool.Api.Contracts;

public static class DashboardScopes
{
    public const string Tenant = "tenant";
    public const string Team = "team";
    public const string Mine = "mine";

    public static string Normalize(string? value) => value?.Trim().ToLowerInvariant() switch
    {
        Team => Team,
        Mine => Mine,
        _ => Tenant
    };
}

public static class DashboardTrafficLights
{
    public const string Green = "green";
    public const string Yellow = "yellow";
    public const string Red = "red";
    public const string None = "none";
}

public static class DashboardCategories
{
    public const string Portfolio = "portfolio";
    public const string Transformation = "transformation";
    public const string Risk = "risk";
    public const string Governance = "governance";
}

/// <summary>Filter of the tenant overview (query parameters of GET, body of the briefing POST).</summary>
public sealed record DashboardFilterRequest(
    string? Scope = null,
    Guid? TeamId = null,
    Guid? ProjectId = null,
    Guid? PlateauId = null);

public sealed record DashboardFilterDto(string Scope, Guid? TeamId, Guid? ProjectId, Guid? PlateauId);

public sealed record DashboardTeamOptionDto(Guid Id, string Name);

public sealed record DashboardWorkspaceOptionDto(Guid Id, string Name, string TeamName);

public sealed record DashboardPlateauOptionDto(Guid ElementId, string Title);

public sealed record DashboardTimeCountsDto(int Invest, int Migrate, int Sustain, int Retire, int Unclassified);

/// <summary>Annual operating cost per currency. Currencies are never converted into each other.</summary>
public sealed record DashboardCostDto(
    string CurrencyCode,
    decimal TotalCost,
    decimal CostAtRisk,
    int ApplicationsWithCost);

public sealed record DashboardApplicationDto(
    Guid ProjectId,
    string ProjectName,
    Guid ElementId,
    string Title,
    string Recommendation,
    string? BusinessCriticality,
    decimal? AnnualOperatingCost,
    string CurrencyCode,
    bool AtRisk,
    decimal? TotalAnnualCost = null);

public sealed record DashboardPortfolioDto(
    int TotalApplications,
    DashboardTimeCountsDto Time,
    IReadOnlyList<DashboardCostDto> Costs,
    int UncoveredCapabilities,
    int RedundantCapabilities,
    int InTarget,
    int Transition,
    int OutOfTarget,
    int NoTargetStatus,
    int ApplicationsNeedingMaintenance,
    IReadOnlyList<DashboardApplicationDto> Applications);

public sealed record DashboardSyncPointsDto(
    int Total,
    int Overdue,
    int Open,
    int CriteriaTotal,
    int CriteriaFulfilled);

public sealed record DashboardSuccessionsDto(
    int Replaced,
    int WithoutSuccessor,
    int OpenSuccession,
    int Gaps,
    int IncompleteDates);

public sealed record DashboardExceptionsDto(int Open, int Expired, int ExpiringSoon);

public sealed record DashboardTransformationDto(
    DashboardSyncPointsDto SyncPoints,
    DashboardSuccessionsDto Successions,
    DashboardExceptionsDto Exceptions);

public sealed record DashboardRuleDto(
    string RuleId,
    string Category,
    string Title,
    int WorkspacesAffected,
    int ErrorCount,
    int WarningCount);

public sealed record DashboardRiskDto(
    int SpofCount,
    int SpofWithSlaCount,
    decimal SlaDowntimeBudgetHours,
    int TechSupportExpired,
    int TechSupportExpiringSoon,
    int ConsistencyErrors,
    int ConsistencyWarnings,
    IReadOnlyList<DashboardRuleDto> Rules);

public sealed record DashboardGovernanceDto(
    int TotalEntities,
    int AverageQuality,
    string QualityLight,
    int Good,
    int NeedsAttention,
    int Critical,
    int MissingOwner,
    int InactiveOwner,
    int OverdueReviews,
    int EmptyViews,
    int NotApprovedViews);

public sealed record DashboardWorkspaceHealthDto(
    Guid ProjectId,
    string Name,
    string TeamName,
    int ApplicationCount,
    int EntityCount,
    int AverageQuality,
    string Portfolio,
    string Transformation,
    string Risk,
    string Governance,
    int Errors,
    int Warnings,
    IReadOnlyDictionary<string, int> Counts);

/// <summary>
/// One concrete finding. <c>Drilldown</c> is the target in the studio as <c>area/tab?query</c>
/// (e.g. <c>quality/ownership?issue=MISSING_OWNER</c>); the frontend turns it into a route.
/// </summary>
public sealed record DashboardFindingDto(
    string Category,
    string Severity,
    string Code,
    string Message,
    Guid ProjectId,
    string ProjectName,
    Guid? ElementId,
    string? ElementTitle,
    string Drilldown);

public sealed record TenantDashboardDto(
    DateTime GeneratedAt,
    DashboardFilterDto Filter,
    int WorkspaceCount,
    IReadOnlyList<DashboardTeamOptionDto> Teams,
    IReadOnlyList<DashboardWorkspaceOptionDto> Workspaces,
    IReadOnlyList<DashboardPlateauOptionDto> Plateaus,
    DashboardPortfolioDto Portfolio,
    DashboardTransformationDto Transformation,
    DashboardRiskDto Risk,
    DashboardGovernanceDto Governance,
    IReadOnlyList<DashboardWorkspaceHealthDto> WorkspaceHealth,
    IReadOnlyList<DashboardFindingDto> Findings,
    IReadOnlyList<InboxItemDto> Actions);

public sealed record DashboardBriefingDto(string Markdown, DateTime GeneratedAt, string Model);
