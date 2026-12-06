namespace EaTool.Api.Contracts;

public static class ImpactAnalysisDirections
{
    public const string Downstream = "downstream";
    public const string Upstream = "upstream";
    /// <summary>Union of downstream and upstream traversal (each element keeps its closest direction).</summary>
    public const string Both = "both";

    public static string Normalize(string? value)
    {
        var trimmed = value?.Trim();
        if (string.Equals(trimmed, Upstream, StringComparison.OrdinalIgnoreCase)) return Upstream;
        if (string.Equals(trimmed, Both, StringComparison.OrdinalIgnoreCase)) return Both;
        return Downstream;
    }
}

public sealed record ImpactViewRefDto(
    Guid ViewId,
    string Name,
    string ViewType,
    string ShortCode);

public sealed record ImpactElementSummaryDto(
    Guid ElementId,
    string Title,
    string Alias,
    string ElementType,
    string Layer,
    string LayerLabel,
    Guid PackageId,
    string PackagePath,
    string? EffectiveRecommendation = null,
    string? BusinessCriticality = null,
    string? LifecycleStatus = null,
    decimal? AnnualOperatingCost = null,
    string? ActivePlateauTargetStatus = null,
    string? TechnologyStandardStatus = null,
    DateOnly? VendorSupportEndDate = null,
    decimal? SlaTargetPercent = null,
    IReadOnlyList<ImpactViewRefDto>? Views = null);

public sealed record SlaBudgetImpactDto(
    Guid ElementId,
    string ElementTitle,
    string ElementAlias,
    string ElementType,
    decimal TargetPercent,
    decimal MaxDowntimeHoursPerYear,
    decimal MaxDowntimeMinutesPerYear);

public sealed record ImpactAnalysisParametersDto(
    string Direction,
    int MaxDepth,
    bool IncludeInfluence,
    bool IncludeAssociations,
    bool OnlyActiveLifecycle,
    Guid? TargetElementId);

public sealed record ImpactAnalysisSummaryDto(
    int TotalAffectedElements,
    int MaxHopReached,
    int AffectedApplicationsCount,
    int TotalApplicationsPopulationCount,
    decimal AffectedApplicationsPercent,
    int AffectedCriticalApplicationsCount,
    decimal TotalAnnualCostAtRisk,
    string CurrencyCode,
    int AffectedProcessesCount,
    int TotalProcessesPopulationCount,
    int AffectedCapabilitiesCount,
    int TotalCapabilitiesPopulationCount,
    int ViolatedMotivationElementsCount,
    IReadOnlyList<SlaBudgetImpactDto> SlaImpacts);

public sealed record ImpactLayerSummaryDto(
    string LayerKey,
    string LayerLabel,
    int AffectedCount,
    int TotalPopulationCount,
    decimal AffectedPercentage,
    IReadOnlyList<Guid> AffectedElementIds);

public sealed record ImpactedElementDto(
    Guid ElementId,
    string Title,
    string Alias,
    string ElementType,
    string Layer,
    string LayerLabel,
    Guid PackageId,
    string PackagePath,
    int MinHop,
    string DerivedRelationship,
    string DerivedRelationshipLabel,
    string ImpactSeverity,
    string? EffectiveRecommendation,
    string? BusinessCriticality,
    string? LifecycleStatus,
    decimal? AnnualOperatingCost,
    string? ActivePlateauTargetStatus,
    string? TechnologyStandardStatus,
    DateOnly? VendorSupportEndDate,
    decimal? SlaTargetPercent,
    IReadOnlyList<Guid> PathElementIds,
    IReadOnlyList<Guid> PathRelationshipIds,
    IReadOnlyList<ImpactViewRefDto> Views);

public sealed record ImpactChainHopDto(
    int Hop,
    Guid SourceElementId,
    string SourceTitle,
    string SourceAlias,
    string SourceElementType,
    string SourceLayer,
    Guid RelationshipId,
    string RelationshipType,
    string RelationshipName,
    Guid TargetElementId,
    string TargetTitle,
    string TargetAlias,
    string TargetElementType,
    string TargetLayer,
    string DerivedWeakestLink,
    string DerivedWeakestLinkLabel,
    string Explanation);

public sealed record ImpactAnalysisResponseDto(
    Guid ProjectId,
    ImpactElementSummaryDto RootElement,
    string Direction,
    Guid? ActivePlateauElementId,
    string? ActivePlateauTitle,
    ImpactAnalysisParametersDto Parameters,
    ImpactAnalysisSummaryDto Summary,
    IReadOnlyList<ImpactLayerSummaryDto> LayerSummaries,
    IReadOnlyList<ImpactedElementDto> ImpactedElements,
    IReadOnlyList<Guid> ImpactedRelationshipIds,
    Guid? HighlightedTargetElementId,
    IReadOnlyList<ImpactChainHopDto> HighlightedChain,
    IReadOnlyList<LinkedImpactPathDto>? LinkedWorkspacePaths = null);

public sealed record LinkedImpactStepDto(Guid ProjectId, string Workspace, Guid ElementId, string Title, string? Via);
public sealed record LinkedImpactPathDto(IReadOnlyList<LinkedImpactStepDto> Steps);

// =========================================================================
// Model Consistency & Quality Check Contracts
// =========================================================================

public sealed record ConsistencyMetricsDto(
    int ElementCount,
    int RelationshipCount,
    int ViewCount,
    int MultiViewReuseCount,
    decimal MultiViewReusePercentage,
    int SemanticOrphanCount,
    int VisualOrphanCount,
    int ReviewedCount,
    decimal ReviewedPercentage);

public sealed record ConsistencyFindingDto(
    string Severity,
    string Code,
    string Message,
    Guid? ElementId = null,
    string? ElementTitle = null,
    string? ElementAlias = null,
    string? ElementType = null,
    Guid? RelationshipId = null,
    Guid? ViewId = null,
    string? ViewName = null,
    string? Hint = null,
    bool CanRunImpactAnalysis = false);

public sealed record ConsistencyRuleResultDto(
    string RuleId,
    string Category,
    string Title,
    string Status,
    string Summary,
    int FindingCount,
    IReadOnlyList<ConsistencyFindingDto> Findings);

public sealed record ConsistencySummaryDto(
    int TotalChecks,
    int PassedCount,
    int WarningCount,
    int ErrorCount,
    string OverallStatus,
    ConsistencyMetricsDto Metrics);

public sealed record ConsistencyCheckResponseDto(
    Guid ProjectId,
    Guid? ScopePackageId,
    Guid? ScopeViewId,
    DateTime CheckedAtUtc,
    ConsistencySummaryDto Summary,
    IReadOnlyList<ConsistencyRuleResultDto> Checks);
