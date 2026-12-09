using EaTool.Api.Contracts;
using EaTool.Api.Data;
using EaTool.Api.Domain;
using EaTool.Api.Services.Mcp;
using EaTool.Api.Services.Portfolio;
using Microsoft.EntityFrameworkCore;

namespace EaTool.Api.Services.Analysis;

/// <summary>
/// Loads workspace (and optionally authorized linked catalog workspace) graph contexts, executes
/// <see cref="InformationFlowCalculator"/>, and materializes a live flow graph into an editable
/// <see cref="DiagramView"/> without inventing new semantic elements or relationships.
/// </summary>
public sealed class InformationFlowService
{
    private readonly EaToolDbContext _db;
    private readonly ProjectAccessService _accessService;
    private readonly CollaborationNotifier _notifier;
    private readonly TimeProvider _timeProvider;

    public InformationFlowService(
        EaToolDbContext db,
        ProjectAccessService accessService,
        CollaborationNotifier notifier,
        TimeProvider timeProvider)
    {
        _db = db;
        _accessService = accessService;
        _notifier = notifier;
        _timeProvider = timeProvider;
    }

    public async Task<AnalysisServiceResult<InformationFlowResponseDto>> AnalyzeAsync(
        Guid projectId,
        InformationFlowOptions? options = null,
        Guid? linkedWorkspaceReader = null,
        CancellationToken ct = default)
    {
        options ??= new InformationFlowOptions();
        var primary = await LoadWorkspaceContextAsync(projectId, ct);
        if (primary is null)
        {
            return AnalysisServiceResult<InformationFlowResponseDto>.Fail(
                StatusCodes.Status404NotFound,
                "Workspace wurde nicht gefunden.");
        }

        var combinedElements = new List<ModelElement>(primary.Elements);
        var combinedRelationships = new List<ModelRelationship>(primary.Relationships);
        var workspaceNames = new Dictionary<Guid, string> { [primary.ProjectId] = primary.ProjectName };
        var packagePaths = new Dictionary<Guid, string>(primary.PackagePaths);
        var appMeta = new Dictionary<Guid, InformationFlowAppMeta>(primary.AppMetaByElementId);
        var viewsByElement = new Dictionary<Guid, IReadOnlyList<ImpactViewRefDto>>(primary.ViewsByElementId);

        if (options.IncludeLinkedWorkspaces && linkedWorkspaceReader is Guid readerId)
        {
            await AppendLinkedWorkspacesAsync(
                primary,
                readerId,
                combinedElements,
                combinedRelationships,
                workspaceNames,
                packagePaths,
                appMeta,
                viewsByElement,
                ct);
        }

        var input = new InformationFlowInput
        {
            ProjectId = projectId,
            GeneratedAtUtc = _timeProvider.GetUtcNow().UtcDateTime,
            Elements = combinedElements,
            Relationships = combinedRelationships,
            WorkspaceNamesById = workspaceNames,
            PackagePathsById = packagePaths,
            AppMetaByElementId = appMeta,
            ViewsByElementId = viewsByElement
        };

        return AnalysisServiceResult<InformationFlowResponseDto>.Ok(
            InformationFlowCalculator.Analyze(input, options));
    }

    public async Task<AnalysisServiceResult<SaveInformationFlowViewResponseDto>> SaveAsDiagramViewAsync(
        Guid projectId,
        SaveInformationFlowViewRequest request,
        ProjectAccessResult access,
        CancellationToken ct = default)
    {
        var trimmedName = request.Name?.Trim() ?? string.Empty;
        if (trimmedName.Length == 0 || trimmedName.Length > 200)
        {
            return AnalysisServiceResult<SaveInformationFlowViewResponseDto>.Fail(
                StatusCodes.Status400BadRequest,
                "Der View-Name muss zwischen 1 und 200 Zeichen lang sein.");
        }

        var pkgExists = await _db.Packages
            .AsNoTracking()
            .AnyAsync(p => p.Id == request.TargetPackageId && p.ProjectId == projectId, ct);
        if (!pkgExists)
        {
            return AnalysisServiceResult<SaveInformationFlowViewResponseDto>.Fail(
                StatusCodes.Status400BadRequest,
                "Das ausgewählte Ziel-Package wurde in diesem Workspace nicht gefunden.");
        }

        if (!await _accessService.CanEditPackageAsync(access, projectId, request.TargetPackageId, ct))
        {
            return AnalysisServiceResult<SaveInformationFlowViewResponseDto>.Fail(
                StatusCodes.Status403Forbidden,
                "Keine Schreibberechtigung für das ausgewählte Abteilungs-Package.");
        }

        var primary = await LoadWorkspaceContextAsync(projectId, ct);
        if (primary is null)
        {
            return AnalysisServiceResult<SaveInformationFlowViewResponseDto>.Fail(
                StatusCodes.Status404NotFound,
                "Workspace wurde nicht gefunden.");
        }

        var flowOptions = new InformationFlowOptions(
            IncludeFlow: request.IncludeFlow,
            IncludeInterfacesAndServices: request.IncludeInterfacesAndServices,
            IncludeCrudDerived: request.IncludeCrudDerived,
            IncludeCollaborations: request.IncludeCollaborations,
            OnlyActiveLifecycle: request.OnlyActiveLifecycle,
            IncludeLinkedWorkspaces: false,
            FocusElementId: request.FocusElementId,
            Hops: request.Hops);

        var input = new InformationFlowInput
        {
            ProjectId = projectId,
            GeneratedAtUtc = _timeProvider.GetUtcNow().UtcDateTime,
            Elements = primary.Elements,
            Relationships = primary.Relationships,
            WorkspaceNamesById = new Dictionary<Guid, string> { [primary.ProjectId] = primary.ProjectName },
            PackagePathsById = primary.PackagePaths,
            AppMetaByElementId = primary.AppMetaByElementId,
            ViewsByElementId = primary.ViewsByElementId
        };

        var flowResult = InformationFlowCalculator.Analyze(input, flowOptions);
        var warnings = new List<string>();
        var skippedExternalCount = 0;

        HashSet<Guid>? filterIds = null;
        if (request.FilterElementIds is { Count: > 0 })
        {
            filterIds = request.FilterElementIds.ToHashSet();
            skippedExternalCount = request.FilterElementIds.Count(id => !primary.ElementsById.ContainsKey(id));
            if (skippedExternalCount > 0)
            {
                warnings.Add($"{skippedExternalCount} Element(e) aus verknüpften Workspaces wurden ausgelassen, da eine View nur Elemente des eigenen Workspaces darstellen kann.");
            }
        }

        var selectedAppNodes = flowResult.Nodes
            .Where(n => !n.IsExternalWorkspace && (filterIds is null || filterIds.Contains(n.ElementId)))
            .ToList();
        var selectedAppIds = selectedAppNodes.Select(n => n.ElementId).ToHashSet();

        if (selectedAppIds.Count == 0)
        {
            return AnalysisServiceResult<SaveInformationFlowViewResponseDto>.Fail(
                StatusCodes.Status400BadRequest,
                "Im ausgewählten Ausschnitt sind keine Applikationen vorhanden, die in einer View gespeichert werden können.");
        }

        var placedElementIds = new HashSet<Guid>(selectedAppIds);
        var placedRelationshipIds = new HashSet<Guid>();

        var selectedEdges = flowResult.Edges
            .Where(e => selectedAppIds.Contains(e.SourceElementId) && selectedAppIds.Contains(e.TargetElementId))
            .ToList();

        // Index structural ownership relationships for intermediates -> apps so mediated edges can be drawn cleanly
        var ownerLinksByIntermediateId = new Dictionary<Guid, List<ModelRelationship>>();
        foreach (var rel in primary.Relationships)
        {
            if (rel.RelationshipType is RelationshipTypes.Composition or RelationshipTypes.Aggregation or RelationshipTypes.Assignment or RelationshipTypes.Realization)
            {
                if (!ownerLinksByIntermediateId.TryGetValue(rel.TargetElementId!.Value, out var list))
                {
                    list = new List<ModelRelationship>();
                    ownerLinksByIntermediateId[rel.TargetElementId!.Value] = list;
                }
                list.Add(rel);
            }
        }

        void AddOwnerLinksFor(Guid intermediateId, Guid appId)
        {
            if (!ownerLinksByIntermediateId.TryGetValue(intermediateId, out var directLinks))
            {
                return;
            }

            foreach (var link in directLinks)
            {
                if (link.SourceElementId!.Value == appId)
                {
                    placedRelationshipIds.Add(link.Id);
                }
                else if (primary.ElementsById.TryGetValue(link.SourceElementId!.Value, out var midEl) &&
                         DataGovernanceCalculator.IsApplicationBehaviorType(midEl.ElementType) &&
                         ownerLinksByIntermediateId.TryGetValue(midEl.Id, out var behaviorLinks))
                {
                    foreach (var bLink in behaviorLinks)
                    {
                        if (bLink.SourceElementId!.Value == appId)
                        {
                            placedElementIds.Add(midEl.Id);
                            placedRelationshipIds.Add(bLink.Id);
                            placedRelationshipIds.Add(link.Id);
                        }
                    }
                }
            }
        }

        foreach (var edge in selectedEdges)
        {
            var needCrudNodes =
                edge.CouplingType == InformationFlowCouplingTypes.DerivedFromCrud ||
                (request.IncludeIntermediates && edge.Sources.Contains(InformationFlowSources.CrudDerived));

            foreach (var relId in edge.RelationshipIds)
            {
                if (!primary.RelationshipById.TryGetValue(relId, out var rel))
                {
                    continue;
                }

                if (selectedAppIds.Contains(rel.SourceElementId!.Value) && selectedAppIds.Contains(rel.TargetElementId!.Value))
                {
                    placedRelationshipIds.Add(rel.Id);
                    continue;
                }

                if (rel.RelationshipType == RelationshipTypes.Access)
                {
                    if (!needCrudNodes) continue;
                    if (!primary.ElementsById.ContainsKey(rel.SourceElementId!.Value) ||
                        !primary.ElementsById.ContainsKey(rel.TargetElementId!.Value))
                    {
                        continue;
                    }

                    placedElementIds.Add(rel.SourceElementId!.Value);
                    placedElementIds.Add(rel.TargetElementId!.Value);
                    placedRelationshipIds.Add(rel.Id);

                    if (!selectedAppIds.Contains(rel.SourceElementId!.Value))
                    {
                        AddOwnerLinksFor(rel.SourceElementId!.Value, edge.SourceElementId);
                        AddOwnerLinksFor(rel.SourceElementId!.Value, edge.TargetElementId);
                    }
                }
                else if (request.IncludeIntermediates)
                {
                    if (!primary.ElementsById.ContainsKey(rel.SourceElementId!.Value) ||
                        !primary.ElementsById.ContainsKey(rel.TargetElementId!.Value))
                    {
                        continue;
                    }

                    placedElementIds.Add(rel.SourceElementId!.Value);
                    placedElementIds.Add(rel.TargetElementId!.Value);
                    placedRelationshipIds.Add(rel.Id);

                    if (!selectedAppIds.Contains(rel.SourceElementId!.Value))
                    {
                        AddOwnerLinksFor(rel.SourceElementId!.Value, edge.SourceElementId);
                        AddOwnerLinksFor(rel.SourceElementId!.Value, edge.TargetElementId);
                    }
                    if (!selectedAppIds.Contains(rel.TargetElementId!.Value))
                    {
                        AddOwnerLinksFor(rel.TargetElementId!.Value, edge.SourceElementId);
                        AddOwnerLinksFor(rel.TargetElementId!.Value, edge.TargetElementId);
                    }
                }
            }
        }

        // Compute deterministic grid positions on 10px/20px grid
        var boxes = ComputeGridLayout(
            placedElementIds,
            placedRelationshipIds,
            primary.ElementsById,
            primary.RelationshipById,
            selectedAppIds);

        var viewId = Guid.NewGuid();
        var shortCode = await ViewShortCodeGenerator.GenerateUniqueAsync(_db, ct: ct);
        var nextSortOrder =
            (await _db.DiagramViews
                .Where(v => v.ProjectId == projectId && v.PackageId == request.TargetPackageId)
                .Select(v => (int?)v.SortOrder)
                .MaxAsync(ct) ?? -1) + 1;

        var view = new DiagramView
        {
            Id = viewId,
            ProjectId = projectId,
            PackageId = request.TargetPackageId,
            ShortCode = shortCode,
            Name = trimmedName,
            ViewType = ViewTypes.ArchiMateApplication,
            Description = "Automatisch aus der Informationsflussgrafik erzeugt.",
            Status = ViewStatuses.Draft,
            IsLocked = false,
            UpdatedAt = _timeProvider.GetUtcNow().UtcDateTime,
            UpdatedByUserId = access.UserId == Guid.Empty ? null : access.UserId,
            SortOrder = nextSortOrder
        };

        var viewNodeIdByElementId = new Dictionary<Guid, Guid>(placedElementIds.Count);
        foreach (var elId in placedElementIds.OrderBy(id => primary.ElementsById[id].Title, StringComparer.OrdinalIgnoreCase).ThenBy(id => id))
        {
            var box = boxes[elId];
            var nodeId = Guid.NewGuid();
            viewNodeIdByElementId[elId] = nodeId;
            view.Nodes.Add(new ViewNode
            {
                Id = nodeId,
                ViewId = viewId,
                ElementId = elId,
                X = box.X,
                Y = box.Y,
                Width = box.Width,
                Height = box.Height
            });
        }

        var emptyWaypoints = DtoMapper.SerializeWaypoints(Array.Empty<EdgeWaypointDto>());
        foreach (var relId in placedRelationshipIds.OrderBy(id => id))
        {
            var rel = primary.RelationshipById[relId];
            if (rel.SourceElementId!.Value == rel.TargetElementId!.Value ||
                !viewNodeIdByElementId.TryGetValue(rel.SourceElementId!.Value, out var srcNodeId) ||
                !viewNodeIdByElementId.TryGetValue(rel.TargetElementId!.Value, out var tgtNodeId))
            {
                continue;
            }

            var (srcHandle, tgtHandle) = McpDiagramLayoutHelper.ResolveEdgeHandles(
                boxes[rel.SourceElementId!.Value],
                boxes[rel.TargetElementId!.Value],
                null,
                null);

            view.Edges.Add(new ViewEdge
            {
                Id = Guid.NewGuid(),
                ViewId = viewId,
                RelationshipId = rel.Id,
                SourceNodeId = srcNodeId,
                TargetNodeId = tgtNodeId,
                SourceHandle = srcHandle,
                TargetHandle = tgtHandle,
                WaypointsJson = emptyWaypoints
            });
        }

        _db.DiagramViews.Add(view);
        await _db.SaveChangesAsync(ct);

        if (view.UpdatedByUserId.HasValue)
        {
            await _db.Entry(view).Reference(v => v.UpdatedByUser).LoadAsync(ct);
        }

        var dto = view.ToDto();
        await _notifier.ViewCreatedAsync(projectId, dto, ct);

        return AnalysisServiceResult<SaveInformationFlowViewResponseDto>.Ok(
            new SaveInformationFlowViewResponseDto(
                View: dto,
                PlacedNodeCount: view.Nodes.Count,
                PlacedEdgeCount: view.Edges.Count,
                SkippedExternalNodeCount: skippedExternalCount,
                Warnings: warnings));
    }

    private async Task AppendLinkedWorkspacesAsync(
        WorkspaceContext primary,
        Guid readerId,
        List<ModelElement> combinedElements,
        List<ModelRelationship> combinedRelationships,
        Dictionary<Guid, string> workspaceNames,
        Dictionary<Guid, string> packagePaths,
        Dictionary<Guid, InformationFlowAppMeta> appMeta,
        Dictionary<Guid, IReadOnlyList<ImpactViewRefDto>> viewsByElement,
        CancellationToken ct)
    {
        var publications = await _db.CatalogEntries
            .AsNoTracking()
            .Where(e => e.TenantId == primary.TenantId)
            .Select(e => new { e.Id, e.SourceElementId, e.ProjectId })
            .ToListAsync(ct);

        if (publications.Count == 0)
        {
            return;
        }

        var entryBySourceElement = publications.ToDictionary(e => e.SourceElementId, e => e);
        var entryById = publications.ToDictionary(e => e.Id, e => e);

        // Map CatalogEntryId -> canonical element in primary workspace
        var canonicalPrimaryByEntryId = new Dictionary<Guid, ModelElement>();
        foreach (var el in primary.Elements)
        {
            if (entryBySourceElement.TryGetValue(el.Id, out var pub))
            {
                canonicalPrimaryByEntryId[pub.Id] = el;
            }
            else if (el.CatalogEntryId is Guid entryId && entryById.ContainsKey(entryId))
            {
                canonicalPrimaryByEntryId.TryAdd(entryId, el);
            }
        }

        if (canonicalPrimaryByEntryId.Count == 0)
        {
            return;
        }

        var entryIds = canonicalPrimaryByEntryId.Keys.ToHashSet();
        var copies = await _db.ModelElements
            .AsNoTracking()
            .Where(e => e.CatalogTenantId == primary.TenantId &&
                        e.CatalogEntryId != null &&
                        entryIds.Contains(e.CatalogEntryId.Value))
            .Select(e => new { e.ProjectId, e.Id, EntryId = e.CatalogEntryId!.Value })
            .ToListAsync(ct);

        var candidateProjectIds = new HashSet<Guid>();
        foreach (var c in copies)
        {
            if (c.ProjectId != primary.ProjectId)
            {
                candidateProjectIds.Add(c.ProjectId);
            }
        }
        foreach (var entryId in entryIds)
        {
            var originProjectId = entryById[entryId].ProjectId;
            if (originProjectId != primary.ProjectId)
            {
                candidateProjectIds.Add(originProjectId);
            }
        }

        foreach (var linkedProjectId in candidateProjectIds)
        {
            var access = await _accessService.GetProjectAccessAsync(readerId, linkedProjectId, ct);
            if (!access.CanRead)
            {
                continue;
            }

            var linked = await LoadWorkspaceContextAsync(linkedProjectId, ct);
            if (linked is null)
            {
                continue;
            }

            workspaceNames[linked.ProjectId] = linked.ProjectName;
            foreach (var kv in linked.PackagePaths)
            {
                packagePaths.TryAdd(kv.Key, kv.Value);
            }

            // Build remap from linked element IDs that correspond to a catalog-shared element in primary workspace
            var remap = new Dictionary<Guid, Guid>();
            foreach (var el in linked.Elements)
            {
                if (entryBySourceElement.TryGetValue(el.Id, out var pub) &&
                    canonicalPrimaryByEntryId.TryGetValue(pub.Id, out var primaryMatch))
                {
                    remap[el.Id] = primaryMatch.Id;
                }
                else if (el.CatalogEntryId is Guid eid &&
                         canonicalPrimaryByEntryId.TryGetValue(eid, out var primaryRefMatch))
                {
                    remap[el.Id] = primaryRefMatch.Id;
                }
            }

            if (remap.Count == 0)
            {
                continue;
            }

            foreach (var el in linked.Elements)
            {
                if (remap.ContainsKey(el.Id))
                {
                    // If primary had a catalog reference without its own portfolio assessment, keep primary's element
                    // but enrich empty AppMeta from the origin element if needed.
                    var canonicalId = remap[el.Id];
                    if (linked.AppMetaByElementId.TryGetValue(el.Id, out var originMeta) &&
                        !appMeta.ContainsKey(canonicalId))
                    {
                        appMeta[canonicalId] = originMeta;
                    }
                    continue;
                }

                combinedElements.Add(el);
                if (linked.AppMetaByElementId.TryGetValue(el.Id, out var meta))
                {
                    appMeta[el.Id] = meta;
                }
                if (linked.ViewsByElementId.TryGetValue(el.Id, out var vrefs))
                {
                    viewsByElement[el.Id] = vrefs;
                }
            }

            foreach (var rel in linked.Relationships)
            {
                var remappedSrc = remap.GetValueOrDefault(rel.SourceElementId!.Value, rel.SourceElementId!.Value);
                var remappedTgt = remap.GetValueOrDefault(rel.TargetElementId!.Value, rel.TargetElementId!.Value);
                var hasRemappedEo = rel.ExchangedObjects.Any(eo => remap.ContainsKey(eo.ElementId));

                if (remappedSrc == rel.SourceElementId!.Value &&
                    remappedTgt == rel.TargetElementId!.Value &&
                    !hasRemappedEo)
                {
                    combinedRelationships.Add(rel);
                    continue;
                }

                var clone = new ModelRelationship
                {
                    Id = rel.Id,
                    ProjectId = rel.ProjectId,
                    SourceElementId = remappedSrc,
                    TargetElementId = remappedTgt,
                    RelationshipType = rel.RelationshipType,
                    Name = rel.Name,
                    Description = rel.Description,
                    AccessType = rel.AccessType,
                    InfluenceModifier = rel.InfluenceModifier,
                    IsDirected = rel.IsDirected,
                    SourceMultiplicity = rel.SourceMultiplicity,
                    TargetMultiplicity = rel.TargetMultiplicity,
                    SourceRole = rel.SourceRole,
                    TargetRole = rel.TargetRole,
                    Stereotype = rel.Stereotype,
                    IsDefaultFlow = rel.IsDefaultFlow,
                    ConditionExpression = rel.ConditionExpression,
                    CrudFlags = rel.CrudFlags,
                    IsSystemOfRecord = rel.IsSystemOfRecord,
                    ExchangedObjects = rel.ExchangedObjects.Select(eo => new RelationshipExchangedObject
                    {
                        RelationshipId = eo.RelationshipId,
                        ElementId = remap.GetValueOrDefault(eo.ElementId, eo.ElementId),
                        SortOrder = eo.SortOrder
                    }).ToList()
                };
                combinedRelationships.Add(clone);
            }
        }
    }

    private sealed class WorkspaceContext
    {
        public required Guid ProjectId { get; init; }
        public required Guid TenantId { get; init; }
        public required string ProjectName { get; init; }
        public required Dictionary<Guid, string> PackagePaths { get; init; }
        public required List<ModelElement> Elements { get; init; }
        public required Dictionary<Guid, ModelElement> ElementsById { get; init; }
        public required List<ModelRelationship> Relationships { get; init; }
        public required Dictionary<Guid, ModelRelationship> RelationshipById { get; init; }
        public required Dictionary<Guid, InformationFlowAppMeta> AppMetaByElementId { get; init; }
        public required Dictionary<Guid, IReadOnlyList<ImpactViewRefDto>> ViewsByElementId { get; init; }
    }

    private async Task<WorkspaceContext?> LoadWorkspaceContextAsync(Guid projectId, CancellationToken ct)
    {
        var project = await _db.Projects
            .AsNoTracking()
            .Where(p => p.Id == projectId)
            .Select(p => new { p.Id, p.Name, p.TenantId })
            .SingleOrDefaultAsync(ct);

        if (project is null)
        {
            return null;
        }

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
            .Include(e => e.OwnerUser)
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

        var bizThreshold = portfolioConfig?.BusinessThreshold ?? PortfolioDefaults.DefaultThreshold;
        var techThreshold = portfolioConfig?.TechnicalThreshold ?? PortfolioDefaults.DefaultThreshold;
        var assessmentByElementId = assessments.ToDictionary(a => a.ElementId);
        var appMetaMap = new Dictionary<Guid, InformationFlowAppMeta>();

        foreach (var el in elements.Where(e =>
                     e.ElementType == ElementTypes.ArchiMateApplicationComponent ||
                     e.ElementType == ElementTypes.ArchiMateApplicationCollaboration))
        {
            assessmentByElementId.TryGetValue(el.Id, out var assessment);
            var scoreMap = assessment?.CriterionScores.ToDictionary(s => s.CriterionId, s => s.Score)
                           ?? new Dictionary<Guid, int>();
            var calc = PortfolioCalculator.Calculate(portfolioCriteria, scoreMap, bizThreshold, techThreshold);
            var manualRec = string.IsNullOrWhiteSpace(assessment?.ManualRecommendation) ? null : assessment!.ManualRecommendation;
            var effRec = el.ElementType == ElementTypes.ArchiMateApplicationComponent
                ? (manualRec ?? calc.AutoRecommendation)
                : null;
            var ownerDisplay = el.OwnerUser?.DisplayName
                               ?? (el.CatalogEntryId.HasValue && !string.IsNullOrWhiteSpace(el.CatalogOwner) ? el.CatalogOwner : null)
                               ?? (string.IsNullOrWhiteSpace(assessment?.Owner) ? null : assessment!.Owner);

            appMetaMap[el.Id] = new InformationFlowAppMeta(
                EffectiveRecommendation: effRec,
                BusinessCriticality: assessment?.BusinessCriticality,
                LifecycleStatus: assessment?.LifecycleStatus,
                EndOfLifeDate: assessment?.EndOfLifeDate,
                OrganizationalUnit: assessment?.OrganizationalUnit,
                ApplicationCategory: assessment?.ApplicationCategory,
                OwnerDisplayName: ownerDisplay);
        }

        return new WorkspaceContext
        {
            ProjectId = project.Id,
            TenantId = project.TenantId,
            ProjectName = project.Name,
            PackagePaths = packagePaths,
            Elements = elements,
            ElementsById = elements.ToDictionary(e => e.Id),
            Relationships = relationships,
            RelationshipById = relationships.ToDictionary(r => r.Id),
            AppMetaByElementId = appMetaMap,
            ViewsByElementId = viewsByElementId.ToDictionary(kv => kv.Key, kv => (IReadOnlyList<ImpactViewRefDto>)kv.Value)
        };
    }

    private static Dictionary<Guid, McpDiagramLayoutHelper.ComputedBox> ComputeGridLayout(
        HashSet<Guid> placedElementIds,
        HashSet<Guid> placedRelationshipIds,
        Dictionary<Guid, ModelElement> elementsById,
        Dictionary<Guid, ModelRelationship> relationshipById,
        HashSet<Guid> primaryAppIds)
    {
        var inDegree = placedElementIds.ToDictionary(id => id, _ => 0);
        var outgoing = placedElementIds.ToDictionary(id => id, _ => new List<Guid>());

        foreach (var relId in placedRelationshipIds)
        {
            var rel = relationshipById[relId];
            if (rel.SourceElementId!.Value == rel.TargetElementId!.Value ||
                !placedElementIds.Contains(rel.SourceElementId!.Value) ||
                !placedElementIds.Contains(rel.TargetElementId!.Value))
            {
                continue;
            }
            outgoing[rel.SourceElementId!.Value].Add(rel.TargetElementId!.Value);
            inDegree[rel.TargetElementId!.Value]++;
        }

        // Kahn's topological layering (cycles broken cleanly by lowest remaining inDegree)
        var colOf = new Dictionary<Guid, int>(placedElementIds.Count);
        var remaining = new HashSet<Guid>(placedElementIds);
        var currentCol = 0;

        while (remaining.Count > 0)
        {
            var layer = remaining
                .Where(id => inDegree[id] <= 0)
                .OrderBy(id => primaryAppIds.Contains(id) ? 0 : 1)
                .ThenBy(id => elementsById[id].Title, StringComparer.OrdinalIgnoreCase)
                .ThenBy(id => id)
                .ToList();

            if (layer.Count == 0)
            {
                // Cycle breaker: pick node(s) with minimum in-degree
                var minIn = remaining.Min(id => inDegree[id]);
                layer = remaining
                    .Where(id => inDegree[id] == minIn)
                    .OrderBy(id => primaryAppIds.Contains(id) ? 0 : 1)
                    .ThenBy(id => elementsById[id].Title, StringComparer.OrdinalIgnoreCase)
                    .Take(1)
                    .ToList();
            }

            foreach (var id in layer)
            {
                colOf[id] = currentCol;
                remaining.Remove(id);
                foreach (var next in outgoing[id])
                {
                    if (remaining.Contains(next))
                    {
                        inDegree[next]--;
                    }
                }
            }

            currentCol++;
        }

        const double marginX = 80;
        const double marginY = 80;
        const double stepX = 300;
        const double stepY = 140;

        var boxes = new Dictionary<Guid, McpDiagramLayoutHelper.ComputedBox>(placedElementIds.Count);
        foreach (var colGroup in colOf.GroupBy(kv => kv.Value).OrderBy(g => g.Key))
        {
            var orderedInCol = colGroup
                .Select(kv => kv.Key)
                .OrderBy(id => primaryAppIds.Contains(id) ? 0 : 1)
                .ThenBy(id => elementsById[id].Title, StringComparer.OrdinalIgnoreCase)
                .ThenBy(id => id)
                .ToList();

            for (var row = 0; row < orderedInCol.Count; row++)
            {
                var elId = orderedInCol[row];
                var el = elementsById[elId];
                var isApp = primaryAppIds.Contains(elId);
                var w = NodeSizing.SnapSize(el.ElementType, isApp ? 220 : 180);
                var h = NodeSizing.SnapSize(el.ElementType, isApp ? 100 : 80);
                var x = NodeSizing.SnapToGrid(marginX + colGroup.Key * stepX);
                var y = NodeSizing.SnapToGrid(marginY + row * stepY);
                boxes[elId] = new McpDiagramLayoutHelper.ComputedBox(x, y, w, h);
            }
        }

        return boxes;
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
