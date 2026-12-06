using System.Text.Json;
using System.Text.Json.Serialization;

namespace EaTool.Api.Contracts;

public sealed record PortfolioCriterionDto(
    Guid Id,
    string Dimension,
    string Name,
    string Description,
    decimal Weight,
    int SortOrder);

public sealed record PortfolioCategoryStyleDto(
    string Label,
    string BgColor,
    string PointColor);

public sealed record PortfolioConfigDto(
    Guid ProjectId,
    decimal BusinessThreshold,
    decimal TechnicalThreshold,
    PortfolioCategoryStyleDto Invest,
    PortfolioCategoryStyleDto Migrate,
    PortfolioCategoryStyleDto Sustain,
    PortfolioCategoryStyleDto Retire,
    string DefaultSizeProperty,
    string DefaultColorProperty,
    IReadOnlyList<string> VisibleProperties,
    string CurrencyCode,
    int? ReviewIntervalMonths,
    IReadOnlyList<PortfolioCriterionDto> Criteria,
    DateTime UpdatedAt,
    Guid? UpdatedByUserId,
    string? UpdatedByDisplayName,
    Guid? ActivePlateauElementId = null,
    string? ActivePlateauTitle = null);

public sealed record ApplicationCriterionScoreDto(
    Guid CriterionId,
    int Score);

public sealed record LinkedModelElementRefDto(
    Guid ElementId,
    string Title,
    string ElementType,
    string PackagePath);

public sealed record LinkedTechnologyRefDto(
    Guid ElementId,
    string Title,
    string ElementType,
    DateOnly? VendorSupportEndDate,
    string? TechnologyStandardStatus,
    string LinkKind,
    Guid? ViaTechnologyServiceId,
    string? ViaTechnologyServiceTitle,
    decimal? TechnologyAnnualCost = null);

/// <summary>Share of one technology element's annual cost that is allocated to a single application.</summary>
public sealed record TechnologyCostShareDto(
    Guid ElementId,
    string Title,
    string ElementType,
    string LinkKind,
    decimal AnnualCost,
    int SharedByApplications,
    decimal Share);

public sealed record LinkedFlowRefDto(
    Guid RelationshipId,
    string Direction,
    string Name,
    Guid OtherElementId,
    string OtherElementTitle,
    string OtherElementType);

public sealed record ApplicationPlateauStatusDto(
    Guid PlateauElementId,
    string PlateauTitle,
    string TargetStatus,
    DateTime UpdatedAt,
    string? UpdatedByDisplayName);

public sealed record ApplicationExceptionDto(
    Guid Id,
    Guid ElementId,
    string Title,
    string Rationale,
    DateOnly? ExpiresAt,
    Guid? LinkedElementId,
    string? LinkedElementTitle,
    string? LinkedElementType,
    DateOnly? ClosedAt,
    bool IsOpen,
    DateTime CreatedAt,
    DateTime UpdatedAt,
    string? UpdatedByDisplayName);

public sealed record PlateauOptionDto(
    Guid ElementId,
    string Title,
    string PackagePath);

public sealed record ExceptionLinkTargetOptionDto(
    Guid ElementId,
    string Title,
    string ElementType,
    string PackagePath);

public sealed record TechnologyLinkedApplicationDto(
    Guid ElementId,
    string Title,
    string PackagePath,
    string LinkKind,
    Guid? ViaTechnologyServiceId,
    string? ViaTechnologyServiceTitle);

public sealed record TechnologyPortfolioItemDto(
    Guid ElementId,
    Guid PackageId,
    string PackagePath,
    string ElementType,
    string Title,
    string Alias,
    string Description,
    DateOnly? VendorSupportEndDate,
    string? TechnologyStandardStatus,
    DateOnly? LastReviewedAt,
    string? LastReviewedByDisplayName,
    DateTime UpdatedAt,
    bool CanEdit,
    IReadOnlyList<TechnologyLinkedApplicationDto> LinkedApplications,
    IReadOnlyList<string> MissingFields,
    Guid? OwnerUserId = null,
    string? OwnerDisplayName = null,
    decimal? TechnologyAnnualCost = null,
    int CostSharingApplications = 0);

public sealed record CapabilityCoverageItemDto(
    Guid ElementId,
    string Title,
    string PackagePath,
    IReadOnlyList<LinkedModelElementRefDto> RealizingApplications,
    bool IsRedundant,
    bool IsUncovered);

public sealed record ModelElementReviewItemDto(
    Guid ElementId,
    Guid PackageId,
    string PackagePath,
    string ElementType,
    string Title,
    string Alias,
    DateOnly? LastReviewedAt,
    string? LastReviewedByDisplayName,
    DateTime UpdatedAt,
    bool CanEdit);

public sealed record ApplicationPortfolioItemDto(
    Guid ElementId,
    Guid PackageId,
    string PackagePath,
    string Title,
    string Alias,
    string Description,
    decimal? BusinessScore,
    decimal? TechnicalScore,
    int RatedBusinessCriteriaCount,
    int TotalBusinessCriteriaCount,
    int RatedTechnicalCriteriaCount,
    int TotalTechnicalCriteriaCount,
    string AutoRecommendation,
    string? ManualRecommendation,
    string ManualJustification,
    DateTime? ManualUpdatedAt,
    string? ManualUpdatedByDisplayName,
    string EffectiveRecommendation,
    bool HasManualOverride,
    decimal? AnnualOperatingCost,
    string? BusinessCriticality,
    string? LifecycleStatus,
    string OrganizationalUnit,
    string ApplicationCategory,
    string Owner,
    DateTime? LastAssessedAt,
    string? LastAssessedByDisplayName,
    DateTime? NextReviewDueAt,
    bool IsReviewDue,
    bool CanEdit,
    IReadOnlyList<ApplicationCriterionScoreDto> Scores,
    DateOnly? EndOfLifeDate = null,
    DateOnly? ActualIntroductionDate = null,
    DateOnly? ActualRetirementDate = null,
    DateOnly? LastReviewedAt = null,
    string? LastReviewedByDisplayName = null,
    string? ActivePlateauTargetStatus = null,
    IReadOnlyList<ApplicationPlateauStatusDto>? PlateauStatuses = null,
    IReadOnlyList<ApplicationExceptionDto>? Exceptions = null,
    IReadOnlyList<LinkedModelElementRefDto>? Capabilities = null,
    IReadOnlyList<LinkedTechnologyRefDto>? Technologies = null,
    IReadOnlyList<LinkedModelElementRefDto>? ApplicationInterfaces = null,
    IReadOnlyList<LinkedFlowRefDto>? Flows = null,
    IReadOnlyList<string>? MissingFields = null,
    Guid? OwnerUserId = null,
    string? LegacyOwner = null,
    DateOnly? PlannedIntroductionStartDate = null,
    DateOnly? PlannedGoLiveDate = null,
    DateOnly? PlannedPhaseOutStartDate = null,
    DateOnly? PlannedRetirementDate = null,
    bool RetiredWithoutSuccessor = false,
    IReadOnlyList<ApplicationSuccessionDto>? Successors = null,
    IReadOnlyList<ApplicationSuccessionDto>? Predecessors = null,
    decimal? AllocatedTechnologyCost = null,
    decimal? TotalAnnualCost = null,
    IReadOnlyList<TechnologyCostShareDto>? TechnologyCostShares = null);

public sealed record ApplicationSuccessionDto(
    Guid Id,
    Guid PredecessorElementId,
    string PredecessorTitle,
    string PredecessorPackagePath,
    Guid SuccessorElementId,
    string SuccessorTitle,
    string SuccessorPackagePath,
    string Scope,
    DateTime CreatedAt,
    DateTime UpdatedAt,
    string? UpdatedByDisplayName);

public sealed record PortfolioSummaryCountsDto(
    int TotalApplications,
    int ClassifiedCount,
    int UnclassifiedCount,
    int InvestCount,
    int MigrateCount,
    int SustainCount,
    int RetireCount,
    int ManualOverrideCount,
    int ReviewDueCount,
    int MissingApplicationDataCount = 0,
    int MissingCapabilityCount = 0,
    int OpenExceptionsCount = 0,
    int TechnologiesCount = 0,
    int MissingTechnologyDataCount = 0,
    int TotalModelElementsCount = 0,
    int ReviewedModelElementsCount = 0,
    int UnreviewedModelElementsCount = 0,
    int TotalCapabilities = 0,
    int UncoveredCapabilitiesCount = 0,
    int RedundantCapabilitiesCount = 0,
    int MissingCapabilityPortfolioDataCount = 0);

public sealed record CapabilityLineageAppRefDto(
    Guid ElementId,
    string Title,
    string PackagePath,
    string EffectiveRecommendation,
    string? LifecycleStatus,
    string? ActivePlateauTargetStatus,
    decimal? TotalAnnualCost,
    bool HasEolOrTechRisk,
    IReadOnlyList<ApplicationPlateauStatusDto> PlateauStatuses,
    string? OrganizationalUnit = null);

public sealed record CapabilityPlateauDecisionDto(
    Guid PlateauElementId,
    string PlateauTitle,
    string Decision,
    string Rationale,
    DateTime UpdatedAt,
    string? UpdatedByDisplayName);

public sealed record CapabilityTechHealthFactorDto(
    Guid ElementId,
    string Title,
    string ElementType,
    string Reason);

public sealed record CapabilityPortfolioItemDto(
    Guid ElementId,
    Guid PackageId,
    string PackagePath,
    string Title,
    string Alias,
    string Description,
    bool IsCatalogReference,
    string? CatalogPublisher,
    int Level,
    Guid? ParentCapabilityId,
    string? ParentCapabilityTitle,
    IReadOnlyList<Guid> ChildCapabilityIds,
    string? DomainRole,
    string? EffectiveDomainRole,
    string? Differentiation,
    string? PaceLayer,
    string? SourcingStrategy,
    int? StrategicImportance,
    int? ProcessMaturity,
    int? TargetProcessMaturity,
    int? DataQualityMaturity,
    int? TargetDataQualityMaturity,
    int? SkillsPeopleMaturity,
    int? TargetSkillsPeopleMaturity,
    int? AutomationMaturity,
    int? TargetAutomationMaturity,
    int? MeasurabilityMaturity,
    int? TargetMeasurabilityMaturity,
    decimal? DerivedTechnologyHealth,
    int? TechnologyMaturityOverride,
    decimal? EffectiveTechnologyMaturity,
    int? TargetTechnologyMaturity,
    IReadOnlyList<CapabilityTechHealthFactorDto> TechnologyHealthFactors,
    decimal? CurrentMaturity,
    decimal? TargetMaturity,
    decimal? MaturityGap,
    decimal? StrategicGap,
    IReadOnlyList<CapabilityLineageAppRefDto> DirectApplications,
    IReadOnlyList<CapabilityLineageAppRefDto> RollupApplications,
    int ActiveApplicationCount,
    string CoverageStatus,
    decimal? RollupAnnualCost,
    int RiskApplicationCount,
    IReadOnlyList<LinkedModelElementRefDto> GoalsAndOutcomes,
    IReadOnlyList<LinkedModelElementRefDto> ValueStreams,
    IReadOnlyList<LinkedModelElementRefDto> CoursesOfAction,
    IReadOnlyList<LinkedModelElementRefDto> BusinessProcesses,
    IReadOnlyList<LinkedModelElementRefDto> ApplicationServices,
    IReadOnlyList<LinkedModelElementRefDto> DataObjects,
    IReadOnlyList<LinkedModelElementRefDto> ResourcesAndActors,
    IReadOnlyList<LinkedModelElementRefDto> WorkPackagesAndGaps,
    string? ActivePlateauDecision,
    IReadOnlyList<CapabilityPlateauDecisionDto> PlateauDecisions,
    Guid? OwnerUserId,
    string? OwnerDisplayName,
    DateOnly? LastReviewedAt,
    string? LastReviewedByDisplayName,
    DateTime? LastAssessedAt,
    string? LastAssessedByDisplayName,
    DateTime UpdatedAt,
    bool CanEdit,
    IReadOnlyList<string> MissingFields,
    bool HasHowNamingWarning,
    string? HowNamingHint);

public sealed record PortfolioOverviewDto(
    PortfolioConfigDto Config,
    IReadOnlyList<ApplicationPortfolioItemDto> Items,
    PortfolioSummaryCountsDto Summary,
    bool CanConfigure,
    IReadOnlyList<PlateauOptionDto>? Plateaus = null,
    IReadOnlyList<ExceptionLinkTargetOptionDto>? ExceptionLinkTargets = null,
    IReadOnlyList<TechnologyPortfolioItemDto>? Technologies = null,
    IReadOnlyList<CapabilityCoverageItemDto>? CapabilityCoverage = null,
    IReadOnlyList<ModelElementReviewItemDto>? ModelReviews = null,
    IReadOnlyList<CapabilityPortfolioItemDto>? Capabilities = null);

public sealed record PortfolioHistoryEntryDto(
    Guid Id,
    Guid ProjectId,
    Guid? ElementId,
    string ElementTitleSnapshot,
    string ChangeType,
    DateTime ChangedAt,
    Guid? ChangedByUserId,
    string ChangedByDisplayName,
    string Summary,
    string PreviousValueJson,
    string NewValueJson,
    string? Justification);

// =========================================================================
// Requests
// =========================================================================

public sealed record UpsertPortfolioCriterionRequest(
    Guid? Id,
    string Dimension,
    string Name,
    string? Description,
    decimal Weight,
    int SortOrder);

public sealed record UpdatePortfolioConfigRequest(
    decimal BusinessThreshold,
    decimal TechnicalThreshold,
    PortfolioCategoryStyleDto Invest,
    PortfolioCategoryStyleDto Migrate,
    PortfolioCategoryStyleDto Sustain,
    PortfolioCategoryStyleDto Retire,
    string DefaultSizeProperty,
    string DefaultColorProperty,
    IReadOnlyList<string>? VisibleProperties,
    string CurrencyCode,
    int? ReviewIntervalMonths,
    IReadOnlyList<UpsertPortfolioCriterionRequest> Criteria,
    string? Justification = null,
    Guid? ActivePlateauElementId = null,
    bool UpdateActivePlateau = false);

public sealed record UpdateActivePlateauRequest(
    Guid? PlateauElementId,
    string? Justification = null);

public sealed record SetApplicationPlateauStatusRequest(
    string? TargetStatus,
    string? Justification = null);

public sealed record CreateApplicationExceptionRequest(
    string Title,
    string Rationale,
    string? ExpiresAt = null,
    Guid? LinkedElementId = null,
    string? ClosedAt = null,
    string? Justification = null);

public sealed record CreateApplicationSuccessionRequest(
    Guid SuccessorElementId,
    string? Scope = null,
    string? Justification = null);

public sealed record CloseApplicationExceptionRequest(
    string? ClosedAt = null,
    string? Justification = null);

public sealed record ConfirmElementReviewRequest(
    string? ReviewedAt = null,
    string? Justification = null);

public sealed record CriterionScoreInput(
    Guid CriterionId,
    int? Score);

public sealed record UpdateApplicationAssessmentRequest(
    IReadOnlyList<CriterionScoreInput> Scores,
    string? Justification = null);

public sealed record UpdateManualRecommendationRequest(
    string? ManualRecommendation,
    string? Justification);

/// <summary>
/// Supports distinguishing omitted fields from explicit null on PATCH /portfolio/elements/{elementId}/metadata.
/// </summary>
[JsonConverter(typeof(PatchPortfolioMetadataRequestConverter))]
public sealed class PatchPortfolioMetadataRequest
{
    public decimal? AnnualOperatingCost { get; set; }
    [JsonIgnore] public bool AnnualOperatingCostSpecified { get; set; }

    public string? BusinessCriticality { get; set; }
    [JsonIgnore] public bool BusinessCriticalitySpecified { get; set; }

    public string? LifecycleStatus { get; set; }
    [JsonIgnore] public bool LifecycleStatusSpecified { get; set; }

    public string? OrganizationalUnit { get; set; }
    [JsonIgnore] public bool OrganizationalUnitSpecified { get; set; }

    public string? ApplicationCategory { get; set; }
    [JsonIgnore] public bool ApplicationCategorySpecified { get; set; }

    /// <summary>Legacy free-text owner; resolved to a project member (e-mail or display name) when set.</summary>
    public string? Owner { get; set; }
    [JsonIgnore] public bool OwnerSpecified { get; set; }

    /// <summary>Personal owner (<c>ModelElement.OwnerUserId</c>); explicit <c>null</c> clears the owner.</summary>
    public Guid? OwnerUserId { get; set; }
    [JsonIgnore] public bool OwnerUserIdSpecified { get; set; }

    public string? EndOfLifeDate { get; set; }
    [JsonIgnore] public bool EndOfLifeDateSpecified { get; set; }

    public string? ActualIntroductionDate { get; set; }
    [JsonIgnore] public bool ActualIntroductionDateSpecified { get; set; }

    public string? ActualRetirementDate { get; set; }
    [JsonIgnore] public bool ActualRetirementDateSpecified { get; set; }

    public string? PlannedIntroductionStartDate { get; set; }
    [JsonIgnore] public bool PlannedIntroductionStartDateSpecified { get; set; }

    public string? PlannedGoLiveDate { get; set; }
    [JsonIgnore] public bool PlannedGoLiveDateSpecified { get; set; }

    public string? PlannedPhaseOutStartDate { get; set; }
    [JsonIgnore] public bool PlannedPhaseOutStartDateSpecified { get; set; }

    public string? PlannedRetirementDate { get; set; }
    [JsonIgnore] public bool PlannedRetirementDateSpecified { get; set; }

    public bool? RetiredWithoutSuccessor { get; set; }
    [JsonIgnore] public bool RetiredWithoutSuccessorSpecified { get; set; }

    public string? Justification { get; set; }
}

public sealed class PatchPortfolioMetadataRequestConverter : JsonConverter<PatchPortfolioMetadataRequest>
{
    public override PatchPortfolioMetadataRequest Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        using var doc = JsonDocument.ParseValue(ref reader);
        var root = doc.RootElement;
        if (root.ValueKind != JsonValueKind.Object)
        {
            throw new JsonException("Expected JSON object.");
        }

        var result = new PatchPortfolioMetadataRequest();
        foreach (var prop in root.EnumerateObject())
        {
            if (string.Equals(prop.Name, "annualOperatingCost", StringComparison.OrdinalIgnoreCase))
            {
                result.AnnualOperatingCostSpecified = true;
                if (prop.Value.ValueKind == JsonValueKind.Null)
                {
                    result.AnnualOperatingCost = null;
                }
                else if (prop.Value.ValueKind == JsonValueKind.Number && prop.Value.TryGetDecimal(out var dec))
                {
                    result.AnnualOperatingCost = dec;
                }
                else if (prop.Value.ValueKind == JsonValueKind.String && string.IsNullOrWhiteSpace(prop.Value.GetString()))
                {
                    result.AnnualOperatingCost = null;
                }
                else
                {
                    throw new JsonException("Invalid value for annualOperatingCost.");
                }
            }
            else if (string.Equals(prop.Name, "businessCriticality", StringComparison.OrdinalIgnoreCase))
            {
                result.BusinessCriticalitySpecified = true;
                result.BusinessCriticality = prop.Value.ValueKind == JsonValueKind.Null ? null : prop.Value.GetString();
            }
            else if (string.Equals(prop.Name, "lifecycleStatus", StringComparison.OrdinalIgnoreCase))
            {
                result.LifecycleStatusSpecified = true;
                result.LifecycleStatus = prop.Value.ValueKind == JsonValueKind.Null ? null : prop.Value.GetString();
            }
            else if (string.Equals(prop.Name, "organizationalUnit", StringComparison.OrdinalIgnoreCase))
            {
                result.OrganizationalUnitSpecified = true;
                result.OrganizationalUnit = prop.Value.ValueKind == JsonValueKind.Null ? null : prop.Value.GetString();
            }
            else if (string.Equals(prop.Name, "applicationCategory", StringComparison.OrdinalIgnoreCase))
            {
                result.ApplicationCategorySpecified = true;
                result.ApplicationCategory = prop.Value.ValueKind == JsonValueKind.Null ? null : prop.Value.GetString();
            }
            else if (string.Equals(prop.Name, "owner", StringComparison.OrdinalIgnoreCase))
            {
                result.OwnerSpecified = true;
                result.Owner = prop.Value.ValueKind == JsonValueKind.Null ? null : prop.Value.GetString();
            }
            else if (string.Equals(prop.Name, "ownerUserId", StringComparison.OrdinalIgnoreCase))
            {
                result.OwnerUserIdSpecified = true;
                result.OwnerUserId = PatchJson.ReadNullableGuid(prop.Value, "ownerUserId");
            }
            else if (string.Equals(prop.Name, "endOfLifeDate", StringComparison.OrdinalIgnoreCase))
            {
                result.EndOfLifeDateSpecified = true;
                result.EndOfLifeDate = ReadNullableString(prop.Value, "endOfLifeDate");
            }
            else if (string.Equals(prop.Name, "actualIntroductionDate", StringComparison.OrdinalIgnoreCase))
            {
                result.ActualIntroductionDateSpecified = true;
                result.ActualIntroductionDate = ReadNullableString(prop.Value, "actualIntroductionDate");
            }
            else if (string.Equals(prop.Name, "actualRetirementDate", StringComparison.OrdinalIgnoreCase))
            {
                result.ActualRetirementDateSpecified = true;
                result.ActualRetirementDate = ReadNullableString(prop.Value, "actualRetirementDate");
            }
            else if (string.Equals(prop.Name, "plannedIntroductionStartDate", StringComparison.OrdinalIgnoreCase))
            {
                result.PlannedIntroductionStartDateSpecified = true;
                result.PlannedIntroductionStartDate = ReadNullableString(prop.Value, "plannedIntroductionStartDate");
            }
            else if (string.Equals(prop.Name, "plannedGoLiveDate", StringComparison.OrdinalIgnoreCase))
            {
                result.PlannedGoLiveDateSpecified = true;
                result.PlannedGoLiveDate = ReadNullableString(prop.Value, "plannedGoLiveDate");
            }
            else if (string.Equals(prop.Name, "plannedPhaseOutStartDate", StringComparison.OrdinalIgnoreCase))
            {
                result.PlannedPhaseOutStartDateSpecified = true;
                result.PlannedPhaseOutStartDate = ReadNullableString(prop.Value, "plannedPhaseOutStartDate");
            }
            else if (string.Equals(prop.Name, "plannedRetirementDate", StringComparison.OrdinalIgnoreCase))
            {
                result.PlannedRetirementDateSpecified = true;
                result.PlannedRetirementDate = ReadNullableString(prop.Value, "plannedRetirementDate");
            }
            else if (string.Equals(prop.Name, "retiredWithoutSuccessor", StringComparison.OrdinalIgnoreCase))
            {
                result.RetiredWithoutSuccessorSpecified = true;
                result.RetiredWithoutSuccessor = prop.Value.ValueKind switch
                {
                    JsonValueKind.Null => null,
                    JsonValueKind.True => true,
                    JsonValueKind.False => false,
                    _ => throw new JsonException("Invalid value for retiredWithoutSuccessor.")
                };
            }
            else if (string.Equals(prop.Name, "justification", StringComparison.OrdinalIgnoreCase))
            {
                result.Justification = prop.Value.ValueKind == JsonValueKind.Null ? null : prop.Value.GetString();
            }
        }

        return result;
    }

    public override void Write(Utf8JsonWriter writer, PatchPortfolioMetadataRequest value, JsonSerializerOptions options)
    {
        writer.WriteStartObject();
        if (value.AnnualOperatingCostSpecified)
        {
            if (value.AnnualOperatingCost.HasValue) writer.WriteNumber("annualOperatingCost", value.AnnualOperatingCost.Value);
            else writer.WriteNull("annualOperatingCost");
        }
        if (value.BusinessCriticalitySpecified)
        {
            if (value.BusinessCriticality is not null) writer.WriteString("businessCriticality", value.BusinessCriticality);
            else writer.WriteNull("businessCriticality");
        }
        if (value.LifecycleStatusSpecified)
        {
            if (value.LifecycleStatus is not null) writer.WriteString("lifecycleStatus", value.LifecycleStatus);
            else writer.WriteNull("lifecycleStatus");
        }
        if (value.OrganizationalUnitSpecified)
        {
            if (value.OrganizationalUnit is not null) writer.WriteString("organizationalUnit", value.OrganizationalUnit);
            else writer.WriteNull("organizationalUnit");
        }
        if (value.ApplicationCategorySpecified)
        {
            if (value.ApplicationCategory is not null) writer.WriteString("applicationCategory", value.ApplicationCategory);
            else writer.WriteNull("applicationCategory");
        }
        if (value.OwnerSpecified)
        {
            if (value.Owner is not null) writer.WriteString("owner", value.Owner);
            else writer.WriteNull("owner");
        }
        PatchJson.WriteNullableGuid(writer, "ownerUserId", value.OwnerUserIdSpecified, value.OwnerUserId);
        if (value.EndOfLifeDateSpecified)
        {
            if (value.EndOfLifeDate is not null) writer.WriteString("endOfLifeDate", value.EndOfLifeDate);
            else writer.WriteNull("endOfLifeDate");
        }
        if (value.ActualIntroductionDateSpecified)
        {
            if (value.ActualIntroductionDate is not null) writer.WriteString("actualIntroductionDate", value.ActualIntroductionDate);
            else writer.WriteNull("actualIntroductionDate");
        }
        if (value.ActualRetirementDateSpecified)
        {
            if (value.ActualRetirementDate is not null) writer.WriteString("actualRetirementDate", value.ActualRetirementDate);
            else writer.WriteNull("actualRetirementDate");
        }
        if (value.PlannedIntroductionStartDateSpecified)
        {
            if (value.PlannedIntroductionStartDate is not null) writer.WriteString("plannedIntroductionStartDate", value.PlannedIntroductionStartDate);
            else writer.WriteNull("plannedIntroductionStartDate");
        }
        if (value.PlannedGoLiveDateSpecified)
        {
            if (value.PlannedGoLiveDate is not null) writer.WriteString("plannedGoLiveDate", value.PlannedGoLiveDate);
            else writer.WriteNull("plannedGoLiveDate");
        }
        if (value.PlannedPhaseOutStartDateSpecified)
        {
            if (value.PlannedPhaseOutStartDate is not null) writer.WriteString("plannedPhaseOutStartDate", value.PlannedPhaseOutStartDate);
            else writer.WriteNull("plannedPhaseOutStartDate");
        }
        if (value.PlannedRetirementDateSpecified)
        {
            if (value.PlannedRetirementDate is not null) writer.WriteString("plannedRetirementDate", value.PlannedRetirementDate);
            else writer.WriteNull("plannedRetirementDate");
        }
        if (value.RetiredWithoutSuccessorSpecified)
        {
            if (value.RetiredWithoutSuccessor.HasValue) writer.WriteBoolean("retiredWithoutSuccessor", value.RetiredWithoutSuccessor.Value);
            else writer.WriteNull("retiredWithoutSuccessor");
        }
        if (value.Justification is not null)
        {
            writer.WriteString("justification", value.Justification);
        }
        writer.WriteEndObject();
    }

    private static string? ReadNullableString(JsonElement value, string fieldName)
    {
        if (value.ValueKind == JsonValueKind.Null) return null;
        if (value.ValueKind == JsonValueKind.String) return value.GetString();
        throw new JsonException($"Invalid value for {fieldName}.");
    }
}

[JsonConverter(typeof(PatchApplicationExceptionRequestConverter))]
public sealed class PatchApplicationExceptionRequest
{
    public string? Title { get; set; }
    [JsonIgnore] public bool TitleSpecified { get; set; }

    public string? Rationale { get; set; }
    [JsonIgnore] public bool RationaleSpecified { get; set; }

    public string? ExpiresAt { get; set; }
    [JsonIgnore] public bool ExpiresAtSpecified { get; set; }

    public Guid? LinkedElementId { get; set; }
    [JsonIgnore] public bool LinkedElementIdSpecified { get; set; }

    public string? ClosedAt { get; set; }
    [JsonIgnore] public bool ClosedAtSpecified { get; set; }

    public string? Justification { get; set; }
}

public sealed class PatchApplicationExceptionRequestConverter : JsonConverter<PatchApplicationExceptionRequest>
{
    public override PatchApplicationExceptionRequest Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        using var doc = JsonDocument.ParseValue(ref reader);
        var root = doc.RootElement;
        if (root.ValueKind != JsonValueKind.Object)
        {
            throw new JsonException("Expected JSON object.");
        }

        var result = new PatchApplicationExceptionRequest();
        foreach (var prop in root.EnumerateObject())
        {
            if (string.Equals(prop.Name, "title", StringComparison.OrdinalIgnoreCase))
            {
                result.TitleSpecified = true;
                result.Title = prop.Value.ValueKind == JsonValueKind.Null ? null : prop.Value.GetString();
            }
            else if (string.Equals(prop.Name, "rationale", StringComparison.OrdinalIgnoreCase))
            {
                result.RationaleSpecified = true;
                result.Rationale = prop.Value.ValueKind == JsonValueKind.Null ? null : prop.Value.GetString();
            }
            else if (string.Equals(prop.Name, "expiresAt", StringComparison.OrdinalIgnoreCase))
            {
                result.ExpiresAtSpecified = true;
                if (prop.Value.ValueKind == JsonValueKind.Null) result.ExpiresAt = null;
                else if (prop.Value.ValueKind == JsonValueKind.String) result.ExpiresAt = prop.Value.GetString();
                else throw new JsonException("Invalid value for expiresAt.");
            }
            else if (string.Equals(prop.Name, "linkedElementId", StringComparison.OrdinalIgnoreCase))
            {
                result.LinkedElementIdSpecified = true;
                if (prop.Value.ValueKind == JsonValueKind.Null)
                {
                    result.LinkedElementId = null;
                }
                else if (prop.Value.ValueKind == JsonValueKind.String)
                {
                    var raw = prop.Value.GetString();
                    if (string.IsNullOrWhiteSpace(raw))
                    {
                        result.LinkedElementId = null;
                    }
                    else if (Guid.TryParse(raw.Trim(), out var parsed))
                    {
                        result.LinkedElementId = parsed;
                    }
                    else
                    {
                        throw new JsonException("Invalid UUID for linkedElementId.");
                    }
                }
                else
                {
                    throw new JsonException("Invalid value for linkedElementId.");
                }
            }
            else if (string.Equals(prop.Name, "closedAt", StringComparison.OrdinalIgnoreCase))
            {
                result.ClosedAtSpecified = true;
                if (prop.Value.ValueKind == JsonValueKind.Null) result.ClosedAt = null;
                else if (prop.Value.ValueKind == JsonValueKind.String) result.ClosedAt = prop.Value.GetString();
                else throw new JsonException("Invalid value for closedAt.");
            }
            else if (string.Equals(prop.Name, "justification", StringComparison.OrdinalIgnoreCase))
            {
                result.Justification = prop.Value.ValueKind == JsonValueKind.Null ? null : prop.Value.GetString();
            }
        }

        return result;
    }

    public override void Write(Utf8JsonWriter writer, PatchApplicationExceptionRequest value, JsonSerializerOptions options)
    {
        writer.WriteStartObject();
        if (value.TitleSpecified)
        {
            if (value.Title is not null) writer.WriteString("title", value.Title);
            else writer.WriteNull("title");
        }
        if (value.RationaleSpecified)
        {
            if (value.Rationale is not null) writer.WriteString("rationale", value.Rationale);
            else writer.WriteNull("rationale");
        }
        if (value.ExpiresAtSpecified)
        {
            if (value.ExpiresAt is not null) writer.WriteString("expiresAt", value.ExpiresAt);
            else writer.WriteNull("expiresAt");
        }
        if (value.LinkedElementIdSpecified)
        {
            if (value.LinkedElementId.HasValue) writer.WriteString("linkedElementId", value.LinkedElementId.Value);
            else writer.WriteNull("linkedElementId");
        }
        if (value.ClosedAtSpecified)
        {
            if (value.ClosedAt is not null) writer.WriteString("closedAt", value.ClosedAt);
            else writer.WriteNull("closedAt");
        }
        if (value.Justification is not null)
        {
            writer.WriteString("justification", value.Justification);
        }
        writer.WriteEndObject();
    }
}

[JsonConverter(typeof(PatchApplicationSuccessionRequestConverter))]
public sealed class PatchApplicationSuccessionRequest
{
    public Guid? SuccessorElementId { get; set; }
    [JsonIgnore] public bool SuccessorElementIdSpecified { get; set; }

    public string? Scope { get; set; }
    [JsonIgnore] public bool ScopeSpecified { get; set; }

    public string? Justification { get; set; }
}

public sealed class PatchApplicationSuccessionRequestConverter : JsonConverter<PatchApplicationSuccessionRequest>
{
    public override PatchApplicationSuccessionRequest Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        using var doc = JsonDocument.ParseValue(ref reader);
        var root = doc.RootElement;
        if (root.ValueKind != JsonValueKind.Object)
        {
            throw new JsonException("Expected JSON object.");
        }

        var result = new PatchApplicationSuccessionRequest();
        foreach (var prop in root.EnumerateObject())
        {
            if (string.Equals(prop.Name, "successorElementId", StringComparison.OrdinalIgnoreCase))
            {
                result.SuccessorElementIdSpecified = true;
                result.SuccessorElementId = PatchJson.ReadNullableGuid(prop.Value, "successorElementId");
            }
            else if (string.Equals(prop.Name, "scope", StringComparison.OrdinalIgnoreCase))
            {
                result.ScopeSpecified = true;
                if (prop.Value.ValueKind == JsonValueKind.Null) result.Scope = null;
                else if (prop.Value.ValueKind == JsonValueKind.String) result.Scope = prop.Value.GetString();
                else throw new JsonException("Invalid value for scope.");
            }
            else if (string.Equals(prop.Name, "justification", StringComparison.OrdinalIgnoreCase))
            {
                result.Justification = prop.Value.ValueKind == JsonValueKind.Null ? null : prop.Value.GetString();
            }
        }

        return result;
    }

    public override void Write(Utf8JsonWriter writer, PatchApplicationSuccessionRequest value, JsonSerializerOptions options)
    {
        writer.WriteStartObject();
        PatchJson.WriteNullableGuid(writer, "successorElementId", value.SuccessorElementIdSpecified, value.SuccessorElementId);
        if (value.ScopeSpecified)
        {
            if (value.Scope is not null) writer.WriteString("scope", value.Scope);
            else writer.WriteNull("scope");
        }
        if (value.Justification is not null)
        {
            writer.WriteString("justification", value.Justification);
        }
        writer.WriteEndObject();
    }
}

[JsonConverter(typeof(PatchTechnologyGovernanceRequestConverter))]
public sealed class PatchTechnologyGovernanceRequest
{
    public string? VendorSupportEndDate { get; set; }
    [JsonIgnore] public bool VendorSupportEndDateSpecified { get; set; }

    public string? TechnologyStandardStatus { get; set; }
    [JsonIgnore] public bool TechnologyStandardStatusSpecified { get; set; }

    public decimal? TechnologyAnnualCost { get; set; }
    [JsonIgnore] public bool TechnologyAnnualCostSpecified { get; set; }

    public string? Justification { get; set; }
}

public sealed class PatchTechnologyGovernanceRequestConverter : JsonConverter<PatchTechnologyGovernanceRequest>
{
    public override PatchTechnologyGovernanceRequest Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        using var doc = JsonDocument.ParseValue(ref reader);
        var root = doc.RootElement;
        if (root.ValueKind != JsonValueKind.Object)
        {
            throw new JsonException("Expected JSON object.");
        }

        var result = new PatchTechnologyGovernanceRequest();
        foreach (var prop in root.EnumerateObject())
        {
            if (string.Equals(prop.Name, "vendorSupportEndDate", StringComparison.OrdinalIgnoreCase))
            {
                result.VendorSupportEndDateSpecified = true;
                if (prop.Value.ValueKind == JsonValueKind.Null) result.VendorSupportEndDate = null;
                else if (prop.Value.ValueKind == JsonValueKind.String) result.VendorSupportEndDate = prop.Value.GetString();
                else throw new JsonException("Invalid value for vendorSupportEndDate.");
            }
            else if (string.Equals(prop.Name, "technologyStandardStatus", StringComparison.OrdinalIgnoreCase))
            {
                result.TechnologyStandardStatusSpecified = true;
                if (prop.Value.ValueKind == JsonValueKind.Null) result.TechnologyStandardStatus = null;
                else if (prop.Value.ValueKind == JsonValueKind.String) result.TechnologyStandardStatus = prop.Value.GetString();
                else throw new JsonException("Invalid value for technologyStandardStatus.");
            }
            else if (string.Equals(prop.Name, "technologyAnnualCost", StringComparison.OrdinalIgnoreCase))
            {
                result.TechnologyAnnualCostSpecified = true;
                if (prop.Value.ValueKind == JsonValueKind.Null) result.TechnologyAnnualCost = null;
                else if (prop.Value.ValueKind == JsonValueKind.Number && prop.Value.TryGetDecimal(out var cost)) result.TechnologyAnnualCost = cost;
                else if (prop.Value.ValueKind == JsonValueKind.String && string.IsNullOrWhiteSpace(prop.Value.GetString())) result.TechnologyAnnualCost = null;
                else throw new JsonException("Invalid value for technologyAnnualCost.");
            }
            else if (string.Equals(prop.Name, "justification", StringComparison.OrdinalIgnoreCase))
            {
                result.Justification = prop.Value.ValueKind == JsonValueKind.Null ? null : prop.Value.GetString();
            }
        }

        return result;
    }

    public override void Write(Utf8JsonWriter writer, PatchTechnologyGovernanceRequest value, JsonSerializerOptions options)
    {
        writer.WriteStartObject();
        if (value.VendorSupportEndDateSpecified)
        {
            if (value.VendorSupportEndDate is not null) writer.WriteString("vendorSupportEndDate", value.VendorSupportEndDate);
            else writer.WriteNull("vendorSupportEndDate");
        }
        if (value.TechnologyStandardStatusSpecified)
        {
            if (value.TechnologyStandardStatus is not null) writer.WriteString("technologyStandardStatus", value.TechnologyStandardStatus);
            else writer.WriteNull("technologyStandardStatus");
        }
        if (value.TechnologyAnnualCostSpecified)
        {
            if (value.TechnologyAnnualCost.HasValue) writer.WriteNumber("technologyAnnualCost", value.TechnologyAnnualCost.Value);
            else writer.WriteNull("technologyAnnualCost");
        }
        if (value.Justification is not null)
        {
            writer.WriteString("justification", value.Justification);
        }
        writer.WriteEndObject();
    }
}

[JsonConverter(typeof(PatchElementReviewRequestConverter))]
public sealed class PatchElementReviewRequest
{
    public string? LastReviewedAt { get; set; }
    [JsonIgnore] public bool LastReviewedAtSpecified { get; set; }

    public string? Justification { get; set; }
}

public sealed class PatchElementReviewRequestConverter : JsonConverter<PatchElementReviewRequest>
{
    public override PatchElementReviewRequest Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        using var doc = JsonDocument.ParseValue(ref reader);
        var root = doc.RootElement;
        if (root.ValueKind != JsonValueKind.Object)
        {
            throw new JsonException("Expected JSON object.");
        }

        var result = new PatchElementReviewRequest();
        foreach (var prop in root.EnumerateObject())
        {
            if (string.Equals(prop.Name, "lastReviewedAt", StringComparison.OrdinalIgnoreCase))
            {
                result.LastReviewedAtSpecified = true;
                if (prop.Value.ValueKind == JsonValueKind.Null) result.LastReviewedAt = null;
                else if (prop.Value.ValueKind == JsonValueKind.String) result.LastReviewedAt = prop.Value.GetString();
                else throw new JsonException("Invalid value for lastReviewedAt.");
            }
            else if (string.Equals(prop.Name, "justification", StringComparison.OrdinalIgnoreCase))
            {
                result.Justification = prop.Value.ValueKind == JsonValueKind.Null ? null : prop.Value.GetString();
            }
        }

        return result;
    }

    public override void Write(Utf8JsonWriter writer, PatchElementReviewRequest value, JsonSerializerOptions options)
    {
        writer.WriteStartObject();
        if (value.LastReviewedAtSpecified)
        {
            if (value.LastReviewedAt is not null) writer.WriteString("lastReviewedAt", value.LastReviewedAt);
            else writer.WriteNull("lastReviewedAt");
        }
        if (value.Justification is not null)
        {
            writer.WriteString("justification", value.Justification);
        }
        writer.WriteEndObject();
    }
}

// =========================================================================
// SignalR Event Payloads
// =========================================================================

public sealed record PortfolioConfigUpdatedEventDto(
    Guid ProjectId,
    PortfolioConfigDto Config);

public sealed record PortfolioAssessmentUpdatedEventDto(
    Guid ProjectId,
    ApplicationPortfolioItemDto Item);

public sealed record PortfolioTechnologyUpdatedEventDto(
    Guid ProjectId,
    TechnologyPortfolioItemDto Item);

public sealed record PortfolioElementReviewUpdatedEventDto(
    Guid ProjectId,
    ModelElementReviewItemDto Item);

public sealed record SetCapabilityPlateauDecisionRequest(
    string? Decision,
    string? Rationale = null,
    string? Justification = null);

public sealed record PortfolioCapabilityUpdatedEventDto(
    Guid ProjectId,
    IReadOnlyList<CapabilityPortfolioItemDto> Items,
    IReadOnlyList<CapabilityCoverageItemDto> CapabilityCoverage,
    PortfolioSummaryCountsDto Summary);

[JsonConverter(typeof(PatchCapabilityPortfolioRequestConverter))]
public sealed class PatchCapabilityPortfolioRequest
{
    public string? DomainRole { get; set; }
    [JsonIgnore] public bool DomainRoleSpecified { get; set; }

    public string? Differentiation { get; set; }
    [JsonIgnore] public bool DifferentiationSpecified { get; set; }

    public string? PaceLayer { get; set; }
    [JsonIgnore] public bool PaceLayerSpecified { get; set; }

    public string? SourcingStrategy { get; set; }
    [JsonIgnore] public bool SourcingStrategySpecified { get; set; }

    public int? StrategicImportance { get; set; }
    [JsonIgnore] public bool StrategicImportanceSpecified { get; set; }

    public int? ProcessMaturity { get; set; }
    [JsonIgnore] public bool ProcessMaturitySpecified { get; set; }

    public int? TargetProcessMaturity { get; set; }
    [JsonIgnore] public bool TargetProcessMaturitySpecified { get; set; }

    public int? DataQualityMaturity { get; set; }
    [JsonIgnore] public bool DataQualityMaturitySpecified { get; set; }

    public int? TargetDataQualityMaturity { get; set; }
    [JsonIgnore] public bool TargetDataQualityMaturitySpecified { get; set; }

    public int? SkillsPeopleMaturity { get; set; }
    [JsonIgnore] public bool SkillsPeopleMaturitySpecified { get; set; }

    public int? TargetSkillsPeopleMaturity { get; set; }
    [JsonIgnore] public bool TargetSkillsPeopleMaturitySpecified { get; set; }

    public int? AutomationMaturity { get; set; }
    [JsonIgnore] public bool AutomationMaturitySpecified { get; set; }

    public int? TargetAutomationMaturity { get; set; }
    [JsonIgnore] public bool TargetAutomationMaturitySpecified { get; set; }

    public int? MeasurabilityMaturity { get; set; }
    [JsonIgnore] public bool MeasurabilityMaturitySpecified { get; set; }

    public int? TargetMeasurabilityMaturity { get; set; }
    [JsonIgnore] public bool TargetMeasurabilityMaturitySpecified { get; set; }

    public int? TechnologyMaturityOverride { get; set; }
    [JsonIgnore] public bool TechnologyMaturityOverrideSpecified { get; set; }

    public int? TargetTechnologyMaturity { get; set; }
    [JsonIgnore] public bool TargetTechnologyMaturitySpecified { get; set; }

    public Guid? OwnerUserId { get; set; }
    [JsonIgnore] public bool OwnerUserIdSpecified { get; set; }

    public string? Justification { get; set; }
}

public sealed class PatchCapabilityPortfolioRequestConverter : JsonConverter<PatchCapabilityPortfolioRequest>
{
    public override PatchCapabilityPortfolioRequest Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        using var doc = JsonDocument.ParseValue(ref reader);
        var root = doc.RootElement;
        if (root.ValueKind != JsonValueKind.Object)
        {
            throw new JsonException("Expected JSON object.");
        }

        var result = new PatchCapabilityPortfolioRequest();
        foreach (var prop in root.EnumerateObject())
        {
            if (string.Equals(prop.Name, "domainRole", StringComparison.OrdinalIgnoreCase))
            {
                result.DomainRoleSpecified = true;
                result.DomainRole = ReadNullableString(prop.Value, "domainRole");
            }
            else if (string.Equals(prop.Name, "differentiation", StringComparison.OrdinalIgnoreCase))
            {
                result.DifferentiationSpecified = true;
                result.Differentiation = ReadNullableString(prop.Value, "differentiation");
            }
            else if (string.Equals(prop.Name, "paceLayer", StringComparison.OrdinalIgnoreCase))
            {
                result.PaceLayerSpecified = true;
                result.PaceLayer = ReadNullableString(prop.Value, "paceLayer");
            }
            else if (string.Equals(prop.Name, "sourcingStrategy", StringComparison.OrdinalIgnoreCase))
            {
                result.SourcingStrategySpecified = true;
                result.SourcingStrategy = ReadNullableString(prop.Value, "sourcingStrategy");
            }
            else if (string.Equals(prop.Name, "strategicImportance", StringComparison.OrdinalIgnoreCase))
            {
                result.StrategicImportanceSpecified = true;
                result.StrategicImportance = ReadNullableInt(prop.Value, "strategicImportance");
            }
            else if (string.Equals(prop.Name, "processMaturity", StringComparison.OrdinalIgnoreCase))
            {
                result.ProcessMaturitySpecified = true;
                result.ProcessMaturity = ReadNullableInt(prop.Value, "processMaturity");
            }
            else if (string.Equals(prop.Name, "targetProcessMaturity", StringComparison.OrdinalIgnoreCase))
            {
                result.TargetProcessMaturitySpecified = true;
                result.TargetProcessMaturity = ReadNullableInt(prop.Value, "targetProcessMaturity");
            }
            else if (string.Equals(prop.Name, "dataQualityMaturity", StringComparison.OrdinalIgnoreCase))
            {
                result.DataQualityMaturitySpecified = true;
                result.DataQualityMaturity = ReadNullableInt(prop.Value, "dataQualityMaturity");
            }
            else if (string.Equals(prop.Name, "targetDataQualityMaturity", StringComparison.OrdinalIgnoreCase))
            {
                result.TargetDataQualityMaturitySpecified = true;
                result.TargetDataQualityMaturity = ReadNullableInt(prop.Value, "targetDataQualityMaturity");
            }
            else if (string.Equals(prop.Name, "skillsPeopleMaturity", StringComparison.OrdinalIgnoreCase))
            {
                result.SkillsPeopleMaturitySpecified = true;
                result.SkillsPeopleMaturity = ReadNullableInt(prop.Value, "skillsPeopleMaturity");
            }
            else if (string.Equals(prop.Name, "targetSkillsPeopleMaturity", StringComparison.OrdinalIgnoreCase))
            {
                result.TargetSkillsPeopleMaturitySpecified = true;
                result.TargetSkillsPeopleMaturity = ReadNullableInt(prop.Value, "targetSkillsPeopleMaturity");
            }
            else if (string.Equals(prop.Name, "automationMaturity", StringComparison.OrdinalIgnoreCase))
            {
                result.AutomationMaturitySpecified = true;
                result.AutomationMaturity = ReadNullableInt(prop.Value, "automationMaturity");
            }
            else if (string.Equals(prop.Name, "targetAutomationMaturity", StringComparison.OrdinalIgnoreCase))
            {
                result.TargetAutomationMaturitySpecified = true;
                result.TargetAutomationMaturity = ReadNullableInt(prop.Value, "targetAutomationMaturity");
            }
            else if (string.Equals(prop.Name, "measurabilityMaturity", StringComparison.OrdinalIgnoreCase))
            {
                result.MeasurabilityMaturitySpecified = true;
                result.MeasurabilityMaturity = ReadNullableInt(prop.Value, "measurabilityMaturity");
            }
            else if (string.Equals(prop.Name, "targetMeasurabilityMaturity", StringComparison.OrdinalIgnoreCase))
            {
                result.TargetMeasurabilityMaturitySpecified = true;
                result.TargetMeasurabilityMaturity = ReadNullableInt(prop.Value, "targetMeasurabilityMaturity");
            }
            else if (string.Equals(prop.Name, "technologyMaturityOverride", StringComparison.OrdinalIgnoreCase))
            {
                result.TechnologyMaturityOverrideSpecified = true;
                result.TechnologyMaturityOverride = ReadNullableInt(prop.Value, "technologyMaturityOverride");
            }
            else if (string.Equals(prop.Name, "targetTechnologyMaturity", StringComparison.OrdinalIgnoreCase))
            {
                result.TargetTechnologyMaturitySpecified = true;
                result.TargetTechnologyMaturity = ReadNullableInt(prop.Value, "targetTechnologyMaturity");
            }
            else if (string.Equals(prop.Name, "ownerUserId", StringComparison.OrdinalIgnoreCase))
            {
                result.OwnerUserIdSpecified = true;
                result.OwnerUserId = PatchJson.ReadNullableGuid(prop.Value, "ownerUserId");
            }
            else if (string.Equals(prop.Name, "justification", StringComparison.OrdinalIgnoreCase))
            {
                result.Justification = prop.Value.ValueKind == JsonValueKind.Null ? null : prop.Value.GetString();
            }
        }

        return result;
    }

    public override void Write(Utf8JsonWriter writer, PatchCapabilityPortfolioRequest value, JsonSerializerOptions options)
    {
        writer.WriteStartObject();
        WriteNullableString(writer, "domainRole", value.DomainRoleSpecified, value.DomainRole);
        WriteNullableString(writer, "differentiation", value.DifferentiationSpecified, value.Differentiation);
        WriteNullableString(writer, "paceLayer", value.PaceLayerSpecified, value.PaceLayer);
        WriteNullableString(writer, "sourcingStrategy", value.SourcingStrategySpecified, value.SourcingStrategy);
        WriteNullableInt(writer, "strategicImportance", value.StrategicImportanceSpecified, value.StrategicImportance);
        WriteNullableInt(writer, "processMaturity", value.ProcessMaturitySpecified, value.ProcessMaturity);
        WriteNullableInt(writer, "targetProcessMaturity", value.TargetProcessMaturitySpecified, value.TargetProcessMaturity);
        WriteNullableInt(writer, "dataQualityMaturity", value.DataQualityMaturitySpecified, value.DataQualityMaturity);
        WriteNullableInt(writer, "targetDataQualityMaturity", value.TargetDataQualityMaturitySpecified, value.TargetDataQualityMaturity);
        WriteNullableInt(writer, "skillsPeopleMaturity", value.SkillsPeopleMaturitySpecified, value.SkillsPeopleMaturity);
        WriteNullableInt(writer, "targetSkillsPeopleMaturity", value.TargetSkillsPeopleMaturitySpecified, value.TargetSkillsPeopleMaturity);
        WriteNullableInt(writer, "automationMaturity", value.AutomationMaturitySpecified, value.AutomationMaturity);
        WriteNullableInt(writer, "targetAutomationMaturity", value.TargetAutomationMaturitySpecified, value.TargetAutomationMaturity);
        WriteNullableInt(writer, "measurabilityMaturity", value.MeasurabilityMaturitySpecified, value.MeasurabilityMaturity);
        WriteNullableInt(writer, "targetMeasurabilityMaturity", value.TargetMeasurabilityMaturitySpecified, value.TargetMeasurabilityMaturity);
        WriteNullableInt(writer, "technologyMaturityOverride", value.TechnologyMaturityOverrideSpecified, value.TechnologyMaturityOverride);
        WriteNullableInt(writer, "targetTechnologyMaturity", value.TargetTechnologyMaturitySpecified, value.TargetTechnologyMaturity);
        PatchJson.WriteNullableGuid(writer, "ownerUserId", value.OwnerUserIdSpecified, value.OwnerUserId);
        if (value.Justification is not null) writer.WriteString("justification", value.Justification);
        writer.WriteEndObject();
    }

    private static string? ReadNullableString(JsonElement value, string fieldName) =>
        value.ValueKind switch
        {
            JsonValueKind.Null => null,
            JsonValueKind.String => value.GetString(),
            _ => throw new JsonException($"Invalid value for {fieldName}.")
        };

    private static int? ReadNullableInt(JsonElement value, string fieldName)
    {
        if (value.ValueKind == JsonValueKind.Null) return null;
        if (value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var n)) return n;
        if (value.ValueKind == JsonValueKind.String && string.IsNullOrWhiteSpace(value.GetString())) return null;
        throw new JsonException($"Invalid value for {fieldName}.");
    }

    private static void WriteNullableString(Utf8JsonWriter writer, string name, bool specified, string? value)
    {
        if (!specified) return;
        if (value is not null) writer.WriteString(name, value);
        else writer.WriteNull(name);
    }

    private static void WriteNullableInt(Utf8JsonWriter writer, string name, bool specified, int? value)
    {
        if (!specified) return;
        if (value.HasValue) writer.WriteNumber(name, value.Value);
        else writer.WriteNull(name);
    }
}
