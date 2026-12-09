using System.Text.Json;
using System.Text.Json.Nodes;
using EaTool.Api.Contracts;
using EaTool.Api.Data;
using EaTool.Api.Domain;
using EaTool.Api.Services.Portfolio;
using Json.Schema;
using Microsoft.EntityFrameworkCore;

namespace EaTool.Api.Services;

public sealed class ViewImportOutcome
{
    public int StatusCode { get; init; }
    public ViewImportResultDto? Result { get; init; }
    public ImportErrorResponse? Error { get; init; }

    public static ViewImportOutcome Created(ViewImportResultDto result) =>
        new() { StatusCode = StatusCodes.Status201Created, Result = result };

    public static ViewImportOutcome Fail(int statusCode, string message, IReadOnlyList<ImportErrorDto> errors) =>
        new() { StatusCode = statusCode, Error = new ImportErrorResponse(message, errors) };
}

public sealed class ViewImportService
{
    private const string SchemaFileName = "ea-view-v1.schema.json";

    private static readonly JsonSerializerOptions DeserializerOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    private static readonly Lazy<JsonSchema> CompiledSchema = new(() => ImportSchemaHelper.LoadSchema(SchemaFileName));

    private readonly EaToolDbContext _db;
    private readonly ProjectAccessService _accessService;
    private readonly CollaborationNotifier _notifier;

    public ViewImportService(
        EaToolDbContext db,
        ProjectAccessService accessService,
        CollaborationNotifier notifier)
    {
        _db = db;
        _accessService = accessService;
        _notifier = notifier;
    }

    public async Task<ViewImportOutcome> ImportAsync(
        Guid projectId,
        Guid targetPackageId,
        string rawJson,
        string? viewNameOverride,
        string? elementMatchMode,
        ProjectAccessResult access,
        Guid? currentUserId,
        CancellationToken ct = default,
        bool isPlatformAdmin = false)
    {
        if (targetPackageId == Guid.Empty)
        {
            return ViewImportOutcome.Fail(
                StatusCodes.Status400BadRequest,
                "Bitte wähle ein gültiges Ziel-Package in diesem Workspace aus.",
                [new ImportErrorDto("$.targetPackageId", null, "targetPackageId ist erforderlich.")]);
        }

        var targetPackageExists = await _db.Packages
            .AsNoTracking()
            .AnyAsync(p => p.Id == targetPackageId && p.ProjectId == projectId, ct);

        if (!targetPackageExists)
        {
            return ViewImportOutcome.Fail(
                StatusCodes.Status400BadRequest,
                "Das ausgewählte Ziel-Package gehört nicht zu diesem Workspace.",
                [new ImportErrorDto("$.targetPackageId", targetPackageId.ToString("D"), "Das Ziel-Package existiert in diesem Workspace nicht.")]);
        }

        if (!await _accessService.CanEditPackageAsync(access, projectId, targetPackageId, ct))
        {
            return ViewImportOutcome.Fail(
                StatusCodes.Status403Forbidden,
                "Keine Schreibberechtigung für das ausgewählte Abteilungs-Package.",
                [new ImportErrorDto("$.targetPackageId", targetPackageId.ToString("D"), "Fehlende Pflegehoheit für das Ziel-Package.")]);
        }

        var matchMode = string.IsNullOrWhiteSpace(elementMatchMode) ? "reuseById" : elementMatchMode.Trim();
        if (!string.Equals(matchMode, "reuseById", StringComparison.Ordinal) &&
            !string.Equals(matchMode, "alwaysCreateNew", StringComparison.Ordinal))
        {
            return ViewImportOutcome.Fail(
                StatusCodes.Status400BadRequest,
                $"Ungültiger Element-Abgleichsmodus „{matchMode}“.",
                [new ImportErrorDto("$.elementMatchMode", null, "Erlaubte Werte für elementMatchMode: reuseById, alwaysCreateNew.")]);
        }

        string? normalizedViewNameOverride = null;
        if (viewNameOverride is not null)
        {
            normalizedViewNameOverride = viewNameOverride.Trim();
            if (normalizedViewNameOverride.Length is 0 or > 200)
            {
                return ViewImportOutcome.Fail(
                    StatusCodes.Status400BadRequest,
                    "Der View-Name muss zwischen 1 und 200 Zeichen lang sein.",
                    [new ImportErrorDto("$.view.name", null, "Der angegebene View-Name ist leer oder länger als 200 Zeichen.")]);
            }
        }

        JsonNode? jsonNode;
        try
        {
            jsonNode = JsonNode.Parse(rawJson);
        }
        catch (JsonException ex)
        {
            return ViewImportOutcome.Fail(
                StatusCodes.Status400BadRequest,
                "Die JSON-Datei enthält ungültige Syntax.",
                [new ImportErrorDto("$", null, $"Ungültige JSON-Syntax: {ex.Message}")]);
        }

        if (jsonNode is null)
        {
            return ViewImportOutcome.Fail(
                StatusCodes.Status400BadRequest,
                "Die JSON-Datei ist leer.",
                [new ImportErrorDto("$", null, "Der JSON-Inhalt darf nicht leer sein.")]);
        }

        if (!ImportSchemaHelper.EvaluateSchema(CompiledSchema.Value, jsonNode, SchemaFileName, out var schemaErrors))
        {
            return ViewImportOutcome.Fail(
                StatusCodes.Status400BadRequest,
                "Die View-JSON-Datei entspricht nicht dem Schema ea-view-v1.",
                schemaErrors);
        }

        ViewImportPayload? payload;
        try
        {
            payload = jsonNode.Deserialize<ViewImportPayload>(DeserializerOptions);
        }
        catch (JsonException ex)
        {
            return ViewImportOutcome.Fail(
                StatusCodes.Status400BadRequest,
                "Die View-JSON-Datei konnte nicht eingelesen werden.",
                [new ImportErrorDto("$", null, ex.Message)]);
        }

        if (payload is null)
        {
            return ViewImportOutcome.Fail(
                StatusCodes.Status400BadRequest,
                "Die View-JSON-Datei konnte nicht eingelesen werden.",
                [new ImportErrorDto("$", null, "Die JSON-Struktur ist ungültig.")]);
        }

        var semanticErrors = ValidateSemantics(payload);
        if (semanticErrors.Count > 0)
        {
            return ViewImportOutcome.Fail(
                StatusCodes.Status400BadRequest,
                "Die semantische Prüfung der View-JSON-Datei ist fehlgeschlagen.",
                semanticErrors);
        }

        var reuseById = string.Equals(matchMode, "reuseById", StringComparison.Ordinal);

        await using var tx = await _db.Database.BeginTransactionAsync(ct);
        try
        {
            if (payload.View.ViewpointId.HasValue && ViewTypes.IsArchiMate(payload.View.ViewType))
                await new ViewpointService(_db).LockWorkspaceTenantAsync(projectId, ct);

            await RelationshipRuleService.LockWorkspaceAsync(_db, projectId, ct);
            var existingProjectElements = await _db.ModelElements
                .AsNoTracking()
                .Where(e => e.ProjectId == projectId)
                .Select(e => new WorkspaceElementLookup(e.Id, e.ElementType, e.Title))
                .ToDictionaryAsync(e => e.Id, ct);

            var existingProjectRelationships = await _db.ModelRelationships
                .AsNoTracking()
                .Where(r => r.ProjectId == projectId)
                .Select(r => new { r.Id, r.RelationshipType, r.SourceElementId, r.TargetElementId, r.SourceRelationshipId, r.TargetRelationshipId })
                .ToDictionaryAsync(r => r.Id, ct);

            var warnings = new List<string>();
            var elementIdMap = new Dictionary<Guid, Guid>(payload.Elements.Count);
            var reusedElementIds = new HashSet<Guid>();

            if (reuseById)
            {
                var idsToCheckGlobally = payload.Elements
                    .Where(el => !existingProjectElements.TryGetValue(el.Id, out var existing) ||
                                 !string.Equals(existing.ElementType, el.ElementType, StringComparison.Ordinal))
                    .Select(el => el.Id)
                    .ToList();

                var collidingGlobalElementIds = idsToCheckGlobally.Count == 0
                    ? new HashSet<Guid>()
                    : (await _db.ModelElements
                        .AsNoTracking()
                        .Where(e => idsToCheckGlobally.Contains(e.Id))
                        .Select(e => e.Id)
                        .ToListAsync(ct)).ToHashSet();

                foreach (var el in payload.Elements)
                {
                    if (existingProjectElements.TryGetValue(el.Id, out var existing))
                    {
                        if (string.Equals(existing.ElementType, el.ElementType, StringComparison.Ordinal))
                        {
                            elementIdMap[el.Id] = el.Id;
                            reusedElementIds.Add(el.Id);
                        }
                        else
                        {
                            elementIdMap[el.Id] = Guid.NewGuid();
                            warnings.Add($"Element „{el.Title}“ ({el.Id:D}): Im Ziel-Workspace existiert bereits ein Element vom Typ „{existing.ElementType}“ – als neues Element angelegt.");
                        }
                    }
                    else if (collidingGlobalElementIds.Contains(el.Id))
                    {
                        elementIdMap[el.Id] = Guid.NewGuid();
                        warnings.Add($"Element „{el.Title}“ ({el.Id:D}): Die ID wird bereits in einem anderen Workspace verwendet – eine neue ID wurde vergeben.");
                    }
                    else
                    {
                        elementIdMap[el.Id] = el.Id;
                    }
                }
            }
            else
            {
                foreach (var el in payload.Elements)
                {
                    elementIdMap[el.Id] = Guid.NewGuid();
                }
            }

            var relationshipIdMap = new Dictionary<Guid, Guid>(payload.Relationships.Count);
            var reusedRelationshipIds = new HashSet<Guid>();

            if (reuseById)
            {
                var candidateRelIds = payload.Relationships.Select(r => r.Id).ToList();
                var collidingGlobalRelIds = candidateRelIds.Count == 0
                    ? new HashSet<Guid>()
                    : (await _db.ModelRelationships
                        .AsNoTracking()
                        .Where(r => candidateRelIds.Contains(r.Id))
                        .Select(r => r.Id)
                        .ToListAsync(ct)).ToHashSet();

                var relationshipsById = payload.Relationships.ToDictionary(relationship => relationship.Id);
                foreach (var rel in payload.Relationships.OrderBy(DependencyDepth))
                {
                    var mappedSrc = rel.SourceElementId is { } source ? elementIdMap[source] : (Guid?)null;
                    var mappedDst = rel.TargetElementId is { } target ? elementIdMap[target] : (Guid?)null;
                    var mappedSrcRelationship = rel.SourceRelationshipId is { } sourceRelationship
                        ? relationshipIdMap[sourceRelationship] : (Guid?)null;
                    var mappedDstRelationship = rel.TargetRelationshipId is { } targetRelationship
                        ? relationshipIdMap[targetRelationship] : (Guid?)null;

                    if (existingProjectRelationships.TryGetValue(rel.Id, out var existingRel) &&
                        string.Equals(existingRel.RelationshipType, rel.RelationshipType, StringComparison.Ordinal) &&
                        existingRel.SourceElementId == mappedSrc &&
                        existingRel.TargetElementId == mappedDst &&
                        existingRel.SourceRelationshipId == mappedSrcRelationship &&
                        existingRel.TargetRelationshipId == mappedDstRelationship)
                    {
                        relationshipIdMap[rel.Id] = rel.Id;
                        reusedRelationshipIds.Add(rel.Id);
                    }
                    else if (collidingGlobalRelIds.Contains(rel.Id))
                    {
                        relationshipIdMap[rel.Id] = Guid.NewGuid();
                    }
                    else
                    {
                        relationshipIdMap[rel.Id] = rel.Id;
                    }
                }

                int DependencyDepth(ViewImportRelationship relationship)
                {
                    var depth = 0;
                    while ((relationship.SourceRelationshipId ?? relationship.TargetRelationshipId) is { } parentId)
                    {
                        relationship = relationshipsById[parentId];
                        depth++;
                    }
                    return depth;
                }
            }
            else
            {
                foreach (var rel in payload.Relationships)
                {
                    relationshipIdMap[rel.Id] = Guid.NewGuid();
                }
            }

            var (workspaceUsers, _) = await ModelImportValidationHelper.LoadWorkspaceMembersAndTeamsAsync(
                _db, projectId, includeInactiveUsers: false, ct);

            var nextElementSortOrder =
                (await _db.ModelElements
                    .Where(e => e.ProjectId == projectId && e.PackageId == targetPackageId)
                    .Select(e => (int?)e.SortOrder)
                    .MaxAsync(ct) ?? -1) + 1;

            var now = DateTime.UtcNow;
            var createdElements = new List<ModelElement>();
            var createdElementPayloads = new List<(ViewImportElement Source, ModelElement Entity)>();
            var tagsToAdd = new List<ElementTag>();

            foreach (var el in payload.Elements)
            {
                var mappedId = elementIdMap[el.Id];
                if (reusedElementIds.Contains(mappedId))
                {
                    continue;
                }

                Guid? ownerUserId = null;
                if (!string.IsNullOrWhiteSpace(el.Owner) || !string.IsNullOrWhiteSpace(el.OwnerEmail))
                {
                    if (OwnerRelevantElementTypes.IsSupported(el.ElementType))
                    {
                        ownerUserId = ModelImportValidationHelper.ResolveUserId(
                            workspaceUsers, el.OwnerEmail, el.Owner, $"Element „{el.Title}“ (Owner)", warnings);
                    }
                    else
                    {
                        warnings.Add($"Element „{el.Title}“ ({el.ElementType}): Persönlicher Owner wird für diesen Elementtyp nicht unterstützt.");
                    }
                }

                Guid? dataStewardUserId = null;
                if (!string.IsNullOrWhiteSpace(el.DataStewardEmail) && DataGovernanceElementTypes.IsSupported(el.ElementType))
                {
                    dataStewardUserId = ModelImportValidationHelper.ResolveUserId(
                        workspaceUsers, el.DataStewardEmail, null, $"Element „{el.Title}“ (Data Steward)", warnings);
                }

                Guid? lastReviewedByUserId = null;
                if (!string.IsNullOrWhiteSpace(el.LastReviewedByEmail))
                {
                    lastReviewedByUserId = ModelImportValidationHelper.ResolveUserId(
                        workspaceUsers, el.LastReviewedByEmail, null, $"Element „{el.Title}“ (Review)", warnings);
                }

                var entity = new ModelElement
                {
                    Id = mappedId,
                    ProjectId = projectId,
                    PackageId = targetPackageId,
                    ElementType = el.ElementType,
                    Title = el.Title,
                    Alias = el.Alias ?? string.Empty,
                    Description = el.Description ?? string.Empty,
                    Notes = el.Notes ?? string.Empty,
                    ExternalUrl = ExternalUrlValidator.TryNormalize(el.ExternalUrl, out var normalizedUrl, out _)
                        ? normalizedUrl
                        : null,
                    Stereotype = string.IsNullOrWhiteSpace(el.Stereotype) ? null : el.Stereotype.Trim(),
                    AttributesJson = DtoMapper.SerializeStringList(el.Attributes),
                    OperationsJson = DtoMapper.SerializeStringList(el.Operations),
                    BpmnEventDefinition = string.IsNullOrWhiteSpace(el.BpmnEventDefinition) ? null : el.BpmnEventDefinition.Trim(),
                    BpmnIsInterrupting = el.BpmnIsInterrupting,
                    BpmnLoopCharacteristic = string.IsNullOrWhiteSpace(el.BpmnLoopCharacteristic) ? null : el.BpmnLoopCharacteristic.Trim(),
                    BpmnIsForCompensation = el.BpmnIsForCompensation,
                    BpmnIsAdHoc = el.BpmnIsAdHoc,
                    BpmnIsExpanded = el.BpmnIsExpanded,
                    BpmnIsCollection = el.BpmnIsCollection,
                    BpmnDataState = string.IsNullOrWhiteSpace(el.BpmnDataState) ? null : el.BpmnDataState.Trim(),
                    VendorSupportEndDate = TechnologyElementTypes.IsSupported(el.ElementType) &&
                                           PortfolioService.TryParseIsoDate(el.VendorSupportEndDate, "vendorSupportEndDate", out var parsedSupportEnd, out _)
                        ? parsedSupportEnd
                        : null,
                    TechnologyAnnualCost = TechnologyElementTypes.IsSupported(el.ElementType) && el.TechnologyAnnualCost is >= 0m
                        ? decimal.Round(el.TechnologyAnnualCost.Value, 2)
                        : null,
                    TechnologyStandardStatus = TechnologyElementTypes.IsSupported(el.ElementType) &&
                                               !string.IsNullOrWhiteSpace(el.TechnologyStandardStatus)
                        ? el.TechnologyStandardStatus.Trim()
                        : null,
                    LastReviewedAt = PortfolioService.TryParseIsoDate(el.LastReviewedAt, "lastReviewedAt", out var parsedReviewedAt, out _)
                        ? parsedReviewedAt
                        : null,
                    LastReviewedByUserId = lastReviewedByUserId,
                    OwnerUserId = ownerUserId,
                    DataStewardUserId = dataStewardUserId,
                    SortOrder = nextElementSortOrder++,
                    UpdatedAt = now
                };

                ApplyDataGovernance(entity, el);
                createdElements.Add(entity);
                createdElementPayloads.Add((el, entity));

                if (el.Tags is not null)
                {
                    for (var t = 0; t < el.Tags.Count; t++)
                    {
                        var tag = el.Tags[t];
                        tagsToAdd.Add(new ElementTag
                        {
                            Id = Guid.NewGuid(),
                            ElementId = mappedId,
                            Key = tag.Key,
                            Value = tag.Value ?? string.Empty,
                            SortOrder = t
                        });
                    }
                }
            }

            if (createdElements.Count > 0)
            {
                _db.ModelElements.AddRange(createdElements);
                await _db.SaveChangesAsync(ct);
            }

            if (tagsToAdd.Count > 0)
            {
                _db.ElementTags.AddRange(tagsToAdd);
                await _db.SaveChangesAsync(ct);
            }

            // Build combined lookup for 3-step metadata resolution (existing workspace elements + newly created elements)
            var workspaceElementsById = new Dictionary<Guid, WorkspaceElementLookup>(existingProjectElements);
            foreach (var created in createdElements)
            {
                workspaceElementsById[created.Id] = new WorkspaceElementLookup(created.Id, created.ElementType, created.Title);
            }

            var viewElementTypesById = payload.Elements.ToDictionary(e => e.Id, e => e.ElementType);

            // Second pass: resolve SystemOfRecord references in 3 steps for newly created data elements
            var sorChanged = false;
            foreach (var (sourceEl, entity) in createdElementPayloads)
            {
                if (!DataGovernanceElementTypes.IsSupported(sourceEl.ElementType))
                {
                    continue;
                }

                var sorId = sourceEl.SystemOfRecordRef?.Id ?? sourceEl.DataGovernance?.SystemOfRecordElementId;
                var sorType = sourceEl.SystemOfRecordRef?.ElementType ?? ElementTypes.ArchiMateApplicationComponent;
                var sorTitle = sourceEl.SystemOfRecordRef?.Title;

                if (!sorId.HasValue && string.IsNullOrWhiteSpace(sorTitle))
                {
                    continue;
                }

                var resolvedSorId = ResolveExternalEntityReference(
                    sorId,
                    sorType,
                    sorTitle,
                    reuseById,
                    elementIdMap,
                    viewElementTypesById,
                    workspaceElementsById,
                    $"Element „{sourceEl.Title}“ (System of Record)",
                    warnings);

                if (resolvedSorId.HasValue)
                {
                    entity.DataSystemOfRecordElementId = resolvedSorId.Value;
                    sorChanged = true;
                }
            }

            if (sorChanged)
            {
                await _db.SaveChangesAsync(ct);
            }

            var createdRelationships = new List<ModelRelationship>();
            foreach (var rel in payload.Relationships)
            {
                var mappedRelId = relationshipIdMap[rel.Id];
                var isNew = !reusedRelationshipIds.Contains(mappedRelId);

                if (!isNew)
                {
                    continue;
                }

                var newRel = new ModelRelationship
                {
                    Id = mappedRelId,
                    ProjectId = projectId,
                    SourceElementId = rel.SourceElementId is { } source ? elementIdMap[source] : null,
                    SourceRelationshipId = rel.SourceRelationshipId is { } sourceRelationship ? relationshipIdMap[sourceRelationship] : null,
                    TargetElementId = rel.TargetElementId is { } target ? elementIdMap[target] : null,
                    TargetRelationshipId = rel.TargetRelationshipId is { } targetRelationship ? relationshipIdMap[targetRelationship] : null,
                    RelationshipType = rel.RelationshipType,
                    Name = rel.Name ?? string.Empty,
                    Description = rel.Description ?? string.Empty,
                    AccessType = string.IsNullOrWhiteSpace(rel.AccessType) ? null : rel.AccessType.Trim(),
                    InfluenceModifier = string.IsNullOrWhiteSpace(rel.InfluenceModifier) ? null : rel.InfluenceModifier.Trim(),
                    IsDirected = rel.IsDirected,
                    SourceMultiplicity = string.IsNullOrWhiteSpace(rel.SourceMultiplicity) ? null : rel.SourceMultiplicity.Trim(),
                    TargetMultiplicity = string.IsNullOrWhiteSpace(rel.TargetMultiplicity) ? null : rel.TargetMultiplicity.Trim(),
                    SourceRole = string.IsNullOrWhiteSpace(rel.SourceRole) ? null : rel.SourceRole.Trim(),
                    TargetRole = string.IsNullOrWhiteSpace(rel.TargetRole) ? null : rel.TargetRole.Trim(),
                    Stereotype = string.IsNullOrWhiteSpace(rel.Stereotype) ? null : rel.Stereotype.Trim(),
                    IsDefaultFlow = rel.IsDefaultFlow,
                    ConditionExpression = string.IsNullOrWhiteSpace(rel.ConditionExpression) ? null : rel.ConditionExpression.Trim(),
                    CrudFlags = rel.RelationshipType == RelationshipTypes.Access && !string.IsNullOrWhiteSpace(rel.CrudFlags)
                        ? CrudFlags.Normalize(rel.CrudFlags) is { Length: > 0 } normalizedCrud ? normalizedCrud : null
                        : null,
                    IsSystemOfRecord = rel.RelationshipType == RelationshipTypes.Access && rel.IsSystemOfRecord == true
                };

                if (string.Equals(rel.RelationshipType, RelationshipTypes.Flow, StringComparison.Ordinal) &&
                    rel.ExchangedObjects is { Count: > 0 })
                {
                    var seenExchangeIds = new HashSet<Guid>();
                    var order = 0;
                    foreach (var obj in rel.ExchangedObjects)
                    {
                        var resolvedId = ResolveExternalEntityReference(
                            obj.Id,
                            obj.ElementType,
                            obj.Title,
                            reuseById,
                            elementIdMap,
                            viewElementTypesById,
                            workspaceElementsById,
                            $"Beziehung „{(string.IsNullOrWhiteSpace(rel.Name) ? rel.RelationshipType : rel.Name)}“ (Ausgetauschtes Objekt)",
                            warnings);
                        if (resolvedId.HasValue && seenExchangeIds.Add(resolvedId.Value))
                        {
                            newRel.ExchangedObjects.Add(new RelationshipExchangedObject
                            {
                                RelationshipId = mappedRelId,
                                ElementId = resolvedId.Value,
                                SortOrder = order++
                            });
                        }
                    }
                }

                createdRelationships.Add(newRel);
            }

            var junctionRules = await RelationshipRuleService.ValidateJunctionChangesAsync(
                _db, projectId, createdRelationships.Where(relationship => relationship.IsElementToElement()).Select(JunctionGraphRelationship.From).ToList(),
                createdElements.ToDictionary(element => element.Id, element => element.ElementType), ct);
            if (junctionRules.Errors.Count > 0)
            {
                await tx.RollbackAsync(ct);
                return ViewImportOutcome.Fail(StatusCodes.Status400BadRequest, "Die Konnektorprüfung ist fehlgeschlagen.",
                    junctionRules.Errors.Select(error => new ImportErrorDto(
                        "$.relationships", error.RelationshipIds[0].ToString("D"), error.Message)).ToList());
            }

            foreach (var element in createdElements.Where(element => junctionRules.IncompleteJunctionIds.Contains(element.Id)))
            {
                warnings.Add($"Konnektor ({element.Id:D}) braucht mindestens eine eingehende und eine ausgehende Beziehung desselben Typs.");
            }

            if (createdRelationships.Count > 0)
            {
                _db.ModelRelationships.AddRange(createdRelationships);
                await _db.SaveChangesAsync(ct);
            }

            // View, ViewNodes & ViewEdges IDs
            var viewIdCollision = await _db.DiagramViews
                .AsNoTracking()
                .AnyAsync(v => v.Id == payload.View.Id, ct);
            var mappedViewId = !reuseById || viewIdCollision ? Guid.NewGuid() : payload.View.Id;

            var nodeIds = payload.View.Nodes.Select(n => n.Id).ToList();
            var collidingNodeIds = nodeIds.Count == 0 || !reuseById
                ? new HashSet<Guid>()
                : (await _db.ViewNodes
                    .AsNoTracking()
                    .Where(n => nodeIds.Contains(n.Id))
                    .Select(n => n.Id)
                    .ToListAsync(ct)).ToHashSet();

            var nodeIdMap = new Dictionary<Guid, Guid>(payload.View.Nodes.Count);
            foreach (var n in payload.View.Nodes)
            {
                nodeIdMap[n.Id] = !reuseById || collidingNodeIds.Contains(n.Id) ? Guid.NewGuid() : n.Id;
            }

            var edgeIds = payload.View.Edges.Select(e => e.Id).ToList();
            var collidingEdgeIds = edgeIds.Count == 0 || !reuseById
                ? new HashSet<Guid>()
                : (await _db.ViewEdges
                    .AsNoTracking()
                    .Where(e => edgeIds.Contains(e.Id))
                    .Select(e => e.Id)
                    .ToListAsync(ct)).ToHashSet();

            var effectiveViewName = normalizedViewNameOverride ?? payload.View.Name.Trim();
            var viewOwnerUserId = ModelImportValidationHelper.ResolveUserId(
                workspaceUsers, payload.View.OwnerEmail, payload.View.Owner, $"View „{effectiveViewName}“ (Owner)", warnings);

            var shortCode = await ViewShortCodeGenerator.GenerateUniqueAsync(_db, ct: ct);
            var nextViewSortOrder =
                (await _db.DiagramViews
                    .Where(v => v.ProjectId == projectId && v.PackageId == targetPackageId)
                    .Select(v => (int?)v.SortOrder)
                    .MaxAsync(ct) ?? -1) + 1;

            var normalizedStatus = string.IsNullOrWhiteSpace(payload.View.Status) || !ViewStatuses.IsValid(payload.View.Status.Trim())
                ? ViewStatuses.Draft
                : payload.View.Status.Trim();

            Guid? viewpointId = null;
            Guid? viewpointTenantId = null;
            var createdViewpoint = false;
            var viewpointService = new ViewpointService(_db);
            if (payload.View.ViewpointId is { } sourceViewpointId)
            {
                if (!ViewTypes.IsArchiMate(payload.View.ViewType))
                {
                    warnings.Add("Der Viewpoint wurde nicht übernommen, weil die View keine ArchiMate-View ist.");
                }
                else
                {
                    viewpointTenantId = await viewpointService.GetTenantIdAsync(projectId, ct);
                    var canManage = await viewpointService.CanManageAsync(viewpointTenantId.Value, currentUserId, isPlatformAdmin, ct);
                    (viewpointId, createdViewpoint) = await viewpointService.ResolveImportedAsync(
                        viewpointTenantId.Value, sourceViewpointId, payload.View.Viewpoint,
                        canManage, currentUserId, warnings, ct);
                }
            }

            var viewEntity = new DiagramView
            {
                Id = mappedViewId,
                ProjectId = projectId,
                PackageId = targetPackageId,
                ShortCode = shortCode,
                Name = effectiveViewName,
                ViewType = payload.View.ViewType,
                ViewpointId = viewpointId,
                Description = payload.View.Description ?? string.Empty,
                Status = normalizedStatus,
                IsLocked = false,
                OwnerUserId = viewOwnerUserId,
                UpdatedByUserId = currentUserId,
                UpdatedAt = now,
                SortOrder = nextViewSortOrder
            };

            _db.DiagramViews.Add(viewEntity);
            await _db.SaveChangesAsync(ct);

            var orderedNodes = ModelImportValidationHelper.OrderViewNodesTopologically(payload.View.Nodes);
            var viewNodes = orderedNodes.Select(n => new ViewNode
            {
                Id = nodeIdMap[n.Id],
                ViewId = mappedViewId,
                ElementId = elementIdMap[n.ElementId],
                ParentNodeId = n.ParentNodeId.HasValue ? nodeIdMap[n.ParentNodeId.Value] : null,
                X = n.X,
                Y = n.Y,
                Width = n.Width,
                Height = n.Height
            }).ToList();

            if (viewNodes.Count > 0)
            {
                _db.ViewNodes.AddRange(viewNodes);
                await _db.SaveChangesAsync(ct);
            }

            var edgeIdMap = payload.View.Edges.ToDictionary(edge => edge.Id,
                edge => !reuseById || collidingEdgeIds.Contains(edge.Id) ? Guid.NewGuid() : edge.Id);
            var viewEdges = payload.View.Edges.Select(e => new ViewEdge
            {
                Id = edgeIdMap[e.Id],
                ViewId = mappedViewId,
                RelationshipId = relationshipIdMap[e.RelationshipId],
                SourceNodeId = e.SourceNodeId is { } sourceNode ? nodeIdMap[sourceNode] : null,
                SourceEdgeId = e.SourceEdgeId is { } sourceEdge ? edgeIdMap[sourceEdge] : null,
                TargetNodeId = e.TargetNodeId is { } targetNode ? nodeIdMap[targetNode] : null,
                TargetEdgeId = e.TargetEdgeId is { } targetEdge ? edgeIdMap[targetEdge] : null,
                SourceHandle = e.SourceHandle,
                TargetHandle = e.TargetHandle,
                WaypointsJson = DtoMapper.SerializeWaypoints(e.Waypoints)
            }).ToList();

            if (viewEdges.Count > 0)
            {
                _db.ViewEdges.AddRange(viewEdges);
                await _db.SaveChangesAsync(ct);
            }

            await tx.CommitAsync(ct);

            // Load navigation properties for SignalR DTOs after commit
            if (createdElements.Count > 0)
            {
                var createdElementIds = createdElements.Select(e => e.Id).ToList();
                var loadedElements = await _db.ModelElements
                    .AsNoTracking()
                    .Include(e => e.Tags)
                    .Include(e => e.OwnerUser)
                    .Include(e => e.LastReviewedByUser)
                    .Where(e => createdElementIds.Contains(e.Id))
                    .ToListAsync(ct);

                foreach (var createdEl in loadedElements)
                {
                    await _notifier.ElementCreatedAsync(projectId, createdEl.ToDto(), ct);
                }
            }

            foreach (var createdRel in createdRelationships)
            {
                await _notifier.RelationshipCreatedAsync(projectId, createdRel.ToDto(), ct);
            }

            var loadedView = await _db.DiagramViews
                .AsNoTracking()
                .AsSplitQuery()
                .Include(v => v.Nodes)
                .Include(v => v.Edges)
                .Include(v => v.UpdatedByUser)
                .Include(v => v.OwnerUser)
                .SingleAsync(v => v.Id == mappedViewId, ct);

            await _notifier.ViewCreatedAsync(projectId, loadedView.ToDto(), ct);
            if (createdViewpoint && viewpointTenantId.HasValue)
                await viewpointService.NotifyChangedAsync(viewpointTenantId.Value, _notifier, ct);

            var result = new ViewImportResultDto(
                ViewId: mappedViewId,
                ViewName: effectiveViewName,
                ElementsReused: reusedElementIds.Count,
                ElementsCreated: createdElements.Count,
                RelationshipsReused: reusedRelationshipIds.Count,
                RelationshipsCreated: createdRelationships.Count,
                NodesImported: viewNodes.Count,
                EdgesImported: viewEdges.Count,
                Warnings: warnings);

            return ViewImportOutcome.Created(result);
        }
        catch (DbUpdateException ex)
        {
            await tx.RollbackAsync(ct);
            return ViewImportOutcome.Fail(
                StatusCodes.Status400BadRequest,
                "Speichern der View ist fehlgeschlagen; der Import wurde vollständig zurückgerollt.",
                [new ImportErrorDto("$", null, ex.InnerException?.Message ?? ex.Message)]);
        }
    }

    private static List<ImportErrorDto> ValidateSemantics(ViewImportPayload payload)
    {
        var errors = new List<ImportErrorDto>();
        var seenIds = new Dictionary<Guid, string>();

        void TrackId(Guid id, string jsonPath)
        {
            if (seenIds.TryGetValue(id, out var firstPath))
            {
                errors.Add(new ImportErrorDto(
                    jsonPath,
                    id.ToString("D"),
                    $"Doppelte Entitäts-ID „{id:D}“ (bereits definiert unter {firstPath})."));
            }
            else
            {
                seenIds[id] = jsonPath;
            }
        }

        TrackId(payload.View.Id, "$.view.id");

        var elementTypesById = new Dictionary<Guid, string>();
        for (var i = 0; i < payload.Elements.Count; i++)
        {
            var el = payload.Elements[i];
            var path = $"$.elements[{i}]";
            TrackId(el.Id, $"{path}.id");
            elementTypesById.TryAdd(el.Id, el.ElementType);

            ModelImportValidationHelper.ValidateElementFields(
                path,
                el.Id,
                el.ElementType,
                el.BpmnEventDefinition,
                el.BpmnIsInterrupting,
                el.BpmnLoopCharacteristic,
                el.BpmnIsForCompensation,
                el.BpmnIsAdHoc,
                el.BpmnIsExpanded,
                el.BpmnIsCollection,
                el.BpmnDataState,
                el.VendorSupportEndDate,
                el.TechnologyStandardStatus,
                el.TechnologyAnnualCost,
                el.LastReviewedAt,
                el.ExternalUrl,
                errors);
        }

        for (var i = 0; i < payload.Elements.Count; i++)
        {
            var el = payload.Elements[i];
            var path = $"$.elements[{i}]";

            ModelImportValidationHelper.ValidateDataGovernanceBlock(
                path,
                el.Id,
                el.ElementType,
                el.DataGovernance,
                elementTypesById,
                requireSystemOfRecordInPayload: false,
                errors);

            if (el.SystemOfRecordRef is not null)
            {
                if (!DataGovernanceElementTypes.IsSupported(el.ElementType))
                {
                    errors.Add(new ImportErrorDto(
                        $"{path}.systemOfRecordRef",
                        el.Id.ToString("D"),
                        $"systemOfRecordRef ist nur für ArchiMate_BusinessObject und ArchiMate_DataObject zulässig (gefunden: {el.ElementType})."));
                }
                else if (!string.Equals(el.SystemOfRecordRef.ElementType, ElementTypes.ArchiMateApplicationComponent, StringComparison.Ordinal))
                {
                    errors.Add(new ImportErrorDto(
                        $"{path}.systemOfRecordRef.elementType",
                        el.Id.ToString("D"),
                        "systemOfRecordRef muss auf ein Element vom Typ ArchiMate_ApplicationComponent verweisen."));
                }
            }
        }

        var relEndpointsById = new Dictionary<Guid, ModelImportValidationHelper.RelationshipReferences>();
        foreach (var relationship in payload.Relationships)
        {
            relEndpointsById.TryAdd(relationship.Id, new(
                relationship.SourceElementId, relationship.TargetElementId,
                relationship.SourceRelationshipId, relationship.TargetRelationshipId, relationship.RelationshipType));
        }
        for (var i = 0; i < payload.Relationships.Count; i++)
        {
            var rel = payload.Relationships[i];
            var path = $"$.relationships[{i}]";
            TrackId(rel.Id, $"{path}.id");

            ModelImportValidationHelper.ValidateRelationshipFields(
                path,
                rel.Id,
                rel.SourceElementId,
                rel.TargetElementId,
                rel.RelationshipType,
                rel.AccessType,
                rel.InfluenceModifier,
                rel.IsDirected,
                rel.SourceMultiplicity,
                rel.TargetMultiplicity,
                rel.SourceRole,
                rel.TargetRole,
                rel.Stereotype,
                rel.IsDefaultFlow,
                rel.ConditionExpression,
                rel.CrudFlags,
                rel.IsSystemOfRecord,
                elementTypesById,
                errors, rel.SourceRelationshipId, rel.TargetRelationshipId, relEndpointsById);

            if (rel.ExchangedObjects is { Count: > 0 })
            {
                if (!string.Equals(rel.RelationshipType, RelationshipTypes.Flow, StringComparison.Ordinal))
                {
                    errors.Add(new ImportErrorDto(
                        $"{path}.exchangedObjects",
                        rel.Id.ToString("D"),
                        "exchangedObjects sind nur für Flow-Beziehungen zulässig."));
                }
                else
                {
                    for (var j = 0; j < rel.ExchangedObjects.Count; j++)
                    {
                        var obj = rel.ExchangedObjects[j];
                        if (!DataGovernanceElementTypes.IsSupported(obj.ElementType))
                        {
                            errors.Add(new ImportErrorDto(
                                $"{path}.exchangedObjects[{j}].elementType",
                                rel.Id.ToString("D"),
                                "exchangedObjects müssen auf Elemente vom Typ ArchiMate_BusinessObject oder ArchiMate_DataObject verweisen."));
                        }
                    }
                }
            }
        }

        ModelImportValidationHelper.ValidateViewNodesAndEdges(
            "$.view",
            payload.View.Id,
            payload.View.Nodes,
            payload.View.Edges,
            elementTypesById,
            relEndpointsById,
            TrackId,
            errors);

        return errors;
    }

    private static Guid? ResolveExternalEntityReference(
        Guid? refId,
        string refElementType,
        string? refTitle,
        bool reuseById,
        IReadOnlyDictionary<Guid, Guid> viewElementIdMap,
        IReadOnlyDictionary<Guid, string> viewElementTypesById,
        IReadOnlyDictionary<Guid, WorkspaceElementLookup> workspaceElementsById,
        string contextLabel,
        List<string> warnings)
    {
        // Step (a): part of this view's elements[]
        if (refId.HasValue &&
            viewElementIdMap.TryGetValue(refId.Value, out var mappedViewId) &&
            viewElementTypesById.TryGetValue(refId.Value, out var viewElType) &&
            string.Equals(viewElType, refElementType, StringComparison.Ordinal))
        {
            return mappedViewId;
        }

        // Step (b): in target workspace via identical (Id, ElementType) when reuseById is active
        if (reuseById &&
            refId.HasValue &&
            workspaceElementsById.TryGetValue(refId.Value, out var existingById) &&
            string.Equals(existingById.ElementType, refElementType, StringComparison.Ordinal))
        {
            return existingById.Id;
        }

        // Step (c): unique (ElementType, Title) match (trimmed, case-insensitive) in target workspace
        if (!string.IsNullOrWhiteSpace(refTitle))
        {
            var trimmedTitle = refTitle.Trim();
            var titleMatches = workspaceElementsById.Values
                .Where(e => string.Equals(e.ElementType, refElementType, StringComparison.Ordinal) &&
                            string.Equals(e.Title.Trim(), trimmedTitle, StringComparison.OrdinalIgnoreCase))
                .Select(e => e.Id)
                .Distinct()
                .ToList();

            if (titleMatches.Count == 1)
            {
                return titleMatches[0];
            }

            if (titleMatches.Count > 1)
            {
                warnings.Add($"{contextLabel}: Referenz „{trimmedTitle}“ ({refElementType}) ist im Ziel-Workspace mehrdeutig und wurde ausgelassen.");
                return null;
            }

            warnings.Add($"{contextLabel}: Referenz „{trimmedTitle}“ ({refElementType}) wurde im Ziel-Workspace nicht gefunden und ausgelassen.");
            return null;
        }

        if (refId.HasValue)
        {
            warnings.Add($"{contextLabel}: Externe Referenz ({refId.Value:D}) konnte im Ziel-Workspace nicht aufgelöst werden und wurde ausgelassen.");
        }

        return null;
    }

    private static void ApplyDataGovernance(ModelElement entity, ViewImportElement source)
    {
        var dg = source.DataGovernance;
        if (dg is null || !DataGovernanceElementTypes.IsSupported(source.ElementType))
        {
            return;
        }

        static string? T(string? v) => string.IsNullOrWhiteSpace(v) ? null : v.Trim();

        entity.DataGranularity = T(dg.Granularity);
        entity.DataClassification = T(dg.Classification);
        entity.DataContainsPersonalData = dg.ContainsPersonalData;
        entity.DataIsSensitive = dg.IsSensitive;
        entity.DataSensitiveCategory = T(dg.SensitiveCategory);
        entity.DataLegalBasis = T(dg.LegalBasis);
        entity.DataRetentionMonths = dg.RetentionMonths;
        entity.DataRetentionTrigger = T(dg.RetentionTrigger);
        entity.DataDeletionMechanism = T(dg.DeletionMechanism);
        entity.DataResidency = T(dg.Residency);
        entity.DataConfidentiality = T(dg.Confidentiality);
        entity.DataIntegrity = T(dg.Integrity);
        entity.DataAvailability = T(dg.Availability);
    }

    private sealed record WorkspaceElementLookup(Guid Id, string ElementType, string Title);
}
