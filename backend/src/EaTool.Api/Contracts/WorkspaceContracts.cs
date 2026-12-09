using System.Text.Json;
using System.Text.Json.Serialization;

namespace EaTool.Api.Contracts;

public sealed record ProjectSummaryDto(
    Guid Id,
    Guid TeamId,
    string TeamName,
    string CurrentUserRole,
    string Name,
    string Description,
    DateTime CreatedAt,
    Guid CreatedByUserId,
    bool IsEmpty,
    int ElementCount,
    int ViewCount,
    Guid? DefaultViewId = null,
    bool CanManageProject = false,
    IReadOnlyList<Guid>? EditableTeamIds = null,
    int SharedTeamCount = 0);

public sealed record ProjectTeamShareDto(
    Guid TeamId,
    string TeamName,
    string Role,
    DateTime CreatedAt);

public sealed record ProjectTeamOptionDto(
    Guid Id,
    string Name);

public sealed record UpsertProjectTeamShareRequest(
    string Role);

public sealed record ProjectSharesResponseDto(
    Guid ProjectId,
    Guid OwnerTeamId,
    string OwnerTeamName,
    IReadOnlyList<ProjectTeamShareDto> Shares);

public sealed record ProjectSharesUpdatedEventDto(
    Guid ProjectId,
    IReadOnlyList<ProjectTeamShareDto> Shares,
    IReadOnlyList<ProjectTeamOptionDto> ParticipatingTeams);

public sealed record ProjectUpdatedEventDto(
    Guid Id,
    string Name,
    string Description,
    Guid? DefaultViewId);

public sealed record ModelRootDto(
    Guid Id,
    Guid ProjectId,
    string Name,
    string Notation,
    int SortOrder);

public sealed record PackageDto(
    Guid Id,
    Guid ProjectId,
    Guid ModelRootId,
    Guid? ParentPackageId,
    string Name,
    string Description,
    int SortOrder,
    Guid? OwnerTeamId = null);

public sealed record ElementTagDto(
    string Key,
    string Value);

public sealed record ModelElementDto(
    Guid Id,
    Guid ProjectId,
    Guid PackageId,
    string ElementType,
    string Title,
    string Alias,
    string Description,
    IReadOnlyList<ElementTagDto> Tags,
    DateTime UpdatedAt,
    string? Stereotype = null,
    IReadOnlyList<string>? Attributes = null,
    IReadOnlyList<string>? Operations = null,
    string? BpmnEventDefinition = null,
    bool? BpmnIsInterrupting = null,
    string? BpmnLoopCharacteristic = null,
    bool? BpmnIsForCompensation = null,
    bool? BpmnIsAdHoc = null,
    bool? BpmnIsExpanded = null,
    bool? BpmnIsCollection = null,
    string? BpmnDataState = null,
    string Notes = "",
    int SortOrder = 0,
    DateOnly? VendorSupportEndDate = null,
    string? TechnologyStandardStatus = null,
    DateOnly? LastReviewedAt = null,
    string? LastReviewedByDisplayName = null,
    Guid? OwnerUserId = null,
    string? OwnerDisplayName = null,
    CatalogReferenceDto? CatalogReference = null,
    decimal? TechnologyAnnualCost = null,
    DataGovernanceDto? DataGovernance = null,
    string? ExternalUrl = null);

/// <summary>Data-governance attributes of a Business Object / Data Object (null on all other element types).</summary>
public sealed record DataGovernanceDto(
    string? Granularity,
    string? Classification,
    bool? ContainsPersonalData,
    bool? IsSensitive,
    string? SensitiveCategory,
    string? LegalBasis,
    int? RetentionMonths,
    string? RetentionTrigger,
    string? DeletionMechanism,
    string? Residency,
    string? Confidentiality,
    string? Integrity,
    string? Availability,
    Guid? StewardUserId,
    Guid? SystemOfRecordElementId);

public sealed record CatalogReferenceDto(
    Guid EntryId,
    string Publisher,
    int Version,
    bool Deprecated,
    string? Owner = null,
    string? StandardStatus = null,
    string? StrategicRecommendation = null,
    string? CapabilityDomainRole = null,
    string? CapabilityDifferentiation = null,
    int? CapabilityStrategicImportance = null,
    string? DataClassification = null,
    bool? DataContainsPersonalData = null,
    string? DataGranularity = null);

public sealed record ModelRelationshipDto(
    Guid Id,
    Guid ProjectId,
    Guid? SourceElementId,
    Guid? TargetElementId,
    string RelationshipType,
    string Name,
    string Description,
    string? AccessType = null,
    string? InfluenceModifier = null,
    bool? IsDirected = null,
    string? SourceMultiplicity = null,
    string? TargetMultiplicity = null,
    string? SourceRole = null,
    string? TargetRole = null,
    string? Stereotype = null,
    bool? IsDefaultFlow = null,
    string? ConditionExpression = null,
    string? CrudFlags = null,
    bool IsSystemOfRecord = false,
    IReadOnlyList<Guid>? ExchangedObjectIds = null,
    Guid? SourceRelationshipId = null,
    Guid? TargetRelationshipId = null)
{
    public IReadOnlyList<Guid> ExchangedObjectIds { get; init; } = ExchangedObjectIds ?? Array.Empty<Guid>();
}

public sealed record ViewNodeDto(
    Guid Id,
    Guid ViewId,
    Guid ElementId,
    double X,
    double Y,
    double Width,
    double Height,
    Guid? ParentNodeId = null);

public sealed record EdgeWaypointDto(
    double X,
    double Y);

public sealed record ViewEdgeDto(
    Guid Id,
    Guid ViewId,
    Guid RelationshipId,
    Guid? SourceNodeId,
    Guid? TargetNodeId,
    string? SourceHandle = null,
    string? TargetHandle = null,
    IReadOnlyList<EdgeWaypointDto>? Waypoints = null,
    Guid? SourceEdgeId = null,
    Guid? TargetEdgeId = null);

public sealed record DiagramViewDto(
    Guid Id,
    Guid ProjectId,
    Guid PackageId,
    string Name,
    string ViewType,
    string Description,
    IReadOnlyList<ViewNodeDto> Nodes,
    IReadOnlyList<ViewEdgeDto> Edges,
    string ShortCode = "",
    int SortOrder = 0,
    string Status = "Draft",
    bool IsLocked = false,
    DateTime? UpdatedAt = null,
    Guid? UpdatedByUserId = null,
    string? UpdatedByDisplayName = null,
    Guid? OwnerUserId = null,
    string? OwnerDisplayName = null,
    Guid? ViewpointId = null);

public sealed record ResolvedViewLinkDto(
    Guid TenantId,
    Guid ProjectId,
    Guid ViewId,
    string ShortCode,
    string ViewName,
    string ProjectName);

public sealed record CommentDto(
    Guid Id,
    Guid ProjectId,
    string TargetType,
    Guid TargetId,
    Guid? ParentCommentId,
    Guid AuthorUserId,
    string AuthorDisplayName,
    string AuthorEmail,
    string Body,
    bool IsResolved,
    DateTime? ResolvedAt,
    Guid? ResolvedByUserId,
    string? ResolvedByDisplayName,
    DateTime CreatedAt,
    DateTime? UpdatedAt);

public sealed record MentionableUserDto(
    Guid Id,
    string DisplayName,
    string Email,
    string Role);

public sealed record CreateCommentRequest(
    string TargetType,
    Guid TargetId,
    string Body,
    Guid? ParentCommentId = null,
    List<Guid>? MentionedUserIds = null);

public sealed record UpdateCommentRequest(
    string Body,
    List<Guid>? MentionedUserIds = null);

public sealed record ResolveCommentRequest(
    bool IsResolved);

public sealed record ProjectWorkspaceDto(
    ProjectSummaryDto Project,
    IReadOnlyList<ModelRootDto> ModelRoots,
    IReadOnlyList<PackageDto> Packages,
    IReadOnlyList<ModelElementDto> Elements,
    IReadOnlyList<ModelRelationshipDto> Relationships,
    IReadOnlyList<DiagramViewDto> Views,
    IReadOnlyList<CommentDto>? Comments = null,
    IReadOnlyList<MentionableUserDto>? MentionableUsers = null,
    IReadOnlyList<ProjectTeamShareDto>? TeamShares = null,
    IReadOnlyList<ProjectTeamOptionDto>? ParticipatingTeams = null,
    IReadOnlyList<AssignableOwnerDto>? AssignableOwners = null,
    IReadOnlyList<SynchronizationPointDto>? SynchronizationPoints = null,
    IReadOnlyList<ViewpointDto>? Viewpoints = null,
    Guid? TenantId = null,
    bool CanManageViewpoints = false);

/// <summary>SignalR payload sent to a user's own connections when their effective workspace role changed.</summary>
public sealed record ProjectAccessChangedEventDto(Guid ProjectId, string Role);

/// <summary>
/// Current user's effective permissions for a workspace plus the role-gated data the client must
/// (re)load or drop after a live role change. Comments/mentionable users are empty for Viewers,
/// assignable owners are empty for non-Editors.
/// </summary>
public sealed record ProjectAccessSnapshotDto(
    Guid ProjectId,
    string CurrentUserRole,
    bool CanManageProject,
    IReadOnlyList<Guid> EditableTeamIds,
    IReadOnlyList<CommentDto> Comments,
    IReadOnlyList<MentionableUserDto> MentionableUsers,
    IReadOnlyList<AssignableOwnerDto> AssignableOwners);

/// <summary>Active project member that can be assigned as personal owner (only delivered to Editors).</summary>
public sealed record AssignableOwnerDto(
    Guid UserId,
    string DisplayName,
    string Email,
    string Role);

public sealed record PresenceUserDto(
    Guid UserId,
    string DisplayName,
    string Email,
    Guid? ViewId);

// Request / Response DTOs

public sealed record CreateProjectRequest(
    string Name,
    string? Description = null,
    Guid? TeamId = null);

/// <summary>
/// Supports distinguishing omitted fields from explicit null on PATCH /projects/{projectId}.
/// </summary>
[JsonConverter(typeof(PatchProjectRequestConverter))]
public sealed class PatchProjectRequest
{
    public string? Name { get; set; }
    public string? Description { get; set; }
    public Guid? DefaultViewId { get; set; }

    [JsonIgnore]
    public bool DefaultViewIdSpecified { get; set; }
}

public sealed class PatchProjectRequestConverter : JsonConverter<PatchProjectRequest>
{
    public override PatchProjectRequest Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        using var doc = JsonDocument.ParseValue(ref reader);
        var root = doc.RootElement;
        if (root.ValueKind != JsonValueKind.Object)
        {
            throw new JsonException("Expected JSON object.");
        }

        var result = new PatchProjectRequest();

        foreach (var prop in root.EnumerateObject())
        {
            if (string.Equals(prop.Name, "name", StringComparison.OrdinalIgnoreCase))
            {
                result.Name = prop.Value.ValueKind == JsonValueKind.Null ? null : prop.Value.GetString();
            }
            else if (string.Equals(prop.Name, "description", StringComparison.OrdinalIgnoreCase))
            {
                result.Description = prop.Value.ValueKind == JsonValueKind.Null ? null : prop.Value.GetString();
            }
            else if (string.Equals(prop.Name, "defaultViewId", StringComparison.OrdinalIgnoreCase))
            {
                result.DefaultViewIdSpecified = true;
                if (prop.Value.ValueKind == JsonValueKind.Null)
                {
                    result.DefaultViewId = null;
                }
                else if (prop.Value.ValueKind == JsonValueKind.String)
                {
                    var raw = prop.Value.GetString();
                    if (string.IsNullOrWhiteSpace(raw))
                    {
                        result.DefaultViewId = null;
                    }
                    else if (Guid.TryParse(raw, out var parsed))
                    {
                        result.DefaultViewId = parsed;
                    }
                    else
                    {
                        throw new JsonException("Invalid UUID for defaultViewId.");
                    }
                }
                else
                {
                    throw new JsonException("Invalid value for defaultViewId.");
                }
            }
        }

        return result;
    }

    public override void Write(Utf8JsonWriter writer, PatchProjectRequest value, JsonSerializerOptions options)
    {
        writer.WriteStartObject();
        if (value.Name is not null) writer.WriteString("name", value.Name);
        if (value.Description is not null) writer.WriteString("description", value.Description);
        if (value.DefaultViewIdSpecified)
        {
            if (value.DefaultViewId.HasValue) writer.WriteString("defaultViewId", value.DefaultViewId.Value);
            else writer.WriteNull("defaultViewId");
        }
        writer.WriteEndObject();
    }
}

public sealed record CreateModelRootRequest(
    string Name,
    string Notation,
    int? SortOrder = null);

public sealed record CreatePackageRequest(
    Guid ModelRootId,
    Guid? ParentPackageId,
    string Name,
    string? Description = null,
    int? SortOrder = null,
    Guid? OwnerTeamId = null);

public sealed record CreateElementRequest(
    Guid PackageId,
    string ElementType,
    string? Title = null,
    string? Alias = null,
    string? Description = null,
    List<ElementTagDto>? Tags = null,
    string? Stereotype = null,
    List<string>? Attributes = null,
    List<string>? Operations = null,
    string? BpmnEventDefinition = null,
    bool? BpmnIsInterrupting = null,
    string? BpmnLoopCharacteristic = null,
    bool? BpmnIsForCompensation = null,
    bool? BpmnIsAdHoc = null,
    bool? BpmnIsExpanded = null,
    bool? BpmnIsCollection = null,
    string? BpmnDataState = null,
    string? Notes = null,
    Guid? OwnerUserId = null,
    string? ExternalUrl = null);

/// <summary>
/// Column-granular partial PATCH request for ModelElement. Distinguishes omitted fields from explicit null
/// so concurrent editors updating different properties never overwrite each other.
/// </summary>
[JsonConverter(typeof(PatchElementRequestConverter))]
public sealed class PatchElementRequest
{
    public PatchElementRequest() { }

    public PatchElementRequest(
        string? Title = null,
        string? Alias = null,
        string? Description = null,
        Guid? PackageId = null,
        string? ElementType = null,
        List<ElementTagDto>? Tags = null,
        string? Stereotype = null,
        List<string>? Attributes = null,
        List<string>? Operations = null,
        string? BpmnEventDefinition = null,
        bool? BpmnIsInterrupting = null,
        string? BpmnLoopCharacteristic = null,
        bool? BpmnIsForCompensation = null,
        bool? BpmnIsAdHoc = null,
        bool? BpmnIsExpanded = null,
        bool? BpmnIsCollection = null,
        string? BpmnDataState = null,
        string? Notes = null,
        string? ExternalUrl = null)
    {
        this.Title = Title;
        this.Alias = Alias;
        this.Description = Description;
        this.PackageId = PackageId;
        this.ElementType = ElementType;
        this.Tags = Tags;
        this.Stereotype = Stereotype;
        this.Attributes = Attributes;
        this.Operations = Operations;
        this.BpmnEventDefinition = BpmnEventDefinition;
        this.BpmnIsInterrupting = BpmnIsInterrupting;
        this.BpmnLoopCharacteristic = BpmnLoopCharacteristic;
        this.BpmnIsForCompensation = BpmnIsForCompensation;
        this.BpmnIsAdHoc = BpmnIsAdHoc;
        this.BpmnIsExpanded = BpmnIsExpanded;
        this.BpmnIsCollection = BpmnIsCollection;
        this.BpmnDataState = BpmnDataState;
        this.Notes = Notes;
        this.ExternalUrl = ExternalUrl;

        StereotypeSpecified = Stereotype is not null;
        ExternalUrlSpecified = ExternalUrl is not null;
        BpmnEventDefinitionSpecified = BpmnEventDefinition is not null;
        BpmnIsInterruptingSpecified = BpmnIsInterrupting.HasValue;
        BpmnLoopCharacteristicSpecified = BpmnLoopCharacteristic is not null;
        BpmnIsForCompensationSpecified = BpmnIsForCompensation.HasValue;
        BpmnIsAdHocSpecified = BpmnIsAdHoc.HasValue;
        BpmnIsExpandedSpecified = BpmnIsExpanded.HasValue;
        BpmnIsCollectionSpecified = BpmnIsCollection.HasValue;
        BpmnDataStateSpecified = BpmnDataState is not null;
    }

    public string? Title { get; set; }
    public string? Alias { get; set; }
    public string? Description { get; set; }
    public string? Notes { get; set; }
    public string? ExternalUrl { get; set; }
    public Guid? PackageId { get; set; }
    public string? ElementType { get; set; }
    public List<ElementTagDto>? Tags { get; set; }
    public string? Stereotype { get; set; }
    public List<string>? Attributes { get; set; }
    public List<string>? Operations { get; set; }
    public string? BpmnEventDefinition { get; set; }
    public bool? BpmnIsInterrupting { get; set; }
    public string? BpmnLoopCharacteristic { get; set; }
    public bool? BpmnIsForCompensation { get; set; }
    public bool? BpmnIsAdHoc { get; set; }
    public bool? BpmnIsExpanded { get; set; }
    public bool? BpmnIsCollection { get; set; }
    public string? BpmnDataState { get; set; }
    public Guid? OwnerUserId { get; set; }

    [JsonIgnore] public bool OwnerUserIdSpecified { get; set; }
    [JsonIgnore] public bool ExternalUrlSpecified { get; set; }
    [JsonIgnore] public bool StereotypeSpecified { get; set; }
    [JsonIgnore] public bool BpmnEventDefinitionSpecified { get; set; }
    [JsonIgnore] public bool BpmnIsInterruptingSpecified { get; set; }
    [JsonIgnore] public bool BpmnLoopCharacteristicSpecified { get; set; }
    [JsonIgnore] public bool BpmnIsForCompensationSpecified { get; set; }
    [JsonIgnore] public bool BpmnIsAdHocSpecified { get; set; }
    [JsonIgnore] public bool BpmnIsExpandedSpecified { get; set; }
    [JsonIgnore] public bool BpmnIsCollectionSpecified { get; set; }
    [JsonIgnore] public bool BpmnDataStateSpecified { get; set; }
}

public sealed record CreateRelationshipRequest(
    Guid? SourceElementId,
    Guid? TargetElementId,
    string RelationshipType,
    string? Name = null,
    string? Description = null,
    Guid? ViewId = null,
    Guid? SourceNodeId = null,
    Guid? TargetNodeId = null,
    string? SourceHandle = null,
    string? TargetHandle = null,
    List<EdgeWaypointDto>? Waypoints = null,
    string? AccessType = null,
    string? InfluenceModifier = null,
    bool? IsDirected = null,
    string? SourceMultiplicity = null,
    string? TargetMultiplicity = null,
    string? SourceRole = null,
    string? TargetRole = null,
    string? Stereotype = null,
    bool? IsDefaultFlow = null,
    string? ConditionExpression = null,
    string? CrudFlags = null,
    bool? IsSystemOfRecord = null,
    IReadOnlyList<Guid>? ExchangedObjectIds = null,
    Guid? SourceRelationshipId = null,
    Guid? TargetRelationshipId = null,
    Guid? SourceEdgeId = null,
    Guid? TargetEdgeId = null);

public sealed record CreateRelationshipResponse(
    ModelRelationshipDto Relationship,
    ViewEdgeDto? ViewEdge);

public sealed record CreateViewRequest(
    Guid PackageId,
    string Name,
    string ViewType,
    string? Description = null,
    string? Status = null,
    Guid? OwnerUserId = null,
    Guid? ViewpointId = null);

/// <summary>
/// Partial PATCH request for DiagramView. <see cref="OwnerUserIdSpecified"/> distinguishes an omitted owner
/// (keep) from an explicit <c>null</c> (clear owner).
/// </summary>
[JsonConverter(typeof(PatchViewRequestConverter))]
public sealed class PatchViewRequest
{
    public PatchViewRequest() { }

    public PatchViewRequest(
        string? Name = null,
        string? Description = null,
        Guid? PackageId = null,
        int? SortOrder = null,
        string? Status = null,
        bool? IsLocked = null)
    {
        this.Name = Name;
        this.Description = Description;
        this.PackageId = PackageId;
        this.SortOrder = SortOrder;
        this.Status = Status;
        this.IsLocked = IsLocked;
    }

    public string? Name { get; set; }
    public string? Description { get; set; }
    public Guid? PackageId { get; set; }
    public int? SortOrder { get; set; }
    public string? Status { get; set; }
    public bool? IsLocked { get; set; }
    public Guid? OwnerUserId { get; set; }
    [JsonIgnore] public bool OwnerUserIdSpecified { get; set; }
    public Guid? ViewpointId { get; set; }
    [JsonIgnore] public bool ViewpointIdSpecified { get; set; }
}

public sealed class PatchViewRequestConverter : JsonConverter<PatchViewRequest>
{
    public override PatchViewRequest Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        using var doc = JsonDocument.ParseValue(ref reader);
        var root = doc.RootElement;
        if (root.ValueKind != JsonValueKind.Object)
        {
            throw new JsonException("Expected JSON object.");
        }

        var result = new PatchViewRequest();
        foreach (var prop in root.EnumerateObject())
        {
            var v = prop.Value;
            if (string.Equals(prop.Name, "name", StringComparison.OrdinalIgnoreCase))
            {
                result.Name = v.ValueKind == JsonValueKind.Null ? null : v.GetString();
            }
            else if (string.Equals(prop.Name, "description", StringComparison.OrdinalIgnoreCase))
            {
                result.Description = v.ValueKind == JsonValueKind.Null ? null : v.GetString();
            }
            else if (string.Equals(prop.Name, "packageId", StringComparison.OrdinalIgnoreCase))
            {
                result.PackageId = PatchJson.ReadNullableGuid(v, "packageId");
            }
            else if (string.Equals(prop.Name, "sortOrder", StringComparison.OrdinalIgnoreCase))
            {
                if (v.ValueKind == JsonValueKind.Null) result.SortOrder = null;
                else if (v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out var i)) result.SortOrder = i;
                else throw new JsonException("Invalid value for sortOrder.");
            }
            else if (string.Equals(prop.Name, "status", StringComparison.OrdinalIgnoreCase))
            {
                result.Status = v.ValueKind == JsonValueKind.Null ? null : v.GetString();
            }
            else if (string.Equals(prop.Name, "isLocked", StringComparison.OrdinalIgnoreCase))
            {
                if (v.ValueKind == JsonValueKind.Null) result.IsLocked = null;
                else if (v.ValueKind is JsonValueKind.True or JsonValueKind.False) result.IsLocked = v.GetBoolean();
                else throw new JsonException("Invalid value for isLocked.");
            }
            else if (string.Equals(prop.Name, "viewpointId", StringComparison.OrdinalIgnoreCase))
            {
                result.ViewpointIdSpecified = true;
                result.ViewpointId = PatchJson.ReadNullableGuid(v, "viewpointId");
            }
            else if (string.Equals(prop.Name, "ownerUserId", StringComparison.OrdinalIgnoreCase))
            {
                result.OwnerUserIdSpecified = true;
                result.OwnerUserId = PatchJson.ReadNullableGuid(v, "ownerUserId");
            }
        }

        return result;
    }

    public override void Write(Utf8JsonWriter writer, PatchViewRequest value, JsonSerializerOptions options)
    {
        writer.WriteStartObject();
        if (value.Name is not null) writer.WriteString("name", value.Name);
        if (value.Description is not null) writer.WriteString("description", value.Description);
        if (value.PackageId.HasValue) writer.WriteString("packageId", value.PackageId.Value);
        if (value.SortOrder.HasValue) writer.WriteNumber("sortOrder", value.SortOrder.Value);
        if (value.Status is not null) writer.WriteString("status", value.Status);
        if (value.IsLocked.HasValue) writer.WriteBoolean("isLocked", value.IsLocked.Value);
        PatchJson.WriteNullableGuid(writer, "ownerUserId", value.OwnerUserIdSpecified, value.OwnerUserId);
        PatchJson.WriteNullableGuid(writer, "viewpointId", value.ViewpointIdSpecified, value.ViewpointId);
        writer.WriteEndObject();
    }
}

internal static class PatchJson
{
    public static Guid? ReadNullableGuid(JsonElement value, string fieldName)
    {
        if (value.ValueKind == JsonValueKind.Null) return null;
        if (value.ValueKind == JsonValueKind.String)
        {
            var raw = value.GetString();
            if (string.IsNullOrWhiteSpace(raw)) return null;
            if (Guid.TryParse(raw, out var g)) return g;
        }

        throw new JsonException($"Invalid UUID for {fieldName}.");
    }

    public static void WriteNullableGuid(Utf8JsonWriter writer, string name, bool specified, Guid? value)
    {
        if (!specified) return;
        if (value.HasValue) writer.WriteString(name, value.Value);
        else writer.WriteNull(name);
    }
}

public sealed record DuplicateViewRequest(
    string? Name = null,
    Guid? PackageId = null);

public sealed record ReorderTreeItemsRequest(
    string ItemType,
    IReadOnlyList<Guid> OrderedIds,
    Guid? TargetPackageId = null,
    Guid? TargetModelRootId = null);

public sealed record TreeReorderedEventDto(
    Guid ProjectId,
    string ItemType,
    Guid? TargetPackageId,
    Guid? TargetModelRootId,
    IReadOnlyList<Guid> OrderedIds);

public sealed record CreateElementAndNodeRequest(
    Guid PackageId,
    string ElementType,
    string? Title = null,
    string? Alias = null,
    string? Description = null,
    List<ElementTagDto>? Tags = null,
    double X = 100,
    double Y = 100,
    double? Width = null,
    double? Height = null,
    string? Stereotype = null,
    List<string>? Attributes = null,
    List<string>? Operations = null,
    Guid? ParentNodeId = null,
    string? BpmnEventDefinition = null,
    bool? BpmnIsInterrupting = null,
    string? BpmnLoopCharacteristic = null,
    bool? BpmnIsForCompensation = null,
    bool? BpmnIsAdHoc = null,
    bool? BpmnIsExpanded = null,
    bool? BpmnIsCollection = null,
    string? BpmnDataState = null,
    string? Notes = null,
    string? ExternalUrl = null);

public sealed record CreateElementAndNodeResponse(
    ModelElementDto Element,
    ViewNodeDto Node);

public sealed record AddViewNodeRequest(
    Guid ElementId,
    double X,
    double Y,
    double? Width = null,
    double? Height = null,
    bool? AutoConnectExistingRelationships = true,
    Guid? ParentNodeId = null,
    Guid? Id = null);

public sealed record AddViewNodeResponse(
    ViewNodeDto Node,
    IReadOnlyList<ViewEdgeDto> AddedEdges);

[JsonConverter(typeof(PatchViewNodePositionRequestConverter))]
public sealed class PatchViewNodePositionRequest
{
    public PatchViewNodePositionRequest() { }

    public PatchViewNodePositionRequest(
        double X,
        double Y,
        double? Width = null,
        double? Height = null,
        Guid? ParentNodeId = null,
        bool ParentNodeIdSpecified = false)
    {
        this.X = X;
        this.Y = Y;
        this.Width = Width;
        this.Height = Height;
        this.ParentNodeId = ParentNodeId;
        this.ParentNodeIdSpecified = ParentNodeIdSpecified || ParentNodeId.HasValue;
    }

    public double X { get; set; }
    public double Y { get; set; }
    public double? Width { get; set; }
    public double? Height { get; set; }
    public Guid? ParentNodeId { get; set; }

    [JsonIgnore]
    public bool ParentNodeIdSpecified { get; set; }
}

public sealed record AddViewEdgeRequest(
    Guid RelationshipId,
    Guid? SourceNodeId,
    Guid? TargetNodeId,
    string? SourceHandle = null,
    string? TargetHandle = null,
    List<EdgeWaypointDto>? Waypoints = null,
    Guid? Id = null,
    Guid? SourceEdgeId = null,
    Guid? TargetEdgeId = null);

/// <summary>
/// Supports distinguishing omitted fields from explicit null on PATCH /views/{viewId}/edges/{edgeId}.
/// </summary>
public sealed class PatchViewEdgeRequest
{
    public string? SourceHandle { get; set; }
    public string? TargetHandle { get; set; }
    public List<EdgeWaypointDto>? Waypoints { get; set; }

    [JsonIgnore]
    public bool SourceHandleSpecified { get; set; }

    [JsonIgnore]
    public bool TargetHandleSpecified { get; set; }

    [JsonIgnore]
    public bool WaypointsSpecified { get; set; }
}

public sealed class PatchViewEdgeRequestConverter : JsonConverter<PatchViewEdgeRequest>
{
    public override PatchViewEdgeRequest Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        using var doc = JsonDocument.ParseValue(ref reader);
        var root = doc.RootElement;
        if (root.ValueKind != JsonValueKind.Object)
        {
            throw new JsonException("Expected JSON object.");
        }

        var result = new PatchViewEdgeRequest();

        foreach (var prop in root.EnumerateObject())
        {
            if (string.Equals(prop.Name, "sourceHandle", StringComparison.OrdinalIgnoreCase))
            {
                result.SourceHandleSpecified = true;
                if (prop.Value.ValueKind == JsonValueKind.Null)
                {
                    result.SourceHandle = null;
                }
                else if (prop.Value.ValueKind == JsonValueKind.String)
                {
                    var val = prop.Value.GetString();
                    result.SourceHandle = string.IsNullOrWhiteSpace(val) ? null : val;
                }
                else
                {
                    throw new JsonException("Invalid value for sourceHandle.");
                }
            }
            else if (string.Equals(prop.Name, "targetHandle", StringComparison.OrdinalIgnoreCase))
            {
                result.TargetHandleSpecified = true;
                if (prop.Value.ValueKind == JsonValueKind.Null)
                {
                    result.TargetHandle = null;
                }
                else if (prop.Value.ValueKind == JsonValueKind.String)
                {
                    var val = prop.Value.GetString();
                    result.TargetHandle = string.IsNullOrWhiteSpace(val) ? null : val;
                }
                else
                {
                    throw new JsonException("Invalid value for targetHandle.");
                }
            }
            else if (string.Equals(prop.Name, "waypoints", StringComparison.OrdinalIgnoreCase))
            {
                result.WaypointsSpecified = true;
                if (prop.Value.ValueKind == JsonValueKind.Null)
                {
                    result.Waypoints = new List<EdgeWaypointDto>();
                }
                else if (prop.Value.ValueKind == JsonValueKind.Array)
                {
                    var waypoints = new List<EdgeWaypointDto>();
                    foreach (var item in prop.Value.EnumerateArray())
                    {
                        if (item.ValueKind != JsonValueKind.Object ||
                            !item.TryGetProperty("x", out var xProp) ||
                            !item.TryGetProperty("y", out var yProp) ||
                            xProp.ValueKind != JsonValueKind.Number ||
                            yProp.ValueKind != JsonValueKind.Number)
                        {
                            throw new JsonException("Each waypoint must be an object with numeric x and y properties.");
                        }

                        waypoints.Add(new EdgeWaypointDto(xProp.GetDouble(), yProp.GetDouble()));
                    }

                    result.Waypoints = waypoints;
                }
                else
                {
                    throw new JsonException("Invalid value for waypoints.");
                }
            }
        }

        return result;
    }

    public override void Write(Utf8JsonWriter writer, PatchViewEdgeRequest value, JsonSerializerOptions options)
    {
        writer.WriteStartObject();
        if (value.SourceHandleSpecified)
        {
            if (value.SourceHandle is not null) writer.WriteString("sourceHandle", value.SourceHandle);
            else writer.WriteNull("sourceHandle");
        }
        if (value.TargetHandleSpecified)
        {
            if (value.TargetHandle is not null) writer.WriteString("targetHandle", value.TargetHandle);
            else writer.WriteNull("targetHandle");
        }
        if (value.WaypointsSpecified)
        {
            writer.WritePropertyName("waypoints");
            if (value.Waypoints is null)
            {
                writer.WriteNullValue();
            }
            else
            {
                writer.WriteStartArray();
                foreach (var wp in value.Waypoints)
                {
                    writer.WriteStartObject();
                    writer.WriteNumber("x", wp.X);
                    writer.WriteNumber("y", wp.Y);
                    writer.WriteEndObject();
                }
                writer.WriteEndArray();
            }
        }
        writer.WriteEndObject();
    }
}

/// <summary>
/// Supports distinguishing omitted fields from explicit null on PATCH /packages/{id}.
/// </summary>
public sealed class PatchPackageRequest
{
    public string? Name { get; set; }
    public string? Description { get; set; }
    public Guid? ParentPackageId { get; set; }
    public Guid? OwnerTeamId { get; set; }

    [JsonIgnore]
    public bool ParentPackageIdSpecified { get; set; }

    [JsonIgnore]
    public bool OwnerTeamIdSpecified { get; set; }
}

public sealed class PatchPackageRequestConverter : JsonConverter<PatchPackageRequest>
{
    public override PatchPackageRequest Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        using var doc = JsonDocument.ParseValue(ref reader);
        var root = doc.RootElement;
        if (root.ValueKind != JsonValueKind.Object)
        {
            throw new JsonException("Expected JSON object.");
        }

        var result = new PatchPackageRequest();

        foreach (var prop in root.EnumerateObject())
        {
            if (string.Equals(prop.Name, "name", StringComparison.OrdinalIgnoreCase))
            {
                result.Name = prop.Value.ValueKind == JsonValueKind.Null ? null : prop.Value.GetString();
            }
            else if (string.Equals(prop.Name, "description", StringComparison.OrdinalIgnoreCase))
            {
                result.Description = prop.Value.ValueKind == JsonValueKind.Null ? null : prop.Value.GetString();
            }
            else if (string.Equals(prop.Name, "parentPackageId", StringComparison.OrdinalIgnoreCase))
            {
                result.ParentPackageIdSpecified = true;
                if (prop.Value.ValueKind == JsonValueKind.Null)
                {
                    result.ParentPackageId = null;
                }
                else if (prop.Value.ValueKind == JsonValueKind.String && Guid.TryParse(prop.Value.GetString(), out var parsed))
                {
                    result.ParentPackageId = parsed;
                }
                else
                {
                    throw new JsonException("Invalid UUID for parentPackageId.");
                }
            }
            else if (string.Equals(prop.Name, "ownerTeamId", StringComparison.OrdinalIgnoreCase))
            {
                result.OwnerTeamIdSpecified = true;
                if (prop.Value.ValueKind == JsonValueKind.Null)
                {
                    result.OwnerTeamId = null;
                }
                else if (prop.Value.ValueKind == JsonValueKind.String)
                {
                    var raw = prop.Value.GetString();
                    if (string.IsNullOrWhiteSpace(raw))
                    {
                        result.OwnerTeamId = null;
                    }
                    else if (Guid.TryParse(raw, out var parsedOwner))
                    {
                        result.OwnerTeamId = parsedOwner;
                    }
                    else
                    {
                        throw new JsonException("Invalid UUID for ownerTeamId.");
                    }
                }
                else
                {
                    throw new JsonException("Invalid value for ownerTeamId.");
                }
            }
        }

        return result;
    }

    public override void Write(Utf8JsonWriter writer, PatchPackageRequest value, JsonSerializerOptions options)
    {
        writer.WriteStartObject();
        if (value.Name is not null) writer.WriteString("name", value.Name);
        if (value.Description is not null) writer.WriteString("description", value.Description);
        if (value.ParentPackageIdSpecified)
        {
            if (value.ParentPackageId.HasValue) writer.WriteString("parentPackageId", value.ParentPackageId.Value);
            else writer.WriteNull("parentPackageId");
        }
        if (value.OwnerTeamIdSpecified)
        {
            if (value.OwnerTeamId.HasValue) writer.WriteString("ownerTeamId", value.OwnerTeamId.Value);
            else writer.WriteNull("ownerTeamId");
        }
        writer.WriteEndObject();
    }
}

/// <summary>
/// Supports distinguishing omitted fields from explicit null on PATCH /relationships/{relationshipId}.
/// </summary>
public sealed class PatchRelationshipRequest
{
    public string? RelationshipType { get; set; }
    public string? Name { get; set; }
    public string? Description { get; set; }
    public string? AccessType { get; set; }
    public string? InfluenceModifier { get; set; }
    public bool? IsDirected { get; set; }
    public string? SourceMultiplicity { get; set; }
    public string? TargetMultiplicity { get; set; }
    public string? SourceRole { get; set; }
    public string? TargetRole { get; set; }
    public string? Stereotype { get; set; }
    public bool? IsDefaultFlow { get; set; }
    public string? ConditionExpression { get; set; }
    public string? CrudFlags { get; set; }
    public bool IsSystemOfRecord { get; set; }
    public IReadOnlyList<Guid>? ExchangedObjectIds { get; set; }

    [JsonIgnore]
    public bool CrudFlagsSpecified { get; set; }

    [JsonIgnore]
    public bool IsSystemOfRecordSpecified { get; set; }

    [JsonIgnore]
    public bool ExchangedObjectIdsSpecified { get; set; }

    [JsonIgnore]
    public bool AccessTypeSpecified { get; set; }

    [JsonIgnore]
    public bool InfluenceModifierSpecified { get; set; }

    [JsonIgnore]
    public bool IsDirectedSpecified { get; set; }

    [JsonIgnore]
    public bool SourceMultiplicitySpecified { get; set; }

    [JsonIgnore]
    public bool TargetMultiplicitySpecified { get; set; }

    [JsonIgnore]
    public bool SourceRoleSpecified { get; set; }

    [JsonIgnore]
    public bool TargetRoleSpecified { get; set; }

    [JsonIgnore]
    public bool StereotypeSpecified { get; set; }

    [JsonIgnore]
    public bool IsDefaultFlowSpecified { get; set; }

    [JsonIgnore]
    public bool ConditionExpressionSpecified { get; set; }
}

public sealed class PatchRelationshipRequestConverter : JsonConverter<PatchRelationshipRequest>
{
    private static string? ReadOptionalTrimmedString(JsonElement value, string fieldName)
    {
        if (value.ValueKind == JsonValueKind.Null) return null;
        if (value.ValueKind == JsonValueKind.String)
        {
            var s = value.GetString();
            return string.IsNullOrWhiteSpace(s) ? null : s.Trim();
        }
        throw new JsonException($"Invalid value for {fieldName}.");
    }

    public override PatchRelationshipRequest Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        using var doc = JsonDocument.ParseValue(ref reader);
        var root = doc.RootElement;
        if (root.ValueKind != JsonValueKind.Object)
        {
            throw new JsonException("Expected JSON object.");
        }

        var result = new PatchRelationshipRequest();

        foreach (var prop in root.EnumerateObject())
        {
            if (string.Equals(prop.Name, "relationshipType", StringComparison.OrdinalIgnoreCase))
            {
                result.RelationshipType = prop.Value.ValueKind == JsonValueKind.Null ? null : prop.Value.GetString();
            }
            else if (string.Equals(prop.Name, "name", StringComparison.OrdinalIgnoreCase))
            {
                result.Name = prop.Value.ValueKind == JsonValueKind.Null ? null : prop.Value.GetString();
            }
            else if (string.Equals(prop.Name, "description", StringComparison.OrdinalIgnoreCase))
            {
                result.Description = prop.Value.ValueKind == JsonValueKind.Null ? null : prop.Value.GetString();
            }
            else if (string.Equals(prop.Name, "accessType", StringComparison.OrdinalIgnoreCase))
            {
                result.AccessTypeSpecified = true;
                result.AccessType = ReadOptionalTrimmedString(prop.Value, "accessType");
            }
            else if (string.Equals(prop.Name, "influenceModifier", StringComparison.OrdinalIgnoreCase))
            {
                result.InfluenceModifierSpecified = true;
                result.InfluenceModifier = ReadOptionalTrimmedString(prop.Value, "influenceModifier");
            }
            else if (string.Equals(prop.Name, "isDirected", StringComparison.OrdinalIgnoreCase))
            {
                result.IsDirectedSpecified = true;
                if (prop.Value.ValueKind == JsonValueKind.Null)
                {
                    result.IsDirected = null;
                }
                else if (prop.Value.ValueKind is JsonValueKind.True or JsonValueKind.False)
                {
                    result.IsDirected = prop.Value.GetBoolean();
                }
                else
                {
                    throw new JsonException("Invalid value for isDirected.");
                }
            }
            else if (string.Equals(prop.Name, "sourceMultiplicity", StringComparison.OrdinalIgnoreCase))
            {
                result.SourceMultiplicitySpecified = true;
                result.SourceMultiplicity = ReadOptionalTrimmedString(prop.Value, "sourceMultiplicity");
            }
            else if (string.Equals(prop.Name, "targetMultiplicity", StringComparison.OrdinalIgnoreCase))
            {
                result.TargetMultiplicitySpecified = true;
                result.TargetMultiplicity = ReadOptionalTrimmedString(prop.Value, "targetMultiplicity");
            }
            else if (string.Equals(prop.Name, "sourceRole", StringComparison.OrdinalIgnoreCase))
            {
                result.SourceRoleSpecified = true;
                result.SourceRole = ReadOptionalTrimmedString(prop.Value, "sourceRole");
            }
            else if (string.Equals(prop.Name, "targetRole", StringComparison.OrdinalIgnoreCase))
            {
                result.TargetRoleSpecified = true;
                result.TargetRole = ReadOptionalTrimmedString(prop.Value, "targetRole");
            }
            else if (string.Equals(prop.Name, "stereotype", StringComparison.OrdinalIgnoreCase))
            {
                result.StereotypeSpecified = true;
                result.Stereotype = ReadOptionalTrimmedString(prop.Value, "stereotype");
            }
            else if (string.Equals(prop.Name, "isDefaultFlow", StringComparison.OrdinalIgnoreCase))
            {
                result.IsDefaultFlowSpecified = true;
                if (prop.Value.ValueKind == JsonValueKind.Null)
                {
                    result.IsDefaultFlow = null;
                }
                else if (prop.Value.ValueKind is JsonValueKind.True or JsonValueKind.False)
                {
                    result.IsDefaultFlow = prop.Value.GetBoolean();
                }
                else
                {
                    throw new JsonException("Invalid value for isDefaultFlow.");
                }
            }
            else if (string.Equals(prop.Name, "conditionExpression", StringComparison.OrdinalIgnoreCase))
            {
                result.ConditionExpressionSpecified = true;
                result.ConditionExpression = ReadOptionalTrimmedString(prop.Value, "conditionExpression");
            }
            else if (string.Equals(prop.Name, "crudFlags", StringComparison.OrdinalIgnoreCase))
            {
                result.CrudFlagsSpecified = true;
                result.CrudFlags = ReadOptionalTrimmedString(prop.Value, "crudFlags");
            }
            else if (string.Equals(prop.Name, "isSystemOfRecord", StringComparison.OrdinalIgnoreCase))
            {
                result.IsSystemOfRecordSpecified = true;
                if (prop.Value.ValueKind == JsonValueKind.Null) result.IsSystemOfRecord = false;
                else if (prop.Value.ValueKind is JsonValueKind.True or JsonValueKind.False) result.IsSystemOfRecord = prop.Value.GetBoolean();
                else throw new JsonException("Invalid value for isSystemOfRecord.");
            }
            else if (string.Equals(prop.Name, "exchangedObjectIds", StringComparison.OrdinalIgnoreCase))
            {
                result.ExchangedObjectIdsSpecified = true;
                if (prop.Value.ValueKind == JsonValueKind.Null)
                {
                    result.ExchangedObjectIds = Array.Empty<Guid>();
                }
                else if (prop.Value.ValueKind == JsonValueKind.Array)
                {
                    var ids = new List<Guid>();
                    foreach (var item in prop.Value.EnumerateArray())
                    {
                        if (item.ValueKind == JsonValueKind.String && Guid.TryParse(item.GetString(), out var parsed))
                        {
                            ids.Add(parsed);
                        }
                        else
                        {
                            throw new JsonException("Each entry in exchangedObjectIds must be a valid UUID string.");
                        }
                    }
                    result.ExchangedObjectIds = ids;
                }
                else
                {
                    throw new JsonException("Invalid value for exchangedObjectIds.");
                }
            }
        }

        return result;
    }

    public override void Write(Utf8JsonWriter writer, PatchRelationshipRequest value, JsonSerializerOptions options)
    {
        writer.WriteStartObject();
        if (value.RelationshipType is not null) writer.WriteString("relationshipType", value.RelationshipType);
        if (value.Name is not null) writer.WriteString("name", value.Name);
        if (value.Description is not null) writer.WriteString("description", value.Description);
        if (value.AccessTypeSpecified)
        {
            if (value.AccessType is not null) writer.WriteString("accessType", value.AccessType);
            else writer.WriteNull("accessType");
        }
        if (value.InfluenceModifierSpecified)
        {
            if (value.InfluenceModifier is not null) writer.WriteString("influenceModifier", value.InfluenceModifier);
            else writer.WriteNull("influenceModifier");
        }
        if (value.IsDirectedSpecified)
        {
            if (value.IsDirected.HasValue) writer.WriteBoolean("isDirected", value.IsDirected.Value);
            else writer.WriteNull("isDirected");
        }
        if (value.SourceMultiplicitySpecified)
        {
            if (value.SourceMultiplicity is not null) writer.WriteString("sourceMultiplicity", value.SourceMultiplicity);
            else writer.WriteNull("sourceMultiplicity");
        }
        if (value.TargetMultiplicitySpecified)
        {
            if (value.TargetMultiplicity is not null) writer.WriteString("targetMultiplicity", value.TargetMultiplicity);
            else writer.WriteNull("targetMultiplicity");
        }
        if (value.SourceRoleSpecified)
        {
            if (value.SourceRole is not null) writer.WriteString("sourceRole", value.SourceRole);
            else writer.WriteNull("sourceRole");
        }
        if (value.TargetRoleSpecified)
        {
            if (value.TargetRole is not null) writer.WriteString("targetRole", value.TargetRole);
            else writer.WriteNull("targetRole");
        }
        if (value.StereotypeSpecified)
        {
            if (value.Stereotype is not null) writer.WriteString("stereotype", value.Stereotype);
            else writer.WriteNull("stereotype");
        }
        if (value.IsDefaultFlowSpecified)
        {
            if (value.IsDefaultFlow.HasValue) writer.WriteBoolean("isDefaultFlow", value.IsDefaultFlow.Value);
            else writer.WriteNull("isDefaultFlow");
        }
        if (value.ConditionExpressionSpecified)
        {
            if (value.ConditionExpression is not null) writer.WriteString("conditionExpression", value.ConditionExpression);
            else writer.WriteNull("conditionExpression");
        }
        if (value.CrudFlagsSpecified)
        {
            if (value.CrudFlags is not null) writer.WriteString("crudFlags", value.CrudFlags);
            else writer.WriteNull("crudFlags");
        }
        if (value.IsSystemOfRecordSpecified)
        {
            writer.WriteBoolean("isSystemOfRecord", value.IsSystemOfRecord);
        }
        if (value.ExchangedObjectIdsSpecified)
        {
            writer.WritePropertyName("exchangedObjectIds");
            if (value.ExchangedObjectIds is null)
            {
                writer.WriteNullValue();
            }
            else
            {
                writer.WriteStartArray();
                foreach (var id in value.ExchangedObjectIds)
                {
                    writer.WriteStringValue(id);
                }
                writer.WriteEndArray();
            }
        }
        writer.WriteEndObject();
    }
}

public sealed class PatchElementRequestConverter : JsonConverter<PatchElementRequest>
{
    private static string? ReadOptionalTrimmedString(JsonElement value, string fieldName)
    {
        if (value.ValueKind == JsonValueKind.Null) return null;
        if (value.ValueKind == JsonValueKind.String)
        {
            var s = value.GetString();
            return string.IsNullOrWhiteSpace(s) ? null : s.Trim();
        }
        throw new JsonException($"Invalid value for {fieldName}.");
    }

    private static bool? ReadOptionalBool(JsonElement value, string fieldName)
    {
        if (value.ValueKind == JsonValueKind.Null) return null;
        if (value.ValueKind is JsonValueKind.True or JsonValueKind.False) return value.GetBoolean();
        throw new JsonException($"Invalid value for {fieldName}.");
    }

    public override PatchElementRequest Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        using var doc = JsonDocument.ParseValue(ref reader);
        var root = doc.RootElement;
        if (root.ValueKind != JsonValueKind.Object)
        {
            throw new JsonException("Expected JSON object.");
        }

        var result = new PatchElementRequest();

        foreach (var prop in root.EnumerateObject())
        {
            if (string.Equals(prop.Name, "title", StringComparison.OrdinalIgnoreCase))
            {
                result.Title = prop.Value.ValueKind == JsonValueKind.Null ? null : prop.Value.GetString();
            }
            else if (string.Equals(prop.Name, "alias", StringComparison.OrdinalIgnoreCase))
            {
                result.Alias = prop.Value.ValueKind == JsonValueKind.Null ? null : prop.Value.GetString();
            }
            else if (string.Equals(prop.Name, "description", StringComparison.OrdinalIgnoreCase))
            {
                result.Description = prop.Value.ValueKind == JsonValueKind.Null ? null : prop.Value.GetString();
            }
            else if (string.Equals(prop.Name, "notes", StringComparison.OrdinalIgnoreCase))
            {
                result.Notes = prop.Value.ValueKind == JsonValueKind.Null ? null : prop.Value.GetString();
            }
            else if (string.Equals(prop.Name, "externalUrl", StringComparison.OrdinalIgnoreCase))
            {
                result.ExternalUrlSpecified = true;
                result.ExternalUrl = ReadOptionalTrimmedString(prop.Value, "externalUrl");
            }
            else if (string.Equals(prop.Name, "packageId", StringComparison.OrdinalIgnoreCase))
            {
                if (prop.Value.ValueKind == JsonValueKind.Null) result.PackageId = null;
                else if (prop.Value.ValueKind == JsonValueKind.String && Guid.TryParse(prop.Value.GetString(), out var g)) result.PackageId = g;
                else throw new JsonException("Invalid UUID for packageId.");
            }
            else if (string.Equals(prop.Name, "elementType", StringComparison.OrdinalIgnoreCase))
            {
                result.ElementType = prop.Value.ValueKind == JsonValueKind.Null ? null : prop.Value.GetString();
            }
            else if (string.Equals(prop.Name, "tags", StringComparison.OrdinalIgnoreCase))
            {
                if (prop.Value.ValueKind == JsonValueKind.Null) result.Tags = null;
                else result.Tags = prop.Value.Deserialize<List<ElementTagDto>>(options);
            }
            else if (string.Equals(prop.Name, "stereotype", StringComparison.OrdinalIgnoreCase))
            {
                result.StereotypeSpecified = true;
                result.Stereotype = ReadOptionalTrimmedString(prop.Value, "stereotype");
            }
            else if (string.Equals(prop.Name, "attributes", StringComparison.OrdinalIgnoreCase))
            {
                if (prop.Value.ValueKind == JsonValueKind.Null) result.Attributes = new List<string>();
                else result.Attributes = prop.Value.Deserialize<List<string>>(options);
            }
            else if (string.Equals(prop.Name, "operations", StringComparison.OrdinalIgnoreCase))
            {
                if (prop.Value.ValueKind == JsonValueKind.Null) result.Operations = new List<string>();
                else result.Operations = prop.Value.Deserialize<List<string>>(options);
            }
            else if (string.Equals(prop.Name, "bpmnEventDefinition", StringComparison.OrdinalIgnoreCase))
            {
                result.BpmnEventDefinitionSpecified = true;
                result.BpmnEventDefinition = ReadOptionalTrimmedString(prop.Value, "bpmnEventDefinition");
            }
            else if (string.Equals(prop.Name, "bpmnIsInterrupting", StringComparison.OrdinalIgnoreCase))
            {
                result.BpmnIsInterruptingSpecified = true;
                result.BpmnIsInterrupting = ReadOptionalBool(prop.Value, "bpmnIsInterrupting");
            }
            else if (string.Equals(prop.Name, "bpmnLoopCharacteristic", StringComparison.OrdinalIgnoreCase))
            {
                result.BpmnLoopCharacteristicSpecified = true;
                result.BpmnLoopCharacteristic = ReadOptionalTrimmedString(prop.Value, "bpmnLoopCharacteristic");
            }
            else if (string.Equals(prop.Name, "bpmnIsForCompensation", StringComparison.OrdinalIgnoreCase))
            {
                result.BpmnIsForCompensationSpecified = true;
                result.BpmnIsForCompensation = ReadOptionalBool(prop.Value, "bpmnIsForCompensation");
            }
            else if (string.Equals(prop.Name, "bpmnIsAdHoc", StringComparison.OrdinalIgnoreCase))
            {
                result.BpmnIsAdHocSpecified = true;
                result.BpmnIsAdHoc = ReadOptionalBool(prop.Value, "bpmnIsAdHoc");
            }
            else if (string.Equals(prop.Name, "bpmnIsExpanded", StringComparison.OrdinalIgnoreCase))
            {
                result.BpmnIsExpandedSpecified = true;
                result.BpmnIsExpanded = ReadOptionalBool(prop.Value, "bpmnIsExpanded");
            }
            else if (string.Equals(prop.Name, "bpmnIsCollection", StringComparison.OrdinalIgnoreCase))
            {
                result.BpmnIsCollectionSpecified = true;
                result.BpmnIsCollection = ReadOptionalBool(prop.Value, "bpmnIsCollection");
            }
            else if (string.Equals(prop.Name, "bpmnDataState", StringComparison.OrdinalIgnoreCase))
            {
                result.BpmnDataStateSpecified = true;
                result.BpmnDataState = ReadOptionalTrimmedString(prop.Value, "bpmnDataState");
            }
            else if (string.Equals(prop.Name, "ownerUserId", StringComparison.OrdinalIgnoreCase))
            {
                result.OwnerUserIdSpecified = true;
                result.OwnerUserId = PatchJson.ReadNullableGuid(prop.Value, "ownerUserId");
            }
        }

        return result;
    }

    public override void Write(Utf8JsonWriter writer, PatchElementRequest value, JsonSerializerOptions options)
    {
        writer.WriteStartObject();
        if (value.Title is not null) writer.WriteString("title", value.Title);
        if (value.Alias is not null) writer.WriteString("alias", value.Alias);
        if (value.Description is not null) writer.WriteString("description", value.Description);
        if (value.Notes is not null) writer.WriteString("notes", value.Notes);
        if (value.ExternalUrlSpecified)
        {
            if (value.ExternalUrl is not null) writer.WriteString("externalUrl", value.ExternalUrl);
            else writer.WriteNull("externalUrl");
        }
        if (value.PackageId.HasValue) writer.WriteString("packageId", value.PackageId.Value);
        if (value.ElementType is not null) writer.WriteString("elementType", value.ElementType);
        if (value.Tags is not null)
        {
            writer.WritePropertyName("tags");
            JsonSerializer.Serialize(writer, value.Tags, options);
        }
        if (value.StereotypeSpecified)
        {
            if (value.Stereotype is not null) writer.WriteString("stereotype", value.Stereotype);
            else writer.WriteNull("stereotype");
        }
        if (value.Attributes is not null)
        {
            writer.WritePropertyName("attributes");
            JsonSerializer.Serialize(writer, value.Attributes, options);
        }
        if (value.Operations is not null)
        {
            writer.WritePropertyName("operations");
            JsonSerializer.Serialize(writer, value.Operations, options);
        }
        if (value.BpmnEventDefinitionSpecified)
        {
            if (value.BpmnEventDefinition is not null) writer.WriteString("bpmnEventDefinition", value.BpmnEventDefinition);
            else writer.WriteNull("bpmnEventDefinition");
        }
        if (value.BpmnIsInterruptingSpecified)
        {
            if (value.BpmnIsInterrupting.HasValue) writer.WriteBoolean("bpmnIsInterrupting", value.BpmnIsInterrupting.Value);
            else writer.WriteNull("bpmnIsInterrupting");
        }
        if (value.BpmnLoopCharacteristicSpecified)
        {
            if (value.BpmnLoopCharacteristic is not null) writer.WriteString("bpmnLoopCharacteristic", value.BpmnLoopCharacteristic);
            else writer.WriteNull("bpmnLoopCharacteristic");
        }
        if (value.BpmnIsForCompensationSpecified)
        {
            if (value.BpmnIsForCompensation.HasValue) writer.WriteBoolean("bpmnIsForCompensation", value.BpmnIsForCompensation.Value);
            else writer.WriteNull("bpmnIsForCompensation");
        }
        if (value.BpmnIsAdHocSpecified)
        {
            if (value.BpmnIsAdHoc.HasValue) writer.WriteBoolean("bpmnIsAdHoc", value.BpmnIsAdHoc.Value);
            else writer.WriteNull("bpmnIsAdHoc");
        }
        if (value.BpmnIsExpandedSpecified)
        {
            if (value.BpmnIsExpanded.HasValue) writer.WriteBoolean("bpmnIsExpanded", value.BpmnIsExpanded.Value);
            else writer.WriteNull("bpmnIsExpanded");
        }
        if (value.BpmnIsCollectionSpecified)
        {
            if (value.BpmnIsCollection.HasValue) writer.WriteBoolean("bpmnIsCollection", value.BpmnIsCollection.Value);
            else writer.WriteNull("bpmnIsCollection");
        }
        if (value.BpmnDataStateSpecified)
        {
            if (value.BpmnDataState is not null) writer.WriteString("bpmnDataState", value.BpmnDataState);
            else writer.WriteNull("bpmnDataState");
        }
        PatchJson.WriteNullableGuid(writer, "ownerUserId", value.OwnerUserIdSpecified, value.OwnerUserId);
        writer.WriteEndObject();
    }
}

public sealed class PatchViewNodePositionRequestConverter : JsonConverter<PatchViewNodePositionRequest>
{
    public override PatchViewNodePositionRequest Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        using var doc = JsonDocument.ParseValue(ref reader);
        var root = doc.RootElement;
        if (root.ValueKind != JsonValueKind.Object)
        {
            throw new JsonException("Expected JSON object.");
        }

        var result = new PatchViewNodePositionRequest();

        foreach (var prop in root.EnumerateObject())
        {
            if (string.Equals(prop.Name, "x", StringComparison.OrdinalIgnoreCase))
            {
                result.X = prop.Value.GetDouble();
            }
            else if (string.Equals(prop.Name, "y", StringComparison.OrdinalIgnoreCase))
            {
                result.Y = prop.Value.GetDouble();
            }
            else if (string.Equals(prop.Name, "width", StringComparison.OrdinalIgnoreCase))
            {
                result.Width = prop.Value.ValueKind == JsonValueKind.Null ? null : prop.Value.GetDouble();
            }
            else if (string.Equals(prop.Name, "height", StringComparison.OrdinalIgnoreCase))
            {
                result.Height = prop.Value.ValueKind == JsonValueKind.Null ? null : prop.Value.GetDouble();
            }
            else if (string.Equals(prop.Name, "parentNodeId", StringComparison.OrdinalIgnoreCase))
            {
                result.ParentNodeIdSpecified = true;
                if (prop.Value.ValueKind == JsonValueKind.Null)
                {
                    result.ParentNodeId = null;
                }
                else if (prop.Value.ValueKind == JsonValueKind.String && Guid.TryParse(prop.Value.GetString(), out var g))
                {
                    result.ParentNodeId = g;
                }
                else
                {
                    throw new JsonException("Invalid UUID for parentNodeId.");
                }
            }
        }

        return result;
    }

    public override void Write(Utf8JsonWriter writer, PatchViewNodePositionRequest value, JsonSerializerOptions options)
    {
        writer.WriteStartObject();
        writer.WriteNumber("x", value.X);
        writer.WriteNumber("y", value.Y);
        if (value.Width.HasValue) writer.WriteNumber("width", value.Width.Value);
        if (value.Height.HasValue) writer.WriteNumber("height", value.Height.Value);
        if (value.ParentNodeIdSpecified)
        {
            if (value.ParentNodeId.HasValue) writer.WriteString("parentNodeId", value.ParentNodeId.Value);
            else writer.WriteNull("parentNodeId");
        }
        writer.WriteEndObject();
    }
}
