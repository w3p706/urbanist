using System.Text.Json;
using EaTool.Api.Domain;

namespace EaTool.Api.Contracts;

public static class DtoMapper
{
    private static readonly JsonSerializerOptions WaypointJsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true
    };

    public static string? SerializeWaypoints(IReadOnlyList<EdgeWaypointDto>? waypoints)
    {
        if (waypoints is null || waypoints.Count == 0)
        {
            return null;
        }

        return JsonSerializer.Serialize(waypoints, WaypointJsonOptions);
    }

    public static IReadOnlyList<EdgeWaypointDto> DeserializeWaypoints(string? waypointsJson)
    {
        if (string.IsNullOrWhiteSpace(waypointsJson))
        {
            return Array.Empty<EdgeWaypointDto>();
        }

        try
        {
            return JsonSerializer.Deserialize<List<EdgeWaypointDto>>(waypointsJson, WaypointJsonOptions)
                ?? (IReadOnlyList<EdgeWaypointDto>)Array.Empty<EdgeWaypointDto>();
        }
        catch (JsonException)
        {
            return Array.Empty<EdgeWaypointDto>();
        }
    }

    public static bool AreWaypointsValid(IReadOnlyList<EdgeWaypointDto>? waypoints, out string? error)
    {
        error = null;
        if (waypoints is null)
        {
            return true;
        }

        if (waypoints.Count > 50)
        {
            error = "A maximum of 50 waypoints per edge is supported.";
            return false;
        }

        foreach (var wp in waypoints)
        {
            if (!double.IsFinite(wp.X) || !double.IsFinite(wp.Y))
            {
                error = "All waypoint coordinates must be finite numbers.";
                return false;
            }
        }

        return true;
    }

    public static string? SerializeStringList(IReadOnlyList<string>? items)
    {
        if (items is null || items.Count == 0)
        {
            return null;
        }

        var cleaned = items
            .Select(s => s?.Trim() ?? string.Empty)
            .Where(s => s.Length > 0)
            .ToList();

        return cleaned.Count == 0 ? null : JsonSerializer.Serialize(cleaned, WaypointJsonOptions);
    }

    public static IReadOnlyList<string> DeserializeStringList(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return Array.Empty<string>();
        }

        try
        {
            return JsonSerializer.Deserialize<List<string>>(json, WaypointJsonOptions)
                ?? (IReadOnlyList<string>)Array.Empty<string>();
        }
        catch (JsonException)
        {
            return Array.Empty<string>();
        }
    }

    public static bool AreCompartmentLinesValid(IReadOnlyList<string>? lines, string fieldName, out string? error)
    {
        error = null;
        if (lines is null) return true;
        if (lines.Count > 100)
        {
            error = $"A maximum of 100 entries is supported for {fieldName}.";
            return false;
        }
        foreach (var line in lines)
        {
            if (line is { Length: > 300 })
            {
                error = $"Entries in {fieldName} cannot exceed 300 characters.";
                return false;
            }
        }
        return true;
    }

    public static UserDto ToDto(this AppUser user, IReadOnlyList<UserTeamMembershipDto>? memberships = null)
    {
        var resolvedMemberships = memberships ?? user.TeamMemberships
            .Where(m => m.Team is not null)
            .OrderBy(m => m.Team!.Name, StringComparer.OrdinalIgnoreCase)
            .Select(m => new UserTeamMembershipDto(m.TeamId, m.Team!.Name, m.Role))
            .ToList();

        return new UserDto(
            user.Id,
            user.Email,
            user.DisplayName,
            user.IsSuperAdmin,
            resolvedMemberships,
            AiAudiences.Normalize(user.AiAudience));
    }

    public static ModelRootDto ToDto(this ModelRoot root) =>
        new(root.Id, root.ProjectId, root.Name, root.Notation, root.SortOrder);

    public static PackageDto ToDto(this Package pkg) =>
        new(pkg.Id, pkg.ProjectId, pkg.ModelRootId, pkg.ParentPackageId, pkg.Name, pkg.Description, pkg.SortOrder, pkg.OwnerTeamId);

    public static ModelElementDto ToDto(this ModelElement element) =>
        new(
            element.Id,
            element.ProjectId,
            element.PackageId,
            element.ElementType,
            element.Title,
            element.Alias,
            element.Description,
            element.Tags
                .OrderBy(t => t.SortOrder)
                .ThenBy(t => t.Key, StringComparer.Ordinal)
                .Select(t => new ElementTagDto(t.Key, t.Value))
                .ToList(),
            element.UpdatedAt,
            element.Stereotype,
            DeserializeStringList(element.AttributesJson),
            DeserializeStringList(element.OperationsJson),
            element.BpmnEventDefinition,
            element.BpmnIsInterrupting,
            element.BpmnLoopCharacteristic,
            element.BpmnIsForCompensation,
            element.BpmnIsAdHoc,
            element.BpmnIsExpanded,
            element.BpmnIsCollection,
            element.BpmnDataState,
            element.Notes,
            element.SortOrder,
            element.VendorSupportEndDate,
            element.TechnologyStandardStatus,
            element.LastReviewedAt,
            element.LastReviewedByUser?.DisplayName,
            element.OwnerUserId,
            element.OwnerUserId.HasValue ? element.OwnerUser?.DisplayName : null,
            element.CatalogEntryId is Guid id ? new CatalogReferenceDto(id, element.CatalogPublisher!, element.CatalogVersion!.Value, element.CatalogDeprecated,
                element.CatalogOwner, element.CatalogStandardStatus, element.CatalogStrategicRecommendation,
                element.CatalogCapabilityDomainRole, element.CatalogCapabilityDifferentiation, element.CatalogCapabilityStrategicImportance,
                element.CatalogDataClassification, element.CatalogDataContainsPersonalData, element.CatalogDataGranularity) : null,
            element.TechnologyAnnualCost,
            DataGovernanceElementTypes.IsSupported(element.ElementType) ? element.ToDataGovernanceDto() : null,
            element.ExternalUrl);

    public static DataGovernanceDto ToDataGovernanceDto(this ModelElement element) =>
        new(
            element.DataGranularity,
            element.DataClassification,
            element.DataContainsPersonalData,
            element.DataIsSensitive,
            element.DataSensitiveCategory,
            element.DataLegalBasis,
            element.DataRetentionMonths,
            element.DataRetentionTrigger,
            element.DataDeletionMechanism,
            element.DataResidency,
            element.DataConfidentiality,
            element.DataIntegrity,
            element.DataAvailability,
            element.DataStewardUserId,
            element.DataSystemOfRecordElementId);

    public static ModelRelationshipDto ToDto(this ModelRelationship rel) =>
        new(
            rel.Id,
            rel.ProjectId,
            rel.SourceElementId,
            rel.TargetElementId,
            rel.RelationshipType,
            rel.Name,
            rel.Description,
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
            rel.ExchangedObjects
                .OrderBy(o => o.SortOrder)
                .ThenBy(o => o.ElementId)
                .Select(o => o.ElementId)
                .ToList(),
            rel.SourceRelationshipId,
            rel.TargetRelationshipId);

    public static ViewNodeDto ToDto(this ViewNode node) =>
        new(node.Id, node.ViewId, node.ElementId, node.X, node.Y, node.Width, node.Height, node.ParentNodeId);

    public static ViewEdgeDto ToDto(this ViewEdge edge) =>
        new(
            edge.Id,
            edge.ViewId,
            edge.RelationshipId,
            edge.SourceNodeId,
            edge.TargetNodeId,
            edge.SourceHandle,
            edge.TargetHandle,
            DeserializeWaypoints(edge.WaypointsJson),
            edge.SourceEdgeId,
            edge.TargetEdgeId);

    public static DiagramViewDto ToDto(this DiagramView view) =>
        new(
            view.Id,
            view.ProjectId,
            view.PackageId,
            view.Name,
            view.ViewType,
            view.Description,
            view.Nodes.OrderBy(n => n.Id).Select(n => n.ToDto()).ToList(),
            view.Edges.OrderBy(e => e.Id).Select(e => e.ToDto()).ToList(),
            view.ShortCode,
            view.SortOrder,
            string.IsNullOrWhiteSpace(view.Status) ? ViewStatuses.Draft : view.Status,
            view.IsLocked,
            view.UpdatedAt,
            view.UpdatedByUserId,
            view.UpdatedByUser?.DisplayName,
            view.OwnerUserId,
            view.OwnerUserId.HasValue ? view.OwnerUser?.DisplayName : null,
            view.ViewpointId);

    public static CommentDto ToDto(this ModelComment comment) =>
        new(
            comment.Id,
            comment.ProjectId,
            comment.TargetType,
            comment.TargetId,
            comment.ParentCommentId,
            comment.AuthorUserId,
            comment.AuthorUser?.DisplayName ?? "Unbekannt",
            comment.AuthorUser?.Email ?? string.Empty,
            comment.Body,
            comment.IsResolved,
            comment.ResolvedAt,
            comment.ResolvedByUserId,
            comment.ResolvedByUser?.DisplayName,
            comment.CreatedAt,
            comment.UpdatedAt);
}
