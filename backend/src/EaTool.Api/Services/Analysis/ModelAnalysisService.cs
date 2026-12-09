using System.Globalization;
using EaTool.Api.Contracts;
using EaTool.Api.Data;
using EaTool.Api.Domain;
using EaTool.Api.Services.Portfolio;
using Microsoft.EntityFrameworkCore;

namespace EaTool.Api.Services.Analysis;

public sealed record AnalysisServiceResult<T>(
    int StatusCode,
    T? Value,
    string? ErrorMessage)
{
    public bool IsSuccess => StatusCode >= 200 && StatusCode < 300;
    public static AnalysisServiceResult<T> Ok(T value) => new(StatusCodes.Status200OK, value, null);
    public static AnalysisServiceResult<T> Fail(int statusCode, string message) => new(statusCode, default, message);
}

/// <summary>
/// Deterministic, graph-based Impact Analysis (Blast Radius, Upstream Dependencies, Path Focus with
/// ArchiMate 3.2 Appendix B Weakest-Link derivation) and Model Consistency & Governance Check engine.
/// Shared across REST API, AI Model Chat tools, and the MCP Server.
/// </summary>
public sealed partial class ModelAnalysisService
{
    private const int DefaultMaxDepth = 10;
    private const int MaxAllowedDepth = 15;
    private const decimal HoursPerYear = 8760m;

    private static readonly IReadOnlyDictionary<string, string> LayerLabels = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["Motivation"] = "Motivation & Ziele",
        ["Strategy"] = "Strategie & Capabilities",
        ["Business"] = "Geschäftsprozesse & Services",
        ["Application"] = "Applikationen & Daten",
        ["Technology"] = "Technologie & Infrastruktur",
        ["Implementation"] = "Transformation & Migration",
        ["Composite"] = "Übergreifend / Gruppierung",
        ["UML"] = "UML-Elemente",
        ["BPMN"] = "BPMN-Prozesse"
    };

    private static readonly string[] LayerDisplayOrder =
    [
        "Motivation",
        "Strategy",
        "Business",
        "Application",
        "Technology",
        "Implementation",
        "Composite",
        "UML",
        "BPMN"
    ];

    private static readonly IReadOnlySet<string> SlaTagKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "slaPercent",
        "sla",
        "availability",
        "availabilityPercent",
        "verfügbarkeit",
        "verfuegbarkeit"
    };

    private static readonly IReadOnlySet<string> MotivationGoalImpactTypes = new HashSet<string>(StringComparer.Ordinal)
    {
        ElementTypes.ArchiMateGoal,
        ElementTypes.ArchiMateOutcome
    };

    private static readonly IReadOnlySet<string> BusinessProcessLikeTypes = new HashSet<string>(StringComparer.Ordinal)
    {
        ElementTypes.ArchiMateBusinessProcess,
        ElementTypes.ArchiMateBusinessFunction,
        ElementTypes.ArchiMateBusinessInteraction
    };

    private static readonly IReadOnlySet<string> CoreDescriptionRequiredTypes = new HashSet<string>(StringComparer.Ordinal)
    {
        ElementTypes.ArchiMateApplicationComponent,
        ElementTypes.ArchiMateCapability,
        ElementTypes.ArchiMateBusinessProcess,
        ElementTypes.ArchiMateGoal,
        ElementTypes.ArchiMateOutcome,
        ElementTypes.ArchiMateSystemSoftware,
        ElementTypes.ArchiMateNode
    };

    private readonly EaToolDbContext _db;
    private readonly TimeProvider _timeProvider;

    public ModelAnalysisService(EaToolDbContext db, TimeProvider timeProvider)
    {
        _db = db;
        _timeProvider = timeProvider;
    }

    // =========================================================================
    // LIVE IMPACT ANALYSIS (BLAST RADIUS / UPSTREAM / PATH FOCUS)
    // =========================================================================

    public async Task<AnalysisServiceResult<ImpactAnalysisResponseDto>> AnalyzeImpactAsync(
        Guid projectId,
        string elementIdOrTitle,
        string? direction = ImpactAnalysisDirections.Downstream,
        string? targetElementIdOrTitle = null,
        int maxDepth = DefaultMaxDepth,
        bool includeInfluence = false,
        bool includeAssociations = false,
        bool onlyActiveLifecycle = false,
        CancellationToken ct = default,
        Guid? linkedWorkspaceReader = null)
    {
        if (string.IsNullOrWhiteSpace(elementIdOrTitle))
        {
            return AnalysisServiceResult<ImpactAnalysisResponseDto>.Fail(
                StatusCodes.Status400BadRequest,
                "Ein Start-Element (UUID, Titel oder Alias) muss angegeben werden.");
        }

        var ctx = await LoadProjectGraphContextAsync(projectId, ct);
        var root = ResolveElement(ctx.Elements, elementIdOrTitle);
        if (root is null)
        {
            return AnalysisServiceResult<ImpactAnalysisResponseDto>.Fail(
                StatusCodes.Status404NotFound,
                $"Element '{elementIdOrTitle}' wurde im Workspace nicht gefunden.");
        }

        ModelElement? targetElement = null;
        if (!string.IsNullOrWhiteSpace(targetElementIdOrTitle))
        {
            targetElement = ResolveElement(ctx.Elements, targetElementIdOrTitle);
            if (targetElement is null)
            {
                return AnalysisServiceResult<ImpactAnalysisResponseDto>.Fail(
                    StatusCodes.Status404NotFound,
                    $"Ziel-Element '{targetElementIdOrTitle}' wurde im Workspace nicht gefunden.");
            }
        }

        var normalizedDirection = ImpactAnalysisDirections.Normalize(direction);
        var clampedDepth = Math.Clamp(maxDepth <= 0 ? DefaultMaxDepth : maxDepth, 1, MaxAllowedDepth);

        TraversalResult traversal;
        // Direction each reached element was found in (relevant for "both", where chains differ per element).
        var reachedDirections = new Dictionary<Guid, string>();
        if (normalizedDirection == ImpactAnalysisDirections.Both)
        {
            var downstream = TraverseImpactGraph(ctx, root.Id, ImpactAnalysisDirections.Downstream, clampedDepth,
                includeInfluence, includeAssociations, onlyActiveLifecycle);
            var upstream = TraverseImpactGraph(ctx, root.Id, ImpactAnalysisDirections.Upstream, clampedDepth,
                includeInfluence, includeAssociations, onlyActiveLifecycle);
            traversal = MergeTraversals(downstream, upstream, reachedDirections);
        }
        else
        {
            traversal = TraverseImpactGraph(
                ctx,
                root.Id,
                normalizedDirection,
                clampedDepth,
                includeInfluence,
                includeAssociations,
                onlyActiveLifecycle);
            foreach (var id in traversal.Reached.Keys) reachedDirections[id] = normalizedDirection;
        }

        var activePlateauTitle = ctx.PortfolioConfig?.ActivePlateauElementId is Guid plateauId &&
                                 ctx.ElementsById.TryGetValue(plateauId, out var plateauEl)
            ? plateauEl.Title
            : null;

        var rootSummary = BuildElementSummary(ctx, root);

        var impactedDtos = traversal.Reached.Values
            .OrderBy(r => r.MinHop)
            .ThenBy(r => GetLayerOrderIndex(ResolveLayer(ctx.ElementsById[r.ElementId].ElementType)))
            .ThenBy(r => ctx.ElementsById[r.ElementId].Title, StringComparer.OrdinalIgnoreCase)
            .Select(r =>
            {
                var el = ctx.ElementsById[r.ElementId];
                var layer = ResolveLayer(el.ElementType);
                ctx.AppPortfolioByElementId.TryGetValue(el.Id, out var appMeta);
                var sla = TryParseSlaPercent(el);
                var views = ctx.ViewsByElementId.GetValueOrDefault(el.Id) ?? [];
                var severity = ComputeImpactSeverity(el, layer, r.DerivedRelationship, appMeta, r.MinHop);

                return new ImpactedElementDto(
                    ElementId: el.Id,
                    Title: el.Title,
                    Alias: el.Alias,
                    ElementType: el.ElementType,
                    Layer: layer,
                    LayerLabel: GetLayerLabel(layer),
                    PackageId: el.PackageId,
                    PackagePath: ctx.PackagePaths.GetValueOrDefault(el.PackageId, string.Empty),
                    MinHop: r.MinHop,
                    DerivedRelationship: r.DerivedRelationship,
                    DerivedRelationshipLabel: FormatDerivedRelationshipLabel(r.DerivedRelationship),
                    ImpactSeverity: severity,
                    EffectiveRecommendation: appMeta?.EffectiveRecommendation,
                    BusinessCriticality: appMeta?.BusinessCriticality,
                    LifecycleStatus: appMeta?.LifecycleStatus,
                    AnnualOperatingCost: appMeta?.AnnualOperatingCost,
                    ActivePlateauTargetStatus: appMeta?.ActivePlateauTargetStatus,
                    TechnologyStandardStatus: el.TechnologyStandardStatus,
                    VendorSupportEndDate: el.VendorSupportEndDate,
                    SlaTargetPercent: sla,
                    PathElementIds: r.PathElementIds,
                    PathRelationshipIds: r.PathRelationshipIds,
                    Views: views);
            })
            .ToList();

        // Determine population counts (optionally excluding Planned/Retired if onlyActiveLifecycle is true)
        bool InPopulation(ModelElement el)
        {
            if (!onlyActiveLifecycle) return true;
            if (ctx.AppPortfolioByElementId.TryGetValue(el.Id, out var meta))
            {
                return !IsNonActiveLifecycle(meta.LifecycleStatus);
            }
            return true;
        }

        var impactedIdSet = impactedDtos.Select(x => x.ElementId).ToHashSet();
        var impactedWithRootSet = new HashSet<Guid>(impactedIdSet) { root.Id };

        var layerSummaries = new List<ImpactLayerSummaryDto>();
        foreach (var layerKey in LayerDisplayOrder)
        {
            var layerPopulation = ctx.Elements
                .Where(e => ResolveLayer(e.ElementType) == layerKey && InPopulation(e))
                .ToList();

            var affectedInLayer = impactedDtos
                .Where(x => x.Layer == layerKey)
                .Select(x => x.ElementId)
                .ToList();

            if (layerPopulation.Count == 0 && affectedInLayer.Count == 0)
            {
                continue;
            }

            // Exclude root itself from denominator if root is in this layer so percentage reflects reachable peers,
            // except when layer has only the root.
            var denom = layerPopulation.Count(e => e.Id != root.Id);
            var pct = denom > 0
                ? Math.Round(100m * affectedInLayer.Count / denom, 1)
                : 0m;

            layerSummaries.Add(new ImpactLayerSummaryDto(
                LayerKey: layerKey,
                LayerLabel: GetLayerLabel(layerKey),
                AffectedCount: affectedInLayer.Count,
                TotalPopulationCount: denom,
                AffectedPercentage: pct,
                AffectedElementIds: affectedInLayer));
        }

        // Application / Process / Capability / Motivation / Cost / SLA KPIs
        var allPopulationApps = ctx.Elements
            .Where(e => e.ElementType == ElementTypes.ArchiMateApplicationComponent && InPopulation(e))
            .ToList();

        var affectedApps = impactedDtos
            .Where(x => x.ElementType == ElementTypes.ArchiMateApplicationComponent)
            .ToList();
        var affectedAppIds = affectedApps.Select(x => x.ElementId).ToHashSet();
        if (root.ElementType == ElementTypes.ArchiMateApplicationComponent && InPopulation(root))
        {
            affectedAppIds.Add(root.Id);
        }

        var appDenom = allPopulationApps.Count;
        var affectedAppsTotal = allPopulationApps.Count(a => affectedAppIds.Contains(a.Id));
        var affectedAppsPct = appDenom > 0 ? Math.Round(100m * affectedAppsTotal / appDenom, 1) : 0m;

        var affectedCriticalApps = allPopulationApps.Count(a =>
            affectedAppIds.Contains(a.Id) &&
            ctx.AppPortfolioByElementId.TryGetValue(a.Id, out var meta) &&
            (meta.BusinessCriticality == PortfolioCriticalities.High ||
             meta.BusinessCriticality == PortfolioCriticalities.VeryHigh));

        decimal totalCostAtRisk = 0m;
        foreach (var appId in affectedAppIds)
        {
            if (ctx.AppPortfolioByElementId.TryGetValue(appId, out var meta) && meta.AnnualOperatingCost.HasValue)
            {
                totalCostAtRisk += meta.AnnualOperatingCost.Value;
            }
        }

        var allProcesses = ctx.Elements.Where(e => BusinessProcessLikeTypes.Contains(e.ElementType)).ToList();
        var affectedProcesses = allProcesses.Count(p => impactedWithRootSet.Contains(p.Id));

        var allCapabilities = ctx.Elements.Where(e => e.ElementType == ElementTypes.ArchiMateCapability).ToList();
        var affectedCapabilities = allCapabilities.Count(c => impactedWithRootSet.Contains(c.Id));

        var violatedMotivation = impactedDtos.Count(x =>
            MotivationGoalImpactTypes.Contains(x.ElementType) ||
            x.DerivedRelationship == "GoalImpact");

        var slaImpacts = new List<SlaBudgetImpactDto>();
        foreach (var elId in impactedWithRootSet)
        {
            if (!ctx.ElementsById.TryGetValue(elId, out var el)) continue;
            var pct = TryParseSlaPercent(el);
            if (!pct.HasValue) continue;
            var (hours, minutes) = ComputeAnnualDowntimeBudget(pct.Value);
            slaImpacts.Add(new SlaBudgetImpactDto(
                ElementId: el.Id,
                ElementTitle: el.Title,
                ElementAlias: el.Alias,
                ElementType: el.ElementType,
                TargetPercent: pct.Value,
                MaxDowntimeHoursPerYear: hours,
                MaxDowntimeMinutesPerYear: minutes));
        }
        slaImpacts = slaImpacts
            .OrderByDescending(s => s.TargetPercent)
            .ThenBy(s => s.ElementTitle, StringComparer.OrdinalIgnoreCase)
            .ToList();

        // Pick highlighted chain target: explicit targetElement if requested and reached, else best motivation Goal/Outcome, else deepest impacted element
        Guid? highlightedTargetId = null;
        if (targetElement is not null && traversal.Reached.ContainsKey(targetElement.Id))
        {
            highlightedTargetId = targetElement.Id;
        }
        else if (targetElement is null && impactedDtos.Count > 0)
        {
            var bestGoal = impactedDtos
                .Where(x => x.ElementType == ElementTypes.ArchiMateGoal)
                .OrderByDescending(x => x.MinHop)
                .ThenBy(x => x.Title, StringComparer.OrdinalIgnoreCase)
                .FirstOrDefault();
            var bestOutcome = impactedDtos
                .Where(x => x.ElementType == ElementTypes.ArchiMateOutcome)
                .OrderByDescending(x => x.MinHop)
                .ThenBy(x => x.Title, StringComparer.OrdinalIgnoreCase)
                .FirstOrDefault();
            var deepest = impactedDtos
                .OrderByDescending(x => x.MinHop)
                .ThenBy(x => x.Title, StringComparer.OrdinalIgnoreCase)
                .First();

            highlightedTargetId = (bestGoal ?? bestOutcome ?? deepest).ElementId;
        }

        var highlightedChain = highlightedTargetId.HasValue &&
                               traversal.Reached.TryGetValue(highlightedTargetId.Value, out var targetState)
            ? BuildChainHops(ctx, targetState, reachedDirections.GetValueOrDefault(targetState.ElementId, normalizedDirection))
            : Array.Empty<ImpactChainHopDto>();

        var summary = new ImpactAnalysisSummaryDto(
            TotalAffectedElements: impactedDtos.Count,
            MaxHopReached: impactedDtos.Count > 0 ? impactedDtos.Max(x => x.MinHop) : 0,
            AffectedApplicationsCount: affectedAppsTotal,
            TotalApplicationsPopulationCount: appDenom,
            AffectedApplicationsPercent: affectedAppsPct,
            AffectedCriticalApplicationsCount: affectedCriticalApps,
            TotalAnnualCostAtRisk: totalCostAtRisk,
            CurrencyCode: ctx.PortfolioConfig?.CurrencyCode ?? PortfolioDefaults.DefaultCurrencyCode,
            AffectedProcessesCount: affectedProcesses,
            TotalProcessesPopulationCount: allProcesses.Count,
            AffectedCapabilitiesCount: affectedCapabilities,
            TotalCapabilitiesPopulationCount: allCapabilities.Count,
            ViolatedMotivationElementsCount: violatedMotivation,
            SlaImpacts: slaImpacts);

        var response = new ImpactAnalysisResponseDto(
            ProjectId: projectId,
            RootElement: rootSummary,
            Direction: normalizedDirection,
            ActivePlateauElementId: ctx.PortfolioConfig?.ActivePlateauElementId,
            ActivePlateauTitle: activePlateauTitle,
            Parameters: new ImpactAnalysisParametersDto(
                Direction: normalizedDirection,
                MaxDepth: clampedDepth,
                IncludeInfluence: includeInfluence,
                IncludeAssociations: includeAssociations,
                OnlyActiveLifecycle: onlyActiveLifecycle,
                TargetElementId: targetElement?.Id),
            Summary: summary,
            LayerSummaries: layerSummaries,
            ImpactedElements: impactedDtos,
            ImpactedRelationshipIds: traversal.AllTraversedRelationshipIds.OrderBy(id => id).ToList(),
            HighlightedTargetElementId: highlightedTargetId,
            HighlightedChain: highlightedChain,
            LinkedWorkspacePaths: linkedWorkspaceReader is Guid reader
                ? await FindLinkedPathsForDirectionAsync(ctx, root, reader, normalizedDirection, clampedDepth,
                    includeInfluence, includeAssociations, onlyActiveLifecycle, ct)
                : null);

        return AnalysisServiceResult<ImpactAnalysisResponseDto>.Ok(response);
    }

    // =========================================================================
    // MODEL CONSISTENCY & ARCHITECTURE QUALITY CHECK
    // =========================================================================

    public async Task<AnalysisServiceResult<ConsistencyCheckResponseDto>> CheckConsistencyAsync(
        Guid projectId,
        Guid? packageId = null,
        Guid? viewId = null,
        CancellationToken ct = default)
    {
        var ctx = await LoadProjectGraphContextAsync(projectId, ct);
        var nowUtc = _timeProvider.GetUtcNow().UtcDateTime;
        var today = DateOnly.FromDateTime(nowUtc);

        HashSet<Guid>? scopedElementIds = null;
        if (packageId.HasValue)
        {
            if (!ctx.PackageById.ContainsKey(packageId.Value))
            {
                return AnalysisServiceResult<ConsistencyCheckResponseDto>.Fail(
                    StatusCodes.Status404NotFound,
                    $"Package '{packageId.Value:D}' wurde im Workspace nicht gefunden.");
            }
            var allowedPackages = CollectDescendantPackageIds(ctx.Packages, packageId.Value);
            scopedElementIds = ctx.Elements
                .Where(e => allowedPackages.Contains(e.PackageId))
                .Select(e => e.Id)
                .ToHashSet();
        }

        if (viewId.HasValue)
        {
            if (!ctx.ViewById.TryGetValue(viewId.Value, out var targetView))
            {
                return AnalysisServiceResult<ConsistencyCheckResponseDto>.Fail(
                    StatusCodes.Status404NotFound,
                    $"View '{viewId.Value:D}' wurde im Workspace nicht gefunden.");
            }
            var viewElementIds = targetView.Nodes.Select(n => n.ElementId).ToHashSet();
            scopedElementIds = scopedElementIds is null
                ? viewElementIds
                : scopedElementIds.Intersect(viewElementIds).ToHashSet();
        }

        var scopedElements = scopedElementIds is null
            ? ctx.Elements
            : ctx.Elements.Where(e => scopedElementIds.Contains(e.Id)).ToList();
        var scopedElementIdSet = scopedElements.Select(e => e.Id).ToHashSet();
        var scopedRelationships = scopedElementIds is null
            ? ctx.Relationships
            : ctx.Relationships.Where(r => scopedElementIdSet.Contains(r.SourceElementId!.Value) || scopedElementIdSet.Contains(r.TargetElementId!.Value)).ToList();

        // Metrics
        var connectedIds = new HashSet<Guid>();
        foreach (var rel in ctx.Relationships)
        {
            connectedIds.Add(rel.SourceElementId!.Value);
            connectedIds.Add(rel.TargetElementId!.Value);
        }

        var semanticOrphans = scopedElements.Where(e => !connectedIds.Contains(e.Id)).ToList();
        var visualOrphans = scopedElements.Where(e => (ctx.ViewsByElementId.GetValueOrDefault(e.Id)?.Count ?? 0) == 0).ToList();
        var multiViewCount = scopedElements.Count(e => (ctx.ViewsByElementId.GetValueOrDefault(e.Id)?.Count ?? 0) >= 2);
        var multiViewPct = scopedElements.Count > 0 ? Math.Round(100m * multiViewCount / scopedElements.Count, 1) : 0m;
        var reviewedCount = scopedElements.Count(e => e.LastReviewedAt.HasValue);
        var reviewedPct = scopedElements.Count > 0 ? Math.Round(100m * reviewedCount / scopedElements.Count, 1) : 0m;

        var metrics = new ConsistencyMetricsDto(
            ElementCount: scopedElements.Count,
            RelationshipCount: scopedRelationships.Count,
            ViewCount: viewId.HasValue ? 1 : ctx.Views.Count,
            MultiViewReuseCount: multiViewCount,
            MultiViewReusePercentage: multiViewPct,
            SemanticOrphanCount: semanticOrphans.Count,
            VisualOrphanCount: visualOrphans.Count,
            ReviewedCount: reviewedCount,
            ReviewedPercentage: reviewedPct);

        var activeMemberIds = await new EaTool.Api.Services.Governance.OwnershipService(_db)
            .GetActiveReadableUserIdsAsync(projectId, ct);

        var checks = new List<ConsistencyRuleResultDto>
        {
            EvaluateSsotAndOrphansRule(scopedElements, semanticOrphans, visualOrphans, multiViewCount, multiViewPct),
            EvaluateLayerDecouplingRule(ctx, scopedRelationships),
            EvaluateMotivationAndMigrationClosureRule(ctx, scopedElements),
            EvaluateCompletenessAndNotationRule(ctx, scopedElements, scopedRelationships, activeMemberIds),
            EvaluateSpofAndTechRiskRule(ctx, scopedElements, today),
            EvaluateRedundancyAndDataSiloRule(ctx, scopedElements, today),
            EvaluatePortfolioAndGovernanceRule(ctx, scopedElements, today),
            EvaluateIntegrationAndInformationFlowRule(projectId, ctx, scopedElementIdSet, nowUtc)
        };

        var passedCount = checks.Count(c => c.Status == "Passed");
        var warningCount = checks.Count(c => c.Status == "Warning");
        var errorCount = checks.Count(c => c.Status == "Error");
        var overallStatus = errorCount > 0 ? "IssuesFound" : warningCount > 0 ? "Warnings" : "Passed";

        return AnalysisServiceResult<ConsistencyCheckResponseDto>.Ok(new ConsistencyCheckResponseDto(
            ProjectId: projectId,
            ScopePackageId: packageId,
            ScopeViewId: viewId,
            CheckedAtUtc: nowUtc,
            Summary: new ConsistencySummaryDto(
                TotalChecks: checks.Count,
                PassedCount: passedCount,
                WarningCount: warningCount,
                ErrorCount: errorCount,
                OverallStatus: overallStatus,
                Metrics: metrics),
            Checks: checks));
    }

    // =========================================================================
    // CONSISTENCY RULE EVALUATORS
    // =========================================================================

    private static ConsistencyRuleResultDto EvaluateSsotAndOrphansRule(
        IReadOnlyList<ModelElement> scopedElements,
        IReadOnlyList<ModelElement> semanticOrphans,
        IReadOnlyList<ModelElement> visualOrphans,
        int multiViewCount,
        decimal multiViewPct)
    {
        var findings = new List<ConsistencyFindingDto>();
        foreach (var el in semanticOrphans)
        {
            findings.Add(new ConsistencyFindingDto(
                Severity: "Warning",
                Code: "SEMANTIC_ORPHAN",
                Message: $"„{FormatElementName(el)}“ besitzt keine einzige Beziehung im Repository.",
                ElementId: el.Id,
                ElementTitle: el.Title,
                ElementAlias: el.Alias,
                ElementType: el.ElementType,
                Hint: "Mit fachlichen oder technischen Nachbarelementen verknüpfen oder entfernen."));
        }

        foreach (var el in visualOrphans)
        {
            findings.Add(new ConsistencyFindingDto(
                Severity: "Info",
                Code: "VISUAL_ORPHAN",
                Message: $"„{FormatElementName(el)}“ ist in keiner View platziert.",
                ElementId: el.Id,
                ElementTitle: el.Title,
                ElementAlias: el.Alias,
                ElementType: el.ElementType,
                Hint: "In einer passenden Zielgruppen-Sicht platzieren oder prüfen, ob das Element noch benötigt wird."));
        }

        var status = semanticOrphans.Count > 0 ? "Warning" : visualOrphans.Count > 0 ? "Warning" : "Passed";
        var summary = scopedElements.Count == 0
            ? "Keine Elemente im Prüfumfang."
            : findings.Count == 0
                ? $"0 Waisen; {multiViewCount} von {scopedElements.Count} Elementen ({multiViewPct:0.#} %) werden in ≥ 2 Views wiederverwendet."
                : $"{semanticOrphans.Count} semantische Waisen, {visualOrphans.Count} unplatzierte Elemente; Wiederverwendung (≥ 2 Views): {multiViewPct:0.#} %.";

        return new ConsistencyRuleResultDto(
            RuleId: "ssot-orphans-and-reuse",
            Category: "Single Source of Truth",
            Title: "Waisen-Elemente & View-Wiederverwendung",
            Status: status,
            Summary: summary,
            FindingCount: findings.Count,
            Findings: findings);
    }

    private static ConsistencyRuleResultDto EvaluateLayerDecouplingRule(
        ProjectGraphContext ctx,
        IReadOnlyList<ModelRelationship> scopedRelationships)
    {
        var findings = new List<ConsistencyFindingDto>();

        foreach (var rel in scopedRelationships)
        {
            if (!ctx.ElementsById.TryGetValue(rel.SourceElementId!.Value, out var src) ||
                !ctx.ElementsById.TryGetValue(rel.TargetElementId!.Value, out var tgt))
            {
                continue;
            }

            if (!ArchiMateRelationshipMatrix.IsArchiMateElement(src.ElementType) ||
                !ArchiMateRelationshipMatrix.IsArchiMateElement(tgt.ElementType))
            {
                continue;
            }

            var srcLayer = ResolveLayer(src.ElementType);
            var tgtLayer = ResolveLayer(tgt.ElementType);

            if (rel.RelationshipType == RelationshipTypes.Serving)
            {
                // Technology active structure directly serving Business without Application/Service layer
                if (srcLayer == "Technology" &&
                    src.ElementType != ElementTypes.ArchiMateTechnologyService &&
                    tgtLayer == "Business")
                {
                    findings.Add(new ConsistencyFindingDto(
                        Severity: "Warning",
                        Code: "DIRECT_TECH_TO_BUSINESS_SERVING",
                        Message: $"Direkte Serving-Beziehung von Technologie „{FormatElementName(src)}“ zu Business „{FormatElementName(tgt)}“ ohne entkoppelnde Service-/Applikationsschicht.",
                        ElementId: src.Id,
                        ElementTitle: src.Title,
                        ElementAlias: src.Alias,
                        ElementType: src.ElementType,
                        RelationshipId: rel.Id,
                        Hint: "Schichten nach ArchiMate 3.2 über Technology/Application Services sauber entkoppeln."));
                }

                // Suspicious reversed Serving direction (higher layer serving lower layer)
                var srcRank = GetArchiLayerElevation(srcLayer);
                var tgtRank = GetArchiLayerElevation(tgtLayer);
                if (srcRank > 0 && tgtRank > 0 && srcRank > tgtRank)
                {
                    findings.Add(new ConsistencyFindingDto(
                        Severity: "Warning",
                        Code: "REVERSED_SERVING_DIRECTION",
                        Message: $"Verdächtige Serving-Richtung: „{FormatElementName(src)}“ ({srcLayer}) bedient tieferliegendes Element „{FormatElementName(tgt)}“ ({tgtLayer}).",
                        ElementId: src.Id,
                        ElementTitle: src.Title,
                        ElementAlias: src.Alias,
                        ElementType: src.ElementType,
                        RelationshipId: rel.Id,
                        Hint: "Serving zeigt in ArchiMate stets vom Provider (unten) zum Konsumenten (oben)."));
                }
            }
        }

        var status = findings.Count > 0 ? "Warning" : "Passed";
        var summary = findings.Count == 0
            ? "Alle geprüften ArchiMate-Serving-Beziehungen zeigen konsistent vom Provider zum Konsumenten ohne harte Schichtenbrüche."
            : $"{findings.Count} Hinweis(e) zur Schichten-Entkopplung bzw. Serving-Richtung gefunden.";

        return new ConsistencyRuleResultDto(
            RuleId: "layer-decoupling-and-direction",
            Category: "ArchiMate-Schichten",
            Title: "Saubere Schichtenkopplung & Serving-Richtung",
            Status: status,
            Summary: summary,
            FindingCount: findings.Count,
            Findings: findings);
    }

    private static ConsistencyRuleResultDto EvaluateMotivationAndMigrationClosureRule(
        ProjectGraphContext ctx,
        IReadOnlyList<ModelElement> scopedElements)
    {
        var findings = new List<ConsistencyFindingDto>();

        var incomingByTarget = ctx.Relationships
            .GroupBy(r => r.TargetElementId!.Value)
            .ToDictionary(g => g.Key, g => g.ToList());
        var outgoingBySource = ctx.Relationships
            .GroupBy(r => r.SourceElementId!.Value)
            .ToDictionary(g => g.Key, g => g.ToList());

        foreach (var el in scopedElements)
        {
            if (el.ElementType == ElementTypes.ArchiMatePrinciple)
            {
                var hasConcrete = incomingByTarget.GetValueOrDefault(el.Id)?.Any(r =>
                    r.RelationshipType == RelationshipTypes.Realization &&
                    ctx.ElementsById.TryGetValue(r.SourceElementId!.Value, out var src) &&
                    (src.ElementType == ElementTypes.ArchiMateRequirement ||
                     src.ElementType == ElementTypes.ArchiMateConstraint)) == true;

                if (!hasConcrete)
                {
                    findings.Add(new ConsistencyFindingDto(
                        Severity: "Warning",
                        Code: "UNCONCRETIZED_PRINCIPLE",
                        Message: $"Architekturprinzip „{FormatElementName(el)}“ wird durch kein Requirement oder Constraint per Realization konkretisiert.",
                        ElementId: el.Id,
                        ElementTitle: el.Title,
                        ElementAlias: el.Alias,
                        ElementType: el.ElementType,
                        Hint: "Mindestens ein verbindliches Requirement oder Constraint per Realization mit diesem Principle verknüpfen."));
                }
            }
            else if (el.ElementType == ElementTypes.ArchiMateGoal || el.ElementType == ElementTypes.ArchiMateOutcome)
            {
                var hasRealizer = incomingByTarget.GetValueOrDefault(el.Id)?.Any(r =>
                    r.RelationshipType == RelationshipTypes.Realization) == true;

                if (!hasRealizer)
                {
                    findings.Add(new ConsistencyFindingDto(
                        Severity: "Info",
                        Code: "UNREALIZED_MOTIVATION_TARGET",
                        Message: $"„{FormatElementName(el)}“ besitzt keine eingehende Realization-Beziehung aus Strategie, Architektur oder Umsetzung.",
                        ElementId: el.Id,
                        ElementTitle: el.Title,
                        ElementAlias: el.Alias,
                        ElementType: el.ElementType,
                        Hint: "Über Outcome, Course of Action, Capability oder Work Package realisieren."));
                }
            }
            else if (el.ElementType == ElementTypes.ArchiMateGap)
            {
                var relatedIds = (incomingByTarget.GetValueOrDefault(el.Id) ?? [])
                    .Select(r => r.SourceElementId!.Value)
                    .Concat((outgoingBySource.GetValueOrDefault(el.Id) ?? []).Select(r => r.TargetElementId!.Value));

                var hasWorkPackage = relatedIds.Any(id =>
                    ctx.ElementsById.TryGetValue(id, out var other) &&
                    other.ElementType == ElementTypes.ArchiMateWorkPackage);

                if (!hasWorkPackage)
                {
                    findings.Add(new ConsistencyFindingDto(
                        Severity: "Warning",
                        Code: "UNADDRESSED_GAP",
                        Message: $"Architektur-Lücke „{FormatElementName(el)}“ ist mit keinem Work Package verknüpft.",
                        ElementId: el.Id,
                        ElementTitle: el.Title,
                        ElementAlias: el.Alias,
                        ElementType: el.ElementType,
                        Hint: "Ein Umsetzungs-Work-Package zur Schliessung dieser Lücke zuordnen."));
                }
            }
        }

        var hasWarnings = findings.Any(f => f.Severity == "Warning");
        var status = hasWarnings ? "Warning" : findings.Count > 0 ? "Warning" : "Passed";
        var summary = findings.Count == 0
            ? "Alle Principles, Goals/Outcomes und Gaps im Prüfumfang sind sauber durchgängig verknüpft."
            : $"{findings.Count} offene Verknüpfung(en) in Motivation & Transformation gefunden.";

        return new ConsistencyRuleResultDto(
            RuleId: "motivation-and-migration-closure",
            Category: "Motivation & Roadmap",
            Title: "Principles, Ziele & Gap-Rückverfolgbarkeit",
            Status: status,
            Summary: summary,
            FindingCount: findings.Count,
            Findings: findings);
    }

    private static ConsistencyRuleResultDto EvaluateCompletenessAndNotationRule(
        ProjectGraphContext ctx,
        IReadOnlyList<ModelElement> scopedElements,
        IReadOnlyList<ModelRelationship> scopedRelationships,
        IReadOnlySet<Guid> activeMemberIds)
    {
        var findings = new List<ConsistencyFindingDto>();

        var scopedIds = scopedElements.Select(element => element.Id).ToHashSet();
        var junctionRules = ArchiMateJunctionRules.Validate(
            ctx.Elements.ToDictionary(element => element.Id, element => element.ElementType),
            ctx.Relationships.Select(JunctionGraphRelationship.From));
        foreach (var element in scopedElements.Where(element => junctionRules.IncompleteJunctionIds.Contains(element.Id)))
        {
            findings.Add(new ConsistencyFindingDto(
                Severity: "Warning",
                Code: "INCOMPLETE_JUNCTION",
                Message: $"„{FormatElementName(element)}“ braucht mindestens eine eingehende und eine ausgehende Beziehung desselben Typs.",
                ElementId: element.Id,
                ElementTitle: element.Title,
                ElementType: element.ElementType));
        }
        foreach (var violation in junctionRules.Errors.Where(error => scopedIds.Contains(error.JunctionId)))
        {
            findings.Add(new ConsistencyFindingDto(
                Severity: "Warning", Code: "INVALID_JUNCTION_PATH", Message: violation.Message, ElementId: violation.JunctionId));
        }

        // Ownership (shared logic with the owner cockpit / EntityQualityService)
        foreach (var el in scopedElements.Where(e => OwnerRelevantElementTypes.IsSupported(e.ElementType)))
        {
            if (!el.OwnerUserId.HasValue)
            {
                findings.Add(new ConsistencyFindingDto(
                    Severity: "Info",
                    Code: "MISSING_OWNER",
                    Message: $"Element „{FormatElementName(el)}“ hat keinen verantwortlichen Owner.",
                    ElementId: el.Id,
                    ElementTitle: el.Title,
                    ElementAlias: el.Alias,
                    ElementType: el.ElementType,
                    Hint: "Im Inspector oder im Modus „Verantwortung“ einen Owner zuweisen."));
            }
            else if (!activeMemberIds.Contains(el.OwnerUserId.Value))
            {
                findings.Add(new ConsistencyFindingDto(
                    Severity: "Warning",
                    Code: "INACTIVE_OWNER",
                    Message: $"Der Owner von „{FormatElementName(el)}“ hat keinen aktiven Workspace-Zugriff mehr.",
                    ElementId: el.Id,
                    ElementTitle: el.Title,
                    ElementAlias: el.Alias,
                    ElementType: el.ElementType,
                    Hint: "Einen neuen, aktiven Owner aus dem Workspace-Team zuweisen."));
            }
        }

        var missingDesc = scopedElements
            .Where(e => CoreDescriptionRequiredTypes.Contains(e.ElementType) && string.IsNullOrWhiteSpace(e.Description))
            .ToList();

        foreach (var el in missingDesc)
        {
            findings.Add(new ConsistencyFindingDto(
                Severity: "Info",
                Code: "MISSING_DESCRIPTION",
                Message: $"Kernelement „{FormatElementName(el)}“ besitzt noch keine Beschreibung.",
                ElementId: el.Id,
                ElementTitle: el.Title,
                ElementAlias: el.Alias,
                ElementType: el.ElementType,
                Hint: "Fachliche oder technische Kurzbeschreibung im Inspector ergänzen."));
        }

        // Capability „What, never how“ & depth guardrails
        var capElements = scopedElements.Where(e => e.ElementType == ElementTypes.ArchiMateCapability).ToList();
        if (capElements.Count > 0)
        {
            var capIds = capElements.Select(c => c.Id).ToHashSet();
            var capParentById = new Dictionary<Guid, Guid>();
            foreach (var r in ctx.Relationships.Where(r => r.RelationshipType is RelationshipTypes.Composition or RelationshipTypes.Aggregation))
            {
                if (capIds.Contains(r.SourceElementId!.Value) && capIds.Contains(r.TargetElementId!.Value) && r.SourceElementId!.Value != r.TargetElementId!.Value)
                {
                    capParentById.TryAdd(r.TargetElementId!.Value, r.SourceElementId!.Value);
                }
            }

            var l1Count = capElements.Count(c => !capParentById.ContainsKey(c.Id));
            if (l1Count > 15)
            {
                findings.Add(new ConsistencyFindingDto(
                    Severity: "Info",
                    Code: "CAPABILITY_L1_CROWDED",
                    Message: $"{l1Count} L1-Capabilities im Prüfumfang (empfohlen: 8–12 strategische Domänen).",
                    Hint: "Feingranulare Capabilities unter L1-Domänen über Composition/Aggregation gliedern."));
            }

            var systemTokens = ctx.Elements
                .Where(e => e.ElementType is ElementTypes.ArchiMateApplicationComponent or ElementTypes.ArchiMateSystemSoftware)
                .SelectMany(e => new[] { e.Title, e.Alias })
                .Select(s => s?.Trim())
                .Where(s => !string.IsNullOrWhiteSpace(s) && s!.Length >= 3)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();

            foreach (var cap in capElements)
            {
                // Depth check
                var depth = 1;
                var cur = cap.Id;
                var seen = new HashSet<Guid> { cur };
                while (capParentById.TryGetValue(cur, out var p) && seen.Add(p))
                {
                    depth++;
                    cur = p;
                }
                if (depth >= 4)
                {
                    findings.Add(new ConsistencyFindingDto(
                        Severity: "Info",
                        Code: "CAPABILITY_DEPTH_EXCEEDED",
                        Message: $"Capability „{FormatElementName(cap)}“ liegt auf Ebene L{depth} (empfohlen: L1–L3).",
                        ElementId: cap.Id,
                        ElementTitle: cap.Title,
                        ElementAlias: cap.Alias,
                        ElementType: cap.ElementType,
                        Hint: "Darunterliegende Details über Geschäftsprozesse, Services oder Applikationen modellieren."));
                }

                // Naming guardrail
                var matchedToken = systemTokens.FirstOrDefault(tok =>
                    System.Text.RegularExpressions.Regex.IsMatch(cap.Title, $@"\b{System.Text.RegularExpressions.Regex.Escape(tok!)}\b",
                        System.Text.RegularExpressions.RegexOptions.IgnoreCase));
                if (matchedToken is not null)
                {
                    findings.Add(new ConsistencyFindingDto(
                        Severity: "Warning",
                        Code: "CAPABILITY_NAMING_HOW",
                        Message: $"Capability „{FormatElementName(cap)}“ enthält den System-/Techniknamen „{matchedToken}“ („Wie“ statt „Was“).",
                        ElementId: cap.Id,
                        ElementTitle: cap.Title,
                        ElementAlias: cap.Alias,
                        ElementType: cap.ElementType,
                        Hint: "Capabilities sollten technologieneutral die fachliche Fähigkeit benennen."));
                }
            }
        }

        // BPMN structural sanity check (only when BPMN activities exist in scope)
        var bpmnActivities = scopedElements
            .Where(e => e.ElementType.StartsWith("BPMN_", StringComparison.Ordinal) &&
                        (e.ElementType.EndsWith("Task", StringComparison.Ordinal) ||
                         e.ElementType == ElementTypes.BpmnSubProcess ||
                         e.ElementType == ElementTypes.BpmnCallActivity))
            .ToList();

        if (bpmnActivities.Count > 0)
        {
            var hasStart = scopedElements.Any(e => e.ElementType == ElementTypes.BpmnStartEvent);
            var hasEnd = scopedElements.Any(e => e.ElementType == ElementTypes.BpmnEndEvent);
            if (!hasStart)
            {
                findings.Add(new ConsistencyFindingDto(
                    Severity: "Warning",
                    Code: "BPMN_MISSING_START_EVENT",
                    Message: "BPMN-Aktivitäten vorhanden, aber kein BPMN Start Event im Prüfumfang gefunden.",
                    Hint: "Mindestens ein Start Event als Prozessauslöser ergänzen."));
            }
            if (!hasEnd)
            {
                findings.Add(new ConsistencyFindingDto(
                    Severity: "Warning",
                    Code: "BPMN_MISSING_END_EVENT",
                    Message: "BPMN-Aktivitäten vorhanden, aber kein BPMN End Event im Prüfumfang gefunden.",
                    Hint: "Mindestens ein End Event als Prozessabschluss ergänzen."));
            }

            var seqConnected = new HashSet<Guid>();
            foreach (var r in scopedRelationships.Where(r => r.RelationshipType == RelationshipTypes.SequenceFlow))
            {
                seqConnected.Add(r.SourceElementId!.Value);
                seqConnected.Add(r.TargetElementId!.Value);
            }

            foreach (var act in bpmnActivities.Where(a => !seqConnected.Contains(a.Id)))
            {
                findings.Add(new ConsistencyFindingDto(
                    Severity: "Warning",
                    Code: "BPMN_DISCONNECTED_ACTIVITY",
                    Message: $"BPMN-Aktivität „{FormatElementName(act)}“ ist nicht über einen SequenceFlow angebunden.",
                    ElementId: act.Id,
                    ElementTitle: act.Title,
                    ElementAlias: act.Alias,
                    ElementType: act.ElementType));
            }
        }

        var hasWarn = findings.Any(f => f.Severity == "Warning");
        var status = hasWarn ? "Warning" : findings.Count > 0 ? "Warning" : "Passed";
        var summary = findings.Count == 0
            ? "Alle Kernelemente sind dokumentiert und notationskonform aufgebaut."
            : $"{findings.Count} Dokumentations- oder Notationshinweis(e) gefunden.";

        return new ConsistencyRuleResultDto(
            RuleId: "naming-and-completeness",
            Category: "Dokumentation & Notation",
            Title: "Vollständigkeit & Notationsregeln",
            Status: status,
            Summary: summary,
            FindingCount: findings.Count,
            Findings: findings);
    }

    private ConsistencyRuleResultDto EvaluateSpofAndTechRiskRule(
        ProjectGraphContext ctx,
        IReadOnlyList<ModelElement> scopedElements,
        DateOnly today)
    {
        var findings = new List<ConsistencyFindingDto>();
        var allApps = ctx.Elements
            .Where(e => e.ElementType == ElementTypes.ArchiMateApplicationComponent &&
                        !(ctx.AppPortfolioByElementId.TryGetValue(e.Id, out var meta) && IsNonActiveLifecycle(meta.LifecycleStatus)))
            .ToList();
        var appIdSet = allApps.Select(a => a.Id).ToHashSet();

        // Check Single Points of Failure on Technology & Application components
        if (allApps.Count >= 3)
        {
            var candidates = scopedElements
                .Where(e => TechnologyElementTypes.IsSupported(e.ElementType) ||
                            e.ElementType == ElementTypes.ArchiMateDevice ||
                            e.ElementType == ElementTypes.ArchiMateApplicationComponent)
                .ToList();

            var spofHits = new List<(ModelElement Element, int AffectedApps, decimal Pct)>();
            foreach (var cand in candidates)
            {
                var trav = TraverseImpactGraph(
                    ctx,
                    cand.Id,
                    ImpactAnalysisDirections.Downstream,
                    maxDepth: 8,
                    includeInfluence: false,
                    includeAssociations: false,
                    onlyActiveLifecycle: true);

                var hitApps = trav.Reached.Keys.Count(id => appIdSet.Contains(id));
                if (appIdSet.Contains(cand.Id)) hitApps++;

                var pct = Math.Round(100m * hitApps / allApps.Count, 1);
                if (hitApps >= 3 && pct >= 50m)
                {
                    spofHits.Add((cand, hitApps, pct));
                }
            }

            foreach (var (el, hitApps, pct) in spofHits.OrderByDescending(x => x.AffectedApps).ThenBy(x => x.Element.Title).Take(10))
            {
                var techRiskNote = BuildTechRiskSuffix(el, today);
                var severity = pct >= 80m || !string.IsNullOrEmpty(techRiskNote) ? "Error" : "Warning";
                findings.Add(new ConsistencyFindingDto(
                    Severity: severity,
                    Code: "SPOF_HIGH_BLAST_RADIUS",
                    Message: $"Single-Point-of-Failure-Risiko: „{FormatElementName(el)}“ trägt {hitApps} von {allApps.Count} aktiven Applikationen ({pct:0.#} % Wirkungsbereich){techRiskNote}.",
                    ElementId: el.Id,
                    ElementTitle: el.Title,
                    ElementAlias: el.Alias,
                    ElementType: el.ElementType,
                    Hint: "Auswirkung öffnen, um die vollständige Ausfallwirkung über alle Schichten zu prüfen.",
                    CanRunImpactAnalysis: true));
            }
        }

        // Check Technology Vendor Support EoL / Retired status regardless of app count
        var warnHorizon = today.AddDays(180);
        foreach (var tech in scopedElements.Where(e => TechnologyElementTypes.IsSupported(e.ElementType)))
        {
            var hasExpiredSupport = tech.VendorSupportEndDate.HasValue && tech.VendorSupportEndDate.Value < today;
            var hasSoonSupport = !hasExpiredSupport && tech.VendorSupportEndDate.HasValue && tech.VendorSupportEndDate.Value <= warnHorizon;
            var isRetiredOrRestricted = tech.TechnologyStandardStatus == TechnologyStandardStatuses.Retired ||
                                        tech.TechnologyStandardStatus == TechnologyStandardStatuses.Restricted;

            if (!hasExpiredSupport && !hasSoonSupport && !isRetiredOrRestricted) continue;

            var trav = TraverseImpactGraph(ctx, tech.Id, ImpactAnalysisDirections.Downstream, 6, false, false, true);
            var supportedApps = trav.Reached.Keys.Count(id => appIdSet.Contains(id));
            if (supportedApps == 0) continue;

            if (hasExpiredSupport)
            {
                findings.Add(new ConsistencyFindingDto(
                    Severity: "Error",
                    Code: "TECH_SUPPORT_EXPIRED",
                    Message: $"Hersteller-Support von „{FormatElementName(tech)}“ ist seit {tech.VendorSupportEndDate:yyyy-MM-dd} abgelaufen (betrifft {supportedApps} aktive Applikation(en)).",
                    ElementId: tech.Id,
                    ElementTitle: tech.Title,
                    ElementAlias: tech.Alias,
                    ElementType: tech.ElementType,
                    Hint: "Migration planen oder befristete Architektur-Ausnahme erfassen.",
                    CanRunImpactAnalysis: true));
            }
            else if (hasSoonSupport)
            {
                findings.Add(new ConsistencyFindingDto(
                    Severity: "Warning",
                    Code: "TECH_SUPPORT_EXPIRING_SOON",
                    Message: $"Hersteller-Support von „{FormatElementName(tech)}“ läuft am {tech.VendorSupportEndDate:yyyy-MM-dd} aus (betrifft {supportedApps} aktive Applikation(en)).",
                    ElementId: tech.Id,
                    ElementTitle: tech.Title,
                    ElementAlias: tech.Alias,
                    ElementType: tech.ElementType,
                    CanRunImpactAnalysis: true));
            }
        }

        var status = findings.Any(f => f.Severity == "Error") ? "Error" : findings.Count > 0 ? "Warning" : "Passed";
        var summary = findings.Count == 0
            ? "Keine kritischen Single Points of Failure oder abgelaufenen Technologie-Supportfristen auf aktiven Applikationen erkannt."
            : $"{findings.Count} Klumpen- oder Technologie-Supportrisiko/-risiken identifiziert.";

        return new ConsistencyRuleResultDto(
            RuleId: "spof-and-tech-risks",
            Category: "Resilienz & Technologie",
            Title: "Single Points of Failure & Support-Risiken",
            Status: status,
            Summary: summary,
            FindingCount: findings.Count,
            Findings: findings);
    }

    private static ConsistencyRuleResultDto EvaluateRedundancyAndDataSiloRule(
        ProjectGraphContext ctx,
        IReadOnlyList<ModelElement> scopedElements,
        DateOnly today)
    {
        var findings = new List<ConsistencyFindingDto>();
        var scopedSet = scopedElements.Select(e => e.Id).ToHashSet();

        // 1. Multiple ApplicationComponents realizing the same ApplicationService
        var appsByService = ctx.Relationships
            .Where(r => r.RelationshipType == RelationshipTypes.Realization &&
                        ctx.ElementsById.TryGetValue(r.SourceElementId!.Value, out var src) &&
                        src.ElementType == ElementTypes.ArchiMateApplicationComponent &&
                        ctx.ElementsById.TryGetValue(r.TargetElementId!.Value, out var tgt) &&
                        tgt.ElementType == ElementTypes.ArchiMateApplicationService &&
                        scopedSet.Contains(tgt.Id))
            .GroupBy(r => r.TargetElementId!.Value)
            .Where(g => g.Select(x => x.SourceElementId!.Value).Distinct().Count() >= 2);

        foreach (var grp in appsByService)
        {
            var svc = ctx.ElementsById[grp.Key];
            var appIds = grp.Select(x => x.SourceElementId!.Value).Distinct().ToList();
            var appNames = appIds
                .Select(id => ctx.ElementsById[id])
                .OrderBy(e => e.Title, StringComparer.OrdinalIgnoreCase)
                .Select(e =>
                {
                    var rec = ctx.AppPortfolioByElementId.TryGetValue(e.Id, out var m) && m.EffectiveRecommendation != PortfolioRecommendations.Unclassified
                        ? $" [{m.EffectiveRecommendation}]"
                        : string.Empty;
                    return $"{FormatElementName(e)}{rec}";
                })
                .ToList();

            var hasRetireOrMigrate = appIds.Any(id =>
                ctx.AppPortfolioByElementId.TryGetValue(id, out var m) &&
                (m.EffectiveRecommendation == PortfolioRecommendations.Retire ||
                 m.EffectiveRecommendation == PortfolioRecommendations.Migrate ||
                 m.ActivePlateauTargetStatus == PortfolioTargetStatuses.OutOfTarget));

            findings.Add(new ConsistencyFindingDto(
                Severity: hasRetireOrMigrate ? "Warning" : "Info",
                Code: "REDUNDANT_SERVICE_REALIZATION",
                Message: $"Application Service „{FormatElementName(svc)}“ wird parallel von {appIds.Count} Applikationen realisiert: {string.Join(", ", appNames)}.",
                ElementId: svc.Id,
                ElementTitle: svc.Title,
                ElementAlias: svc.Alias,
                ElementType: svc.ElementType,
                Hint: "Prüfen, ob funktionale Redundanz abgebaut oder ein Legacy-Modul konsolidiert werden sollte.",
                CanRunImpactAnalysis: true));
        }

        // 2. Data governance (CRUD based): master conflicts, retiring systems of record, missing deletion concept.
        //    Writers are derived from effective CRUD flags (explicit flags, else the access type fallback).
        var risks = ctx.AppPortfolioByElementId.ToDictionary(
            kv => kv.Key,
            kv => new DataApplicationRisk(kv.Key, kv.Value.EffectiveRecommendation, kv.Value.EndOfLifeDate));
        var dataAnalysis = DataGovernanceCalculator.Analyze(ctx.Elements, ctx.Relationships, risks, today);

        string AppNames(IEnumerable<Guid> ids) => string.Join(", ", ids
            .Where(ctx.ElementsById.ContainsKey)
            .Select(id => FormatElementName(ctx.ElementsById[id]))
            .OrderBy(n => n, StringComparer.OrdinalIgnoreCase));

        foreach (var dataObj in scopedElements.Where(e => DataGovernanceElementTypes.IsSupported(e.ElementType)))
        {
            if (!dataAnalysis.Objects.TryGetValue(dataObj.Id, out var info)) continue;

            // Potential master-data redundancy: several writers, but no system of record defined (suppressed once a SoR exists).
            if (info.Conflicts.Any(c => c.Code == DataConflictCodes.MasterConflict))
            {
                findings.Add(new ConsistencyFindingDto(
                    Severity: "Warning",
                    Code: "REDUNDANT_DATA_ACCESS",
                    Message: $"Potenzielle Daten-Redundanz: {info.WriterApplicationIds.Count} Applikationen schreiben auf „{FormatElementName(dataObj)}“ ({AppNames(info.WriterApplicationIds)}), ein führendes System ist nicht festgelegt.",
                    ElementId: dataObj.Id,
                    ElementTitle: dataObj.Title,
                    ElementAlias: dataObj.Alias,
                    ElementType: dataObj.ElementType,
                    Hint: "Führendes System (System of Record) am Datenobjekt oder an der Zugriffsbeziehung festlegen oder reine Lesezugriffe als CRUD „R“ bzw. AccessType „Read“ erfassen.",
                    CanRunImpactAnalysis: true));
            }

            // Contradicting masters: explicit system of record vs. marked Access relationship(s).
            foreach (var mismatch in info.Conflicts.Where(c => c.Code == DataConflictCodes.SystemOfRecordMismatch))
            {
                findings.Add(new ConsistencyFindingDto(
                    Severity: "Warning",
                    Code: "DATA_MASTER_CONFLICT",
                    Message: $"Widersprüchliche führende Quelle für „{FormatElementName(dataObj)}“: {mismatch.Message}",
                    ElementId: dataObj.Id,
                    ElementTitle: dataObj.Title,
                    ElementAlias: dataObj.Alias,
                    ElementType: dataObj.ElementType,
                    Hint: "Genau ein führendes System festlegen: entweder am Datenobjekt oder an genau einer Zugriffsbeziehung.",
                    CanRunImpactAnalysis: true));
            }

            foreach (var retiring in info.Conflicts.Where(c => c.Code == DataConflictCodes.SystemOfRecordRetiring))
            {
                var sorName = retiring.ApplicationElementId.HasValue && ctx.ElementsById.TryGetValue(retiring.ApplicationElementId.Value, out var sorEl)
                    ? FormatElementName(sorEl)
                    : "unbekannt";
                findings.Add(new ConsistencyFindingDto(
                    Severity: "Warning",
                    Code: "SYSTEM_OF_RECORD_RETIRING",
                    Message: $"Das führende System „{sorName}“ von „{FormatElementName(dataObj)}“ wird abgelöst oder erreicht innerhalb von {DataGovernanceCalculator.RetiringHorizonMonths} Monaten das Lebensende.",
                    ElementId: dataObj.Id,
                    ElementTitle: dataObj.Title,
                    ElementAlias: dataObj.Alias,
                    ElementType: dataObj.ElementType,
                    Hint: "Nachfolgesystem als neue führende Quelle festlegen und Datenmigration planen.",
                    CanRunImpactAnalysis: true));
            }

            if (dataObj.DataContainsPersonalData == true && string.IsNullOrWhiteSpace(dataObj.DataDeletionMechanism))
            {
                var retireApps = info.WriterApplicationIds
                    .Concat(info.ResolvedSystemOfRecordId.HasValue ? [info.ResolvedSystemOfRecordId.Value] : [])
                    .Distinct()
                    .Where(id => ctx.AppPortfolioByElementId.TryGetValue(id, out var m) &&
                                 m.EffectiveRecommendation == PortfolioRecommendations.Retire)
                    .ToList();
                if (retireApps.Count > 0)
                {
                    findings.Add(new ConsistencyFindingDto(
                        Severity: "Warning",
                        Code: "DELETION_CONCEPT_MISSING",
                        Message: $"Personendaten „{FormatElementName(dataObj)}“ werden von einer abzulösenden Applikation ({AppNames(retireApps)}) geschrieben oder geführt, aber es ist kein Löschmechanismus erfasst.",
                        ElementId: dataObj.Id,
                        ElementTitle: dataObj.Title,
                        ElementAlias: dataObj.Alias,
                        ElementType: dataObj.ElementType,
                        Hint: "Löschmechanismus erfassen, damit Personendaten bei der Ablösung nachweisbar gelöscht oder migriert werden.",
                        CanRunImpactAnalysis: true));
                }
            }
        }

        var status = findings.Any(f => f.Severity == "Warning") ? "Warning" : "Passed";
        var summary = findings.Count == 0
            ? "Keine auffälligen Service- oder Datenobjekt-Redundanzen erkannt."
            : $"{findings.Count} potenzielle Redundanz(en) in Services oder Datenobjekten erkannt.";

        return new ConsistencyRuleResultDto(
            RuleId: "redundancies-and-data-silos",
            Category: "Redundanz & Daten",
            Title: "Service-Redundanzen & Stammdaten-Silos",
            Status: status,
            Summary: summary,
            FindingCount: findings.Count,
            Findings: findings);
    }

    private ConsistencyRuleResultDto EvaluatePortfolioAndGovernanceRule(
        ProjectGraphContext ctx,
        IReadOnlyList<ModelElement> scopedElements,
        DateOnly today)
    {
        var findings = new List<ConsistencyFindingDto>();

        // 1. White-Spot Capabilities (using full ArchiMate 3.2 multi-hop derivation from active applications!)
        var appToCapabilities = DeriveApplicationCapabilitiesMap(ctx.Elements, ctx.Relationships);
        var coveredCapabilityIds = new HashSet<Guid>();
        foreach (var (appId, capSet) in appToCapabilities)
        {
            if (ctx.AppPortfolioByElementId.TryGetValue(appId, out var meta) && IsNonActiveLifecycle(meta.LifecycleStatus))
            {
                continue;
            }
            foreach (var capId in capSet)
            {
                coveredCapabilityIds.Add(capId);
            }
        }

        foreach (var cap in scopedElements.Where(e => e.ElementType == ElementTypes.ArchiMateCapability))
        {
            if (!coveredCapabilityIds.Contains(cap.Id))
            {
                findings.Add(new ConsistencyFindingDto(
                    Severity: "Warning",
                    Code: "CAPABILITY_WHITE_SPOT",
                    Message: $"White Spot: Capability „{FormatElementName(cap)}“ wird weder direkt noch indirekt (über Services/Prozesse) von einer aktiven Applikation unterstützt.",
                    ElementId: cap.Id,
                    ElementTitle: cap.Title,
                    ElementAlias: cap.Alias,
                    ElementType: cap.ElementType,
                    Hint: "Prüfen, ob dies eine bewusste strategische Lücke (Build/Gap) ist oder eine fehlende Modellverknüpfung."));
            }
        }

        // 2. Portfolio / Plateau / Exception governance contradictions
        var scopedApps = scopedElements.Where(e => e.ElementType == ElementTypes.ArchiMateApplicationComponent).ToList();
        foreach (var app in scopedApps)
        {
            ctx.AppPortfolioByElementId.TryGetValue(app.Id, out var meta);
            var openExceptions = ctx.ExceptionsByAppId.GetValueOrDefault(app.Id)?.Where(e => !e.ClosedAt.HasValue).ToList() ?? [];

            if (meta?.EffectiveRecommendation == PortfolioRecommendations.Retire &&
                meta.ActivePlateauTargetStatus == PortfolioTargetStatuses.InTarget)
            {
                findings.Add(new ConsistencyFindingDto(
                    Severity: "Error",
                    Code: "RETIRE_APP_IN_TARGET_PLATEAU",
                    Message: $"Widerspruch: „{FormatElementName(app)}“ hat die TIME-Empfehlung „Ausser Betrieb nehmen“ (Retire), ist im aktiven Zielbild-Plateau aber als „Im Zielbild“ (InTarget) markiert.",
                    ElementId: app.Id,
                    ElementTitle: app.Title,
                    ElementAlias: app.Alias,
                    ElementType: app.ElementType,
                    Hint: "Entweder Zielbildstatus auf OutOfTarget/Transition korrigieren oder manuelle TIME-Empfehlung begründen."));
            }

            foreach (var ex in openExceptions.Where(e => e.ExpiresAt.HasValue && e.ExpiresAt.Value < today))
            {
                findings.Add(new ConsistencyFindingDto(
                    Severity: "Error",
                    Code: "EXPIRED_OPEN_EXCEPTION",
                    Message: $"Abgelaufene offene Architektur-Ausnahme „{ex.Title}“ an „{FormatElementName(app)}“ (abgelaufen am {ex.ExpiresAt:yyyy-MM-dd}).",
                    ElementId: app.Id,
                    ElementTitle: app.Title,
                    ElementAlias: app.Alias,
                    ElementType: app.ElementType,
                    Hint: "Ausnahme im Portfolio schliessen oder Verlängerung mit neuem Ablaufdatum freigeben."));
            }

            if (meta?.LifecycleStatus == PortfolioLifecycleStatuses.Active)
            {
                // Upstream technologies serving this active application
                var upstream = TraverseImpactGraph(ctx, app.Id, ImpactAnalysisDirections.Upstream, 5, false, false, false);
                var retiredTechs = upstream.Reached.Keys
                    .Select(id => ctx.ElementsById[id])
                    .Where(e => TechnologyElementTypes.IsSupported(e.ElementType) &&
                                e.TechnologyStandardStatus == TechnologyStandardStatuses.Retired)
                    .ToList();

                if (retiredTechs.Count > 0 && openExceptions.Count == 0)
                {
                    findings.Add(new ConsistencyFindingDto(
                        Severity: "Warning",
                        Code: "ACTIVE_APP_ON_RETIRED_TECH_NO_EXCEPTION",
                        Message: $"Produktive Applikation „{FormatElementName(app)}“ läuft auf ausgemusterter Technologie ({string.Join(", ", retiredTechs.Select(FormatElementName))}) ohne offene Architektur-Ausnahme.",
                        ElementId: app.Id,
                        ElementTitle: app.Title,
                        ElementAlias: app.Alias,
                        ElementType: app.ElementType,
                        Hint: "Ablösung einplanen oder eine befristete Ausnahme im Applikationsportfolio dokumentieren.",
                        CanRunImpactAnalysis: true));
                }
            }

            if (meta?.EffectiveRecommendation == PortfolioRecommendations.Invest &&
                appToCapabilities.TryGetValue(app.Id, out var realizedCaps) &&
                realizedCaps.Count > 0)
            {
                var allLowPriority = realizedCaps.All(capId =>
                    ctx.CapabilityMetaById.TryGetValue(capId, out var cMeta) &&
                    (cMeta.Differentiation == CapabilityDifferentiations.Commodity ||
                     cMeta.ActivePlateauDecision == CapabilityPlateauDecisions.Stop));
                if (allLowPriority)
                {
                    findings.Add(new ConsistencyFindingDto(
                        Severity: "Warning",
                        Code: "INVEST_ON_COMMODITY_OR_STOP_CAPABILITY",
                        Message: $"Applikation „{FormatElementName(app)}“ hat die Empfehlung „Investieren“, unterstützt aber ausschliesslich Standard-(Commodity-) oder „Stop“-Capabilities.",
                        ElementId: app.Id,
                        ElementTitle: app.Title,
                        ElementAlias: app.Alias,
                        ElementType: app.ElementType,
                        Hint: "Investitionsschwerpunkt auf differenzierende bzw. „Start“/„Improve“-Capabilities prüfen."));
                }
            }
        }

        var status = findings.Any(f => f.Severity == "Error") ? "Error" : findings.Count > 0 ? "Warning" : "Passed";
        var summary = findings.Count == 0
            ? "Capabilities sind abgedeckt und Portfolio-, Plateau- sowie Ausnahmedaten sind widerspruchsfrei."
            : $"{findings.Count} Hinweis(e) zu Capability-White-Spots oder Portfolio-Widersprüchen.";

        return new ConsistencyRuleResultDto(
            RuleId: "portfolio-plateau-governance",
            Category: "Portfolio & Qualität",
            Title: "Capability-White-Spots, Zielbild & Ausnahmen",
            Status: status,
            Summary: summary,
            FindingCount: findings.Count,
            Findings: findings);
    }

    private static ConsistencyRuleResultDto EvaluateIntegrationAndInformationFlowRule(
        Guid projectId,
        ProjectGraphContext ctx,
        HashSet<Guid> scopedElementIdSet,
        DateTime nowUtc)
    {
        var appMeta = new Dictionary<Guid, InformationFlowAppMeta>();
        foreach (var el in ctx.Elements.Where(e =>
                     e.ElementType == ElementTypes.ArchiMateApplicationComponent ||
                     e.ElementType == ElementTypes.ArchiMateApplicationCollaboration))
        {
            ctx.AppPortfolioByElementId.TryGetValue(el.Id, out var snap);
            appMeta[el.Id] = new InformationFlowAppMeta(
                EffectiveRecommendation: snap?.EffectiveRecommendation,
                BusinessCriticality: snap?.BusinessCriticality,
                LifecycleStatus: snap?.LifecycleStatus,
                EndOfLifeDate: snap?.EndOfLifeDate,
                OrganizationalUnit: snap?.OrganizationalUnit,
                ApplicationCategory: snap?.ApplicationCategory,
                OwnerDisplayName: null);
        }

        var flowInput = new InformationFlowInput
        {
            ProjectId = projectId,
            GeneratedAtUtc = nowUtc,
            Elements = ctx.Elements,
            Relationships = ctx.Relationships,
            WorkspaceNamesById = new Dictionary<Guid, string> { [projectId] = string.Empty },
            PackagePathsById = ctx.PackagePaths,
            AppMetaByElementId = appMeta,
            ViewsByElementId = ctx.ViewsByElementId
        };

        var flow = InformationFlowCalculator.Analyze(flowInput, new InformationFlowOptions());
        var findings = new List<ConsistencyFindingDto>();

        foreach (var node in flow.Nodes.Where(n =>
                     n.HubClassification == InformationFlowHubClassifications.HiddenHub &&
                     scopedElementIdSet.Contains(n.ElementId)))
        {
            var el = ctx.ElementsById[node.ElementId];
            findings.Add(new ConsistencyFindingDto(
                Severity: node.HubSeverity,
                Code: "HIDDEN_INTEGRATION_HUB",
                Message: $"Versteckter Integrations-Hub: „{FormatElementName(el)}“ verbindet {node.DistinctPartnerCount} Applikationen (Betweenness {node.BetweennessCentrality:0.00}), ist aber nicht als Integrationsplattform deklariert.",
                ElementId: node.ElementId,
                ElementTitle: node.Title,
                ElementAlias: node.Alias,
                ElementType: node.ElementType,
                Hint: "Integrationsplattform (z. B. API-Gateway oder Event-Broker) zwischenschalten oder Applikationskategorie prüfen, falls es sich bereits um eine Plattform handelt.",
                CanRunImpactAnalysis: true));
        }

        foreach (var edge in flow.Edges.Where(e =>
                     e.IsFragileP2p &&
                     (scopedElementIdSet.Contains(e.SourceElementId) || scopedElementIdSet.Contains(e.TargetElementId))))
        {
            var src = ctx.ElementsById[edge.SourceElementId];
            var tgt = ctx.ElementsById[edge.TargetElementId];
            var arrow = edge.IsBidirectional ? "↔" : "→";
            findings.Add(new ConsistencyFindingDto(
                Severity: edge.P2pSeverity,
                Code: "FRAGILE_P2P_INTEGRATION",
                Message: $"Fragile Punkt-zu-Punkt-Kopplung: „{FormatElementName(src)}“ {arrow} „{FormatElementName(tgt)}“ ohne entkoppelnde Schnittstelle ({string.Join(", ", edge.P2pReasons)}).",
                ElementId: src.Id,
                ElementTitle: src.Title,
                ElementAlias: src.Alias,
                ElementType: src.ElementType,
                RelationshipId: edge.RelationshipIds.Count > 0 ? edge.RelationshipIds[0] : null,
                Hint: "Kopplung über ein Application Interface, einen Application Service oder eine Integrationsplattform entkoppeln.",
                CanRunImpactAnalysis: true));
        }

        if (flow.Summary.EdgeCount >= 5 && flow.Summary.P2pRatioPercent >= 70m)
        {
            findings.Add(new ConsistencyFindingDto(
                Severity: "Warning",
                Code: "P2P_SPAGHETTI_LANDSCAPE",
                Message: $"Hoher Punkt-zu-Punkt-Anteil im Workspace: {flow.Summary.P2pEdgeCount} von {flow.Summary.EdgeCount} Informationsflüssen ({flow.Summary.P2pRatioPercent:0.#} %) sind unentkoppelt.",
                Hint: "Integrationsplattform, Application Interfaces oder Application Services einführen, um direkte Kopplungen abzubauen."));
        }

        findings = findings
            .OrderByDescending(f => InformationFlowSeverities.Rank(f.Severity))
            .ThenBy(f => f.Code, StringComparer.Ordinal)
            .ThenBy(f => f.ElementTitle ?? string.Empty, StringComparer.OrdinalIgnoreCase)
            .ToList();

        var status = findings.Any(f => f.Severity == "Error")
            ? "Error"
            : findings.Count > 0 ? "Warning" : "Passed";

        var summary = findings.Count == 0
            ? $"Keine versteckten Integrations-Hubs oder fragilen Punkt-zu-Punkt-Kopplungen erkannt ({flow.Summary.ApplicationCount} Applikationen, {flow.Summary.EdgeCount} Flüsse)."
            : $"{findings.Count} Integrations- oder Datenfluss-Befund(e) erkannt ({flow.Summary.HiddenHubCount} versteckte Hubs, {flow.Summary.FragileP2pCount} fragile Punkt-zu-Punkt-Kopplungen).";

        return new ConsistencyRuleResultDto(
            RuleId: "integration-and-information-flow",
            Category: "Integration & Datenfluss",
            Title: "Integrations-Hubs & Punkt-zu-Punkt-Kopplungen",
            Status: status,
            Summary: summary,
            FindingCount: findings.Count,
            Findings: findings);
    }

    // =========================================================================
    // SHARED MULTI-HOP DERIVATION HELPERS (ALSO REUSED BY PORTFOLIOSERVICE)
    // =========================================================================

    /// <summary>
    /// Derives all ArchiMate Capabilities supported by each ApplicationComponent both directly
    /// (ApplicationComponent --Realization--> Capability) and indirectly via ArchiMate 3.2 structural/serving
    /// chains (e.g. AppComponent -> AppService/Function/Process -> BusinessService/Process/Function -> Capability).
    /// Deliberately does NOT traverse horizontal Flow or Association edges between peer applications.
    /// </summary>
    public static Dictionary<Guid, HashSet<Guid>> DeriveApplicationCapabilitiesMap(
        IReadOnlyList<ModelElement> allElements,
        IReadOnlyList<ModelRelationship> allRelationships)
    {
        var elementsById = allElements.ToDictionary(e => e.Id);
        var outgoing = new Dictionary<Guid, List<ModelRelationship>>();

        foreach (var rel in allRelationships)
        {
            if (rel.RelationshipType is not (
                RelationshipTypes.Realization or
                RelationshipTypes.Serving or
                RelationshipTypes.Assignment or
                RelationshipTypes.Composition or
                RelationshipTypes.Aggregation))
            {
                continue;
            }

            if (!outgoing.TryGetValue(rel.SourceElementId!.Value, out var list))
            {
                list = new List<ModelRelationship>();
                outgoing[rel.SourceElementId!.Value] = list;
            }
            list.Add(rel);
        }

        static bool IsAllowedIntermediate(string elementType) => elementType is
            ElementTypes.ArchiMateApplicationService or
            ElementTypes.ArchiMateApplicationFunction or
            ElementTypes.ArchiMateApplicationProcess or
            ElementTypes.ArchiMateApplicationInteraction or
            ElementTypes.ArchiMateApplicationInterface or
            ElementTypes.ArchiMateApplicationCollaboration or
            ElementTypes.ArchiMateBusinessService or
            ElementTypes.ArchiMateBusinessProcess or
            ElementTypes.ArchiMateBusinessFunction or
            ElementTypes.ArchiMateBusinessInteraction or
            ElementTypes.ArchiMateBusinessInterface or
            ElementTypes.ArchiMateProduct;

        var result = new Dictionary<Guid, HashSet<Guid>>();
        foreach (var app in allElements.Where(e => e.ElementType == ElementTypes.ArchiMateApplicationComponent))
        {
            var caps = new HashSet<Guid>();
            var visited = new HashSet<Guid> { app.Id };
            var queue = new Queue<(Guid Id, int Depth)>();
            queue.Enqueue((app.Id, 0));

            while (queue.Count > 0)
            {
                var (curId, depth) = queue.Dequeue();
                if (depth >= 6) continue;
                if (!outgoing.TryGetValue(curId, out var rels)) continue;

                foreach (var rel in rels)
                {
                    if (!elementsById.TryGetValue(rel.TargetElementId!.Value, out var tgt)) continue;

                    if (tgt.ElementType == ElementTypes.ArchiMateCapability)
                    {
                        caps.Add(tgt.Id);
                        continue;
                    }

                    if (IsAllowedIntermediate(tgt.ElementType) && visited.Add(tgt.Id))
                    {
                        queue.Enqueue((tgt.Id, depth + 1));
                    }
                }
            }

            if (caps.Count > 0)
            {
                result[app.Id] = caps;
            }
        }

        return result;
    }

    // =========================================================================
    // GRAPH TRAVERSAL & ARCHIMATE 3.2 WEAKEST-LINK DERIVATION
    // =========================================================================

    private sealed record DirectedStep(
        Guid FromId,
        Guid ToId,
        ModelRelationship Relationship,
        string EffectiveRelType);

    private sealed record ReachedNodeState(
        Guid ElementId,
        int MinHop,
        int DerivedStrength,
        string DerivedRelationship,
        IReadOnlyList<Guid> PathElementIds,
        IReadOnlyList<Guid> PathRelationshipIds);

    private sealed record TraversalResult(
        Dictionary<Guid, ReachedNodeState> Reached,
        HashSet<Guid> AllTraversedRelationshipIds);

    /// <summary>
    /// Union of a downstream and an upstream traversal. An element reached in both keeps the smaller hop count;
    /// on a tie the downstream state wins.
    /// </summary>
    private static TraversalResult MergeTraversals(
        TraversalResult downstream,
        TraversalResult upstream,
        Dictionary<Guid, string> reachedDirections)
    {
        var reached = new Dictionary<Guid, ReachedNodeState>(downstream.Reached);
        foreach (var id in downstream.Reached.Keys) reachedDirections[id] = ImpactAnalysisDirections.Downstream;
        foreach (var (id, state) in upstream.Reached)
        {
            if (reached.TryGetValue(id, out var existing) && existing.MinHop <= state.MinHop) continue;
            reached[id] = state;
            reachedDirections[id] = ImpactAnalysisDirections.Upstream;
        }

        var relationships = new HashSet<Guid>(downstream.AllTraversedRelationshipIds);
        relationships.UnionWith(upstream.AllTraversedRelationshipIds);
        return new TraversalResult(reached, relationships);
    }

    private static TraversalResult TraverseImpactGraph(
        ProjectGraphContext ctx,
        Guid rootId,
        string direction,
        int maxDepth,
        bool includeInfluence,
        bool includeAssociations,
        bool onlyActiveLifecycle)
    {
        var isUpstream = string.Equals(direction, ImpactAnalysisDirections.Upstream, StringComparison.Ordinal);

        // Build adjacency list in traversal direction
        var adjacency = new Dictionary<Guid, List<DirectedStep>>();
        void AddEdge(Guid fromId, Guid toId, ModelRelationship rel, string effType)
        {
            if (fromId == toId) return;
            var actualFrom = isUpstream ? toId : fromId;
            var actualTo = isUpstream ? fromId : toId;
            if (!adjacency.TryGetValue(actualFrom, out var list))
            {
                list = new List<DirectedStep>();
                adjacency[actualFrom] = list;
            }
            list.Add(new DirectedStep(actualFrom, actualTo, rel, effType));
        }

        foreach (var rel in ctx.Relationships)
        {
            if (!ctx.ElementsById.TryGetValue(rel.SourceElementId!.Value, out var src) ||
                !ctx.ElementsById.TryGetValue(rel.TargetElementId!.Value, out var tgt))
            {
                continue;
            }

            foreach (var (fromId, toId, effType) in GetImpactPropagationDirections(src, tgt, rel, rootId, includeInfluence, includeAssociations))
            {
                AddEdge(fromId, toId, rel, effType);
            }
        }

        var reached = new Dictionary<Guid, ReachedNodeState>();
        var traversedRels = new HashSet<Guid>();

        // BFS layer-by-layer so MinHop is guaranteed minimal; within the same hop prefer stronger derived relationship
        var currentFrontier = new Dictionary<Guid, ReachedNodeState>
        {
            [rootId] = new ReachedNodeState(
                ElementId: rootId,
                MinHop: 0,
                DerivedStrength: 10,
                DerivedRelationship: string.Empty,
                PathElementIds: [rootId],
                PathRelationshipIds: [])
        };

        for (var hop = 1; hop <= maxDepth && currentFrontier.Count > 0; hop++)
        {
            var nextFrontier = new Dictionary<Guid, ReachedNodeState>();

            foreach (var state in currentFrontier.Values)
            {
                if (!adjacency.TryGetValue(state.ElementId, out var steps)) continue;

                foreach (var step in steps)
                {
                    if (step.ToId == rootId) continue;

                    var targetEl = ctx.ElementsById[step.ToId];
                    if (onlyActiveLifecycle &&
                        ctx.AppPortfolioByElementId.TryGetValue(targetEl.Id, out var appMeta) &&
                        IsNonActiveLifecycle(appMeta.LifecycleStatus))
                    {
                        continue;
                    }

                    // Do not traverse *through* a Plateau/Grouping into sibling elements unless root is itself that Plateau
                    if (state.ElementId != rootId &&
                        ctx.ElementsById[state.ElementId].ElementType == ElementTypes.ArchiMatePlateau &&
                        step.Relationship.RelationshipType is RelationshipTypes.Aggregation or RelationshipTypes.Composition)
                    {
                        continue;
                    }

                    traversedRels.Add(step.Relationship.Id);

                    var (derivedRel, derivedRank) = CombineWeakestLink(
                        state.MinHop == 0 ? null : state.DerivedRelationship,
                        state.MinHop == 0 ? 10 : state.DerivedStrength,
                        step.EffectiveRelType,
                        targetEl.ElementType,
                        isUpstream);

                    // Already settled at an earlier hop? Keep shortest hop, but relationship is still part of the impact subgraph!
                    if (reached.ContainsKey(step.ToId))
                    {
                        continue;
                    }

                    var candidate = new ReachedNodeState(
                        ElementId: step.ToId,
                        MinHop: hop,
                        DerivedStrength: derivedRank,
                        DerivedRelationship: derivedRel,
                        PathElementIds: [.. state.PathElementIds, step.ToId],
                        PathRelationshipIds: [.. state.PathRelationshipIds, step.Relationship.Id]);

                    if (!nextFrontier.TryGetValue(step.ToId, out var existingNext) ||
                        candidate.DerivedStrength > existingNext.DerivedStrength)
                    {
                        nextFrontier[step.ToId] = candidate;
                    }
                }
            }

            foreach (var (id, nodeState) in nextFrontier)
            {
                reached[id] = nodeState;
            }

            currentFrontier = nextFrontier;
        }

        // Keep only relationships whose both endpoints are in root ∪ reached so edges never dangle
        var activeNodeSet = new HashSet<Guid>(reached.Keys) { rootId };
        var validTraversedRels = new HashSet<Guid>();
        foreach (var relId in traversedRels)
        {
            if (ctx.RelationshipById.TryGetValue(relId, out var rel) &&
                activeNodeSet.Contains(rel.SourceElementId!.Value) &&
                activeNodeSet.Contains(rel.TargetElementId!.Value))
            {
                validTraversedRels.Add(relId);
            }
        }

        return new TraversalResult(reached, validTraversedRels);
    }

    private static IEnumerable<(Guid FromId, Guid ToId, string EffectiveRelType)> GetImpactPropagationDirections(
        ModelElement src,
        ModelElement tgt,
        ModelRelationship rel,
        Guid rootId,
        bool includeInfluence,
        bool includeAssociations)
    {
        var type = rel.RelationshipType;
        var isUml = UmlRelationshipMatrix.IsUmlElement(src.ElementType) && UmlRelationshipMatrix.IsUmlElement(tgt.ElementType);

        if (isUml)
        {
            switch (type)
            {
                case RelationshipTypes.Dependency:
                case RelationshipTypes.Usage:
                case RelationshipTypes.Abstraction:
                case RelationshipTypes.PackageImport:
                case RelationshipTypes.PackageMerge:
                case RelationshipTypes.Generalization:
                case RelationshipTypes.Include:
                    // Client (src) depends on Supplier (tgt) => failure/change in tgt impacts src
                    yield return (tgt.Id, src.Id, type);
                    yield break;

                case RelationshipTypes.Association:
                case RelationshipTypes.Connector:
                case RelationshipTypes.CommunicationPath:
                case RelationshipTypes.Trace:
                case RelationshipTypes.Anchor:
                    if (includeAssociations)
                    {
                        yield return (src.Id, tgt.Id, type);
                        yield return (tgt.Id, src.Id, type);
                    }
                    yield break;

                default:
                    yield return (src.Id, tgt.Id, type);
                    yield break;
            }
        }

        // ArchiMate, BPMN & Cross-Notation
        switch (type)
        {
            case RelationshipTypes.Composition:
            case RelationshipTypes.Aggregation:
                // Avoid propagating from an operational element up into a Plateau or out of a non-root Plateau
                if (src.ElementType == ElementTypes.ArchiMatePlateau && src.Id != rootId)
                {
                    yield break;
                }
                yield return (src.Id, tgt.Id, type);
                yield break;

            case RelationshipTypes.Assignment:
            case RelationshipTypes.Realization:
            case RelationshipTypes.Serving:
            case RelationshipTypes.Flow:
            case RelationshipTypes.Triggering:
            case RelationshipTypes.SequenceFlow:
            case RelationshipTypes.MessageFlow:
            case RelationshipTypes.DataAssociation:
                yield return (src.Id, tgt.Id, type);
                yield break;

            case RelationshipTypes.Specialization:
                // Generic (tgt) change impacts Specialized (src)
                yield return (tgt.Id, src.Id, type);
                yield break;

            case RelationshipTypes.Access:
                // Source accesses Target (DataObject / BusinessObject / Artifact)
                if (string.Equals(rel.AccessType, AccessTypes.Read, StringComparison.Ordinal))
                {
                    // Data outage impacts reader
                    yield return (tgt.Id, src.Id, RelationshipTypes.Access);
                }
                else if (string.Equals(rel.AccessType, AccessTypes.Write, StringComparison.Ordinal))
                {
                    // Writer outage impacts data
                    yield return (src.Id, tgt.Id, RelationshipTypes.Access);
                }
                else
                {
                    // ReadWrite or unspecified Access: data outage impacts consumer AND writer outage impacts data
                    yield return (src.Id, tgt.Id, RelationshipTypes.Access);
                    yield return (tgt.Id, src.Id, RelationshipTypes.Access);
                }
                yield break;

            case RelationshipTypes.Influence:
                if (includeInfluence)
                {
                    yield return (src.Id, tgt.Id, RelationshipTypes.Influence);
                }
                yield break;

            case RelationshipTypes.Association:
                if (includeAssociations)
                {
                    yield return (src.Id, tgt.Id, RelationshipTypes.Association);
                    if (rel.IsDirected != true)
                    {
                        yield return (tgt.Id, src.Id, RelationshipTypes.Association);
                    }
                }
                yield break;

            default:
                yield return (src.Id, tgt.Id, type);
                yield break;
        }
    }

    private static (string DerivedRelationship, int Strength) CombineWeakestLink(
        string? previousDerived,
        int previousStrength,
        string edgeRelationshipType,
        string targetElementType,
        bool isUpstream)
    {
        var edgeRank = GetRelationshipStrengthRank(edgeRelationshipType);

        if (!isUpstream && MotivationGoalImpactTypes.Contains(targetElementType) &&
            (previousDerived == "GoalImpact" || edgeRank >= 4))
        {
            return ("GoalImpact", Math.Min(previousStrength, edgeRank));
        }

        if (previousDerived is null)
        {
            return (edgeRelationshipType, edgeRank);
        }

        if (previousDerived == "GoalImpact")
        {
            return ("GoalImpact", Math.Min(previousStrength, edgeRank));
        }

        return edgeRank < previousStrength
            ? (edgeRelationshipType, edgeRank)
            : (previousDerived, previousStrength);
    }

    private static int GetRelationshipStrengthRank(string relationshipType) => relationshipType switch
    {
        RelationshipTypes.Composition => 8,
        RelationshipTypes.Aggregation => 7,
        RelationshipTypes.Specialization => 7,
        RelationshipTypes.Assignment => 6,
        RelationshipTypes.Realization => 5,
        RelationshipTypes.InterfaceRealization => 5,
        RelationshipTypes.Serving => 4,
        RelationshipTypes.Triggering => 4,
        RelationshipTypes.Flow => 4,
        RelationshipTypes.SequenceFlow => 4,
        RelationshipTypes.MessageFlow => 4,
        RelationshipTypes.Dependency => 4,
        RelationshipTypes.Usage => 4,
        RelationshipTypes.Access => 3,
        RelationshipTypes.DataAssociation => 3,
        RelationshipTypes.Influence => 2,
        RelationshipTypes.Association => 1,
        _ => 3
    };

    private static IReadOnlyList<ImpactChainHopDto> BuildChainHops(
        ProjectGraphContext ctx,
        ReachedNodeState targetState,
        string direction)
    {
        var isUpstream = string.Equals(direction, ImpactAnalysisDirections.Upstream, StringComparison.Ordinal);
        var hops = new List<ImpactChainHopDto>(targetState.PathRelationshipIds.Count);

        string? runningDerived = null;
        var runningStrength = 10;

        for (var i = 0; i < targetState.PathRelationshipIds.Count; i++)
        {
            var fromEl = ctx.ElementsById[targetState.PathElementIds[i]];
            var toEl = ctx.ElementsById[targetState.PathElementIds[i + 1]];
            var rel = ctx.RelationshipById[targetState.PathRelationshipIds[i]];

            var (derived, strength) = CombineWeakestLink(
                runningDerived,
                runningStrength,
                rel.RelationshipType,
                toEl.ElementType,
                isUpstream);
            runningDerived = derived;
            runningStrength = strength;

            var explanation = BuildHopExplanation(fromEl, toEl, rel, derived, isUpstream);

            hops.Add(new ImpactChainHopDto(
                Hop: i + 1,
                SourceElementId: fromEl.Id,
                SourceTitle: fromEl.Title,
                SourceAlias: fromEl.Alias,
                SourceElementType: fromEl.ElementType,
                SourceLayer: ResolveLayer(fromEl.ElementType),
                RelationshipId: rel.Id,
                RelationshipType: rel.RelationshipType,
                RelationshipName: rel.Name,
                TargetElementId: toEl.Id,
                TargetTitle: toEl.Title,
                TargetAlias: toEl.Alias,
                TargetElementType: toEl.ElementType,
                TargetLayer: ResolveLayer(toEl.ElementType),
                DerivedWeakestLink: derived,
                DerivedWeakestLinkLabel: FormatDerivedRelationshipLabel(derived),
                Explanation: explanation));
        }

        return hops;
    }

    private static string BuildHopExplanation(
        ModelElement fromEl,
        ModelElement toEl,
        ModelRelationship rel,
        string derived,
        bool isUpstream)
    {
        var labelSuffix = !string.IsNullOrWhiteSpace(rel.Name) ? $" („{rel.Name}“)" : string.Empty;
        if (isUpstream)
        {
            return $"„{fromEl.Title}“ stützt sich via {rel.RelationshipType}{labelSuffix} auf „{toEl.Title}“.";
        }

        if (derived == "GoalImpact")
        {
            return $"Wegfall von „{fromEl.Title}“ gefährdet das Motivationsziel „{toEl.Title}“ unmittelbar{labelSuffix}.";
        }

        return $"Ausfall/Änderung an „{fromEl.Title}“ wirkt via {rel.RelationshipType}{labelSuffix} auf „{toEl.Title}“ (Weakest Link: {FormatDerivedRelationshipLabel(derived)}).";
    }

    // =========================================================================
    // PROJECT GRAPH LOADING & METADATA HELPERS
    // =========================================================================

    private sealed record AppPortfolioSnapshot(
        string EffectiveRecommendation,
        string? BusinessCriticality,
        string? LifecycleStatus,
        decimal? AnnualOperatingCost,
        string? ActivePlateauTargetStatus,
        DateOnly? EndOfLifeDate = null,
        string? ApplicationCategory = null,
        string? OrganizationalUnit = null);

    private sealed record CapabilityMetaSnapshot(
        string? Differentiation,
        string? ActivePlateauDecision);

    private sealed class ProjectGraphContext
    {
        public required List<ModelRoot> ModelRoots { get; init; }
        public required List<Package> Packages { get; init; }
        public required Dictionary<Guid, Package> PackageById { get; init; }
        public required Dictionary<Guid, string> PackagePaths { get; init; }
        public required List<ModelElement> Elements { get; init; }
        public required Dictionary<Guid, ModelElement> ElementsById { get; init; }
        public required List<ModelRelationship> Relationships { get; init; }
        public required Dictionary<Guid, ModelRelationship> RelationshipById { get; init; }
        public required List<DiagramView> Views { get; init; }
        public required Dictionary<Guid, DiagramView> ViewById { get; init; }
        public required Dictionary<Guid, IReadOnlyList<ImpactViewRefDto>> ViewsByElementId { get; init; }
        public PortfolioConfig? PortfolioConfig { get; init; }
        public required Dictionary<Guid, AppPortfolioSnapshot> AppPortfolioByElementId { get; init; }
        public required Dictionary<Guid, CapabilityMetaSnapshot> CapabilityMetaById { get; init; }
        public required Dictionary<Guid, List<ApplicationExceptionRecord>> ExceptionsByAppId { get; init; }
    }

    private async Task<ProjectGraphContext> LoadProjectGraphContextAsync(Guid projectId, CancellationToken ct)
    {
        var roots = await _db.ModelRoots
            .AsNoTracking()
            .Where(r => r.ProjectId == projectId)
            .ToListAsync(ct);

        var packages = await _db.Packages
            .AsNoTracking()
            .Where(p => p.ProjectId == projectId)
            .ToListAsync(ct);

        var elements = await _db.ModelElements
            .AsNoTracking()
            .Include(e => e.Tags)
            .Where(e => e.ProjectId == projectId)
            .OrderBy(e => e.Title)
            .ThenBy(e => e.Id)
            .ToListAsync(ct);

        var relationships = await _db.ModelRelationships.ElementToElement()
            .AsNoTracking()
            .Include(r => r.ExchangedObjects)
            .Where(r => r.ProjectId == projectId)
            .ToListAsync(ct);

        var views = await _db.DiagramViews
            .AsNoTracking()
            .Include(v => v.Nodes)
            .Where(v => v.ProjectId == projectId)
            .OrderBy(v => v.Name)
            .ToListAsync(ct);

        var portfolioConfig = await _db.PortfolioConfigs
            .AsNoTracking()
            .SingleOrDefaultAsync(c => c.ProjectId == projectId, ct);

        var portfolioCriteria = await _db.PortfolioCriteria
            .AsNoTracking()
            .Where(c => c.ProjectId == projectId)
            .ToListAsync(ct);

        var assessments = await _db.ApplicationAssessments
            .AsNoTracking()
            .Include(a => a.CriterionScores)
            .Where(a => a.ProjectId == projectId)
            .ToListAsync(ct);

        var plateauStatuses = await _db.ApplicationPlateauStatuses
            .AsNoTracking()
            .Where(s => s.ProjectId == projectId)
            .ToListAsync(ct);

        var exceptions = await _db.ApplicationExceptions
            .AsNoTracking()
            .Where(ex => ex.ProjectId == projectId)
            .ToListAsync(ct);

        var capAssessments = await _db.CapabilityAssessments
            .AsNoTracking()
            .Where(a => a.ProjectId == projectId)
            .Select(a => new { a.ElementId, a.Differentiation })
            .ToListAsync(ct);

        var capDecisions = await _db.CapabilityPlateauDecisions
            .AsNoTracking()
            .Where(d => d.ProjectId == projectId)
            .ToListAsync(ct);

        var packagePaths = BuildPackagePaths(roots, packages);
        var viewsByElementId = new Dictionary<Guid, List<ImpactViewRefDto>>();
        foreach (var v in views)
        {
            var vRef = new ImpactViewRefDto(v.Id, v.Name, v.ViewType, v.ShortCode);
            foreach (var elementId in v.Nodes.Select(n => n.ElementId).Distinct())
            {
                if (!viewsByElementId.TryGetValue(elementId, out var list))
                {
                    list = new List<ImpactViewRefDto>();
                    viewsByElementId[elementId] = list;
                }
                list.Add(vRef);
            }
        }

        var activePlateauId = portfolioConfig?.ActivePlateauElementId;
        var activeStatusByAppId = activePlateauId.HasValue
            ? plateauStatuses
                .Where(s => s.PlateauElementId == activePlateauId.Value)
                .ToDictionary(s => s.ElementId, s => s.TargetStatus)
            : new Dictionary<Guid, string>();

        var bizThreshold = portfolioConfig?.BusinessThreshold ?? PortfolioDefaults.DefaultThreshold;
        var techThreshold = portfolioConfig?.TechnicalThreshold ?? PortfolioDefaults.DefaultThreshold;
        var assessmentByElementId = assessments.ToDictionary(a => a.ElementId);
        var appPortfolioMap = new Dictionary<Guid, AppPortfolioSnapshot>();

        foreach (var el in elements.Where(e => e.ElementType == ElementTypes.ArchiMateApplicationComponent))
        {
            assessmentByElementId.TryGetValue(el.Id, out var assessment);
            var scoreMap = assessment?.CriterionScores.ToDictionary(s => s.CriterionId, s => s.Score)
                           ?? new Dictionary<Guid, int>();
            var calc = PortfolioCalculator.Calculate(portfolioCriteria, scoreMap, bizThreshold, techThreshold);
            var manualRec = string.IsNullOrWhiteSpace(assessment?.ManualRecommendation) ? null : assessment!.ManualRecommendation;
            var effRec = manualRec ?? calc.AutoRecommendation;
            activeStatusByAppId.TryGetValue(el.Id, out var targetStatus);

            appPortfolioMap[el.Id] = new AppPortfolioSnapshot(
                EffectiveRecommendation: effRec,
                BusinessCriticality: assessment?.BusinessCriticality,
                LifecycleStatus: assessment?.LifecycleStatus,
                AnnualOperatingCost: assessment?.AnnualOperatingCost,
                ActivePlateauTargetStatus: targetStatus,
                EndOfLifeDate: assessment?.EndOfLifeDate,
                ApplicationCategory: assessment?.ApplicationCategory,
                OrganizationalUnit: assessment?.OrganizationalUnit);
        }

        var capMetaById = new Dictionary<Guid, CapabilityMetaSnapshot>();
        var capDiffMap = capAssessments.ToDictionary(x => x.ElementId, x => x.Differentiation);
        var capActiveDecMap = activePlateauId.HasValue
            ? capDecisions.Where(d => d.PlateauElementId == activePlateauId.Value).ToDictionary(d => d.ElementId, d => d.Decision)
            : new Dictionary<Guid, string>();
        foreach (var cap in elements.Where(e => e.ElementType == ElementTypes.ArchiMateCapability))
        {
            var diff = cap.CatalogEntryId.HasValue ? cap.CatalogCapabilityDifferentiation : capDiffMap.GetValueOrDefault(cap.Id);
            var dec = capActiveDecMap.GetValueOrDefault(cap.Id);
            capMetaById[cap.Id] = new CapabilityMetaSnapshot(diff, dec);
        }

        return new ProjectGraphContext
        {
            ModelRoots = roots,
            Packages = packages,
            PackageById = packages.ToDictionary(p => p.Id),
            PackagePaths = packagePaths,
            Elements = elements,
            ElementsById = elements.ToDictionary(e => e.Id),
            Relationships = relationships,
            RelationshipById = relationships.ToDictionary(r => r.Id),
            Views = views,
            ViewById = views.ToDictionary(v => v.Id),
            ViewsByElementId = viewsByElementId.ToDictionary(kvp => kvp.Key, kvp => (IReadOnlyList<ImpactViewRefDto>)kvp.Value),
            PortfolioConfig = portfolioConfig,
            AppPortfolioByElementId = appPortfolioMap,
            CapabilityMetaById = capMetaById,
            ExceptionsByAppId = exceptions.GroupBy(e => e.ElementId).ToDictionary(g => g.Key, g => g.ToList())
        };
    }

    private static ModelElement? ResolveElement(IReadOnlyList<ModelElement> elements, string idOrTitle)
    {
        var needle = idOrTitle.Trim();
        if (Guid.TryParse(needle, out var parsedId))
        {
            return elements.FirstOrDefault(e => e.Id == parsedId);
        }

        return elements.FirstOrDefault(e => string.Equals(e.Alias, needle, StringComparison.OrdinalIgnoreCase))
               ?? elements.FirstOrDefault(e => string.Equals(e.Title, needle, StringComparison.OrdinalIgnoreCase))
               ?? elements.FirstOrDefault(e => e.Title.Contains(needle, StringComparison.OrdinalIgnoreCase));
    }

    private static ImpactElementSummaryDto BuildElementSummary(ProjectGraphContext ctx, ModelElement el)
    {
        var layer = ResolveLayer(el.ElementType);
        ctx.AppPortfolioByElementId.TryGetValue(el.Id, out var appMeta);
        return new ImpactElementSummaryDto(
            ElementId: el.Id,
            Title: el.Title,
            Alias: el.Alias,
            ElementType: el.ElementType,
            Layer: layer,
            LayerLabel: GetLayerLabel(layer),
            PackageId: el.PackageId,
            PackagePath: ctx.PackagePaths.GetValueOrDefault(el.PackageId, string.Empty),
            EffectiveRecommendation: appMeta?.EffectiveRecommendation,
            BusinessCriticality: appMeta?.BusinessCriticality,
            LifecycleStatus: appMeta?.LifecycleStatus,
            AnnualOperatingCost: appMeta?.AnnualOperatingCost,
            ActivePlateauTargetStatus: appMeta?.ActivePlateauTargetStatus,
            TechnologyStandardStatus: el.TechnologyStandardStatus,
            VendorSupportEndDate: el.VendorSupportEndDate,
            SlaTargetPercent: TryParseSlaPercent(el),
            Views: ctx.ViewsByElementId.GetValueOrDefault(el.Id) ?? []);
    }

    private static string ComputeImpactSeverity(
        ModelElement el,
        string layer,
        string derivedRelationship,
        AppPortfolioSnapshot? appMeta,
        int minHop)
    {
        if (derivedRelationship == "GoalImpact" || MotivationGoalImpactTypes.Contains(el.ElementType))
        {
            return "Critical";
        }

        if (appMeta?.BusinessCriticality == PortfolioCriticalities.VeryHigh)
        {
            return "Critical";
        }

        if (derivedRelationship is RelationshipTypes.Composition or RelationshipTypes.Realization or RelationshipTypes.Serving or RelationshipTypes.Assignment)
        {
            return minHop <= 2 || layer is "Strategy" or "Business" || appMeta?.BusinessCriticality == PortfolioCriticalities.High
                ? "High"
                : "Medium";
        }

        return "Medium";
    }

    private static string BuildTechRiskSuffix(ModelElement el, DateOnly today)
    {
        var parts = new List<string>();
        if (el.VendorSupportEndDate.HasValue && el.VendorSupportEndDate.Value < today)
        {
            parts.Add($"Support abgelaufen seit {el.VendorSupportEndDate:yyyy-MM-dd}");
        }
        if (el.TechnologyStandardStatus is TechnologyStandardStatuses.Retired or TechnologyStandardStatuses.Restricted)
        {
            parts.Add($"Standardstatus: {PortfolioService.FormatTechnologyStandardStatusLabel(el.TechnologyStandardStatus)}");
        }
        return parts.Count > 0 ? $" [{string.Join("; ", parts)}]" : string.Empty;
    }

    public static decimal? TryParseSlaPercent(ModelElement element)
    {
        if (element.Tags is null || element.Tags.Count == 0) return null;
        foreach (var tag in element.Tags)
        {
            if (!SlaTagKeys.Contains(tag.Key.Trim())) continue;
            var raw = (tag.Value ?? string.Empty).Trim().TrimEnd('%').Trim().Replace(',', '.');
            if (decimal.TryParse(raw, NumberStyles.Number, CultureInfo.InvariantCulture, out var pct) &&
                pct > 0m && pct <= 100m)
            {
                return pct;
            }
        }
        return null;
    }

    public static (decimal HoursPerYear, decimal MinutesPerYear) ComputeAnnualDowntimeBudget(decimal slaPercent)
    {
        var downtimeFraction = Math.Max(0m, 1m - slaPercent / 100m);
        var hours = Math.Round(HoursPerYear * downtimeFraction, 2);
        var minutes = Math.Round(HoursPerYear * 60m * downtimeFraction, 1);
        return (hours, minutes);
    }

    private static bool IsNonActiveLifecycle(string? lifecycle) =>
        string.Equals(lifecycle, PortfolioLifecycleStatuses.Planned, StringComparison.OrdinalIgnoreCase) ||
        string.Equals(lifecycle, PortfolioLifecycleStatuses.Retired, StringComparison.OrdinalIgnoreCase);

    public static string ResolveLayer(string elementType)
    {
        if (elementType.StartsWith("UML_", StringComparison.Ordinal)) return "UML";
        if (elementType.StartsWith("BPMN_", StringComparison.Ordinal)) return "BPMN";

        return elementType switch
        {
            ElementTypes.ArchiMateStakeholder or
            ElementTypes.ArchiMateDriver or
            ElementTypes.ArchiMateAssessment or
            ElementTypes.ArchiMateGoal or
            ElementTypes.ArchiMateOutcome or
            ElementTypes.ArchiMatePrinciple or
            ElementTypes.ArchiMateRequirement or
            ElementTypes.ArchiMateConstraint or
            ElementTypes.ArchiMateMeaning or
            ElementTypes.ArchiMateValue => "Motivation",

            ElementTypes.ArchiMateResource or
            ElementTypes.ArchiMateCapability or
            ElementTypes.ArchiMateValueStream or
            ElementTypes.ArchiMateCourseOfAction => "Strategy",

            ElementTypes.ArchiMateBusinessActor or
            ElementTypes.ArchiMateBusinessRole or
            ElementTypes.ArchiMateBusinessCollaboration or
            ElementTypes.ArchiMateBusinessInterface or
            ElementTypes.ArchiMateBusinessProcess or
            ElementTypes.ArchiMateBusinessFunction or
            ElementTypes.ArchiMateBusinessInteraction or
            ElementTypes.ArchiMateBusinessEvent or
            ElementTypes.ArchiMateBusinessService or
            ElementTypes.ArchiMateBusinessObject or
            ElementTypes.ArchiMateContract or
            ElementTypes.ArchiMateRepresentation or
            ElementTypes.ArchiMateProduct => "Business",

            ElementTypes.ArchiMateApplicationComponent or
            ElementTypes.ArchiMateApplicationCollaboration or
            ElementTypes.ArchiMateApplicationInterface or
            ElementTypes.ArchiMateApplicationFunction or
            ElementTypes.ArchiMateApplicationInteraction or
            ElementTypes.ArchiMateApplicationProcess or
            ElementTypes.ArchiMateApplicationEvent or
            ElementTypes.ArchiMateApplicationService or
            ElementTypes.ArchiMateDataObject => "Application",

            ElementTypes.ArchiMateNode or
            ElementTypes.ArchiMateDevice or
            ElementTypes.ArchiMateSystemSoftware or
            ElementTypes.ArchiMateTechnologyCollaboration or
            ElementTypes.ArchiMateTechnologyInterface or
            ElementTypes.ArchiMatePath or
            ElementTypes.ArchiMateCommunicationNetwork or
            ElementTypes.ArchiMateTechnologyFunction or
            ElementTypes.ArchiMateTechnologyProcess or
            ElementTypes.ArchiMateTechnologyInteraction or
            ElementTypes.ArchiMateTechnologyEvent or
            ElementTypes.ArchiMateTechnologyService or
            ElementTypes.ArchiMateArtifact or
            ElementTypes.ArchiMateEquipment or
            ElementTypes.ArchiMateFacility or
            ElementTypes.ArchiMateDistributionNetwork or
            ElementTypes.ArchiMateMaterial => "Technology",

            ElementTypes.ArchiMateWorkPackage or
            ElementTypes.ArchiMateDeliverable or
            ElementTypes.ArchiMateImplementationEvent or
            ElementTypes.ArchiMatePlateau or
            ElementTypes.ArchiMateGap => "Implementation",

            _ => "Composite"
        };
    }

    private static int GetArchiLayerElevation(string layer) => layer switch
    {
        "Technology" => 1,
        "Application" => 2,
        "Business" => 3,
        "Strategy" => 4,
        "Motivation" => 5,
        _ => 0
    };

    private static int GetLayerOrderIndex(string layer)
    {
        var idx = Array.IndexOf(LayerDisplayOrder, layer);
        return idx < 0 ? 99 : idx;
    }

    private static string GetLayerLabel(string layer) =>
        LayerLabels.TryGetValue(layer, out var label) ? label : layer;

    private static string FormatDerivedRelationshipLabel(string derived) => derived switch
    {
        "GoalImpact" => "Zielgefährdung",
        RelationshipTypes.Composition => "Composition",
        RelationshipTypes.Aggregation => "Aggregation",
        RelationshipTypes.Assignment => "Assignment",
        RelationshipTypes.Realization => "Realization",
        RelationshipTypes.Serving => "Serving",
        RelationshipTypes.Access => "Access",
        RelationshipTypes.Flow => "Flow",
        RelationshipTypes.Triggering => "Triggering",
        RelationshipTypes.Influence => "Influence",
        RelationshipTypes.Association => "Association",
        _ => derived
    };

    private static string FormatElementName(ModelElement el) =>
        string.IsNullOrWhiteSpace(el.Alias) && string.IsNullOrWhiteSpace(el.Title) && ElementTypes.IsJunction(el.ElementType)
            ? (el.ElementType == ElementTypes.ArchiMateAndJunction ? "And Junction" : "Or Junction")
            : string.IsNullOrWhiteSpace(el.Alias) ? el.Title : $"{el.Alias} {el.Title}";

    private static HashSet<Guid> CollectDescendantPackageIds(IReadOnlyList<Package> packages, Guid rootPackageId)
    {
        var childrenByParent = packages
            .Where(p => p.ParentPackageId.HasValue)
            .GroupBy(p => p.ParentPackageId!.Value)
            .ToDictionary(g => g.Key, g => g.Select(p => p.Id).ToList());

        var result = new HashSet<Guid> { rootPackageId };
        var queue = new Queue<Guid>();
        queue.Enqueue(rootPackageId);
        while (queue.Count > 0)
        {
            var cur = queue.Dequeue();
            if (!childrenByParent.TryGetValue(cur, out var children)) continue;
            foreach (var childId in children)
            {
                if (result.Add(childId))
                {
                    queue.Enqueue(childId);
                }
            }
        }
        return result;
    }

    private static Dictionary<Guid, string> BuildPackagePaths(IReadOnlyList<ModelRoot> roots, IReadOnlyList<Package> packages)
    {
        var rootById = roots.ToDictionary(r => r.Id, r => r.Name);
        var pkgById = packages.ToDictionary(p => p.Id);
        var paths = new Dictionary<Guid, string>(packages.Count);

        string Resolve(Guid id, HashSet<Guid> visiting)
        {
            if (paths.TryGetValue(id, out var cached)) return cached;
            if (!pkgById.TryGetValue(id, out var pkg) || !visiting.Add(id)) return string.Empty;
            var parentPath = pkg.ParentPackageId.HasValue
                ? Resolve(pkg.ParentPackageId.Value, visiting)
                : rootById.GetValueOrDefault(pkg.ModelRootId, string.Empty);
            var full = string.IsNullOrEmpty(parentPath) ? pkg.Name : $"{parentPath} / {pkg.Name}";
            paths[id] = full;
            return full;
        }

        foreach (var pkg in packages)
        {
            Resolve(pkg.Id, new HashSet<Guid>());
        }

        return paths;
    }
}
