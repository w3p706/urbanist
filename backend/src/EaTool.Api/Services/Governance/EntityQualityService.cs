using EaTool.Api.Contracts;
using EaTool.Api.Data;
using EaTool.Api.Domain;
using EaTool.Api.Services.Portfolio;
using Microsoft.EntityFrameworkCore;

namespace EaTool.Api.Services.Governance;

/// <summary>
/// Unified quality evaluator (score 0–100, traffic light, concrete issues) for owner-relevant elements and views.
/// Application and technology checks reuse the portfolio stewardship logic so that the owner cockpit,
/// the consistency check and AI/MCP tools speak the same language.
/// </summary>
public sealed class EntityQualityService
{
    public const int TechnologySupportWarningDays = 180;

    private const int ErrorPenalty = 30;
    private const int WarningPenalty = 12;
    private const int InfoPenalty = 4;

    private readonly EaToolDbContext _db;
    private readonly ProjectAccessService _accessService;
    private readonly PortfolioService _portfolioService;
    private readonly OwnershipService _ownership;
    private readonly TimeProvider _timeProvider;

    public EntityQualityService(
        EaToolDbContext db,
        ProjectAccessService accessService,
        PortfolioService portfolioService,
        OwnershipService ownership,
        TimeProvider timeProvider)
    {
        _db = db;
        _accessService = accessService;
        _portfolioService = portfolioService;
        _ownership = ownership;
        _timeProvider = timeProvider;
    }

    public async Task<ProjectOwnershipOverviewDto> GetProjectOverviewAsync(
        Guid projectId,
        ProjectAccessResult access,
        CancellationToken ct = default)
    {
        var (items, interval) = await EvaluateProjectAsync(projectId, access, onlyOwnerUserId: null, ct);
        var now = _timeProvider.GetUtcNow().UtcDateTime;
        var me = access.UserId;
        var mine = items.Where(i => i.OwnerUserId == me && me != Guid.Empty).ToList();

        var kpis = new OwnershipKpiDto(
            TotalEntities: items.Count,
            AverageQuality: Average(items),
            UnassignedEntities: items.Count(i => !i.OwnerUserId.HasValue),
            CriticalEntities: items.Count(i => i.QualityLevel == QualityLevels.Critical),
            MyEntities: mine.Count,
            MyAverageQuality: Average(mine),
            MyOverdueReviews: mine.Count(i => i.Issues.Any(x => x.Code is "REVIEW_OVERDUE" or "REVIEW_MISSING")),
            MyOpenIssues: mine.Sum(i => i.Issues.Count));

        var owners = items
            .GroupBy(i => i.OwnerUserId)
            .Select(g => new OwnerDistributionItemDto(
                g.Key,
                g.Key.HasValue ? g.First().OwnerDisplayName ?? "Unbekannt" : "Ohne Owner",
                g.Count(),
                Average(g.ToList()),
                g.Count(i => i.QualityLevel == QualityLevels.Critical)))
            .OrderBy(o => o.OwnerUserId.HasValue ? 0 : 1)
            .ThenByDescending(o => o.EntityCount)
            .ThenBy(o => o.DisplayName, StringComparer.OrdinalIgnoreCase)
            .ToList();

        return new ProjectOwnershipOverviewDto(projectId, now, interval, kpis, owners, items);
    }

    public async Task<MyOwnedEntitiesDto> GetMyOwnedEntitiesAsync(Guid userId, CancellationToken ct = default)
    {
        var now = _timeProvider.GetUtcNow().UtcDateTime;

        var candidateProjectIds = await _db.AuthoredElements.AsNoTracking()
            .Where(e => e.OwnerUserId == userId)
            .Select(e => e.ProjectId)
            .Union(_db.DiagramViews.AsNoTracking().Where(v => v.OwnerUserId == userId).Select(v => v.ProjectId))
            .ToListAsync(ct);

        var projectInfos = await (
            from p in _db.Projects.AsNoTracking()
            join t in _db.Teams.AsNoTracking() on p.TeamId equals t.Id
            where candidateProjectIds.Contains(p.Id)
            select new { p.Id, p.Name, TeamName = t.Name }
        ).ToListAsync(ct);

        var allItems = new List<OwnedEntityItemDto>();
        var projects = new List<MyOwnedProjectRefDto>();
        foreach (var project in projectInfos.OrderBy(p => p.Name, StringComparer.OrdinalIgnoreCase))
        {
            var access = await _accessService.GetProjectAccessAsync(userId, project.Id, ct);
            if (!access.CanRead)
            {
                continue;
            }

            var (items, _) = await EvaluateProjectAsync(project.Id, access, userId, ct);
            if (items.Count == 0)
            {
                continue;
            }

            allItems.AddRange(items.Select(i => i with { ProjectName = project.Name, TeamName = project.TeamName }));
            projects.Add(new MyOwnedProjectRefDto(project.Id, project.Name, project.TeamName, items.Count, items.Sum(i => i.Issues.Count)));
        }

        var ordered = allItems
            .OrderBy(i => i.QualityScore)
            .ThenBy(i => i.ProjectName, StringComparer.OrdinalIgnoreCase)
            .ThenBy(i => i.Title, StringComparer.OrdinalIgnoreCase)
            .ToList();

        return new MyOwnedEntitiesDto(
            now,
            ordered.Count,
            ordered.Count(i => i.QualityLevel == QualityLevels.Critical),
            ordered.Sum(i => i.Issues.Count),
            Average(ordered),
            projects,
            ordered);
    }

    /// <summary>Single definition of <c>REVIEW_OVERDUE</c>: reviewed at least once, but longer ago than the interval.</summary>
    public static bool IsReviewOverdue(DateOnly lastReviewedAt, int reviewIntervalMonths, DateOnly today) =>
        lastReviewedAt.AddMonths(reviewIntervalMonths) < today;

    /// <summary>
    /// Counts the user's own elements with the <c>REVIEW_OVERDUE</c> defect per workspace. Lightweight variant of
    /// <see cref="EvaluateProjectAsync"/> for the inbox: <c>REVIEW_MISSING</c> is deliberately not counted so a freshly
    /// imported model does not flood the inbox. Callers are responsible for the access check per project.
    /// </summary>
    public async Task<IReadOnlyDictionary<Guid, int>> GetOverdueReviewCountsAsync(
        Guid userId,
        CancellationToken ct = default)
    {
        var today = DateOnly.FromDateTime(_timeProvider.GetUtcNow().UtcDateTime);

        var reviewed = await _db.AuthoredElements.AsNoTracking()
            .Where(e => e.OwnerUserId == userId &&
                        e.LastReviewedAt != null &&
                        OwnerRelevantElementTypes.AllowedList.Contains(e.ElementType))
            .Select(e => new { e.ProjectId, LastReviewedAt = e.LastReviewedAt!.Value })
            .ToListAsync(ct);
        if (reviewed.Count == 0)
        {
            return new Dictionary<Guid, int>();
        }

        var projectIds = reviewed.Select(r => r.ProjectId).Distinct().ToList();
        var intervals = await _db.PortfolioConfigs.AsNoTracking()
            .Where(c => projectIds.Contains(c.ProjectId))
            .Select(c => new { c.ProjectId, c.ReviewIntervalMonths })
            .ToDictionaryAsync(c => c.ProjectId, c => c.ReviewIntervalMonths, ct);

        var result = new Dictionary<Guid, int>();
        foreach (var group in reviewed.GroupBy(r => r.ProjectId))
        {
            var interval = intervals.TryGetValue(group.Key, out var configured) && configured is > 0
                ? configured.Value
                : PortfolioDefaults.DefaultReviewIntervalMonths;
            var overdue = group.Count(r => IsReviewOverdue(r.LastReviewedAt, interval, today));
            if (overdue > 0)
            {
                result[group.Key] = overdue;
            }
        }

        return result;
    }

    /// <summary>
    /// Evaluates all owner-relevant elements and all views of a project (optionally only those owned by one user).
    /// </summary>
    public async Task<(IReadOnlyList<OwnedEntityItemDto> Items, int ReviewIntervalMonths)> EvaluateProjectAsync(
        Guid projectId,
        ProjectAccessResult access,
        Guid? onlyOwnerUserId,
        CancellationToken ct = default,
        PortfolioOverviewDto? portfolioOverride = null)
    {
        var today = DateOnly.FromDateTime(_timeProvider.GetUtcNow().UtcDateTime);

        var elementsQuery = _db.AuthoredElements
            .AsNoTracking()
            .Include(e => e.OwnerUser)
            .Include(e => e.LastReviewedByUser)
            .Where(e => e.ProjectId == projectId && OwnerRelevantElementTypes.AllowedList.Contains(e.ElementType));
        var viewsQuery = _db.DiagramViews
            .AsNoTracking()
            .Include(v => v.OwnerUser)
            .Where(v => v.ProjectId == projectId);
        if (onlyOwnerUserId.HasValue)
        {
            elementsQuery = elementsQuery.Where(e => e.OwnerUserId == onlyOwnerUserId.Value);
            viewsQuery = viewsQuery.Where(v => v.OwnerUserId == onlyOwnerUserId.Value);
        }

        var elements = await elementsQuery.OrderBy(e => e.Title).ToListAsync(ct);
        var views = await viewsQuery.OrderBy(v => v.Name).ToListAsync(ct);

        var reviewInterval = await _db.PortfolioConfigs.AsNoTracking()
            .Where(c => c.ProjectId == projectId)
            .Select(c => c.ReviewIntervalMonths)
            .SingleOrDefaultAsync(ct) ?? PortfolioDefaults.DefaultReviewIntervalMonths;
        if (reviewInterval <= 0)
        {
            reviewInterval = PortfolioDefaults.DefaultReviewIntervalMonths;
        }

        if (elements.Count == 0 && views.Count == 0)
        {
            return (Array.Empty<OwnedEntityItemDto>(), reviewInterval);
        }

        var elementIds = elements.Select(e => e.Id).ToList();
        var relatedIds = (await _db.ModelRelationships.ElementToElement().AsNoTracking()
                .Where(r => r.ProjectId == projectId &&
                            (elementIds.Contains(r.SourceElementId!.Value) || elementIds.Contains(r.TargetElementId!.Value)))
                .Select(r => new { SourceElementId = r.SourceElementId!.Value, TargetElementId = r.TargetElementId!.Value })
                .ToListAsync(ct))
            .SelectMany(r => new[] { r.SourceElementId, r.TargetElementId })
            .ToHashSet();
        var placedIds = (await _db.ViewNodes.AsNoTracking()
                .Where(n => elementIds.Contains(n.ElementId))
                .Select(n => n.ElementId)
                .Distinct()
                .ToListAsync(ct))
            .ToHashSet();

        var viewIds = views.Select(v => v.Id).ToList();
        var nodeCounts = (await _db.ViewNodes.AsNoTracking()
                .Where(n => viewIds.Contains(n.ViewId))
                .GroupBy(n => n.ViewId)
                .Select(g => new { ViewId = g.Key, Count = g.Count() })
                .ToListAsync(ct))
            .ToDictionary(x => x.ViewId, x => x.Count);

        var packagePaths = await BuildPackagePathMapAsync(projectId, ct);
        var packageOwners = await _accessService.ResolveEffectivePackageOwnersAsync(projectId, ct);
        var activeMembers = await _ownership.GetActiveReadableUserIdsAsync(projectId, ct);

        // Application, technology & capability specifics come from the portfolio stewardship evaluation.
        Dictionary<Guid, ApplicationPortfolioItemDto> appItems = new();
        Dictionary<Guid, TechnologyPortfolioItemDto> techItems = new();
        Dictionary<Guid, CapabilityPortfolioItemDto> capItems = new();
        if (elements.Any(e => e.ElementType == ElementTypes.ArchiMateApplicationComponent ||
                              TechnologyElementTypes.IsSupported(e.ElementType) ||
                              e.ElementType == ElementTypes.ArchiMateCapability))
        {
            var portfolio = portfolioOverride ?? await _portfolioService.GetOverviewAsync(projectId, access, ct);
            appItems = portfolio.Items.ToDictionary(i => i.ElementId);
            techItems = (portfolio.Technologies ?? []).ToDictionary(i => i.ElementId);
            capItems = (portfolio.Capabilities ?? []).ToDictionary(i => i.ElementId);
        }

        // Data-governance issues for Business Objects / Data Objects come from the shared pure calculator.
        DataGovernanceAnalysis? dataAnalysis = null;
        if (elements.Any(e => DataGovernanceElementTypes.IsSupported(e.ElementType)))
        {
            var allElements = await _db.ModelElements.AsNoTracking().Where(e => e.ProjectId == projectId).ToListAsync(ct);
            var allRelationships = await _db.ModelRelationships.ElementToElement().AsNoTracking()
                .Include(r => r.ExchangedObjects)
                .Where(r => r.ProjectId == projectId)
                .ToListAsync(ct);
            dataAnalysis = DataGovernanceCalculator.Analyze(
                allElements, allRelationships, new Dictionary<Guid, DataApplicationRisk>(), today);
        }

        var result = new List<OwnedEntityItemDto>(elements.Count + views.Count);

        foreach (var el in elements)
        {
            var issues = new List<QualityIssueDto>();
            var cap = capItems.GetValueOrDefault(el.Id);
            var isL1Cap = cap is { Level: 1 };

            if (!el.OwnerUserId.HasValue)
            {
                issues.Add(new("MISSING_OWNER",
                    isL1Cap ? QualitySeverities.Error : QualitySeverities.Warning,
                    isL1Cap ? "L1-Capability ohne Owner" : "Kein Owner zugewiesen",
                    QualityQuickFixKinds.AssignOwner));
            }
            else if (!activeMembers.Contains(el.OwnerUserId.Value))
            {
                issues.Add(new("INACTIVE_OWNER", QualitySeverities.Error, "Owner ohne aktiven Workspace-Zugriff", QualityQuickFixKinds.AssignOwner));
            }

            if (string.IsNullOrWhiteSpace(el.Description))
            {
                issues.Add(new("MISSING_DESCRIPTION",
                    isL1Cap ? QualitySeverities.Error : QualitySeverities.Warning,
                    isL1Cap ? "L1-Capability ohne Beschreibung" : "Beschreibung fehlt",
                    QualityQuickFixKinds.EditDescription));
            }

            if (!el.LastReviewedAt.HasValue)
            {
                issues.Add(new("REVIEW_MISSING", QualitySeverities.Warning, "Noch nie geprüft", QualityQuickFixKinds.MarkReviewed));
            }
            else if (IsReviewOverdue(el.LastReviewedAt.Value, reviewInterval, today))
            {
                issues.Add(new("REVIEW_OVERDUE", QualitySeverities.Warning, $"Review überfällig (älter als {reviewInterval} Monate)", QualityQuickFixKinds.MarkReviewed));
            }

            var isDataElement = DataGovernanceElementTypes.IsSupported(el.ElementType);
            if (!isDataElement && !relatedIds.Contains(el.Id))
            {
                issues.Add(new("SEMANTIC_ORPHAN", QualitySeverities.Warning, "Keine Beziehungen im Modell", QualityQuickFixKinds.OpenModel));
            }

            if (!placedIds.Contains(el.Id))
            {
                issues.Add(new("VISUAL_ORPHAN", QualitySeverities.Info, "In keiner View platziert", QualityQuickFixKinds.OpenModel));
            }

            if (appItems.TryGetValue(el.Id, out var app))
            {
                AddApplicationIssues(issues, app, today);
            }
            else if (techItems.TryGetValue(el.Id, out var tech))
            {
                AddTechnologyIssues(issues, tech, today);
            }
            else if (cap is not null)
            {
                AddCapabilityIssues(issues, cap);
            }
            else if (isDataElement && dataAnalysis is not null && dataAnalysis.Objects.TryGetValue(el.Id, out var dataObj))
            {
                issues.AddRange(dataObj.Issues);
            }

            var pkgOwner = packageOwners.GetValueOrDefault(el.PackageId);
            var (score, level) = Score(issues);
            result.Add(new OwnedEntityItemDto(
                EntityKind: OwnedEntityKinds.Element,
                EntityId: el.Id,
                ProjectId: projectId,
                PackageId: el.PackageId,
                PackagePath: packagePaths.GetValueOrDefault(el.PackageId, string.Empty),
                Title: el.Title,
                TypeKey: el.ElementType,
                Category: OwnerRelevantElementTypes.GetCategory(el.ElementType) ?? string.Empty,
                Description: el.Description,
                OwnerUserId: el.OwnerUserId,
                OwnerDisplayName: el.OwnerUser?.DisplayName,
                QualityScore: score,
                QualityLevel: level,
                Issues: issues,
                LastReviewedAt: el.LastReviewedAt,
                LastReviewedByDisplayName: el.LastReviewedByUser?.DisplayName,
                CanEdit: access.CanEditEntityContent(pkgOwner, el.OwnerUserId),
                CanAssignOwner: access.CanAssignOwner(pkgOwner),
                VendorSupportEndDate: el.VendorSupportEndDate,
                TechnologyStandardStatus: el.TechnologyStandardStatus,
                EffectiveOwnerTeamId: pkgOwner,
                DataClassification: isDataElement ? el.DataClassification : null,
                DataContainsPersonalData: isDataElement ? el.DataContainsPersonalData : null));
        }

        foreach (var view in views)
        {
            var issues = new List<QualityIssueDto>();
            AddOwnerIssues(issues, view.OwnerUserId, activeMembers, "Kein View-Owner");
            if (string.IsNullOrWhiteSpace(view.Description))
            {
                issues.Add(new("MISSING_DESCRIPTION", QualitySeverities.Warning, "Beschreibung fehlt", QualityQuickFixKinds.EditDescription));
            }

            var nodeCount = nodeCounts.GetValueOrDefault(view.Id);
            if (nodeCount == 0)
            {
                issues.Add(new("EMPTY_VIEW", QualitySeverities.Warning, "Keine Elemente platziert", QualityQuickFixKinds.OpenModel));
            }

            var status = string.IsNullOrWhiteSpace(view.Status) ? ViewStatuses.Draft : view.Status;
            if (status == ViewStatuses.Deprecated)
            {
                issues.Add(new("VIEW_NOT_APPROVED", QualitySeverities.Warning, "Status „Veraltet“", QualityQuickFixKinds.EditViewStatus));
            }
            else if (status is ViewStatuses.Draft or ViewStatuses.InReview)
            {
                var label = status == ViewStatuses.Draft ? "Entwurf" : "In Prüfung";
                issues.Add(new("VIEW_NOT_APPROVED", QualitySeverities.Info, $"Noch nicht freigegeben ({label})", QualityQuickFixKinds.EditViewStatus));
            }

            var pkgOwner = packageOwners.GetValueOrDefault(view.PackageId);
            var (score, level) = Score(issues);
            result.Add(new OwnedEntityItemDto(
                EntityKind: OwnedEntityKinds.View,
                EntityId: view.Id,
                ProjectId: projectId,
                PackageId: view.PackageId,
                PackagePath: packagePaths.GetValueOrDefault(view.PackageId, string.Empty),
                Title: view.Name,
                TypeKey: view.ViewType,
                Category: OwnerRelevantElementTypes.CategoryViews,
                Description: view.Description,
                OwnerUserId: view.OwnerUserId,
                OwnerDisplayName: view.OwnerUser?.DisplayName,
                QualityScore: score,
                QualityLevel: level,
                Issues: issues,
                LastReviewedAt: null,
                LastReviewedByDisplayName: null,
                CanEdit: access.CanEditEntityContent(pkgOwner, view.OwnerUserId),
                CanAssignOwner: access.CanAssignOwner(pkgOwner),
                ViewStatus: status,
                NodeCount: nodeCount,
                EffectiveOwnerTeamId: pkgOwner));
        }

        return (result, reviewInterval);
    }

    public static (int Score, string Level) Score(IReadOnlyCollection<QualityIssueDto> issues)
    {
        var penalty = issues.Sum(i => i.Severity switch
        {
            QualitySeverities.Error => ErrorPenalty,
            QualitySeverities.Warning => WarningPenalty,
            _ => InfoPenalty
        });
        var score = Math.Clamp(100 - penalty, 0, 100);
        var level = issues.Any(i => i.Severity == QualitySeverities.Error) || score < 50
            ? QualityLevels.Critical
            : score >= 85 ? QualityLevels.Good : QualityLevels.NeedsAttention;
        return (score, level);
    }

    private static void AddOwnerIssues(List<QualityIssueDto> issues, Guid? ownerUserId, IReadOnlySet<Guid> activeMembers, string missingMessage)
    {
        if (!ownerUserId.HasValue)
        {
            issues.Add(new("MISSING_OWNER", QualitySeverities.Warning, missingMessage, QualityQuickFixKinds.AssignOwner));
        }
        else if (!activeMembers.Contains(ownerUserId.Value))
        {
            issues.Add(new("INACTIVE_OWNER", QualitySeverities.Error, "Owner ohne aktiven Workspace-Zugriff", QualityQuickFixKinds.AssignOwner));
        }
    }

    private static void AddApplicationIssues(List<QualityIssueDto> issues, ApplicationPortfolioItemDto app, DateOnly today)
    {
        var missing = app.MissingFields ?? [];
        if (missing.Contains("BusinessCriticality"))
            issues.Add(new("MISSING_CRITICALITY", QualitySeverities.Warning, "Geschäftskritikalität fehlt", QualityQuickFixKinds.ApplicationMetadata));
        if (missing.Contains("LifecycleStatus"))
            issues.Add(new("MISSING_LIFECYCLE", QualitySeverities.Warning, "Lebenszyklusstatus fehlt", QualityQuickFixKinds.ApplicationMetadata));
        if (missing.Contains("AnnualOperatingCost"))
            issues.Add(new("MISSING_COST", QualitySeverities.Info, "Betriebskosten fehlen", QualityQuickFixKinds.ApplicationMetadata));
        if (missing.Contains("EndOfLifeDate"))
            issues.Add(new("MISSING_EOL_DATE", QualitySeverities.Info, "EoL-Datum fehlt", QualityQuickFixKinds.ApplicationMetadata));
        if (missing.Contains("Capability"))
            issues.Add(new("MISSING_CAPABILITY", QualitySeverities.Warning, "Keine Capability realisiert", QualityQuickFixKinds.ApplicationStewardship));
        if (missing.Contains("TargetStatus"))
            issues.Add(new("MISSING_TARGET_STATUS", QualitySeverities.Warning, "Kein Status im aktiven Zielbild-Plateau", QualityQuickFixKinds.ApplicationStewardship));

        if (!app.LastAssessedAt.HasValue)
            issues.Add(new("UNCLASSIFIED_TIME", QualitySeverities.Warning, "TIME-Bewertung fehlt", QualityQuickFixKinds.ApplicationAssessment));
        else if (app.IsReviewDue)
            issues.Add(new("ASSESSMENT_OVERDUE", QualitySeverities.Warning, "TIME-Bewertung fällig", QualityQuickFixKinds.ApplicationAssessment));

        if (app.EndOfLifeDate.HasValue && app.EndOfLifeDate.Value < today &&
            app.LifecycleStatus != PortfolioLifecycleStatuses.Retired)
            issues.Add(new("EOL_EXPIRED", QualitySeverities.Error, "EoL-Datum überschritten", QualityQuickFixKinds.ApplicationMetadata));

        if ((app.Exceptions ?? []).Any(ex => ex.IsOpen && ex.ExpiresAt.HasValue && ex.ExpiresAt.Value < today))
            issues.Add(new("EXCEPTION_EXPIRED", QualitySeverities.Error, "Ausnahme abgelaufen", QualityQuickFixKinds.ApplicationStewardship));

        if (app.EffectiveRecommendation == PortfolioRecommendations.Retire &&
            app.ActivePlateauTargetStatus == PortfolioTargetStatuses.InTarget)
            issues.Add(new("RETIRE_IN_TARGET", QualitySeverities.Error, "Ablöse empfohlen, aber im Zielbild vorgesehen", QualityQuickFixKinds.ApplicationStewardship));
    }

    private static void AddTechnologyIssues(List<QualityIssueDto> issues, TechnologyPortfolioItemDto tech, DateOnly today)
    {
        if (!tech.VendorSupportEndDate.HasValue)
        {
            issues.Add(new("MISSING_VENDOR_SUPPORT_END", QualitySeverities.Warning, "Supportende fehlt", QualityQuickFixKinds.TechnologyGovernance));
        }
        else if (tech.VendorSupportEndDate.Value < today)
        {
            issues.Add(new("TECH_SUPPORT_EXPIRED", QualitySeverities.Error, "Herstellersupport abgelaufen", QualityQuickFixKinds.TechnologyGovernance));
        }
        else if (tech.VendorSupportEndDate.Value <= today.AddDays(TechnologySupportWarningDays))
        {
            issues.Add(new("TECH_SUPPORT_EXPIRING_SOON", QualitySeverities.Warning, "Supportende in weniger als 6 Monaten", QualityQuickFixKinds.TechnologyGovernance));
        }

        if (string.IsNullOrWhiteSpace(tech.TechnologyStandardStatus))
        {
            issues.Add(new("MISSING_TECH_STANDARD_STATUS", QualitySeverities.Warning, "Standardstatus fehlt", QualityQuickFixKinds.TechnologyGovernance));
        }
    }

    private static void AddCapabilityIssues(List<QualityIssueDto> issues, CapabilityPortfolioItemDto cap)
    {
        if (cap.Level == 1 && string.IsNullOrWhiteSpace(cap.EffectiveDomainRole))
        {
            issues.Add(new("MISSING_CAPABILITY_DOMAIN_ROLE", QualitySeverities.Warning, "Domänengruppe (L1) fehlt", QualityQuickFixKinds.CapabilityPortfolio));
        }

        if (cap.Level <= 2 && !cap.StrategicImportance.HasValue)
        {
            issues.Add(new("CAPABILITY_UNASSESSED", QualitySeverities.Warning, "Strategische Wichtigkeit fehlt", QualityQuickFixKinds.CapabilityPortfolio));
        }

        if (cap.HasHowNamingWarning)
        {
            issues.Add(new("CAPABILITY_NAMING_HOW", QualitySeverities.Warning, cap.HowNamingHint ?? "Capability beschreibt „Wie“ statt „Was“", QualityQuickFixKinds.CapabilityPortfolio));
        }

        if (cap.Level >= 4)
        {
            issues.Add(new("CAPABILITY_DEPTH_EXCEEDED", QualitySeverities.Info, $"Ebene L{cap.Level} überschreitet empfohlene Tiefe L1–L3", QualityQuickFixKinds.CapabilityPortfolio));
        }
    }

    private static int Average(IReadOnlyCollection<OwnedEntityItemDto> items) =>
        items.Count == 0 ? 0 : (int)Math.Round(items.Average(i => i.QualityScore));

    public async Task<Dictionary<Guid, string>> BuildPackagePathMapAsync(Guid projectId, CancellationToken ct)
    {
        var pkgs = await _db.Packages.AsNoTracking()
            .Where(p => p.ProjectId == projectId)
            .Select(p => new { p.Id, p.ParentPackageId, p.Name })
            .ToListAsync(ct);
        var byId = pkgs.ToDictionary(p => p.Id);
        var paths = new Dictionary<Guid, string>(pkgs.Count);

        string Resolve(Guid id, HashSet<Guid> visiting)
        {
            if (paths.TryGetValue(id, out var cached)) return cached;
            if (!byId.TryGetValue(id, out var pkg) || !visiting.Add(id)) return string.Empty;
            var parent = pkg.ParentPackageId.HasValue ? Resolve(pkg.ParentPackageId.Value, visiting) : string.Empty;
            var full = string.IsNullOrEmpty(parent) ? pkg.Name : $"{parent} / {pkg.Name}";
            paths[id] = full;
            return full;
        }

        foreach (var pkg in pkgs)
        {
            Resolve(pkg.Id, new HashSet<Guid>());
        }

        return paths;
    }
}
