namespace EaTool.Api.Contracts;

public static class InformationFlowCouplingTypes
{
    public const string ViaPlatform = "ViaPlatform";
    public const string ViaService = "ViaService";
    public const string ViaInterface = "ViaInterface";
    public const string DirectPointToPoint = "DirectPointToPoint";
    public const string DerivedFromCrud = "DerivedFromCrud";

    public static int Rank(string? couplingType) => couplingType switch
    {
        ViaPlatform => 5,
        ViaService => 4,
        ViaInterface => 3,
        DirectPointToPoint => 2,
        DerivedFromCrud => 1,
        _ => 0
    };
}

public static class InformationFlowSources
{
    public const string ExplicitFlow = "ExplicitFlow";
    public const string InterfaceOrService = "InterfaceOrService";
    public const string CrudDerived = "CrudDerived";
}

public static class InformationFlowHubClassifications
{
    public const string DeclaredHub = "DeclaredHub";
    public const string HiddenHub = "HiddenHub";
    public const string HighFanInSink = "HighFanInSink";
    public const string HighFanOutSource = "HighFanOutSource";
    public const string None = "None";
}

public static class InformationFlowSeverities
{
    public const string None = "None";
    public const string Info = "Info";
    public const string Warning = "Warning";
    public const string Error = "Error";

    public static int Rank(string? severity) => severity switch
    {
        Error => 3,
        Warning => 2,
        Info => 1,
        _ => 0
    };
}

public static class InformationFlowP2pReasonCodes
{
    public const string BidirectionalP2p = "BIDIRECTIONAL_P2P";
    public const string RetiringEndpointP2p = "RETIRING_ENDPOINT_P2P";
    public const string SensitiveUnmanagedP2p = "SENSITIVE_UNMANAGED_P2P";
    public const string HighP2pMesh = "HIGH_P2P_MESH";
    public const string UndocumentedDirectFlow = "UNDOCUMENTED_DIRECT_FLOW";
}

public static class InformationFlowDerivationKinds
{
    public const string ExplicitFlowObject = "ExplicitFlowObject";
    public const string CrudAccess = "CrudAccess";
    public const string RealizedBusinessObject = "RealizedBusinessObject";

    public static int Rank(string? kind) => kind switch
    {
        ExplicitFlowObject => 3,
        CrudAccess => 2,
        RealizedBusinessObject => 1,
        _ => 0
    };
}

public static class InformationFlowTargetKinds
{
    public const string Node = "Node";
    public const string Edge = "Edge";
    public const string DataObject = "DataObject";
}

public sealed record InformationFlowParametersDto(
    bool IncludeFlow,
    bool IncludeInterfacesAndServices,
    bool IncludeCrudDerived,
    bool IncludeCollaborations,
    bool OnlyActiveLifecycle,
    bool IncludeLinkedWorkspaces,
    int MinHubPartners,
    decimal MinHubBetweenness,
    Guid? FocusElementId,
    int Hops);

public sealed record InformationFlowSummaryDto(
    int ApplicationCount,
    int EdgeCount,
    int ExchangedObjectCount,
    int DeclaredHubCount,
    int HiddenHubCount,
    int FragileP2pCount,
    int P2pEdgeCount,
    decimal P2pRatioPercent,
    decimal DecouplingRatioPercent);

public sealed record InformationFlowNodeDto(
    Guid ElementId,
    string Title,
    string Alias,
    string ElementType,
    Guid PackageId,
    string PackagePath,
    Guid WorkspaceId,
    string WorkspaceName,
    bool IsExternalWorkspace,
    bool IsDeclaredIntegrationPlatform,
    string HubClassification,
    string HubSeverity,
    IReadOnlyList<string> HubReasons,
    int IncomingFlowCount,
    int OutgoingFlowCount,
    int DistinctPartnerCount,
    int P2pPartnerCount,
    decimal BetweennessCentrality,
    string? EffectiveRecommendation,
    string? BusinessCriticality,
    string? LifecycleStatus,
    DateOnly? EndOfLifeDate,
    string? OrganizationalUnit,
    string? ApplicationCategory,
    string? OwnerDisplayName,
    IReadOnlyList<ImpactViewRefDto> ViewIds);

public sealed record InformationFlowMediatedViaDto(
    Guid ElementId,
    string Title,
    string ElementType,
    Guid WorkspaceId);

public sealed record InformationFlowObjectRefDto(
    Guid ElementId,
    string Title,
    string ElementType,
    IReadOnlyList<Guid> RealizedBusinessObjectIds,
    string? Classification,
    bool? ContainsPersonalData,
    bool? IsSensitive,
    Guid? SystemOfRecordElementId,
    string? SystemOfRecordTitle,
    bool HasConflicts,
    string DerivationKind);

public sealed record InformationFlowEdgeDto(
    string EdgeKey,
    Guid SourceElementId,
    Guid TargetElementId,
    string CouplingType,
    IReadOnlyList<string> Sources,
    bool IsBidirectional,
    bool IsFragileP2p,
    string P2pSeverity,
    IReadOnlyList<string> P2pReasons,
    int RelationshipCount,
    IReadOnlyList<Guid> RelationshipIds,
    IReadOnlyList<InformationFlowMediatedViaDto> MediatedVia,
    IReadOnlyList<InformationFlowObjectRefDto> ExchangedObjects,
    IReadOnlyList<string>? TitleMatchHints = null);

public sealed record InformationFlowFindingDto(
    string Code,
    string Severity,
    string Title,
    string Message,
    string Recommendation,
    string TargetKind,
    Guid? ElementId = null,
    Guid? SourceElementId = null,
    Guid? TargetElementId = null,
    IReadOnlyList<Guid>? AffectedObjectIds = null);

public sealed record InformationFlowResponseDto(
    Guid ProjectId,
    DateTime GeneratedAtUtc,
    InformationFlowParametersDto Parameters,
    InformationFlowSummaryDto Summary,
    IReadOnlyList<InformationFlowNodeDto> Nodes,
    IReadOnlyList<InformationFlowEdgeDto> Edges,
    IReadOnlyList<InformationFlowFindingDto> Findings);

public sealed record SaveInformationFlowViewRequest(
    string Name,
    Guid TargetPackageId,
    bool IncludeIntermediates = true,
    bool IncludeFlow = true,
    bool IncludeInterfacesAndServices = true,
    bool IncludeCrudDerived = true,
    bool IncludeCollaborations = true,
    bool OnlyActiveLifecycle = false,
    Guid? FocusElementId = null,
    int Hops = 1,
    IReadOnlyList<Guid>? FilterElementIds = null);

public sealed record SaveInformationFlowViewResponseDto(
    DiagramViewDto View,
    int PlacedNodeCount,
    int PlacedEdgeCount,
    int SkippedExternalNodeCount,
    IReadOnlyList<string> Warnings);
