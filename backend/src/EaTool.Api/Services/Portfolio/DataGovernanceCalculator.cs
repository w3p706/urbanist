using EaTool.Api.Contracts;
using EaTool.Api.Domain;

namespace EaTool.Api.Services.Portfolio;

/// <summary>Lifecycle signal of an application used to flag a retiring system of record.</summary>
public sealed record DataApplicationRisk(Guid ElementId, string? EffectiveRecommendation, DateOnly? EndOfLifeDate);

/// <summary>One Access relationship contribution to a (row, column) cell of the CRUD matrix.</summary>
public sealed record DataAccessContribution(
    Guid RowId,
    Guid ColumnId,
    Guid RelationshipId,
    string Flags,
    bool IsExplicit,
    bool IsSystemOfRecordMarker,
    bool IsDerived);

public sealed record DataConflictInfo(string Code, Guid? ApplicationElementId, string Message);

public sealed class DataObjectAnalysis
{
    public required Guid ElementId { get; init; }
    public required IReadOnlySet<Guid> WriterApplicationIds { get; init; }
    public required IReadOnlySet<Guid> ReaderApplicationIds { get; init; }
    public required bool HasAnyAccess { get; init; }
    public Guid? ResolvedSystemOfRecordId { get; init; }
    public bool SystemOfRecordIsExplicit { get; init; }
    public required IReadOnlyList<DataConflictInfo> Conflicts { get; init; }
    public required IReadOnlyList<QualityIssueDto> Issues { get; init; }
    public required IReadOnlyList<string> MissingFields { get; init; }
}

public sealed class DataGovernanceAnalysis
{
    public required IReadOnlyDictionary<Guid, DataObjectAnalysis> Objects { get; init; }
    public required IReadOnlyList<DataAccessContribution> ApplicationContributions { get; init; }
    public required IReadOnlyList<DataAccessContribution> ProcessContributions { get; init; }
    /// <summary>Realization DO → BO pairs (source = Data Object, target = Business Object).</summary>
    public required IReadOnlyDictionary<Guid, IReadOnlyList<Guid>> RealizedBusinessObjectsByDataObject { get; init; }
    public required IReadOnlyDictionary<Guid, IReadOnlyList<Guid>> RealizingDataObjectsByBusinessObject { get; init; }
}

/// <summary>
/// Resolves intermediate ArchiMate application-layer elements (interfaces, functions, processes,
/// interactions, services) to their owning <c>ArchiMate_ApplicationComponent</c> elements.
/// Shared by <see cref="DataGovernanceCalculator"/> and <c>InformationFlowCalculator</c>.
/// </summary>
public sealed class ApplicationOwnerLookup
{
    private readonly IReadOnlyDictionary<Guid, List<Guid>> _interfaceOwners;
    private readonly IReadOnlyDictionary<Guid, List<Guid>> _behaviorOwners;
    private readonly IReadOnlyDictionary<Guid, List<Guid>> _serviceDirectOwners;
    private readonly IReadOnlyDictionary<Guid, List<Guid>> _behaviorsRealizingService;

    internal ApplicationOwnerLookup(
        IReadOnlyDictionary<Guid, List<Guid>> interfaceOwners,
        IReadOnlyDictionary<Guid, List<Guid>> behaviorOwners,
        IReadOnlyDictionary<Guid, List<Guid>> serviceDirectOwners,
        IReadOnlyDictionary<Guid, List<Guid>> behaviorsRealizingService)
    {
        _interfaceOwners = interfaceOwners;
        _behaviorOwners = behaviorOwners;
        _serviceDirectOwners = serviceDirectOwners;
        _behaviorsRealizingService = behaviorsRealizingService;
    }

    public IReadOnlyList<Guid> ResolveOwningApplicationIds(ModelElement element) =>
        ResolveOwningApplicationIds(element.Id, element.ElementType);

    public IReadOnlyList<Guid> ResolveOwningApplicationIds(Guid elementId, string? elementType)
    {
        if (string.Equals(elementType, ElementTypes.ArchiMateApplicationComponent, StringComparison.Ordinal))
        {
            return [elementId];
        }

        if (string.Equals(elementType, ElementTypes.ArchiMateApplicationInterface, StringComparison.Ordinal))
        {
            return _interfaceOwners.TryGetValue(elementId, out var owners)
                ? owners.Distinct().ToList()
                : Array.Empty<Guid>();
        }

        if (DataGovernanceCalculator.IsApplicationBehaviorType(elementType))
        {
            return _behaviorOwners.TryGetValue(elementId, out var owners)
                ? owners.Distinct().ToList()
                : Array.Empty<Guid>();
        }

        if (string.Equals(elementType, ElementTypes.ArchiMateApplicationService, StringComparison.Ordinal))
        {
            var result = new HashSet<Guid>();
            if (_serviceDirectOwners.TryGetValue(elementId, out var direct))
            {
                result.UnionWith(direct);
            }
            if (_behaviorsRealizingService.TryGetValue(elementId, out var realizing))
            {
                foreach (var b in realizing)
                {
                    if (_behaviorOwners.TryGetValue(b, out var viaBehavior))
                    {
                        result.UnionWith(viaBehavior);
                    }
                }
            }
            return result.Count == 0 ? Array.Empty<Guid>() : result.ToList();
        }

        return Array.Empty<Guid>();
    }
}

/// <summary>
/// Pure, static data-governance logic shared by the data portfolio, the quality score, the consistency check
/// and the AI/MCP tools. It never touches the database so that no service cycle can arise.
/// </summary>
public static class DataGovernanceCalculator
{
    public const int RetiringHorizonMonths = 12;

    private static readonly IReadOnlySet<string> ApplicationBehaviorTypes = new HashSet<string>(StringComparer.Ordinal)
    {
        ElementTypes.ArchiMateApplicationFunction,
        ElementTypes.ArchiMateApplicationProcess,
        ElementTypes.ArchiMateApplicationInteraction
    };

    public static bool IsApplicationBehaviorType(string? elementType) =>
        elementType is not null && ApplicationBehaviorTypes.Contains(elementType);

    private static readonly IReadOnlySet<string> BusinessColumnTypes = new HashSet<string>(StringComparer.Ordinal)
    {
        ElementTypes.ArchiMateBusinessProcess,
        ElementTypes.ArchiMateBusinessFunction,
        ElementTypes.ArchiMateBusinessInteraction
    };

    public static bool IsProcessColumnType(string? elementType) =>
        elementType is not null && BusinessColumnTypes.Contains(elementType);

    public static bool IsRetiring(DataApplicationRisk? risk, DateOnly today)
    {
        if (risk is null) return false;
        if (string.Equals(risk.EffectiveRecommendation, PortfolioRecommendations.Retire, StringComparison.Ordinal)) return true;
        return risk.EndOfLifeDate.HasValue && risk.EndOfLifeDate.Value <= today.AddMonths(RetiringHorizonMonths);
    }

    /// <summary>Effective CRUD flags of an Access relationship: explicit flags if set, else derived from the access type.</summary>
    public static string EffectiveFlags(ModelRelationship relationship) =>
        CrudFlags.Effective(relationship.CrudFlags, relationship.AccessType);

    /// <summary>
    /// Builds a lookup resolving <c>ApplicationInterface</c>, <c>ApplicationFunction</c>,
    /// <c>ApplicationProcess</c>, <c>ApplicationInteraction</c>, and <c>ApplicationService</c> elements
    /// to their owning <c>ArchiMate_ApplicationComponent</c> IDs.
    /// </summary>
    public static ApplicationOwnerLookup BuildApplicationOwnerLookup(
        IReadOnlyDictionary<Guid, ModelElement> elementsById,
        IReadOnlyCollection<ModelRelationship> relationships)
    {
        var interfaceOwners = new Dictionary<Guid, List<Guid>>();
        var behaviorOwners = new Dictionary<Guid, List<Guid>>();
        var serviceDirectOwners = new Dictionary<Guid, List<Guid>>();
        var behaviorsRealizingService = new Dictionary<Guid, List<Guid>>();

        static void AddEntry(Dictionary<Guid, List<Guid>> map, Guid key, Guid value)
        {
            if (!map.TryGetValue(key, out var list))
            {
                list = new List<Guid>();
                map[key] = list;
            }
            list.Add(value);
        }

        foreach (var rel in relationships.Where(r => r.IsElementToElement()))
        {
            if (!elementsById.TryGetValue(rel.SourceElementId!.Value, out var src) ||
                !elementsById.TryGetValue(rel.TargetElementId!.Value, out var tgt))
            {
                continue;
            }

            if (src.ElementType == ElementTypes.ArchiMateApplicationComponent)
            {
                if (tgt.ElementType == ElementTypes.ArchiMateApplicationInterface &&
                    rel.RelationshipType is RelationshipTypes.Composition or RelationshipTypes.Aggregation or RelationshipTypes.Assignment)
                {
                    AddEntry(interfaceOwners, tgt.Id, src.Id);
                }
                else if (ApplicationBehaviorTypes.Contains(tgt.ElementType) &&
                         rel.RelationshipType == RelationshipTypes.Assignment)
                {
                    AddEntry(behaviorOwners, tgt.Id, src.Id);
                }
                else if (tgt.ElementType == ElementTypes.ArchiMateApplicationService &&
                         rel.RelationshipType is RelationshipTypes.Assignment or RelationshipTypes.Realization)
                {
                    AddEntry(serviceDirectOwners, tgt.Id, src.Id);
                }
            }
            else if (ApplicationBehaviorTypes.Contains(src.ElementType) &&
                     tgt.ElementType == ElementTypes.ArchiMateApplicationService &&
                     rel.RelationshipType == RelationshipTypes.Realization)
            {
                AddEntry(behaviorsRealizingService, tgt.Id, src.Id);
            }
        }

        return new ApplicationOwnerLookup(interfaceOwners, behaviorOwners, serviceDirectOwners, behaviorsRealizingService);
    }

    public static DataGovernanceAnalysis Analyze(
        IReadOnlyCollection<ModelElement> elements,
        IReadOnlyCollection<ModelRelationship> relationships,
        IReadOnlyDictionary<Guid, DataApplicationRisk> applicationRisks,
        DateOnly today)
    {
        var elementsById = new Dictionary<Guid, ModelElement>(elements.Count);
        foreach (var e in elements) elementsById[e.Id] = e;

        var dataElements = elements.Where(e => DataGovernanceElementTypes.IsSupported(e.ElementType)).ToList();
        var dataIds = dataElements.Select(e => e.Id).ToHashSet();

        // --- structure maps ---------------------------------------------------
        var ownerLookup = BuildApplicationOwnerLookup(elementsById, relationships);
        var businessObjectsByDataObject = new Dictionary<Guid, List<Guid>>();
        var dataObjectsByBusinessObject = new Dictionary<Guid, List<Guid>>();
        var accessRelationships = new List<ModelRelationship>();
        var flowRelationships = new List<ModelRelationship>();

        foreach (var rel in relationships.Where(r => r.IsElementToElement()))
        {
            if (!elementsById.TryGetValue(rel.SourceElementId!.Value, out var src) ||
                !elementsById.TryGetValue(rel.TargetElementId!.Value, out var tgt))
            {
                continue;
            }

            switch (rel.RelationshipType)
            {
                case RelationshipTypes.Access when dataIds.Contains(tgt.Id):
                    accessRelationships.Add(rel);
                    break;
                case RelationshipTypes.Flow when rel.ExchangedObjects.Count > 0:
                    flowRelationships.Add(rel);
                    break;
                case RelationshipTypes.Realization
                    when src.ElementType == ElementTypes.ArchiMateDataObject &&
                         tgt.ElementType == ElementTypes.ArchiMateBusinessObject:
                    if (!businessObjectsByDataObject.TryGetValue(src.Id, out var bos))
                    {
                        bos = new List<Guid>();
                        businessObjectsByDataObject[src.Id] = bos;
                    }
                    bos.Add(tgt.Id);
                    if (!dataObjectsByBusinessObject.TryGetValue(tgt.Id, out var dos))
                    {
                        dos = new List<Guid>();
                        dataObjectsByBusinessObject[tgt.Id] = dos;
                    }
                    dos.Add(src.Id);
                    break;
            }
        }

        // --- contributions ----------------------------------------------------
        var appContributions = new List<DataAccessContribution>();
        var processContributions = new List<DataAccessContribution>();
        var anyAccessRows = new HashSet<Guid>();
        var exchangedObjectRows = new HashSet<Guid>();

        foreach (var flowRel in flowRelationships)
        {
            foreach (var eo in flowRel.ExchangedObjects)
            {
                if (!dataIds.Contains(eo.ElementId))
                {
                    continue;
                }

                exchangedObjectRows.Add(eo.ElementId);
                if (elementsById.TryGetValue(eo.ElementId, out var eoEl) &&
                    eoEl.ElementType == ElementTypes.ArchiMateDataObject &&
                    businessObjectsByDataObject.TryGetValue(eo.ElementId, out var realizedBos))
                {
                    foreach (var boId in realizedBos)
                    {
                        exchangedObjectRows.Add(boId);
                    }
                }
            }
        }

        foreach (var rel in accessRelationships.Where(r => r.IsElementToElement()))
        {
            var accessor = elementsById[rel.SourceElementId!.Value];
            var data = elementsById[rel.TargetElementId!.Value];
            var flags = EffectiveFlags(rel);
            var isExplicit = !string.IsNullOrEmpty(CrudFlags.Normalize(rel.CrudFlags));

            // rows this relationship feeds: the data element itself + (for Data Objects) the Business Objects it realizes
            var rows = new List<(Guid RowId, bool Aggregated)> { (data.Id, false) };
            if (data.ElementType == ElementTypes.ArchiMateDataObject &&
                businessObjectsByDataObject.TryGetValue(data.Id, out var realizedBos))
            {
                rows.AddRange(realizedBos.Distinct().Select(b => (b, true)));
            }

            foreach (var (rowId, aggregated) in rows)
            {
                anyAccessRows.Add(rowId);

                if (BusinessColumnTypes.Contains(accessor.ElementType))
                {
                    processContributions.Add(new DataAccessContribution(
                        rowId, accessor.Id, rel.Id, flags, isExplicit, rel.IsSystemOfRecord, aggregated));
                }

                var apps = ownerLookup.ResolveOwningApplicationIds(accessor);
                var viaHop = accessor.ElementType != ElementTypes.ArchiMateApplicationComponent;
                foreach (var appId in apps)
                {
                    appContributions.Add(new DataAccessContribution(
                        rowId, appId, rel.Id, flags, isExplicit, rel.IsSystemOfRecord, aggregated || viaHop));
                }
            }
        }

        // --- per data object analysis ----------------------------------------
        var objects = new Dictionary<Guid, DataObjectAnalysis>(dataElements.Count);
        var contributionsByRow = appContributions.ToLookup(c => c.RowId);

        foreach (var element in dataElements)
        {
            var isReference = element.CatalogEntryId.HasValue;
            var rowContribs = contributionsByRow[element.Id].ToList();

            var writers = rowContribs.Where(c => CrudFlags.IsWriter(c.Flags)).Select(c => c.ColumnId).ToHashSet();
            var readers = rowContribs.Where(c => c.Flags.Contains('R')).Select(c => c.ColumnId).ToHashSet();
            var markers = rowContribs.Where(c => c.IsSystemOfRecordMarker).Select(c => c.ColumnId).ToHashSet();

            Guid? explicitSor = null;
            if (element.DataSystemOfRecordElementId is Guid sorId &&
                elementsById.TryGetValue(sorId, out var sorEl) &&
                sorEl.ElementType == ElementTypes.ArchiMateApplicationComponent)
            {
                explicitSor = sorId;
            }

            Guid? resolved = null;
            var sorExplicit = false;
            var conflicts = new List<DataConflictInfo>();

            if (explicitSor.HasValue)
            {
                resolved = explicitSor;
                sorExplicit = true;
                var diverging = markers.Where(m => m != explicitSor.Value).ToList();
                if (diverging.Count > 0)
                {
                    conflicts.Add(new DataConflictInfo(
                        DataConflictCodes.SystemOfRecordMismatch,
                        diverging[0],
                        "Das gesetzte führende System widerspricht der Markierung an einer Zugriffsbeziehung."));
                }
            }
            else if (markers.Count == 1)
            {
                resolved = markers.First();
            }
            else if (markers.Count > 1)
            {
                conflicts.Add(new DataConflictInfo(
                    DataConflictCodes.SystemOfRecordMismatch,
                    markers.First(),
                    "Mehrere Zugriffsbeziehungen sind als führende Quelle markiert."));
            }

            if (resolved is null && writers.Count >= 2)
            {
                conflicts.Add(new DataConflictInfo(
                    DataConflictCodes.MasterConflict,
                    null,
                    $"{writers.Count} Applikationen schreiben, ohne dass ein führendes System festgelegt ist."));
            }

            if (resolved is Guid sor && applicationRisks.TryGetValue(sor, out var risk) && IsRetiring(risk, today))
            {
                conflicts.Add(new DataConflictInfo(
                    DataConflictCodes.SystemOfRecordRetiring,
                    sor,
                    "Das führende System wird abgelöst oder erreicht innerhalb von 12 Monaten das Lebensende."));
            }

            var issues = new List<QualityIssueDto>();
            var missing = new List<string>();

            var classification = isReference ? element.CatalogDataClassification : element.DataClassification;
            var personal = isReference ? element.CatalogDataContainsPersonalData : element.DataContainsPersonalData;

            if (string.IsNullOrWhiteSpace(classification))
            {
                issues.Add(new("CLASSIFICATION_MISSING", QualitySeverities.Warning,
                    "Klassifikation fehlt", QualityQuickFixKinds.DataGovernance));
                missing.Add("Classification");
            }

            if (!isReference)
            {
                if (!personal.HasValue) missing.Add("ContainsPersonalData");
                if (personal == true)
                {
                    var noRetention = !element.DataRetentionMonths.HasValue;
                    var noBasis = string.IsNullOrWhiteSpace(element.DataLegalBasis);
                    if (noRetention) missing.Add("RetentionMonths");
                    if (noBasis) missing.Add("LegalBasis");
                    if (noRetention || noBasis)
                    {
                        issues.Add(new("RETENTION_MISSING", QualitySeverities.Error,
                            "Personendaten ohne Aufbewahrungsfrist oder Rechtsgrundlage", QualityQuickFixKinds.DataGovernance));
                    }
                }
                if (!element.OwnerUserId.HasValue) missing.Add("Owner");
            }

            if (writers.Count >= 1 && resolved is null)
            {
                issues.Add(new("SYSTEM_OF_RECORD_MISSING", QualitySeverities.Warning,
                    "Führendes System nicht festgelegt", QualityQuickFixKinds.DataGovernance));
                missing.Add("SystemOfRecord");
            }

            if (writers.Count >= 2 && resolved is null)
            {
                issues.Add(new("MULTIPLE_WRITERS_CONFLICT", QualitySeverities.Warning,
                    "Mehrere Applikationen schreiben ohne führendes System", QualityQuickFixKinds.DataGovernance));
            }

            var hasAccess = anyAccessRows.Contains(element.Id);
            var isUsed = hasAccess || exchangedObjectRows.Contains(element.Id);
            if (!isUsed)
            {
                issues.Add(new("ORPHAN_DATA_OBJECT", QualitySeverities.Warning,
                    "Von keiner Applikation und keinem Prozess genutzt", QualityQuickFixKinds.OpenModel));
            }

            objects[element.Id] = new DataObjectAnalysis
            {
                ElementId = element.Id,
                WriterApplicationIds = writers,
                ReaderApplicationIds = readers,
                HasAnyAccess = hasAccess,
                ResolvedSystemOfRecordId = resolved,
                SystemOfRecordIsExplicit = sorExplicit,
                Conflicts = conflicts,
                Issues = issues,
                MissingFields = missing
            };
        }

        return new DataGovernanceAnalysis
        {
            Objects = objects,
            ApplicationContributions = appContributions,
            ProcessContributions = processContributions,
            RealizedBusinessObjectsByDataObject = businessObjectsByDataObject
                .ToDictionary(kv => kv.Key, kv => (IReadOnlyList<Guid>)kv.Value.Distinct().ToList()),
            RealizingDataObjectsByBusinessObject = dataObjectsByBusinessObject
                .ToDictionary(kv => kv.Key, kv => (IReadOnlyList<Guid>)kv.Value.Distinct().ToList())
        };
    }

    /// <summary>Groups contributions into CRUD matrix cells for the given axis.</summary>
    public static IReadOnlyList<CrudCellDto> BuildCells(
        IReadOnlyList<DataAccessContribution> contributions,
        IReadOnlyDictionary<Guid, DataObjectAnalysis> objects,
        bool applicationAxis)
    {
        return contributions
            .GroupBy(c => (c.RowId, c.ColumnId))
            .Select(g =>
            {
                var flagSet = new HashSet<char>(g.SelectMany(c => c.Flags));
                var flags = new string(CrudFlags.Order.Where(flagSet.Contains).ToArray());
                var isSor = g.Any(c => c.IsSystemOfRecordMarker) ||
                            (applicationAxis &&
                             objects.TryGetValue(g.Key.RowId, out var obj) &&
                             obj.ResolvedSystemOfRecordId == g.Key.ColumnId);
                return new CrudCellDto(
                    g.Key.RowId,
                    g.Key.ColumnId,
                    flags,
                    IsDerived: g.All(c => c.IsDerived),
                    IsExplicit: g.Any(c => c.IsExplicit),
                    RelationshipIds: g.Select(c => c.RelationshipId).Distinct().ToList(),
                    IsSystemOfRecord: isSor);
            })
            .OrderBy(c => c.RowId)
            .ThenBy(c => c.ColumnId)
            .ToList();
    }

    /// <summary>Highest protection level (max of C/I/A) or null when none is set.</summary>
    public static string? MaxProtectionLevel(string? confidentiality, string? integrity, string? availability)
    {
        var best = -1;
        foreach (var v in new[] { confidentiality, integrity, availability })
        {
            best = Math.Max(best, ProtectionLevels.Rank(v));
        }

        return best switch
        {
            0 => ProtectionLevels.Normal,
            1 => ProtectionLevels.High,
            2 => ProtectionLevels.VeryHigh,
            _ => null
        };
    }
}
