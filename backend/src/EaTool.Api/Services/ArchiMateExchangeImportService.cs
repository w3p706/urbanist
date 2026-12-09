using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Xml;
using System.Xml.Linq;
using EaTool.Api.Contracts;
using EaTool.Api.Data;
using EaTool.Api.Domain;
using EaTool.Api.Services.Portfolio;
using Microsoft.EntityFrameworkCore;

namespace EaTool.Api.Services;

public sealed class ArchiMateImportOutcome
{
    public int StatusCode { get; init; }
    public ArchiMateImportResultDto? Result { get; init; }
    public ImportErrorResponse? Error { get; init; }

    public static ArchiMateImportOutcome Ok(ArchiMateImportResultDto result) =>
        new() { StatusCode = StatusCodes.Status200OK, Result = result };

    public static ArchiMateImportOutcome Fail(int statusCode, string message, IReadOnlyList<ImportErrorDto> errors) =>
        new() { StatusCode = statusCode, Error = new ImportErrorResponse(message, errors) };
}

public sealed class TenantArchiMateImportOutcome
{
    public int StatusCode { get; init; }
    public TenantArchiMateImportResultDto? Result { get; init; }
    public ImportErrorResponse? Error { get; init; }

    public static TenantArchiMateImportOutcome Ok(TenantArchiMateImportResultDto result) =>
        new() { StatusCode = StatusCodes.Status200OK, Result = result };

    public static TenantArchiMateImportOutcome Fail(int statusCode, string message, IReadOnlyList<ImportErrorDto> errors) =>
        new() { StatusCode = statusCode, Error = new ImportErrorResponse(message, errors) };
}

/// <summary>
/// Imports Open Group ArchiMate 3.x Model Exchange File Format (AMEFF) XML into an empty workspace,
/// merges into an existing workspace, or splits/imports into new workspaces inside a tenant team.
/// </summary>
public sealed class ArchiMateExchangeImportService
{
    private const string ArchiPrefix = "ArchiMate_";
    private const string ArchiMate3Namespace = "http://www.opengroup.org/xsd/archimate/3.0/";
    private const string ArchiMate21Namespace = "http://www.opengroup.org/xsd/archimate";
    private const string XsiNamespace = "http://www.w3.org/2001/XMLSchema-instance";

    private const double DefaultNodeWidth = 220d;
    private const double DefaultNodeHeight = 100d;

    private static readonly XNamespace ArchiNs = ArchiMate3Namespace;
    private static readonly XNamespace XsiNs = XsiNamespace;

    // Fixed UUID-v5 namespace for deterministic foreign XML ID mapping
    private static readonly Guid UuidV5Namespace = new("7a4e6b9c-2f18-4d3e-9a5c-1e8b3c4d5f6a");

    private static readonly IReadOnlyDictionary<string, string> XmlElementTypeMap =
        ElementTypes.Allowed
            .Where(t => t.StartsWith(ArchiPrefix, StringComparison.Ordinal))
            .ToDictionary(t => t[ArchiPrefix.Length..], t => t, StringComparer.Ordinal);

    private static readonly IReadOnlyDictionary<string, string> XmlRelationshipTypeMap =
        new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["Composition"] = RelationshipTypes.Composition,
            ["Aggregation"] = RelationshipTypes.Aggregation,
            ["Assignment"] = RelationshipTypes.Assignment,
            ["Realization"] = RelationshipTypes.Realization,
            ["Serving"] = RelationshipTypes.Serving,
            ["Access"] = RelationshipTypes.Access,
            ["Influence"] = RelationshipTypes.Influence,
            ["Triggering"] = RelationshipTypes.Triggering,
            ["Flow"] = RelationshipTypes.Flow,
            ["Specialization"] = RelationshipTypes.Specialization,
            ["Association"] = RelationshipTypes.Association
        };

    private static readonly IReadOnlyDictionary<string, string> ViewpointLookup =
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["layered"] = ViewTypes.ArchiMateLayered,
            ["application cooperation"] = ViewTypes.ArchiMateApplication,
            ["application structure"] = ViewTypes.ArchiMateApplication,
            ["application usage"] = ViewTypes.ArchiMateApplication,
            ["business process cooperation"] = ViewTypes.ArchiMateBusiness,
            ["organization"] = ViewTypes.ArchiMateBusiness,
            ["product"] = ViewTypes.ArchiMateBusiness,
            ["service realization"] = ViewTypes.ArchiMateBusiness,
            ["implementation and deployment"] = ViewTypes.ArchiMateTechnology,
            ["technology"] = ViewTypes.ArchiMateTechnology,
            ["technology usage"] = ViewTypes.ArchiMateTechnology,
            ["physical"] = ViewTypes.ArchiMateTechnology,
            ["information structure"] = ViewTypes.ArchiMateTechnology,
            ["strategy"] = ViewTypes.ArchiMateStrategy,
            ["capability"] = ViewTypes.ArchiMateStrategy,
            ["capability map"] = ViewTypes.ArchiMateStrategy,
            ["outcome realization"] = ViewTypes.ArchiMateStrategy,
            ["resource"] = ViewTypes.ArchiMateStrategy,
            ["resource map"] = ViewTypes.ArchiMateStrategy,
            ["value stream"] = ViewTypes.ArchiMateStrategy,
            ["motivation"] = ViewTypes.ArchiMateMotivation,
            ["goal realization"] = ViewTypes.ArchiMateMotivation,
            ["goal contribution"] = ViewTypes.ArchiMateMotivation,
            ["principles"] = ViewTypes.ArchiMateMotivation,
            ["requirements realization"] = ViewTypes.ArchiMateMotivation,
            ["stakeholder"] = ViewTypes.ArchiMateMotivation,
            ["implementation and migration"] = ViewTypes.ArchiMateImplementationMigration,
            ["implementation migration"] = ViewTypes.ArchiMateImplementationMigration,
            ["project"] = ViewTypes.ArchiMateImplementationMigration,
            ["migration"] = ViewTypes.ArchiMateImplementationMigration
        };

    private static readonly IReadOnlySet<string> TechnicalMetadataProperties =
        new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "urbanist:workspace",
            "urbanist:shortCode",
            "urbanist:viewpointId",
            "urbanist:diagramType",
            "urbanist:catalogEntryId",
            "urbanist:catalogVersion",
            "urbanist:catalogPublisher",
            "urbanist:catalogDeprecated"
        };

    private readonly EaToolDbContext _db;
    private readonly ModelImportService _modelImport;
    private readonly ProjectAccessService _accessService;
    private readonly CollaborationNotifier _notifier;
    private readonly TimeProvider _timeProvider;

    public ArchiMateExchangeImportService(
        EaToolDbContext db,
        ModelImportService modelImport,
        ProjectAccessService accessService,
        CollaborationNotifier notifier,
        TimeProvider timeProvider)
    {
        _db = db;
        _modelImport = modelImport;
        _accessService = accessService;
        _notifier = notifier;
        _timeProvider = timeProvider;
    }

    public async Task<ArchiMateImportOutcome> ImportToWorkspaceAsync(
        Guid projectId,
        string rawXml,
        string? mode,
        string? conflictPolicy,
        bool strict,
        bool dryRun,
        ProjectAccessResult access,
        Guid? currentUserId,
        CancellationToken ct = default)
    {
        var normalizedMode = string.IsNullOrWhiteSpace(mode) ? "empty" : mode.Trim().ToLowerInvariant();
        if (normalizedMode is not ("empty" or "merge"))
        {
            return ArchiMateImportOutcome.Fail(
                StatusCodes.Status400BadRequest,
                $"Ungültiger Importmodus „{mode}“.",
                [new ImportErrorDto("$.mode", null, "Erlaubte Werte für mode: empty, merge.")]);
        }

        var normalizedPolicy = string.IsNullOrWhiteSpace(conflictPolicy) ? "keep" : conflictPolicy.Trim().ToLowerInvariant();
        if (normalizedPolicy is not ("keep" or "update"))
        {
            return ArchiMateImportOutcome.Fail(
                StatusCodes.Status400BadRequest,
                $"Ungültige Konfliktrichtlinie „{conflictPolicy}“.",
                [new ImportErrorDto("$.conflictPolicy", null, "Erlaubte Werte für conflictPolicy: keep, update.")]);
        }

        var projectInfo = await _db.Projects.IgnoreQueryFilters()
            .Where(p => p.Id == projectId)
            .Select(p => new { p.Id, p.TenantId })
            .FirstOrDefaultAsync(ct);
        if (projectInfo is null)
        {
            return ArchiMateImportOutcome.Fail(
                StatusCodes.Status404NotFound,
                "Workspace nicht gefunden.",
                [new ImportErrorDto("$", projectId.ToString("D"), "Der angegebene Workspace existiert nicht.")]);
        }

        _db.ActiveTenantId ??= projectInfo.TenantId;

        if (normalizedMode == "empty")
        {
            var isEmpty = await IsProjectEmptyAsync(projectId, ct);
            if (!isEmpty)
            {
                return ArchiMateImportOutcome.Fail(
                    StatusCodes.Status409Conflict,
                    "Ein Vollimport in einen befüllten Workspace ist nicht möglich. Bitte nutze den Merge-Modus.",
                    [new ImportErrorDto("$", projectId.ToString("D"), "Der Workspace ist nicht leer.")]);
            }
        }

        var parseOutcome = ParseXmlDocument(rawXml, strict);
        if (parseOutcome.Errors.Count > 0 || parseOutcome.Document is null)
        {
            return ArchiMateImportOutcome.Fail(
                StatusCodes.Status400BadRequest,
                parseOutcome.ErrorMessage ?? "Die ArchiMate-XML-Datei ist ungültig.",
                parseOutcome.Errors);
        }

        var doc = parseOutcome.Document;
        var (workspaceUsers, _) = await ModelImportValidationHelper.LoadWorkspaceMembersAndTeamsAsync(
            _db,
            projectId,
            includeInactiveUsers: false,
            ct);

        if (normalizedMode == "empty")
        {
            return await ExecuteEmptyWorkspaceImportAsync(projectId, doc, workspaceUsers, dryRun, ct);
        }

        return await ExecuteMergeWorkspaceImportAsync(
            projectId,
            doc,
            workspaceUsers,
            normalizedPolicy,
            strict,
            dryRun,
            access,
            currentUserId,
            ct);
    }

    public async Task<TenantArchiMateImportOutcome> ImportToTenantAsync(
        Guid tenantId,
        Guid teamId,
        string rawXml,
        string? workspaceMode,
        bool strict,
        bool dryRun,
        Guid actorUserId,
        CancellationToken ct = default)
    {
        var normalizedWsMode = string.IsNullOrWhiteSpace(workspaceMode) ? "split" : workspaceMode.Trim().ToLowerInvariant();
        if (normalizedWsMode is not ("split" or "single"))
        {
            return TenantArchiMateImportOutcome.Fail(
                StatusCodes.Status400BadRequest,
                $"Ungültiger Workspace-Modus „{workspaceMode}“.",
                [new ImportErrorDto("$.workspaceMode", null, "Erlaubte Werte für workspaceMode: split, single.")]);
        }

        var previousTenantId = _db.ActiveTenantId;
        _db.ActiveTenantId = tenantId;
        try
        {
            var tenantExists = await _db.Tenants.AsNoTracking().AnyAsync(t => t.Id == tenantId, ct);
            if (!tenantExists)
            {
                return TenantArchiMateImportOutcome.Fail(
                    StatusCodes.Status404NotFound,
                    "Mandant nicht gefunden.",
                    [new ImportErrorDto("$", tenantId.ToString("D"), "Der angegebene Mandant existiert nicht.")]);
            }

            var teamValid = teamId != Guid.Empty &&
                            await _db.Teams.AsNoTracking().AnyAsync(t => t.Id == teamId && t.TenantId == tenantId, ct);
            if (!teamValid)
            {
                return TenantArchiMateImportOutcome.Fail(
                    StatusCodes.Status400BadRequest,
                    "Das gewählte Ziel-Team gehört nicht zu diesem Mandanten.",
                    [new ImportErrorDto("$.teamId", teamId == Guid.Empty ? null : teamId.ToString("D"), "Ungültiges Ziel-Team für diesen Mandanten.")]);
            }

            var parseOutcome = ParseXmlDocument(rawXml, strict);
            if (parseOutcome.Errors.Count > 0 || parseOutcome.Document is null)
            {
                return TenantArchiMateImportOutcome.Fail(
                    StatusCodes.Status400BadRequest,
                    parseOutcome.ErrorMessage ?? "Die ArchiMate-XML-Datei ist ungültig.",
                    parseOutcome.Errors);
            }

            var doc = parseOutcome.Document;
            var customViewpoints = await LoadViewpointsAsync(tenantId, ct);
            var teamUsers = await (
                from m in _db.TeamMembers.AsNoTracking().IgnoreQueryFilters()
                join u in _db.Users.AsNoTracking() on m.UserId equals u.Id
                where m.TeamId == teamId && u.IsActive
                select new WorkspaceUserRef(u.Id, u.Email, u.DisplayName)
            ).ToListAsync(ct);

            var warnings = new List<ImportWarningDto>(doc.Warnings);
            var existingProjectNames = (await _db.Projects
                .AsNoTracking()
                .Where(p => p.TenantId == tenantId)
                .Select(p => p.Name)
                .ToListAsync(ct))
                .ToHashSet(StringComparer.OrdinalIgnoreCase);

            var clusters = BuildTenantWorkspaceClusters(doc, normalizedWsMode, warnings, out var crossWorkspaceSkippedRels);

            var preparedClusters = new List<(string WorkspaceName, string Description, ImportPayload Payload, ArchiMateImportResultDto DrySummary)>(clusters.Count);
            foreach (var cluster in clusters)
            {
                var uniqueName = MakeUniqueWorkspaceName(cluster.Name, existingProjectNames);
                existingProjectNames.Add(uniqueName);

                var clusterWarnings = new List<ImportWarningDto>(cluster.ClusterWarnings);
                var payload = BuildImportPayloadForCluster(cluster, teamUsers, clusterWarnings, customViewpoints);

                var semanticErrors = ModelImportService.ValidatePayloadSemantics(payload);
                if (semanticErrors.Count > 0)
                {
                    return TenantArchiMateImportOutcome.Fail(
                        StatusCodes.Status400BadRequest,
                        $"Semantische Prüfung für Workspace „{uniqueName}“ fehlgeschlagen.",
                        semanticErrors);
                }

                var dryResult = new ArchiMateImportResultDto(
                    ModelRootsImported: payload.ModelRoots.Count,
                    PackagesImported: payload.Packages.Count,
                    ElementsImported: payload.Elements.Count,
                    RelationshipsImported: payload.Relationships.Count,
                    ViewsImported: payload.Views.Count,
                    NodesImported: payload.Views.Sum(v => v.Nodes.Count),
                    EdgesImported: payload.Views.Sum(v => v.Edges.Count),
                    PackagesReused: 0,
                    ElementsMatched: 0,
                    ElementsUpdated: 0,
                    RelationshipsMatched: 0,
                    ViewsUpdated: 0,
                    SkippedElements: cluster.SkippedElements,
                    SkippedRelationships: cluster.SkippedRelationships,
                    SkippedViews: cluster.SkippedViews,
                    SkippedNodes: cluster.SkippedNodes,
                    SkippedEdges: cluster.SkippedEdges,
                    DryRun: dryRun,
                    Warnings: clusterWarnings);

                preparedClusters.Add((uniqueName, cluster.Description, payload, dryResult));
            }

            if (dryRun)
            {
                var dryWorkspaces = preparedClusters
                    .Select(c => new TenantImportedWorkspaceDto(Guid.Empty, c.WorkspaceName, c.DrySummary))
                    .ToList();

                return TenantArchiMateImportOutcome.Ok(new TenantArchiMateImportResultDto(
                    DryRun: true,
                    TenantId: tenantId,
                    TeamId: teamId,
                    WorkspaceMode: normalizedWsMode,
                    WorkspacesCreated: dryWorkspaces,
                    Warnings: warnings));
            }

            var createdWorkspaces = new List<(Guid ProjectId, string Name, ImportResultDto NotifyResult, ArchiMateImportResultDto Result)>(preparedClusters.Count);
            await using var tx = await _db.Database.BeginTransactionAsync(ct);
            try
            {
                var now = _timeProvider.GetUtcNow().UtcDateTime;
                foreach (var item in preparedClusters)
                {
                    var project = new Project
                    {
                        Id = Guid.NewGuid(),
                        TenantId = tenantId,
                        TeamId = teamId,
                        Name = item.WorkspaceName,
                        Description = item.Description,
                        CreatedAt = now,
                        CreatedByUserId = actorUserId
                    };

                    _db.Projects.Add(project);
                    await _db.SaveChangesAsync(ct);

                    var outcome = await _modelImport.ImportPayloadAsync(project.Id, item.Payload, ct);
                    if (outcome.Result is null)
                    {
                        await tx.RollbackAsync(ct);
                        return TenantArchiMateImportOutcome.Fail(
                            outcome.StatusCode,
                            outcome.Error?.Message ?? $"Fehler beim Speichern von Workspace „{item.WorkspaceName}“.",
                            outcome.Error?.Errors ?? []);
                    }

                    var wsResult = item.DrySummary with
                    {
                        ModelRootsImported = outcome.Result.ModelRootsImported,
                        PackagesImported = outcome.Result.PackagesImported,
                        ElementsImported = outcome.Result.ElementsImported,
                        RelationshipsImported = outcome.Result.RelationshipsImported,
                        ViewsImported = outcome.Result.ViewsImported,
                        NodesImported = outcome.Result.NodesImported,
                        EdgesImported = outcome.Result.EdgesImported,
                        DryRun = false
                    };

                    createdWorkspaces.Add((project.Id, project.Name, outcome.Result, wsResult));
                }

                await tx.CommitAsync(ct);
            }
            catch (DbUpdateException ex)
            {
                await tx.RollbackAsync(ct);
                return TenantArchiMateImportOutcome.Fail(
                    StatusCodes.Status400BadRequest,
                    "Speichern des Mandanten-Imports ist fehlgeschlagen; der Import wurde vollständig zurückgerollt.",
                    [new ImportErrorDto("$", null, ex.InnerException?.Message ?? ex.Message)]);
            }

            foreach (var created in createdWorkspaces)
            {
                await _notifier.ProjectImportedAsync(created.ProjectId, created.NotifyResult, ct);
            }

            _ = crossWorkspaceSkippedRels;

            return TenantArchiMateImportOutcome.Ok(new TenantArchiMateImportResultDto(
                DryRun: false,
                TenantId: tenantId,
                TeamId: teamId,
                WorkspaceMode: normalizedWsMode,
                WorkspacesCreated: createdWorkspaces
                    .Select(c => new TenantImportedWorkspaceDto(c.ProjectId, c.Name, c.Result))
                    .ToList(),
                Warnings: warnings));
        }
        finally
        {
            _db.ActiveTenantId = previousTenantId;
        }
    }

    private async Task<bool> IsProjectEmptyAsync(Guid projectId, CancellationToken ct) =>
        !await _db.ModelRoots.AnyAsync(x => x.ProjectId == projectId, ct) &&
        !await _db.Packages.AnyAsync(x => x.ProjectId == projectId, ct) &&
        !await _db.ModelElements.AnyAsync(x => x.ProjectId == projectId, ct) &&
        !await _db.ModelRelationships.AnyAsync(x => x.ProjectId == projectId, ct) &&
        !await _db.DiagramViews.AnyAsync(x => x.ProjectId == projectId, ct);

    private async Task<ArchiMateImportOutcome> ExecuteEmptyWorkspaceImportAsync(
        Guid projectId,
        ParsedDocument doc,
        IReadOnlyList<WorkspaceUserRef> workspaceUsers,
        bool dryRun,
        CancellationToken ct)
    {
        var warnings = new List<ImportWarningDto>(doc.Warnings);
        var cluster = new WorkspaceCluster(
            Key: "single",
            Name: doc.ModelName,
            Description: doc.ModelDescription,
            Elements: doc.Elements,
            Relationships: doc.Relationships,
            Views: doc.Views,
            OrgElementItems: doc.OrgTopItems,
            OrgViewItems: null,
            FlattenWorkspaceFolders: true,
            SkippedElements: doc.SkippedElements,
            SkippedRelationships: doc.SkippedRelationships,
            SkippedViews: doc.SkippedViews,
            SkippedNodes: doc.SkippedNodes,
            SkippedEdges: doc.SkippedEdges,
            ClusterWarnings: []);

        var payload = BuildImportPayloadForCluster(cluster, workspaceUsers, warnings, await LoadWorkspaceViewpointsAsync(projectId, ct));
        var semanticErrors = ModelImportService.ValidatePayloadSemantics(payload);
        if (semanticErrors.Count > 0)
        {
            return ArchiMateImportOutcome.Fail(
                StatusCodes.Status400BadRequest,
                "Die semantische Prüfung der importierten ArchiMate-Daten ist fehlgeschlagen.",
                semanticErrors);
        }

        if (dryRun)
        {
            return ArchiMateImportOutcome.Ok(new ArchiMateImportResultDto(
                ModelRootsImported: payload.ModelRoots.Count,
                PackagesImported: payload.Packages.Count,
                ElementsImported: payload.Elements.Count,
                RelationshipsImported: payload.Relationships.Count,
                ViewsImported: payload.Views.Count,
                NodesImported: payload.Views.Sum(v => v.Nodes.Count),
                EdgesImported: payload.Views.Sum(v => v.Edges.Count),
                PackagesReused: 0,
                ElementsMatched: 0,
                ElementsUpdated: 0,
                RelationshipsMatched: 0,
                ViewsUpdated: 0,
                SkippedElements: doc.SkippedElements,
                SkippedRelationships: doc.SkippedRelationships,
                SkippedViews: doc.SkippedViews,
                SkippedNodes: doc.SkippedNodes,
                SkippedEdges: doc.SkippedEdges,
                DryRun: true,
                Warnings: warnings));
        }

        var outcome = await _modelImport.ImportPayloadAsync(projectId, payload, ct);
        if (outcome.Result is null)
        {
            return ArchiMateImportOutcome.Fail(
                outcome.StatusCode,
                outcome.Error?.Message ?? "Der ArchiMate-XML-Import ist fehlgeschlagen.",
                outcome.Error?.Errors ?? []);
        }

        return ArchiMateImportOutcome.Ok(new ArchiMateImportResultDto(
            ModelRootsImported: outcome.Result.ModelRootsImported,
            PackagesImported: outcome.Result.PackagesImported,
            ElementsImported: outcome.Result.ElementsImported,
            RelationshipsImported: outcome.Result.RelationshipsImported,
            ViewsImported: outcome.Result.ViewsImported,
            NodesImported: outcome.Result.NodesImported,
            EdgesImported: outcome.Result.EdgesImported,
            PackagesReused: 0,
            ElementsMatched: 0,
            ElementsUpdated: 0,
            RelationshipsMatched: 0,
            ViewsUpdated: 0,
            SkippedElements: doc.SkippedElements,
            SkippedRelationships: doc.SkippedRelationships,
            SkippedViews: doc.SkippedViews,
            SkippedNodes: doc.SkippedNodes,
            SkippedEdges: doc.SkippedEdges,
            DryRun: false,
            Warnings: warnings));
    }

    private async Task<ArchiMateImportOutcome> ExecuteMergeWorkspaceImportAsync(
        Guid projectId,
        ParsedDocument doc,
        IReadOnlyList<WorkspaceUserRef> workspaceUsers,
        string conflictPolicy,
        bool strict,
        bool dryRun,
        ProjectAccessResult access,
        Guid? currentUserId,
        CancellationToken ct)
    {
        var warnings = new List<ImportWarningDto>(doc.Warnings);
        var cluster = new WorkspaceCluster(
            Key: "merge",
            Name: doc.ModelName,
            Description: doc.ModelDescription,
            Elements: doc.Elements,
            Relationships: doc.Relationships,
            Views: doc.Views,
            OrgElementItems: doc.OrgTopItems,
            OrgViewItems: null,
            FlattenWorkspaceFolders: true,
            SkippedElements: doc.SkippedElements,
            SkippedRelationships: doc.SkippedRelationships,
            SkippedViews: doc.SkippedViews,
            SkippedNodes: doc.SkippedNodes,
            SkippedEdges: doc.SkippedEdges,
            ClusterWarnings: []);

        var normalizedPayload = BuildImportPayloadForCluster(cluster, workspaceUsers, warnings,
            await LoadWorkspaceViewpointsAsync(projectId, ct), warnMissingExchangedObjects: false);
        var semanticErrors = ModelImportService.ValidatePayloadSemantics(normalizedPayload);
        if (semanticErrors.Count > 0)
        {
            return ArchiMateImportOutcome.Fail(
                StatusCodes.Status400BadRequest,
                "Die semantische Prüfung der importierten ArchiMate-Daten ist fehlgeschlagen.",
                semanticErrors);
        }

        var now = _timeProvider.GetUtcNow().UtcDateTime;

        IQueryable<ModelRoot> mrQuery = _db.ModelRoots.Where(x => x.ProjectId == projectId);
        IQueryable<Package> pkgQuery = _db.Packages.Where(x => x.ProjectId == projectId);
        IQueryable<ModelElement> elQuery = _db.ModelElements.Include(e => e.Tags).Where(x => x.ProjectId == projectId);
        IQueryable<ModelRelationship> relQuery = _db.ModelRelationships.Where(x => x.ProjectId == projectId);
        IQueryable<DiagramView> viewQuery = _db.DiagramViews.AsSplitQuery().Include(v => v.Nodes).Include(v => v.Edges).Where(x => x.ProjectId == projectId);
        IQueryable<ApplicationAssessment> appQuery = _db.ApplicationAssessments.Include(a => a.CriterionScores).Where(a => a.ProjectId == projectId);
        IQueryable<CapabilityAssessment> capQuery = _db.CapabilityAssessments.Where(a => a.ProjectId == projectId);

        if (dryRun)
        {
            mrQuery = mrQuery.AsNoTracking();
            pkgQuery = pkgQuery.AsNoTracking();
            elQuery = elQuery.AsNoTracking();
            relQuery = relQuery.AsNoTracking();
            viewQuery = viewQuery.AsNoTracking();
            appQuery = appQuery.AsNoTracking();
            capQuery = capQuery.AsNoTracking();
        }

        var existingRoots = await mrQuery.ToListAsync(ct);
        var existingPackages = await pkgQuery.ToListAsync(ct);
        var effectivePkgOwners = await _accessService.ResolveEffectivePackageOwnersAsync(projectId, ct);
        var existingElements = await elQuery.ToListAsync(ct);
        var existingRelationships = await relQuery.ToListAsync(ct);
        var existingViews = await viewQuery.ToListAsync(ct);
        var existingAppAssessments = await appQuery.ToDictionaryAsync(a => a.ElementId, ct);
        var existingCapAssessments = await capQuery.ToDictionaryAsync(a => a.ElementId, ct);
        var hasPortfolioConfig = await _db.PortfolioConfigs.AsNoTracking().AnyAsync(c => c.ProjectId == projectId, ct);

        // Pre-check global ID collisions for entities that could be newly inserted
        var candidateRootIds = normalizedPayload.ModelRoots.Select(r => r.Id).ToList();
        var collidingRootIds = candidateRootIds.Count == 0
            ? new HashSet<Guid>()
            : (await _db.ModelRoots.AsNoTracking().Where(r => candidateRootIds.Contains(r.Id)).Select(r => r.Id).ToListAsync(ct)).ToHashSet();

        var candidatePkgIds = normalizedPayload.Packages.Select(p => p.Id).ToList();
        var collidingPkgIds = candidatePkgIds.Count == 0
            ? new HashSet<Guid>()
            : (await _db.Packages.AsNoTracking().Where(p => candidatePkgIds.Contains(p.Id)).Select(p => p.Id).ToListAsync(ct)).ToHashSet();

        var candidateElIds = normalizedPayload.Elements.Select(e => e.Id).ToList();
        var collidingElIds = candidateElIds.Count == 0
            ? new HashSet<Guid>()
            : (await _db.ModelElements.AsNoTracking().Where(e => candidateElIds.Contains(e.Id)).Select(e => e.Id).ToListAsync(ct)).ToHashSet();

        var candidateRelIds = normalizedPayload.Relationships.Select(r => r.Id).ToList();
        var collidingRelIds = candidateRelIds.Count == 0
            ? new HashSet<Guid>()
            : (await _db.ModelRelationships.AsNoTracking().Where(r => candidateRelIds.Contains(r.Id)).Select(r => r.Id).ToListAsync(ct)).ToHashSet();

        var candidateViewIds = normalizedPayload.Views.Select(v => v.Id).ToList();
        var collidingViewIds = candidateViewIds.Count == 0
            ? new HashSet<Guid>()
            : (await _db.DiagramViews.AsNoTracking().Where(v => candidateViewIds.Contains(v.Id)).Select(v => v.Id).ToListAsync(ct)).ToHashSet();

        var parsedElementById = doc.Elements.ToDictionary(e => e.Id);
        var parsedElementByXmlId = doc.Elements.ToDictionary(e => e.XmlId, StringComparer.Ordinal);
        var parsedViewById = doc.Views.ToDictionary(v => v.Id);
        var parsedRootById = normalizedPayload.ModelRoots.ToDictionary(r => r.Id);
        var parsedPkgHasUrbanistId = new HashSet<Guid>();
        var parsedRootHasUrbanistId = new HashSet<Guid>();
        foreach (var item in FlattenOrgItems(doc.OrgTopItems))
        {
            if (TryExtractUrbanistGuid(item.XmlId, "org-root-", out var rGuid)) parsedRootHasUrbanistId.Add(rGuid);
            if (TryExtractUrbanistGuid(item.XmlId, "org-pkg-", out var pGuid)) parsedPkgHasUrbanistId.Add(pGuid);
        }

        // 1. Match or create ModelRoots
        var modelRootIdMap = new Dictionary<Guid, Guid>();
        var newRoots = new List<ModelRoot>();
        var nextRootSort = existingRoots.Count == 0 ? 0 : existingRoots.Max(r => r.SortOrder) + 1;

        foreach (var mr in normalizedPayload.ModelRoots)
        {
            ModelRoot? matchedRoot = null;
            if (parsedRootHasUrbanistId.Contains(mr.Id))
            {
                matchedRoot = existingRoots.FirstOrDefault(r => r.Id == mr.Id);
            }

            matchedRoot ??= existingRoots.FirstOrDefault(r =>
                (r.Notation == ModelNotations.ArchiMate || r.Notation == ModelNotations.Mixed) &&
                string.Equals(r.Name.Trim(), mr.Name.Trim(), StringComparison.OrdinalIgnoreCase));

            if (matchedRoot is null)
            {
                var archiRoots = existingRoots.Where(r => r.Notation == ModelNotations.ArchiMate).ToList();
                if (archiRoots.Count == 1)
                {
                    matchedRoot = archiRoots[0];
                }
            }

            if (matchedRoot is not null)
            {
                modelRootIdMap[mr.Id] = matchedRoot.Id;
                continue;
            }

            var newId = collidingRootIds.Contains(mr.Id) ? Guid.NewGuid() : mr.Id;
            var createdRoot = new ModelRoot
            {
                Id = newId,
                ProjectId = projectId,
                Name = mr.Name,
                Notation = ModelNotations.ArchiMate,
                SortOrder = nextRootSort++
            };
            newRoots.Add(createdRoot);
            existingRoots.Add(createdRoot);
            modelRootIdMap[mr.Id] = newId;
        }

        // 2. Match or create Packages (topologically)
        var packageIdMap = new Dictionary<Guid, Guid>();
        var newPackages = new List<Package>();
        var packagesReused = 0;

        foreach (var pkg in OrderPackagesTopologically(normalizedPayload.Packages))
        {
            var targetRootId = modelRootIdMap[pkg.ModelRootId];
            Guid? targetParentId = pkg.ParentPackageId.HasValue ? packageIdMap[pkg.ParentPackageId.Value] : null;

            Package? matchedPkg = null;
            if (parsedPkgHasUrbanistId.Contains(pkg.Id))
            {
                matchedPkg = existingPackages.FirstOrDefault(p => p.Id == pkg.Id && p.ModelRootId == targetRootId);
            }

            matchedPkg ??= existingPackages.FirstOrDefault(p =>
                p.ModelRootId == targetRootId &&
                p.ParentPackageId == targetParentId &&
                string.Equals(p.Name.Trim(), pkg.Name.Trim(), StringComparison.OrdinalIgnoreCase));

            if (matchedPkg is not null)
            {
                packageIdMap[pkg.Id] = matchedPkg.Id;
                packagesReused++;
                continue;
            }

            var siblingMaxSort = existingPackages
                .Where(p => p.ModelRootId == targetRootId && p.ParentPackageId == targetParentId)
                .Select(p => (int?)p.SortOrder)
                .Max() ?? -1;

            var newPkgId = collidingPkgIds.Contains(pkg.Id) ? Guid.NewGuid() : pkg.Id;
            var parentOwner = targetParentId.HasValue ? effectivePkgOwners.GetValueOrDefault(targetParentId.Value) : null;

            var createdPkg = new Package
            {
                Id = newPkgId,
                ProjectId = projectId,
                ModelRootId = targetRootId,
                ParentPackageId = targetParentId,
                OwnerTeamId = null,
                Name = pkg.Name,
                Description = pkg.Description ?? string.Empty,
                SortOrder = siblingMaxSort + 1
            };
            newPackages.Add(createdPkg);
            existingPackages.Add(createdPkg);
            effectivePkgOwners[newPkgId] = parentOwner;
            packageIdMap[pkg.Id] = newPkgId;
        }

        // 3. Match or create/update Elements
        var preExistingElements = existingElements.ToList();
        var existingById = existingElements.ToDictionary(e => e.Id);
        var resolvedElementByParsedId = new Dictionary<Guid, ModelElement>(normalizedPayload.Elements.Count);
        var newElements = new List<ModelElement>();
        var newTags = new List<ElementTag>();
        var newAppAssessments = new List<ApplicationAssessment>();
        var newCapAssessments = new List<CapabilityAssessment>();
        var needDefaultPortfolioConfig = false;

        var elementsMatched = 0;
        var elementsUpdated = 0;

        var maxElementSortByPkg = existingElements
            .GroupBy(e => e.PackageId)
            .ToDictionary(g => g.Key, g => g.Max(e => e.SortOrder));

        var parsedAppAssessmentByElId = (normalizedPayload.ApplicationPortfolio?.Assessments ?? [])
            .ToDictionary(a => a.ElementId);
        var parsedCapAssessmentByElId = (normalizedPayload.CapabilityPortfolio?.Assessments ?? [])
            .ToDictionary(a => a.ElementId);

        foreach (var impEl in normalizedPayload.Elements)
        {
            var pe = parsedElementById[impEl.Id];
            ModelElement? matched = null;
            var skipSemanticStep = false;

            // Step 1: ID-Match for el-{guid}
            if (pe.HasUrbanistGuid && existingById.TryGetValue(impEl.Id, out var idCandidate))
            {
                if (string.Equals(idCandidate.ElementType, impEl.ElementType, StringComparison.Ordinal))
                {
                    matched = idCandidate;
                }
                else
                {
                    skipSemanticStep = true;
                    warnings.Add(new ImportWarningDto(
                        Code: "ELEMENT_TYPE_MISMATCH",
                        XPath: pe.XPath,
                        ExternalId: pe.XmlId,
                        Message: $"Element „{impEl.Title}“: Im Ziel-Workspace existiert bereits ein Element mit derselben ID und abweichendem Typ „{idCandidate.ElementType}“ – als neues Element angelegt."));
                }
            }

            // Step 2: Semantic Match (ElementType, Title) when unique against pre-existing workspace elements
            if (matched is null && !skipSemanticStep && !ElementTypes.IsJunction(impEl.ElementType))
            {
                var trimmedTitle = impEl.Title.Trim();
                var candidates = preExistingElements
                    .Where(e => string.Equals(e.ElementType, impEl.ElementType, StringComparison.Ordinal) &&
                                string.Equals(e.Title.Trim(), trimmedTitle, StringComparison.OrdinalIgnoreCase))
                    .ToList();

                if (candidates.Count == 1)
                {
                    matched = candidates[0];
                }
                else if (candidates.Count >= 2)
                {
                    warnings.Add(new ImportWarningDto(
                        Code: "AMBIGUOUS_ELEMENT_MATCH",
                        XPath: pe.XPath,
                        ExternalId: pe.XmlId,
                        Message: $"Element „{impEl.Title}“ ({impEl.ElementType}) ist im Ziel-Workspace {candidates.Count}-mal vorhanden und wurde zur Vermeidung von Fehlzuordnungen neu angelegt."));
                }
            }

            if (matched is not null)
            {
                elementsMatched++;
                resolvedElementByParsedId[impEl.Id] = matched;

                if (matched.CatalogEntryId.HasValue)
                {
                    warnings.Add(new ImportWarningDto(
                        Code: "CATALOG_REFERENCE_READONLY",
                        XPath: pe.XPath,
                        ExternalId: pe.XmlId,
                        Message: $"Element „{matched.Title}“ ist eine Katalogreferenz und wurde nicht überschrieben."));
                    continue;
                }

                if (!access.CanEditPackageOwner(effectivePkgOwners.GetValueOrDefault(matched.PackageId)))
                {
                    warnings.Add(new ImportWarningDto(
                        Code: "PACKAGE_OWNERSHIP_READONLY",
                        XPath: pe.XPath,
                        ExternalId: pe.XmlId,
                        Message: $"Element „{matched.Title}“ liegt in einem Package mit fremder Pflegehoheit und wurde nicht überschrieben."));
                    continue;
                }

                var incomingDescription = StripExportedNotesSuffix(impEl.Description ?? string.Empty, matched.Notes);
                var elementChanged = false;

                if (conflictPolicy == "keep")
                {
                    if (string.IsNullOrWhiteSpace(matched.Description) && !string.IsNullOrWhiteSpace(incomingDescription))
                    {
                        matched.Description = incomingDescription;
                        elementChanged = true;
                    }

                    if (string.IsNullOrWhiteSpace(matched.Alias) && !string.IsNullOrWhiteSpace(impEl.Alias))
                    {
                        matched.Alias = impEl.Alias;
                        elementChanged = true;
                    }

                    if (string.IsNullOrWhiteSpace(matched.Stereotype) && !string.IsNullOrWhiteSpace(impEl.Stereotype))
                    {
                        matched.Stereotype = impEl.Stereotype;
                        elementChanged = true;
                    }

                    var existingKeys = matched.Tags.Select(t => t.Key).ToHashSet(StringComparer.Ordinal);
                    var nextTagOrder = matched.Tags.Count == 0 ? 0 : matched.Tags.Max(t => t.SortOrder) + 1;
                    foreach (var tag in impEl.Tags)
                    {
                        if (existingKeys.Add(tag.Key))
                        {
                            var newTag = new ElementTag
                            {
                                Id = Guid.NewGuid(),
                                ElementId = matched.Id,
                                Key = tag.Key,
                                Value = tag.Value ?? string.Empty,
                                SortOrder = nextTagOrder++
                            };
                            newTags.Add(newTag);
                            elementChanged = true;
                        }
                    }
                }
                else // conflictPolicy == "update"
                {
                    if (pe.HasExplicitName && !string.IsNullOrWhiteSpace(impEl.Title) &&
                        !string.Equals(matched.Title, impEl.Title, StringComparison.Ordinal))
                    {
                        matched.Title = impEl.Title;
                        elementChanged = true;
                    }

                    if (!string.IsNullOrWhiteSpace(incomingDescription) &&
                        !string.Equals(matched.Description, incomingDescription, StringComparison.Ordinal))
                    {
                        matched.Description = incomingDescription;
                        elementChanged = true;
                    }

                    if (!string.IsNullOrWhiteSpace(impEl.Alias) &&
                        !string.Equals(matched.Alias, impEl.Alias, StringComparison.Ordinal))
                    {
                        matched.Alias = impEl.Alias;
                        elementChanged = true;
                    }

                    if (!string.IsNullOrWhiteSpace(impEl.Stereotype) &&
                        !string.Equals(matched.Stereotype, impEl.Stereotype, StringComparison.Ordinal))
                    {
                        matched.Stereotype = impEl.Stereotype;
                        elementChanged = true;
                    }

                    if (!string.IsNullOrWhiteSpace(impEl.ExternalUrl) &&
                        !string.Equals(matched.ExternalUrl, impEl.ExternalUrl, StringComparison.Ordinal))
                    {
                        matched.ExternalUrl = impEl.ExternalUrl;
                        elementChanged = true;
                    }

                    var resolvedOwnerId = ResolveWorkspaceOwnerForImport(
                        pe.OwnerRaw,
                        OwnerRelevantElementTypes.IsSupported(matched.ElementType),
                        workspaceUsers);
                    if (resolvedOwnerId.HasValue && matched.OwnerUserId != resolvedOwnerId.Value)
                    {
                        matched.OwnerUserId = resolvedOwnerId.Value;
                        elementChanged = true;
                    }

                    if (PortfolioService.TryParseIsoDate(impEl.LastReviewedAt, "lastReviewedAt", out var parsedRev, out _) &&
                        parsedRev.HasValue && matched.LastReviewedAt != parsedRev.Value)
                    {
                        matched.LastReviewedAt = parsedRev.Value;
                        elementChanged = true;
                    }

                    if (TechnologyElementTypes.IsSupported(matched.ElementType))
                    {
                        if (PortfolioService.TryParseIsoDate(impEl.VendorSupportEndDate, "vendorSupportEndDate", out var parsedSupport, out _) &&
                            parsedSupport.HasValue && matched.VendorSupportEndDate != parsedSupport.Value)
                        {
                            matched.VendorSupportEndDate = parsedSupport.Value;
                            elementChanged = true;
                        }

                        if (impEl.TechnologyAnnualCost.HasValue)
                        {
                            var rounded = decimal.Round(impEl.TechnologyAnnualCost.Value, 2);
                            if (matched.TechnologyAnnualCost != rounded)
                            {
                                matched.TechnologyAnnualCost = rounded;
                                elementChanged = true;
                            }
                        }

                        if (!string.IsNullOrWhiteSpace(impEl.TechnologyStandardStatus) &&
                            !string.Equals(matched.TechnologyStandardStatus, impEl.TechnologyStandardStatus, StringComparison.Ordinal))
                        {
                            matched.TechnologyStandardStatus = impEl.TechnologyStandardStatus;
                            elementChanged = true;
                        }
                    }

                    if (DataGovernanceElementTypes.IsSupported(matched.ElementType) && impEl.DataGovernance is not null)
                    {
                        if (MergeDataGovernanceFields(matched, impEl.DataGovernance))
                        {
                            elementChanged = true;
                        }
                    }

                    // Tags: update existing keys, append missing keys
                    var existingTagsByKey = matched.Tags.ToDictionary(t => t.Key, StringComparer.Ordinal);
                    var nextTagOrder = matched.Tags.Count == 0 ? 0 : matched.Tags.Max(t => t.SortOrder) + 1;
                    foreach (var tag in impEl.Tags)
                    {
                        var val = tag.Value ?? string.Empty;
                        if (existingTagsByKey.TryGetValue(tag.Key, out var existingTag))
                        {
                            if (!string.Equals(existingTag.Value, val, StringComparison.Ordinal))
                            {
                                existingTag.Value = val;
                                elementChanged = true;
                            }
                        }
                        else
                        {
                            var newTag = new ElementTag
                            {
                                Id = Guid.NewGuid(),
                                ElementId = matched.Id,
                                Key = tag.Key,
                                Value = val,
                                SortOrder = nextTagOrder++
                            };
                            newTags.Add(newTag);
                            existingTagsByKey[tag.Key] = newTag;
                            elementChanged = true;
                        }
                    }

                    // Application portfolio scalar fields
                    if (parsedAppAssessmentByElId.TryGetValue(impEl.Id, out var impApp))
                    {
                        if (MergeApplicationAssessment(
                                projectId,
                                matched.Id,
                                impApp,
                                existingAppAssessments,
                                newAppAssessments,
                                currentUserId,
                                now))
                        {
                            elementChanged = true;
                            if (!hasPortfolioConfig)
                            {
                                needDefaultPortfolioConfig = true;
                            }
                        }
                    }

                    // Capability portfolio scalar fields
                    if (parsedCapAssessmentByElId.TryGetValue(impEl.Id, out var impCap))
                    {
                        if (MergeCapabilityAssessment(
                                projectId,
                                matched.Id,
                                impCap,
                                existingCapAssessments,
                                newCapAssessments,
                                now))
                        {
                            elementChanged = true;
                        }
                    }
                }

                if (elementChanged)
                {
                    matched.UpdatedAt = now;
                    elementsUpdated++;
                }

                continue;
            }

            // New element
            var targetPkgId = packageIdMap[impEl.PackageId];
            var nextElSort = maxElementSortByPkg.TryGetValue(targetPkgId, out var curMax) ? curMax + 1 : 0;
            maxElementSortByPkg[targetPkgId] = nextElSort;

            var newElId = collidingElIds.Contains(impEl.Id) ? Guid.NewGuid() : impEl.Id;
            var ownerId = ResolveWorkspaceOwnerForImport(
                pe.OwnerRaw,
                OwnerRelevantElementTypes.IsSupported(impEl.ElementType),
                workspaceUsers);

            var createdEl = new ModelElement
            {
                Id = newElId,
                ProjectId = projectId,
                PackageId = targetPkgId,
                ElementType = impEl.ElementType,
                Title = impEl.Title,
                Alias = impEl.Alias ?? string.Empty,
                Description = impEl.Description ?? string.Empty,
                Notes = string.Empty,
                ExternalUrl = ExternalUrlValidator.TryNormalize(impEl.ExternalUrl, out var normUrl, out _) ? normUrl : null,
                Stereotype = string.IsNullOrWhiteSpace(impEl.Stereotype) ? null : impEl.Stereotype.Trim(),
                VendorSupportEndDate = TechnologyElementTypes.IsSupported(impEl.ElementType) &&
                                       PortfolioService.TryParseIsoDate(impEl.VendorSupportEndDate, "vendorSupportEndDate", out var supEnd, out _)
                    ? supEnd
                    : null,
                TechnologyAnnualCost = TechnologyElementTypes.IsSupported(impEl.ElementType) && impEl.TechnologyAnnualCost is >= 0m
                    ? decimal.Round(impEl.TechnologyAnnualCost.Value, 2)
                    : null,
                TechnologyStandardStatus = TechnologyElementTypes.IsSupported(impEl.ElementType) &&
                                           !string.IsNullOrWhiteSpace(impEl.TechnologyStandardStatus)
                    ? impEl.TechnologyStandardStatus.Trim()
                    : null,
                LastReviewedAt = PortfolioService.TryParseIsoDate(impEl.LastReviewedAt, "lastReviewedAt", out var revAt, out _)
                    ? revAt
                    : null,
                OwnerUserId = ownerId,
                SortOrder = nextElSort,
                UpdatedAt = now
            }.WithImportedDataGovernance(impEl);

            for (var t = 0; t < impEl.Tags.Count; t++)
            {
                var tag = impEl.Tags[t];
                var entityTag = new ElementTag
                {
                    Id = Guid.NewGuid(),
                    ElementId = newElId,
                    Key = tag.Key,
                    Value = tag.Value ?? string.Empty,
                    SortOrder = t
                };
                createdEl.Tags.Add(entityTag);
                newTags.Add(entityTag);
            }

            if (parsedAppAssessmentByElId.TryGetValue(impEl.Id, out var newImpApp))
            {
                var appEntity = BuildNewApplicationAssessment(projectId, newElId, newImpApp, currentUserId, now);
                if (appEntity is not null)
                {
                    newAppAssessments.Add(appEntity);
                    if (!hasPortfolioConfig)
                    {
                        needDefaultPortfolioConfig = true;
                    }
                }
            }

            if (parsedCapAssessmentByElId.TryGetValue(impEl.Id, out var newImpCap))
            {
                newCapAssessments.Add(BuildNewCapabilityAssessment(projectId, newElId, newImpCap, now));
            }

            newElements.Add(createdEl);
            existingElements.Add(createdEl);
            existingById[newElId] = createdEl;
            resolvedElementByParsedId[impEl.Id] = createdEl;
        }

        // 4. Match or create Relationships
        var existingRelById = existingRelationships.ToDictionary(r => r.Id);
        var resolvedRelationshipByParsedId = new Dictionary<Guid, ModelRelationship>(normalizedPayload.Relationships.Count);
        var newRelationships = new List<ModelRelationship>();
        var relationshipsMatched = 0;

        var parsedRelById = doc.Relationships.ToDictionary(r => r.Id);
        foreach (var impRel in normalizedPayload.Relationships)
        {
            var pr = parsedRelById[impRel.Id];
            var sourceElementId = impRel.SourceElementId is { } sourceElement ? resolvedElementByParsedId[sourceElement].Id : (Guid?)null;
            var targetElementId = impRel.TargetElementId is { } targetElement ? resolvedElementByParsedId[targetElement].Id : (Guid?)null;
            var sourceRelationshipId = impRel.SourceRelationshipId is { } sourceRelationship ? resolvedRelationshipByParsedId[sourceRelationship].Id : (Guid?)null;
            var targetRelationshipId = impRel.TargetRelationshipId is { } targetRelationship ? resolvedRelationshipByParsedId[targetRelationship].Id : (Guid?)null;

            ModelRelationship? matchedRel = null;
            if (pr.HasUrbanistGuid &&
                existingRelById.TryGetValue(impRel.Id, out var idRel) &&
                idRel.SourceElementId == sourceElementId &&
                idRel.TargetElementId == targetElementId &&
                idRel.SourceRelationshipId == sourceRelationshipId &&
                idRel.TargetRelationshipId == targetRelationshipId &&
                string.Equals(idRel.RelationshipType, impRel.RelationshipType, StringComparison.Ordinal))
            {
                matchedRel = idRel;
            }

            if (matchedRel is null)
            {
                var normalizedRelName = (impRel.Name ?? string.Empty).Trim();
                matchedRel = existingRelationships.FirstOrDefault(r =>
                    r.SourceElementId == sourceElementId &&
                    r.TargetElementId == targetElementId &&
                r.SourceRelationshipId == sourceRelationshipId &&
                r.TargetRelationshipId == targetRelationshipId &&
                    string.Equals(r.RelationshipType, impRel.RelationshipType, StringComparison.Ordinal) &&
                    string.Equals((r.Name ?? string.Empty).Trim(), normalizedRelName, StringComparison.OrdinalIgnoreCase));
            }

            if (matchedRel is not null)
            {
                relationshipsMatched++;
                resolvedRelationshipByParsedId[impRel.Id] = matchedRel;
                continue;
            }

            var newRelId = collidingRelIds.Contains(impRel.Id) ? Guid.NewGuid() : impRel.Id;
            var createdRel = new ModelRelationship
            {
                Id = newRelId,
                ProjectId = projectId,
                SourceElementId = sourceElementId,
                TargetElementId = targetElementId,
                SourceRelationshipId = sourceRelationshipId,
                TargetRelationshipId = targetRelationshipId,
                RelationshipType = impRel.RelationshipType,
                Name = impRel.Name ?? string.Empty,
                Description = impRel.Description ?? string.Empty,
                AccessType = string.IsNullOrWhiteSpace(impRel.AccessType) ? null : impRel.AccessType.Trim(),
                InfluenceModifier = string.IsNullOrWhiteSpace(impRel.InfluenceModifier) ? null : impRel.InfluenceModifier.Trim(),
                IsDirected = impRel.IsDirected,
                Stereotype = string.IsNullOrWhiteSpace(impRel.Stereotype) ? null : impRel.Stereotype.Trim(),
                CrudFlags = impRel.RelationshipType == RelationshipTypes.Access && !string.IsNullOrWhiteSpace(impRel.CrudFlags)
                    ? CrudFlags.Normalize(impRel.CrudFlags) is { Length: > 0 } normCrud ? normCrud : null
                    : null,
                IsSystemOfRecord = impRel.RelationshipType == RelationshipTypes.Access && impRel.IsSystemOfRecord == true
            };

            if (impRel.RelationshipType == RelationshipTypes.Flow && pr.ExchangedObjectXmlRefs.Count > 0)
            {
                var seenExchangedIds = new HashSet<Guid>();
                var order = 0;
                foreach (var xmlRef in pr.ExchangedObjectXmlRefs)
                {
                    ModelElement? resolvedExchanged = null;
                    if (parsedElementByXmlId.TryGetValue(xmlRef, out var parsedTarget))
                    {
                        resolvedElementByParsedId.TryGetValue(parsedTarget.Id, out resolvedExchanged);
                    }
                    else if (TryExtractExchangedElementGuid(xmlRef, out var directGuid))
                    {
                        existingById.TryGetValue(directGuid, out resolvedExchanged);
                    }

                    if (resolvedExchanged is null)
                    {
                        warnings.Add(new ImportWarningDto(
                            Code: "EXCHANGED_OBJECT_NOT_FOUND",
                            XPath: pr.XPath,
                            ExternalId: pr.XmlId,
                            Message: $"Beziehung „{pr.XmlId}“: Verknüpftes Geschäfts-/Datenobjekt „{xmlRef}“ wurde im Ziel-Workspace nicht gefunden und wurde ausgelassen."));
                        continue;
                    }

                    if (!DataGovernanceElementTypes.IsSupported(resolvedExchanged.ElementType))
                    {
                        warnings.Add(new ImportWarningDto(
                            Code: "INVALID_PROPERTY_VALUE",
                            XPath: pr.XPath,
                            ExternalId: pr.XmlId,
                            Message: $"Beziehung „{pr.XmlId}“: Element „{resolvedExchanged.Title}“ ({resolvedExchanged.ElementType}) ist kein Business Object oder Data Object und wurde ausgelassen."));
                        continue;
                    }

                    if (seenExchangedIds.Add(resolvedExchanged.Id))
                    {
                        createdRel.ExchangedObjects.Add(new RelationshipExchangedObject
                        {
                            RelationshipId = newRelId,
                            ElementId = resolvedExchanged.Id,
                            SortOrder = order++
                        });
                    }
                }
            }

            newRelationships.Add(createdRel);
            existingRelationships.Add(createdRel);
            existingRelById[newRelId] = createdRel;
            resolvedRelationshipByParsedId[impRel.Id] = createdRel;
        }

        await using var tx = dryRun ? null : await _db.Database.BeginTransactionAsync(ct);
        if (tx is not null && normalizedPayload.Viewpoints is { Count: > 0 })
        {
            await new ViewpointService(_db).LockWorkspaceTenantAsync(projectId, ct);
            var currentDefinitions = await LoadWorkspaceViewpointsAsync(projectId, ct);
            foreach (var importedView in normalizedPayload.Views)
            {
                if (importedView.ViewpointId is not { } id || ArchiMateExampleViewpoints.ById.ContainsKey(id) ||
                    currentDefinitions.ContainsKey(id)) continue;
                var source = parsedViewById[importedView.Id];
                importedView.ViewpointId = ResolveViewpoint(source, currentDefinitions, warnings);
            }
        }
        var skippedRelationships = doc.SkippedRelationships;
        var skippedEdges = doc.SkippedEdges;
        var newElementTypes = newElements.ToDictionary(element => element.Id, element => element.ElementType);
        while (newRelationships.Count > 0)
        {
            var junctionRules = await RelationshipRuleService.ValidateJunctionChangesAsync(
                _db, projectId, newRelationships.Where(relationship => relationship.IsElementToElement()).Select(JunctionGraphRelationship.From).ToList(), newElementTypes, ct);
            if (junctionRules.Errors.Count == 0) break;

            var violations = junctionRules.Errors.SelectMany(error => error.RelationshipIds.Select(id => (Id: id, error.Message)))
                .ToLookup(item => item.Id, item => item.Message);
            var skipped = resolvedRelationshipByParsedId.Where(entry => violations.Contains(entry.Value.Id) &&
                newRelationships.Contains(entry.Value)).ToList();

            if (strict || skipped.Count == 0)
            {
                return ArchiMateImportOutcome.Fail(StatusCodes.Status400BadRequest, "Die Konnektorprüfung beim Zusammenführen ist fehlgeschlagen.",
                    junctionRules.Errors.Select(error => new ImportErrorDto(
                        "/model/relationships", error.RelationshipIds[0].ToString("D"), error.Message)).ToList());
            }

            foreach (var (parsedId, relationship) in skipped)
            {
                var parsed = parsedRelById[parsedId];
                resolvedRelationshipByParsedId.Remove(parsedId);
                warnings.Add(new ImportWarningDto("JUNCTION_RULE_VIOLATION_SKIPPED", parsed.XPath, parsed.XmlId,
                    violations[relationship.Id].First()));
                skippedRelationships++;
            }
            newRelationships.RemoveAll(rel => violations.Contains(rel.Id));
        }

        // 5. Views, Nodes & Edges
        var newViews = new List<DiagramView>();
        var newViewNodes = new List<ViewNode>();
        var newViewEdges = new List<ViewEdge>();
        var edgesToDelete = new List<ViewEdge>();
        var nodesToDelete = new List<ViewNode>();

        var reservedShortCodes = new HashSet<string>(StringComparer.Ordinal);
        var viewsUpdated = 0;
        var skippedViews = doc.SkippedViews;
        var nodesImported = 0;
        var edgesImported = 0;

        var existingViewById = existingViews.ToDictionary(v => v.Id);
        var existingViewNames = existingViews.Select(v => v.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);

        foreach (var impView in normalizedPayload.Views)
        {
            var pv = parsedViewById[impView.Id];
            var targetPkgId = packageIdMap[impView.PackageId];

            DiagramView? matchedView = null;
            if (conflictPolicy == "update")
            {
                if (pv.HasUrbanistGuid && existingViewById.TryGetValue(impView.Id, out var idView))
                {
                    matchedView = idView;
                }
                else
                {
                    var nameMatches = existingViews
                        .Where(v => v.PackageId == targetPkgId &&
                                    string.Equals(v.Name.Trim(), impView.Name.Trim(), StringComparison.OrdinalIgnoreCase))
                        .ToList();
                    if (nameMatches.Count == 1)
                    {
                        matchedView = nameMatches[0];
                    }
                }
            }

            if (matchedView is not null)
            {
                if (!access.CanEditPackageOwner(effectivePkgOwners.GetValueOrDefault(matchedView.PackageId)))
                {
                    warnings.Add(new ImportWarningDto(
                        Code: "PACKAGE_OWNERSHIP_READONLY",
                        XPath: pv.XPath,
                        ExternalId: pv.XmlId,
                        Message: $"View „{matchedView.Name}“ liegt in einem Package mit fremder Pflegehoheit und wurde nicht überschrieben."));
                    skippedViews++;
                    continue;
                }

                if (matchedView.IsLocked)
                {
                    warnings.Add(new ImportWarningDto(
                        Code: "VIEW_LOCKED_COPIED",
                        XPath: pv.XPath,
                        ExternalId: pv.XmlId,
                        Message: $"View „{matchedView.Name}“ ist gesperrt und bleibt unverändert; es wurde eine neue Kopie angelegt."));
                    matchedView = null; // fall through to creating a new copy
                }
            }

            if (matchedView is not null)
            {
                // Update unlocked matched view in-place
                if (pv.HasExplicitName && !string.IsNullOrWhiteSpace(impView.Name))
                {
                    matchedView.Name = impView.Name;
                }
                matchedView.ViewType = impView.ViewType;
                if (pv.ViewpointProperty is not null || pv.ExampleViewpointId.HasValue)
                    matchedView.ViewpointId = impView.ViewpointId;
                if (!string.IsNullOrWhiteSpace(impView.Description))
                {
                    matchedView.Description = impView.Description;
                }
                if (!string.IsNullOrWhiteSpace(impView.Status) && ViewStatuses.IsValid(impView.Status))
                {
                    matchedView.Status = impView.Status;
                }
                var viewOwnerId = ResolveWorkspaceOwnerForImport(pv.OwnerRaw, isSupported: true, workspaceUsers);
                if (viewOwnerId.HasValue)
                {
                    matchedView.OwnerUserId = viewOwnerId.Value;
                }
                matchedView.UpdatedAt = now;
                matchedView.UpdatedByUserId = currentUserId;

                var oldNodes = matchedView.Nodes.ToList();
                var oldNodesById = oldNodes.ToDictionary(n => n.Id);
                var oldEdges = matchedView.Edges.ToList();
                var oldEdgesById = oldEdges.ToDictionary(e => e.Id);

                edgesToDelete.AddRange(oldEdges);
                nodesToDelete.AddRange(oldNodes);

                var claimedOldNodeIds = new HashSet<Guid>();
                var nodeIdMap = new Dictionary<Guid, Guid>(impView.Nodes.Count);
                foreach (var n in impView.Nodes)
                {
                    if (oldNodesById.ContainsKey(n.Id) && claimedOldNodeIds.Add(n.Id))
                    {
                        nodeIdMap[n.Id] = n.Id;
                    }
                }
                foreach (var n in impView.Nodes)
                {
                    if (nodeIdMap.ContainsKey(n.Id)) continue;
                    var resolvedElId = resolvedElementByParsedId[n.ElementId].Id;
                    var reusableOldNode = oldNodes.FirstOrDefault(on =>
                        on.ElementId == resolvedElId && claimedOldNodeIds.Add(on.Id));
                    nodeIdMap[n.Id] = reusableOldNode?.Id ?? Guid.NewGuid();
                }

                var orderedNodes = ModelImportValidationHelper.OrderViewNodesTopologically(impView.Nodes);
                foreach (var n in orderedNodes)
                {
                    newViewNodes.Add(new ViewNode
                    {
                        Id = nodeIdMap[n.Id],
                        ViewId = matchedView.Id,
                        ElementId = resolvedElementByParsedId[n.ElementId].Id,
                        ParentNodeId = n.ParentNodeId.HasValue ? nodeIdMap[n.ParentNodeId.Value] : null,
                        X = n.X,
                        Y = n.Y,
                        Width = n.Width,
                        Height = n.Height
                    });
                    nodesImported++;
                }

                var edgeIdMap = impView.Edges.ToDictionary(edge => edge.Id,
                    edge => oldEdgesById.ContainsKey(edge.Id) ? edge.Id : Guid.NewGuid());
                foreach (var e in impView.Edges)
                {
                    if (!resolvedRelationshipByParsedId.TryGetValue(e.RelationshipId, out var mappedRelationship))
                    {
                        skippedEdges++;
                        continue;
                    }
                    var mappedRelId = mappedRelationship.Id;
                    var mappedSrcNodeId = e.SourceNodeId is { } sourceNode ? nodeIdMap[sourceNode] : (Guid?)null;
                    var mappedTgtNodeId = e.TargetNodeId is { } targetNode ? nodeIdMap[targetNode] : (Guid?)null;
                    var mappedSrcEdgeId = e.SourceEdgeId is { } sourceEdge ? edgeIdMap[sourceEdge] : (Guid?)null;
                    var mappedTgtEdgeId = e.TargetEdgeId is { } targetEdge ? edgeIdMap[targetEdge] : (Guid?)null;
                    var waypointsJson = DtoMapper.SerializeWaypoints(e.Waypoints);

                    // Preserve SourceHandle/TargetHandle when endpoints & bendpoints are unchanged
                    string? srcHandle = e.SourceHandle;
                    string? tgtHandle = e.TargetHandle;
                    if (!oldEdgesById.TryGetValue(e.Id, out var matchedOldEdge))
                    {
                        matchedOldEdge = oldEdges.FirstOrDefault(oe =>
                            oe.RelationshipId == mappedRelId &&
                            oe.SourceNodeId == mappedSrcNodeId &&
                            oe.TargetNodeId == mappedTgtNodeId &&
                            oe.SourceEdgeId == mappedSrcEdgeId && oe.TargetEdgeId == mappedTgtEdgeId);
                    }

                    if (matchedOldEdge is not null &&
                        matchedOldEdge.SourceNodeId == mappedSrcNodeId &&
                        matchedOldEdge.TargetNodeId == mappedTgtNodeId &&
                        matchedOldEdge.SourceEdgeId == mappedSrcEdgeId && matchedOldEdge.TargetEdgeId == mappedTgtEdgeId &&
                        string.Equals(matchedOldEdge.WaypointsJson, waypointsJson, StringComparison.Ordinal))
                    {
                        srcHandle = matchedOldEdge.SourceHandle;
                        tgtHandle = matchedOldEdge.TargetHandle;
                    }

                    newViewEdges.Add(new ViewEdge
                    {
                        Id = edgeIdMap[e.Id],
                        ViewId = matchedView.Id,
                        RelationshipId = mappedRelId,
                        SourceNodeId = mappedSrcNodeId,
                        TargetNodeId = mappedTgtNodeId,
                        SourceEdgeId = mappedSrcEdgeId,
                        TargetEdgeId = mappedTgtEdgeId,
                        SourceHandle = srcHandle,
                        TargetHandle = tgtHandle,
                        WaypointsJson = waypointsJson
                    });
                    edgesImported++;
                }

                viewsUpdated++;
                continue;
            }

            // Create new View (conflictPolicy=keep, no match, or VIEW_LOCKED_COPIED)
            var uniqueViewName = MakeUniqueViewName(impView.Name, existingViewNames);
            existingViewNames.Add(uniqueViewName);

            var newViewId = (collidingViewIds.Contains(impView.Id) || existingViewById.ContainsKey(impView.Id))
                ? Guid.NewGuid()
                : impView.Id;
            var shortCode = await ViewShortCodeGenerator.GenerateUniqueAsync(_db, reservedShortCodes, ct);
            var nextViewSort = existingViews
                .Where(v => v.PackageId == targetPkgId)
                .Select(v => (int?)v.SortOrder)
                .Max() ?? -1;

            var resolvedViewOwner = ResolveWorkspaceOwnerForImport(pv.OwnerRaw, isSupported: true, workspaceUsers);
            var viewStatus = !string.IsNullOrWhiteSpace(impView.Status) && ViewStatuses.IsValid(impView.Status)
                ? impView.Status
                : ViewStatuses.Draft;

            var createdView = new DiagramView
            {
                Id = newViewId,
                ProjectId = projectId,
                PackageId = targetPkgId,
                ShortCode = shortCode,
                Name = uniqueViewName,
                ViewType = impView.ViewType,
                ViewpointId = impView.ViewpointId,
                Description = impView.Description ?? string.Empty,
                Status = viewStatus,
                IsLocked = false,
                OwnerUserId = resolvedViewOwner,
                UpdatedByUserId = currentUserId,
                UpdatedAt = now,
                SortOrder = nextViewSort + 1
            };
            newViews.Add(createdView);
            existingViews.Add(createdView);
            existingViewById[newViewId] = createdView;

            var newNodeIdMap = new Dictionary<Guid, Guid>(impView.Nodes.Count);
            foreach (var n in impView.Nodes)
            {
                newNodeIdMap[n.Id] = Guid.NewGuid();
            }

            var orderedNewNodes = ModelImportValidationHelper.OrderViewNodesTopologically(impView.Nodes);
            foreach (var n in orderedNewNodes)
            {
                newViewNodes.Add(new ViewNode
                {
                    Id = newNodeIdMap[n.Id],
                    ViewId = newViewId,
                    ElementId = resolvedElementByParsedId[n.ElementId].Id,
                    ParentNodeId = n.ParentNodeId.HasValue ? newNodeIdMap[n.ParentNodeId.Value] : null,
                    X = n.X,
                    Y = n.Y,
                    Width = n.Width,
                    Height = n.Height
                });
                nodesImported++;
            }

            var newEdgeIdMap = impView.Edges.ToDictionary(edge => edge.Id, _ => Guid.NewGuid());
            foreach (var e in impView.Edges)
            {
                if (!resolvedRelationshipByParsedId.TryGetValue(e.RelationshipId, out var mappedRelationship))
                {
                    skippedEdges++;
                    continue;
                }
                newViewEdges.Add(new ViewEdge
                {
                    Id = newEdgeIdMap[e.Id],
                    ViewId = newViewId,
                    RelationshipId = mappedRelationship.Id,
                    SourceNodeId = e.SourceNodeId is { } sourceNode ? newNodeIdMap[sourceNode] : null,
                    TargetNodeId = e.TargetNodeId is { } targetNode ? newNodeIdMap[targetNode] : null,
                    SourceEdgeId = e.SourceEdgeId is { } sourceEdge ? newEdgeIdMap[sourceEdge] : null,
                    TargetEdgeId = e.TargetEdgeId is { } targetEdge ? newEdgeIdMap[targetEdge] : null,
                    SourceHandle = e.SourceHandle,
                    TargetHandle = e.TargetHandle,
                    WaypointsJson = DtoMapper.SerializeWaypoints(e.Waypoints)
                });
                edgesImported++;
            }
        }

        if (dryRun)
        {
            return ArchiMateImportOutcome.Ok(new ArchiMateImportResultDto(
                ModelRootsImported: newRoots.Count,
                PackagesImported: newPackages.Count,
                ElementsImported: newElements.Count,
                RelationshipsImported: newRelationships.Count,
                ViewsImported: newViews.Count,
                NodesImported: nodesImported,
                EdgesImported: edgesImported,
                PackagesReused: packagesReused,
                ElementsMatched: elementsMatched,
                ElementsUpdated: elementsUpdated,
                RelationshipsMatched: relationshipsMatched,
                ViewsUpdated: viewsUpdated,
                SkippedElements: doc.SkippedElements,
                SkippedRelationships: skippedRelationships,
                SkippedViews: skippedViews,
                SkippedNodes: doc.SkippedNodes,
                SkippedEdges: skippedEdges,
                DryRun: true,
                Warnings: warnings));
        }

        try
        {
            if (newRoots.Count > 0)
            {
                _db.ModelRoots.AddRange(newRoots);
                await _db.SaveChangesAsync(ct);
            }

            if (newPackages.Count > 0)
            {
                _db.Packages.AddRange(newPackages);
                await _db.SaveChangesAsync(ct);
            }

            if (newElements.Count > 0)
            {
                _db.ModelElements.AddRange(newElements);
            }
            if (newTags.Count > 0)
            {
                _db.ElementTags.AddRange(newTags);
            }
            await _db.SaveChangesAsync(ct);

            if (newRelationships.Count > 0)
            {
                _db.ModelRelationships.AddRange(newRelationships);
                await _db.SaveChangesAsync(ct);
            }

            if (edgesToDelete.Count > 0)
            {
                _db.ViewEdges.RemoveRange(edgesToDelete);
                await _db.SaveChangesAsync(ct);
            }

            if (nodesToDelete.Count > 0)
            {
                if (nodesToDelete.Any(n => n.ParentNodeId.HasValue))
                {
                    foreach (var n in nodesToDelete)
                    {
                        n.ParentNodeId = null;
                    }
                    await _db.SaveChangesAsync(ct);
                }
                _db.ViewNodes.RemoveRange(nodesToDelete);
                await _db.SaveChangesAsync(ct);
            }

            if (newViews.Count > 0)
            {
                _db.DiagramViews.AddRange(newViews);
                await _db.SaveChangesAsync(ct);
            }

            if (newViewNodes.Count > 0)
            {
                _db.ViewNodes.AddRange(newViewNodes);
                await _db.SaveChangesAsync(ct);
            }

            if (newViewEdges.Count > 0)
            {
                _db.ViewEdges.AddRange(newViewEdges);
                await _db.SaveChangesAsync(ct);
            }

            if (needDefaultPortfolioConfig && !await _db.PortfolioConfigs.AnyAsync(c => c.ProjectId == projectId, ct))
            {
                _db.PortfolioConfigs.Add(PortfolioService.CreateDefaultConfig(projectId, now));
                await _db.SaveChangesAsync(ct);
            }

            if (newAppAssessments.Count > 0)
            {
                _db.ApplicationAssessments.AddRange(newAppAssessments);
            }

            if (newCapAssessments.Count > 0)
            {
                _db.CapabilityAssessments.AddRange(newCapAssessments);
            }

            await _db.SaveChangesAsync(ct);
            await tx!.CommitAsync(ct);
        }
        catch (DbUpdateException ex)
        {
            await tx!.RollbackAsync(ct);
            return ArchiMateImportOutcome.Fail(
                StatusCodes.Status400BadRequest,
                "Speichern der Merge-Änderungen ist fehlgeschlagen; der Import wurde vollständig zurückgerollt.",
                [new ImportErrorDto("$", null, ex.InnerException?.Message ?? ex.Message)]);
        }

        var notifyResult = new ImportResultDto(
            ModelRootsImported: newRoots.Count,
            PackagesImported: newPackages.Count,
            ElementsImported: newElements.Count,
            RelationshipsImported: newRelationships.Count,
            ViewsImported: newViews.Count + viewsUpdated,
            NodesImported: nodesImported,
            EdgesImported: edgesImported,
            Warnings: warnings.Select(w => w.Message).ToList());
        await _notifier.ProjectImportedAsync(projectId, notifyResult, ct);

        return ArchiMateImportOutcome.Ok(new ArchiMateImportResultDto(
            ModelRootsImported: newRoots.Count,
            PackagesImported: newPackages.Count,
            ElementsImported: newElements.Count,
            RelationshipsImported: newRelationships.Count,
            ViewsImported: newViews.Count,
            NodesImported: nodesImported,
            EdgesImported: edgesImported,
            PackagesReused: packagesReused,
            ElementsMatched: elementsMatched,
            ElementsUpdated: elementsUpdated,
            RelationshipsMatched: relationshipsMatched,
            ViewsUpdated: viewsUpdated,
            SkippedElements: doc.SkippedElements,
            SkippedRelationships: skippedRelationships,
            SkippedViews: skippedViews,
            SkippedNodes: doc.SkippedNodes,
            SkippedEdges: skippedEdges,
            DryRun: false,
            Warnings: warnings));
    }

    // -----------------------------------------------------------------------
    // XML Parsing & Security Validation
    // -----------------------------------------------------------------------

    private ParseOutcome ParseXmlDocument(string rawXml, bool strict)
    {
        if (string.IsNullOrWhiteSpace(rawXml))
        {
            return ParseOutcome.Fail(
                "Die XML-Datei ist leer.",
                [new ImportErrorDto("$", null, "Der XML-Inhalt darf nicht leer sein.")]);
        }

        XDocument xDoc;
        try
        {
            var readerSettings = new XmlReaderSettings
            {
                DtdProcessing = DtdProcessing.Prohibit,
                XmlResolver = null,
                MaxCharactersInDocument = 50_000_000,
                IgnoreComments = true,
                IgnoreProcessingInstructions = true
            };
            using var stringReader = new StringReader(rawXml);
            using var xmlReader = XmlReader.Create(stringReader, readerSettings);
            xDoc = XDocument.Load(xmlReader, LoadOptions.SetLineInfo);
        }
        catch (XmlException ex)
        {
            var location = $"Zeile {ex.LineNumber}, Spalte {ex.LinePosition}";
            var isDtd = ex.Message.Contains("DTD", StringComparison.OrdinalIgnoreCase);
            var msg = isDtd
                ? $"DTD-Deklarationen (XXE) sind aus Sicherheitsgründen nicht erlaubt ({location})."
                : $"Ungültige XML-Syntax ({location}): {ex.Message}";
            return ParseOutcome.Fail(
                msg,
                [new ImportErrorDto($"line:{ex.LineNumber},col:{ex.LinePosition}", null, msg)]);
        }

        var root = xDoc.Root;
        if (root is null)
        {
            return ParseOutcome.Fail(
                "Das XML-Dokument enthält kein Stammelement.",
                [new ImportErrorDto("/", null, "Erwartet wird ein <model>-Stammelement.")]);
        }

        if (string.Equals(root.Name.NamespaceName, ArchiMate21Namespace, StringComparison.Ordinal))
        {
            const string msg21 =
                "Das veraltete ArchiMate-2.1-Format (Namespace „http://www.opengroup.org/xsd/archimate“) wird nicht unterstützt. Bitte verwende das ArchiMate Open Exchange Format (3.x).";
            return ParseOutcome.Fail(msg21, [new ImportErrorDto("/model", null, msg21)]);
        }

        if (root.Name != ArchiNs + "model")
        {
            var msgRoot =
                $"Ungültiges XML-Stammelement „{root.Name.LocalName}“ im Namespace „{root.Name.NamespaceName}“. Erwartet wird <model> im Namespace „{ArchiMate3Namespace}“.";
            return ParseOutcome.Fail(msgRoot, [new ImportErrorDto("/", null, msgRoot)]);
        }

        var warnings = new List<ImportWarningDto>();
        var modelName = SelectPreferredText(root, ArchiNs + "name")?.Trim();
        if (string.IsNullOrWhiteSpace(modelName))
        {
            modelName = "ArchiMate-Modell";
        }
        if (modelName.Length > 200) modelName = modelName[..200];

        var modelDoc = SelectPreferredText(root, ArchiNs + "documentation")?.Trim() ?? string.Empty;

        // Property Definitions
        var propDefs = new Dictionary<string, PropertyDefInfo>(StringComparer.Ordinal);
        var xPropDefs = root.Element(ArchiNs + "propertyDefinitions");
        if (xPropDefs is not null)
        {
            foreach (var xDef in xPropDefs.Elements(ArchiNs + "propertyDefinition"))
            {
                var defId = xDef.Attribute("identifier")?.Value?.Trim();
                if (string.IsNullOrEmpty(defId)) continue;
                var defName = SelectPreferredText(xDef, ArchiNs + "name")?.Trim() ?? defId;
                var defType = xDef.Attribute("type")?.Value?.Trim() ?? "string";
                propDefs[defId] = new PropertyDefInfo(defId, defName, defType);
            }
        }

        // Elements
        var elements = new List<ParsedElement>();
        var elementsByXmlId = new Dictionary<string, ParsedElement>(StringComparer.Ordinal);
        var skippedElementXmlIds = new HashSet<string>(StringComparer.Ordinal);
        var skippedElements = 0;

        var xElementsContainer = root.Element(ArchiNs + "elements");
        if (xElementsContainer is not null)
        {
            var elIdx = 0;
            foreach (var xEl in xElementsContainer.Elements(ArchiNs + "element"))
            {
                elIdx++;
                var xpath = $"/model/elements/element[{elIdx}]";
                var xmlId = xEl.Attribute("identifier")?.Value?.Trim();
                if (string.IsNullOrEmpty(xmlId))
                {
                    skippedElements++;
                    warnings.Add(new ImportWarningDto("MISSING_ELEMENT_IDENTIFIER", xpath, null,
                        "Ein <element>-Eintrag ohne „identifier“-Attribut wurde übersprungen."));
                    continue;
                }

                var rawType = StripTypePrefix(xEl.Attribute(XsiNs + "type")?.Value);
                if (string.IsNullOrEmpty(rawType) || !XmlElementTypeMap.TryGetValue(rawType, out var elementType))
                {
                    skippedElements++;
                    skippedElementXmlIds.Add(xmlId);
                    warnings.Add(new ImportWarningDto("UNKNOWN_ELEMENT_TYPE_SKIPPED", xpath, xmlId,
                        $"Element „{xmlId}“ mit unbekanntem Typ „{rawType}“ wurde übersprungen."));
                    continue;
                }

                var elGuid = ResolveId(xmlId, "element", "el-", out var hasUrbanistGuid);
                var rawTitle = SelectPreferredText(xEl, ArchiNs + "name")?.Trim();
                var hasExplicitName = !string.IsNullOrWhiteSpace(rawTitle);
                if (!hasExplicitName && ElementTypes.IsJunction(elementType))
                {
                    rawTitle = string.Empty;
                }
                else if (!hasExplicitName)
                {
                    rawTitle = "Unbenannt";
                    warnings.Add(new ImportWarningDto("MISSING_ELEMENT_NAME", xpath, xmlId,
                        $"Element „{xmlId}“ ({rawType}) hat keinen Namen; Fallback „Unbenannt“ wurde verwendet."));
                }
                if (rawTitle!.Length > 300)
                {
                    rawTitle = rawTitle[..300];
                }

                var documentation = SelectPreferredText(xEl, ArchiNs + "documentation")?.Trim() ?? string.Empty;
                var props = ReadProperties(xEl, propDefs, xpath, xmlId, warnings);

                var parsedEl = BuildParsedElement(
                    elGuid,
                    hasUrbanistGuid,
                    xmlId,
                    xpath,
                    elementType,
                    rawTitle,
                    hasExplicitName,
                    documentation,
                    props,
                    warnings);

                if (elementsByXmlId.TryAdd(xmlId, parsedEl))
                {
                    elements.Add(parsedEl);
                }
                else
                {
                    skippedElements++;
                    warnings.Add(new ImportWarningDto("DUPLICATE_ELEMENT_ID", xpath, xmlId,
                        $"Doppelte Element-ID „{xmlId}“ im XML wurde übersprungen."));
                }
            }
        }

        if (elements.Count == 0)
        {
            const string msgNoEl = "Die ArchiMate-XML-Datei enthält keine gültigen ArchiMate-Elemente.";
            return ParseOutcome.Fail(msgNoEl, [new ImportErrorDto("/model/elements", null, msgNoEl)]);
        }

        // Relationships
        var relationships = new List<ParsedRelationship>();
        var relationshipsByXmlId = new Dictionary<string, ParsedRelationship>(StringComparer.Ordinal);
        var skippedRelXmlIds = new HashSet<string>(StringComparer.Ordinal);
        var skippedRelationships = 0;

        var xRelsContainer = root.Element(ArchiNs + "relationships");
        if (xRelsContainer is not null)
        {
            var rawRelXmlIds = xRelsContainer.Elements(ArchiNs + "relationship")
                .Select(r => r.Attribute("identifier")?.Value?.Trim())
                .Where(id => !string.IsNullOrEmpty(id))
                .Cast<string>()
                .ToHashSet(StringComparer.Ordinal);

            foreach (var (xRel, relIdx) in OrderXmlEndpoints(xRelsContainer.Elements(ArchiNs + "relationship")))
            {
                var xpath = $"/model/relationships/relationship[{relIdx}]";
                var xmlId = xRel.Attribute("identifier")?.Value?.Trim();
                if (string.IsNullOrEmpty(xmlId))
                {
                    skippedRelationships++;
                    warnings.Add(new ImportWarningDto("MISSING_RELATIONSHIP_IDENTIFIER", xpath, null,
                        "Eine <relationship> ohne „identifier“-Attribut wurde übersprungen."));
                    continue;
                }

                var rawType = StripTypePrefix(xRel.Attribute(XsiNs + "type")?.Value);
                if (rawType.EndsWith("Relationship", StringComparison.Ordinal) && rawType.Length > "Relationship".Length)
                {
                    rawType = rawType[..^"Relationship".Length];
                }

                if (string.IsNullOrEmpty(rawType) || !XmlRelationshipTypeMap.TryGetValue(rawType, out var relType))
                {
                    skippedRelationships++;
                    skippedRelXmlIds.Add(xmlId);
                    warnings.Add(new ImportWarningDto("UNKNOWN_RELATIONSHIP_TYPE_SKIPPED", xpath, xmlId,
                        $"Beziehung „{xmlId}“ mit unbekanntem Typ „{rawType}“ wurde übersprungen."));
                    continue;
                }

                var srcRef = xRel.Attribute("source")?.Value?.Trim();
                var tgtRef = xRel.Attribute("target")?.Value?.Trim();
                if (string.IsNullOrEmpty(srcRef) || string.IsNullOrEmpty(tgtRef))
                {
                    skippedRelationships++;
                    skippedRelXmlIds.Add(xmlId);
                    warnings.Add(new ImportWarningDto("RELATIONSHIP_MISSING_ENDPOINT", xpath, xmlId,
                        $"Beziehung „{xmlId}“ ({relType}) hat keinen vollständigen Quell-/Zielverweis und wurde übersprungen."));
                    continue;
                }

                elementsByXmlId.TryGetValue(srcRef, out var srcEl);
                elementsByXmlId.TryGetValue(tgtRef, out var tgtEl);
                relationshipsByXmlId.TryGetValue(srcRef, out var srcRel);
                relationshipsByXmlId.TryGetValue(tgtRef, out var tgtRel);
                if ((srcEl is null && srcRel is null) || (tgtEl is null && tgtRel is null))
                {
                    skippedRelationships++;
                    skippedRelXmlIds.Add(xmlId);

                    var pointsToRelationship = rawRelXmlIds.Contains(srcRef) || rawRelXmlIds.Contains(tgtRef);
                    var pointsToSkippedElement = skippedElementXmlIds.Contains(srcRef) || skippedElementXmlIds.Contains(tgtRef);
                    var code = pointsToRelationship ? "RELATIONSHIP_TO_RELATIONSHIP_SKIPPED"
                        : pointsToSkippedElement ? "RELATIONSHIP_SKIPPED_ENDPOINT" : "RELATIONSHIP_MISSING_ENDPOINT";
                    var detail = $"Beziehung „{xmlId}“ ({relType}) verweist auf einen fehlenden oder ungültigen Endpunkt („{srcRef}“ → „{tgtRef}“).";
                    if (strict && pointsToRelationship)
                        return ParseOutcome.Fail("Strenge Beziehungsprüfung fehlgeschlagen.", [new ImportErrorDto(xpath, xmlId, detail)]);

                    warnings.Add(new ImportWarningDto(code, xpath, xmlId, detail));
                    continue;
                }

                var relName = SelectPreferredText(xRel, ArchiNs + "name")?.Trim() ?? string.Empty;
                if (relName.Length > 200) relName = relName[..200];
                var relDoc = SelectPreferredText(xRel, ArchiNs + "documentation")?.Trim() ?? string.Empty;

                string? accessType = null;
                if (relType == RelationshipTypes.Access)
                {
                    var rawAccess = xRel.Attribute("accessType")?.Value?.Trim();
                    if (!string.IsNullOrEmpty(rawAccess))
                    {
                        accessType = AccessTypes.Allowed.FirstOrDefault(a =>
                            string.Equals(a, rawAccess, StringComparison.OrdinalIgnoreCase));
                        if (accessType is null)
                        {
                            warnings.Add(new ImportWarningDto("INVALID_PROPERTY_VALUE", xpath, xmlId,
                                $"Beziehung „{xmlId}“: Ungültiger accessType „{rawAccess}“, auf „Access“ zurückgesetzt."));
                            accessType = AccessTypes.Access;
                        }
                    }
                    else
                    {
                        accessType = AccessTypes.Access;
                    }
                }

                string? influenceModifier = null;
                if (relType == RelationshipTypes.Influence)
                {
                    var rawMod = xRel.Attribute("modifier")?.Value?.Trim();
                    if (!string.IsNullOrEmpty(rawMod))
                    {
                        if (rawMod.Length > 20)
                        {
                            rawMod = rawMod[..20];
                            warnings.Add(new ImportWarningDto("INVALID_PROPERTY_VALUE", xpath, xmlId,
                                $"Beziehung „{xmlId}“: Influence-Modifier wurde auf 20 Zeichen gekürzt."));
                        }
                        influenceModifier = rawMod;
                    }
                }

                bool? isDirected = null;
                if (relType == RelationshipTypes.Association)
                {
                    var rawDirected = xRel.Attribute("isDirected")?.Value?.Trim();
                    if (!string.IsNullOrEmpty(rawDirected))
                    {
                        if (TryParseXmlBool(rawDirected, out var parsedDir))
                        {
                            isDirected = parsedDir;
                        }
                        else
                        {
                            warnings.Add(new ImportWarningDto("INVALID_PROPERTY_VALUE", xpath, xmlId,
                                $"Beziehung „{xmlId}“: Ungültiger isDirected-Wert „{rawDirected}“ ignoriert."));
                        }
                    }
                }

                var relProps = ReadProperties(xRel, propDefs, xpath, xmlId, warnings);
                string? relStereotype = null;
                string? crudFlags = null;
                bool? isSystemOfRecord = null;
                var exchangedObjectXmlRefs = new List<string>();
                var seenExchangedRefs = new HashSet<string>(StringComparer.Ordinal);
                foreach (var prop in relProps)
                {
                    if (string.Equals(prop.Name, "urbanist:stereotype", StringComparison.OrdinalIgnoreCase))
                    {
                        relStereotype = prop.Value.Length > 100 ? prop.Value[..100] : prop.Value;
                    }
                    else if (string.Equals(prop.Name, "urbanist:crudFlags", StringComparison.OrdinalIgnoreCase) &&
                             relType == RelationshipTypes.Access)
                    {
                        var normCrud = CrudFlags.Normalize(prop.Value);
                        if (normCrud is not null)
                        {
                            crudFlags = normCrud.Length > 0 ? normCrud : null;
                        }
                        else
                        {
                            warnings.Add(new ImportWarningDto("INVALID_PROPERTY_VALUE", xpath, xmlId,
                                $"Beziehung „{xmlId}“: Ungültige CRUD-Flags „{prop.Value}“ ignoriert."));
                        }
                    }
                    else if (string.Equals(prop.Name, "urbanist:isSystemOfRecord", StringComparison.OrdinalIgnoreCase) &&
                             relType == RelationshipTypes.Access)
                    {
                        if (TryParseXmlBool(prop.Value, out var sorVal))
                        {
                            isSystemOfRecord = sorVal;
                        }
                    }
                    else if (string.Equals(prop.Name, "urbanist:exchangedObjects", StringComparison.OrdinalIgnoreCase))
                    {
                        if (relType == RelationshipTypes.Flow)
                        {
                            foreach (var rawRef in prop.Value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                            {
                                if (seenExchangedRefs.Add(rawRef))
                                {
                                    exchangedObjectXmlRefs.Add(rawRef);
                                }
                            }
                        }
                        else
                        {
                            warnings.Add(new ImportWarningDto("INVALID_PROPERTY_VALUE", xpath, xmlId,
                                $"Beziehung „{xmlId}“: Eigenschaft „urbanist:exchangedObjects“ ist nur für Flow-Beziehungen zulässig und wurde ignoriert."));
                        }
                    }
                }

                // Matrix & Self-loop validation (D1)
                var isSelfLoop = srcEl is not null && srcEl.Id == tgtEl?.Id;
                var matrixValid = ArchiMateRelationshipEndpointRules.ValidateRelationship(
                    srcEl is null ? RelationshipEndpointType.ForRelationship(true) : RelationshipEndpointType.ForElement(srcEl.ElementType),
                    tgtEl is null ? RelationshipEndpointType.ForRelationship(true) : RelationshipEndpointType.ForElement(tgtEl.ElementType),
                    relType,
                    accessType,
                    influenceModifier,
                    isDirected,
                    out var relError,
                    out _,
                    stereotype: relStereotype,
                    crudFlags: crudFlags,
                    isSystemOfRecord: isSystemOfRecord);

                if (isSelfLoop || !matrixValid)
                {
                    var violationMessage = isSelfLoop
                        ? $"Beziehung „{xmlId}“ ({relType}) ist ein Self-Loop auf „{srcEl?.Title}“."
                        : $"Beziehung „{xmlId}“ ({relType}) zwischen „{srcEl?.Title ?? srcRef}“ und „{tgtEl?.Title ?? tgtRef}“ verstösst gegen die ArchiMate-Beziehungsmatrix: {relError}";

                    if (strict)
                    {
                        return ParseOutcome.Fail(
                            "Strenge Beziehungsprüfung fehlgeschlagen.",
                            [new ImportErrorDto(xpath, xmlId, violationMessage)]);
                    }

                    skippedRelationships++;
                    skippedRelXmlIds.Add(xmlId);
                    warnings.Add(new ImportWarningDto(
                        Code: isSelfLoop ? "SELF_LOOP_SKIPPED" : "MATRIX_VIOLATION_SKIPPED",
                        XPath: xpath,
                        ExternalId: xmlId,
                        Message: $"{violationMessage} (übersprungen)."));
                    continue;
                }

                var relGuid = ResolveId(xmlId, "relationship", "rel-", out var relHasUrbanistGuid);
                var parsedRel = new ParsedRelationship(
                    Id: relGuid,
                    HasUrbanistGuid: relHasUrbanistGuid,
                    XmlId: xmlId,
                    XPath: xpath,
                    SourceElementId: srcEl?.Id,
                    TargetElementId: tgtEl?.Id,
                    SourceRelationshipId: srcEl is null ? srcRel?.Id : null,
                    TargetRelationshipId: tgtEl is null ? tgtRel?.Id : null,
                    RelationshipType: relType,
                    Name: relName,
                    Description: relDoc,
                    AccessType: accessType,
                    InfluenceModifier: influenceModifier,
                    IsDirected: isDirected,
                    Stereotype: relStereotype,
                    CrudFlags: crudFlags,
                    IsSystemOfRecord: isSystemOfRecord,
                    ExchangedObjectXmlRefs: exchangedObjectXmlRefs);

                if (relationshipsByXmlId.TryAdd(xmlId, parsedRel))
                {
                    relationships.Add(parsedRel);
                }
            }
        }

        var parsedElementTypes = elements.GroupBy(element => element.Id)
            .ToDictionary(group => group.Key, group => group.First().ElementType);
        while (true)
        {
            var junctionRules = ArchiMateJunctionRules.Validate(parsedElementTypes, relationships.Where(rel => rel.SourceElementId.HasValue && rel.TargetElementId.HasValue).Select(rel =>
                new JunctionGraphRelationship(rel.Id, rel.SourceElementId!.Value, rel.TargetElementId!.Value, rel.RelationshipType)));
            if (junctionRules.Errors.Count == 0)
            {
                foreach (var element in elements.Where(element => junctionRules.IncompleteJunctionIds.Contains(element.Id)))
                {
                    warnings.Add(new ImportWarningDto("JUNCTION_INCOMPLETE", element.XPath, element.XmlId,
                        "Der Konnektor braucht mindestens eine eingehende und eine ausgehende Beziehung desselben Typs."));
                }
                break;
            }

            var violationsByRelationship = junctionRules.Errors.SelectMany(error =>
                error.RelationshipIds.Select(id => (Id: id, error.Message))).ToLookup(item => item.Id, item => item.Message);
            var invalidRelationships = relationships.Where(rel => violationsByRelationship.Contains(rel.Id)).ToList();
            if (strict)
            {
                return ParseOutcome.Fail("Strenge Beziehungsprüfung fehlgeschlagen.", invalidRelationships.Select(rel =>
                    new ImportErrorDto(rel.XPath, rel.XmlId, violationsByRelationship[rel.Id].First())).ToList());
            }

            foreach (var rel in invalidRelationships)
            {
                relationshipsByXmlId.Remove(rel.XmlId);
                skippedRelXmlIds.Add(rel.XmlId);
                skippedRelationships++;
                warnings.Add(new ImportWarningDto("JUNCTION_RULE_VIOLATION_SKIPPED", rel.XPath, rel.XmlId,
                    violationsByRelationship[rel.Id].First()));
            }
            relationships.RemoveAll(rel => violationsByRelationship.Contains(rel.Id));
        }

        var retainedRelationshipIds = new HashSet<Guid>();
        relationships.RemoveAll(relationship =>
        {
            var dependency = relationship.SourceRelationshipId ?? relationship.TargetRelationshipId;
            if (dependency is null || retainedRelationshipIds.Contains(dependency.Value))
            {
                retainedRelationshipIds.Add(relationship.Id);
                return false;
            }

            relationshipsByXmlId.Remove(relationship.XmlId);
            skippedRelXmlIds.Add(relationship.XmlId);
            skippedRelationships++;
            warnings.Add(new ImportWarningDto("RELATIONSHIP_TO_RELATIONSHIP_SKIPPED", relationship.XPath,
                relationship.XmlId, "Die referenzierte Beziehung wurde übersprungen."));
            return true;
        });

        // Views
        var views = new List<ParsedView>();
        var viewsByXmlId = new Dictionary<string, ParsedView>(StringComparer.Ordinal);
        var skippedViews = 0;
        var skippedNodes = 0;
        var skippedEdges = 0;

        var xDiagrams = root.Element(ArchiNs + "views")?.Element(ArchiNs + "diagrams");
        if (xDiagrams is not null)
        {
            var viewIdx = 0;
            foreach (var xView in xDiagrams.Elements(ArchiNs + "view"))
            {
                viewIdx++;
                var xpath = $"/model/views/diagrams/view[{viewIdx}]";
                var xmlId = xView.Attribute("identifier")?.Value?.Trim();
                if (string.IsNullOrEmpty(xmlId))
                {
                    skippedViews++;
                    warnings.Add(new ImportWarningDto("MISSING_VIEW_IDENTIFIER", xpath, null,
                        "Eine <view> ohne „identifier“-Attribut wurde übersprungen."));
                    continue;
                }

                var viewXsiType = StripTypePrefix(xView.Attribute(XsiNs + "type")?.Value);
                if (!string.IsNullOrEmpty(viewXsiType) && !string.Equals(viewXsiType, "Diagram", StringComparison.Ordinal))
                {
                    skippedViews++;
                    warnings.Add(new ImportWarningDto("UNKNOWN_VIEW_TYPE_SKIPPED", xpath, xmlId,
                        $"View „{xmlId}“ mit nicht unterstütztem xsi:type „{viewXsiType}“ wurde übersprungen."));
                    continue;
                }

                var rawViewName = SelectPreferredText(xView, ArchiNs + "name")?.Trim();
                var hasExplicitViewName = !string.IsNullOrWhiteSpace(rawViewName);
                if (!hasExplicitViewName)
                {
                    rawViewName = "Importierte View";
                    warnings.Add(new ImportWarningDto("MISSING_VIEW_NAME", xpath, xmlId,
                        $"View „{xmlId}“ hat keinen Namen; Fallback „Importierte View“ wurde verwendet."));
                }
                if (rawViewName!.Length > 200) rawViewName = rawViewName[..200];

                var viewDoc = SelectPreferredText(xView, ArchiNs + "documentation")?.Trim() ?? string.Empty;
                var rawViewpoint = xView.Attribute("viewpoint")?.Value;
                var viewType = MapViewpoint(rawViewpoint, xpath, xmlId, warnings);

                var viewProps = ReadProperties(xView, propDefs, xpath, xmlId, warnings);
                string? viewStatus = null;
                string? viewOwnerRaw = null;
                string? viewWorkspaceProp = null;
                string? viewpointProperty = null;

                foreach (var prop in viewProps)
                {
                    if (string.Equals(prop.Name, "urbanist:status", StringComparison.OrdinalIgnoreCase))
                    {
                        var matchedStatus = ViewStatuses.Allowed.FirstOrDefault(s =>
                            string.Equals(s, prop.Value, StringComparison.OrdinalIgnoreCase));
                        if (matchedStatus is not null)
                        {
                            viewStatus = matchedStatus;
                        }
                        else
                        {
                            warnings.Add(new ImportWarningDto("INVALID_PROPERTY_VALUE", xpath, xmlId,
                                $"View „{rawViewName}“: Ungültiger Status „{prop.Value}“, auf „Draft“ zurückgesetzt."));
                        }
                    }
                    else if (string.Equals(prop.Name, "urbanist:owner", StringComparison.OrdinalIgnoreCase))
                    {
                        viewOwnerRaw = prop.Value;
                    }
                    else if (string.Equals(prop.Name, "urbanist:viewpointId", StringComparison.OrdinalIgnoreCase))
                    {
                        viewpointProperty = prop.Value;
                    }
                    else if (string.Equals(prop.Name, "urbanist:diagramType", StringComparison.OrdinalIgnoreCase) &&
                             ViewTypes.IsArchiMate(prop.Value))
                    {
                        viewType = prop.Value;
                    }
                    else if (string.Equals(prop.Name, "urbanist:workspace", StringComparison.OrdinalIgnoreCase))
                    {
                        viewWorkspaceProp = prop.Value;
                    }
                }

                var viewNodes = new List<ParsedViewNode>();
                var viewNodesByXmlId = new Dictionary<string, ParsedViewNode>(StringComparer.Ordinal);
                var viewEdges = new List<ParsedViewEdge>();

                void ParseNodesRecursive(
                    IEnumerable<XElement> nodeElements,
                    string parentXPath,
                    Guid? parentNodeId,
                    double parentAbsX,
                    double parentAbsY)
                {
                    var idx = 0;
                    foreach (var xNode in nodeElements)
                    {
                        idx++;
                        var nodeXPath = $"{parentXPath}/node[{idx}]";
                        var nodeXmlId = xNode.Attribute("identifier")?.Value?.Trim();
                        var nodeType = StripTypePrefix(xNode.Attribute(XsiNs + "type")?.Value);
                        var elementRef = xNode.Attribute("elementRef")?.Value?.Trim();

                        var absX = ParseCoordinate(xNode.Attribute("x")?.Value, 0d);
                        var absY = ParseCoordinate(xNode.Attribute("y")?.Value, 0d);
                        var width = ParsePositiveSize(xNode.Attribute("w")?.Value, DefaultNodeWidth);
                        var height = ParsePositiveSize(xNode.Attribute("h")?.Value, DefaultNodeHeight);

                        var isVisualDecoration =
                            string.Equals(nodeType, "Label", StringComparison.Ordinal) ||
                            string.Equals(nodeType, "Container", StringComparison.Ordinal) ||
                            string.IsNullOrEmpty(elementRef);

                        if (isVisualDecoration)
                        {
                            skippedNodes++;
                            warnings.Add(new ImportWarningDto(
                                Code: "VISUAL_NODE_SKIPPED",
                                XPath: nodeXPath,
                                ExternalId: nodeXmlId,
                                Message: $"Visuelles Darstellungsobjekt ({(string.IsNullOrEmpty(nodeType) ? "ohne elementRef" : nodeType)}) in View „{rawViewName}“ wurde übersprungen; enthaltene Elemente wurden angehoben."));
                            ParseNodesRecursive(xNode.Elements(ArchiNs + "node"), nodeXPath, parentNodeId, parentAbsX, parentAbsY);
                            continue;
                        }

                        if (!string.IsNullOrEmpty(nodeType) && !string.Equals(nodeType, "Element", StringComparison.Ordinal))
                        {
                            skippedNodes++;
                            warnings.Add(new ImportWarningDto(
                                Code: "UNKNOWN_NODE_TYPE_SKIPPED",
                                XPath: nodeXPath,
                                ExternalId: nodeXmlId,
                                Message: $"Node-Typ „{nodeType}“ in View „{rawViewName}“ wird nicht unterstützt und wurde übersprungen."));
                            ParseNodesRecursive(xNode.Elements(ArchiNs + "node"), nodeXPath, parentNodeId, parentAbsX, parentAbsY);
                            continue;
                        }

                        if (string.IsNullOrEmpty(nodeXmlId))
                        {
                            skippedNodes++;
                            warnings.Add(new ImportWarningDto("MISSING_NODE_IDENTIFIER", nodeXPath, null,
                                $"Eine Darstellung ohne „identifier“-Attribut in View „{rawViewName}“ wurde übersprungen."));
                            ParseNodesRecursive(xNode.Elements(ArchiNs + "node"), nodeXPath, parentNodeId, parentAbsX, parentAbsY);
                            continue;
                        }

                        if (!elementsByXmlId.TryGetValue(elementRef!, out var targetEl))
                        {
                            skippedNodes++;
                            warnings.Add(new ImportWarningDto("NODE_SKIPPED_MISSING_ELEMENT", nodeXPath, nodeXmlId,
                                $"Darstellung „{nodeXmlId}“ verweist auf das nicht importierte Element „{elementRef}“ und wurde übersprungen."));
                            ParseNodesRecursive(xNode.Elements(ArchiNs + "node"), nodeXPath, parentNodeId, parentAbsX, parentAbsY);
                            continue;
                        }

                        var nodeGuid = ResolveId(nodeXmlId, $"node:{xmlId}", "node-", out _);
                        var parsedNode = new ParsedViewNode(
                            Id: nodeGuid,
                            XmlId: nodeXmlId,
                            ElementId: targetEl.Id,
                            ParentNodeId: parentNodeId,
                            X: absX - parentAbsX,
                            Y: absY - parentAbsY,
                            Width: width,
                            Height: height);

                        if (viewNodesByXmlId.TryAdd(nodeXmlId, parsedNode))
                        {
                            viewNodes.Add(parsedNode);
                            ParseNodesRecursive(xNode.Elements(ArchiNs + "node"), nodeXPath, nodeGuid, absX, absY);
                        }
                        else
                        {
                            skippedNodes++;
                            ParseNodesRecursive(xNode.Elements(ArchiNs + "node"), nodeXPath, parentNodeId, parentAbsX, parentAbsY);
                        }
                    }
                }

                ParseNodesRecursive(xView.Elements(ArchiNs + "node"), xpath, null, 0d, 0d);

                var viewEdgesByXmlId = new Dictionary<string, ParsedViewEdge>(StringComparer.Ordinal);
                foreach (var (xConn, connIdx) in OrderXmlEndpoints(xView.Elements(ArchiNs + "connection")))
                {
                    var connXPath = $"{xpath}/connection[{connIdx}]";
                    var connXmlId = xConn.Attribute("identifier")?.Value?.Trim();
                    var connType = StripTypePrefix(xConn.Attribute(XsiNs + "type")?.Value);
                    var relRef = xConn.Attribute("relationshipRef")?.Value?.Trim();
                    var srcNodeRef = xConn.Attribute("source")?.Value?.Trim();
                    var tgtNodeRef = xConn.Attribute("target")?.Value?.Trim();

                    if (string.Equals(connType, "Line", StringComparison.Ordinal) || string.IsNullOrEmpty(relRef))
                    {
                        skippedEdges++;
                        warnings.Add(new ImportWarningDto("VISUAL_LINE_SKIPPED", connXPath, connXmlId,
                            $"Visuelle Linie ohne Beziehungsreferenz in View „{rawViewName}“ wurde übersprungen."));
                        continue;
                    }

                    if (!string.IsNullOrEmpty(connType) &&
                        !string.Equals(connType, "Relationship", StringComparison.Ordinal) &&
                        !string.Equals(connType, "NestingRelationship", StringComparison.Ordinal))
                    {
                        skippedEdges++;
                        warnings.Add(new ImportWarningDto("UNKNOWN_CONNECTION_TYPE_SKIPPED", connXPath, connXmlId,
                            $"Verbindungstyp „{connType}“ in View „{rawViewName}“ wird nicht unterstützt und wurde übersprungen."));
                        continue;
                    }

                    if (!relationshipsByXmlId.TryGetValue(relRef!, out var rel) ||
                        string.IsNullOrEmpty(srcNodeRef) || string.IsNullOrEmpty(tgtNodeRef))
                    {
                        skippedEdges++;
                        warnings.Add(new ImportWarningDto("EDGE_SKIPPED_MISSING_REF", connXPath, connXmlId,
                            $"Verbindung „{connXmlId ?? "(ohne ID)"}“ in View „{rawViewName}“ verweist auf übersprungene Elemente oder Darstellungen und wurde übersprungen."));
                        continue;
                    }

                    viewNodesByXmlId.TryGetValue(srcNodeRef, out var srcNode);
                    viewNodesByXmlId.TryGetValue(tgtNodeRef, out var tgtNode);
                    viewEdgesByXmlId.TryGetValue(srcNodeRef, out var srcEdge);
                    viewEdgesByXmlId.TryGetValue(tgtNodeRef, out var tgtEdge);
                    var sourceMatches = rel.SourceElementId is { } sourceElement
                        ? srcNode?.ElementId == sourceElement : srcEdge is not null && srcEdge.RelationshipId == rel.SourceRelationshipId;
                    var targetMatches = rel.TargetElementId is { } targetElement
                        ? tgtNode?.ElementId == targetElement : tgtEdge is not null && tgtEdge.RelationshipId == rel.TargetRelationshipId;
                    if (!sourceMatches || !targetMatches)
                    {
                        skippedEdges++;
                        var code = (srcNode is null && srcEdge is null) || (tgtNode is null && tgtEdge is null)
                            ? "EDGE_SKIPPED_MISSING_REF" : "EDGE_ENDPOINT_MISMATCH";
                        warnings.Add(new ImportWarningDto(code, connXPath, connXmlId,
                            $"Verbindung „{connXmlId ?? "(ohne ID)"}“ in View „{rawViewName}“ stimmt nicht mit den Endpunkten von Beziehung „{relRef}“ überein und wurde übersprungen."));
                        continue;
                    }

                    var waypoints = new List<EdgeWaypointDto>();
                    foreach (var xBp in xConn.Elements(ArchiNs + "bendpoint"))
                    {
                        if (TryParseFiniteDouble(xBp.Attribute("x")?.Value, out var bx) &&
                            TryParseFiniteDouble(xBp.Attribute("y")?.Value, out var by))
                        {
                            waypoints.Add(new EdgeWaypointDto(bx, by));
                        }
                    }

                    var effectiveConnId = string.IsNullOrEmpty(connXmlId) ? $"conn-auto-{connIdx}" : connXmlId;
                    var edgeGuid = ResolveId(effectiveConnId, $"conn:{xmlId}", "conn-", out _);
                    var parsedEdge = new ParsedViewEdge(
                        Id: edgeGuid,
                        RelationshipId: rel.Id,
                        SourceNodeId: rel.SourceElementId.HasValue ? srcNode?.Id : null,
                        TargetNodeId: rel.TargetElementId.HasValue ? tgtNode?.Id : null,
                        Waypoints: waypoints.Count > 0 ? waypoints : null,
                        SourceEdgeId: rel.SourceRelationshipId.HasValue ? srcEdge?.Id : null,
                        TargetEdgeId: rel.TargetRelationshipId.HasValue ? tgtEdge?.Id : null);
                    if (viewEdgesByXmlId.TryAdd(effectiveConnId, parsedEdge))
                        viewEdges.Add(parsedEdge);
                }

                var viewGuid = ResolveId(xmlId, "view", "view-", out var viewHasUrbanistGuid);
                var parsedView = new ParsedView(
                    Id: viewGuid,
                    HasUrbanistGuid: viewHasUrbanistGuid,
                    XmlId: xmlId,
                    XPath: xpath,
                    Name: rawViewName,
                    HasExplicitName: hasExplicitViewName,
                    ViewType: viewType,
                    Description: viewDoc,
                    Status: viewStatus,
                    OwnerRaw: viewOwnerRaw,
                    WorkspaceProp: viewWorkspaceProp,
                    ViewpointProperty: viewpointProperty,
                    ExampleViewpointId: ArchiMateExampleViewpoints.FindByName(
                        rawViewpoint is null ? null : NormalizeViewpointKey(rawViewpoint))?.Id,
                    Nodes: viewNodes,
                    Edges: viewEdges);

                if (viewsByXmlId.TryAdd(xmlId, parsedView))
                {
                    views.Add(parsedView);
                }
            }
        }

        // Organizations
        var orgTopItems = new List<ParsedOrgItem>();
        var xOrgs = root.Element(ArchiNs + "organizations");
        if (xOrgs is not null)
        {
            var idx = 0;
            foreach (var xItem in xOrgs.Elements(ArchiNs + "item"))
            {
                idx++;
                orgTopItems.Add(ParseOrgItem(xItem, $"/model/organizations/item[{idx}]"));
            }
        }

        return ParseOutcome.Ok(new ParsedDocument(
            ModelName: modelName,
            ModelDescription: modelDoc,
            Elements: elements,
            Relationships: relationships,
            Views: views,
            OrgTopItems: orgTopItems,
            Warnings: warnings,
            SkippedElements: skippedElements,
            SkippedRelationships: skippedRelationships,
            SkippedViews: skippedViews,
            SkippedNodes: skippedNodes,
            SkippedEdges: skippedEdges));
    }

    private static ParsedOrgItem ParseOrgItem(XElement xItem, string xpath)
    {
        var xmlId = xItem.Attribute("identifier")?.Value?.Trim();
        var identifierRef = xItem.Attribute("identifierRef")?.Value?.Trim();
        var label = SelectPreferredText(xItem, ArchiNs + "label")?.Trim();

        var children = new List<ParsedOrgItem>();
        var idx = 0;
        foreach (var child in xItem.Elements(ArchiNs + "item"))
        {
            idx++;
            children.Add(ParseOrgItem(child, $"{xpath}/item[{idx}]"));
        }

        return new ParsedOrgItem(xmlId, identifierRef, label, xpath, children);
    }

    private static List<RawProperty> ReadProperties(
        XElement parent,
        Dictionary<string, PropertyDefInfo> propDefs,
        string parentXPath,
        string? entityXmlId,
        List<ImportWarningDto> warnings)
    {
        var result = new List<RawProperty>();
        var xProps = parent.Element(ArchiNs + "properties");
        if (xProps is null)
        {
            return result;
        }

        var idx = 0;
        foreach (var xProp in xProps.Elements(ArchiNs + "property"))
        {
            idx++;
            var defRef = xProp.Attribute("propertyDefinitionRef")?.Value?.Trim();
            if (string.IsNullOrEmpty(defRef))
            {
                continue;
            }

            if (!propDefs.TryGetValue(defRef, out var def))
            {
                warnings.Add(new ImportWarningDto(
                    "MISSING_PROPERTY_DEFINITION",
                    $"{parentXPath}/properties/property[{idx}]",
                    entityXmlId,
                    $"Eigenschaftsdefinition „{defRef}“ fehlt; Wert wurde unter Schlüssel „{defRef}“ übernommen."));
                def = new PropertyDefInfo(defRef, defRef, "string");
            }

            var val = SelectPreferredText(xProp, ArchiNs + "value") ?? string.Empty;
            result.Add(new RawProperty(def.Name, def.DataType, val.Trim()));
        }

        return result;
    }

    private static ParsedElement BuildParsedElement(
        Guid id,
        bool hasUrbanistGuid,
        string xmlId,
        string xpath,
        string elementType,
        string title,
        bool hasExplicitName,
        string documentation,
        List<RawProperty> props,
        List<ImportWarningDto> warnings)
    {
        var alias = string.Empty;
        string? stereotype = null;
        string? externalUrl = null;
        string? ownerRaw = null;
        string? lastReviewedAt = null;
        string? workspaceProp = null;

        // Technology
        string? vendorSupportEndDate = null;
        decimal? technologyAnnualCost = null;
        string? technologyStandardStatus = null;

        // Data Governance
        ImportDataGovernance? dg = null;
        ImportDataGovernance EnsureDg() => dg ??= new ImportDataGovernance();

        // Application Portfolio
        ImportPortfolioAssessment? appAssessment = null;
        ImportPortfolioAssessment EnsureApp() => appAssessment ??= new ImportPortfolioAssessment { ElementId = id };

        // Capability Portfolio
        ImportCapabilityAssessment? capAssessment = null;
        ImportCapabilityAssessment EnsureCap() => capAssessment ??= new ImportCapabilityAssessment { ElementId = id };

        var tags = new List<ElementTagDto>();
        var seenTagKeys = new HashSet<string>(StringComparer.Ordinal);

        void WarnInvalid(string propName, string rawVal, string reason) =>
            warnings.Add(new ImportWarningDto(
                "INVALID_PROPERTY_VALUE",
                xpath,
                xmlId,
                $"Element „{title}“: Eigenschaft „{propName}“ („{rawVal}“) ist ungültig ({reason}) und wurde ignoriert."));

        foreach (var prop in props)
        {
            var name = prop.Name.Trim();
            if (string.IsNullOrEmpty(name)) continue;

            if (TechnicalMetadataProperties.Contains(name))
            {
                if (string.Equals(name, "urbanist:workspace", StringComparison.OrdinalIgnoreCase) &&
                    !string.IsNullOrWhiteSpace(prop.Value))
                {
                    workspaceProp = prop.Value;
                }
                continue;
            }

            if (name.StartsWith("urbanist:", StringComparison.OrdinalIgnoreCase))
            {
                var keyLower = name.ToLowerInvariant();
                var val = prop.Value;
                switch (keyLower)
                {
                    case "urbanist:alias":
                        alias = val.Length > 150 ? val[..150] : val;
                        break;
                    case "urbanist:stereotype":
                        if (!string.IsNullOrWhiteSpace(val))
                            stereotype = val.Length > 100 ? val[..100] : val;
                        break;
                    case "urbanist:externalurl":
                        if (!string.IsNullOrWhiteSpace(val))
                        {
                            if (ExternalUrlValidator.TryNormalize(val, out var normUrl, out var urlErr))
                                externalUrl = normUrl;
                            else
                                WarnInvalid(name, val, urlErr ?? "ungültige URL");
                        }
                        break;
                    case "urbanist:owner":
                        if (!string.IsNullOrWhiteSpace(val))
                            ownerRaw = val;
                        break;
                    case "urbanist:lastreviewedat":
                        if (!string.IsNullOrWhiteSpace(val))
                        {
                            if (PortfolioService.TryParseIsoDate(val, name, out var parsedRev, out var revErr) && parsedRev.HasValue)
                                lastReviewedAt = parsedRev.Value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
                            else
                                WarnInvalid(name, val, revErr ?? "erwartet YYYY-MM-DD");
                        }
                        break;

                    // Technology
                    case "urbanist:vendorsupportenddate":
                        if (!TechnologyElementTypes.IsSupported(elementType))
                            WarnInvalid(name, val, "nur für Technologie-Elemente unterstützt");
                        else if (PortfolioService.TryParseIsoDate(val, name, out var parsedSup, out var supErr) && parsedSup.HasValue)
                            vendorSupportEndDate = parsedSup.Value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
                        else if (!string.IsNullOrWhiteSpace(val))
                            WarnInvalid(name, val, supErr ?? "erwartet YYYY-MM-DD");
                        break;
                    case "urbanist:technologyannualcost":
                        if (!TechnologyElementTypes.IsSupported(elementType))
                            WarnInvalid(name, val, "nur für Technologie-Elemente unterstützt");
                        else if (TryParseNonNegativeDecimal(val, out var techCost))
                            technologyAnnualCost = techCost;
                        else if (!string.IsNullOrWhiteSpace(val))
                            WarnInvalid(name, val, "erwartet nicht-negative Zahl");
                        break;
                    case "urbanist:technologystandardstatus":
                        if (!TechnologyElementTypes.IsSupported(elementType))
                            WarnInvalid(name, val, "nur für Technologie-Elemente unterstützt");
                        else if (TechnologyStandardStatuses.Allowed.FirstOrDefault(s => string.Equals(s, val, StringComparison.OrdinalIgnoreCase)) is { } stdStatus)
                            technologyStandardStatus = stdStatus;
                        else if (!string.IsNullOrWhiteSpace(val))
                            WarnInvalid(name, val, "unbekannter Standardstatus");
                        break;

                    // Data Governance
                    case "urbanist:datagranularity":
                        if (!DataGovernanceElementTypes.IsSupported(elementType))
                            WarnInvalid(name, val, "nur für Business Object / Data Object unterstützt");
                        else if (DataGranularities.Allowed.FirstOrDefault(s => string.Equals(s, val, StringComparison.OrdinalIgnoreCase)) is { } gran)
                            EnsureDg().Granularity = gran;
                        else if (!string.IsNullOrWhiteSpace(val))
                            WarnInvalid(name, val, "ungültige Granularität");
                        break;
                    case "urbanist:dataclassification":
                        if (!DataGovernanceElementTypes.IsSupported(elementType))
                            WarnInvalid(name, val, "nur für Business Object / Data Object unterstützt");
                        else if (DataClassifications.Allowed.FirstOrDefault(s => string.Equals(s, val, StringComparison.OrdinalIgnoreCase)) is { } cls)
                            EnsureDg().Classification = cls;
                        else if (!string.IsNullOrWhiteSpace(val))
                            WarnInvalid(name, val, "ungültige Klassifikation");
                        break;
                    case "urbanist:datacontainspersonaldata":
                        if (!DataGovernanceElementTypes.IsSupported(elementType))
                            WarnInvalid(name, val, "nur für Business Object / Data Object unterstützt");
                        else if (TryParseXmlBool(val, out var pii))
                            EnsureDg().ContainsPersonalData = pii;
                        else
                            WarnInvalid(name, val, "erwartet true/false");
                        break;
                    case "urbanist:dataissensitive":
                        if (!DataGovernanceElementTypes.IsSupported(elementType))
                            WarnInvalid(name, val, "nur für Business Object / Data Object unterstützt");
                        else if (TryParseXmlBool(val, out var sens))
                            EnsureDg().IsSensitive = sens;
                        else
                            WarnInvalid(name, val, "erwartet true/false");
                        break;
                    case "urbanist:datasensitivecategory":
                        if (DataGovernanceElementTypes.IsSupported(elementType) && !string.IsNullOrWhiteSpace(val))
                            EnsureDg().SensitiveCategory = val.Length > 200 ? val[..200] : val;
                        break;
                    case "urbanist:datalegalbasis":
                        if (!DataGovernanceElementTypes.IsSupported(elementType))
                            WarnInvalid(name, val, "nur für Business Object / Data Object unterstützt");
                        else if (DataLegalBases.Allowed.FirstOrDefault(s => string.Equals(s, val, StringComparison.OrdinalIgnoreCase)) is { } lb)
                            EnsureDg().LegalBasis = lb;
                        else if (!string.IsNullOrWhiteSpace(val))
                            WarnInvalid(name, val, "ungültige Rechtsgrundlage");
                        break;
                    case "urbanist:dataretentionmonths":
                        if (!DataGovernanceElementTypes.IsSupported(elementType))
                            WarnInvalid(name, val, "nur für Business Object / Data Object unterstützt");
                        else if (int.TryParse(val, NumberStyles.Integer, CultureInfo.InvariantCulture, out var months) && months is >= 0 and <= 1200)
                            EnsureDg().RetentionMonths = months;
                        else
                            WarnInvalid(name, val, "erwartet Ganzzahl 0..1200");
                        break;
                    case "urbanist:dataretentiontrigger":
                        if (DataGovernanceElementTypes.IsSupported(elementType) && !string.IsNullOrWhiteSpace(val))
                            EnsureDg().RetentionTrigger = val.Length > 300 ? val[..300] : val;
                        break;
                    case "urbanist:datadeletionmechanism":
                        if (DataGovernanceElementTypes.IsSupported(elementType) && !string.IsNullOrWhiteSpace(val))
                            EnsureDg().DeletionMechanism = val.Length > 500 ? val[..500] : val;
                        break;
                    case "urbanist:dataresidency":
                        if (!DataGovernanceElementTypes.IsSupported(elementType))
                            WarnInvalid(name, val, "nur für Business Object / Data Object unterstützt");
                        else if (DataResidencies.Allowed.FirstOrDefault(s => string.Equals(s, val, StringComparison.OrdinalIgnoreCase)) is { } res)
                            EnsureDg().Residency = res;
                        else if (!string.IsNullOrWhiteSpace(val))
                            WarnInvalid(name, val, "ungültige Residenz");
                        break;
                    case "urbanist:dataconfidentiality":
                        if (DataGovernanceElementTypes.IsSupported(elementType))
                        {
                            if (ProtectionLevels.Allowed.FirstOrDefault(s => string.Equals(s, val, StringComparison.OrdinalIgnoreCase)) is { } cLevel)
                                EnsureDg().Confidentiality = cLevel;
                            else if (!string.IsNullOrWhiteSpace(val))
                                WarnInvalid(name, val, "ungültiger Schutzbedarf");
                        }
                        break;
                    case "urbanist:dataintegrity":
                        if (DataGovernanceElementTypes.IsSupported(elementType))
                        {
                            if (ProtectionLevels.Allowed.FirstOrDefault(s => string.Equals(s, val, StringComparison.OrdinalIgnoreCase)) is { } iLevel)
                                EnsureDg().Integrity = iLevel;
                            else if (!string.IsNullOrWhiteSpace(val))
                                WarnInvalid(name, val, "ungültiger Schutzbedarf");
                        }
                        break;
                    case "urbanist:dataavailability":
                        if (DataGovernanceElementTypes.IsSupported(elementType))
                        {
                            if (ProtectionLevels.Allowed.FirstOrDefault(s => string.Equals(s, val, StringComparison.OrdinalIgnoreCase)) is { } aLevel)
                                EnsureDg().Availability = aLevel;
                            else if (!string.IsNullOrWhiteSpace(val))
                                WarnInvalid(name, val, "ungültiger Schutzbedarf");
                        }
                        break;

                    // Application Portfolio
                    case "urbanist:timerecommendation":
                        if (elementType == ElementTypes.ArchiMateApplicationComponent)
                        {
                            if (PortfolioRecommendations.Assignable.FirstOrDefault(r => string.Equals(r, val, StringComparison.OrdinalIgnoreCase)) is { } rec)
                            {
                                var app = EnsureApp();
                                app.ManualRecommendation = rec;
                                app.ManualJustification = "Aus ArchiMate-XML-Import übernommen";
                            }
                            else if (!string.IsNullOrWhiteSpace(val) && !string.Equals(val, PortfolioRecommendations.Unclassified, StringComparison.OrdinalIgnoreCase))
                            {
                                WarnInvalid(name, val, "unbekannte TIME-Handlungsempfehlung");
                            }
                        }
                        break;
                    case "urbanist:annualoperatingcost":
                        if (elementType == ElementTypes.ArchiMateApplicationComponent)
                        {
                            if (TryParseNonNegativeDecimal(val, out var opCost))
                                EnsureApp().AnnualOperatingCost = opCost;
                            else if (!string.IsNullOrWhiteSpace(val))
                                WarnInvalid(name, val, "erwartet nicht-negative Zahl");
                        }
                        break;
                    case "urbanist:businesscriticality":
                        if (elementType == ElementTypes.ArchiMateApplicationComponent)
                        {
                            if (PortfolioCriticalities.Allowed.FirstOrDefault(c => string.Equals(c, val, StringComparison.OrdinalIgnoreCase)) is { } crit)
                                EnsureApp().BusinessCriticality = crit;
                            else if (!string.IsNullOrWhiteSpace(val))
                                WarnInvalid(name, val, "ungültige Kritikalität");
                        }
                        break;
                    case "urbanist:lifecyclestatus":
                        if (elementType == ElementTypes.ArchiMateApplicationComponent)
                        {
                            if (PortfolioLifecycleStatuses.Allowed.FirstOrDefault(l => string.Equals(l, val, StringComparison.OrdinalIgnoreCase)) is { } lc)
                                EnsureApp().LifecycleStatus = lc;
                            else if (!string.IsNullOrWhiteSpace(val))
                                WarnInvalid(name, val, "ungültiger Lifecycle-Status");
                        }
                        break;
                    case "urbanist:organizationalunit":
                        if (elementType == ElementTypes.ArchiMateApplicationComponent && !string.IsNullOrWhiteSpace(val))
                            EnsureApp().OrganizationalUnit = val;
                        break;
                    case "urbanist:applicationcategory":
                        if (elementType == ElementTypes.ArchiMateApplicationComponent && !string.IsNullOrWhiteSpace(val))
                            EnsureApp().ApplicationCategory = val;
                        break;
                    case "urbanist:endoflifedate":
                        if (elementType == ElementTypes.ArchiMateApplicationComponent)
                        {
                            if (PortfolioService.TryParseIsoDate(val, name, out var d, out var err) && d.HasValue)
                                EnsureApp().EndOfLifeDate = d.Value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
                            else if (!string.IsNullOrWhiteSpace(val))
                                WarnInvalid(name, val, err ?? "erwartet YYYY-MM-DD");
                        }
                        break;
                    case "urbanist:actualintroductiondate":
                        if (elementType == ElementTypes.ArchiMateApplicationComponent)
                        {
                            if (PortfolioService.TryParseIsoDate(val, name, out var d, out var err) && d.HasValue)
                                EnsureApp().ActualIntroductionDate = d.Value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
                            else if (!string.IsNullOrWhiteSpace(val))
                                WarnInvalid(name, val, err ?? "erwartet YYYY-MM-DD");
                        }
                        break;
                    case "urbanist:actualretirementdate":
                        if (elementType == ElementTypes.ArchiMateApplicationComponent)
                        {
                            if (PortfolioService.TryParseIsoDate(val, name, out var d, out var err) && d.HasValue)
                                EnsureApp().ActualRetirementDate = d.Value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
                            else if (!string.IsNullOrWhiteSpace(val))
                                WarnInvalid(name, val, err ?? "erwartet YYYY-MM-DD");
                        }
                        break;
                    case "urbanist:plannedintroductionstartdate":
                        if (elementType == ElementTypes.ArchiMateApplicationComponent)
                        {
                            if (PortfolioService.TryParseIsoDate(val, name, out var d, out var err) && d.HasValue)
                                EnsureApp().PlannedIntroductionStartDate = d.Value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
                            else if (!string.IsNullOrWhiteSpace(val))
                                WarnInvalid(name, val, err ?? "erwartet YYYY-MM-DD");
                        }
                        break;
                    case "urbanist:plannedgolivedate":
                        if (elementType == ElementTypes.ArchiMateApplicationComponent)
                        {
                            if (PortfolioService.TryParseIsoDate(val, name, out var d, out var err) && d.HasValue)
                                EnsureApp().PlannedGoLiveDate = d.Value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
                            else if (!string.IsNullOrWhiteSpace(val))
                                WarnInvalid(name, val, err ?? "erwartet YYYY-MM-DD");
                        }
                        break;
                    case "urbanist:plannedphaseoutstartdate":
                        if (elementType == ElementTypes.ArchiMateApplicationComponent)
                        {
                            if (PortfolioService.TryParseIsoDate(val, name, out var d, out var err) && d.HasValue)
                                EnsureApp().PlannedPhaseOutStartDate = d.Value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
                            else if (!string.IsNullOrWhiteSpace(val))
                                WarnInvalid(name, val, err ?? "erwartet YYYY-MM-DD");
                        }
                        break;
                    case "urbanist:plannedretirementdate":
                        if (elementType == ElementTypes.ArchiMateApplicationComponent)
                        {
                            if (PortfolioService.TryParseIsoDate(val, name, out var d, out var err) && d.HasValue)
                                EnsureApp().PlannedRetirementDate = d.Value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
                            else if (!string.IsNullOrWhiteSpace(val))
                                WarnInvalid(name, val, err ?? "erwartet YYYY-MM-DD");
                        }
                        break;
                    case "urbanist:retiredwithoutsuccessor":
                        if (elementType == ElementTypes.ArchiMateApplicationComponent)
                        {
                            if (TryParseXmlBool(val, out var rws))
                                EnsureApp().RetiredWithoutSuccessor = rws;
                            else
                                WarnInvalid(name, val, "erwartet true/false");
                        }
                        break;
                    case "urbanist:lastassessedat":
                        if (elementType == ElementTypes.ArchiMateApplicationComponent && !string.IsNullOrWhiteSpace(val))
                        {
                            if (PortfolioService.TryParseIsoDate(val, name, out var d, out _) && d.HasValue)
                                EnsureApp().LastAssessedAt = d.Value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
                            else if (DateTime.TryParse(val, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var dt))
                                EnsureApp().LastAssessedAt = dt.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture);
                            else
                                WarnInvalid(name, val, "ungültiges Bewertungsdatum");
                        }
                        break;

                    // Capability Portfolio
                    case "urbanist:domainrole":
                        if (elementType == ElementTypes.ArchiMateCapability)
                        {
                            if (CapabilityDomainRoles.Allowed.FirstOrDefault(s => string.Equals(s, val, StringComparison.OrdinalIgnoreCase)) is { } dr)
                                EnsureCap().DomainRole = dr;
                            else if (!string.IsNullOrWhiteSpace(val))
                                WarnInvalid(name, val, "ungültige Domänengruppe");
                        }
                        break;
                    case "urbanist:differentiation":
                        if (elementType == ElementTypes.ArchiMateCapability)
                        {
                            if (CapabilityDifferentiations.Allowed.FirstOrDefault(s => string.Equals(s, val, StringComparison.OrdinalIgnoreCase)) is { } diff)
                                EnsureCap().Differentiation = diff;
                            else if (!string.IsNullOrWhiteSpace(val))
                                WarnInvalid(name, val, "ungültige Differenzierung");
                        }
                        break;
                    case "urbanist:pacelayer":
                        if (elementType == ElementTypes.ArchiMateCapability)
                        {
                            if (CapabilityPaceLayers.Allowed.FirstOrDefault(s => string.Equals(s, val, StringComparison.OrdinalIgnoreCase)) is { } pl)
                                EnsureCap().PaceLayer = pl;
                            else if (!string.IsNullOrWhiteSpace(val))
                                WarnInvalid(name, val, "ungültiger Pace Layer");
                        }
                        break;
                    case "urbanist:sourcingstrategy":
                        if (elementType == ElementTypes.ArchiMateCapability)
                        {
                            if (CapabilitySourcingStrategies.Allowed.FirstOrDefault(s => string.Equals(s, val, StringComparison.OrdinalIgnoreCase)) is { } ss)
                                EnsureCap().SourcingStrategy = ss;
                            else if (!string.IsNullOrWhiteSpace(val))
                                WarnInvalid(name, val, "ungültige Sourcing-Strategie");
                        }
                        break;
                    case "urbanist:strategicimportance":
                        if (elementType == ElementTypes.ArchiMateCapability && TryParseScale1To5(name, val, WarnInvalid, out var si))
                            EnsureCap().StrategicImportance = si;
                        break;
                    case "urbanist:processmaturity":
                        if (elementType == ElementTypes.ArchiMateCapability && TryParseScale1To5(name, val, WarnInvalid, out var pm))
                            EnsureCap().ProcessMaturity = pm;
                        break;
                    case "urbanist:targetprocessmaturity":
                        if (elementType == ElementTypes.ArchiMateCapability && TryParseScale1To5(name, val, WarnInvalid, out var tpm))
                            EnsureCap().TargetProcessMaturity = tpm;
                        break;
                    case "urbanist:dataqualitymaturity":
                        if (elementType == ElementTypes.ArchiMateCapability && TryParseScale1To5(name, val, WarnInvalid, out var dqm))
                            EnsureCap().DataQualityMaturity = dqm;
                        break;
                    case "urbanist:targetdataqualitymaturity":
                        if (elementType == ElementTypes.ArchiMateCapability && TryParseScale1To5(name, val, WarnInvalid, out var tdqm))
                            EnsureCap().TargetDataQualityMaturity = tdqm;
                        break;
                    case "urbanist:skillspeoplematurity":
                        if (elementType == ElementTypes.ArchiMateCapability && TryParseScale1To5(name, val, WarnInvalid, out var spm))
                            EnsureCap().SkillsPeopleMaturity = spm;
                        break;
                    case "urbanist:targetskillspeoplematurity":
                        if (elementType == ElementTypes.ArchiMateCapability && TryParseScale1To5(name, val, WarnInvalid, out var tspm))
                            EnsureCap().TargetSkillsPeopleMaturity = tspm;
                        break;
                    case "urbanist:automationmaturity":
                        if (elementType == ElementTypes.ArchiMateCapability && TryParseScale1To5(name, val, WarnInvalid, out var am))
                            EnsureCap().AutomationMaturity = am;
                        break;
                    case "urbanist:targetautomationmaturity":
                        if (elementType == ElementTypes.ArchiMateCapability && TryParseScale1To5(name, val, WarnInvalid, out var tam))
                            EnsureCap().TargetAutomationMaturity = tam;
                        break;
                    case "urbanist:measurabilitymaturity":
                        if (elementType == ElementTypes.ArchiMateCapability && TryParseScale1To5(name, val, WarnInvalid, out var mm))
                            EnsureCap().MeasurabilityMaturity = mm;
                        break;
                    case "urbanist:targetmeasurabilitymaturity":
                        if (elementType == ElementTypes.ArchiMateCapability && TryParseScale1To5(name, val, WarnInvalid, out var tmm))
                            EnsureCap().TargetMeasurabilityMaturity = tmm;
                        break;
                    case "urbanist:technologymaturityoverride":
                        if (elementType == ElementTypes.ArchiMateCapability && TryParseScale1To5(name, val, WarnInvalid, out var tmo))
                            EnsureCap().TechnologyMaturityOverride = tmo;
                        break;
                    case "urbanist:targettechnologymaturity":
                        if (elementType == ElementTypes.ArchiMateCapability && TryParseScale1To5(name, val, WarnInvalid, out var ttm))
                            EnsureCap().TargetTechnologyMaturity = ttm;
                        break;
                }
                continue;
            }

            // Regular custom property -> ElementTag
            var tagKey = name;
            if (tagKey.Length > 150)
            {
                tagKey = tagKey[..150];
                warnings.Add(new ImportWarningDto("PROPERTY_KEY_TRUNCATED", xpath, xmlId,
                    $"Eigenschaftsschlüssel „{name}“ überschreitet 150 Zeichen und wurde gekürzt."));
            }
            if (seenTagKeys.Add(tagKey))
            {
                tags.Add(new ElementTagDto(tagKey, prop.Value));
            }
        }

        // Guard chronological planned lifecycle dates before handing to ModelImportService
        if (appAssessment is not null)
        {
            PortfolioService.TryParseIsoDate(appAssessment.PlannedIntroductionStartDate, "plannedIntroductionStartDate", out var p1, out _);
            PortfolioService.TryParseIsoDate(appAssessment.PlannedGoLiveDate, "plannedGoLiveDate", out var p2, out _);
            PortfolioService.TryParseIsoDate(appAssessment.PlannedPhaseOutStartDate, "plannedPhaseOutStartDate", out var p3, out _);
            PortfolioService.TryParseIsoDate(appAssessment.PlannedRetirementDate, "plannedRetirementDate", out var p4, out _);
            if (PortfolioService.ValidatePlannedDatesOrder([p1, p2, p3, p4]) is { } orderErr)
            {
                WarnInvalid("urbanist:planned*", "Lifecycle-Daten", orderErr);
                appAssessment.PlannedIntroductionStartDate = null;
                appAssessment.PlannedGoLiveDate = null;
                appAssessment.PlannedPhaseOutStartDate = null;
                appAssessment.PlannedRetirementDate = null;
            }
        }

        return new ParsedElement(
            Id: id,
            HasUrbanistGuid: hasUrbanistGuid,
            XmlId: xmlId,
            XPath: xpath,
            ElementType: elementType,
            Title: title,
            HasExplicitName: hasExplicitName,
            Alias: alias,
            Description: documentation,
            ExternalUrl: externalUrl,
            Stereotype: stereotype,
            VendorSupportEndDate: vendorSupportEndDate,
            TechnologyAnnualCost: technologyAnnualCost,
            TechnologyStandardStatus: technologyStandardStatus,
            LastReviewedAt: lastReviewedAt,
            OwnerRaw: ownerRaw,
            WorkspaceProp: workspaceProp,
            DataGovernance: dg,
            Tags: tags,
            ApplicationAssessment: appAssessment,
            CapabilityAssessment: capAssessment);
    }

    private static bool TryParseScale1To5(
        string propName,
        string rawVal,
        Action<string, string, string> warnInvalid,
        out int value)
    {
        if (int.TryParse(rawVal, NumberStyles.Integer, CultureInfo.InvariantCulture, out value) && value is >= 1 and <= 5)
        {
            return true;
        }

        warnInvalid(propName, rawVal, "erwartet Ganzzahl 1..5");
        value = 0;
        return false;
    }

    // -----------------------------------------------------------------------
    // Organizations -> ModelRoots, Packages & Tenant Workspace Clusters
    // -----------------------------------------------------------------------

    private List<WorkspaceCluster> BuildTenantWorkspaceClusters(
        ParsedDocument doc,
        string workspaceMode,
        List<ImportWarningDto> warnings,
        out int crossWorkspaceSkippedRels)
    {
        crossWorkspaceSkippedRels = 0;

        if (workspaceMode == "single")
        {
            var singleName = doc.ModelName == "ArchiMate-Modell" ? "Importierter Workspace" : doc.ModelName;
            return
            [
                new WorkspaceCluster(
                    Key: "single",
                    Name: singleName,
                    Description: doc.ModelDescription,
                    Elements: doc.Elements,
                    Relationships: doc.Relationships,
                    Views: doc.Views,
                    OrgElementItems: doc.OrgTopItems,
                    OrgViewItems: null,
                    FlattenWorkspaceFolders: false,
                    SkippedElements: doc.SkippedElements,
                    SkippedRelationships: doc.SkippedRelationships,
                    SkippedViews: doc.SkippedViews,
                    SkippedNodes: doc.SkippedNodes,
                    SkippedEdges: doc.SkippedEdges,
                    ClusterWarnings: [])
            ];
        }

        // workspaceMode == "split"
        var elementsByXmlId = doc.Elements.ToDictionary(e => e.XmlId, StringComparer.Ordinal);
        var viewsByXmlId = doc.Views.ToDictionary(v => v.XmlId, StringComparer.Ordinal);

        var wsClusters = new List<SplitClusterBuilder>();
        var clusterByKey = new Dictionary<string, SplitClusterBuilder>(StringComparer.OrdinalIgnoreCase);

        SplitClusterBuilder GetOrCreateCluster(string key, string name)
        {
            if (clusterByKey.TryGetValue(key, out var existing))
            {
                return existing;
            }
            var created = new SplitClusterBuilder(key, string.IsNullOrWhiteSpace(name) ? "Importierter Workspace" : name.Trim());
            clusterByKey[key] = created;
            wsClusters.Add(created);
            return created;
        }

        // 1. Scan <organizations> for org-ws-* and org-views-ws-*
        foreach (var topItem in doc.OrgTopItems)
        {
            if (topItem.XmlId is not null && topItem.XmlId.StartsWith("org-ws-", StringComparison.Ordinal))
            {
                var key = topItem.XmlId["org-ws-".Length..];
                var cluster = GetOrCreateCluster(key, topItem.Label ?? "Importierter Workspace");
                cluster.OrgElementItems.AddRange(topItem.Children);
                foreach (var refId in CollectIdentifierRefs(topItem))
                {
                    if (elementsByXmlId.TryGetValue(refId, out var el))
                    {
                        cluster.ElementSet.TryAdd(el.Id, el);
                    }
                }
            }
            else if (string.Equals(topItem.XmlId, "org-views-root", StringComparison.Ordinal) ||
                     IsViewsBranch(topItem, elementsByXmlId, viewsByXmlId))
            {
                foreach (var child in topItem.Children)
                {
                    if (child.XmlId is not null && child.XmlId.StartsWith("org-views-ws-", StringComparison.Ordinal))
                    {
                        var key = child.XmlId["org-views-ws-".Length..];
                        var cluster = GetOrCreateCluster(key, child.Label ?? "Importierter Workspace");
                        cluster.OrgViewItems.AddRange(child.Children);
                        foreach (var refId in CollectIdentifierRefs(child))
                        {
                            if (viewsByXmlId.TryGetValue(refId, out var vw))
                            {
                                cluster.ViewSet.TryAdd(vw.Id, vw);
                            }
                        }
                    }
                }
            }
        }

        // 2. Fallback: group by urbanist:workspace property if no org-ws-* found
        if (wsClusters.Count == 0)
        {
            var hasAnyWsProp = doc.Elements.Any(e => !string.IsNullOrWhiteSpace(e.WorkspaceProp)) ||
                               doc.Views.Any(v => !string.IsNullOrWhiteSpace(v.WorkspaceProp));
            if (hasAnyWsProp)
            {
                foreach (var el in doc.Elements)
                {
                    if (!string.IsNullOrWhiteSpace(el.WorkspaceProp))
                    {
                        var c = GetOrCreateCluster(el.WorkspaceProp!.Trim(), el.WorkspaceProp!.Trim());
                        c.ElementSet.TryAdd(el.Id, el);
                    }
                }

                foreach (var vw in doc.Views)
                {
                    if (!string.IsNullOrWhiteSpace(vw.WorkspaceProp))
                    {
                        var c = GetOrCreateCluster(vw.WorkspaceProp!.Trim(), vw.WorkspaceProp!.Trim());
                        c.ViewSet.TryAdd(vw.Id, vw);
                    }
                }
            }
        }

        // 3. Fallback: no workspace clusters detected -> SINGLE_WORKSPACE_FALLBACK
        if (wsClusters.Count == 0)
        {
            warnings.Add(new ImportWarningDto(
                Code: "SINGLE_WORKSPACE_FALLBACK",
                XPath: "/model/organizations",
                ExternalId: null,
                Message: "Keine Workspace-Aufteilung im XML erkannt – alle Inhalte wurden in einen einzelnen neuen Workspace importiert."));

            var fallbackName = doc.ModelName == "ArchiMate-Modell" ? "Importierter Workspace" : doc.ModelName;
            return
            [
                new WorkspaceCluster(
                    Key: "single-fallback",
                    Name: fallbackName,
                    Description: doc.ModelDescription,
                    Elements: doc.Elements,
                    Relationships: doc.Relationships,
                    Views: doc.Views,
                    OrgElementItems: doc.OrgTopItems,
                    OrgViewItems: null,
                    FlattenWorkspaceFolders: true,
                    SkippedElements: doc.SkippedElements,
                    SkippedRelationships: doc.SkippedRelationships,
                    SkippedViews: doc.SkippedViews,
                    SkippedNodes: doc.SkippedNodes,
                    SkippedEdges: doc.SkippedEdges,
                    ClusterWarnings: [])
            ];
        }

        // Assign any unassigned elements/views to the first cluster
        var primaryCluster = wsClusters[0];
        var elementToCluster = new Dictionary<Guid, SplitClusterBuilder>();
        foreach (var c in wsClusters)
        {
            foreach (var elId in c.ElementSet.Keys)
            {
                elementToCluster.TryAdd(elId, c);
            }
        }
        foreach (var el in doc.Elements)
        {
            if (!elementToCluster.ContainsKey(el.Id))
            {
                primaryCluster.ElementSet.TryAdd(el.Id, el);
                elementToCluster[el.Id] = primaryCluster;
            }
        }

        var assignedViews = new HashSet<Guid>();
        foreach (var c in wsClusters)
        {
            foreach (var vId in c.ViewSet.Keys) assignedViews.Add(vId);
        }
        foreach (var vw in doc.Views)
        {
            if (!assignedViews.Contains(vw.Id))
            {
                primaryCluster.ViewSet.TryAdd(vw.Id, vw);
            }
        }

        // Filter relationships per cluster; skip cross-workspace relationships
        var skippedRelIdsGlobal = new HashSet<Guid>();
        var relationshipToCluster = new Dictionary<Guid, SplitClusterBuilder>();
        foreach (var rel in doc.Relationships)
        {
            var srcCluster = rel.SourceElementId is { } sourceElement ? elementToCluster[sourceElement]
                : relationshipToCluster.GetValueOrDefault(rel.SourceRelationshipId!.Value);
            var tgtCluster = rel.TargetElementId is { } targetElement ? elementToCluster[targetElement]
                : relationshipToCluster.GetValueOrDefault(rel.TargetRelationshipId!.Value);
            if (srcCluster is null || tgtCluster is null || !ReferenceEquals(srcCluster, tgtCluster))
            {
                crossWorkspaceSkippedRels++;
                skippedRelIdsGlobal.Add(rel.Id);
                var msg = $"Workspace-übergreifende Beziehung „{rel.XmlId}“ ({rel.RelationshipType}) zwischen „{srcCluster?.Name ?? "…"}“ und „{tgtCluster?.Name ?? "…"}“ wurde übersprungen.";
                warnings.Add(new ImportWarningDto("CROSS_WORKSPACE_RELATIONSHIP_SKIPPED", rel.XPath, rel.XmlId, msg));
                var warningCluster = srcCluster ?? tgtCluster ?? primaryCluster;
                warningCluster.ClusterWarnings.Add(new ImportWarningDto("CROSS_WORKSPACE_RELATIONSHIP_SKIPPED", rel.XPath, rel.XmlId, msg));
                warningCluster.SkippedRelationships++;
                continue;
            }

            srcCluster.Relationships.Add(rel);
            relationshipToCluster[rel.Id] = srcCluster;
        }

        // Filter view nodes & edges per cluster if referencing another cluster or skipped relationship
        var resultClusters = new List<WorkspaceCluster>(wsClusters.Count);
        for (var i = 0; i < wsClusters.Count; i++)
        {
            var c = wsClusters[i];
            if (c.ElementSet.Count == 0 && c.ViewSet.Count == 0)
            {
                continue;
            }

            var filteredViews = new List<ParsedView>(c.ViewSet.Count);
            foreach (var vw in c.ViewSet.Values)
            {
                var validNodes = new List<ParsedViewNode>(vw.Nodes.Count);
                var validNodeIds = new HashSet<Guid>();
                var skippedClusterNodes = 0;

                foreach (var n in vw.Nodes)
                {
                    if (!c.ElementSet.ContainsKey(n.ElementId))
                    {
                        skippedClusterNodes++;
                        c.ClusterWarnings.Add(new ImportWarningDto(
                            "CROSS_WORKSPACE_NODE_SKIPPED",
                            vw.XPath,
                            n.XmlId,
                            $"Darstellung „{n.XmlId}“ in View „{vw.Name}“ verweist auf ein Element eines anderen Workspaces und wurde übersprungen."));
                        continue;
                    }
                    validNodes.Add(n);
                    validNodeIds.Add(n.Id);
                }

                // Clear ParentNodeId if parent was skipped (lifting)
                var normalizedNodes = validNodes.Select(n =>
                    n.ParentNodeId.HasValue && !validNodeIds.Contains(n.ParentNodeId.Value)
                        ? n with { ParentNodeId = null }
                        : n).ToList();

                var validEdges = new List<ParsedViewEdge>(vw.Edges.Count);
                var validEdgeIds = new HashSet<Guid>();
                var skippedClusterEdges = 0;
                foreach (var e in vw.Edges)
                {
                    if (skippedRelIdsGlobal.Contains(e.RelationshipId) ||
                        (e.SourceNodeId is { } sourceNode && !validNodeIds.Contains(sourceNode)) ||
                        (e.TargetNodeId is { } targetNode && !validNodeIds.Contains(targetNode)) ||
                        (e.SourceEdgeId is { } sourceEdge && !validEdgeIds.Contains(sourceEdge)) ||
                        (e.TargetEdgeId is { } targetEdge && !validEdgeIds.Contains(targetEdge)))
                    {
                        skippedClusterEdges++;
                        continue;
                    }
                    validEdges.Add(e);
                    validEdgeIds.Add(e.Id);
                }

                c.SkippedNodes += skippedClusterNodes;
                c.SkippedEdges += skippedClusterEdges;
                filteredViews.Add(vw with { Nodes = normalizedNodes, Edges = validEdges });
            }

            resultClusters.Add(new WorkspaceCluster(
                Key: c.Key,
                Name: c.Name,
                Description: string.Empty,
                Elements: c.ElementSet.Values.ToList(),
                Relationships: c.Relationships,
                Views: filteredViews,
                OrgElementItems: c.OrgElementItems,
                OrgViewItems: c.OrgViewItems,
                FlattenWorkspaceFolders: true,
                SkippedElements: i == 0 ? doc.SkippedElements : 0,
                SkippedRelationships: c.SkippedRelationships + (i == 0 ? doc.SkippedRelationships : 0),
                SkippedViews: i == 0 ? doc.SkippedViews : 0,
                SkippedNodes: c.SkippedNodes + (i == 0 ? doc.SkippedNodes : 0),
                SkippedEdges: c.SkippedEdges + (i == 0 ? doc.SkippedEdges : 0),
                ClusterWarnings: c.ClusterWarnings));
        }

        return resultClusters;
    }

    private async Task<IReadOnlyDictionary<Guid, ImportViewpoint>> LoadWorkspaceViewpointsAsync(Guid projectId, CancellationToken ct)
    {
        var tenantId = await new ViewpointService(_db).GetTenantIdAsync(projectId, ct);
        return await LoadViewpointsAsync(tenantId, ct);
    }

    private async Task<IReadOnlyDictionary<Guid, ImportViewpoint>> LoadViewpointsAsync(Guid tenantId, CancellationToken ct)
    {
        var definitions = await _db.Viewpoints.AsNoTracking().Where(v => v.TenantId == tenantId).ToListAsync(ct);
        return definitions.ToDictionary(v => v.Id, ViewpointService.ToExport);
    }

    private static Guid? ResolveViewpoint(ParsedView view, IReadOnlyDictionary<Guid, ImportViewpoint> customViewpoints,
        List<ImportWarningDto> warnings)
    {
        if (view.ViewpointProperty is null) return view.ExampleViewpointId;
        if (string.Equals(view.ViewpointProperty, "none", StringComparison.OrdinalIgnoreCase)) return null;
        if (Guid.TryParse(view.ViewpointProperty, out var id) &&
            (ArchiMateExampleViewpoints.ById.ContainsKey(id) || customViewpoints.ContainsKey(id))) return id;

        warnings.Add(new ImportWarningDto("VIEWPOINT_NOT_FOUND", view.XPath, view.XmlId,
            $"Der Viewpoint „{view.ViewpointProperty}“ existiert in diesem Mandanten nicht. Die View wurde ohne Viewpoint importiert."));
        return null;
    }

    private ImportPayload BuildImportPayloadForCluster(
        WorkspaceCluster cluster,
        IReadOnlyList<WorkspaceUserRef> workspaceUsers,
        List<ImportWarningDto> warnings,
        IReadOnlyDictionary<Guid, ImportViewpoint> customViewpoints,
        bool warnMissingExchangedObjects = true)
    {
        var elementsByXmlId = cluster.Elements.ToDictionary(e => e.XmlId, StringComparer.Ordinal);
        var elementsById = cluster.Elements.ToDictionary(e => e.Id);
        var viewsByXmlId = cluster.Views.ToDictionary(v => v.XmlId, StringComparer.Ordinal);

        var modelRoots = new List<ImportModelRoot>();
        var modelRootsById = new Dictionary<Guid, ImportModelRoot>();
        var packages = new List<ImportPackage>();
        var packagesById = new Dictionary<Guid, ImportPackage>();
        var packagesByPath = new Dictionary<(Guid RootId, Guid? ParentId, string Name), ImportPackage>();

        var elementPackageMap = new Dictionary<Guid, Guid>();
        var viewPackageMap = new Dictionary<Guid, Guid>();
        var viewBranchItems = new List<ParsedOrgItem>();

        Guid? primaryRootId = null;

        ImportModelRoot EnsurePrimaryModelRoot()
        {
            if (primaryRootId.HasValue && modelRootsById.TryGetValue(primaryRootId.Value, out var existing))
            {
                return existing;
            }

            var rootId = CreateUuidV5(UuidV5Namespace, $"modelroot:{cluster.Key}:primary");
            var created = new ImportModelRoot
            {
                Id = rootId,
                Name = string.IsNullOrWhiteSpace(cluster.Name) ? "ArchiMate-Modell" : cluster.Name,
                Notation = ModelNotations.ArchiMate,
                SortOrder = modelRoots.Count
            };
            modelRoots.Add(created);
            modelRootsById[rootId] = created;
            primaryRootId = rootId;
            return created;
        }

        ImportPackage GetOrCreatePackage(Guid? explicitId, Guid modelRootId, Guid? parentPkgId, string name)
        {
            var trimmedName = string.IsNullOrWhiteSpace(name) ? "Package" : name.Trim();
            if (trimmedName.Length > 200) trimmedName = trimmedName[..200];

            if (explicitId.HasValue && packagesById.TryGetValue(explicitId.Value, out var byId))
            {
                return byId;
            }

            var pathKey = (modelRootId, parentPkgId, trimmedName.ToUpperInvariant());
            if (packagesByPath.TryGetValue(pathKey, out var byPath))
            {
                return byPath;
            }

            var pkgId = explicitId ?? CreateUuidV5(UuidV5Namespace, $"pkg:{modelRootId:N}:{parentPkgId?.ToString("N") ?? "root"}:{trimmedName.ToUpperInvariant()}");
            while (packagesById.ContainsKey(pkgId))
            {
                pkgId = Guid.NewGuid();
            }

            var sortOrder = packages.Count(p => p.ModelRootId == modelRootId && p.ParentPackageId == parentPkgId);
            var pkg = new ImportPackage
            {
                Id = pkgId,
                ModelRootId = modelRootId,
                ParentPackageId = parentPkgId,
                Name = trimmedName,
                Description = string.Empty,
                SortOrder = sortOrder
            };
            packages.Add(pkg);
            packagesById[pkgId] = pkg;
            packagesByPath[pathKey] = pkg;
            return pkg;
        }

        void AssignElementToPackage(ParsedElement el, Guid packageId, string xpath)
        {
            if (elementPackageMap.TryGetValue(el.Id, out var existingPkgId))
            {
                if (existingPkgId != packageId)
                {
                    warnings.Add(new ImportWarningDto(
                        "DUPLICATE_ORG_REFERENCE",
                        xpath,
                        el.XmlId,
                        $"Element „{el.Title}“ wird in <organizations> mehrfach referenziert; erste Zuordnung wurde beibehalten."));
                }
                return;
            }

            elementPackageMap[el.Id] = packageId;
        }

        void AssignViewToPackage(ParsedView vw, Guid packageId, string xpath)
        {
            if (viewPackageMap.TryGetValue(vw.Id, out var existingPkgId))
            {
                if (existingPkgId != packageId)
                {
                    warnings.Add(new ImportWarningDto(
                        "DUPLICATE_ORG_REFERENCE",
                        xpath,
                        vw.XmlId,
                        $"View „{vw.Name}“ wird in <organizations> mehrfach referenziert; erste Zuordnung wurde beibehalten."));
                }
                return;
            }

            viewPackageMap[vw.Id] = packageId;
        }

        void WalkElementBranch(ParsedOrgItem item, Guid modelRootId, Guid? parentPkgId)
        {
            if (!string.IsNullOrEmpty(item.IdentifierRef))
            {
                if (elementsByXmlId.TryGetValue(item.IdentifierRef, out var el))
                {
                    var pkgId = parentPkgId ?? GetOrCreatePackage(null, modelRootId, null, "Importierte Elemente").Id;
                    AssignElementToPackage(el, pkgId, item.XPath);
                }
                else if (viewsByXmlId.TryGetValue(item.IdentifierRef, out var vw))
                {
                    var pkgId = parentPkgId ?? GetOrCreatePackage(null, modelRootId, null, "Importierte Views").Id;
                    AssignViewToPackage(vw, pkgId, item.XPath);
                }
                return;
            }

            Guid? explicitPkgId = item.XmlId is not null && TryExtractUrbanistGuid(item.XmlId, "org-pkg-", out var parsedPkgId)
                ? parsedPkgId
                : null;
            var pkg = GetOrCreatePackage(explicitPkgId, modelRootId, parentPkgId, item.Label ?? "Package");
            foreach (var child in item.Children)
            {
                WalkElementBranch(child, modelRootId, pkg.Id);
            }
        }

        void WalkViewBranch(ParsedOrgItem item, Guid defaultModelRootId, Guid? parentPkgId, bool isRootContainer)
        {
            if (!string.IsNullOrEmpty(item.IdentifierRef))
            {
                if (viewsByXmlId.TryGetValue(item.IdentifierRef, out var vw))
                {
                    var pkgId = parentPkgId ?? GetOrCreatePackage(null, defaultModelRootId, null, "Importierte Views").Id;
                    AssignViewToPackage(vw, pkgId, item.XPath);
                }
                return;
            }

            // Skip synthetic wrapper nodes like org-views-root / org-views-ws-* / top-level "Views"
            if (isRootContainer ||
                string.Equals(item.XmlId, "org-views-root", StringComparison.Ordinal) ||
                (item.XmlId is not null && item.XmlId.StartsWith("org-views-ws-", StringComparison.Ordinal)))
            {
                foreach (var child in item.Children)
                {
                    WalkViewBranch(child, defaultModelRootId, parentPkgId, isRootContainer: false);
                }
                return;
            }

            Guid? targetPkgId = null;
            if (item.XmlId is not null && TryExtractUrbanistGuid(item.XmlId, "org-views-pkg-", out var parsedViewPkgId) &&
                packagesById.ContainsKey(parsedViewPkgId))
            {
                targetPkgId = parsedViewPkgId;
            }
            else if (!string.IsNullOrWhiteSpace(item.Label))
            {
                var labelKey = (defaultModelRootId, parentPkgId, item.Label.Trim().ToUpperInvariant());
                if (packagesByPath.TryGetValue(labelKey, out var existingSamePath))
                {
                    targetPkgId = existingSamePath.Id;
                }
                else if (parentPkgId is null)
                {
                    // Also check any root in this cluster with matching top-level package name
                    var matchingAcrossRoots = packages.FirstOrDefault(p =>
                        p.ParentPackageId is null &&
                        string.Equals(p.Name, item.Label.Trim(), StringComparison.OrdinalIgnoreCase));
                    if (matchingAcrossRoots is not null)
                    {
                        targetPkgId = matchingAcrossRoots.Id;
                    }
                }
            }

            targetPkgId ??= GetOrCreatePackage(null, defaultModelRootId, parentPkgId, item.Label ?? "Importierte Views").Id;

            foreach (var child in item.Children)
            {
                WalkViewBranch(child, defaultModelRootId, targetPkgId, isRootContainer: false);
            }
        }

        // Process element items first so Packages exist when views branch maps org-views-pkg-*
        foreach (var topItem in cluster.OrgElementItems)
        {
            if (IsViewsBranch(topItem, elementsByXmlId, viewsByXmlId))
            {
                viewBranchItems.Add(topItem);
                continue;
            }

            if (!string.IsNullOrEmpty(topItem.IdentifierRef))
            {
                var root = EnsurePrimaryModelRoot();
                WalkElementBranch(topItem, root.Id, null);
                continue;
            }

            if (topItem.XmlId is not null && TryExtractUrbanistGuid(topItem.XmlId, "org-root-", out var parsedRootId))
            {
                var rootName = string.IsNullOrWhiteSpace(topItem.Label) ? "ArchiMate-Modell" : topItem.Label.Trim();
                if (rootName.Length > 200) rootName = rootName[..200];

                if (!modelRootsById.TryGetValue(parsedRootId, out var mr))
                {
                    mr = new ImportModelRoot
                    {
                        Id = parsedRootId,
                        Name = rootName,
                        Notation = ModelNotations.ArchiMate,
                        SortOrder = modelRoots.Count
                    };
                    modelRoots.Add(mr);
                    modelRootsById[parsedRootId] = mr;
                    primaryRootId ??= parsedRootId;
                }

                foreach (var child in topItem.Children)
                {
                    WalkElementBranch(child, mr.Id, null);
                }
            }
            else if (!cluster.FlattenWorkspaceFolders &&
                     topItem.XmlId is not null && topItem.XmlId.StartsWith("org-ws-", StringComparison.Ordinal))
            {
                // Tenant mode=single: workspace folder becomes a top-level Package
                var primary = EnsurePrimaryModelRoot();
                var wsPkg = GetOrCreatePackage(null, primary.Id, null, topItem.Label ?? "Workspace");
                var rootChildren = topItem.Children.Where(c => c.XmlId is not null && c.XmlId.StartsWith("org-root-", StringComparison.Ordinal)).ToList();
                if (rootChildren.Count == 1 && rootChildren.Count == topItem.Children.Count)
                {
                    foreach (var grandChild in rootChildren[0].Children)
                    {
                        WalkElementBranch(grandChild, primary.Id, wsPkg.Id);
                    }
                }
                else
                {
                    foreach (var child in topItem.Children)
                    {
                        WalkElementBranch(child, primary.Id, wsPkg.Id);
                    }
                }
            }
            else
            {
                var primary = EnsurePrimaryModelRoot();
                WalkElementBranch(topItem, primary.Id, null);
            }
        }

        var defaultRoot = EnsurePrimaryModelRoot();

        // Process view branches
        foreach (var vb in viewBranchItems)
        {
            WalkViewBranch(vb, defaultRoot.Id, null, isRootContainer: true);
        }

        if (cluster.OrgViewItems is not null)
        {
            foreach (var vi in cluster.OrgViewItems)
            {
                WalkViewBranch(vi, defaultRoot.Id, null, isRootContainer: false);
            }
        }

        // Assign fallback packages for unassigned elements/views
        foreach (var el in cluster.Elements)
        {
            if (!elementPackageMap.ContainsKey(el.Id))
            {
                var fallbackPkg = GetOrCreatePackage(null, defaultRoot.Id, null, "Importierte Elemente");
                elementPackageMap[el.Id] = fallbackPkg.Id;
            }
        }

        foreach (var vw in cluster.Views)
        {
            if (!viewPackageMap.ContainsKey(vw.Id))
            {
                var fallbackPkg = GetOrCreatePackage(null, defaultRoot.Id, null, "Importierte Views");
                viewPackageMap[vw.Id] = fallbackPkg.Id;
            }
        }

        // Resolve owners & build ImportElements, ImportRelationships, ImportViews, Assessments
        var importElements = new List<ImportElement>(cluster.Elements.Count);
        var appAssessments = new List<ImportPortfolioAssessment>();
        var capAssessments = new List<ImportCapabilityAssessment>();

        foreach (var el in cluster.Elements)
        {
            string? resolvedOwnerEmail = null;
            if (!string.IsNullOrWhiteSpace(el.OwnerRaw))
            {
                if (!OwnerRelevantElementTypes.IsSupported(el.ElementType))
                {
                    warnings.Add(new ImportWarningDto("OWNER_NOT_SUPPORTED_FOR_TYPE", el.XPath, el.XmlId,
                        $"Element „{el.Title}“ ({el.ElementType}): Persönlicher Owner wird für diesen Elementtyp nicht unterstützt."));
                }
                else
                {
                    resolvedOwnerEmail = ResolveOwnerEmailWithWarning(el.OwnerRaw!, workspaceUsers, el.XPath, el.XmlId, $"Element „{el.Title}“", warnings);
                }
            }

            importElements.Add(new ImportElement
            {
                Id = el.Id,
                PackageId = elementPackageMap[el.Id],
                ElementType = el.ElementType,
                Title = el.Title,
                Alias = el.Alias,
                Description = el.Description,
                Notes = string.Empty,
                ExternalUrl = el.ExternalUrl,
                Tags = el.Tags,
                Stereotype = el.Stereotype,
                VendorSupportEndDate = el.VendorSupportEndDate,
                TechnologyStandardStatus = el.TechnologyStandardStatus,
                TechnologyAnnualCost = el.TechnologyAnnualCost,
                LastReviewedAt = el.LastReviewedAt,
                OwnerEmail = resolvedOwnerEmail,
                DataGovernance = el.DataGovernance
            });

            if (el.ApplicationAssessment is not null)
            {
                appAssessments.Add(el.ApplicationAssessment);
            }

            if (el.CapabilityAssessment is not null)
            {
                capAssessments.Add(el.CapabilityAssessment);
            }
        }

        var importRelationships = cluster.Relationships.Select(r =>
        {
            List<Guid>? exchangedIds = null;
            if (r.RelationshipType == RelationshipTypes.Flow && r.ExchangedObjectXmlRefs.Count > 0)
            {
                var resolvedIds = new List<Guid>(r.ExchangedObjectXmlRefs.Count);
                var seenIds = new HashSet<Guid>();
                foreach (var xmlRef in r.ExchangedObjectXmlRefs)
                {
                    ParsedElement? targetEl = null;
                    if (!elementsByXmlId.TryGetValue(xmlRef, out targetEl) &&
                        TryExtractExchangedElementGuid(xmlRef, out var extractedGuid))
                    {
                        elementsById.TryGetValue(extractedGuid, out targetEl);
                    }

                    if (targetEl is null)
                    {
                        if (warnMissingExchangedObjects)
                        {
                            warnings.Add(new ImportWarningDto(
                                Code: "EXCHANGED_OBJECT_NOT_FOUND",
                                XPath: r.XPath,
                                ExternalId: r.XmlId,
                                Message: $"Beziehung „{r.XmlId}“: Verknüpftes Geschäfts-/Datenobjekt „{xmlRef}“ wurde nicht gefunden und wurde ausgelassen."));
                        }
                        continue;
                    }

                    if (!DataGovernanceElementTypes.IsSupported(targetEl.ElementType))
                    {
                        if (warnMissingExchangedObjects)
                        {
                            warnings.Add(new ImportWarningDto(
                                Code: "INVALID_PROPERTY_VALUE",
                                XPath: r.XPath,
                                ExternalId: r.XmlId,
                                Message: $"Beziehung „{r.XmlId}“: Element „{targetEl.Title}“ ({targetEl.ElementType}) ist kein Business Object oder Data Object und wurde ausgelassen."));
                        }
                        continue;
                    }

                    if (seenIds.Add(targetEl.Id))
                    {
                        resolvedIds.Add(targetEl.Id);
                    }
                }
                if (resolvedIds.Count > 0)
                {
                    exchangedIds = resolvedIds;
                }
            }

            return new ImportRelationship
            {
                Id = r.Id,
                SourceElementId = r.SourceElementId,
                TargetElementId = r.TargetElementId,
                SourceRelationshipId = r.SourceRelationshipId,
                TargetRelationshipId = r.TargetRelationshipId,
                RelationshipType = r.RelationshipType,
                Name = r.Name,
                Description = r.Description,
                AccessType = r.AccessType,
                InfluenceModifier = r.InfluenceModifier,
                IsDirected = r.IsDirected,
                Stereotype = r.Stereotype,
                CrudFlags = r.CrudFlags,
                IsSystemOfRecord = r.IsSystemOfRecord,
                ExchangedObjectIds = exchangedIds
            };
        }).ToList();

        var importViews = new List<ImportView>(cluster.Views.Count);
        foreach (var vw in cluster.Views)
        {
            string? resolvedViewOwnerEmail = null;
            if (!string.IsNullOrWhiteSpace(vw.OwnerRaw))
            {
                resolvedViewOwnerEmail = ResolveOwnerEmailWithWarning(vw.OwnerRaw!, workspaceUsers, vw.XPath, vw.XmlId, $"View „{vw.Name}“", warnings);
            }

            importViews.Add(new ImportView
            {
                Id = vw.Id,
                PackageId = viewPackageMap[vw.Id],
                Name = vw.Name,
                ViewType = vw.ViewType,
                ViewpointId = ResolveViewpoint(vw, customViewpoints, warnings),
                Description = vw.Description,
                Status = vw.Status ?? ViewStatuses.Draft,
                IsLocked = false,
                OwnerEmail = resolvedViewOwnerEmail,
                Nodes = vw.Nodes.Select(n => new ImportViewNode
                {
                    Id = n.Id,
                    ElementId = n.ElementId,
                    ParentNodeId = n.ParentNodeId,
                    X = n.X,
                    Y = n.Y,
                    Width = n.Width,
                    Height = n.Height
                }).ToList(),
                Edges = vw.Edges.Select(e => new ImportViewEdge
                {
                    Id = e.Id,
                    RelationshipId = e.RelationshipId,
                    SourceNodeId = e.SourceNodeId,
                    TargetNodeId = e.TargetNodeId,
                    SourceEdgeId = e.SourceEdgeId,
                    TargetEdgeId = e.TargetEdgeId,
                    Waypoints = e.Waypoints
                }).ToList()
            });
        }

        return new ImportPayload
        {
            SchemaVersion = "1.0",
            Metadata = new ImportMetadata
            {
                SourceSystem = "ArchiMate Open Exchange Format (AMEFF)",
                Description = cluster.Description
            },
            ModelRoots = modelRoots,
            Packages = packages,
            Elements = importElements,
            Relationships = importRelationships,
            Views = importViews,
            Viewpoints = importViews.Where(v => v.ViewpointId.HasValue)
                .Select(v => v.ViewpointId!.Value).Distinct().Where(customViewpoints.ContainsKey)
                .Select(id => customViewpoints[id]).ToList(),
            ApplicationPortfolio = appAssessments.Count > 0
                ? new ImportApplicationPortfolio
                {
                    Config = new ImportPortfolioConfig(),
                    Assessments = appAssessments
                }
                : null,
            CapabilityPortfolio = capAssessments.Count > 0
                ? new ImportCapabilityPortfolio { Assessments = capAssessments }
                : null
        };
    }

    // -----------------------------------------------------------------------
    // Merge Helpers
    // -----------------------------------------------------------------------

    private static string StripExportedNotesSuffix(string incomingDescription, string? existingNotes)
    {
        if (string.IsNullOrWhiteSpace(incomingDescription) || string.IsNullOrWhiteSpace(existingNotes))
        {
            return incomingDescription;
        }

        var trimmedDoc = incomingDescription.Trim();
        var trimmedNotes = existingNotes.Trim();

        if (string.Equals(trimmedDoc, trimmedNotes, StringComparison.Ordinal))
        {
            return string.Empty;
        }

        var suffix = "\n\n" + trimmedNotes;
        if (trimmedDoc.EndsWith(suffix, StringComparison.Ordinal))
        {
            return trimmedDoc[..^suffix.Length].TrimEnd();
        }

        return incomingDescription;
    }

    private static Guid? ResolveWorkspaceOwnerForImport(
        string? rawOwner,
        bool isSupported,
        IReadOnlyList<WorkspaceUserRef> workspaceUsers)
    {
        if (!isSupported || string.IsNullOrWhiteSpace(rawOwner))
        {
            return null;
        }

        var trimmed = rawOwner.Trim();
        var matches = workspaceUsers
            .Where(u => string.Equals(u.Email, trimmed, StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(u.DisplayName, trimmed, StringComparison.OrdinalIgnoreCase))
            .Select(u => u.UserId)
            .Distinct()
            .ToList();

        return matches.Count == 1 ? matches[0] : null;
    }

    private static string? ResolveOwnerEmailWithWarning(
        string rawOwner,
        IReadOnlyList<WorkspaceUserRef> workspaceUsers,
        string xpath,
        string? xmlId,
        string contextLabel,
        List<ImportWarningDto> warnings)
    {
        var trimmed = rawOwner.Trim();
        var matches = workspaceUsers
            .Where(u => string.Equals(u.Email, trimmed, StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(u.DisplayName, trimmed, StringComparison.OrdinalIgnoreCase))
            .GroupBy(u => u.UserId)
            .Select(g => g.First())
            .ToList();

        if (matches.Count == 1)
        {
            return matches[0].Email;
        }

        if (matches.Count > 1)
        {
            warnings.Add(new ImportWarningDto("OWNER_AMBIGUOUS", xpath, xmlId,
                $"{contextLabel}: Owner „{trimmed}“ ist im Workspace nicht eindeutig und wurde nicht zugeordnet."));
            return null;
        }

        warnings.Add(new ImportWarningDto("OWNER_NOT_RESOLVED", xpath, xmlId,
            $"{contextLabel}: Owner „{trimmed}“ konnte keinem aktiven Workspace-Mitglied zugeordnet werden."));
        return null;
    }

    private static bool MergeDataGovernanceFields(ModelElement target, ImportDataGovernance src)
    {
        var changed = false;
        if (!string.IsNullOrWhiteSpace(src.Granularity) && !string.Equals(target.DataGranularity, src.Granularity, StringComparison.Ordinal))
        {
            target.DataGranularity = src.Granularity;
            changed = true;
        }
        if (!string.IsNullOrWhiteSpace(src.Classification) && !string.Equals(target.DataClassification, src.Classification, StringComparison.Ordinal))
        {
            target.DataClassification = src.Classification;
            changed = true;
        }
        if (src.ContainsPersonalData.HasValue && target.DataContainsPersonalData != src.ContainsPersonalData)
        {
            target.DataContainsPersonalData = src.ContainsPersonalData;
            changed = true;
        }
        if (src.IsSensitive.HasValue && target.DataIsSensitive != src.IsSensitive)
        {
            target.DataIsSensitive = src.IsSensitive;
            changed = true;
        }
        if (!string.IsNullOrWhiteSpace(src.SensitiveCategory) && !string.Equals(target.DataSensitiveCategory, src.SensitiveCategory, StringComparison.Ordinal))
        {
            target.DataSensitiveCategory = src.SensitiveCategory;
            changed = true;
        }
        if (!string.IsNullOrWhiteSpace(src.LegalBasis) && !string.Equals(target.DataLegalBasis, src.LegalBasis, StringComparison.Ordinal))
        {
            target.DataLegalBasis = src.LegalBasis;
            changed = true;
        }
        if (src.RetentionMonths.HasValue && target.DataRetentionMonths != src.RetentionMonths)
        {
            target.DataRetentionMonths = src.RetentionMonths;
            changed = true;
        }
        if (!string.IsNullOrWhiteSpace(src.RetentionTrigger) && !string.Equals(target.DataRetentionTrigger, src.RetentionTrigger, StringComparison.Ordinal))
        {
            target.DataRetentionTrigger = src.RetentionTrigger;
            changed = true;
        }
        if (!string.IsNullOrWhiteSpace(src.DeletionMechanism) && !string.Equals(target.DataDeletionMechanism, src.DeletionMechanism, StringComparison.Ordinal))
        {
            target.DataDeletionMechanism = src.DeletionMechanism;
            changed = true;
        }
        if (!string.IsNullOrWhiteSpace(src.Residency) && !string.Equals(target.DataResidency, src.Residency, StringComparison.Ordinal))
        {
            target.DataResidency = src.Residency;
            changed = true;
        }
        if (!string.IsNullOrWhiteSpace(src.Confidentiality) && !string.Equals(target.DataConfidentiality, src.Confidentiality, StringComparison.Ordinal))
        {
            target.DataConfidentiality = src.Confidentiality;
            changed = true;
        }
        if (!string.IsNullOrWhiteSpace(src.Integrity) && !string.Equals(target.DataIntegrity, src.Integrity, StringComparison.Ordinal))
        {
            target.DataIntegrity = src.Integrity;
            changed = true;
        }
        if (!string.IsNullOrWhiteSpace(src.Availability) && !string.Equals(target.DataAvailability, src.Availability, StringComparison.Ordinal))
        {
            target.DataAvailability = src.Availability;
            changed = true;
        }
        return changed;
    }

    private static ApplicationAssessment? BuildNewApplicationAssessment(
        Guid projectId,
        Guid elementId,
        ImportPortfolioAssessment src,
        Guid? currentUserId,
        DateTime now)
    {
        var assessment = new ApplicationAssessment
        {
            Id = Guid.NewGuid(),
            ProjectId = projectId,
            ElementId = elementId,
            UpdatedAt = now
        };
        var hasData = ApplyApplicationAssessmentFields(assessment, src, canOverwriteManualRecommendation: true, currentUserId, now);
        return hasData ? assessment : null;
    }

    private static bool MergeApplicationAssessment(
        Guid projectId,
        Guid elementId,
        ImportPortfolioAssessment src,
        Dictionary<Guid, ApplicationAssessment> existingByElementId,
        List<ApplicationAssessment> newAssessments,
        Guid? currentUserId,
        DateTime now)
    {
        if (existingByElementId.TryGetValue(elementId, out var existing))
        {
            var canOverwriteManual = existing.CriterionScores.Count == 0;
            var changed = ApplyApplicationAssessmentFields(existing, src, canOverwriteManual, currentUserId, now);
            if (changed) existing.UpdatedAt = now;
            return changed;
        }

        var created = BuildNewApplicationAssessment(projectId, elementId, src, currentUserId, now);
        if (created is not null)
        {
            existingByElementId[elementId] = created;
            newAssessments.Add(created);
            return true;
        }

        return false;
    }

    private static bool ApplyApplicationAssessmentFields(
        ApplicationAssessment target,
        ImportPortfolioAssessment src,
        bool canOverwriteManualRecommendation,
        Guid? currentUserId,
        DateTime now)
    {
        var changed = false;

        if (canOverwriteManualRecommendation &&
            !string.IsNullOrWhiteSpace(src.ManualRecommendation) &&
            !string.Equals(target.ManualRecommendation, src.ManualRecommendation, StringComparison.Ordinal))
        {
            target.ManualRecommendation = src.ManualRecommendation;
            target.ManualJustification = string.IsNullOrWhiteSpace(src.ManualJustification)
                ? "Aus ArchiMate-XML-Import übernommen"
                : src.ManualJustification;
            target.ManualUpdatedAt = now;
            target.ManualUpdatedByUserId = currentUserId;
            changed = true;
        }

        if (src.AnnualOperatingCost.HasValue && target.AnnualOperatingCost != src.AnnualOperatingCost)
        {
            target.AnnualOperatingCost = src.AnnualOperatingCost;
            changed = true;
        }
        if (!string.IsNullOrWhiteSpace(src.BusinessCriticality) && !string.Equals(target.BusinessCriticality, src.BusinessCriticality, StringComparison.Ordinal))
        {
            target.BusinessCriticality = src.BusinessCriticality;
            changed = true;
        }
        if (!string.IsNullOrWhiteSpace(src.LifecycleStatus) && !string.Equals(target.LifecycleStatus, src.LifecycleStatus, StringComparison.Ordinal))
        {
            target.LifecycleStatus = src.LifecycleStatus;
            changed = true;
        }
        if (!string.IsNullOrWhiteSpace(src.OrganizationalUnit) && !string.Equals(target.OrganizationalUnit, src.OrganizationalUnit, StringComparison.Ordinal))
        {
            target.OrganizationalUnit = src.OrganizationalUnit;
            changed = true;
        }
        if (!string.IsNullOrWhiteSpace(src.ApplicationCategory) && !string.Equals(target.ApplicationCategory, src.ApplicationCategory, StringComparison.Ordinal))
        {
            target.ApplicationCategory = src.ApplicationCategory;
            changed = true;
        }
        if (PortfolioService.TryParseIsoDate(src.EndOfLifeDate, "endOfLifeDate", out var eol, out _) && eol.HasValue && target.EndOfLifeDate != eol)
        {
            target.EndOfLifeDate = eol;
            changed = true;
        }
        if (PortfolioService.TryParseIsoDate(src.ActualIntroductionDate, "actualIntroductionDate", out var intro, out _) && intro.HasValue && target.ActualIntroductionDate != intro)
        {
            target.ActualIntroductionDate = intro;
            changed = true;
        }
        if (PortfolioService.TryParseIsoDate(src.ActualRetirementDate, "actualRetirementDate", out var ret, out _) && ret.HasValue && target.ActualRetirementDate != ret)
        {
            target.ActualRetirementDate = ret;
            changed = true;
        }
        if (PortfolioService.TryParseIsoDate(src.PlannedIntroductionStartDate, "plannedIntroductionStartDate", out var pIntro, out _) && pIntro.HasValue && target.PlannedIntroductionStartDate != pIntro)
        {
            target.PlannedIntroductionStartDate = pIntro;
            changed = true;
        }
        if (PortfolioService.TryParseIsoDate(src.PlannedGoLiveDate, "plannedGoLiveDate", out var pGoLive, out _) && pGoLive.HasValue && target.PlannedGoLiveDate != pGoLive)
        {
            target.PlannedGoLiveDate = pGoLive;
            changed = true;
        }
        if (PortfolioService.TryParseIsoDate(src.PlannedPhaseOutStartDate, "plannedPhaseOutStartDate", out var pPhase, out _) && pPhase.HasValue && target.PlannedPhaseOutStartDate != pPhase)
        {
            target.PlannedPhaseOutStartDate = pPhase;
            changed = true;
        }
        if (PortfolioService.TryParseIsoDate(src.PlannedRetirementDate, "plannedRetirementDate", out var pRet, out _) && pRet.HasValue && target.PlannedRetirementDate != pRet)
        {
            target.PlannedRetirementDate = pRet;
            changed = true;
        }
        if (src.RetiredWithoutSuccessor.HasValue && target.RetiredWithoutSuccessor != src.RetiredWithoutSuccessor.Value)
        {
            target.RetiredWithoutSuccessor = src.RetiredWithoutSuccessor.Value;
            changed = true;
        }
        if (!string.IsNullOrWhiteSpace(src.LastAssessedAt) &&
            DateTime.TryParse(src.LastAssessedAt, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var assessedDt) &&
            target.LastAssessedAt != assessedDt)
        {
            target.LastAssessedAt = assessedDt;
            changed = true;
        }

        return changed;
    }

    private static CapabilityAssessment BuildNewCapabilityAssessment(
        Guid projectId,
        Guid elementId,
        ImportCapabilityAssessment src,
        DateTime now)
    {
        var cap = new CapabilityAssessment
        {
            Id = Guid.NewGuid(),
            ProjectId = projectId,
            ElementId = elementId,
            UpdatedAt = now
        };
        ApplyCapabilityAssessmentFields(cap, src);
        return cap;
    }

    private static bool MergeCapabilityAssessment(
        Guid projectId,
        Guid elementId,
        ImportCapabilityAssessment src,
        Dictionary<Guid, CapabilityAssessment> existingByElementId,
        List<CapabilityAssessment> newAssessments,
        DateTime now)
    {
        if (existingByElementId.TryGetValue(elementId, out var existing))
        {
            var changed = ApplyCapabilityAssessmentFields(existing, src);
            if (changed) existing.UpdatedAt = now;
            return changed;
        }

        var created = BuildNewCapabilityAssessment(projectId, elementId, src, now);
        existingByElementId[elementId] = created;
        newAssessments.Add(created);
        return true;
    }

    private static bool ApplyCapabilityAssessmentFields(CapabilityAssessment target, ImportCapabilityAssessment src)
    {
        var changed = false;

        void ApplyStr(string? val, Func<string?> getter, Action<string?> setter)
        {
            if (!string.IsNullOrWhiteSpace(val) && !string.Equals(getter(), val, StringComparison.Ordinal))
            {
                setter(val);
                changed = true;
            }
        }

        void ApplyInt(int? val, Func<int?> getter, Action<int?> setter)
        {
            if (val.HasValue && getter() != val)
            {
                setter(val);
                changed = true;
            }
        }

        ApplyStr(src.DomainRole, () => target.DomainRole, v => target.DomainRole = v);
        ApplyStr(src.Differentiation, () => target.Differentiation, v => target.Differentiation = v);
        ApplyStr(src.PaceLayer, () => target.PaceLayer, v => target.PaceLayer = v);
        ApplyStr(src.SourcingStrategy, () => target.SourcingStrategy, v => target.SourcingStrategy = v);
        ApplyInt(src.StrategicImportance, () => target.StrategicImportance, v => target.StrategicImportance = v);
        ApplyInt(src.ProcessMaturity, () => target.ProcessMaturity, v => target.ProcessMaturity = v);
        ApplyInt(src.TargetProcessMaturity, () => target.TargetProcessMaturity, v => target.TargetProcessMaturity = v);
        ApplyInt(src.DataQualityMaturity, () => target.DataQualityMaturity, v => target.DataQualityMaturity = v);
        ApplyInt(src.TargetDataQualityMaturity, () => target.TargetDataQualityMaturity, v => target.TargetDataQualityMaturity = v);
        ApplyInt(src.SkillsPeopleMaturity, () => target.SkillsPeopleMaturity, v => target.SkillsPeopleMaturity = v);
        ApplyInt(src.TargetSkillsPeopleMaturity, () => target.TargetSkillsPeopleMaturity, v => target.TargetSkillsPeopleMaturity = v);
        ApplyInt(src.AutomationMaturity, () => target.AutomationMaturity, v => target.AutomationMaturity = v);
        ApplyInt(src.TargetAutomationMaturity, () => target.TargetAutomationMaturity, v => target.TargetAutomationMaturity = v);
        ApplyInt(src.MeasurabilityMaturity, () => target.MeasurabilityMaturity, v => target.MeasurabilityMaturity = v);
        ApplyInt(src.TargetMeasurabilityMaturity, () => target.TargetMeasurabilityMaturity, v => target.TargetMeasurabilityMaturity = v);
        ApplyInt(src.TechnologyMaturityOverride, () => target.TechnologyMaturityOverride, v => target.TechnologyMaturityOverride = v);
        ApplyInt(src.TargetTechnologyMaturity, () => target.TargetTechnologyMaturity, v => target.TargetTechnologyMaturity = v);

        return changed;
    }

    // -----------------------------------------------------------------------
    // Utility Helpers
    // -----------------------------------------------------------------------

    private static string MapViewpoint(
        string? rawViewpoint,
        string xpath,
        string xmlId,
        List<ImportWarningDto> warnings)
    {
        if (string.IsNullOrWhiteSpace(rawViewpoint))
        {
            return ViewTypes.ArchiMateLayered;
        }

        var normalized = NormalizeViewpointKey(rawViewpoint);
        if (ViewpointLookup.TryGetValue(normalized, out var mapped))
        {
            return mapped;
        }

        warnings.Add(new ImportWarningDto(
            "UNKNOWN_VIEWPOINT_FALLBACK",
            xpath,
            xmlId,
            $"Unbekannter Viewpoint „{rawViewpoint}“ wurde auf „Layered“ abgebildet."));
        return ViewTypes.ArchiMateLayered;
    }

    private static string NormalizeViewpointKey(string raw)
    {
        var sb = new StringBuilder(raw.Length);
        var prevSpace = false;
        foreach (var ch in raw.Trim())
        {
            if (ch == '_' || ch == '-' || char.IsWhiteSpace(ch))
            {
                if (!prevSpace)
                {
                    sb.Append(' ');
                    prevSpace = true;
                }
            }
            else
            {
                sb.Append(char.ToLowerInvariant(ch));
                prevSpace = false;
            }
        }
        return sb.ToString().Trim();
    }

    private static string StripTypePrefix(string? xsiType)
    {
        if (string.IsNullOrWhiteSpace(xsiType))
        {
            return string.Empty;
        }

        var trimmed = xsiType.Trim();
        var colon = trimmed.IndexOf(':');
        return colon >= 0 ? trimmed[(colon + 1)..] : trimmed;
    }

    private static string? SelectPreferredText(XElement parent, XName childName)
    {
        var candidates = parent.Elements(childName).ToList();
        if (candidates.Count == 0)
        {
            return null;
        }

        static int Rank(XElement el)
        {
            var lang = el.Attribute(XNamespace.Xml + "lang")?.Value?.Trim();
            if (string.IsNullOrEmpty(lang)) return 1;
            if (string.Equals(lang, "de", StringComparison.OrdinalIgnoreCase) ||
                lang.StartsWith("de-", StringComparison.OrdinalIgnoreCase))
            {
                return 0;
            }
            if (string.Equals(lang, "en", StringComparison.OrdinalIgnoreCase) ||
                lang.StartsWith("en-", StringComparison.OrdinalIgnoreCase))
            {
                return 2;
            }
            return 3;
        }

        var ordered = candidates
            .Select((el, index) => (El: el, Tier: Rank(el), HasText: !string.IsNullOrWhiteSpace(el.Value), Index: index))
            .OrderBy(x => x.Tier)
            .ThenByDescending(x => x.HasText)
            .ThenBy(x => x.Index)
            .First();

        return ordered.El.Value;
    }

    private static bool TryExtractExchangedElementGuid(string? xmlRef, out Guid guid)
    {
        guid = Guid.Empty;
        if (string.IsNullOrEmpty(xmlRef) || !xmlRef.StartsWith("el-", StringComparison.Ordinal))
        {
            return false;
        }

        var rest = xmlRef.AsSpan(3);
        return (rest.Length == 32 && Guid.TryParseExact(rest, "N", out guid)) ||
               (rest.Length == 36 && Guid.TryParseExact(rest, "D", out guid));
    }

    private static bool TryExtractUrbanistGuid(string? xmlId, string prefix, out Guid guid)
    {
        guid = Guid.Empty;
        if (string.IsNullOrEmpty(xmlId) || !xmlId.StartsWith(prefix, StringComparison.Ordinal))
        {
            return false;
        }

        var rest = xmlId.AsSpan(prefix.Length);
        return rest.Length == 32 && Guid.TryParseExact(rest, "N", out guid);
    }

    private static Guid ResolveId(string xmlId, string scope, string urbanistPrefix, out bool hasUrbanistGuid)
    {
        if (TryExtractUrbanistGuid(xmlId, urbanistPrefix, out var extracted))
        {
            hasUrbanistGuid = true;
            return extracted;
        }

        hasUrbanistGuid = false;
        return CreateUuidV5(UuidV5Namespace, $"{scope}:{xmlId}");
    }

    private static Guid CreateUuidV5(Guid namespaceId, string name)
    {
        var nsBytes = namespaceId.ToByteArray();
        SwapGuidByteOrder(nsBytes);

        var nameBytes = Encoding.UTF8.GetBytes(name);
        var hashInput = new byte[nsBytes.Length + nameBytes.Length];
        Buffer.BlockCopy(nsBytes, 0, hashInput, 0, nsBytes.Length);
        Buffer.BlockCopy(nameBytes, 0, hashInput, nsBytes.Length, nameBytes.Length);

        var hash = SHA1.HashData(hashInput);
        var newGuid = new byte[16];
        Array.Copy(hash, 0, newGuid, 0, 16);

        // Version 5 (0101)
        newGuid[6] = (byte)((newGuid[6] & 0x0F) | 0x50);
        // Variant RFC 4122 (10xx)
        newGuid[8] = (byte)((newGuid[8] & 0x3F) | 0x80);

        SwapGuidByteOrder(newGuid);
        return new Guid(newGuid);
    }

    private static void SwapGuidByteOrder(byte[] bytes)
    {
        (bytes[0], bytes[3]) = (bytes[3], bytes[0]);
        (bytes[1], bytes[2]) = (bytes[2], bytes[1]);
        (bytes[4], bytes[5]) = (bytes[5], bytes[4]);
        (bytes[6], bytes[7]) = (bytes[7], bytes[6]);
    }

    private static bool TryParseXmlBool(string? raw, out bool value)
    {
        value = false;
        if (string.IsNullOrWhiteSpace(raw)) return false;
        var t = raw.Trim();
        if (string.Equals(t, "true", StringComparison.OrdinalIgnoreCase) || t == "1")
        {
            value = true;
            return true;
        }
        if (string.Equals(t, "false", StringComparison.OrdinalIgnoreCase) || t == "0")
        {
            value = false;
            return true;
        }
        return false;
    }

    private static bool TryParseNonNegativeDecimal(string? raw, out decimal value)
    {
        value = 0m;
        if (string.IsNullOrWhiteSpace(raw)) return false;
        return decimal.TryParse(raw.Trim(), NumberStyles.Number, CultureInfo.InvariantCulture, out value) && value >= 0m;
    }

    private static double ParseCoordinate(string? raw, double fallback) =>
        TryParseFiniteDouble(raw, out var val) ? val : fallback;

    private static double ParsePositiveSize(string? raw, double fallback) =>
        TryParseFiniteDouble(raw, out var val) && val > 0d ? val : fallback;

    private static bool TryParseFiniteDouble(string? raw, out double value)
    {
        if (!string.IsNullOrWhiteSpace(raw) &&
            double.TryParse(raw.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out value) &&
            double.IsFinite(value))
        {
            return true;
        }
        value = 0d;
        return false;
    }

    private static bool IsViewsBranch(
        ParsedOrgItem item,
        IReadOnlyDictionary<string, ParsedElement> elementsByXmlId,
        IReadOnlyDictionary<string, ParsedView> viewsByXmlId)
    {
        if (!string.IsNullOrEmpty(item.IdentifierRef))
        {
            return false;
        }

        if (string.Equals(item.XmlId, "org-views-root", StringComparison.Ordinal) ||
            (item.XmlId is not null && item.XmlId.StartsWith("org-views-ws-", StringComparison.Ordinal)))
        {
            return true;
        }

        var refs = CollectIdentifierRefs(item).ToList();
        var hasViews = refs.Any(viewsByXmlId.ContainsKey);
        var hasElements = refs.Any(elementsByXmlId.ContainsKey);
        if (hasViews && !hasElements)
        {
            return true;
        }

        var label = item.Label?.Trim();
        return !hasElements &&
               (string.Equals(label, "Views", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(label, "Ansichten", StringComparison.OrdinalIgnoreCase));
    }

    private static IEnumerable<string> CollectIdentifierRefs(ParsedOrgItem item)
    {
        if (!string.IsNullOrEmpty(item.IdentifierRef))
        {
            yield return item.IdentifierRef;
        }
        foreach (var child in item.Children)
        {
            foreach (var r in CollectIdentifierRefs(child))
            {
                yield return r;
            }
        }
    }

    private static IEnumerable<ParsedOrgItem> FlattenOrgItems(IEnumerable<ParsedOrgItem> items)
    {
        foreach (var item in items)
        {
            yield return item;
            foreach (var child in FlattenOrgItems(item.Children))
            {
                yield return child;
            }
        }
    }

    private static IEnumerable<(XElement Element, int Index)> OrderXmlEndpoints(IEnumerable<XElement> elements)
    {
        var entries = elements.Select((element, index) => (Element: element, Index: index + 1)).ToList();
        var byId = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var (element, index) in entries)
        {
            if (element.Attribute("identifier")?.Value.Trim() is { Length: > 0 } id)
                byId.TryAdd(id, index);
        }

        var dependencies = new Dictionary<int, int>();
        var dependents = new Dictionary<int, List<int>>();
        var ready = new PriorityQueue<int, int>();
        foreach (var (element, index) in entries)
        {
            var references = new[] { element.Attribute("source")?.Value.Trim(), element.Attribute("target")?.Value.Trim() }
                .OfType<string>().Where(byId.ContainsKey).Select(reference => byId[reference]).Distinct().ToList();
            dependencies[index] = references.Count;
            if (references.Count == 0)
                ready.Enqueue(index, index);
            foreach (var reference in references)
            {
                if (!dependents.TryGetValue(reference, out var list))
                    dependents[reference] = list = [];
                list.Add(index);
            }
        }

        while (ready.TryDequeue(out var index, out _))
        {
            yield return entries[index - 1];
            foreach (var dependent in dependents.GetValueOrDefault(index) ?? [])
            {
                if (--dependencies[dependent] == 0)
                    ready.Enqueue(dependent, dependent);
            }
        }

        // Leave cyclic references unresolved so the caller can report their original XML positions.
        foreach (var entry in entries.Where(entry => dependencies[entry.Index] > 0))
            yield return entry;
    }

    private static List<ImportPackage> OrderPackagesTopologically(List<ImportPackage> packages)
    {
        var remaining = new Queue<ImportPackage>(packages);
        var inserted = new HashSet<Guid>();
        var ordered = new List<ImportPackage>(packages.Count);

        var maxIterations = packages.Count * packages.Count + packages.Count + 1;
        var iterations = 0;

        while (remaining.Count > 0 && iterations++ < maxIterations)
        {
            var pkg = remaining.Dequeue();
            if (!pkg.ParentPackageId.HasValue || inserted.Contains(pkg.ParentPackageId.Value))
            {
                ordered.Add(pkg);
                inserted.Add(pkg.Id);
            }
            else
            {
                remaining.Enqueue(pkg);
            }
        }

        while (remaining.Count > 0)
        {
            ordered.Add(remaining.Dequeue());
        }

        return ordered;
    }

    private static string MakeUniqueWorkspaceName(string baseName, HashSet<string> existingNames) =>
        MakeUniqueName(baseName, existingNames, "Importierter Workspace", 200);

    private static string MakeUniqueViewName(string baseName, HashSet<string> existingNames) =>
        MakeUniqueName(baseName, existingNames, "Importierte View", 200);

    private static string MakeUniqueName(string baseName, HashSet<string> existingNames, string fallback, int maxLen)
    {
        var trimmed = string.IsNullOrWhiteSpace(baseName) ? fallback : baseName.Trim();
        if (trimmed.Length > maxLen) trimmed = trimmed[..maxLen];

        if (!existingNames.Contains(trimmed))
        {
            return trimmed;
        }

        const string importSuffix = " (Import)";
        var firstBase = trimmed.Length + importSuffix.Length > maxLen
            ? trimmed[..(maxLen - importSuffix.Length)]
            : trimmed;
        var firstCandidate = firstBase + importSuffix;
        if (!existingNames.Contains(firstCandidate))
        {
            return firstCandidate;
        }

        var counter = 2;
        while (true)
        {
            var suffix = $" (Import {counter++})";
            var b = trimmed.Length + suffix.Length > maxLen
                ? trimmed[..(maxLen - suffix.Length)]
                : trimmed;
            var candidate = b + suffix;
            if (!existingNames.Contains(candidate))
            {
                return candidate;
            }
        }
    }

    // -----------------------------------------------------------------------
    // Internal Data Structures
    // -----------------------------------------------------------------------

    private sealed record PropertyDefInfo(string Identifier, string Name, string DataType);

    private sealed record RawProperty(string Name, string DataType, string Value);

    private sealed record ParsedElement(
        Guid Id,
        bool HasUrbanistGuid,
        string XmlId,
        string XPath,
        string ElementType,
        string Title,
        bool HasExplicitName,
        string Alias,
        string Description,
        string? ExternalUrl,
        string? Stereotype,
        string? VendorSupportEndDate,
        decimal? TechnologyAnnualCost,
        string? TechnologyStandardStatus,
        string? LastReviewedAt,
        string? OwnerRaw,
        string? WorkspaceProp,
        ImportDataGovernance? DataGovernance,
        List<ElementTagDto> Tags,
        ImportPortfolioAssessment? ApplicationAssessment,
        ImportCapabilityAssessment? CapabilityAssessment);

    private sealed record ParsedRelationship(
        Guid Id,
        bool HasUrbanistGuid,
        string XmlId,
        string XPath,
        Guid? SourceElementId,
        Guid? TargetElementId,
        Guid? SourceRelationshipId,
        Guid? TargetRelationshipId,
        string RelationshipType,
        string Name,
        string Description,
        string? AccessType,
        string? InfluenceModifier,
        bool? IsDirected,
        string? Stereotype,
        string? CrudFlags,
        bool? IsSystemOfRecord,
        IReadOnlyList<string> ExchangedObjectXmlRefs);

    private sealed record ParsedViewNode(
        Guid Id,
        string XmlId,
        Guid ElementId,
        Guid? ParentNodeId,
        double X,
        double Y,
        double Width,
        double Height);

    private sealed record ParsedViewEdge(
        Guid Id,
        Guid RelationshipId,
        Guid? SourceNodeId,
        Guid? TargetNodeId,
        List<EdgeWaypointDto>? Waypoints,
        string? SourceHandle = null,
        string? TargetHandle = null,
        Guid? SourceEdgeId = null,
        Guid? TargetEdgeId = null);

    private sealed record ParsedView(
        Guid Id,
        bool HasUrbanistGuid,
        string XmlId,
        string XPath,
        string Name,
        bool HasExplicitName,
        string ViewType,
        string Description,
        string? Status,
        string? OwnerRaw,
        string? WorkspaceProp,
        string? ViewpointProperty,
        Guid? ExampleViewpointId,
        List<ParsedViewNode> Nodes,
        List<ParsedViewEdge> Edges);

    private sealed record ParsedOrgItem(
        string? XmlId,
        string? IdentifierRef,
        string? Label,
        string XPath,
        List<ParsedOrgItem> Children);

    private sealed record ParsedDocument(
        string ModelName,
        string ModelDescription,
        List<ParsedElement> Elements,
        List<ParsedRelationship> Relationships,
        List<ParsedView> Views,
        List<ParsedOrgItem> OrgTopItems,
        List<ImportWarningDto> Warnings,
        int SkippedElements,
        int SkippedRelationships,
        int SkippedViews,
        int SkippedNodes,
        int SkippedEdges);

    private sealed record WorkspaceCluster(
        string Key,
        string Name,
        string Description,
        List<ParsedElement> Elements,
        List<ParsedRelationship> Relationships,
        List<ParsedView> Views,
        List<ParsedOrgItem> OrgElementItems,
        List<ParsedOrgItem>? OrgViewItems,
        bool FlattenWorkspaceFolders,
        int SkippedElements,
        int SkippedRelationships,
        int SkippedViews,
        int SkippedNodes,
        int SkippedEdges,
        List<ImportWarningDto> ClusterWarnings);

    private sealed class SplitClusterBuilder(string key, string name)
    {
        public string Key { get; } = key;
        public string Name { get; } = name;
        public Dictionary<Guid, ParsedElement> ElementSet { get; } = new();
        public List<ParsedRelationship> Relationships { get; } = [];
        public Dictionary<Guid, ParsedView> ViewSet { get; } = new();
        public List<ParsedOrgItem> OrgElementItems { get; } = [];
        public List<ParsedOrgItem> OrgViewItems { get; } = [];
        public List<ImportWarningDto> ClusterWarnings { get; } = [];
        public int SkippedRelationships { get; set; }
        public int SkippedNodes { get; set; }
        public int SkippedEdges { get; set; }
    }

    private sealed record ParseOutcome(
        ParsedDocument? Document,
        string? ErrorMessage,
        IReadOnlyList<ImportErrorDto> Errors)
    {
        public static ParseOutcome Ok(ParsedDocument doc) => new(doc, null, []);
        public static ParseOutcome Fail(string msg, IReadOnlyList<ImportErrorDto> errors) => new(null, msg, errors);
    }
}
