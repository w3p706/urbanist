using System.Globalization;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using EaTool.Api.Contracts;
using EaTool.Api.Domain;

namespace EaTool.Api.Services;

internal static class ModelExportMapper
{
    public static readonly JsonSerializerOptions SerializerOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    public static string? FormatIsoDate(DateOnly? date) =>
        date.HasValue ? date.Value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) : null;

    public static ImportElement MapElement(ModelElement el, bool includeUserEmails)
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
            ExternalUrl = string.IsNullOrWhiteSpace(el.ExternalUrl) ? null : el.ExternalUrl,
            Tags = MapTags(el.Tags),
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
            Owner = el.OwnerUserId.HasValue && !string.IsNullOrWhiteSpace(el.OwnerUser?.DisplayName)
                ? el.OwnerUser.DisplayName
                : null,
            OwnerEmail = includeUserEmails && el.OwnerUserId.HasValue && !string.IsNullOrWhiteSpace(el.OwnerUser?.Email)
                ? el.OwnerUser.Email
                : null,
            DataStewardEmail = includeUserEmails &&
                               DataGovernanceElementTypes.IsSupported(el.ElementType) &&
                               el.DataStewardUserId.HasValue &&
                               !string.IsNullOrWhiteSpace(el.DataStewardUser?.Email)
                ? el.DataStewardUser.Email
                : null,
            LastReviewedByEmail = includeUserEmails && el.LastReviewedByUserId.HasValue && !string.IsNullOrWhiteSpace(el.LastReviewedByUser?.Email)
                ? el.LastReviewedByUser.Email
                : null,
            DataGovernance = DataGovernanceElementTypes.IsSupported(el.ElementType) ? MapDataGovernance(el) : null
        };
    }

    public static ViewImportElement MapViewElement(ModelElement el, bool isSystemOfRecordPlaced)
    {
        var attributes = DtoMapper.DeserializeStringList(el.AttributesJson);
        var operations = DtoMapper.DeserializeStringList(el.OperationsJson);
        var isDataGov = DataGovernanceElementTypes.IsSupported(el.ElementType);

        ExternalEntityRefDto? systemOfRecordRef = null;
        if (isDataGov &&
            el.DataSystemOfRecordElementId.HasValue &&
            !isSystemOfRecordPlaced &&
            el.DataSystemOfRecordElement is not null)
        {
            systemOfRecordRef = new ExternalEntityRefDto
            {
                Id = el.DataSystemOfRecordElement.Id,
                ElementType = el.DataSystemOfRecordElement.ElementType,
                Title = el.DataSystemOfRecordElement.Title
            };
        }

        return new ViewImportElement
        {
            Id = el.Id,
            ElementType = el.ElementType,
            Title = el.Title,
            Alias = el.Alias ?? string.Empty,
            Description = el.Description ?? string.Empty,
            Notes = el.Notes ?? string.Empty,
            ExternalUrl = string.IsNullOrWhiteSpace(el.ExternalUrl) ? null : el.ExternalUrl,
            Tags = MapTags(el.Tags),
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
            Owner = el.OwnerUserId.HasValue && !string.IsNullOrWhiteSpace(el.OwnerUser?.DisplayName)
                ? el.OwnerUser.DisplayName
                : null,
            DataGovernance = isDataGov ? MapDataGovernance(el) : null,
            SystemOfRecordRef = systemOfRecordRef
        };
    }

    public static List<ElementTagDto> MapTags(IEnumerable<ElementTag> tags) =>
        tags
            .Where(t => !string.IsNullOrWhiteSpace(t.Key))
            .OrderBy(t => t.SortOrder)
            .ThenBy(t => t.Key, StringComparer.Ordinal)
            .Select(t => new ElementTagDto(t.Key, t.Value ?? string.Empty))
            .ToList();

    public static ImportDataGovernance? MapDataGovernance(ModelElement el)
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

    public static ImportRelationship MapRelationship(ModelRelationship r)
    {
        var exchangedIds = r.RelationshipType == RelationshipTypes.Flow
            ? r.ExchangedObjects
                .OrderBy(o => o.SortOrder)
                .ThenBy(o => o.ElementId)
                .Select(o => o.ElementId)
                .ToList()
            : null;

        return new ImportRelationship
        {
            Id = r.Id,
            SourceElementId = r.SourceElementId,
            TargetElementId = r.TargetElementId,
            SourceRelationshipId = r.SourceRelationshipId,
            TargetRelationshipId = r.TargetRelationshipId,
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
            IsSystemOfRecord = r.RelationshipType == RelationshipTypes.Access && r.IsSystemOfRecord ? true : null,
            ExchangedObjectIds = exchangedIds is { Count: > 0 } ? exchangedIds : null
        };
    }

    public static ViewImportRelationship MapViewRelationship(
        ModelRelationship r,
        IReadOnlyList<ExternalEntityRefDto>? exchangedObjects) =>
        new()
        {
            Id = r.Id,
            SourceElementId = r.SourceElementId,
            TargetElementId = r.TargetElementId,
            SourceRelationshipId = r.SourceRelationshipId,
            TargetRelationshipId = r.TargetRelationshipId,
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
            IsSystemOfRecord = r.RelationshipType == RelationshipTypes.Access && r.IsSystemOfRecord ? true : null,
            ExchangedObjects = exchangedObjects is { Count: > 0 } ? exchangedObjects.ToList() : null
        };

    public static List<ImportViewNode> MapViewNodes(IEnumerable<ViewNode> nodes)
    {
        var orderedNodes = OrderViewNodesTopologically(nodes.OrderBy(n => n.Id).ToList());
        return orderedNodes.Select(n => new ImportViewNode
        {
            Id = n.Id,
            ElementId = n.ElementId,
            ParentNodeId = n.ParentNodeId,
            X = double.IsFinite(n.X) ? n.X : 0,
            Y = double.IsFinite(n.Y) ? n.Y : 0,
            Width = double.IsFinite(n.Width) && n.Width > 0 ? n.Width : 180,
            Height = double.IsFinite(n.Height) && n.Height > 0 ? n.Height : 80
        }).ToList();
    }

    public static List<ImportViewEdge> MapViewEdges(IEnumerable<ViewEdge> edges)
    {
        return edges.OrderBy(e => e.Id).Select(e =>
        {
            var waypoints = DtoMapper.DeserializeWaypoints(e.WaypointsJson);
            return new ImportViewEdge
            {
                Id = e.Id,
                RelationshipId = e.RelationshipId,
                SourceNodeId = e.SourceNodeId,
                TargetNodeId = e.TargetNodeId,
                SourceEdgeId = e.SourceEdgeId,
                TargetEdgeId = e.TargetEdgeId,
                SourceHandle = string.IsNullOrWhiteSpace(e.SourceHandle) ? null : e.SourceHandle,
                TargetHandle = string.IsNullOrWhiteSpace(e.TargetHandle) ? null : e.TargetHandle,
                Waypoints = waypoints.Count > 0 ? waypoints.ToList() : null
            };
        }).ToList();
    }

    public static List<ViewNode> OrderViewNodesTopologically(List<ViewNode> nodes)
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
}
