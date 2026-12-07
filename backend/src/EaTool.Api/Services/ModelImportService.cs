using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using EaTool.Api.Contracts;
using EaTool.Api.Data;
using EaTool.Api.Domain;
using EaTool.Api.Services.Portfolio;
using Json.Pointer;
using Json.Schema;
using Microsoft.EntityFrameworkCore;

namespace EaTool.Api.Services;

public sealed class ImportOutcome
{
    public int StatusCode { get; init; }
    public ImportResultDto? Result { get; init; }
    public ImportErrorResponse? Error { get; init; }

    public static ImportOutcome Ok(ImportResultDto result) =>
        new() { StatusCode = StatusCodes.Status200OK, Result = result };

    public static ImportOutcome Fail(int statusCode, string message, IReadOnlyList<ImportErrorDto> errors) =>
        new() { StatusCode = statusCode, Error = new ImportErrorResponse(message, errors) };
}

public sealed class ModelImportService
{
    private static readonly JsonSerializerOptions DeserializerOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    private static readonly Lazy<JsonSchema> CompiledSchema = new(LoadSchema);

    private readonly EaToolDbContext _db;
    private readonly CollaborationNotifier _notifier;

    public ModelImportService(EaToolDbContext db, CollaborationNotifier notifier)
    {
        _db = db;
        _notifier = notifier;
    }

    public async Task<ImportOutcome> ImportAsync(Guid projectId, string rawJson, CancellationToken ct = default)
    {
        var projectExists = await _db.Projects.AnyAsync(p => p.Id == projectId, ct);
        if (!projectExists)
        {
            return ImportOutcome.Fail(
                StatusCodes.Status404NotFound,
                "Project not found.",
                [new ImportErrorDto("$", projectId.ToString("D"), "Project does not exist.")]);
        }

        var isEmpty =
            !await _db.ModelRoots.AnyAsync(x => x.ProjectId == projectId, ct) &&
            !await _db.Packages.AnyAsync(x => x.ProjectId == projectId, ct) &&
            !await _db.ModelElements.AnyAsync(x => x.ProjectId == projectId, ct) &&
            !await _db.ModelRelationships.AnyAsync(x => x.ProjectId == projectId, ct) &&
            !await _db.DiagramViews.AnyAsync(x => x.ProjectId == projectId, ct);

        if (!isEmpty)
        {
            return ImportOutcome.Fail(
                StatusCodes.Status409Conflict,
                "Import is only allowed into an empty project.",
                [new ImportErrorDto("$", projectId.ToString("D"), "Project is not empty. Create a new empty project before importing.")]);
        }

        // 1. Parse raw JSON
        JsonNode? jsonNode;
        try
        {
            jsonNode = JsonNode.Parse(rawJson);
        }
        catch (JsonException ex)
        {
            return ImportOutcome.Fail(
                StatusCodes.Status400BadRequest,
                "Malformed JSON payload.",
                [new ImportErrorDto("$", null, $"Invalid JSON syntax: {ex.Message}")]);
        }

        if (jsonNode is null)
        {
            return ImportOutcome.Fail(
                StatusCodes.Status400BadRequest,
                "Empty JSON payload.",
                [new ImportErrorDto("$", null, "JSON body cannot be null or empty.")]);
        }

        // 2. Validate against Draft 2020-12 JSON Schema
        var schema = CompiledSchema.Value;
        var evaluation = schema.Evaluate(jsonNode, new EvaluationOptions
        {
            OutputFormat = OutputFormat.List,
            RequireFormatValidation = true
        });

        if (!evaluation.IsValid)
        {
            var schemaErrors = ExtractSchemaErrors(evaluation, jsonNode);
            return ImportOutcome.Fail(
                StatusCodes.Status400BadRequest,
                "JSON schema validation failed.",
                schemaErrors);
        }

        // 3. Deserialize strongly-typed payload
        ImportPayload? payload;
        try
        {
            payload = jsonNode.Deserialize<ImportPayload>(DeserializerOptions);
        }
        catch (JsonException ex)
        {
            return ImportOutcome.Fail(
                StatusCodes.Status400BadRequest,
                "Failed to deserialize validated payload.",
                [new ImportErrorDto("$", null, ex.Message)]);
        }

        if (payload is null)
        {
            return ImportOutcome.Fail(
                StatusCodes.Status400BadRequest,
                "Deserialized payload was null.",
                [new ImportErrorDto("$", null, "Payload could not be deserialized.")]);
        }

        // 4. Comprehensive semantic and referential integrity checks
        var semanticErrors = ValidateSemantics(payload);
        if (semanticErrors.Count > 0)
        {
            return ImportOutcome.Fail(
                StatusCodes.Status400BadRequest,
                "Semantic and referential integrity validation failed.",
                semanticErrors);
        }

        // 5. Persist everything atomically in a single DB transaction.
        // Preserve original UUIDs when unused in the database; if any ID already exists
        // (e.g. re-importing the same model into another project), consistently remap all IDs.
        // A tenant import owns the transaction and broadcasts after all workspaces commit.
        await using var tx = _db.Database.CurrentTransaction == null ? await _db.Database.BeginTransactionAsync(ct) : null;
        try
        {
            var idMap = await BuildImportIdMapAsync(payload, ct);
            Guid MapId(Guid originalId) => idMap is not null && idMap.TryGetValue(originalId, out var mapped)
                ? mapped
                : originalId;

            var now = DateTime.UtcNow;

            var modelRoots = payload.ModelRoots.Select(mr => new ModelRoot
            {
                Id = MapId(mr.Id),
                ProjectId = projectId,
                Name = mr.Name,
                Notation = mr.Notation,
                SortOrder = mr.SortOrder
            }).ToList();

            _db.ModelRoots.AddRange(modelRoots);
            await _db.SaveChangesAsync(ct);

            // Insert packages in topological order (parents before children) to satisfy self-referencing FK
            var orderedPackages = OrderPackagesTopologically(payload.Packages);
            foreach (var pkg in orderedPackages)
            {
                _db.Packages.Add(new Package
                {
                    Id = MapId(pkg.Id),
                    ProjectId = projectId,
                    ModelRootId = MapId(pkg.ModelRootId),
                    ParentPackageId = pkg.ParentPackageId.HasValue ? MapId(pkg.ParentPackageId.Value) : null,
                    Name = pkg.Name,
                    Description = pkg.Description ?? string.Empty,
                    SortOrder = pkg.SortOrder
                });
            }
            await _db.SaveChangesAsync(ct);

            var elements = new List<ModelElement>(payload.Elements.Count);
            var tags = new List<ElementTag>();
            foreach (var el in payload.Elements)
            {
                var mappedElementId = MapId(el.Id);
                elements.Add(new ModelElement
                {
                    Id = mappedElementId,
                    ProjectId = projectId,
                    PackageId = MapId(el.PackageId),
                    ElementType = el.ElementType,
                    Title = el.Title,
                    Alias = el.Alias ?? string.Empty,
                    Description = el.Description ?? string.Empty,
                    Notes = el.Notes ?? string.Empty,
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
                    UpdatedAt = now
                }.WithImportedDataGovernance(el));

                if (el.Tags is not null)
                {
                    for (var t = 0; t < el.Tags.Count; t++)
                    {
                        var tag = el.Tags[t];
                        tags.Add(new ElementTag
                        {
                            Id = Guid.NewGuid(),
                            ElementId = mappedElementId,
                            Key = tag.Key,
                            Value = tag.Value ?? string.Empty,
                            SortOrder = t
                        });
                    }
                }
            }

            _db.ModelElements.AddRange(elements);
            await _db.SaveChangesAsync(ct);

            // Second pass: system-of-record references may point to elements that were inserted later in the batch.
            var sorElementsChanged = false;
            foreach (var el in payload.Elements)
            {
                if (el.DataGovernance?.SystemOfRecordElementId is Guid sorId &&
                    DataGovernanceElementTypes.IsSupported(el.ElementType))
                {
                    var target = elements.Single(e => e.Id == MapId(el.Id));
                    target.DataSystemOfRecordElementId = MapId(sorId);
                    sorElementsChanged = true;
                }
            }

            if (sorElementsChanged)
            {
                await _db.SaveChangesAsync(ct);
            }

            if (tags.Count > 0)
            {
                _db.ElementTags.AddRange(tags);
                await _db.SaveChangesAsync(ct);
            }

            var relationships = payload.Relationships.Select(r => new ModelRelationship
            {
                Id = MapId(r.Id),
                ProjectId = projectId,
                SourceElementId = MapId(r.SourceElementId),
                TargetElementId = MapId(r.TargetElementId),
                RelationshipType = r.RelationshipType,
                Name = r.Name ?? string.Empty,
                Description = r.Description ?? string.Empty,
                AccessType = string.IsNullOrWhiteSpace(r.AccessType) ? null : r.AccessType.Trim(),
                InfluenceModifier = string.IsNullOrWhiteSpace(r.InfluenceModifier) ? null : r.InfluenceModifier.Trim(),
                IsDirected = r.IsDirected,
                SourceMultiplicity = string.IsNullOrWhiteSpace(r.SourceMultiplicity) ? null : r.SourceMultiplicity.Trim(),
                TargetMultiplicity = string.IsNullOrWhiteSpace(r.TargetMultiplicity) ? null : r.TargetMultiplicity.Trim(),
                SourceRole = string.IsNullOrWhiteSpace(r.SourceRole) ? null : r.SourceRole.Trim(),
                TargetRole = string.IsNullOrWhiteSpace(r.TargetRole) ? null : r.TargetRole.Trim(),
                Stereotype = string.IsNullOrWhiteSpace(r.Stereotype) ? null : r.Stereotype.Trim(),
                IsDefaultFlow = r.IsDefaultFlow,
                ConditionExpression = string.IsNullOrWhiteSpace(r.ConditionExpression) ? null : r.ConditionExpression.Trim(),
                CrudFlags = r.RelationshipType == RelationshipTypes.Access && !string.IsNullOrWhiteSpace(r.CrudFlags)
                    ? CrudFlags.Normalize(r.CrudFlags) is { Length: > 0 } normalizedCrud ? normalizedCrud : null
                    : null,
                IsSystemOfRecord = r.RelationshipType == RelationshipTypes.Access && r.IsSystemOfRecord == true
            }).ToList();

            _db.ModelRelationships.AddRange(relationships);
            await _db.SaveChangesAsync(ct);

            var views = new List<DiagramView>(payload.Views.Count);
            var nodes = new List<ViewNode>();
            var edges = new List<ViewEdge>();
            var reservedShortCodes = new HashSet<string>(StringComparer.Ordinal);

            foreach (var v in payload.Views)
            {
                var mappedViewId = MapId(v.Id);
                var shortCode = await ViewShortCodeGenerator.GenerateUniqueAsync(_db, reservedShortCodes, ct);
                var normalizedStatus = string.IsNullOrWhiteSpace(v.Status) || !ViewStatuses.IsValid(v.Status.Trim())
                    ? ViewStatuses.Draft
                    : v.Status.Trim();
                views.Add(new DiagramView
                {
                    Id = mappedViewId,
                    ProjectId = projectId,
                    PackageId = MapId(v.PackageId),
                    ShortCode = shortCode,
                    Name = v.Name,
                    ViewType = v.ViewType,
                    Description = v.Description ?? string.Empty,
                    Status = normalizedStatus,
                    IsLocked = v.IsLocked ?? false,
                    UpdatedAt = DateTime.UtcNow
                });

                var orderedNodes = OrderViewNodesTopologically(v.Nodes);
                foreach (var n in orderedNodes)
                {
                    nodes.Add(new ViewNode
                    {
                        Id = MapId(n.Id),
                        ViewId = mappedViewId,
                        ElementId = MapId(n.ElementId),
                        ParentNodeId = n.ParentNodeId.HasValue ? MapId(n.ParentNodeId.Value) : null,
                        X = n.X,
                        Y = n.Y,
                        Width = n.Width,
                        Height = n.Height
                    });
                }

                foreach (var e in v.Edges)
                {
                    edges.Add(new ViewEdge
                    {
                        Id = MapId(e.Id),
                        ViewId = mappedViewId,
                        RelationshipId = MapId(e.RelationshipId),
                        SourceNodeId = MapId(e.SourceNodeId),
                        TargetNodeId = MapId(e.TargetNodeId),
                        SourceHandle = e.SourceHandle,
                        TargetHandle = e.TargetHandle,
                        WaypointsJson = DtoMapper.SerializeWaypoints(e.Waypoints)
                    });
                }
            }

            _db.DiagramViews.AddRange(views);
            await _db.SaveChangesAsync(ct);

            if (nodes.Count > 0)
            {
                _db.ViewNodes.AddRange(nodes);
                await _db.SaveChangesAsync(ct);
            }

            if (edges.Count > 0)
            {
                _db.ViewEdges.AddRange(edges);
                await _db.SaveChangesAsync(ct);
            }

            if (payload.ApplicationPortfolio is not null)
            {
                var pCfg = payload.ApplicationPortfolio.Config;
                var configEntity = PortfolioService.CreateDefaultConfig(projectId, now);
                configEntity.BusinessThreshold = pCfg.BusinessThreshold;
                configEntity.TechnicalThreshold = pCfg.TechnicalThreshold;
                if (pCfg.Invest is not null)
                {
                    configEntity.InvestLabel = pCfg.Invest.Label.Trim();
                    configEntity.InvestBgColor = pCfg.Invest.BgColor.Trim().ToLowerInvariant();
                    configEntity.InvestPointColor = pCfg.Invest.PointColor.Trim().ToLowerInvariant();
                }
                if (pCfg.Migrate is not null)
                {
                    configEntity.MigrateLabel = pCfg.Migrate.Label.Trim();
                    configEntity.MigrateBgColor = pCfg.Migrate.BgColor.Trim().ToLowerInvariant();
                    configEntity.MigratePointColor = pCfg.Migrate.PointColor.Trim().ToLowerInvariant();
                }
                if (pCfg.Sustain is not null)
                {
                    configEntity.SustainLabel = pCfg.Sustain.Label.Trim();
                    configEntity.SustainBgColor = pCfg.Sustain.BgColor.Trim().ToLowerInvariant();
                    configEntity.SustainPointColor = pCfg.Sustain.PointColor.Trim().ToLowerInvariant();
                }
                if (pCfg.Retire is not null)
                {
                    configEntity.RetireLabel = pCfg.Retire.Label.Trim();
                    configEntity.RetireBgColor = pCfg.Retire.BgColor.Trim().ToLowerInvariant();
                    configEntity.RetirePointColor = pCfg.Retire.PointColor.Trim().ToLowerInvariant();
                }
                if (!string.IsNullOrWhiteSpace(pCfg.DefaultSizeProperty) && PortfolioSizeProperties.IsValid(pCfg.DefaultSizeProperty))
                {
                    configEntity.DefaultSizeProperty = pCfg.DefaultSizeProperty;
                }
                if (!string.IsNullOrWhiteSpace(pCfg.DefaultColorProperty) && PortfolioColorProperties.IsValid(pCfg.DefaultColorProperty))
                {
                    configEntity.DefaultColorProperty = pCfg.DefaultColorProperty;
                }
                if (pCfg.VisibleProperties is not null)
                {
                    configEntity.VisiblePropertiesJson = JsonSerializer.Serialize(
                        PortfolioService.NormalizeVisibleProperties(pCfg.VisibleProperties),
                        new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase });
                }
                if (!string.IsNullOrWhiteSpace(pCfg.CurrencyCode))
                {
                    configEntity.CurrencyCode = pCfg.CurrencyCode.Trim().ToUpperInvariant();
                }
                configEntity.ReviewIntervalMonths = pCfg.ReviewIntervalMonths;
                configEntity.ActivePlateauElementId = pCfg.ActivePlateauElementId.HasValue
                    ? MapId(pCfg.ActivePlateauElementId.Value)
                    : null;

                _db.PortfolioConfigs.Add(configEntity);

                var importedCriteria = pCfg.Criteria.Select(c => new PortfolioCriterion
                {
                    Id = MapId(c.Id),
                    ProjectId = projectId,
                    Dimension = c.Dimension,
                    Name = c.Name.Trim(),
                    Description = (c.Description ?? string.Empty).Trim(),
                    Weight = c.Weight,
                    SortOrder = c.SortOrder
                }).ToList();

                if (importedCriteria.Count > 0)
                {
                    _db.PortfolioCriteria.AddRange(importedCriteria);
                }

                await _db.SaveChangesAsync(ct);

                var importedAssessments = new List<ApplicationAssessment>(payload.ApplicationPortfolio.Assessments.Count);
                var importedScores = new List<ApplicationCriterionScore>();
                var importedPlateauStatuses = new List<ApplicationPlateauStatus>();
                var importedExceptions = new List<ApplicationExceptionRecord>();
                var importedSuccessions = new List<ApplicationSuccessionRecord>();
                foreach (var a in payload.ApplicationPortfolio.Assessments)
                {
                    var mappedAppId = MapId(a.ElementId);
                    var hasAssessmentData =
                        a.Scores.Count > 0 ||
                        !string.IsNullOrWhiteSpace(a.ManualRecommendation) ||
                        a.AnnualOperatingCost.HasValue ||
                        !string.IsNullOrWhiteSpace(a.BusinessCriticality) ||
                        !string.IsNullOrWhiteSpace(a.LifecycleStatus) ||
                        !string.IsNullOrWhiteSpace(a.OrganizationalUnit) ||
                        !string.IsNullOrWhiteSpace(a.ApplicationCategory) ||
                        !string.IsNullOrWhiteSpace(a.Owner) ||
                        !string.IsNullOrWhiteSpace(a.EndOfLifeDate) ||
                        !string.IsNullOrWhiteSpace(a.ActualIntroductionDate) ||
                        !string.IsNullOrWhiteSpace(a.ActualRetirementDate) ||
                        !string.IsNullOrWhiteSpace(a.PlannedIntroductionStartDate) ||
                        !string.IsNullOrWhiteSpace(a.PlannedGoLiveDate) ||
                        !string.IsNullOrWhiteSpace(a.PlannedPhaseOutStartDate) ||
                        !string.IsNullOrWhiteSpace(a.PlannedRetirementDate) ||
                        a.RetiredWithoutSuccessor == true ||
                        !string.IsNullOrWhiteSpace(a.LastAssessedAt);

                    if (hasAssessmentData)
                    {
                        var assessmentId = Guid.NewGuid();
                        var manualRec = string.IsNullOrWhiteSpace(a.ManualRecommendation) ? null : a.ManualRecommendation.Trim();
                        DateTime? parsedLastAssessed = null;
                        if (!string.IsNullOrWhiteSpace(a.LastAssessedAt) &&
                            DateTime.TryParse(
                                a.LastAssessedAt,
                                System.Globalization.CultureInfo.InvariantCulture,
                                System.Globalization.DateTimeStyles.AdjustToUniversal | System.Globalization.DateTimeStyles.AssumeUniversal,
                                out var dt))
                        {
                            parsedLastAssessed = dt;
                        }
                        PortfolioService.TryParseIsoDate(a.EndOfLifeDate, "endOfLifeDate", out var parsedEol, out _);
                        PortfolioService.TryParseIsoDate(a.ActualIntroductionDate, "actualIntroductionDate", out var parsedIntro, out _);
                        PortfolioService.TryParseIsoDate(a.ActualRetirementDate, "actualRetirementDate", out var parsedRetire, out _);
                        PortfolioService.TryParseIsoDate(a.PlannedIntroductionStartDate, "plannedIntroductionStartDate", out var parsedPlannedIntro, out _);
                        PortfolioService.TryParseIsoDate(a.PlannedGoLiveDate, "plannedGoLiveDate", out var parsedPlannedGoLive, out _);
                        PortfolioService.TryParseIsoDate(a.PlannedPhaseOutStartDate, "plannedPhaseOutStartDate", out var parsedPlannedPhaseOut, out _);
                        PortfolioService.TryParseIsoDate(a.PlannedRetirementDate, "plannedRetirementDate", out var parsedPlannedRetire, out _);

                        importedAssessments.Add(new ApplicationAssessment
                        {
                            Id = assessmentId,
                            ProjectId = projectId,
                            ElementId = mappedAppId,
                            ManualRecommendation = manualRec,
                            ManualJustification = manualRec is not null ? (a.ManualJustification ?? string.Empty).Trim() : string.Empty,
                            ManualUpdatedAt = manualRec is not null ? (parsedLastAssessed ?? now) : null,
                            AnnualOperatingCost = a.AnnualOperatingCost,
                            BusinessCriticality = string.IsNullOrWhiteSpace(a.BusinessCriticality) ? null : a.BusinessCriticality.Trim(),
                            LifecycleStatus = string.IsNullOrWhiteSpace(a.LifecycleStatus) ? null : a.LifecycleStatus.Trim(),
                            OrganizationalUnit = (a.OrganizationalUnit ?? string.Empty).Trim(),
                            ApplicationCategory = (a.ApplicationCategory ?? string.Empty).Trim(),
                            Owner = (a.Owner ?? string.Empty).Trim(),
                            EndOfLifeDate = parsedEol,
                            ActualIntroductionDate = parsedIntro,
                            ActualRetirementDate = parsedRetire,
                            PlannedIntroductionStartDate = parsedPlannedIntro,
                            PlannedGoLiveDate = parsedPlannedGoLive,
                            PlannedPhaseOutStartDate = parsedPlannedPhaseOut,
                            PlannedRetirementDate = parsedPlannedRetire,
                            RetiredWithoutSuccessor = a.RetiredWithoutSuccessor == true,
                            LastAssessedAt = parsedLastAssessed ?? (a.Scores.Count > 0 ? now : null),
                            UpdatedAt = now
                        });

                        foreach (var s in a.Scores)
                        {
                            importedScores.Add(new ApplicationCriterionScore
                            {
                                Id = Guid.NewGuid(),
                                AssessmentId = assessmentId,
                                CriterionId = MapId(s.CriterionId),
                                Score = s.Score
                            });
                        }
                    }

                    if (a.PlateauStatuses is { Count: > 0 })
                    {
                        foreach (var ps in a.PlateauStatuses)
                        {
                            importedPlateauStatuses.Add(new ApplicationPlateauStatus
                            {
                                Id = Guid.NewGuid(),
                                ProjectId = projectId,
                                ElementId = mappedAppId,
                                PlateauElementId = MapId(ps.PlateauElementId),
                                TargetStatus = ps.TargetStatus.Trim(),
                                UpdatedAt = now
                            });
                        }
                    }

                    if (a.Exceptions is { Count: > 0 })
                    {
                        foreach (var ex in a.Exceptions)
                        {
                            PortfolioService.TryParseIsoDate(ex.ExpiresAt, "expiresAt", out var parsedExpires, out _);
                            PortfolioService.TryParseIsoDate(ex.ClosedAt, "closedAt", out var parsedClosed, out _);
                            importedExceptions.Add(new ApplicationExceptionRecord
                            {
                                Id = ex.Id.HasValue && ex.Id.Value != Guid.Empty ? MapId(ex.Id.Value) : Guid.NewGuid(),
                                ProjectId = projectId,
                                ElementId = mappedAppId,
                                Title = ex.Title.Trim(),
                                Rationale = ex.Rationale.Trim(),
                                ExpiresAt = parsedExpires,
                                LinkedElementId = ex.LinkedElementId.HasValue ? MapId(ex.LinkedElementId.Value) : null,
                                ClosedAt = parsedClosed,
                                CreatedAt = now,
                                UpdatedAt = now
                            });
                        }
                    }

                    if (a.Successors is { Count: > 0 })
                    {
                        foreach (var sx in a.Successors)
                        {
                            importedSuccessions.Add(new ApplicationSuccessionRecord
                            {
                                Id = sx.Id.HasValue && sx.Id.Value != Guid.Empty ? MapId(sx.Id.Value) : Guid.NewGuid(),
                                ProjectId = projectId,
                                PredecessorElementId = mappedAppId,
                                SuccessorElementId = MapId(sx.SuccessorElementId),
                                Scope = (sx.Scope ?? string.Empty).Trim(),
                                CreatedAt = now,
                                UpdatedAt = now
                            });
                        }
                    }
                }

                if (importedAssessments.Count > 0)
                {
                    // Owner consolidation: resolve legacy free-text owners to exactly one active project member.
                    var ownerTexts = importedAssessments.Where(a => !string.IsNullOrWhiteSpace(a.Owner)).ToList();
                    if (ownerTexts.Count > 0)
                    {
                        var members = await new Governance.OwnershipService(_db).GetAssignableOwnersAsync(projectId, ct);
                        var elementsById = elements.ToDictionary(e => e.Id);
                        foreach (var a in ownerTexts)
                        {
                            var matches = members
                                .Where(m => string.Equals(m.Email, a.Owner, StringComparison.OrdinalIgnoreCase) ||
                                            string.Equals(m.DisplayName, a.Owner, StringComparison.OrdinalIgnoreCase))
                                .Select(m => m.UserId)
                                .Distinct()
                                .ToList();
                            if (matches.Count == 1 && elementsById.TryGetValue(a.ElementId, out var appElement) &&
                                !appElement.OwnerUserId.HasValue)
                            {
                                appElement.OwnerUserId = matches[0];
                            }
                        }
                    }

                    _db.ApplicationAssessments.AddRange(importedAssessments);
                    await _db.SaveChangesAsync(ct);
                }

                if (importedScores.Count > 0)
                {
                    _db.ApplicationCriterionScores.AddRange(importedScores);
                    await _db.SaveChangesAsync(ct);
                }

                if (importedPlateauStatuses.Count > 0)
                {
                    _db.ApplicationPlateauStatuses.AddRange(importedPlateauStatuses);
                    await _db.SaveChangesAsync(ct);
                }

                if (importedExceptions.Count > 0)
                {
                    _db.ApplicationExceptions.AddRange(importedExceptions);
                    await _db.SaveChangesAsync(ct);
                }

                if (importedSuccessions.Count > 0)
                {
                    _db.ApplicationSuccessions.AddRange(importedSuccessions);
                    await _db.SaveChangesAsync(ct);
                }

                _db.PortfolioHistoryEntries.Add(new PortfolioHistoryEntry
                {
                    Id = Guid.NewGuid(),
                    ProjectId = projectId,
                    ElementId = null,
                    ElementTitleSnapshot = "Applikationsportfolio (Import)",
                    ChangeType = PortfolioHistoryChangeTypes.Imported,
                    ChangedAt = now,
                    ChangedByUserId = null,
                    ChangedByDisplayName = "JSON-Import",
                    Summary = $"Applikationsportfolio importiert ({importedCriteria.Count} Kriterien, {importedAssessments.Count} Bewertungen)",
                    PreviousValueJson = "{}",
                    NewValueJson = JsonSerializer.Serialize(new
                    {
                        criteriaCount = importedCriteria.Count,
                        assessmentsCount = importedAssessments.Count
                    }),
                    Justification = null
                });
                await _db.SaveChangesAsync(ct);
            }

            if (payload.SynchronizationPoints is { Count: > 0 })
            {
                await ImportSynchronizationPointsAsync(projectId, payload.SynchronizationPoints, MapId, now, ct);
            }

            if (payload.CapabilityPortfolio?.Assessments is { Count: > 0 })
            {
                await ImportCapabilityPortfolioAsync(projectId, payload.CapabilityPortfolio, MapId, now, ct);
            }

            if (tx != null) await tx.CommitAsync(ct);

            var result = new ImportResultDto(
                ModelRootsImported: modelRoots.Count,
                PackagesImported: orderedPackages.Count,
                ElementsImported: elements.Count,
                RelationshipsImported: relationships.Count,
                ViewsImported: views.Count,
                NodesImported: nodes.Count,
                EdgesImported: edges.Count);

            if (tx != null) await _notifier.ProjectImportedAsync(projectId, result, ct);

            return ImportOutcome.Ok(result);
        }
        catch (DbUpdateException ex)
        {
            if (tx != null) await tx.RollbackAsync(ct);
            return ImportOutcome.Fail(
                StatusCodes.Status400BadRequest,
                "Database persistence failed during import; transaction rolled back.",
                [new ImportErrorDto("$", null, ex.InnerException?.Message ?? ex.Message)]);
        }
    }

    private async Task<Dictionary<Guid, Guid>?> BuildImportIdMapAsync(ImportPayload payload, CancellationToken ct)
    {
        var modelRootIds = payload.ModelRoots.Select(x => x.Id).ToList();
        var packageIds = payload.Packages.Select(x => x.Id).ToList();
        var elementIds = payload.Elements.Select(x => x.Id).ToList();
        var relationshipIds = payload.Relationships.Select(x => x.Id).ToList();
        var viewIds = payload.Views.Select(x => x.Id).ToList();
        var nodeIds = payload.Views.SelectMany(v => v.Nodes).Select(n => n.Id).ToList();
        var edgeIds = payload.Views.SelectMany(v => v.Edges).Select(e => e.Id).ToList();
        var criterionIds = payload.ApplicationPortfolio?.Config?.Criteria.Select(c => c.Id).ToList() ?? [];
        var exceptionIds = payload.ApplicationPortfolio?.Assessments
            .SelectMany(a => a.Exceptions ?? [])
            .Where(ex => ex.Id.HasValue && ex.Id.Value != Guid.Empty)
            .Select(ex => ex.Id!.Value)
            .ToList() ?? [];
        var successionIds = payload.ApplicationPortfolio?.Assessments
            .SelectMany(a => a.Successors ?? [])
            .Where(sx => sx.Id.HasValue && sx.Id.Value != Guid.Empty)
            .Select(sx => sx.Id!.Value)
            .ToList() ?? [];
        var syncPointIds = payload.SynchronizationPoints?
            .Where(s => s.Id.HasValue && s.Id.Value != Guid.Empty)
            .Select(s => s.Id!.Value)
            .ToList() ?? [];
        var syncCriterionIds = payload.SynchronizationPoints?
            .SelectMany(s => s.Criteria)
            .Where(c => c.Id.HasValue && c.Id.Value != Guid.Empty)
            .Select(c => c.Id!.Value)
            .ToList() ?? [];

        var hasCollision =
            (modelRootIds.Count > 0 && await _db.ModelRoots.AnyAsync(x => modelRootIds.Contains(x.Id), ct)) ||
            (packageIds.Count > 0 && await _db.Packages.AnyAsync(x => packageIds.Contains(x.Id), ct)) ||
            (elementIds.Count > 0 && await _db.ModelElements.AnyAsync(x => elementIds.Contains(x.Id), ct)) ||
            (relationshipIds.Count > 0 && await _db.ModelRelationships.AnyAsync(x => relationshipIds.Contains(x.Id), ct)) ||
            (viewIds.Count > 0 && await _db.DiagramViews.AnyAsync(x => viewIds.Contains(x.Id), ct)) ||
            (nodeIds.Count > 0 && await _db.ViewNodes.AnyAsync(x => nodeIds.Contains(x.Id), ct)) ||
            (edgeIds.Count > 0 && await _db.ViewEdges.AnyAsync(x => edgeIds.Contains(x.Id), ct)) ||
            (criterionIds.Count > 0 && await _db.PortfolioCriteria.AnyAsync(x => criterionIds.Contains(x.Id), ct)) ||
            (exceptionIds.Count > 0 && await _db.ApplicationExceptions.AnyAsync(x => exceptionIds.Contains(x.Id), ct)) ||
            (successionIds.Count > 0 && await _db.ApplicationSuccessions.AnyAsync(x => successionIds.Contains(x.Id), ct)) ||
            (syncPointIds.Count > 0 && await _db.SynchronizationPoints.AnyAsync(x => syncPointIds.Contains(x.Id), ct)) ||
            (syncCriterionIds.Count > 0 && await _db.SynchronizationPointCriteria.AnyAsync(x => syncCriterionIds.Contains(x.Id), ct));

        if (!hasCollision)
        {
            return null;
        }

        var map = new Dictionary<Guid, Guid>(
            modelRootIds.Count + packageIds.Count + elementIds.Count +
            relationshipIds.Count + viewIds.Count + nodeIds.Count + edgeIds.Count + criterionIds.Count + exceptionIds.Count);

        foreach (var id in modelRootIds) map[id] = Guid.NewGuid();
        foreach (var id in packageIds) map[id] = Guid.NewGuid();
        foreach (var id in elementIds) map[id] = Guid.NewGuid();
        foreach (var id in relationshipIds) map[id] = Guid.NewGuid();
        foreach (var id in viewIds) map[id] = Guid.NewGuid();
        foreach (var id in nodeIds) map[id] = Guid.NewGuid();
        foreach (var id in edgeIds) map[id] = Guid.NewGuid();
        foreach (var id in criterionIds) map[id] = Guid.NewGuid();
        foreach (var id in exceptionIds) map[id] = Guid.NewGuid();
        foreach (var id in successionIds) map[id] = Guid.NewGuid();
        foreach (var id in syncPointIds) map[id] = Guid.NewGuid();
        foreach (var id in syncCriterionIds) map[id] = Guid.NewGuid();

        return map;
    }

    private static List<ImportErrorDto> ValidateSemantics(ImportPayload payload)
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
                    $"Duplicate entity ID '{id:D}' (already defined at {firstPath})."));
            }
            else
            {
                seenIds[id] = jsonPath;
            }
        }

        // Collect ModelRoots
        var modelRootIds = new HashSet<Guid>();
        for (var i = 0; i < payload.ModelRoots.Count; i++)
        {
            var mr = payload.ModelRoots[i];
            TrackId(mr.Id, $"$.modelRoots[{i}].id");
            modelRootIds.Add(mr.Id);
        }

        // Collect Packages
        var packagesById = new Dictionary<Guid, ImportPackage>();
        for (var i = 0; i < payload.Packages.Count; i++)
        {
            var pkg = payload.Packages[i];
            TrackId(pkg.Id, $"$.packages[{i}].id");
            packagesById.TryAdd(pkg.Id, pkg);
        }

        // Validate Package references & cycles
        for (var i = 0; i < payload.Packages.Count; i++)
        {
            var pkg = payload.Packages[i];
            var entityId = pkg.Id.ToString("D");

            if (!modelRootIds.Contains(pkg.ModelRootId))
            {
                errors.Add(new ImportErrorDto(
                    $"$.packages[{i}].modelRootId",
                    entityId,
                    $"Referenced modelRootId '{pkg.ModelRootId:D}' does not exist in modelRoots."));
            }

            if (pkg.ParentPackageId.HasValue)
            {
                var parentId = pkg.ParentPackageId.Value;
                if (!packagesById.TryGetValue(parentId, out var parentPkg))
                {
                    errors.Add(new ImportErrorDto(
                        $"$.packages[{i}].parentPackageId",
                        entityId,
                        $"Referenced parentPackageId '{parentId:D}' does not exist in packages."));
                }
                else
                {
                    if (parentPkg.ModelRootId != pkg.ModelRootId)
                    {
                        errors.Add(new ImportErrorDto(
                            $"$.packages[{i}].parentPackageId",
                            entityId,
                            $"Parent package '{parentId:D}' belongs to a different modelRootId ('{parentPkg.ModelRootId:D}') than '{pkg.ModelRootId:D}'."));
                    }

                    // Cycle detection
                    var visited = new HashSet<Guid> { pkg.Id };
                    var cursor = pkg.ParentPackageId;
                    while (cursor.HasValue)
                    {
                        if (!visited.Add(cursor.Value))
                        {
                            errors.Add(new ImportErrorDto(
                                $"$.packages[{i}].parentPackageId",
                                entityId,
                                $"Circular package hierarchy detected involving package '{pkg.Id:D}'."));
                            break;
                        }

                        cursor = packagesById.TryGetValue(cursor.Value, out var next)
                            ? next.ParentPackageId
                            : null;
                    }
                }
            }
        }

        // Collect and validate Elements
        var elementsById = new Dictionary<Guid, ImportElement>();
        for (var i = 0; i < payload.Elements.Count; i++)
        {
            var el = payload.Elements[i];
            TrackId(el.Id, $"$.elements[{i}].id");
            elementsById.TryAdd(el.Id, el);

            if (!packagesById.ContainsKey(el.PackageId))
            {
                errors.Add(new ImportErrorDto(
                    $"$.elements[{i}].packageId",
                    el.Id.ToString("D"),
                    $"Referenced packageId '{el.PackageId:D}' does not exist in packages."));
            }

            if (!BpmnRelationshipMatrix.ValidateElementProperties(
                    el.ElementType,
                    string.IsNullOrWhiteSpace(el.BpmnEventDefinition) ? null : el.BpmnEventDefinition.Trim(),
                    el.BpmnIsInterrupting,
                    string.IsNullOrWhiteSpace(el.BpmnLoopCharacteristic) ? null : el.BpmnLoopCharacteristic.Trim(),
                    el.BpmnIsForCompensation,
                    el.BpmnIsAdHoc,
                    el.BpmnIsExpanded,
                    el.BpmnIsCollection,
                    string.IsNullOrWhiteSpace(el.BpmnDataState) ? null : el.BpmnDataState.Trim(),
                    out var bpmnElError))
            {
                errors.Add(new ImportErrorDto(
                    $"$.elements[{i}]",
                    el.Id.ToString("D"),
                    bpmnElError ?? "Invalid BPMN element properties."));
            }

            if ((!string.IsNullOrWhiteSpace(el.VendorSupportEndDate) || !string.IsNullOrWhiteSpace(el.TechnologyStandardStatus) || el.TechnologyAnnualCost.HasValue) &&
                !TechnologyElementTypes.IsSupported(el.ElementType))
            {
                errors.Add(new ImportErrorDto(
                    $"$.elements[{i}]",
                    el.Id.ToString("D"),
                    $"vendorSupportEndDate, technologyStandardStatus and technologyAnnualCost are only allowed on ArchiMate_SystemSoftware, ArchiMate_Node, and ArchiMate_TechnologyService (found '{el.ElementType}')."));
            }

            if (el.TechnologyAnnualCost is < 0m)
            {
                errors.Add(new ImportErrorDto($"$.elements[{i}].technologyAnnualCost", el.Id.ToString("D"), "technologyAnnualCost must not be negative."));
            }

            if (!PortfolioService.TryParseIsoDate(el.VendorSupportEndDate, "vendorSupportEndDate", out _, out var supportEndErr))
            {
                errors.Add(new ImportErrorDto($"$.elements[{i}].vendorSupportEndDate", el.Id.ToString("D"), supportEndErr!));
            }

            if (!string.IsNullOrWhiteSpace(el.TechnologyStandardStatus) &&
                !TechnologyStandardStatuses.IsValid(el.TechnologyStandardStatus.Trim()))
            {
                errors.Add(new ImportErrorDto(
                    $"$.elements[{i}].technologyStandardStatus",
                    el.Id.ToString("D"),
                    $"Invalid technologyStandardStatus '{el.TechnologyStandardStatus}'."));
            }

            if (!PortfolioService.TryParseIsoDate(el.LastReviewedAt, "lastReviewedAt", out _, out var reviewedErr))
            {
                errors.Add(new ImportErrorDto($"$.elements[{i}].lastReviewedAt", el.Id.ToString("D"), reviewedErr!));
            }
        }

        // Data-governance validation (needs the complete element index for system-of-record references)
        for (var i = 0; i < payload.Elements.Count; i++)
        {
            var el = payload.Elements[i];
            var dg = el.DataGovernance;
            if (dg is null) continue;

            var entityId = el.Id.ToString("D");
            void DgError(string field, string message) =>
                errors.Add(new ImportErrorDto($"$.elements[{i}].dataGovernance.{field}", entityId, message));

            if (!DataGovernanceElementTypes.IsSupported(el.ElementType))
            {
                errors.Add(new ImportErrorDto(
                    $"$.elements[{i}].dataGovernance",
                    entityId,
                    $"dataGovernance is only allowed on ArchiMate_BusinessObject and ArchiMate_DataObject (found '{el.ElementType}')."));
                continue;
            }

            if (!string.IsNullOrWhiteSpace(dg.Granularity) && !DataGranularities.IsValid(dg.Granularity.Trim()))
                DgError("granularity", $"Invalid granularity '{dg.Granularity}'.");
            if (!string.IsNullOrWhiteSpace(dg.Classification) && !DataClassifications.IsValid(dg.Classification.Trim()))
                DgError("classification", $"Invalid classification '{dg.Classification}'.");
            if (!string.IsNullOrWhiteSpace(dg.LegalBasis) && !DataLegalBases.IsValid(dg.LegalBasis.Trim()))
                DgError("legalBasis", $"Invalid legalBasis '{dg.LegalBasis}'.");
            if (!string.IsNullOrWhiteSpace(dg.Residency) && !DataResidencies.IsValid(dg.Residency.Trim()))
                DgError("residency", $"Invalid residency '{dg.Residency}'.");
            if (!string.IsNullOrWhiteSpace(dg.Confidentiality) && !ProtectionLevels.IsValid(dg.Confidentiality.Trim()))
                DgError("confidentiality", $"Invalid confidentiality '{dg.Confidentiality}'.");
            if (!string.IsNullOrWhiteSpace(dg.Integrity) && !ProtectionLevels.IsValid(dg.Integrity.Trim()))
                DgError("integrity", $"Invalid integrity '{dg.Integrity}'.");
            if (!string.IsNullOrWhiteSpace(dg.Availability) && !ProtectionLevels.IsValid(dg.Availability.Trim()))
                DgError("availability", $"Invalid availability '{dg.Availability}'.");
            if (dg.RetentionMonths is < 0 or > 1200)
                DgError("retentionMonths", "retentionMonths must be between 0 and 1200.");
            if (dg.SensitiveCategory?.Length > 200) DgError("sensitiveCategory", "sensitiveCategory must not exceed 200 characters.");
            if (dg.RetentionTrigger?.Length > 300) DgError("retentionTrigger", "retentionTrigger must not exceed 300 characters.");
            if (dg.DeletionMechanism?.Length > 500) DgError("deletionMechanism", "deletionMechanism must not exceed 500 characters.");

            if (dg.SystemOfRecordElementId is Guid sorId)
            {
                if (!elementsById.TryGetValue(sorId, out var sorEl))
                    DgError("systemOfRecordElementId", $"Referenced systemOfRecordElementId '{sorId:D}' does not exist in elements.");
                else if (sorEl.ElementType != ElementTypes.ArchiMateApplicationComponent)
                    DgError("systemOfRecordElementId", "systemOfRecordElementId must reference an ArchiMate_ApplicationComponent.");
            }
        }

        // Collect and validate Relationships
        var relationshipsById = new Dictionary<Guid, ImportRelationship>();
        for (var i = 0; i < payload.Relationships.Count; i++)
        {
            var rel = payload.Relationships[i];
            var entityId = rel.Id.ToString("D");
            TrackId(rel.Id, $"$.relationships[{i}].id");
            relationshipsById.TryAdd(rel.Id, rel);

            var hasSourceEl = elementsById.TryGetValue(rel.SourceElementId, out var sourceEl);
            if (!hasSourceEl)
            {
                errors.Add(new ImportErrorDto(
                    $"$.relationships[{i}].sourceElementId",
                    entityId,
                    $"Referenced sourceElementId '{rel.SourceElementId:D}' does not exist in elements."));
            }

            var hasTargetEl = elementsById.TryGetValue(rel.TargetElementId, out var targetEl);
            if (!hasTargetEl)
            {
                errors.Add(new ImportErrorDto(
                    $"$.relationships[{i}].targetElementId",
                    entityId,
                    $"Referenced targetElementId '{rel.TargetElementId:D}' does not exist in elements."));
            }

            if (hasSourceEl && hasTargetEl)
            {
                var accessType = string.IsNullOrWhiteSpace(rel.AccessType) ? null : rel.AccessType.Trim();
                var influenceModifier = string.IsNullOrWhiteSpace(rel.InfluenceModifier) ? null : rel.InfluenceModifier.Trim();
                var sourceMultiplicity = string.IsNullOrWhiteSpace(rel.SourceMultiplicity) ? null : rel.SourceMultiplicity.Trim();
                var targetMultiplicity = string.IsNullOrWhiteSpace(rel.TargetMultiplicity) ? null : rel.TargetMultiplicity.Trim();
                var sourceRole = string.IsNullOrWhiteSpace(rel.SourceRole) ? null : rel.SourceRole.Trim();
                var targetRole = string.IsNullOrWhiteSpace(rel.TargetRole) ? null : rel.TargetRole.Trim();
                var stereotype = string.IsNullOrWhiteSpace(rel.Stereotype) ? null : rel.Stereotype.Trim();
                var conditionExpression = string.IsNullOrWhiteSpace(rel.ConditionExpression) ? null : rel.ConditionExpression.Trim();
                if (!ArchiMateRelationshipMatrix.ValidateRelationship(
                        sourceEl!.ElementType,
                        targetEl!.ElementType,
                        rel.RelationshipType,
                        accessType,
                        influenceModifier,
                        rel.IsDirected,
                        out var relError,
                        out _,
                        sourceMultiplicity,
                        targetMultiplicity,
                        sourceRole,
                        targetRole,
                        stereotype,
                        rel.IsDefaultFlow,
                        conditionExpression,
                        string.IsNullOrWhiteSpace(rel.CrudFlags) ? null : rel.CrudFlags.Trim(),
                        rel.IsSystemOfRecord))
                {
                    errors.Add(new ImportErrorDto(
                        $"$.relationships[{i}].relationshipType",
                        entityId,
                        relError ?? $"Relationship '{rel.RelationshipType}' is not allowed between '{sourceEl.ElementType}' and '{targetEl.ElementType}'."));
                }
            }
        }

        // Collect and validate Views, Nodes, Edges
        for (var i = 0; i < payload.Views.Count; i++)
        {
            var view = payload.Views[i];
            var viewEntityId = view.Id.ToString("D");
            TrackId(view.Id, $"$.views[{i}].id");

            if (!packagesById.ContainsKey(view.PackageId))
            {
                errors.Add(new ImportErrorDto(
                    $"$.views[{i}].packageId",
                    viewEntityId,
                    $"Referenced packageId '{view.PackageId:D}' does not exist in packages."));
            }

            var viewNodesById = new Dictionary<Guid, ImportViewNode>();
            for (var j = 0; j < view.Nodes.Count; j++)
            {
                var node = view.Nodes[j];
                var nodeEntityId = node.Id.ToString("D");
                TrackId(node.Id, $"$.views[{i}].nodes[{j}].id");
                viewNodesById.TryAdd(node.Id, node);

                if (!elementsById.ContainsKey(node.ElementId))
                {
                    errors.Add(new ImportErrorDto(
                        $"$.views[{i}].nodes[{j}].elementId",
                        nodeEntityId,
                        $"Referenced elementId '{node.ElementId:D}' does not exist in elements."));
                }
            }

            // Validate ViewNode parentNodeId references, cycles & BPMN containment rules
            for (var j = 0; j < view.Nodes.Count; j++)
            {
                var node = view.Nodes[j];
                if (!node.ParentNodeId.HasValue) continue;

                var nodeEntityId = node.Id.ToString("D");
                var parentId = node.ParentNodeId.Value;

                if (parentId == node.Id)
                {
                    errors.Add(new ImportErrorDto(
                        $"$.views[{i}].nodes[{j}].parentNodeId",
                        nodeEntityId,
                        $"Node '{node.Id:D}' cannot reference itself as parentNodeId."));
                    continue;
                }

                if (!viewNodesById.TryGetValue(parentId, out var parentNode))
                {
                    errors.Add(new ImportErrorDto(
                        $"$.views[{i}].nodes[{j}].parentNodeId",
                        nodeEntityId,
                        $"Referenced parentNodeId '{parentId:D}' does not exist in view '{view.Id:D}' nodes."));
                    continue;
                }

                // Cycle detection
                var visited = new HashSet<Guid> { node.Id };
                var cursor = node.ParentNodeId;
                while (cursor.HasValue)
                {
                    if (!visited.Add(cursor.Value))
                    {
                        errors.Add(new ImportErrorDto(
                            $"$.views[{i}].nodes[{j}].parentNodeId",
                            nodeEntityId,
                            $"Circular parentNodeId hierarchy detected involving node '{node.Id:D}'."));
                        break;
                    }
                    cursor = viewNodesById.TryGetValue(cursor.Value, out var nextNode) ? nextNode.ParentNodeId : null;
                }

                if (elementsById.TryGetValue(parentNode.ElementId, out var parentEl) &&
                    elementsById.TryGetValue(node.ElementId, out var childEl) &&
                    !BpmnRelationshipMatrix.IsValidParentChild(parentEl.ElementType, childEl.ElementType, out var parentChildError))
                {
                    errors.Add(new ImportErrorDto(
                        $"$.views[{i}].nodes[{j}].parentNodeId",
                        nodeEntityId,
                        parentChildError ?? "Invalid parent-child node containment."));
                }
            }

            for (var j = 0; j < view.Edges.Count; j++)
            {
                var edge = view.Edges[j];
                var edgeEntityId = edge.Id.ToString("D");
                TrackId(edge.Id, $"$.views[{i}].edges[{j}].id");

                var hasRel = relationshipsById.TryGetValue(edge.RelationshipId, out var rel);
                if (!hasRel)
                {
                    errors.Add(new ImportErrorDto(
                        $"$.views[{i}].edges[{j}].relationshipId",
                        edgeEntityId,
                        $"Referenced relationshipId '{edge.RelationshipId:D}' does not exist in relationships."));
                }

                var hasSource = viewNodesById.TryGetValue(edge.SourceNodeId, out var sourceNode);
                if (!hasSource)
                {
                    errors.Add(new ImportErrorDto(
                        $"$.views[{i}].edges[{j}].sourceNodeId",
                        edgeEntityId,
                        $"Referenced sourceNodeId '{edge.SourceNodeId:D}' does not exist in view '{view.Id:D}' nodes."));
                }

                var hasTarget = viewNodesById.TryGetValue(edge.TargetNodeId, out var targetNode);
                if (!hasTarget)
                {
                    errors.Add(new ImportErrorDto(
                        $"$.views[{i}].edges[{j}].targetNodeId",
                        edgeEntityId,
                        $"Referenced targetNodeId '{edge.TargetNodeId:D}' does not exist in view '{view.Id:D}' nodes."));
                }

                if (hasRel && hasSource && rel!.SourceElementId != sourceNode!.ElementId)
                {
                    errors.Add(new ImportErrorDto(
                        $"$.views[{i}].edges[{j}].sourceNodeId",
                        edgeEntityId,
                        $"Source node '{edge.SourceNodeId:D}' references element '{sourceNode.ElementId:D}', which does not match relationship sourceElementId '{rel.SourceElementId:D}'."));
                }

                if (hasRel && hasTarget && rel!.TargetElementId != targetNode!.ElementId)
                {
                    errors.Add(new ImportErrorDto(
                        $"$.views[{i}].edges[{j}].targetNodeId",
                        edgeEntityId,
                        $"Target node '{edge.TargetNodeId:D}' references element '{targetNode.ElementId:D}', which does not match relationship targetElementId '{rel.TargetElementId:D}'."));
                }
            }
        }

        // Validate optional applicationPortfolio block
        if (payload.ApplicationPortfolio is not null)
        {
            var cfg = payload.ApplicationPortfolio.Config;
            var criterionIds = new HashSet<Guid>();
            for (var i = 0; i < cfg.Criteria.Count; i++)
            {
                var c = cfg.Criteria[i];
                TrackId(c.Id, $"$.applicationPortfolio.config.criteria[{i}].id");
                criterionIds.Add(c.Id);

                if (c.Weight < 0m)
                {
                    errors.Add(new ImportErrorDto(
                        $"$.applicationPortfolio.config.criteria[{i}].weight",
                        c.Id.ToString("D"),
                        "Criterion weight must not be negative."));
                }
            }

            if (cfg.BusinessThreshold < PortfolioDefaults.MinScore || cfg.BusinessThreshold > PortfolioDefaults.MaxScore)
            {
                errors.Add(new ImportErrorDto(
                    "$.applicationPortfolio.config.businessThreshold",
                    null,
                    "businessThreshold must be between 1.0 and 5.0."));
            }

            if (cfg.TechnicalThreshold < PortfolioDefaults.MinScore || cfg.TechnicalThreshold > PortfolioDefaults.MaxScore)
            {
                errors.Add(new ImportErrorDto(
                    "$.applicationPortfolio.config.technicalThreshold",
                    null,
                    "technicalThreshold must be between 1.0 and 5.0."));
            }

            if (cfg.ActivePlateauElementId.HasValue)
            {
                var pid = cfg.ActivePlateauElementId.Value;
                if (!elementsById.TryGetValue(pid, out var plateauEl))
                {
                    errors.Add(new ImportErrorDto(
                        "$.applicationPortfolio.config.activePlateauElementId",
                        pid.ToString("D"),
                        $"Referenced activePlateauElementId '{pid:D}' does not exist in elements."));
                }
                else if (!string.Equals(plateauEl.ElementType, ElementTypes.ArchiMatePlateau, StringComparison.Ordinal))
                {
                    errors.Add(new ImportErrorDto(
                        "$.applicationPortfolio.config.activePlateauElementId",
                        pid.ToString("D"),
                        $"Element '{pid:D}' has type '{plateauEl.ElementType}' and cannot be used as activePlateauElementId (expected ArchiMate_Plateau)."));
                }
            }

            var seenAssessmentElementIds = new HashSet<Guid>();
            for (var i = 0; i < payload.ApplicationPortfolio.Assessments.Count; i++)
            {
                var a = payload.ApplicationPortfolio.Assessments[i];
                var entityId = a.ElementId.ToString("D");

                if (!seenAssessmentElementIds.Add(a.ElementId))
                {
                    errors.Add(new ImportErrorDto(
                        $"$.applicationPortfolio.assessments[{i}].elementId",
                        entityId,
                        $"Duplicate portfolio assessment for elementId '{entityId}'."));
                }

                if (!elementsById.TryGetValue(a.ElementId, out var targetEl))
                {
                    errors.Add(new ImportErrorDto(
                        $"$.applicationPortfolio.assessments[{i}].elementId",
                        entityId,
                        $"Referenced elementId '{entityId}' does not exist in elements."));
                }
                else if (!string.Equals(targetEl.ElementType, ElementTypes.ArchiMateApplicationComponent, StringComparison.Ordinal))
                {
                    errors.Add(new ImportErrorDto(
                        $"$.applicationPortfolio.assessments[{i}].elementId",
                        entityId,
                        $"Element '{entityId}' has type '{targetEl.ElementType}' and cannot be assessed in applicationPortfolio (expected ArchiMate_ApplicationComponent)."));
                }

                if (!string.IsNullOrWhiteSpace(a.ManualRecommendation) && string.IsNullOrWhiteSpace(a.ManualJustification))
                {
                    errors.Add(new ImportErrorDto(
                        $"$.applicationPortfolio.assessments[{i}].manualJustification",
                        entityId,
                        "manualJustification is required when manualRecommendation is specified."));
                }

                if (!PortfolioService.TryParseIsoDate(a.EndOfLifeDate, "endOfLifeDate", out _, out var eolErr))
                {
                    errors.Add(new ImportErrorDto($"$.applicationPortfolio.assessments[{i}].endOfLifeDate", entityId, eolErr!));
                }
                if (!PortfolioService.TryParseIsoDate(a.ActualIntroductionDate, "actualIntroductionDate", out _, out var introErr))
                {
                    errors.Add(new ImportErrorDto($"$.applicationPortfolio.assessments[{i}].actualIntroductionDate", entityId, introErr!));
                }
                if (!PortfolioService.TryParseIsoDate(a.ActualRetirementDate, "actualRetirementDate", out _, out var retireErr))
                {
                    errors.Add(new ImportErrorDto($"$.applicationPortfolio.assessments[{i}].actualRetirementDate", entityId, retireErr!));
                }

                var plannedFields = new (string Name, string? Raw)[]
                {
                    ("plannedIntroductionStartDate", a.PlannedIntroductionStartDate),
                    ("plannedGoLiveDate", a.PlannedGoLiveDate),
                    ("plannedPhaseOutStartDate", a.PlannedPhaseOutStartDate),
                    ("plannedRetirementDate", a.PlannedRetirementDate)
                };
                var plannedValues = new DateOnly?[plannedFields.Length];
                var plannedParseOk = true;
                for (var p = 0; p < plannedFields.Length; p++)
                {
                    if (!PortfolioService.TryParseIsoDate(plannedFields[p].Raw, plannedFields[p].Name, out plannedValues[p], out var plannedErr))
                    {
                        plannedParseOk = false;
                        errors.Add(new ImportErrorDto($"$.applicationPortfolio.assessments[{i}].{plannedFields[p].Name}", entityId, plannedErr!));
                    }
                }
                if (plannedParseOk && PortfolioService.ValidatePlannedDatesOrder(plannedValues) is { } orderErr)
                {
                    errors.Add(new ImportErrorDto($"$.applicationPortfolio.assessments[{i}]", entityId,
                        $"Planned lifecycle dates must be chronological (introduction start <= go-live <= phase-out start <= retirement): {orderErr}"));
                }

                if (a.Successors is { Count: > 0 })
                {
                    if (a.RetiredWithoutSuccessor == true)
                    {
                        errors.Add(new ImportErrorDto(
                            $"$.applicationPortfolio.assessments[{i}].retiredWithoutSuccessor",
                            entityId,
                            "retiredWithoutSuccessor cannot be true while successors are specified."));
                    }

                    var seenSuccessors = new HashSet<Guid>();
                    for (var j = 0; j < a.Successors.Count; j++)
                    {
                        var sx = a.Successors[j];
                        var path = $"$.applicationPortfolio.assessments[{i}].successors[{j}]";
                        if (sx.Id.HasValue && sx.Id.Value != Guid.Empty)
                        {
                            TrackId(sx.Id.Value, path + ".id");
                        }

                        if (sx.SuccessorElementId == a.ElementId)
                        {
                            errors.Add(new ImportErrorDto(path + ".successorElementId", entityId, "An application cannot be its own successor."));
                        }
                        else if (!seenSuccessors.Add(sx.SuccessorElementId))
                        {
                            errors.Add(new ImportErrorDto(path + ".successorElementId", entityId,
                                $"Duplicate successor '{sx.SuccessorElementId:D}'."));
                        }

                        if (!elementsById.TryGetValue(sx.SuccessorElementId, out var succEl))
                        {
                            errors.Add(new ImportErrorDto(path + ".successorElementId", entityId,
                                $"Referenced successorElementId '{sx.SuccessorElementId:D}' does not exist in elements."));
                        }
                        else if (!string.Equals(succEl.ElementType, ElementTypes.ArchiMateApplicationComponent, StringComparison.Ordinal))
                        {
                            errors.Add(new ImportErrorDto(path + ".successorElementId", entityId,
                                $"Element '{sx.SuccessorElementId:D}' has type '{succEl.ElementType}' (expected ArchiMate_ApplicationComponent)."));
                        }

                        if ((sx.Scope ?? string.Empty).Trim().Length > PortfolioService.MaxSuccessionScopeLength)
                        {
                            errors.Add(new ImportErrorDto(path + ".scope", entityId,
                                $"scope must be at most {PortfolioService.MaxSuccessionScopeLength} characters."));
                        }
                    }
                }

                var seenScoreCriteria = new HashSet<Guid>();
                for (var j = 0; j < a.Scores.Count; j++)
                {
                    var s = a.Scores[j];
                    if (!seenScoreCriteria.Add(s.CriterionId))
                    {
                        errors.Add(new ImportErrorDto(
                            $"$.applicationPortfolio.assessments[{i}].scores[{j}].criterionId",
                            entityId,
                            $"Duplicate score entry for criterionId '{s.CriterionId:D}'."));
                    }

                    if (!criterionIds.Contains(s.CriterionId))
                    {
                        errors.Add(new ImportErrorDto(
                            $"$.applicationPortfolio.assessments[{i}].scores[{j}].criterionId",
                            entityId,
                            $"Referenced criterionId '{s.CriterionId:D}' does not exist in applicationPortfolio.config.criteria."));
                    }
                }

                if (a.PlateauStatuses is { Count: > 0 })
                {
                    var seenPlateaus = new HashSet<Guid>();
                    for (var j = 0; j < a.PlateauStatuses.Count; j++)
                    {
                        var ps = a.PlateauStatuses[j];
                        if (!seenPlateaus.Add(ps.PlateauElementId))
                        {
                            errors.Add(new ImportErrorDto(
                                $"$.applicationPortfolio.assessments[{i}].plateauStatuses[{j}].plateauElementId",
                                entityId,
                                $"Duplicate plateau status for plateauElementId '{ps.PlateauElementId:D}'."));
                        }

                        if (!elementsById.TryGetValue(ps.PlateauElementId, out var plateauEl))
                        {
                            errors.Add(new ImportErrorDto(
                                $"$.applicationPortfolio.assessments[{i}].plateauStatuses[{j}].plateauElementId",
                                entityId,
                                $"Referenced plateauElementId '{ps.PlateauElementId:D}' does not exist in elements."));
                        }
                        else if (!string.Equals(plateauEl.ElementType, ElementTypes.ArchiMatePlateau, StringComparison.Ordinal))
                        {
                            errors.Add(new ImportErrorDto(
                                $"$.applicationPortfolio.assessments[{i}].plateauStatuses[{j}].plateauElementId",
                                entityId,
                                $"Element '{ps.PlateauElementId:D}' has type '{plateauEl.ElementType}' (expected ArchiMate_Plateau)."));
                        }

                        if (!PortfolioTargetStatuses.IsValid(ps.TargetStatus?.Trim()))
                        {
                            errors.Add(new ImportErrorDto(
                                $"$.applicationPortfolio.assessments[{i}].plateauStatuses[{j}].targetStatus",
                                entityId,
                                $"Invalid targetStatus '{ps.TargetStatus}'."));
                        }
                    }
                }

                if (a.Exceptions is { Count: > 0 })
                {
                    for (var j = 0; j < a.Exceptions.Count; j++)
                    {
                        var ex = a.Exceptions[j];
                        if (ex.Id.HasValue && ex.Id.Value != Guid.Empty)
                        {
                            TrackId(ex.Id.Value, $"$.applicationPortfolio.assessments[{i}].exceptions[{j}].id");
                        }

                        if (string.IsNullOrWhiteSpace(ex.Title) || ex.Title.Trim().Length > 200)
                        {
                            errors.Add(new ImportErrorDto(
                                $"$.applicationPortfolio.assessments[{i}].exceptions[{j}].title",
                                entityId,
                                "Exception title must be between 1 and 200 characters."));
                        }

                        if (string.IsNullOrWhiteSpace(ex.Rationale) || ex.Rationale.Trim().Length > 2000)
                        {
                            errors.Add(new ImportErrorDto(
                                $"$.applicationPortfolio.assessments[{i}].exceptions[{j}].rationale",
                                entityId,
                                "Exception rationale must be between 1 and 2000 characters."));
                        }

                        if (!PortfolioService.TryParseIsoDate(ex.ExpiresAt, "expiresAt", out _, out var expErr))
                        {
                            errors.Add(new ImportErrorDto($"$.applicationPortfolio.assessments[{i}].exceptions[{j}].expiresAt", entityId, expErr!));
                        }

                        if (!PortfolioService.TryParseIsoDate(ex.ClosedAt, "closedAt", out _, out var closedErr))
                        {
                            errors.Add(new ImportErrorDto($"$.applicationPortfolio.assessments[{i}].exceptions[{j}].closedAt", entityId, closedErr!));
                        }

                        if (ex.LinkedElementId.HasValue)
                        {
                            if (!elementsById.TryGetValue(ex.LinkedElementId.Value, out var linkedEl))
                            {
                                errors.Add(new ImportErrorDto(
                                    $"$.applicationPortfolio.assessments[{i}].exceptions[{j}].linkedElementId",
                                    entityId,
                                    $"Referenced linkedElementId '{ex.LinkedElementId.Value:D}' does not exist in elements."));
                            }
                            else if (!ExceptionLinkElementTypes.IsAllowed(linkedEl.ElementType))
                            {
                                errors.Add(new ImportErrorDto(
                                    $"$.applicationPortfolio.assessments[{i}].exceptions[{j}].linkedElementId",
                                    entityId,
                                    $"Element '{ex.LinkedElementId.Value:D}' has type '{linkedEl.ElementType}' (expected ArchiMate_Constraint or ArchiMate_Assessment)."));
                            }
                        }
                    }
                }
            }
        }

        ValidateSuccessionGraph(payload, errors);
        ValidateSynchronizationPoints(payload, elementsById, TrackId, errors);
        ValidateCapabilityPortfolio(payload, elementsById, errors);

        return errors;
    }

    private static void ValidateSuccessionGraph(ImportPayload payload, List<ImportErrorDto> errors)
    {
        var assessments = payload.ApplicationPortfolio?.Assessments;
        if (assessments is null) return;

        var edges = new List<(Guid Predecessor, Guid Successor)>();
        for (var i = 0; i < assessments.Count; i++)
        {
            var a = assessments[i];
            if (a.Successors is not { Count: > 0 }) continue;
            for (var j = 0; j < a.Successors.Count; j++)
            {
                var succ = a.Successors[j].SuccessorElementId;
                if (succ == a.ElementId || edges.Contains((a.ElementId, succ))) continue; // reported elsewhere
                if (PortfolioService.HasSuccessionCycle(edges, a.ElementId, succ))
                {
                    errors.Add(new ImportErrorDto(
                        $"$.applicationPortfolio.assessments[{i}].successors[{j}].successorElementId",
                        a.ElementId.ToString("D"),
                        $"Succession '{a.ElementId:D}' -> '{succ:D}' would create a cycle in the succession graph."));
                    continue;
                }
                edges.Add((a.ElementId, succ));
            }
        }
    }

    private static void ValidateSynchronizationPoints(
        ImportPayload payload,
        IReadOnlyDictionary<Guid, ImportElement> elementsById,
        Action<Guid, string> trackId,
        List<ImportErrorDto> errors)
    {
        if (payload.SynchronizationPoints is not { Count: > 0 })
        {
            return;
        }

        void CheckType(Guid id, string expectedType, string path, string? entityId, string field)
        {
            if (!elementsById.TryGetValue(id, out var el))
            {
                errors.Add(new ImportErrorDto(path, entityId, $"Referenced {field} '{id:D}' does not exist in elements."));
            }
            else if (!string.Equals(el.ElementType, expectedType, StringComparison.Ordinal))
            {
                errors.Add(new ImportErrorDto(path, entityId, $"Element '{id:D}' has type '{el.ElementType}' (expected {expectedType})."));
            }
        }

        var seenEvents = new HashSet<Guid>();
        for (var i = 0; i < payload.SynchronizationPoints.Count; i++)
        {
            var sp = payload.SynchronizationPoints[i];
            var basePath = $"$.synchronizationPoints[{i}]";
            var entityId = sp.ElementId.ToString("D");

            if (sp.Id.HasValue && sp.Id.Value != Guid.Empty)
            {
                trackId(sp.Id.Value, $"{basePath}.id");
            }

            if (!seenEvents.Add(sp.ElementId))
            {
                errors.Add(new ImportErrorDto($"{basePath}.elementId", entityId,
                    $"Duplicate synchronization point for elementId '{sp.ElementId:D}' (at most one per Implementation Event)."));
            }

            CheckType(sp.ElementId, ElementTypes.ArchiMateImplementationEvent, $"{basePath}.elementId", entityId, "elementId");
            CheckType(sp.SourcePlateauElementId, ElementTypes.ArchiMatePlateau, $"{basePath}.sourcePlateauElementId", entityId, "sourcePlateauElementId");
            CheckType(sp.TargetPlateauElementId, ElementTypes.ArchiMatePlateau, $"{basePath}.targetPlateauElementId", entityId, "targetPlateauElementId");

            if (sp.SourcePlateauElementId == sp.TargetPlateauElementId)
            {
                errors.Add(new ImportErrorDto($"{basePath}.targetPlateauElementId", entityId,
                    "sourcePlateauElementId and targetPlateauElementId must reference different plateaus."));
            }

            if (!SynchronizationPointService.TryParseTargetDate(sp.TargetDate, out _))
            {
                errors.Add(new ImportErrorDto($"{basePath}.targetDate", entityId, $"Invalid targetDate '{sp.TargetDate}' (expected YYYY-MM-DD)."));
            }

            if ((sp.Approver?.Trim().Length ?? 0) > SynchronizationPointService.MaxNameLength)
            {
                errors.Add(new ImportErrorDto($"{basePath}.approver", entityId, "Approver must be at most 200 characters."));
            }

            for (var j = 0; j < sp.Criteria.Count; j++)
            {
                var c = sp.Criteria[j];
                var cPath = $"{basePath}.criteria[{j}]";
                if (c.Id.HasValue && c.Id.Value != Guid.Empty)
                {
                    trackId(c.Id.Value, $"{cPath}.id");
                }

                var condition = c.Condition?.Trim() ?? string.Empty;
                if (condition.Length is 0 or > SynchronizationPointService.MaxConditionLength)
                {
                    errors.Add(new ImportErrorDto($"{cPath}.condition", entityId, "Criterion condition must be between 1 and 1000 characters."));
                }

                if ((c.Responsible?.Trim().Length ?? 0) > SynchronizationPointService.MaxNameLength)
                {
                    errors.Add(new ImportErrorDto($"{cPath}.responsible", entityId, "Responsible must be at most 200 characters."));
                }

                if ((c.AcceptanceNote?.Trim().Length ?? 0) > SynchronizationPointService.MaxAcceptanceNoteLength)
                {
                    errors.Add(new ImportErrorDto($"{cPath}.acceptanceNote", entityId, "Acceptance note must be at most 2000 characters."));
                }

                if (c.DeliverableElementId.HasValue)
                {
                    CheckType(c.DeliverableElementId.Value, ElementTypes.ArchiMateDeliverable, $"{cPath}.deliverableElementId", entityId, "deliverableElementId");
                }

                if (!string.IsNullOrWhiteSpace(c.ConfirmedAt) && !TryParseUtc(c.ConfirmedAt, out _))
                {
                    errors.Add(new ImportErrorDto($"{cPath}.confirmedAt", entityId, $"Invalid confirmedAt '{c.ConfirmedAt}' (expected ISO 8601 date-time)."));
                }
            }
        }
    }

    private static bool TryParseUtc(string? raw, out DateTime value) =>
        DateTime.TryParse(
            raw,
            System.Globalization.CultureInfo.InvariantCulture,
            System.Globalization.DateTimeStyles.AdjustToUniversal | System.Globalization.DateTimeStyles.AssumeUniversal,
            out value);

    private async Task ImportSynchronizationPointsAsync(
        Guid projectId,
        IReadOnlyList<ImportSynchronizationPoint> items,
        Func<Guid, Guid> mapId,
        DateTime now,
        CancellationToken ct)
    {
        var members = await new Governance.OwnershipService(_db).GetAssignableOwnersAsync(projectId, ct);
        var teamIds = await new ProjectAccessService(_db).GetParticipatingTeamIdsAsync(projectId, ct);
        var teams = await _db.Teams.AsNoTracking()
            .Where(t => teamIds.Contains(t.Id))
            .Select(t => new { t.Id, t.Name })
            .ToListAsync(ct);

        Guid? MatchMember(string? text)
        {
            if (string.IsNullOrWhiteSpace(text)) return null;
            var t = text.Trim();
            var matches = members
                .Where(m => string.Equals(m.DisplayName, t, StringComparison.OrdinalIgnoreCase) ||
                            string.Equals(m.Email, t, StringComparison.OrdinalIgnoreCase))
                .Select(m => m.UserId)
                .Distinct()
                .ToList();
            return matches.Count == 1 ? matches[0] : null;
        }

        Guid? MatchTeam(string? text)
        {
            if (string.IsNullOrWhiteSpace(text)) return null;
            var matches = teams.Where(x => string.Equals(x.Name, text.Trim(), StringComparison.OrdinalIgnoreCase)).ToList();
            return matches.Count == 1 ? matches[0].Id : null;
        }

        foreach (var sp in items)
        {
            SynchronizationPointService.TryParseTargetDate(sp.TargetDate, out var targetDate);
            var approverUserId = MatchMember(sp.Approver);
            var entity = new SynchronizationPoint
            {
                Id = sp.Id.HasValue && sp.Id.Value != Guid.Empty ? mapId(sp.Id.Value) : Guid.NewGuid(),
                ProjectId = projectId,
                ElementId = mapId(sp.ElementId),
                SourcePlateauElementId = mapId(sp.SourcePlateauElementId),
                TargetPlateauElementId = mapId(sp.TargetPlateauElementId),
                TargetDate = targetDate,
                ApproverUserId = approverUserId,
                ApproverName = approverUserId.HasValue ? string.Empty : (sp.Approver ?? string.Empty).Trim(),
                CreatedAt = now,
                UpdatedAt = now
            };

            var order = 0;
            foreach (var c in sp.Criteria)
            {
                var teamId = MatchTeam(c.Responsible);
                var userId = teamId.HasValue ? null : MatchMember(c.Responsible);
                DateTime? confirmedAt = null;
                if (c.IsFulfilled)
                {
                    confirmedAt = TryParseUtc(c.ConfirmedAt, out var parsed) ? parsed : now;
                }
                var confirmedBy = c.IsFulfilled ? (c.ConfirmedByDisplayName ?? string.Empty).Trim() : string.Empty;

                entity.Criteria.Add(new SynchronizationPointCriterion
                {
                    Id = c.Id.HasValue && c.Id.Value != Guid.Empty ? mapId(c.Id.Value) : Guid.NewGuid(),
                    ProjectId = projectId,
                    SynchronizationPointId = entity.Id,
                    Condition = c.Condition.Trim(),
                    ResponsibleTeamId = teamId,
                    ResponsibleUserId = userId,
                    ResponsibleName = teamId.HasValue || userId.HasValue ? string.Empty : (c.Responsible ?? string.Empty).Trim(),
                    DeliverableElementId = c.DeliverableElementId.HasValue ? mapId(c.DeliverableElementId.Value) : null,
                    AcceptanceNote = (c.AcceptanceNote ?? string.Empty).Trim(),
                    IsFulfilled = c.IsFulfilled,
                    ConfirmedAt = confirmedAt,
                    ConfirmedByUserId = c.IsFulfilled ? MatchMember(confirmedBy) : null,
                    ConfirmedByDisplayNameSnapshot = confirmedBy.Length > SynchronizationPointService.MaxNameLength
                        ? confirmedBy[..SynchronizationPointService.MaxNameLength]
                        : confirmedBy,
                    SortOrder = order++,
                    CreatedAt = now,
                    UpdatedAt = now
                });
            }

            _db.SynchronizationPoints.Add(entity);
        }

        await _db.SaveChangesAsync(ct);
    }

    private static void ValidateCapabilityPortfolio(
        ImportPayload payload,
        IReadOnlyDictionary<Guid, ImportElement> elementsById,
        List<ImportErrorDto> errors)
    {
        var assessments = payload.CapabilityPortfolio?.Assessments;
        if (assessments is null || assessments.Count == 0) return;

        var seenElements = new HashSet<Guid>();
        for (var i = 0; i < assessments.Count; i++)
        {
            var a = assessments[i];
            var entityId = a.ElementId.ToString("D");
            if (!seenElements.Add(a.ElementId))
            {
                errors.Add(new ImportErrorDto(
                    $"$.capabilityPortfolio.assessments[{i}].elementId",
                    entityId,
                    $"Duplicate capability assessment for elementId '{entityId}'."));
            }

            if (!elementsById.TryGetValue(a.ElementId, out var el))
            {
                errors.Add(new ImportErrorDto(
                    $"$.capabilityPortfolio.assessments[{i}].elementId",
                    entityId,
                    $"Referenced elementId '{entityId}' does not exist in elements."));
            }
            else if (!string.Equals(el.ElementType, ElementTypes.ArchiMateCapability, StringComparison.Ordinal))
            {
                errors.Add(new ImportErrorDto(
                    $"$.capabilityPortfolio.assessments[{i}].elementId",
                    entityId,
                    $"Element '{entityId}' has type '{el.ElementType}' (expected ArchiMate_Capability)."));
            }

            if (a.DomainRole is not null && !CapabilityDomainRoles.IsValid(a.DomainRole))
                errors.Add(new ImportErrorDto($"$.capabilityPortfolio.assessments[{i}].domainRole", entityId, $"Invalid domainRole '{a.DomainRole}'."));
            if (a.Differentiation is not null && !CapabilityDifferentiations.IsValid(a.Differentiation))
                errors.Add(new ImportErrorDto($"$.capabilityPortfolio.assessments[{i}].differentiation", entityId, $"Invalid differentiation '{a.Differentiation}'."));
            if (a.PaceLayer is not null && !CapabilityPaceLayers.IsValid(a.PaceLayer))
                errors.Add(new ImportErrorDto($"$.capabilityPortfolio.assessments[{i}].paceLayer", entityId, $"Invalid paceLayer '{a.PaceLayer}'."));
            if (a.SourcingStrategy is not null && !CapabilitySourcingStrategies.IsValid(a.SourcingStrategy))
                errors.Add(new ImportErrorDto($"$.capabilityPortfolio.assessments[{i}].sourcingStrategy", entityId, $"Invalid sourcingStrategy '{a.SourcingStrategy}'."));

            if (a.PlateauDecisions is not null)
            {
                var seenPlateaus = new HashSet<Guid>();
                for (var j = 0; j < a.PlateauDecisions.Count; j++)
                {
                    var pd = a.PlateauDecisions[j];
                    if (!seenPlateaus.Add(pd.PlateauElementId))
                    {
                        errors.Add(new ImportErrorDto(
                            $"$.capabilityPortfolio.assessments[{i}].plateauDecisions[{j}].plateauElementId",
                            entityId,
                            $"Duplicate decision for plateauElementId '{pd.PlateauElementId:D}'."));
                    }

                    if (!elementsById.TryGetValue(pd.PlateauElementId, out var plateauEl))
                    {
                        errors.Add(new ImportErrorDto(
                            $"$.capabilityPortfolio.assessments[{i}].plateauDecisions[{j}].plateauElementId",
                            entityId,
                            $"Referenced plateauElementId '{pd.PlateauElementId:D}' does not exist in elements."));
                    }
                    else if (!string.Equals(plateauEl.ElementType, ElementTypes.ArchiMatePlateau, StringComparison.Ordinal))
                    {
                        errors.Add(new ImportErrorDto(
                            $"$.capabilityPortfolio.assessments[{i}].plateauDecisions[{j}].plateauElementId",
                            entityId,
                            $"Element '{pd.PlateauElementId:D}' has type '{plateauEl.ElementType}' (expected ArchiMate_Plateau)."));
                    }

                    if (!CapabilityPlateauDecisions.IsValid(pd.Decision))
                    {
                        errors.Add(new ImportErrorDto(
                            $"$.capabilityPortfolio.assessments[{i}].plateauDecisions[{j}].decision",
                            entityId,
                            $"Invalid capability decision '{pd.Decision}'."));
                    }
                }
            }
        }
    }

    private async Task ImportCapabilityPortfolioAsync(
        Guid projectId,
        ImportCapabilityPortfolio portfolio,
        Func<Guid, Guid> mapId,
        DateTime now,
        CancellationToken ct)
    {
        foreach (var a in portfolio.Assessments)
        {
            var mappedElId = mapId(a.ElementId);
            DateTime? assessedAt = TryParseUtc(a.LastAssessedAt, out var parsed) ? parsed : null;

            _db.CapabilityAssessments.Add(new CapabilityAssessment
            {
                Id = Guid.NewGuid(),
                ProjectId = projectId,
                ElementId = mappedElId,
                DomainRole = a.DomainRole,
                Differentiation = a.Differentiation,
                PaceLayer = a.PaceLayer,
                SourcingStrategy = a.SourcingStrategy,
                StrategicImportance = a.StrategicImportance,
                ProcessMaturity = a.ProcessMaturity,
                TargetProcessMaturity = a.TargetProcessMaturity,
                DataQualityMaturity = a.DataQualityMaturity,
                TargetDataQualityMaturity = a.TargetDataQualityMaturity,
                SkillsPeopleMaturity = a.SkillsPeopleMaturity,
                TargetSkillsPeopleMaturity = a.TargetSkillsPeopleMaturity,
                AutomationMaturity = a.AutomationMaturity,
                TargetAutomationMaturity = a.TargetAutomationMaturity,
                MeasurabilityMaturity = a.MeasurabilityMaturity,
                TargetMeasurabilityMaturity = a.TargetMeasurabilityMaturity,
                TechnologyMaturityOverride = a.TechnologyMaturityOverride,
                TargetTechnologyMaturity = a.TargetTechnologyMaturity,
                LastAssessedAt = assessedAt,
                UpdatedAt = now
            });

            if (a.PlateauDecisions is { Count: > 0 })
            {
                foreach (var pd in a.PlateauDecisions)
                {
                    _db.CapabilityPlateauDecisions.Add(new CapabilityPlateauDecision
                    {
                        Id = Guid.NewGuid(),
                        ProjectId = projectId,
                        ElementId = mappedElId,
                        PlateauElementId = mapId(pd.PlateauElementId),
                        Decision = pd.Decision,
                        Rationale = (pd.Rationale ?? string.Empty).Trim(),
                        UpdatedAt = now
                    });
                }
            }
        }

        await _db.SaveChangesAsync(ct);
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

    private static List<ImportViewNode> OrderViewNodesTopologically(List<ImportViewNode> nodes)
    {
        var remaining = new Queue<ImportViewNode>(nodes);
        var inserted = new HashSet<Guid>();
        var ordered = new List<ImportViewNode>(nodes.Count);

        var maxIterations = nodes.Count * nodes.Count + nodes.Count + 1;
        var iterations = 0;

        while (remaining.Count > 0 && iterations++ < maxIterations)
        {
            var node = remaining.Dequeue();
            if (!node.ParentNodeId.HasValue || inserted.Contains(node.ParentNodeId.Value))
            {
                ordered.Add(node);
                inserted.Add(node.Id);
            }
            else
            {
                remaining.Enqueue(node);
            }
        }

        while (remaining.Count > 0)
        {
            ordered.Add(remaining.Dequeue());
        }

        return ordered;
    }

    private static List<ImportErrorDto> ExtractSchemaErrors(EvaluationResults evaluation, JsonNode rootNode)
    {
        var result = new List<ImportErrorDto>();
        var seen = new HashSet<(string Path, string Message)>();

        void Collect(EvaluationResults node)
        {
            if (node.Errors is { Count: > 0 })
            {
                var jsonPath = PointerToJsonPath(node.InstanceLocation);
                var entityId = TryFindNearestEntityId(rootNode, node.InstanceLocation);

                foreach (var (keyword, message) in node.Errors)
                {
                    var formattedMessage = string.IsNullOrWhiteSpace(keyword)
                        ? message
                        : $"{keyword}: {message}";

                    if (seen.Add((jsonPath, formattedMessage)))
                    {
                        result.Add(new ImportErrorDto(jsonPath, entityId, formattedMessage));
                    }
                }
            }

            if (node.Details is not null)
            {
                foreach (var child in node.Details)
                {
                    Collect(child);
                }
            }
        }

        Collect(evaluation);

        if (result.Count == 0)
        {
            result.Add(new ImportErrorDto("$", null, "JSON document does not conform to ea-model-v1.schema.json."));
        }

        return result;
    }

    private static string PointerToJsonPath(JsonPointer pointer)
    {
        if (pointer.Count == 0)
        {
            return "$";
        }

        var sb = new StringBuilder("$");
        foreach (var text in pointer)
        {
            if (text.Length > 0 && text.All(char.IsDigit))
            {
                sb.Append('[').Append(text).Append(']');
            }
            else
            {
                sb.Append('.').Append(text);
            }
        }

        return sb.ToString();
    }

    private static string? TryFindNearestEntityId(JsonNode rootNode, JsonPointer pointer)
    {
        // Collect nodes along the pointer path and walk backwards to the nearest object with an "id" string property
        var pathNodes = new List<JsonNode>(pointer.Count);
        JsonNode? current = rootNode;

        foreach (var segment in pointer)
        {
            if (current is JsonObject obj && obj.TryGetPropertyValue(segment, out var nextObjNode) && nextObjNode is not null)
            {
                current = nextObjNode;
                pathNodes.Add(current);
            }
            else if (current is JsonArray arr && int.TryParse(segment, out var idx) && idx >= 0 && idx < arr.Count && arr[idx] is not null)
            {
                current = arr[idx]!;
                pathNodes.Add(current);
            }
            else
            {
                break;
            }
        }

        for (var i = pathNodes.Count - 1; i >= 0; i--)
        {
            if (pathNodes[i] is JsonObject obj &&
                obj.TryGetPropertyValue("id", out var idNode) &&
                idNode is JsonValue idVal &&
                idVal.TryGetValue<string>(out var idStr))
            {
                return idStr;
            }
        }

        return null;
    }

    private static JsonSchema LoadSchema()
    {
        var candidatePaths = new List<string>
        {
            Path.Combine(AppContext.BaseDirectory, "schemas", "ea-model-v1.schema.json"),
            Path.Combine(Directory.GetCurrentDirectory(), "schemas", "ea-model-v1.schema.json")
        };

        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            candidatePaths.Add(Path.Combine(dir.FullName, "schemas", "ea-model-v1.schema.json"));
            dir = dir.Parent;
        }

        foreach (var path in candidatePaths.Distinct(StringComparer.Ordinal))
        {
            if (File.Exists(path))
            {
                var text = File.ReadAllText(path);
                return JsonSchema.FromText(text);
            }
        }

        throw new FileNotFoundException(
            "Could not locate schemas/ea-model-v1.schema.json in application base directory or parent directories.");
    }
}

internal static class ModelImportElementExtensions
{
    /// <summary>Applies the (already validated) data-governance block to a freshly imported Business/Data Object.</summary>
    public static ModelElement WithImportedDataGovernance(this ModelElement element, ImportElement source)
    {
        var dg = source.DataGovernance;
        if (dg is null || !DataGovernanceElementTypes.IsSupported(source.ElementType))
        {
            return element;
        }

        static string? T(string? v) => string.IsNullOrWhiteSpace(v) ? null : v.Trim();

        element.DataGranularity = T(dg.Granularity);
        element.DataClassification = T(dg.Classification);
        element.DataContainsPersonalData = dg.ContainsPersonalData;
        element.DataIsSensitive = dg.IsSensitive;
        element.DataSensitiveCategory = T(dg.SensitiveCategory);
        element.DataLegalBasis = T(dg.LegalBasis);
        element.DataRetentionMonths = dg.RetentionMonths;
        element.DataRetentionTrigger = T(dg.RetentionTrigger);
        element.DataDeletionMechanism = T(dg.DeletionMechanism);
        element.DataResidency = T(dg.Residency);
        element.DataConfidentiality = T(dg.Confidentiality);
        element.DataIntegrity = T(dg.Integrity);
        element.DataAvailability = T(dg.Availability);
        return element;
    }
}
