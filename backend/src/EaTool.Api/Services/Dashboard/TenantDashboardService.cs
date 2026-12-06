using EaTool.Api.Contracts;
using EaTool.Api.Data;
using EaTool.Api.Domain;
using EaTool.Api.Services.Analysis;
using EaTool.Api.Services.Governance;
using EaTool.Api.Services.Inbox;
using EaTool.Api.Services.Portfolio;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;

namespace EaTool.Api.Services.Dashboard;

public sealed record DashboardServiceResult(int StatusCode, TenantDashboardDto? Value, string? Error)
{
    public bool IsSuccess => StatusCode is >= 200 and < 300;
    public static DashboardServiceResult Ok(TenantDashboardDto value) => new(StatusCodes.Status200OK, value, null);
    public static DashboardServiceResult Fail(int statusCode, string message) => new(statusCode, null, message);
}

/// <summary>
/// Cockpit across all workspaces of the active tenant that the person may read. It aggregates the existing per-workspace
/// evaluations (portfolio, quality, synchronization points, consistency check) and filters them on element level
/// by scope (tenant / department / own responsibility).
/// <para>
/// Visibility is re-checked on every request and never cached. Only the user-independent raw snapshot per workspace is
/// kept in memory for a short time (<see cref="SnapshotTtl"/>); <c>refresh</c> bypasses it.
/// </para>
/// </summary>
public sealed class TenantDashboardService
{
    public static readonly TimeSpan SnapshotTtl = TimeSpan.FromMinutes(2);
    public const int ExpiringExceptionDays = 90;
    public const int MaxFindings = 400;
    public const int MaxApplications = 500;
    public const int MaxActions = 50;
    private const int MaxSlaElements = 5;

    private static readonly HashSet<string> QualityFindingCodes = new(StringComparer.Ordinal)
    {
        "MISSING_OWNER",
        "INACTIVE_OWNER",
        "REVIEW_OVERDUE",
        "EMPTY_VIEW",
        "EOL_EXPIRED",
        "EXCEPTION_EXPIRED",
        "RETIRE_IN_TARGET"
    };

    private readonly EaToolDbContext _db;
    private readonly ProjectAccessService _access;
    private readonly PortfolioService _portfolio;
    private readonly EntityQualityService _quality;
    private readonly SynchronizationPointService _syncPoints;
    private readonly ModelAnalysisService _analysis;
    private readonly InboxService _inbox;
    private readonly IMemoryCache _cache;
    private readonly TimeProvider _time;

    public TenantDashboardService(
        EaToolDbContext db,
        ProjectAccessService access,
        PortfolioService portfolio,
        EntityQualityService quality,
        SynchronizationPointService syncPoints,
        ModelAnalysisService analysis,
        InboxService inbox,
        IMemoryCache cache,
        TimeProvider time)
    {
        _db = db;
        _access = access;
        _portfolio = portfolio;
        _quality = quality;
        _syncPoints = syncPoints;
        _analysis = analysis;
        _inbox = inbox;
        _cache = cache;
        _time = time;
    }

    private sealed record ProjectRow(Guid Id, string Name, Guid TeamId, string TeamName);

    private sealed record ElementMeta(Guid PackageId, Guid? OwnerUserId);

    private sealed record SpofSla(Guid ElementId, decimal Percent, decimal HoursPerYear);

    private sealed record WorkspaceSnapshot(
        ProjectRow Project,
        DateTime BuiltAt,
        string CurrencyCode,
        PortfolioOverviewDto Portfolio,
        IReadOnlyList<OwnedEntityItemDto> Quality,
        IReadOnlyList<SynchronizationPointDto> SyncPoints,
        ConsistencyCheckResponseDto? Consistency,
        IReadOnlyDictionary<Guid, ElementMeta> Elements,
        IReadOnlyDictionary<Guid, Guid?> PackageOwners,
        IReadOnlyList<SpofSla> SpofSla);

    // ---------------------------------------------------------------- entry point

    public async Task<DashboardServiceResult> GetAsync(
        Guid userId,
        DashboardFilterRequest request,
        bool refresh,
        CancellationToken ct = default)
    {
        var scope = DashboardScopes.Normalize(request.Scope);

        var teams = await _db.TeamMembers.AsNoTracking()
            .Where(m => m.UserId == userId)
            .Select(m => new DashboardTeamOptionDto(m.TeamId, m.Team!.Name))
            .ToListAsync(ct);
        teams = teams.OrderBy(t => t.Name, StringComparer.OrdinalIgnoreCase).ToList();
        var teamIds = teams.Select(t => t.Id).ToHashSet();

        Guid? teamId = null;
        if (scope == DashboardScopes.Team)
        {
            if (!request.TeamId.HasValue)
            {
                return DashboardServiceResult.Fail(StatusCodes.Status400BadRequest, "Bitte wähle eine Abteilung.");
            }

            // Anti-probing: a team the person does not belong to looks exactly like a team that does not exist.
            if (!teamIds.Contains(request.TeamId.Value))
            {
                return DashboardServiceResult.Fail(StatusCodes.Status404NotFound, "Abteilung nicht gefunden.");
            }

            teamId = request.TeamId;
        }

        var visible = await LoadVisibleProjectsAsync(userId, teamIds, ct);

        var selected = request.ProjectId.HasValue
            ? visible.Where(p => p.Project.Id == request.ProjectId.Value).Select(p => p.Project).ToList()
            : visible.Select(p => p.Project).ToList();
        if (request.ProjectId.HasValue && selected.Count == 0)
        {
            // Anti-probing: an unreadable workspace looks exactly like one that does not exist.
            return DashboardServiceResult.Fail(StatusCodes.Status404NotFound, "Workspace nicht gefunden.");
        }

        var accessById = visible.ToDictionary(p => p.Project.Id, p => p.Access);
        var today = DateOnly.FromDateTime(_time.GetUtcNow().UtcDateTime);

        var snapshots = new List<WorkspaceSnapshot>(selected.Count);
        foreach (var project in selected)
        {
            snapshots.Add(await GetSnapshotAsync(project, accessById[project.Id], refresh, ct));
        }

        Guid? plateauId = null;
        IReadOnlyList<DashboardPlateauOptionDto> plateaus = Array.Empty<DashboardPlateauOptionDto>();
        if (request.ProjectId.HasValue && snapshots.Count == 1)
        {
            plateaus = (snapshots[0].Portfolio.Plateaus ?? [])
                .Select(p => new DashboardPlateauOptionDto(p.ElementId, p.Title))
                .ToList();
            if (request.PlateauId.HasValue && plateaus.Any(p => p.ElementId == request.PlateauId.Value))
            {
                plateauId = request.PlateauId;
            }
        }

        var aggregates = new List<WorkspaceAggregate>(snapshots.Count);
        foreach (var snapshot in snapshots)
        {
            var aggregate = Aggregate(snapshot, new ScopeContext(scope, teamId, userId, snapshot), plateauId, today);
            if (scope != DashboardScopes.Tenant && !aggregate.HasContent)
            {
                continue;
            }

            aggregates.Add(aggregate);
        }

        var actions = await LoadActionsAsync(userId, request.ProjectId, ct);

        // "Stand" is the age of the oldest snapshot used, not the time of the request.
        var generatedAt = snapshots.Count > 0 ? snapshots.Min(x => x.BuiltAt) : _time.GetUtcNow().UtcDateTime;
        var dto = BuildDto(
            generatedAt, scope, teamId, request.ProjectId, plateauId,
            teams, visible.Select(p => p.Project).ToList(), plateaus, aggregates, actions);
        return DashboardServiceResult.Ok(dto);
    }

    // ---------------------------------------------------------------- visibility

    private async Task<List<(ProjectRow Project, ProjectAccessResult Access)>> LoadVisibleProjectsAsync(
        Guid userId,
        IReadOnlySet<Guid> teamIds,
        CancellationToken ct)
    {
        var result = new List<(ProjectRow, ProjectAccessResult)>();
        if (teamIds.Count == 0)
        {
            return result;
        }

        var teamIdList = teamIds.ToList();
        var sharedIds = await _db.ProjectTeamShares.AsNoTracking()
            .Where(s => teamIdList.Contains(s.TeamId))
            .Select(s => s.ProjectId)
            .Distinct()
            .ToListAsync(ct);

        var candidates = await _db.Projects.AsNoTracking()
            .Where(p => teamIdList.Contains(p.TeamId) || sharedIds.Contains(p.Id))
            .Select(p => new ProjectRow(p.Id, p.Name, p.TeamId, p.Team!.Name))
            .ToListAsync(ct);

        foreach (var project in candidates.OrderBy(p => p.Name, StringComparer.OrdinalIgnoreCase))
        {
            // Never cached: access can change at any time (membership, shares, role).
            var access = await _access.GetProjectAccessAsync(userId, project.Id, ct);
            if (access.CanRead)
            {
                result.Add((project, access));
            }
        }

        return result;
    }

    // ---------------------------------------------------------------- snapshot

    private async Task<WorkspaceSnapshot> GetSnapshotAsync(
        ProjectRow project,
        ProjectAccessResult access,
        bool refresh,
        CancellationToken ct)
    {
        var key = $"dashboard:snapshot:{project.Id:N}";
        if (!refresh && _cache.TryGetValue(key, out WorkspaceSnapshot? cached) && cached is not null)
        {
            return cached with { Project = project };
        }

        var snapshot = await BuildSnapshotAsync(project, access, ct);
        _cache.Set(key, snapshot, SnapshotTtl);
        return snapshot;
    }

    private async Task<WorkspaceSnapshot> BuildSnapshotAsync(ProjectRow project, ProjectAccessResult access, CancellationToken ct)
    {
        var portfolio = await _portfolio.GetOverviewAsync(project.Id, access, ct);
        var (quality, _) = await _quality.EvaluateProjectAsync(project.Id, access, null, ct);
        var syncPoints = await _syncPoints.GetForProjectAsync(project.Id, ct);
        var consistencyResult = await _analysis.CheckConsistencyAsync(project.Id, null, null, ct);
        var consistency = consistencyResult.IsSuccess ? consistencyResult.Value : null;

        var elements = await _db.ModelElements.AsNoTracking()
            .Where(e => e.ProjectId == project.Id)
            .Select(e => new { e.Id, e.PackageId, e.OwnerUserId })
            .ToDictionaryAsync(e => e.Id, e => new ElementMeta(e.PackageId, e.OwnerUserId), ct);
        var packageOwners = await _access.ResolveEffectivePackageOwnersAsync(project.Id, ct);

        // SLA budget of the top single points of failure (annual downtime budget from the SLA tag).
        var spofIds = (consistency?.Checks ?? [])
            .SelectMany(c => c.Findings)
            .Where(f => f.Code == "SPOF_HIGH_BLAST_RADIUS" && f.ElementId.HasValue)
            .Select(f => f.ElementId!.Value)
            .Distinct()
            .Take(MaxSlaElements)
            .ToList();
        var spofSla = new List<SpofSla>();
        if (spofIds.Count > 0)
        {
            var tagged = await _db.ModelElements.AsNoTracking()
                .Include(e => e.Tags)
                .Where(e => spofIds.Contains(e.Id))
                .ToListAsync(ct);
            foreach (var element in tagged)
            {
                var percent = ModelAnalysisService.TryParseSlaPercent(element);
                if (percent.HasValue)
                {
                    spofSla.Add(new SpofSla(element.Id, percent.Value, ModelAnalysisService.ComputeAnnualDowntimeBudget(percent.Value).HoursPerYear));
                }
            }
        }

        return new WorkspaceSnapshot(
            project,
            _time.GetUtcNow().UtcDateTime,
            string.IsNullOrWhiteSpace(portfolio.Config.CurrencyCode) ? "CHF" : portfolio.Config.CurrencyCode,
            portfolio,
            quality,
            syncPoints,
            consistency,
            elements,
            packageOwners,
            spofSla);
    }

    // ---------------------------------------------------------------- scope

    private sealed class ScopeContext
    {
        private readonly string _scope;
        private readonly Guid? _teamId;
        private readonly Guid _userId;
        private readonly WorkspaceSnapshot _snapshot;

        public ScopeContext(string scope, Guid? teamId, Guid userId, WorkspaceSnapshot snapshot)
        {
            _scope = scope;
            _teamId = teamId;
            _userId = userId;
            _snapshot = snapshot;
        }

        /// <summary>The whole workspace is in scope (tenant overview, or the department's own workspace).</summary>
        public bool Whole => _scope == DashboardScopes.Tenant ||
                             (_scope == DashboardScopes.Team && _snapshot.Project.TeamId == _teamId);

        public bool IncludesElement(Guid elementId)
        {
            if (Whole)
            {
                return true;
            }

            if (!_snapshot.Elements.TryGetValue(elementId, out var meta))
            {
                return false;
            }

            return _scope == DashboardScopes.Team
                ? _snapshot.PackageOwners.GetValueOrDefault(meta.PackageId) == _teamId
                : meta.OwnerUserId == _userId;
        }

        public bool IncludesItem(OwnedEntityItemDto item) =>
            Whole || (_scope == DashboardScopes.Team ? item.EffectiveOwnerTeamId == _teamId : item.OwnerUserId == _userId);
    }

    // ---------------------------------------------------------------- aggregation

    private sealed class RuleCounter
    {
        public string Category = string.Empty;
        public string Title = string.Empty;
        public int Errors;
        public int Warnings;
    }

    private sealed class WorkspaceAggregate
    {
        public required ProjectRow Project { get; init; }
        public string Currency = "CHF";

        // portfolio
        public int Apps, Invest, Migrate, Sustain, Retire, Unclassified;
        public int UncoveredCapabilities, RedundantCapabilities;
        public int InTarget, Transition, OutOfTarget, NoTarget, NeedingMaintenance;
        public int EolExpired, RetireInTarget;
        public decimal TotalCost, CostAtRisk;
        public int CostApps;
        public readonly List<DashboardApplicationDto> Applications = new();

        // transformation
        public int SyncTotal, SyncOverdue, SyncOpen, CriteriaTotal, CriteriaFulfilled;
        public int Replaced, WithoutSuccessor, OpenSuccession, SuccessionGaps, IncompleteDates;
        public int ExceptionsOpen, ExceptionsExpired, ExceptionsExpiring;

        // risk
        public int Spof, SpofWithSla, TechExpired, TechExpiring, ConsistencyErrors, ConsistencyWarnings;
        public decimal SlaHours;
        public bool HasModel;
        public readonly Dictionary<string, RuleCounter> Rules = new(StringComparer.Ordinal);

        // governance
        public int Entities, QualitySum, Good, NeedsAttention, Critical;
        public int MissingOwner, InactiveOwner, OverdueReviews, EmptyViews, NotApprovedViews;

        public readonly List<DashboardFindingDto> Findings = new();

        public bool HasContent => Apps > 0 || Entities > 0 || SyncTotal > 0 || Findings.Count > 0;

        public int AverageQuality => Entities == 0 ? 0 : (int)Math.Round((double)QualitySum / Entities);
    }

    private static string Severity(string value) => value switch
    {
        QualitySeverities.Error => QualitySeverities.Error,
        QualitySeverities.Warning => QualitySeverities.Warning,
        _ => QualitySeverities.Info
    };

    private WorkspaceAggregate Aggregate(WorkspaceSnapshot s, ScopeContext scope, Guid? plateauId, DateOnly today)
    {
        var a = new WorkspaceAggregate { Project = s.Project, Currency = s.CurrencyCode };
        var project = s.Project;
        var apps = s.Portfolio.Items.Where(i => scope.IncludesElement(i.ElementId)).ToList();
        var appsById = s.Portfolio.Items.ToDictionary(i => i.ElementId);

        void AddFinding(string category, string severity, string code, string message, Guid? elementId, string? title, string drilldown) =>
            a.Findings.Add(new DashboardFindingDto(category, severity, code, message, project.Id, project.Name, elementId, title, drilldown));

        // ---- portfolio
        var expiryHorizon = today;
        foreach (var app in apps)
        {
            a.Apps++;
            switch (app.EffectiveRecommendation)
            {
                case PortfolioRecommendations.Invest: a.Invest++; break;
                case PortfolioRecommendations.Migrate: a.Migrate++; break;
                case PortfolioRecommendations.Sustain: a.Sustain++; break;
                case PortfolioRecommendations.Retire: a.Retire++; break;
                default: a.Unclassified++; break;
            }

            var targetStatus = plateauId.HasValue
                ? app.PlateauStatuses?.FirstOrDefault(p => p.PlateauElementId == plateauId.Value)?.TargetStatus
                : app.ActivePlateauTargetStatus;
            switch (targetStatus)
            {
                case PortfolioTargetStatuses.InTarget: a.InTarget++; break;
                case PortfolioTargetStatuses.Transition: a.Transition++; break;
                case PortfolioTargetStatuses.OutOfTarget: a.OutOfTarget++; break;
                default: a.NoTarget++; break;
            }

            if ((app.MissingFields?.Count ?? 0) > 0)
            {
                a.NeedingMaintenance++;
            }

            var atRisk = app.EffectiveRecommendation is PortfolioRecommendations.Migrate or PortfolioRecommendations.Retire ||
                         (app.Technologies ?? []).Any(t => t.VendorSupportEndDate.HasValue && t.VendorSupportEndDate.Value < expiryHorizon);
            // Total = own operating cost + allocated technology cost (retired applications get no allocated share).
            var totalCost = app.TotalAnnualCost ?? app.AnnualOperatingCost;
            if (totalCost.HasValue)
            {
                a.TotalCost += totalCost.Value;
                a.CostApps++;
                if (atRisk)
                {
                    a.CostAtRisk += totalCost.Value;
                }
            }

            a.Applications.Add(new DashboardApplicationDto(
                project.Id, project.Name, app.ElementId, app.Title, app.EffectiveRecommendation,
                app.BusinessCriticality, app.AnnualOperatingCost, s.CurrencyCode, atRisk, totalCost));
        }

        foreach (var cap in s.Portfolio.CapabilityCoverage ?? [])
        {
            if (!scope.IncludesElement(cap.ElementId))
            {
                continue;
            }

            if (cap.IsUncovered) a.UncoveredCapabilities++;
            if (cap.IsRedundant) a.RedundantCapabilities++;
        }

        // ---- transformation: synchronization points
        foreach (var sp in s.SyncPoints)
        {
            if (!scope.IncludesElement(sp.ElementId))
            {
                continue;
            }

            if (plateauId.HasValue && sp.SourcePlateauElementId != plateauId.Value && sp.TargetPlateauElementId != plateauId.Value)
            {
                continue;
            }

            a.SyncTotal++;
            var open = sp.Criteria.Count(c => !c.IsFulfilled);
            a.CriteriaTotal += sp.Criteria.Count;
            a.CriteriaFulfilled += sp.Criteria.Count - open;
            if (open > 0)
            {
                a.SyncOpen++;
                if (sp.TargetDate.HasValue && sp.TargetDate.Value < today)
                {
                    a.SyncOverdue++;
                    AddFinding(DashboardCategories.Transformation, QualitySeverities.Error, "SYNC_POINT_OVERDUE",
                        $"Synchronisationspunkt „{sp.ElementTitle}“ war am {sp.TargetDate.Value:dd.MM.yyyy} fällig, {open} von {sp.Criteria.Count} Abnahmekriterien sind offen.",
                        sp.ElementId, sp.ElementTitle, DashboardDrilldowns.OverdueSyncPoints(sp.ElementId));
                }
            }
        }

        // ---- transformation: exceptions and successions
        var expiringHorizon = today.AddDays(ExpiringExceptionDays);
        foreach (var app in apps)
        {
            foreach (var ex in (app.Exceptions ?? []).Where(e => e.IsOpen))
            {
                a.ExceptionsOpen++;
                if (!ex.ExpiresAt.HasValue)
                {
                    continue;
                }

                if (ex.ExpiresAt.Value < today)
                {
                    a.ExceptionsExpired++;
                }
                else if (ex.ExpiresAt.Value <= expiringHorizon)
                {
                    a.ExceptionsExpiring++;
                    AddFinding(DashboardCategories.Transformation, QualitySeverities.Warning, "EXCEPTION_EXPIRING_SOON",
                        $"Ausnahme „{ex.Title}“ für {app.Title} läuft am {ex.ExpiresAt.Value:dd.MM.yyyy} ab.",
                        app.ElementId, app.Title, DashboardDrilldowns.Exceptions());
                }
            }

            var successors = app.Successors ?? [];
            if (successors.Count > 0)
            {
                a.Replaced++;
                foreach (var link in successors)
                {
                    var goLive = appsById.TryGetValue(link.SuccessorElementId, out var successor)
                        ? SuccessionGapCalculator.GoLiveOf(successor)
                        : null;
                    switch (SuccessionGapCalculator.Compute(SuccessionGapCalculator.RetirementOf(app), goLive))
                    {
                        case SuccessionGapKind.Gap:
                            a.SuccessionGaps++;
                            AddFinding(DashboardCategories.Transformation, QualitySeverities.Warning, "SUCCESSION_GAP",
                                $"Lücke bei der Ablösung: {link.SuccessorTitle} ist erst ab {goLive:dd.MM.yyyy} produktiv, {app.Title} wird bereits am {SuccessionGapCalculator.RetirementOf(app):dd.MM.yyyy} ausser Betrieb genommen.",
                                app.ElementId, app.Title, DashboardDrilldowns.Successions());
                            break;
                        case SuccessionGapKind.Incomplete:
                            a.IncompleteDates++;
                            break;
                    }
                }
            }
            else if (app.RetiredWithoutSuccessor)
            {
                a.WithoutSuccessor++;
            }
            else if (app.LifecycleStatus == PortfolioLifecycleStatuses.PhaseOut ||
                     app.PlannedPhaseOutStartDate.HasValue ||
                     app.PlannedRetirementDate.HasValue)
            {
                a.OpenSuccession++;
            }
        }

        // ---- governance (quality items) and quality-based findings
        foreach (var item in s.Quality.Where(scope.IncludesItem))
        {
            a.Entities++;
            a.QualitySum += item.QualityScore;
            switch (item.QualityLevel)
            {
                case QualityLevels.Good: a.Good++; break;
                case QualityLevels.Critical: a.Critical++; break;
                default: a.NeedsAttention++; break;
            }

            foreach (var issue in item.Issues)
            {
                switch (issue.Code)
                {
                    case "MISSING_OWNER": a.MissingOwner++; break;
                    case "INACTIVE_OWNER": a.InactiveOwner++; break;
                    case "REVIEW_OVERDUE": a.OverdueReviews++; break;
                    case "EMPTY_VIEW": a.EmptyViews++; break;
                    case "VIEW_NOT_APPROVED": a.NotApprovedViews++; break;
                    case "EOL_EXPIRED": a.EolExpired++; break;
                    case "RETIRE_IN_TARGET": a.RetireInTarget++; break;
                }

                if (!QualityFindingCodes.Contains(issue.Code))
                {
                    continue;
                }

                var isView = item.EntityKind == OwnedEntityKinds.View;
                var (category, drilldown) = issue.Code switch
                {
                    "MISSING_OWNER" or "INACTIVE_OWNER" => (DashboardCategories.Governance, DashboardDrilldowns.OwnershipIssue(issue.Code)),
                    "REVIEW_OVERDUE" => (DashboardCategories.Governance, DashboardDrilldowns.OverdueReviews()),
                    "EMPTY_VIEW" => (DashboardCategories.Governance, DashboardDrilldowns.OwnershipIssue(issue.Code)),
                    "EXCEPTION_EXPIRED" => (DashboardCategories.Transformation, DashboardDrilldowns.Exceptions()),
                    _ => (DashboardCategories.Portfolio, DashboardDrilldowns.PortfolioApplication(item.EntityId))
                };
                AddFinding(category, Severity(issue.Severity), issue.Code, $"{item.Title}: {issue.Message}",
                    isView ? null : item.EntityId, item.Title, drilldown);
            }
        }

        // ---- risk (consistency check)
        a.HasModel = (s.Consistency?.Summary.Metrics.ElementCount ?? 0) > 0;
        var spofIds = new HashSet<Guid>();
        foreach (var check in s.Consistency?.Checks ?? [])
        {
            var counter = new RuleCounter { Category = check.Category, Title = check.Title };
            foreach (var f in check.Findings)
            {
                if (f.ElementId.HasValue ? !scope.IncludesElement(f.ElementId.Value) : !scope.Whole)
                {
                    continue;
                }

                if (f.Severity == QualitySeverities.Error) { counter.Errors++; a.ConsistencyErrors++; }
                else if (f.Severity == QualitySeverities.Warning) { counter.Warnings++; a.ConsistencyWarnings++; }
                else continue;

                switch (f.Code)
                {
                    case "SPOF_HIGH_BLAST_RADIUS":
                        a.Spof++;
                        if (f.ElementId.HasValue) spofIds.Add(f.ElementId.Value);
                        break;
                    case "TECH_SUPPORT_EXPIRED": a.TechExpired++; break;
                    case "TECH_SUPPORT_EXPIRING_SOON": a.TechExpiring++; break;
                }

                var drilldown = f.Code switch
                {
                    "SPOF_HIGH_BLAST_RADIUS" when f.ElementId.HasValue => DashboardDrilldowns.Impact(f.ElementId.Value),
                    "TECH_SUPPORT_EXPIRED" or "TECH_SUPPORT_EXPIRING_SOON" => DashboardDrilldowns.PortfolioTechnologies(supportRisk: true),
                    _ => DashboardDrilldowns.Consistency(check.RuleId)
                };
                AddFinding(DashboardCategories.Risk, Severity(f.Severity), f.Code, f.Message, f.ElementId, f.ElementTitle, drilldown);
            }

            if (counter.Errors + counter.Warnings > 0)
            {
                a.Rules[check.RuleId] = counter;
            }
        }

        foreach (var sla in s.SpofSla.Where(x => spofIds.Contains(x.ElementId)))
        {
            a.SpofWithSla++;
            a.SlaHours += sla.HoursPerYear;
        }

        return a;
    }

    // ---------------------------------------------------------------- actions

    private async Task<IReadOnlyList<InboxItemDto>> LoadActionsAsync(Guid userId, Guid? projectId, CancellationToken ct)
    {
        var tasks = await _inbox.GetTasksAsync(userId, _db.ActiveTenantId, ct);
        return tasks
            .Where(t => !projectId.HasValue || t.ProjectId == projectId.Value)
            .Take(MaxActions)
            .ToList();
    }

    /// <summary>
    /// Per-workspace numbers behind every KPI, keyed by a stable name. The frontend uses them to send a click on a KPI
    /// straight into the one workspace that has something to show (or to offer the few that do).
    /// </summary>
    private static IReadOnlyDictionary<string, int> BuildCounts(WorkspaceAggregate a)
    {
        var counts = new Dictionary<string, int>
        {
        ["timeInvest"] = a.Invest,
        ["timeMigrate"] = a.Migrate,
        ["timeSustain"] = a.Sustain,
        ["timeRetire"] = a.Retire,
        ["timeUnclassified"] = a.Unclassified,
        ["capabilityUncovered"] = a.UncoveredCapabilities,
        ["capabilityRedundant"] = a.RedundantCapabilities,
        ["needsMaintenance"] = a.NeedingMaintenance,
        ["syncOverdue"] = a.SyncOverdue,
        ["syncOpen"] = a.SyncOpen,
        ["exceptionsExpired"] = a.ExceptionsExpired,
        ["exceptionsExpiring"] = a.ExceptionsExpiring,
        ["successionGaps"] = a.SuccessionGaps,
        ["successionOpen"] = a.OpenSuccession,
        ["successionWithout"] = a.WithoutSuccessor,
        ["successionReplaced"] = a.Replaced,
        ["spof"] = a.Spof,
        ["techExpired"] = a.TechExpired,
        ["techExpiring"] = a.TechExpiring,
        ["consistencyErrors"] = a.ConsistencyErrors,
        ["consistencyWarnings"] = a.ConsistencyWarnings,
        ["missingOwner"] = a.MissingOwner,
        ["inactiveOwner"] = a.InactiveOwner,
        ["overdueReviews"] = a.OverdueReviews,
        ["emptyViews"] = a.EmptyViews,
        ["notApprovedViews"] = a.NotApprovedViews,
        ["criticalEntities"] = a.Critical
        };

        // one entry per consistency rule with findings: `rule:<ruleId>`
        foreach (var (ruleId, rule) in a.Rules)
        {
            counts[$"rule:{ruleId}"] = rule.Errors + rule.Warnings;
        }

        return counts;
    }

    // ---------------------------------------------------------------- result

    private TenantDashboardDto BuildDto(
        DateTime generatedAt,
        string scope,
        Guid? teamId,
        Guid? projectId,
        Guid? plateauId,
        IReadOnlyList<DashboardTeamOptionDto> teams,
        IReadOnlyList<ProjectRow> visibleProjects,
        IReadOnlyList<DashboardPlateauOptionDto> plateaus,
        IReadOnlyList<WorkspaceAggregate> aggregates,
        IReadOnlyList<InboxItemDto> actions)
    {
        var costs = aggregates
            .Where(a => a.CostApps > 0)
            .GroupBy(a => a.Currency, StringComparer.OrdinalIgnoreCase)
            .Select(g => new DashboardCostDto(g.Key, g.Sum(a => a.TotalCost), g.Sum(a => a.CostAtRisk), g.Sum(a => a.CostApps)))
            .OrderByDescending(c => c.TotalCost)
            .ToList();

        var applications = aggregates
            .SelectMany(a => a.Applications)
            .OrderByDescending(a => a.AtRisk)
            .ThenByDescending(a => a.TotalAnnualCost ?? a.AnnualOperatingCost ?? 0m)
            .ThenBy(a => a.Title, StringComparer.OrdinalIgnoreCase)
            .Take(MaxApplications)
            .ToList();

        var portfolio = new DashboardPortfolioDto(
            TotalApplications: aggregates.Sum(a => a.Apps),
            Time: new DashboardTimeCountsDto(
                aggregates.Sum(a => a.Invest), aggregates.Sum(a => a.Migrate), aggregates.Sum(a => a.Sustain),
                aggregates.Sum(a => a.Retire), aggregates.Sum(a => a.Unclassified)),
            Costs: costs,
            UncoveredCapabilities: aggregates.Sum(a => a.UncoveredCapabilities),
            RedundantCapabilities: aggregates.Sum(a => a.RedundantCapabilities),
            InTarget: aggregates.Sum(a => a.InTarget),
            Transition: aggregates.Sum(a => a.Transition),
            OutOfTarget: aggregates.Sum(a => a.OutOfTarget),
            NoTargetStatus: aggregates.Sum(a => a.NoTarget),
            ApplicationsNeedingMaintenance: aggregates.Sum(a => a.NeedingMaintenance),
            Applications: applications);

        var transformation = new DashboardTransformationDto(
            new DashboardSyncPointsDto(
                aggregates.Sum(a => a.SyncTotal), aggregates.Sum(a => a.SyncOverdue), aggregates.Sum(a => a.SyncOpen),
                aggregates.Sum(a => a.CriteriaTotal), aggregates.Sum(a => a.CriteriaFulfilled)),
            new DashboardSuccessionsDto(
                aggregates.Sum(a => a.Replaced), aggregates.Sum(a => a.WithoutSuccessor), aggregates.Sum(a => a.OpenSuccession),
                aggregates.Sum(a => a.SuccessionGaps), aggregates.Sum(a => a.IncompleteDates)),
            new DashboardExceptionsDto(
                aggregates.Sum(a => a.ExceptionsOpen), aggregates.Sum(a => a.ExceptionsExpired), aggregates.Sum(a => a.ExceptionsExpiring)));

        var rules = aggregates
            .SelectMany(a => a.Rules.Select(r => (RuleId: r.Key, Counter: r.Value)))
            .GroupBy(r => r.RuleId, StringComparer.Ordinal)
            .Select(g => new DashboardRuleDto(
                g.Key,
                g.First().Counter.Category,
                g.First().Counter.Title,
                g.Count(),
                g.Sum(r => r.Counter.Errors),
                g.Sum(r => r.Counter.Warnings)))
            .OrderByDescending(r => r.ErrorCount)
            .ThenByDescending(r => r.WarningCount)
            .ThenBy(r => r.Title, StringComparer.OrdinalIgnoreCase)
            .ToList();

        var risk = new DashboardRiskDto(
            SpofCount: aggregates.Sum(a => a.Spof),
            SpofWithSlaCount: aggregates.Sum(a => a.SpofWithSla),
            SlaDowntimeBudgetHours: Math.Round(aggregates.Sum(a => a.SlaHours), 2),
            TechSupportExpired: aggregates.Sum(a => a.TechExpired),
            TechSupportExpiringSoon: aggregates.Sum(a => a.TechExpiring),
            ConsistencyErrors: aggregates.Sum(a => a.ConsistencyErrors),
            ConsistencyWarnings: aggregates.Sum(a => a.ConsistencyWarnings),
            Rules: rules);

        var entities = aggregates.Sum(a => a.Entities);
        var average = entities == 0 ? 0 : (int)Math.Round((double)aggregates.Sum(a => a.QualitySum) / entities);
        var governance = new DashboardGovernanceDto(
            TotalEntities: entities,
            AverageQuality: average,
            QualityLight: DashboardTrafficLightRules.ForQuality(entities, average),
            Good: aggregates.Sum(a => a.Good),
            NeedsAttention: aggregates.Sum(a => a.NeedsAttention),
            Critical: aggregates.Sum(a => a.Critical),
            MissingOwner: aggregates.Sum(a => a.MissingOwner),
            InactiveOwner: aggregates.Sum(a => a.InactiveOwner),
            OverdueReviews: aggregates.Sum(a => a.OverdueReviews),
            EmptyViews: aggregates.Sum(a => a.EmptyViews),
            NotApprovedViews: aggregates.Sum(a => a.NotApprovedViews));

        var health = aggregates
            .Select(a => new DashboardWorkspaceHealthDto(
                a.Project.Id,
                a.Project.Name,
                a.Project.TeamName,
                a.Apps,
                a.Entities,
                a.AverageQuality,
                Portfolio: DashboardTrafficLightRules.ForPortfolio(
                    a.Apps,
                    criticalIssues: a.EolExpired + a.RetireInTarget,
                    attention: a.Retire + a.Migrate + a.Unclassified),
                Transformation: DashboardTrafficLightRules.ForTransformation(
                    a.SyncTotal + a.ExceptionsOpen + a.Replaced + a.WithoutSuccessor + a.OpenSuccession,
                    critical: a.SyncOverdue + a.ExceptionsExpired + a.SuccessionGaps,
                    attention: a.ExceptionsExpiring + a.OpenSuccession + a.SyncOpen),
                Risk: DashboardTrafficLightRules.ForRisk(a.HasModel, a.ConsistencyErrors, a.ConsistencyWarnings),
                Governance: DashboardTrafficLightRules.ForQuality(a.Entities, a.AverageQuality),
                Errors: a.Findings.Count(f => f.Severity == QualitySeverities.Error),
                Warnings: a.Findings.Count(f => f.Severity == QualitySeverities.Warning),
                Counts: BuildCounts(a)))
            .OrderByDescending(h => h.Errors)
            .ThenByDescending(h => h.Warnings)
            .ThenBy(h => h.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();

        var findings = aggregates
            .SelectMany(a => a.Findings)
            .OrderBy(f => f.Severity == QualitySeverities.Error ? 0 : f.Severity == QualitySeverities.Warning ? 1 : 2)
            .ThenBy(f => f.ProjectName, StringComparer.OrdinalIgnoreCase)
            .ThenBy(f => f.Category, StringComparer.Ordinal)
            .ThenBy(f => f.Message, StringComparer.OrdinalIgnoreCase)
            .Take(MaxFindings)
            .ToList();

        return new TenantDashboardDto(
            GeneratedAt: generatedAt,
            Filter: new DashboardFilterDto(scope, teamId, projectId, plateauId),
            WorkspaceCount: aggregates.Count,
            Teams: teams,
            Workspaces: visibleProjects
                .Select(p => new DashboardWorkspaceOptionDto(p.Id, p.Name, p.TeamName))
                .ToList(),
            Plateaus: plateaus,
            Portfolio: portfolio,
            Transformation: transformation,
            Risk: risk,
            Governance: governance,
            WorkspaceHealth: health,
            Findings: findings,
            Actions: actions);
    }
}
