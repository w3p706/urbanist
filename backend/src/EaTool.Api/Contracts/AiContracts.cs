namespace EaTool.Api.Contracts;

public sealed record AvailableAiModelDto(
    string Provider,
    string ModelId,
    string DisplayName,
    bool SupportsThinking,
    bool IsDefault);

public sealed record AiStatusResponse(
    bool Configured,
    string Provider,
    string Model,
    string? DefaultProvider = null,
    string? DefaultModelId = null,
    IReadOnlyList<AvailableAiModelDto>? Models = null,
    string? DefaultReasoningEffort = null);

public sealed record GenerateAiDiagramRequest(
    string Prompt,
    string Mode,                // "createView" | "extendView"
    string? Notation = null,    // "ArchiMate" | "UML" | "BPMN"
    Guid? TargetViewId = null,  // Required when Mode == "extendView"
    string? ViewType = null,    // Specific ViewType or null for auto within Notation
    string? ViewName = null,    // Optional custom view name when Mode == "createView"
    Guid? TargetPackageId = null,
    bool ReuseOnly = false,
    string? ReasoningEffort = null,
    string? Provider = null,
    string? ModelId = null); // Optional override: low | medium | high | xhigh | none

public sealed record AiStagedElementDto(
    string RefId,
    bool IsExisting,
    Guid? ExistingElementId,
    bool AlreadyOnTargetView,
    Guid? ExistingViewNodeId,
    string? ParentRefId,
    Guid? PackageId,
    string SuggestedPackageName,
    string ElementType,
    string Title,
    string Alias,
    string Description,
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
    string? MatchedBy = null);

public sealed record AiStagedRelationshipDto(
    string RefId,
    bool IsExisting,
    Guid? ExistingRelationshipId,
    bool AlreadyOnTargetView,
    string SourceRefId,
    string TargetRefId,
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
    string? ConditionExpression = null);

public sealed record AiDraftStatsDto(
    int ReusedElements,
    int NewElements,
    int ReusedRelationships,
    int NewRelationships,
    int RepairAttempts);

public sealed record AiDiagramDraftResponse(
    string Mode,
    string Notation,
    Guid? TargetViewId,
    string ProposedViewName,
    string ProposedViewType,
    string ProposedViewDescription,
    Guid? TargetPackageId,
    string? SuggestedModelRootName,
    string? SuggestedModelNotation,
    string? SuggestedPackageName,
    IReadOnlyList<AiStagedElementDto> Elements,
    IReadOnlyList<AiStagedRelationshipDto> Relationships,
    IReadOnlyList<string> Warnings,
    AiDraftStatsDto Stats);

public sealed record ApplyAiNodeRequest(
    string RefId,
    bool IsExisting,
    Guid? ExistingElementId,
    bool AlreadyOnTargetView,
    Guid? ExistingViewNodeId,
    string? ParentRefId,
    Guid? PackageId,
    string ElementType,
    string Title,
    string? Alias,
    string? Description,
    double X,
    double Y,
    double Width,
    double Height,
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
    string? BpmnDataState = null);

public sealed record ApplyAiEdgeRequest(
    string RefId,
    bool IsExisting,
    Guid? ExistingRelationshipId,
    bool AlreadyOnTargetView,
    string SourceRefId,
    string TargetRefId,
    string RelationshipType,
    string? Name,
    string? Description,
    string? SourceHandle = null,
    string? TargetHandle = null,
    string? AccessType = null,
    string? InfluenceModifier = null,
    bool? IsDirected = null,
    string? SourceMultiplicity = null,
    string? TargetMultiplicity = null,
    string? SourceRole = null,
    string? TargetRole = null,
    string? Stereotype = null,
    bool? IsDefaultFlow = null,
    string? ConditionExpression = null);

public sealed record ApplyAiDiagramRequest(
    string Mode,
    Guid? TargetViewId,
    string ViewName,
    string ViewType,
    string? ViewDescription,
    Guid? TargetPackageId,
    string? SuggestedModelRootName,
    string? SuggestedModelNotation,
    string? SuggestedPackageName,
    IReadOnlyList<ApplyAiNodeRequest> Nodes,
    IReadOnlyList<ApplyAiEdgeRequest> Edges,
    Guid? ViewpointId = null);

public sealed record ApplyAiDiagramResponse(
    DiagramViewDto View,
    IReadOnlyList<ModelRootDto> CreatedModelRoots,
    IReadOnlyList<PackageDto> CreatedPackages,
    IReadOnlyList<ModelElementDto> CreatedElements,
    IReadOnlyList<ModelRelationshipDto> CreatedRelationships,
    IReadOnlyList<ViewNodeDto> CreatedViewNodes,
    IReadOnlyList<ViewEdgeDto> CreatedViewEdges);

public sealed record AiJobLogEntryDto(
    DateTime TimestampUtc,
    string Stage,
    string Message);

public sealed record AiDiagramJobStatusResponse(
    Guid JobId,
    string Status,              // "queued" | "running" | "completed" | "failed" | "cancelled"
    string Stage,               // "queued" | "loading_context" | "thinking" | "generating" | "validating" | "repairing" | "completed" | "failed" | "cancelled"
    string StatusMessage,
    DateTime StartedAtUtc,
    DateTime UpdatedAtUtc,
    int ElapsedMs,
    string? ThinkingPreview,
    IReadOnlyList<string> DiscoveredTitles,
    int ReceivedChars,
    int RepairAttempt,
    IReadOnlyList<AiJobLogEntryDto> Steps,
    AiDiagramDraftResponse? Result = null,
    string? Error = null);

// ============================================================================
// Step 2: AI Semantic Grid Layout Optimizer Contracts
// ============================================================================

public sealed record AiLayoutNodeInput(
    string NodeId,
    string ElementType,
    string Title,
    string? Alias = null,
    string? ParentNodeId = null);

public sealed record AiLayoutEdgeInput(
    string EdgeId,
    string SourceNodeId,
    string TargetNodeId,
    string RelationshipType,
    string? Name = null);

public sealed record OptimizeAiLayoutRequest(
    string ViewType,
    string? ViewName,
    IReadOnlyList<AiLayoutNodeInput> Nodes,
    IReadOnlyList<AiLayoutEdgeInput> Edges,
    string? ReasoningEffort = null,
    string? Provider = null,
    string? ModelId = null);

public sealed record AiGridPlacementDto(
    string NodeId,
    int Row,
    int Col,
    int ColSpan = 1,
    string? BandLabel = null);

public sealed record AiEdgeHandlePlanDto(
    string EdgeId,
    string? SourceHandle,
    string? TargetHandle);

public sealed record AiLayoutPlanResponse(
    string Strategy,
    string Rationale,
    IReadOnlyList<AiGridPlacementDto> Placements,
    IReadOnlyList<AiEdgeHandlePlanDto> EdgeHandles);

public sealed record AiLayoutJobStatusResponse(
    Guid JobId,
    string Status,
    string Stage,
    string StatusMessage,
    DateTime StartedAtUtc,
    DateTime UpdatedAtUtc,
    int ElapsedMs,
    string? ThinkingPreview,
    IReadOnlyList<AiJobLogEntryDto> Steps,
    AiLayoutPlanResponse? Result = null,
    string? Error = null);

public sealed record BatchViewNodeLayoutItem(
    Guid NodeId,
    double X,
    double Y,
    double? Width = null,
    double? Height = null);

public sealed record BatchViewEdgeRoutingItem(
    Guid EdgeId,
    string? SourceHandle,
    string? TargetHandle,
    IReadOnlyList<EdgeWaypointDto>? Waypoints = null);

public sealed record BatchUpdateViewLayoutRequest(
    IReadOnlyList<BatchViewNodeLayoutItem> Nodes,
    IReadOnlyList<BatchViewEdgeRoutingItem> Edges);

// ============================================================================
// Step 3: Talk with your Model (AI Model Chat with Tool Calling)
// ============================================================================

public sealed record AiChatToolCallDto(
    string ToolName,
    string Kind,                // "read" | "edit" | "comment" | "diagram"
    string Summary,
    bool Success,
    string? TargetType = null,  // "Element" | "Relationship" | "View" | "Package" | "Comment"
    Guid? TargetId = null,
    string? TargetLabel = null,
    string? Error = null,
    Guid? ProjectId = null);   // workspace the tool ran in (tenant chat deep links)

/// <summary>Persisted reference to an entity card the assistant presented (no figures; resolved live on read).</summary>
public sealed record AiChatCardRefDto(
    Guid ProjectId,
    string EntityKind,          // "Element" | "View"
    Guid EntityId,
    string? Reason = null);

/// <summary>Live-resolved entity card. <see cref="Entity"/> is null when <see cref="Unavailable"/> is true.</summary>
public sealed record AiChatEntityCardDto(
    Guid ProjectId,
    string EntityKind,
    Guid EntityId,
    string? Reason,
    string ProjectName,
    OwnedEntityItemDto? Entity,
    bool Unavailable,
    bool Minimal = false);      // true: element without owner/quality relevance (title/type/path only)

public sealed record AiChatMessageDto(
    Guid Id,
    Guid ThreadId,
    string Role,                // "user" | "assistant"
    string Content,
    IReadOnlyList<AiChatToolCallDto> ToolCalls,
    DateTime CreatedAt,
    string? ThinkingContent = null,
    string? ModelLabel = null,
    IReadOnlyList<AiChatEntityCardDto>? Cards = null);

public sealed record AiChatThreadSummaryDto(
    Guid Id,
    Guid? ProjectId,
    string Title,
    bool AllowMutations,
    int MessageCount,
    DateTime CreatedAt,
    DateTime UpdatedAt,
    string? PreferredProvider = null,
    string? PreferredModelId = null,
    string? ReasoningEffort = null,
    string? AiAudience = null);

public sealed record AiChatThreadDetailDto(
    Guid Id,
    Guid? ProjectId,
    string Title,
    bool AllowMutations,
    DateTime CreatedAt,
    DateTime UpdatedAt,
    IReadOnlyList<AiChatMessageDto> Messages,
    string? PreferredProvider = null,
    string? PreferredModelId = null,
    string? ReasoningEffort = null,
    string? AiAudience = null);

public sealed record CreateAiChatThreadRequest(
    string? Title = null,
    bool? AllowMutations = null,
    string? PreferredProvider = null,
    string? PreferredModelId = null,
    string? ReasoningEffort = null,
    string? AiAudience = null);

public sealed record UpdateAiChatThreadRequest(
    string? Title = null,
    bool? AllowMutations = null,
    string? PreferredProvider = null,
    string? PreferredModelId = null,
    string? ReasoningEffort = null,
    string? AiAudience = null);

/// <summary>Reference the user came from when opening the tenant chat (card/row with the AI icon).</summary>
public sealed record AiChatFocusDto(
    string Source,              // "dashboard-card" | "finding" | "owned-entity" | "workspace"
    string Label,
    Guid? ProjectId = null,
    Guid? EntityId = null,
    string? DashboardFilter = null);

public sealed record AiChatUiContextDto(
    Guid? ActiveViewId = null,
    Guid? SelectedElementId = null,
    Guid? SelectedRelationshipId = null,
    AiChatFocusDto? Focus = null);

public sealed record SendAiChatMessageRequest(
    string Message,
    bool? AllowMutations = null,
    AiChatUiContextDto? Context = null,
    string? ReasoningEffort = null,
    string? Provider = null,
    string? ModelId = null);

public sealed record AiChatJobStatusResponse(
    Guid JobId,
    Guid ThreadId,
    string Status,              // "queued" | "running" | "completed" | "failed" | "cancelled"
    string Stage,               // "queued" | "loading_context" | "thinking" | "tool_calling" | "responding" | "completed" | "failed" | "cancelled"
    string StatusMessage,
    DateTime StartedAtUtc,
    DateTime UpdatedAtUtc,
    int ElapsedMs,
    string? ThinkingPreview,
    string? StreamingAnswerPreview,
    IReadOnlyList<AiChatToolCallDto> ToolCalls,
    IReadOnlyList<AiJobLogEntryDto> Steps,
    AiChatMessageDto? UserMessage = null,
    AiChatMessageDto? AssistantMessage = null,
    string? ThreadTitle = null,
    string? Error = null,
    AiDiagramDraftResponse? StagedDiagramDraft = null,
    string? StagedDiagramPrompt = null,
    string? ThinkingContent = null,
    IReadOnlyList<AiChatEntityCardDto>? Cards = null);
