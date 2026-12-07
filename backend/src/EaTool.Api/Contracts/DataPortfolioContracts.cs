using System.Text.Json;
using System.Text.Json.Serialization;

namespace EaTool.Api.Contracts;

// =========================================================================
// Data architecture & data portfolio (Portfolio › Daten)
// =========================================================================

public static class DataConflictCodes
{
    public const string MasterConflict = "MasterConflict";
    public const string SystemOfRecordRetiring = "SystemOfRecordRetiring";
    public const string SystemOfRecordMismatch = "SystemOfRecordMismatch";
}

public static class DataPortfolioAxes
{
    public const string Applications = "applications";
    public const string Processes = "processes";

    public static bool IsValid(string? value) =>
        string.Equals(value, Applications, StringComparison.Ordinal) ||
        string.Equals(value, Processes, StringComparison.Ordinal);
}

/// <summary>An application/process that accesses a data object (direct or derived).</summary>
public sealed record DataAccessorRefDto(
    Guid ElementId,
    string Title,
    string ElementType,
    string PackagePath,
    string Flags,
    bool IsDerived,
    bool IsSystemOfRecord);

/// <summary>Artifact realizing a data object together with the nodes it is deployed on.</summary>
public sealed record DataArtifactRefDto(
    Guid ElementId,
    string Title,
    string PackagePath,
    IReadOnlyList<LinkedModelElementRefDto> Nodes);

public sealed record DataObjectPortfolioItemDto(
    Guid ElementId,
    Guid PackageId,
    string PackagePath,
    string ElementType,
    string Title,
    string Alias,
    string Description,
    bool IsCatalogReference,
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
    string? ProtectionLevel,
    Guid? OwnerUserId,
    string? OwnerDisplayName,
    Guid? StewardUserId,
    string? StewardDisplayName,
    Guid? SystemOfRecordElementId,
    string? SystemOfRecordTitle,
    bool SystemOfRecordIsExplicit,
    int WriterCount,
    int ReaderCount,
    int QualityScore,
    string QualityLevel,
    IReadOnlyList<QualityIssueDto> QualityIssues,
    IReadOnlyList<string> MissingFields,
    IReadOnlyList<string> ConflictCodes,
    DateOnly? LastReviewedAt,
    DateTime UpdatedAt,
    bool CanEdit,
    bool CanAssignSteward,
    IReadOnlyList<LinkedModelElementRefDto> RealizingDataObjects,
    IReadOnlyList<LinkedModelElementRefDto> RealizedBusinessObjects,
    IReadOnlyList<DataArtifactRefDto> Artifacts,
    IReadOnlyList<DataAccessorRefDto> Applications,
    IReadOnlyList<DataAccessorRefDto> Processes);

public sealed record DataMatrixColumnDto(
    Guid ElementId,
    string Title,
    string ElementType,
    string PackagePath,
    bool IsCatalogReference,
    bool IsRetiring,
    string? EffectiveRecommendation,
    DateOnly? EndOfLifeDate);

public sealed record CrudCellDto(
    Guid RowId,
    Guid ColumnId,
    string EffectiveFlags,
    bool IsDerived,
    bool IsExplicit,
    IReadOnlyList<Guid> RelationshipIds,
    bool IsSystemOfRecord);

public sealed record DataConflictDto(
    string Code,
    Guid ElementId,
    string ElementTitle,
    Guid? ApplicationElementId,
    string? ApplicationTitle,
    string Message);

public sealed record DataPortfolioSummaryDto(
    int TotalCount,
    int BusinessObjectCount,
    int DataObjectCount,
    int PersonalDataCount,
    int UnclassifiedCount,
    int ConflictCount,
    int MissingDataCount,
    int WithoutSystemOfRecordCount);

public sealed record DataPortfolioDto(
    string Axis,
    IReadOnlyList<DataObjectPortfolioItemDto> Items,
    IReadOnlyList<DataMatrixColumnDto> Columns,
    IReadOnlyList<CrudCellDto> Cells,
    IReadOnlyList<DataConflictDto> Conflicts,
    DataPortfolioSummaryDto Summary);

public sealed record PortfolioDataUpdatedEventDto(
    Guid ProjectId,
    Guid ElementId,
    DataObjectPortfolioItemDto? Item);

/// <summary>
/// Partial update of the data-governance attributes of a Business Object / Data Object.
/// An omitted property keeps its value; an explicit <c>null</c> clears it.
/// </summary>
[JsonConverter(typeof(PatchDataGovernanceRequestConverter))]
public sealed class PatchDataGovernanceRequest
{
    public string? Granularity { get; set; }
    [JsonIgnore] public bool GranularitySpecified { get; set; }

    public string? Classification { get; set; }
    [JsonIgnore] public bool ClassificationSpecified { get; set; }

    public bool? ContainsPersonalData { get; set; }
    [JsonIgnore] public bool ContainsPersonalDataSpecified { get; set; }

    public bool? IsSensitive { get; set; }
    [JsonIgnore] public bool IsSensitiveSpecified { get; set; }

    public string? SensitiveCategory { get; set; }
    [JsonIgnore] public bool SensitiveCategorySpecified { get; set; }

    public string? LegalBasis { get; set; }
    [JsonIgnore] public bool LegalBasisSpecified { get; set; }

    public int? RetentionMonths { get; set; }
    [JsonIgnore] public bool RetentionMonthsSpecified { get; set; }

    public string? RetentionTrigger { get; set; }
    [JsonIgnore] public bool RetentionTriggerSpecified { get; set; }

    public string? DeletionMechanism { get; set; }
    [JsonIgnore] public bool DeletionMechanismSpecified { get; set; }

    public string? Residency { get; set; }
    [JsonIgnore] public bool ResidencySpecified { get; set; }

    public string? Confidentiality { get; set; }
    [JsonIgnore] public bool ConfidentialitySpecified { get; set; }

    public string? Integrity { get; set; }
    [JsonIgnore] public bool IntegritySpecified { get; set; }

    public string? Availability { get; set; }
    [JsonIgnore] public bool AvailabilitySpecified { get; set; }

    public Guid? StewardUserId { get; set; }
    [JsonIgnore] public bool StewardUserIdSpecified { get; set; }

    public Guid? SystemOfRecordElementId { get; set; }
    [JsonIgnore] public bool SystemOfRecordElementIdSpecified { get; set; }

    public string? Justification { get; set; }

    /// <summary>True when at least one governance field was sent.</summary>
    [JsonIgnore]
    public bool HasAnyField =>
        GranularitySpecified || ClassificationSpecified || ContainsPersonalDataSpecified || IsSensitiveSpecified ||
        SensitiveCategorySpecified || LegalBasisSpecified || RetentionMonthsSpecified || RetentionTriggerSpecified ||
        DeletionMechanismSpecified || ResidencySpecified || ConfidentialitySpecified || IntegritySpecified ||
        AvailabilitySpecified || StewardUserIdSpecified || SystemOfRecordElementIdSpecified;

    /// <summary>True when any field other than <c>systemOfRecordElementId</c> was sent.</summary>
    [JsonIgnore]
    public bool HasFieldsBesidesSystemOfRecord =>
        GranularitySpecified || ClassificationSpecified || ContainsPersonalDataSpecified || IsSensitiveSpecified ||
        SensitiveCategorySpecified || LegalBasisSpecified || RetentionMonthsSpecified || RetentionTriggerSpecified ||
        DeletionMechanismSpecified || ResidencySpecified || ConfidentialitySpecified || IntegritySpecified ||
        AvailabilitySpecified || StewardUserIdSpecified;
}

public sealed class PatchDataGovernanceRequestConverter : JsonConverter<PatchDataGovernanceRequest>
{
    private static string? ReadString(JsonElement value, string field)
    {
        if (value.ValueKind == JsonValueKind.Null) return null;
        if (value.ValueKind == JsonValueKind.String)
        {
            var s = value.GetString();
            return string.IsNullOrWhiteSpace(s) ? null : s.Trim();
        }

        throw new JsonException($"Invalid value for {field}.");
    }

    private static bool? ReadBool(JsonElement value, string field)
    {
        if (value.ValueKind == JsonValueKind.Null) return null;
        if (value.ValueKind is JsonValueKind.True or JsonValueKind.False) return value.GetBoolean();
        throw new JsonException($"Invalid value for {field}.");
    }

    private static int? ReadInt(JsonElement value, string field)
    {
        if (value.ValueKind == JsonValueKind.Null) return null;
        if (value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var i)) return i;
        if (value.ValueKind == JsonValueKind.String && string.IsNullOrWhiteSpace(value.GetString())) return null;
        throw new JsonException($"Invalid value for {field}.");
    }

    public override PatchDataGovernanceRequest Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        using var doc = JsonDocument.ParseValue(ref reader);
        var root = doc.RootElement;
        if (root.ValueKind != JsonValueKind.Object)
        {
            throw new JsonException("Expected JSON object.");
        }

        var r = new PatchDataGovernanceRequest();
        foreach (var prop in root.EnumerateObject())
        {
            var name = prop.Name.ToLowerInvariant();
            switch (name)
            {
                case "granularity":
                    r.GranularitySpecified = true; r.Granularity = ReadString(prop.Value, prop.Name); break;
                case "classification":
                    r.ClassificationSpecified = true; r.Classification = ReadString(prop.Value, prop.Name); break;
                case "containspersonaldata":
                    r.ContainsPersonalDataSpecified = true; r.ContainsPersonalData = ReadBool(prop.Value, prop.Name); break;
                case "issensitive":
                    r.IsSensitiveSpecified = true; r.IsSensitive = ReadBool(prop.Value, prop.Name); break;
                case "sensitivecategory":
                    r.SensitiveCategorySpecified = true; r.SensitiveCategory = ReadString(prop.Value, prop.Name); break;
                case "legalbasis":
                    r.LegalBasisSpecified = true; r.LegalBasis = ReadString(prop.Value, prop.Name); break;
                case "retentionmonths":
                    r.RetentionMonthsSpecified = true; r.RetentionMonths = ReadInt(prop.Value, prop.Name); break;
                case "retentiontrigger":
                    r.RetentionTriggerSpecified = true; r.RetentionTrigger = ReadString(prop.Value, prop.Name); break;
                case "deletionmechanism":
                    r.DeletionMechanismSpecified = true; r.DeletionMechanism = ReadString(prop.Value, prop.Name); break;
                case "residency":
                    r.ResidencySpecified = true; r.Residency = ReadString(prop.Value, prop.Name); break;
                case "confidentiality":
                    r.ConfidentialitySpecified = true; r.Confidentiality = ReadString(prop.Value, prop.Name); break;
                case "integrity":
                    r.IntegritySpecified = true; r.Integrity = ReadString(prop.Value, prop.Name); break;
                case "availability":
                    r.AvailabilitySpecified = true; r.Availability = ReadString(prop.Value, prop.Name); break;
                case "stewarduserid":
                    r.StewardUserIdSpecified = true; r.StewardUserId = PatchJson.ReadNullableGuid(prop.Value, prop.Name); break;
                case "systemofrecordelementid":
                    r.SystemOfRecordElementIdSpecified = true; r.SystemOfRecordElementId = PatchJson.ReadNullableGuid(prop.Value, prop.Name); break;
                case "justification":
                    r.Justification = prop.Value.ValueKind == JsonValueKind.Null ? null : prop.Value.GetString(); break;
            }
        }

        return r;
    }

    public override void Write(Utf8JsonWriter writer, PatchDataGovernanceRequest value, JsonSerializerOptions options)
    {
        writer.WriteStartObject();

        static void Str(Utf8JsonWriter w, string name, bool specified, string? v)
        {
            if (!specified) return;
            if (v is not null) w.WriteString(name, v); else w.WriteNull(name);
        }

        static void Bool(Utf8JsonWriter w, string name, bool specified, bool? v)
        {
            if (!specified) return;
            if (v.HasValue) w.WriteBoolean(name, v.Value); else w.WriteNull(name);
        }

        Str(writer, "granularity", value.GranularitySpecified, value.Granularity);
        Str(writer, "classification", value.ClassificationSpecified, value.Classification);
        Bool(writer, "containsPersonalData", value.ContainsPersonalDataSpecified, value.ContainsPersonalData);
        Bool(writer, "isSensitive", value.IsSensitiveSpecified, value.IsSensitive);
        Str(writer, "sensitiveCategory", value.SensitiveCategorySpecified, value.SensitiveCategory);
        Str(writer, "legalBasis", value.LegalBasisSpecified, value.LegalBasis);
        if (value.RetentionMonthsSpecified)
        {
            if (value.RetentionMonths.HasValue) writer.WriteNumber("retentionMonths", value.RetentionMonths.Value);
            else writer.WriteNull("retentionMonths");
        }
        Str(writer, "retentionTrigger", value.RetentionTriggerSpecified, value.RetentionTrigger);
        Str(writer, "deletionMechanism", value.DeletionMechanismSpecified, value.DeletionMechanism);
        Str(writer, "residency", value.ResidencySpecified, value.Residency);
        Str(writer, "confidentiality", value.ConfidentialitySpecified, value.Confidentiality);
        Str(writer, "integrity", value.IntegritySpecified, value.Integrity);
        Str(writer, "availability", value.AvailabilitySpecified, value.Availability);
        PatchJson.WriteNullableGuid(writer, "stewardUserId", value.StewardUserIdSpecified, value.StewardUserId);
        PatchJson.WriteNullableGuid(writer, "systemOfRecordElementId", value.SystemOfRecordElementIdSpecified, value.SystemOfRecordElementId);
        if (value.Justification is not null) writer.WriteString("justification", value.Justification);

        writer.WriteEndObject();
    }
}
