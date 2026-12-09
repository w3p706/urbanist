using System.Text.Json;
using EaTool.Api.Contracts;
using EaTool.Api.Data;
using EaTool.Api.Domain;
using EaTool.Api.Services.Governance;
using Microsoft.EntityFrameworkCore;

namespace EaTool.Api.Services.Portfolio;

/// <summary>
/// Data portfolio (Portfolio › Daten): inventory of Business Objects / Data Objects with governance attributes,
/// CRUD matrix, conflicts and lineage. All derivation lives in <see cref="DataGovernanceCalculator"/>.
/// </summary>
public sealed class DataPortfolioService
{
    private static readonly JsonSerializerOptions SnapshotJsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = false
    };

    private readonly EaToolDbContext _db;
    private readonly ProjectAccessService _accessService;
    private readonly PortfolioService _portfolioService;
    private readonly EntityQualityService _qualityService;
    private readonly OwnershipService _ownership;
    private readonly CollaborationNotifier _notifier;
    private readonly TimeProvider _timeProvider;

    public DataPortfolioService(
        EaToolDbContext db,
        ProjectAccessService accessService,
        PortfolioService portfolioService,
        EntityQualityService qualityService,
        OwnershipService ownership,
        CollaborationNotifier notifier,
        TimeProvider timeProvider)
    {
        _db = db;
        _accessService = accessService;
        _portfolioService = portfolioService;
        _qualityService = qualityService;
        _ownership = ownership;
        _notifier = notifier;
        _timeProvider = timeProvider;
    }

    // ---------------------------------------------------------------------
    // Read
    // ---------------------------------------------------------------------

    public async Task<DataPortfolioDto> GetDataPortfolioAsync(
        Guid projectId,
        string? axis,
        ProjectAccessResult access,
        CancellationToken ct = default)
    {
        var context = await BuildContextAsync(projectId, access, ct);
        var effectiveAxis = DataPortfolioAxes.IsValid(axis) ? axis! : DataPortfolioAxes.Applications;
        var items = context.DataElements
            .Select(e => BuildItem(e, context))
            .OrderBy(i => i.Title, StringComparer.OrdinalIgnoreCase)
            .ToList();

        var applicationAxis = effectiveAxis == DataPortfolioAxes.Applications;
        var contributions = applicationAxis
            ? context.Analysis.ApplicationContributions
            : context.Analysis.ProcessContributions;
        var cells = DataGovernanceCalculator.BuildCells(contributions, context.Analysis.Objects, applicationAxis);

        var columnIds = cells.Select(c => c.ColumnId).ToHashSet();
        var columns = columnIds
            .Where(id => context.ElementsById.ContainsKey(id))
            .Select(id =>
            {
                var el = context.ElementsById[id];
                var risk = context.Risks.GetValueOrDefault(id);
                return new DataMatrixColumnDto(
                    el.Id,
                    el.Title,
                    el.ElementType,
                    context.PackagePaths.GetValueOrDefault(el.PackageId, string.Empty),
                    el.CatalogEntryId.HasValue,
                    applicationAxis && DataGovernanceCalculator.IsRetiring(risk, context.Today),
                    risk?.EffectiveRecommendation,
                    risk?.EndOfLifeDate);
            })
            .OrderBy(c => c.Title, StringComparer.OrdinalIgnoreCase)
            .ToList();

        var conflicts = new List<DataConflictDto>();
        foreach (var el in context.DataElements)
        {
            if (!context.Analysis.Objects.TryGetValue(el.Id, out var obj)) continue;
            foreach (var c in obj.Conflicts)
            {
                var app = c.ApplicationElementId.HasValue ? context.ElementsById.GetValueOrDefault(c.ApplicationElementId.Value) : null;
                conflicts.Add(new DataConflictDto(c.Code, el.Id, el.Title, app?.Id, app?.Title, c.Message));
            }
        }

        var summary = new DataPortfolioSummaryDto(
            TotalCount: items.Count,
            BusinessObjectCount: items.Count(i => i.ElementType == ElementTypes.ArchiMateBusinessObject),
            DataObjectCount: items.Count(i => i.ElementType == ElementTypes.ArchiMateDataObject),
            PersonalDataCount: items.Count(i => i.ContainsPersonalData == true),
            UnclassifiedCount: items.Count(i => string.IsNullOrWhiteSpace(i.Classification)),
            ConflictCount: items.Count(i => i.ConflictCodes.Count > 0),
            MissingDataCount: items.Count(i => i.MissingFields.Count > 0),
            WithoutSystemOfRecordCount: items.Count(i => i.MissingFields.Contains("SystemOfRecord")));

        return new DataPortfolioDto(effectiveAxis, items, columns, cells, conflicts, summary);
    }

    public async Task<DataObjectPortfolioItemDto?> GetItemAsync(
        Guid projectId,
        Guid elementId,
        ProjectAccessResult access,
        CancellationToken ct = default)
    {
        var context = await BuildContextAsync(projectId, access, ct);
        var element = context.DataElements.SingleOrDefault(e => e.Id == elementId);
        return element is null ? null : BuildItem(element, context);
    }

    // ---------------------------------------------------------------------
    // Write
    // ---------------------------------------------------------------------

    public async Task<PortfolioServiceResult<DataObjectPortfolioItemDto>> PatchDataGovernanceAsync(
        Guid projectId,
        Guid elementId,
        Guid userId,
        string userDisplayName,
        PatchDataGovernanceRequest request,
        ProjectAccessResult access,
        CancellationToken ct = default)
    {
        var element = await _db.ModelElements
            .Include(e => e.Tags)
            .Include(e => e.LastReviewedByUser)
            .Include(e => e.OwnerUser)
            .Include(e => e.DataStewardUser)
            .SingleOrDefaultAsync(e => e.Id == elementId && e.ProjectId == projectId, ct);

        if (element is null)
        {
            return PortfolioServiceResult<DataObjectPortfolioItemDto>.Fail(
                StatusCodes.Status404NotFound,
                "Datenobjekt wurde im Workspace nicht gefunden.");
        }

        if (!DataGovernanceElementTypes.IsSupported(element.ElementType))
        {
            return PortfolioServiceResult<DataObjectPortfolioItemDto>.Fail(
                StatusCodes.Status400BadRequest,
                "Datenangaben (Klassifikation, Compliance, führendes System) können nur auf Business Object und Data Object gepflegt werden.");
        }

        var isReference = element.CatalogEntryId.HasValue;
        var packageOwners = await _accessService.ResolveEffectivePackageOwnersAsync(projectId, ct);
        var packageOwner = packageOwners.GetValueOrDefault(element.PackageId);

        if (isReference)
        {
            if (request.HasFieldsBesidesSystemOfRecord)
            {
                return PortfolioServiceResult<DataObjectPortfolioItemDto>.Fail(
                    StatusCodes.Status403Forbidden,
                    "Katalogreferenzen werden zentral im Herausgeber-Workspace gepflegt. Lokal kann nur das führende System gesetzt werden.");
            }

            if (!access.CanEditPackageOwner(packageOwner))
            {
                return PortfolioServiceResult<DataObjectPortfolioItemDto>.Fail(
                    StatusCodes.Status403Forbidden,
                    "Keine Schreibberechtigung für das Abteilungs-Package dieses Datenobjekts.");
            }
        }
        else if (!await _accessService.CanEditEntityContentAsync(access, projectId, element.PackageId, element.OwnerUserId, ct))
        {
            return PortfolioServiceResult<DataObjectPortfolioItemDto>.Fail(
                StatusCodes.Status403Forbidden,
                "Keine Schreibberechtigung für das Abteilungs-Package dieses Datenobjekts.");
        }

        if (request.Justification is { Length: > 2000 })
        {
            return PortfolioServiceResult<DataObjectPortfolioItemDto>.Fail(
                StatusCodes.Status400BadRequest,
                "Die Begründung darf maximal 2000 Zeichen lang sein.");
        }

        // --- validation of every specified field -------------------------------
        string? error = null;

        string? ResolveEnum(bool specified, string? requested, string? current, Func<string?, bool> isValid, string label, IEnumerable<string> allowed)
        {
            if (!specified) return current;
            if (string.IsNullOrWhiteSpace(requested)) return null;
            var normalized = requested.Trim();
            if (!isValid(normalized))
            {
                error ??= $"Ungültiger Wert '{normalized}' für {label}. Erlaubt: {string.Join(", ", allowed)}.";
                return current;
            }

            return normalized;
        }

        var nextGranularity = ResolveEnum(request.GranularitySpecified, request.Granularity, element.DataGranularity,
            DataGranularities.IsValid, "Granularität", DataGranularities.Allowed);
        var nextClassification = ResolveEnum(request.ClassificationSpecified, request.Classification, element.DataClassification,
            DataClassifications.IsValid, "Klassifikation", DataClassifications.Allowed);
        var nextLegalBasis = ResolveEnum(request.LegalBasisSpecified, request.LegalBasis, element.DataLegalBasis,
            DataLegalBases.IsValid, "Rechtsgrundlage", DataLegalBases.Allowed);
        var nextResidency = ResolveEnum(request.ResidencySpecified, request.Residency, element.DataResidency,
            DataResidencies.IsValid, "Datenstandort", DataResidencies.Allowed);
        var nextConfidentiality = ResolveEnum(request.ConfidentialitySpecified, request.Confidentiality, element.DataConfidentiality,
            ProtectionLevels.IsValid, "Vertraulichkeit", ProtectionLevels.Allowed);
        var nextIntegrity = ResolveEnum(request.IntegritySpecified, request.Integrity, element.DataIntegrity,
            ProtectionLevels.IsValid, "Integrität", ProtectionLevels.Allowed);
        var nextAvailability = ResolveEnum(request.AvailabilitySpecified, request.Availability, element.DataAvailability,
            ProtectionLevels.IsValid, "Verfügbarkeit", ProtectionLevels.Allowed);

        if (error is not null)
        {
            return PortfolioServiceResult<DataObjectPortfolioItemDto>.Fail(StatusCodes.Status400BadRequest, error);
        }

        static string? TrimOrNull(string? v) => string.IsNullOrWhiteSpace(v) ? null : v.Trim();

        var nextSensitiveCategory = request.SensitiveCategorySpecified ? TrimOrNull(request.SensitiveCategory) : element.DataSensitiveCategory;
        var nextRetentionTrigger = request.RetentionTriggerSpecified ? TrimOrNull(request.RetentionTrigger) : element.DataRetentionTrigger;
        var nextDeletionMechanism = request.DeletionMechanismSpecified ? TrimOrNull(request.DeletionMechanism) : element.DataDeletionMechanism;

        if (nextSensitiveCategory is { Length: > 200 })
            return PortfolioServiceResult<DataObjectPortfolioItemDto>.Fail(StatusCodes.Status400BadRequest, "Die Kategorie sensibler Daten darf maximal 200 Zeichen lang sein.");
        if (nextRetentionTrigger is { Length: > 300 })
            return PortfolioServiceResult<DataObjectPortfolioItemDto>.Fail(StatusCodes.Status400BadRequest, "Der Auslöser der Aufbewahrungsfrist darf maximal 300 Zeichen lang sein.");
        if (nextDeletionMechanism is { Length: > 500 })
            return PortfolioServiceResult<DataObjectPortfolioItemDto>.Fail(StatusCodes.Status400BadRequest, "Der Löschmechanismus darf maximal 500 Zeichen lang sein.");

        var nextRetentionMonths = request.RetentionMonthsSpecified ? request.RetentionMonths : element.DataRetentionMonths;
        if (nextRetentionMonths is < 0 or > 1200)
        {
            return PortfolioServiceResult<DataObjectPortfolioItemDto>.Fail(
                StatusCodes.Status400BadRequest,
                "Die Aufbewahrungsfrist muss zwischen 0 und 1200 Monaten liegen.");
        }

        var nextSteward = element.DataStewardUserId;
        if (request.StewardUserIdSpecified)
        {
            if (!access.CanAssignOwner(packageOwner))
            {
                return PortfolioServiceResult<DataObjectPortfolioItemDto>.Fail(
                    StatusCodes.Status403Forbidden,
                    "Den Datensteward darf nur ändern, wer das Package des Datenobjekts verantwortet.");
            }

            nextSteward = request.StewardUserId;
            if (nextSteward.HasValue && nextSteward != element.DataStewardUserId)
            {
                var members = await _ownership.GetActiveReadableUserIdsAsync(projectId, ct);
                if (!members.Contains(nextSteward.Value))
                {
                    return PortfolioServiceResult<DataObjectPortfolioItemDto>.Fail(
                        StatusCodes.Status400BadRequest,
                        "Als Datensteward können nur aktive Mitglieder des Teams eingetragen werden.");
                }
            }
        }

        var nextSor = element.DataSystemOfRecordElementId;
        if (request.SystemOfRecordElementIdSpecified)
        {
            nextSor = request.SystemOfRecordElementId;
            if (nextSor.HasValue && nextSor != element.DataSystemOfRecordElementId)
            {
                var sorType = await _db.ModelElements.AsNoTracking()
                    .Where(e => e.Id == nextSor.Value && e.ProjectId == projectId)
                    .Select(e => e.ElementType)
                    .SingleOrDefaultAsync(ct);
                if (sorType is null)
                {
                    return PortfolioServiceResult<DataObjectPortfolioItemDto>.Fail(
                        StatusCodes.Status400BadRequest,
                        "Das führende System wurde im Workspace nicht gefunden.");
                }

                if (sorType != ElementTypes.ArchiMateApplicationComponent)
                {
                    return PortfolioServiceResult<DataObjectPortfolioItemDto>.Fail(
                        StatusCodes.Status400BadRequest,
                        "Als führendes System kann nur eine Application Component gewählt werden.");
                }
            }
        }

        // --- apply & diff ---------------------------------------------------
        var now = _timeProvider.GetUtcNow().UtcDateTime;
        var prev = Snapshot(element);
        var changed = new List<string>();

        void Apply<T>(bool specified, T current, T next, Action<T> set, string label)
        {
            if (!specified || EqualityComparer<T>.Default.Equals(current, next)) return;
            set(next);
            changed.Add(label);
        }

        Apply(request.GranularitySpecified, element.DataGranularity, nextGranularity, v => element.DataGranularity = v, "Granularität");
        Apply(request.ClassificationSpecified, element.DataClassification, nextClassification, v => element.DataClassification = v, "Klassifikation");
        Apply(request.ContainsPersonalDataSpecified, element.DataContainsPersonalData, request.ContainsPersonalData, v => element.DataContainsPersonalData = v, "Personendaten");
        Apply(request.IsSensitiveSpecified, element.DataIsSensitive, request.IsSensitive, v => element.DataIsSensitive = v, "Besonders schützenswert");
        Apply(request.SensitiveCategorySpecified, element.DataSensitiveCategory, nextSensitiveCategory, v => element.DataSensitiveCategory = v, "Kategorie sensibler Daten");
        Apply(request.LegalBasisSpecified, element.DataLegalBasis, nextLegalBasis, v => element.DataLegalBasis = v, "Rechtsgrundlage");
        Apply(request.RetentionMonthsSpecified, element.DataRetentionMonths, nextRetentionMonths, v => element.DataRetentionMonths = v, "Aufbewahrungsfrist");
        Apply(request.RetentionTriggerSpecified, element.DataRetentionTrigger, nextRetentionTrigger, v => element.DataRetentionTrigger = v, "Auslöser der Aufbewahrung");
        Apply(request.DeletionMechanismSpecified, element.DataDeletionMechanism, nextDeletionMechanism, v => element.DataDeletionMechanism = v, "Löschmechanismus");
        Apply(request.ResidencySpecified, element.DataResidency, nextResidency, v => element.DataResidency = v, "Datenstandort");
        Apply(request.ConfidentialitySpecified, element.DataConfidentiality, nextConfidentiality, v => element.DataConfidentiality = v, "Vertraulichkeit");
        Apply(request.IntegritySpecified, element.DataIntegrity, nextIntegrity, v => element.DataIntegrity = v, "Integrität");
        Apply(request.AvailabilitySpecified, element.DataAvailability, nextAvailability, v => element.DataAvailability = v, "Verfügbarkeit");
        Apply(request.StewardUserIdSpecified, element.DataStewardUserId, nextSteward, v => element.DataStewardUserId = v, "Datensteward");
        Apply(request.SystemOfRecordElementIdSpecified, element.DataSystemOfRecordElementId, nextSor, v => element.DataSystemOfRecordElementId = v, "Führendes System");

        if (changed.Count > 0)
        {
            element.UpdatedAt = now;
            _db.PortfolioHistoryEntries.Add(new PortfolioHistoryEntry
            {
                Id = Guid.NewGuid(),
                ProjectId = projectId,
                ElementId = elementId,
                ElementTitleSnapshot = element.Title,
                ChangeType = PortfolioHistoryChangeTypes.DataGovernanceUpdated,
                ChangedAt = now,
                ChangedByUserId = userId,
                ChangedByDisplayName = userDisplayName,
                Summary = $"Datenangaben aktualisiert: {string.Join(", ", changed)}",
                PreviousValueJson = JsonSerializer.Serialize(prev, SnapshotJsonOptions),
                NewValueJson = JsonSerializer.Serialize(Snapshot(element), SnapshotJsonOptions),
                Justification = string.IsNullOrWhiteSpace(request.Justification) ? null : request.Justification.Trim()
            });
        }

        await _db.SaveChangesAsync(ct);

        // Reload steward navigation for a correct DTO when it changed.
        if (request.StewardUserIdSpecified)
        {
            await _db.Entry(element).Reference(e => e.DataStewardUser).LoadAsync(ct);
        }

        await _notifier.ElementUpdatedAsync(projectId, element.ToDto(), ct);

        var item = await GetItemAsync(projectId, elementId, access, ct);
        if (item is null)
        {
            return PortfolioServiceResult<DataObjectPortfolioItemDto>.Fail(
                StatusCodes.Status404NotFound, "Datenobjekt wurde im Workspace nicht gefunden.");
        }

        await _notifier.PortfolioDataUpdatedAsync(
            projectId,
            new PortfolioDataUpdatedEventDto(projectId, elementId, item),
            ct);

        return PortfolioServiceResult<DataObjectPortfolioItemDto>.Ok(item);
    }

    private static object Snapshot(ModelElement e) => new
    {
        granularity = e.DataGranularity,
        classification = e.DataClassification,
        containsPersonalData = e.DataContainsPersonalData,
        isSensitive = e.DataIsSensitive,
        sensitiveCategory = e.DataSensitiveCategory,
        legalBasis = e.DataLegalBasis,
        retentionMonths = e.DataRetentionMonths,
        retentionTrigger = e.DataRetentionTrigger,
        deletionMechanism = e.DataDeletionMechanism,
        residency = e.DataResidency,
        confidentiality = e.DataConfidentiality,
        integrity = e.DataIntegrity,
        availability = e.DataAvailability,
        stewardUserId = e.DataStewardUserId,
        systemOfRecordElementId = e.DataSystemOfRecordElementId
    };

    // ---------------------------------------------------------------------
    // Context & item projection
    // ---------------------------------------------------------------------

    private sealed class DataContext
    {
        public required DateOnly Today { get; init; }
        public required ProjectAccessResult Access { get; init; }
        public required IReadOnlyList<ModelElement> DataElements { get; init; }
        public required IReadOnlyDictionary<Guid, ModelElement> ElementsById { get; init; }
        public required IReadOnlyDictionary<Guid, string> PackagePaths { get; init; }
        public required IReadOnlyDictionary<Guid, Guid?> PackageOwners { get; init; }
        public required IReadOnlyDictionary<Guid, DataApplicationRisk> Risks { get; init; }
        public required DataGovernanceAnalysis Analysis { get; init; }
        public required IReadOnlyDictionary<Guid, OwnedEntityItemDto> Quality { get; init; }
        public required IReadOnlyDictionary<Guid, List<Guid>> ArtifactsByDataObject { get; init; }
        public required IReadOnlyDictionary<Guid, List<Guid>> HostsByArtifact { get; init; }
    }

    private async Task<DataContext> BuildContextAsync(Guid projectId, ProjectAccessResult access, CancellationToken ct)
    {
        var today = DateOnly.FromDateTime(_timeProvider.GetUtcNow().UtcDateTime);
        var elements = await _db.ModelElements.AsNoTracking()
            .Include(e => e.OwnerUser)
            .Include(e => e.DataStewardUser)
            .Include(e => e.LastReviewedByUser)
            .Where(e => e.ProjectId == projectId)
            .ToListAsync(ct);
        var relationships = await _db.ModelRelationships.ElementToElement().AsNoTracking()
            .Include(r => r.ExchangedObjects)
            .Where(r => r.ProjectId == projectId)
            .ToListAsync(ct);

        var portfolio = await _portfolioService.GetOverviewAsync(projectId, access, ct);
        var risks = portfolio.Items.ToDictionary(
            i => i.ElementId,
            i => new DataApplicationRisk(i.ElementId, i.EffectiveRecommendation, i.EndOfLifeDate));

        var analysis = DataGovernanceCalculator.Analyze(elements, relationships, risks, today);
        var (qualityItems, _) = await _qualityService.EvaluateProjectAsync(projectId, access, null, ct, portfolio);
        var quality = qualityItems
            .Where(q => q.EntityKind == OwnedEntityKinds.Element && DataGovernanceElementTypes.IsSupported(q.TypeKey))
            .ToDictionary(q => q.EntityId);

        var elementsById = elements.ToDictionary(e => e.Id);
        var dataIds = elements.Where(e => DataGovernanceElementTypes.IsSupported(e.ElementType)).Select(e => e.Id).ToHashSet();

        var artifactsByData = new Dictionary<Guid, List<Guid>>();
        var hostsByArtifact = new Dictionary<Guid, List<Guid>>();
        foreach (var rel in relationships)
        {
            if (!elementsById.TryGetValue(rel.SourceElementId!.Value, out var src) ||
                !elementsById.TryGetValue(rel.TargetElementId!.Value, out var tgt)) continue;

            if (rel.RelationshipType == RelationshipTypes.Realization &&
                src.ElementType == ElementTypes.ArchiMateArtifact && dataIds.Contains(tgt.Id))
            {
                if (!artifactsByData.TryGetValue(tgt.Id, out var list)) artifactsByData[tgt.Id] = list = new List<Guid>();
                list.Add(src.Id);
            }
            else if (rel.RelationshipType == RelationshipTypes.Assignment &&
                     tgt.ElementType == ElementTypes.ArchiMateArtifact &&
                     (src.ElementType == ElementTypes.ArchiMateNode ||
                      src.ElementType == ElementTypes.ArchiMateDevice ||
                      src.ElementType == ElementTypes.ArchiMateSystemSoftware))
            {
                if (!hostsByArtifact.TryGetValue(tgt.Id, out var list)) hostsByArtifact[tgt.Id] = list = new List<Guid>();
                list.Add(src.Id);
            }
        }

        return new DataContext
        {
            Today = today,
            Access = access,
            DataElements = elements.Where(e => dataIds.Contains(e.Id)).ToList(),
            ElementsById = elementsById,
            PackagePaths = await BuildPackagePathMapAsync(projectId, ct),
            PackageOwners = await _accessService.ResolveEffectivePackageOwnersAsync(projectId, ct),
            Risks = risks,
            Analysis = analysis,
            Quality = quality,
            ArtifactsByDataObject = artifactsByData,
            HostsByArtifact = hostsByArtifact
        };
    }

    private DataObjectPortfolioItemDto BuildItem(ModelElement element, DataContext ctx)
    {
        var isReference = element.CatalogEntryId.HasValue;
        var analysis = ctx.Analysis.Objects[element.Id];
        var pkgOwner = ctx.PackageOwners.GetValueOrDefault(element.PackageId);
        var path = (Guid id) => ctx.PackagePaths.GetValueOrDefault(ctx.ElementsById[id].PackageId, string.Empty);

        var classification = isReference ? element.CatalogDataClassification : element.DataClassification;
        var personal = isReference ? element.CatalogDataContainsPersonalData : element.DataContainsPersonalData;
        var granularity = isReference ? element.CatalogDataGranularity : element.DataGranularity;

        int qualityScore;
        string qualityLevel;
        IReadOnlyList<QualityIssueDto> qualityIssues;
        if (ctx.Quality.TryGetValue(element.Id, out var q))
        {
            qualityScore = q.QualityScore;
            qualityLevel = q.QualityLevel;
            qualityIssues = q.Issues;
        }
        else
        {
            (qualityScore, qualityLevel) = EntityQualityService.Score(analysis.Issues);
            qualityIssues = analysis.Issues;
        }

        DataAccessorRefDto[] Accessors(IReadOnlyList<DataAccessContribution> contributions, bool applicationAxis) =>
            contributions
                .Where(c => c.RowId == element.Id && ctx.ElementsById.ContainsKey(c.ColumnId))
                .GroupBy(c => c.ColumnId)
                .Select(g =>
                {
                    var el = ctx.ElementsById[g.Key];
                    var flagSet = new HashSet<char>(g.SelectMany(c => c.Flags));
                    var flags = new string(CrudFlags.Order.Where(flagSet.Contains).ToArray());
                    var isSor = g.Any(c => c.IsSystemOfRecordMarker) ||
                                (applicationAxis && analysis.ResolvedSystemOfRecordId == g.Key);
                    return new DataAccessorRefDto(el.Id, el.Title, el.ElementType, path(el.Id), flags, g.All(c => c.IsDerived), isSor);
                })
                .OrderBy(a => a.Title, StringComparer.OrdinalIgnoreCase)
                .ToArray();

        LinkedModelElementRefDto Ref(Guid id)
        {
            var el = ctx.ElementsById[id];
            return new LinkedModelElementRefDto(el.Id, el.Title, el.ElementType, path(id));
        }

        var realizing = ctx.Analysis.RealizingDataObjectsByBusinessObject.GetValueOrDefault(element.Id)?
            .Where(ctx.ElementsById.ContainsKey).Select(Ref).OrderBy(r => r.Title, StringComparer.OrdinalIgnoreCase).ToList()
            ?? new List<LinkedModelElementRefDto>();
        var realized = ctx.Analysis.RealizedBusinessObjectsByDataObject.GetValueOrDefault(element.Id)?
            .Where(ctx.ElementsById.ContainsKey).Select(Ref).OrderBy(r => r.Title, StringComparer.OrdinalIgnoreCase).ToList()
            ?? new List<LinkedModelElementRefDto>();

        // Artifacts: own artifacts + (for Business Objects) artifacts of the realizing Data Objects.
        var artifactIds = new List<Guid>();
        artifactIds.AddRange(ctx.ArtifactsByDataObject.GetValueOrDefault(element.Id) ?? []);
        foreach (var doRef in realizing)
        {
            artifactIds.AddRange(ctx.ArtifactsByDataObject.GetValueOrDefault(doRef.ElementId) ?? []);
        }

        var artifacts = artifactIds.Distinct()
            .Where(ctx.ElementsById.ContainsKey)
            .Select(id => new DataArtifactRefDto(
                id,
                ctx.ElementsById[id].Title,
                path(id),
                (ctx.HostsByArtifact.GetValueOrDefault(id) ?? [])
                    .Distinct().Where(ctx.ElementsById.ContainsKey).Select(Ref).ToList()))
            .OrderBy(a => a.Title, StringComparer.OrdinalIgnoreCase)
            .ToList();

        var sorId = analysis.ResolvedSystemOfRecordId;
        var sorTitle = sorId.HasValue ? ctx.ElementsById.GetValueOrDefault(sorId.Value)?.Title : null;

        var canEdit = isReference
            ? ctx.Access.CanEditPackageOwner(pkgOwner)
            : ctx.Access.CanEditEntityContent(pkgOwner, element.OwnerUserId);

        return new DataObjectPortfolioItemDto(
            ElementId: element.Id,
            PackageId: element.PackageId,
            PackagePath: ctx.PackagePaths.GetValueOrDefault(element.PackageId, string.Empty),
            ElementType: element.ElementType,
            Title: element.Title,
            Alias: element.Alias,
            Description: element.Description,
            IsCatalogReference: isReference,
            Granularity: granularity,
            Classification: classification,
            ContainsPersonalData: personal,
            IsSensitive: isReference ? null : element.DataIsSensitive,
            SensitiveCategory: isReference ? null : element.DataSensitiveCategory,
            LegalBasis: isReference ? null : element.DataLegalBasis,
            RetentionMonths: isReference ? null : element.DataRetentionMonths,
            RetentionTrigger: isReference ? null : element.DataRetentionTrigger,
            DeletionMechanism: isReference ? null : element.DataDeletionMechanism,
            Residency: isReference ? null : element.DataResidency,
            Confidentiality: isReference ? null : element.DataConfidentiality,
            Integrity: isReference ? null : element.DataIntegrity,
            Availability: isReference ? null : element.DataAvailability,
            ProtectionLevel: isReference ? null : DataGovernanceCalculator.MaxProtectionLevel(
                element.DataConfidentiality, element.DataIntegrity, element.DataAvailability),
            OwnerUserId: element.OwnerUserId,
            OwnerDisplayName: element.OwnerUserId.HasValue ? element.OwnerUser?.DisplayName : null,
            StewardUserId: isReference ? null : element.DataStewardUserId,
            StewardDisplayName: !isReference && element.DataStewardUserId.HasValue ? element.DataStewardUser?.DisplayName : null,
            SystemOfRecordElementId: sorId,
            SystemOfRecordTitle: sorTitle,
            SystemOfRecordIsExplicit: analysis.SystemOfRecordIsExplicit,
            WriterCount: analysis.WriterApplicationIds.Count,
            ReaderCount: analysis.ReaderApplicationIds.Count,
            QualityScore: qualityScore,
            QualityLevel: qualityLevel,
            QualityIssues: qualityIssues,
            MissingFields: analysis.MissingFields,
            ConflictCodes: analysis.Conflicts.Select(c => c.Code).Distinct().ToList(),
            LastReviewedAt: element.LastReviewedAt,
            UpdatedAt: element.UpdatedAt,
            CanEdit: canEdit,
            CanAssignSteward: !isReference && ctx.Access.CanAssignOwner(pkgOwner),
            RealizingDataObjects: realizing,
            RealizedBusinessObjects: realized,
            Artifacts: artifacts,
            Applications: Accessors(ctx.Analysis.ApplicationContributions, true),
            Processes: Accessors(ctx.Analysis.ProcessContributions, false));
    }

    private async Task<Dictionary<Guid, string>> BuildPackagePathMapAsync(Guid projectId, CancellationToken ct) =>
        await _qualityService.BuildPackagePathMapAsync(projectId, ct);
}
