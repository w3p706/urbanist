using System.Globalization;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using EaTool.Api.Contracts;
using EaTool.Api.Data;
using EaTool.Api.Domain;
using EaTool.Api.Services.Portfolio;
using Microsoft.EntityFrameworkCore;

namespace EaTool.Api.Services;

public sealed record ModelExportResult(
    string FileName,
    byte[] JsonBytes,
    ImportPayload Payload);

public sealed class ModelExportService
{
    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    private readonly EaToolDbContext _db;
    private readonly TimeProvider _timeProvider;

    public ModelExportService(EaToolDbContext db, TimeProvider timeProvider)
    {
        _db = db;
        _timeProvider = timeProvider;
    }

    public async Task<ModelExportResult?> ExportAsync(Guid projectId, CancellationToken ct = default)
    {
        var project = await _db.Projects
            .AsNoTracking()
            .SingleOrDefaultAsync(p => p.Id == projectId, ct);

        if (project is null)
        {
            return null;
        }

        var modelRoots = await _db.ModelRoots
            .AsNoTracking()
            .Where(mr => mr.ProjectId == projectId)
            .OrderBy(mr => mr.SortOrder)
            .ThenBy(mr => mr.Name)
            .ThenBy(mr => mr.Id)
            .ToListAsync(ct);

        var packages = await _db.Packages
            .AsNoTracking()
            .Where(p => p.ProjectId == projectId)
            .OrderBy(p => p.SortOrder)
            .ThenBy(p => p.Name)
            .ThenBy(p => p.Id)
            .ToListAsync(ct);

        var elements = await _db.ModelElements
            .AsNoTracking()
            .Include(e => e.Tags)
            .Include(e => e.OwnerUser)
            .Where(e => e.ProjectId == projectId)
            .OrderBy(e => e.SortOrder)
            .ThenBy(e => e.Title)
            .ThenBy(e => e.Id)
            .ToListAsync(ct);

        var relationships = await _db.ModelRelationships
            .AsNoTracking()
            .Where(r => r.ProjectId == projectId)
            .OrderBy(r => r.Id)
            .ToListAsync(ct);

        var views = await _db.DiagramViews
            .AsNoTracking()
            .AsSplitQuery()
            .Include(v => v.Nodes)
            .Include(v => v.Edges)
            .Where(v => v.ProjectId == projectId)
            .OrderBy(v => v.SortOrder)
            .ThenBy(v => v.Name)
            .ThenBy(v => v.Id)
            .ToListAsync(ct);

        var portfolioConfig = await _db.PortfolioConfigs
            .AsNoTracking()
            .SingleOrDefaultAsync(c => c.ProjectId == projectId, ct);

        var assessments = await _db.ApplicationAssessments
            .AsNoTracking()
            .Include(a => a.CriterionScores)
            .Where(a => a.ProjectId == projectId)
            .OrderBy(a => a.ElementId)
            .ToListAsync(ct);

        var plateauStatuses = await _db.ApplicationPlateauStatuses
            .AsNoTracking()
            .Where(s => s.ProjectId == projectId)
            .OrderBy(s => s.ElementId)
            .ThenBy(s => s.PlateauElementId)
            .ToListAsync(ct);

        var appExceptions = await _db.ApplicationExceptions
            .AsNoTracking()
            .Where(ex => ex.ProjectId == projectId)
            .OrderBy(ex => ex.ElementId)
            .ThenBy(ex => ex.CreatedAt)
            .ThenBy(ex => ex.Id)
            .ToListAsync(ct);

        var appSuccessions = await _db.ApplicationSuccessions
            .AsNoTracking()
            .Where(sx => sx.ProjectId == projectId)
            .OrderBy(sx => sx.PredecessorElementId)
            .ThenBy(sx => sx.CreatedAt)
            .ThenBy(sx => sx.Id)
            .ToListAsync(ct);

        ImportApplicationPortfolio? portfolioExport = null;
        if (portfolioConfig is not null || assessments.Count > 0 || plateauStatuses.Count > 0 || appExceptions.Count > 0 || appSuccessions.Count > 0)
        {
            var effectiveConfig = portfolioConfig ?? PortfolioService.CreateDefaultConfig(projectId, _timeProvider.GetUtcNow().UtcDateTime);
            var portfolioCriteria = await _db.PortfolioCriteria
                .AsNoTracking()
                .Where(c => c.ProjectId == projectId)
                .OrderBy(c => c.Dimension)
                .ThenBy(c => c.SortOrder)
                .ThenBy(c => c.Name)
                .ThenBy(c => c.Id)
                .ToListAsync(ct);

            var validAppIds = elements
                .Where(e => string.Equals(e.ElementType, ElementTypes.ArchiMateApplicationComponent, StringComparison.Ordinal))
                .Select(e => e.Id)
                .ToHashSet();

            var validPlateauIds = elements
                .Where(e => string.Equals(e.ElementType, ElementTypes.ArchiMatePlateau, StringComparison.Ordinal))
                .Select(e => e.Id)
                .ToHashSet();

            var validExceptionLinkIds = elements
                .Where(e => ExceptionLinkElementTypes.IsAllowed(e.ElementType))
                .Select(e => e.Id)
                .ToHashSet();

            var validCriterionIds = portfolioCriteria.Select(c => c.Id).ToHashSet();

            var assessmentsByAppId = assessments
                .Where(a => validAppIds.Contains(a.ElementId))
                .ToDictionary(a => a.ElementId);

            var plateauStatusesByAppId = plateauStatuses
                .Where(s => validAppIds.Contains(s.ElementId) && validPlateauIds.Contains(s.PlateauElementId))
                .GroupBy(s => s.ElementId)
                .ToDictionary(g => g.Key, g => g.ToList());

            var exceptionsByAppId = appExceptions
                .Where(ex => validAppIds.Contains(ex.ElementId))
                .GroupBy(ex => ex.ElementId)
                .ToDictionary(g => g.Key, g => g.ToList());

            var successionsByAppId = appSuccessions
                .Where(sx => validAppIds.Contains(sx.PredecessorElementId) && validAppIds.Contains(sx.SuccessorElementId))
                .GroupBy(sx => sx.PredecessorElementId)
                .ToDictionary(g => g.Key, g => g.ToList());

            var exportedAppIds = assessmentsByAppId.Keys
                .Union(plateauStatusesByAppId.Keys)
                .Union(exceptionsByAppId.Keys)
                .Union(successionsByAppId.Keys)
                .OrderBy(id => id)
                .ToList();

            var activePlateauId = effectiveConfig.ActivePlateauElementId.HasValue &&
                                  validPlateauIds.Contains(effectiveConfig.ActivePlateauElementId.Value)
                ? effectiveConfig.ActivePlateauElementId
                : null;

            portfolioExport = new ImportApplicationPortfolio
            {
                Config = new ImportPortfolioConfig
                {
                    BusinessThreshold = effectiveConfig.BusinessThreshold,
                    TechnicalThreshold = effectiveConfig.TechnicalThreshold,
                    Invest = new PortfolioCategoryStyleDto(effectiveConfig.InvestLabel, effectiveConfig.InvestBgColor, effectiveConfig.InvestPointColor),
                    Migrate = new PortfolioCategoryStyleDto(effectiveConfig.MigrateLabel, effectiveConfig.MigrateBgColor, effectiveConfig.MigratePointColor),
                    Sustain = new PortfolioCategoryStyleDto(effectiveConfig.SustainLabel, effectiveConfig.SustainBgColor, effectiveConfig.SustainPointColor),
                    Retire = new PortfolioCategoryStyleDto(effectiveConfig.RetireLabel, effectiveConfig.RetireBgColor, effectiveConfig.RetirePointColor),
                    DefaultSizeProperty = effectiveConfig.DefaultSizeProperty,
                    DefaultColorProperty = effectiveConfig.DefaultColorProperty,
                    VisibleProperties = PortfolioService.DeserializeVisibleProperties(effectiveConfig.VisiblePropertiesJson).ToList(),
                    CurrencyCode = effectiveConfig.CurrencyCode,
                    ReviewIntervalMonths = effectiveConfig.ReviewIntervalMonths,
                    ActivePlateauElementId = activePlateauId,
                    Criteria = portfolioCriteria.Select(c => new ImportPortfolioCriterion
                    {
                        Id = c.Id,
                        Dimension = c.Dimension,
                        Name = c.Name,
                        Description = c.Description ?? string.Empty,
                        Weight = c.Weight,
                        SortOrder = c.SortOrder
                    }).ToList()
                },
                Assessments = exportedAppIds
                    .Select(appId =>
                    {
                        assessmentsByAppId.TryGetValue(appId, out var a);
                        plateauStatusesByAppId.TryGetValue(appId, out var appPlateaus);
                        exceptionsByAppId.TryGetValue(appId, out var exList);
                        successionsByAppId.TryGetValue(appId, out var succList);

                        return new ImportPortfolioAssessment
                        {
                            ElementId = appId,
                            Scores = a is null
                                ? new List<ImportPortfolioCriterionScore>()
                                : a.CriterionScores
                                    .Where(s => validCriterionIds.Contains(s.CriterionId))
                                    .OrderBy(s => s.CriterionId)
                                    .Select(s => new ImportPortfolioCriterionScore
                                    {
                                        CriterionId = s.CriterionId,
                                        Score = s.Score
                                    })
                                    .ToList(),
                            ManualRecommendation = string.IsNullOrWhiteSpace(a?.ManualRecommendation) ? null : a!.ManualRecommendation,
                            ManualJustification = string.IsNullOrWhiteSpace(a?.ManualRecommendation) ? string.Empty : (a!.ManualJustification ?? string.Empty),
                            AnnualOperatingCost = a?.AnnualOperatingCost,
                            BusinessCriticality = string.IsNullOrWhiteSpace(a?.BusinessCriticality) ? null : a!.BusinessCriticality,
                            LifecycleStatus = string.IsNullOrWhiteSpace(a?.LifecycleStatus) ? null : a!.LifecycleStatus,
                            OrganizationalUnit = a?.OrganizationalUnit ?? string.Empty,
                            ApplicationCategory = a?.ApplicationCategory ?? string.Empty,
                            Owner = elements.FirstOrDefault(e => e.Id == appId)?.OwnerUser?.DisplayName ?? a?.Owner ?? string.Empty,
                            EndOfLifeDate = FormatIsoDate(a?.EndOfLifeDate),
                            ActualIntroductionDate = FormatIsoDate(a?.ActualIntroductionDate),
                            ActualRetirementDate = FormatIsoDate(a?.ActualRetirementDate),
                            PlannedIntroductionStartDate = FormatIsoDate(a?.PlannedIntroductionStartDate),
                            PlannedGoLiveDate = FormatIsoDate(a?.PlannedGoLiveDate),
                            PlannedPhaseOutStartDate = FormatIsoDate(a?.PlannedPhaseOutStartDate),
                            PlannedRetirementDate = FormatIsoDate(a?.PlannedRetirementDate),
                            RetiredWithoutSuccessor = a?.RetiredWithoutSuccessor ?? false,
                            LastAssessedAt = a?.LastAssessedAt.HasValue == true
                                ? DateTime.SpecifyKind(a.LastAssessedAt.Value, DateTimeKind.Utc)
                                    .ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture)
                                : null,
                            PlateauStatuses = appPlateaus is { Count: > 0 }
                                ? appPlateaus.Select(p => new ImportPortfolioPlateauStatus
                                {
                                    PlateauElementId = p.PlateauElementId,
                                    TargetStatus = p.TargetStatus
                                }).ToList()
                                : null,
                            Exceptions = exList is { Count: > 0 }
                                ? exList.Select(ex => new ImportPortfolioException
                                {
                                    Id = ex.Id,
                                    Title = ex.Title,
                                    Rationale = ex.Rationale,
                                    ExpiresAt = FormatIsoDate(ex.ExpiresAt),
                                    LinkedElementId = ex.LinkedElementId.HasValue && validExceptionLinkIds.Contains(ex.LinkedElementId.Value)
                                        ? ex.LinkedElementId
                                        : null,
                                    ClosedAt = FormatIsoDate(ex.ClosedAt)
                                }).ToList()
                                : null,
                            Successors = succList is { Count: > 0 }
                                ? succList.Select(sx => new ImportPortfolioSuccession
                                {
                                    Id = sx.Id,
                                    SuccessorElementId = sx.SuccessorElementId,
                                    Scope = sx.Scope
                                }).ToList()
                                : null
                        };
                    })
                    .ToList()
            };
        }

        var exportedElementIds = elements.Select(e => e.Id).ToHashSet();

        var capAssessments = await _db.CapabilityAssessments
            .AsNoTracking()
            .Where(a => a.ProjectId == projectId)
            .OrderBy(a => a.ElementId)
            .ToListAsync(ct);

        var capDecisions = await _db.CapabilityPlateauDecisions
            .AsNoTracking()
            .Where(d => d.ProjectId == projectId)
            .OrderBy(d => d.ElementId)
            .ThenBy(d => d.PlateauElementId)
            .ToListAsync(ct);

        var validCapIds = elements
            .Where(e => string.Equals(e.ElementType, ElementTypes.ArchiMateCapability, StringComparison.Ordinal))
            .Select(e => e.Id)
            .ToHashSet();

        var validPlateauIdsForCaps = elements
            .Where(e => string.Equals(e.ElementType, ElementTypes.ArchiMatePlateau, StringComparison.Ordinal))
            .Select(e => e.Id)
            .ToHashSet();

        var capAssessmentsById = capAssessments.Where(a => validCapIds.Contains(a.ElementId)).ToDictionary(a => a.ElementId);
        var capDecisionsById = capDecisions
            .Where(d => validCapIds.Contains(d.ElementId) && validPlateauIdsForCaps.Contains(d.PlateauElementId))
            .GroupBy(d => d.ElementId)
            .ToDictionary(g => g.Key, g => g.ToList());
        var exportedCapIds = capAssessmentsById.Keys.Union(capDecisionsById.Keys).OrderBy(id => id).ToList();

        ImportCapabilityPortfolio? capabilityPortfolioExport = null;
        if (exportedCapIds.Count > 0)
        {
            capabilityPortfolioExport = new ImportCapabilityPortfolio
            {
                Assessments = exportedCapIds.Select(capId =>
                {
                    capAssessmentsById.TryGetValue(capId, out var ca);
                    capDecisionsById.TryGetValue(capId, out var cdList);
                    return new ImportCapabilityAssessment
                    {
                        ElementId = capId,
                        DomainRole = string.IsNullOrWhiteSpace(ca?.DomainRole) ? null : ca!.DomainRole,
                        Differentiation = string.IsNullOrWhiteSpace(ca?.Differentiation) ? null : ca!.Differentiation,
                        PaceLayer = string.IsNullOrWhiteSpace(ca?.PaceLayer) ? null : ca!.PaceLayer,
                        SourcingStrategy = string.IsNullOrWhiteSpace(ca?.SourcingStrategy) ? null : ca!.SourcingStrategy,
                        StrategicImportance = ca?.StrategicImportance,
                        ProcessMaturity = ca?.ProcessMaturity,
                        TargetProcessMaturity = ca?.TargetProcessMaturity,
                        DataQualityMaturity = ca?.DataQualityMaturity,
                        TargetDataQualityMaturity = ca?.TargetDataQualityMaturity,
                        SkillsPeopleMaturity = ca?.SkillsPeopleMaturity,
                        TargetSkillsPeopleMaturity = ca?.TargetSkillsPeopleMaturity,
                        AutomationMaturity = ca?.AutomationMaturity,
                        TargetAutomationMaturity = ca?.TargetAutomationMaturity,
                        MeasurabilityMaturity = ca?.MeasurabilityMaturity,
                        TargetMeasurabilityMaturity = ca?.TargetMeasurabilityMaturity,
                        TechnologyMaturityOverride = ca?.TechnologyMaturityOverride,
                        TargetTechnologyMaturity = ca?.TargetTechnologyMaturity,
                        LastAssessedAt = ca?.LastAssessedAt.HasValue == true
                            ? DateTime.SpecifyKind(ca.LastAssessedAt.Value, DateTimeKind.Utc).ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture)
                            : null,
                        PlateauDecisions = cdList is { Count: > 0 }
                            ? cdList.Select(d => new ImportCapabilityPlateauDecision
                            {
                                PlateauElementId = d.PlateauElementId,
                                Decision = d.Decision,
                                Rationale = d.Rationale
                            }).ToList()
                            : null
                    };
                }).ToList()
            };
        }

        var syncPoints = await _db.SynchronizationPoints
            .AsNoTracking()
            .AsSplitQuery()
            .Include(s => s.ApproverUser)
            .Include(s => s.Criteria).ThenInclude(c => c.ResponsibleTeam)
            .Include(s => s.Criteria).ThenInclude(c => c.ResponsibleUser)
            .Include(s => s.Criteria).ThenInclude(c => c.ConfirmedByUser)
            .Where(s => s.ProjectId == projectId)
            .OrderBy(s => s.CreatedAt)
            .ThenBy(s => s.Id)
            .ToListAsync(ct);

        var syncPointExport = syncPoints
            .Where(s => exportedElementIds.Contains(s.ElementId) &&
                        exportedElementIds.Contains(s.SourcePlateauElementId) &&
                        exportedElementIds.Contains(s.TargetPlateauElementId))
            .Select(s => new ImportSynchronizationPoint
            {
                Id = s.Id,
                ElementId = s.ElementId,
                SourcePlateauElementId = s.SourcePlateauElementId,
                TargetPlateauElementId = s.TargetPlateauElementId,
                TargetDate = FormatIsoDate(s.TargetDate),
                Approver = s.ApproverUser?.DisplayName ?? (string.IsNullOrWhiteSpace(s.ApproverName) ? null : s.ApproverName),
                Criteria = s.Criteria
                    .OrderBy(c => c.SortOrder)
                    .ThenBy(c => c.CreatedAt)
                    .Select(c => new ImportSynchronizationPointCriterion
                    {
                        Id = c.Id,
                        Condition = c.Condition,
                        Responsible = c.ResponsibleTeam?.Name
                                      ?? c.ResponsibleUser?.DisplayName
                                      ?? (string.IsNullOrWhiteSpace(c.ResponsibleName) ? null : c.ResponsibleName),
                        DeliverableElementId = c.DeliverableElementId.HasValue && exportedElementIds.Contains(c.DeliverableElementId.Value)
                            ? c.DeliverableElementId
                            : null,
                        AcceptanceNote = c.AcceptanceNote,
                        IsFulfilled = c.IsFulfilled,
                        ConfirmedAt = c.IsFulfilled && c.ConfirmedAt.HasValue
                            ? DateTime.SpecifyKind(c.ConfirmedAt.Value, DateTimeKind.Utc).ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture)
                            : null,
                        ConfirmedByDisplayName = c.IsFulfilled
                            ? c.ConfirmedByUser?.DisplayName ?? (string.IsNullOrWhiteSpace(c.ConfirmedByDisplayNameSnapshot) ? null : c.ConfirmedByDisplayNameSnapshot)
                            : null
                    })
                    .ToList()
            })
            .ToList();

        var orderedPackages = OrderPackagesTopologically(packages);

        var metadataDescription = string.IsNullOrWhiteSpace(project.Description)
            ? project.Name
            : $"{project.Name} – {project.Description}";

        var payload = new ImportPayload
        {
            SchemaVersion = "1.0",
            Metadata = new ImportMetadata
            {
                SourceSystem = "Urbanist",
                ExportedAt = _timeProvider.GetUtcNow().UtcDateTime.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture),
                Description = metadataDescription
            },
            ModelRoots = modelRoots.Select(mr => new ImportModelRoot
            {
                Id = mr.Id,
                Name = mr.Name,
                Notation = mr.Notation,
                SortOrder = mr.SortOrder
            }).ToList(),
            Packages = orderedPackages.Select(pkg => new ImportPackage
            {
                Id = pkg.Id,
                ModelRootId = pkg.ModelRootId,
                ParentPackageId = pkg.ParentPackageId,
                Name = pkg.Name,
                Description = pkg.Description ?? string.Empty,
                SortOrder = pkg.SortOrder
            }).ToList(),
            Elements = elements.Select(MapElement).ToList(),
            Relationships = relationships.Select(MapRelationship).ToList(),
            Views = views.Select(MapView).ToList(),
            ApplicationPortfolio = portfolioExport,
            CapabilityPortfolio = capabilityPortfolioExport,
            SynchronizationPoints = syncPointExport.Count > 0 ? syncPointExport : null
        };

        var json = JsonSerializer.Serialize(payload, SerializerOptions);
        var bytes = Encoding.UTF8.GetBytes(json);
        var fileName = $"{SanitizeFileName(project.Name)}.v1.json";

        return new ModelExportResult(fileName, bytes, payload);
    }

    private static ImportElement MapElement(ModelElement el)
    {
        var attributes = DtoMapper.DeserializeStringList(el.AttributesJson);
        var operations = DtoMapper.DeserializeStringList(el.OperationsJson);

        return new ImportElement
        {
            Id = el.Id,
            PackageId = el.PackageId,
            ElementType = el.ElementType,
            Title = el.Title,
            Alias = el.Alias ?? string.Empty,
            Description = el.Description ?? string.Empty,
            Notes = el.Notes ?? string.Empty,
            Tags = el.Tags
                .Where(t => !string.IsNullOrWhiteSpace(t.Key))
                .OrderBy(t => t.SortOrder)
                .ThenBy(t => t.Key, StringComparer.Ordinal)
                .Select(t => new ElementTagDto(t.Key, t.Value ?? string.Empty))
                .ToList(),
            Stereotype = string.IsNullOrWhiteSpace(el.Stereotype) ? null : el.Stereotype,
            Attributes = attributes.Count > 0 ? attributes.ToList() : null,
            Operations = operations.Count > 0 ? operations.ToList() : null,
            BpmnEventDefinition = string.IsNullOrWhiteSpace(el.BpmnEventDefinition) ? null : el.BpmnEventDefinition,
            BpmnIsInterrupting = el.BpmnIsInterrupting,
            BpmnLoopCharacteristic = string.IsNullOrWhiteSpace(el.BpmnLoopCharacteristic) ? null : el.BpmnLoopCharacteristic,
            BpmnIsForCompensation = el.BpmnIsForCompensation,
            BpmnIsAdHoc = el.BpmnIsAdHoc,
            BpmnIsExpanded = el.BpmnIsExpanded,
            BpmnIsCollection = el.BpmnIsCollection,
            BpmnDataState = string.IsNullOrWhiteSpace(el.BpmnDataState) ? null : el.BpmnDataState,
            VendorSupportEndDate = TechnologyElementTypes.IsSupported(el.ElementType) ? FormatIsoDate(el.VendorSupportEndDate) : null,
            TechnologyAnnualCost = TechnologyElementTypes.IsSupported(el.ElementType) ? el.TechnologyAnnualCost : null,
            TechnologyStandardStatus = TechnologyElementTypes.IsSupported(el.ElementType) && !string.IsNullOrWhiteSpace(el.TechnologyStandardStatus)
                ? el.TechnologyStandardStatus
                : null,
            LastReviewedAt = FormatIsoDate(el.LastReviewedAt),
            DataGovernance = DataGovernanceElementTypes.IsSupported(el.ElementType) ? MapDataGovernance(el) : null
        };
    }

    private static ImportDataGovernance? MapDataGovernance(ModelElement el)
    {
        var dg = new ImportDataGovernance
        {
            Granularity = el.DataGranularity,
            Classification = el.DataClassification,
            ContainsPersonalData = el.DataContainsPersonalData,
            IsSensitive = el.DataIsSensitive,
            SensitiveCategory = el.DataSensitiveCategory,
            LegalBasis = el.DataLegalBasis,
            RetentionMonths = el.DataRetentionMonths,
            RetentionTrigger = el.DataRetentionTrigger,
            DeletionMechanism = el.DataDeletionMechanism,
            Residency = el.DataResidency,
            Confidentiality = el.DataConfidentiality,
            Integrity = el.DataIntegrity,
            Availability = el.DataAvailability,
            SystemOfRecordElementId = el.DataSystemOfRecordElementId
        };

        var isEmpty = dg.Granularity is null && dg.Classification is null && dg.ContainsPersonalData is null &&
                      dg.IsSensitive is null && dg.SensitiveCategory is null && dg.LegalBasis is null &&
                      dg.RetentionMonths is null && dg.RetentionTrigger is null && dg.DeletionMechanism is null &&
                      dg.Residency is null && dg.Confidentiality is null && dg.Integrity is null &&
                      dg.Availability is null && dg.SystemOfRecordElementId is null;
        return isEmpty ? null : dg;
    }

    private static string? FormatIsoDate(DateOnly? date) =>
        date.HasValue ? date.Value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) : null;

    private static ImportRelationship MapRelationship(ModelRelationship r) =>
        new()
        {
            Id = r.Id,
            SourceElementId = r.SourceElementId,
            TargetElementId = r.TargetElementId,
            RelationshipType = r.RelationshipType,
            Name = r.Name ?? string.Empty,
            Description = r.Description ?? string.Empty,
            AccessType = string.IsNullOrWhiteSpace(r.AccessType) ? null : r.AccessType,
            InfluenceModifier = string.IsNullOrWhiteSpace(r.InfluenceModifier) ? null : r.InfluenceModifier,
            IsDirected = r.IsDirected,
            SourceMultiplicity = string.IsNullOrWhiteSpace(r.SourceMultiplicity) ? null : r.SourceMultiplicity,
            TargetMultiplicity = string.IsNullOrWhiteSpace(r.TargetMultiplicity) ? null : r.TargetMultiplicity,
            SourceRole = string.IsNullOrWhiteSpace(r.SourceRole) ? null : r.SourceRole,
            TargetRole = string.IsNullOrWhiteSpace(r.TargetRole) ? null : r.TargetRole,
            Stereotype = string.IsNullOrWhiteSpace(r.Stereotype) ? null : r.Stereotype,
            IsDefaultFlow = r.IsDefaultFlow,
            ConditionExpression = string.IsNullOrWhiteSpace(r.ConditionExpression) ? null : r.ConditionExpression,
            CrudFlags = r.RelationshipType == RelationshipTypes.Access && !string.IsNullOrWhiteSpace(r.CrudFlags) ? r.CrudFlags : null,
            IsSystemOfRecord = r.RelationshipType == RelationshipTypes.Access && r.IsSystemOfRecord ? true : null
        };

    private static ImportView MapView(DiagramView view)
    {
        var orderedNodes = OrderViewNodesTopologically(view.Nodes.OrderBy(n => n.Id).ToList());
        var orderedEdges = view.Edges.OrderBy(e => e.Id).ToList();

        return new ImportView
        {
            Id = view.Id,
            PackageId = view.PackageId,
            Name = view.Name,
            ViewType = view.ViewType,
            Description = view.Description ?? string.Empty,
            Status = string.IsNullOrWhiteSpace(view.Status) ? ViewStatuses.Draft : view.Status,
            IsLocked = view.IsLocked ? true : null,
            Nodes = orderedNodes.Select(n => new ImportViewNode
            {
                Id = n.Id,
                ElementId = n.ElementId,
                ParentNodeId = n.ParentNodeId,
                X = double.IsFinite(n.X) ? n.X : 0,
                Y = double.IsFinite(n.Y) ? n.Y : 0,
                Width = double.IsFinite(n.Width) && n.Width > 0 ? n.Width : 180,
                Height = double.IsFinite(n.Height) && n.Height > 0 ? n.Height : 80
            }).ToList(),
            Edges = orderedEdges.Select(e =>
            {
                var waypoints = DtoMapper.DeserializeWaypoints(e.WaypointsJson);
                return new ImportViewEdge
                {
                    Id = e.Id,
                    RelationshipId = e.RelationshipId,
                    SourceNodeId = e.SourceNodeId,
                    TargetNodeId = e.TargetNodeId,
                    SourceHandle = string.IsNullOrWhiteSpace(e.SourceHandle) ? null : e.SourceHandle,
                    TargetHandle = string.IsNullOrWhiteSpace(e.TargetHandle) ? null : e.TargetHandle,
                    Waypoints = waypoints.Count > 0 ? waypoints.ToList() : null
                };
            }).ToList()
        };
    }

    private static List<Package> OrderPackagesTopologically(List<Package> packages)
    {
        var packageIds = packages.Select(p => p.Id).ToHashSet();
        var remaining = new Queue<Package>(packages);
        var inserted = new HashSet<Guid>();
        var ordered = new List<Package>(packages.Count);

        var maxIterations = packages.Count * packages.Count + packages.Count + 1;
        var iterations = 0;

        while (remaining.Count > 0 && iterations++ < maxIterations)
        {
            var pkg = remaining.Dequeue();
            if (!pkg.ParentPackageId.HasValue ||
                !packageIds.Contains(pkg.ParentPackageId.Value) ||
                inserted.Contains(pkg.ParentPackageId.Value))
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

    private static List<ViewNode> OrderViewNodesTopologically(List<ViewNode> nodes)
    {
        var nodeIds = nodes.Select(n => n.Id).ToHashSet();
        var remaining = new Queue<ViewNode>(nodes);
        var inserted = new HashSet<Guid>();
        var ordered = new List<ViewNode>(nodes.Count);

        var maxIterations = nodes.Count * nodes.Count + nodes.Count + 1;
        var iterations = 0;

        while (remaining.Count > 0 && iterations++ < maxIterations)
        {
            var node = remaining.Dequeue();
            if (!node.ParentNodeId.HasValue ||
                !nodeIds.Contains(node.ParentNodeId.Value) ||
                inserted.Contains(node.ParentNodeId.Value))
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

    internal static string SanitizeFileName(string name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return "ea-model";
        }

        var sb = new StringBuilder(name.Length);
        var prevDash = false;
        foreach (var ch in name.Trim())
        {
            if (char.IsLetterOrDigit(ch) || ch == '_' || ch == '.')
            {
                sb.Append(ch);
                prevDash = false;
            }
            else if (char.IsWhiteSpace(ch) || ch == '-')
            {
                if (!prevDash && sb.Length > 0)
                {
                    sb.Append('-');
                    prevDash = true;
                }
            }
            else
            {
                if (!prevDash && sb.Length > 0)
                {
                    sb.Append('-');
                    prevDash = true;
                }
            }
        }

        var result = sb.ToString().Trim('-', '.', '_');
        return string.IsNullOrWhiteSpace(result) ? "ea-model" : result;
    }
}
