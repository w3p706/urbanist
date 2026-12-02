using System.Text.Json;
using System.Text.Json.Serialization;

namespace EaTool.Api.Contracts;

public sealed record SynchronizationPointCriterionDto(
    Guid Id,
    Guid SynchronizationPointId,
    string Condition,
    Guid? ResponsibleTeamId,
    string? ResponsibleTeamName,
    Guid? ResponsibleUserId,
    string? ResponsibleUserDisplayName,
    string ResponsibleName,
    Guid? DeliverableElementId,
    string? DeliverableTitle,
    string AcceptanceNote,
    bool IsFulfilled,
    DateTime? ConfirmedAt,
    Guid? ConfirmedByUserId,
    string? ConfirmedByDisplayName,
    int SortOrder,
    DateTime CreatedAt,
    DateTime UpdatedAt);

public sealed record SynchronizationPointDto(
    Guid Id,
    Guid ProjectId,
    Guid ElementId,
    string ElementTitle,
    Guid SourcePlateauElementId,
    string SourcePlateauTitle,
    Guid TargetPlateauElementId,
    string TargetPlateauTitle,
    DateOnly? TargetDate,
    Guid? ApproverUserId,
    string? ApproverUserDisplayName,
    string ApproverName,
    IReadOnlyList<SynchronizationPointCriterionDto> Criteria,
    DateTime CreatedAt,
    DateTime UpdatedAt,
    string? UpdatedByDisplayName);

public sealed record SynchronizationPointDeletedEventDto(Guid Id, Guid ElementId, Guid ProjectId);

/// <summary>
/// Full replace of the synchronization point master data (PUT semantics). <c>null</c> clears optional fields.
/// <see cref="Title"/> optionally renames the Implementation Event in the same request (omitted/null = keep).
/// </summary>
public sealed record UpsertSynchronizationPointRequest(
    Guid SourcePlateauElementId,
    Guid TargetPlateauElementId,
    string? TargetDate = null,
    Guid? ApproverUserId = null,
    string? ApproverName = null,
    string? Title = null);

public sealed record CreateSynchronizationPointCriterionRequest(
    string Condition,
    Guid? ResponsibleTeamId = null,
    Guid? ResponsibleUserId = null,
    string? ResponsibleName = null,
    Guid? DeliverableElementId = null,
    string? AcceptanceNote = null);

/// <summary>
/// Partial PATCH of an acceptance criterion. The <c>*Specified</c> flags distinguish omitted (keep) from explicit <c>null</c> (clear).
/// Setting one responsibility field replaces the other two (they are mutually exclusive).
/// </summary>
[JsonConverter(typeof(PatchSynchronizationPointCriterionRequestConverter))]
public sealed class PatchSynchronizationPointCriterionRequest
{
    public string? Condition { get; set; }
    public Guid? ResponsibleTeamId { get; set; }
    [JsonIgnore] public bool ResponsibleTeamIdSpecified { get; set; }
    public Guid? ResponsibleUserId { get; set; }
    [JsonIgnore] public bool ResponsibleUserIdSpecified { get; set; }
    public string? ResponsibleName { get; set; }
    [JsonIgnore] public bool ResponsibleNameSpecified { get; set; }
    public Guid? DeliverableElementId { get; set; }
    [JsonIgnore] public bool DeliverableElementIdSpecified { get; set; }
    public string? AcceptanceNote { get; set; }
    [JsonIgnore] public bool AcceptanceNoteSpecified { get; set; }
    public int? SortOrder { get; set; }

    [JsonIgnore]
    public bool ResponsibilitySpecified => ResponsibleTeamIdSpecified || ResponsibleUserIdSpecified || ResponsibleNameSpecified;
}

public sealed class PatchSynchronizationPointCriterionRequestConverter : JsonConverter<PatchSynchronizationPointCriterionRequest>
{
    public override PatchSynchronizationPointCriterionRequest Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        using var doc = JsonDocument.ParseValue(ref reader);
        var root = doc.RootElement;
        if (root.ValueKind != JsonValueKind.Object)
        {
            throw new JsonException("Expected JSON object.");
        }

        var result = new PatchSynchronizationPointCriterionRequest();
        foreach (var prop in root.EnumerateObject())
        {
            var v = prop.Value;
            static string? ReadString(JsonElement e, string name) => e.ValueKind switch
            {
                JsonValueKind.Null => null,
                JsonValueKind.String => e.GetString(),
                _ => throw new JsonException($"Invalid value for {name}.")
            };

            if (string.Equals(prop.Name, "condition", StringComparison.OrdinalIgnoreCase))
            {
                result.Condition = ReadString(v, "condition");
            }
            else if (string.Equals(prop.Name, "responsibleTeamId", StringComparison.OrdinalIgnoreCase))
            {
                result.ResponsibleTeamIdSpecified = true;
                result.ResponsibleTeamId = PatchJson.ReadNullableGuid(v, "responsibleTeamId");
            }
            else if (string.Equals(prop.Name, "responsibleUserId", StringComparison.OrdinalIgnoreCase))
            {
                result.ResponsibleUserIdSpecified = true;
                result.ResponsibleUserId = PatchJson.ReadNullableGuid(v, "responsibleUserId");
            }
            else if (string.Equals(prop.Name, "responsibleName", StringComparison.OrdinalIgnoreCase))
            {
                result.ResponsibleNameSpecified = true;
                result.ResponsibleName = ReadString(v, "responsibleName");
            }
            else if (string.Equals(prop.Name, "deliverableElementId", StringComparison.OrdinalIgnoreCase))
            {
                result.DeliverableElementIdSpecified = true;
                result.DeliverableElementId = PatchJson.ReadNullableGuid(v, "deliverableElementId");
            }
            else if (string.Equals(prop.Name, "acceptanceNote", StringComparison.OrdinalIgnoreCase))
            {
                result.AcceptanceNoteSpecified = true;
                result.AcceptanceNote = ReadString(v, "acceptanceNote");
            }
            else if (string.Equals(prop.Name, "sortOrder", StringComparison.OrdinalIgnoreCase))
            {
                if (v.ValueKind == JsonValueKind.Null) result.SortOrder = null;
                else if (v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out var i)) result.SortOrder = i;
                else throw new JsonException("Invalid value for sortOrder.");
            }
        }

        return result;
    }

    public override void Write(Utf8JsonWriter writer, PatchSynchronizationPointCriterionRequest value, JsonSerializerOptions options)
    {
        writer.WriteStartObject();
        if (value.Condition is not null) writer.WriteString("condition", value.Condition);
        PatchJson.WriteNullableGuid(writer, "responsibleTeamId", value.ResponsibleTeamIdSpecified, value.ResponsibleTeamId);
        PatchJson.WriteNullableGuid(writer, "responsibleUserId", value.ResponsibleUserIdSpecified, value.ResponsibleUserId);
        if (value.ResponsibleNameSpecified)
        {
            if (value.ResponsibleName is null) writer.WriteNull("responsibleName");
            else writer.WriteString("responsibleName", value.ResponsibleName);
        }
        PatchJson.WriteNullableGuid(writer, "deliverableElementId", value.DeliverableElementIdSpecified, value.DeliverableElementId);
        if (value.AcceptanceNoteSpecified)
        {
            if (value.AcceptanceNote is null) writer.WriteNull("acceptanceNote");
            else writer.WriteString("acceptanceNote", value.AcceptanceNote);
        }
        if (value.SortOrder.HasValue) writer.WriteNumber("sortOrder", value.SortOrder.Value);
        writer.WriteEndObject();
    }
}

/// <summary>Confirms (<c>true</c>) or reopens (<c>false</c>) a criterion. <see cref="AcceptanceNote"/> = null keeps the existing note.</summary>
public sealed record ConfirmSynchronizationPointCriterionRequest(bool IsFulfilled, string? AcceptanceNote = null);
