using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using EaTool.Api.Contracts;
using EaTool.Api.Data;
using EaTool.Api.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Options;

namespace EaTool.Api.Services.Ai;

public sealed class AiDraftForbiddenException(string message) : Exception(message);

public sealed class AiDraftConflictException(string message) : Exception(message);

public sealed class AiDiagramService
{
    private static readonly JsonSerializerOptions LlmJsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true
    };

    private static readonly Regex NormalizeRegex = new(@"[\s\-_./]+", RegexOptions.Compiled);
    private static readonly Regex StreamTitleRegex = new("\"title\"\\s*:\\s*\"([^\"]{2,80})\"", RegexOptions.Compiled);
    private static readonly Regex StreamReuseIdRegex = new("\"existingElementId\"\\s*:\\s*\"([0-9a-fA-F\\-]{36})\"", RegexOptions.Compiled);
    private static readonly Regex StreamRelTypeRegex = new("\"relationshipType\"\\s*:\\s*\"([^\"]+)\"", RegexOptions.Compiled);

    private static readonly HashSet<string> ScopedBpmnElementTypes = new(StringComparer.Ordinal)
    {
        ElementTypes.BpmnStartEvent,
        ElementTypes.BpmnIntermediateCatchEvent,
        ElementTypes.BpmnIntermediateThrowEvent,
        ElementTypes.BpmnBoundaryEvent,
        ElementTypes.BpmnEndEvent,
        ElementTypes.BpmnExclusiveGateway,
        ElementTypes.BpmnParallelGateway,
        ElementTypes.BpmnInclusiveGateway,
        ElementTypes.BpmnEventBasedGateway,
        ElementTypes.BpmnComplexGateway,
        ElementTypes.BpmnLane,
        ElementTypes.BpmnTextAnnotation,
        ElementTypes.BpmnGroup
    };

    private readonly EaToolDbContext _db;
    private readonly IAiChatClientProvider _chatClientProvider;
    private readonly AiModelContextBuilder _contextBuilder;
    private readonly CollaborationNotifier _notifier;
    private readonly AiOptions _options;
    private readonly ILogger<AiDiagramService> _logger;

    public AiDiagramService(
        EaToolDbContext db,
        IAiChatClientProvider chatClientProvider,
        AiModelContextBuilder contextBuilder,
        CollaborationNotifier notifier,
        IOptions<AiOptions> options,
        ILogger<AiDiagramService> logger)
    {
        _db = db;
        _chatClientProvider = chatClientProvider;
        _contextBuilder = contextBuilder;
        _notifier = notifier;
        _options = options.Value;
        _logger = logger;
    }

    public Task<AiStatusResponse> GetStatusAsync(CancellationToken ct = default) =>
        _chatClientProvider.GetStatusAsync(ct);

    public async Task<AiDiagramDraftResponse> GenerateDraftAsync(
        Guid projectId,
        GenerateAiDiagramRequest request,
        CancellationToken ct,
        Action<AiJobProgressUpdate>? onProgress = null,
        ProjectAccessResult? access = null)
    {
        if (string.IsNullOrWhiteSpace(request.Prompt))
        {
            throw new ArgumentException("Bitte eine Textbeschreibung für die View eingeben.");
        }

        var mode = string.Equals(request.Mode, "extendView", StringComparison.OrdinalIgnoreCase)
            ? "extendView"
            : "createView";

        onProgress?.Invoke(new AiJobProgressUpdate(
            Stage: "loading_context",
            StatusMessage: "Lade bestehende Modellelemente, Packages & Beziehungen …",
            AppendStep: true));

        var snapshot = await LoadProjectSnapshotAsync(projectId, mode == "extendView" ? request.TargetViewId : null, ct);

        if (mode == "extendView" && snapshot.ActiveView is null)
        {
            throw new ArgumentException("Die zu erweiternde Ziel-View wurde im Workspace nicht gefunden.");
        }

        HashSet<Guid>? editablePackageIds = null;
        if (access is not null)
        {
            var packageOwners = await new ProjectAccessService(_db).ResolveEffectivePackageOwnersAsync(projectId, ct);
            editablePackageIds = snapshot.Packages
                .Where(p => access.CanEditPackageOwner(packageOwners.GetValueOrDefault(p.Id)))
                .Select(p => p.Id)
                .ToHashSet();
        }

        // Resolve notation & target ViewType
        var notation = ResolveNotation(request, snapshot);
        var requestedViewType = mode == "extendView"
            ? snapshot.ActiveView!.ViewType
            : (!string.IsNullOrWhiteSpace(request.ViewType) && ViewTypes.IsValid(request.ViewType)
                ? request.ViewType
                : null);

        var targetPackageId = ResolveTargetPackageId(request.TargetPackageId, snapshot, notation, editablePackageIds);
        var systemPrompt = _contextBuilder.BuildSystemPrompt(notation, requestedViewType, request.ReuseOnly, mode);
        var userPrompt = _contextBuilder.BuildUserPrompt(
            snapshot,
            request.Prompt,
            notation,
            requestedViewType,
            request.ViewName,
            targetPackageId,
            mode,
            editablePackageIds);

        var resolvedClient = await _chatClientProvider.ResolveClientAsync(request.Provider, request.ModelId, ct);
        var chatClient = resolvedClient.Client;
        var messages = new List<ChatMessage>
        {
            new(ChatRole.System, systemPrompt),
            new(ChatRole.User, userPrompt)
        };

        var reasoningOptions = BuildReasoningOptions(request.ReasoningEffort, resolvedClient.Provider);
        var effortLabel = GetEffectiveReasoningEffortLabel(request.ReasoningEffort, resolvedClient.Provider);
        var omitTemperature = resolvedClient.SupportsThinking ||
                              reasoningOptions is not null ||
                              resolvedClient.Provider.Equals(AiProviders.Gemini, StringComparison.OrdinalIgnoreCase) ||
                              resolvedClient.Provider.Equals(AiProviders.Anthropic, StringComparison.OrdinalIgnoreCase);

        var chatOptions = new ChatOptions
        {
            // Omit temperature for reasoning / Gemini / Anthropic requests so models keep their calibrated default
            Temperature = omitTemperature ? null : 0.15f,
            // Do not cap MaxOutputTokens low (e.g. 4096), because thinking models share this budget with thought tokens
            MaxOutputTokens = _options.MaxOutputTokens,
            Reasoning = reasoningOptions,
            ResponseFormat = ChatResponseFormat.Json
        };

        var thinkingLabel = string.IsNullOrWhiteSpace(effortLabel) ? "" : $", Thinking: {effortLabel}";
        onProgress?.Invoke(new AiJobProgressUpdate(
            Stage: "thinking",
            StatusMessage: $"Kontext geladen ({snapshot.Elements.Count} Bestandselemente, {snapshot.Relationships.Count} Beziehungen). {resolvedClient.Provider} ({resolvedClient.ModelId}{thinkingLabel}) denkt nach …",
            AppendStep: true));

        var elementTitlesById = snapshot.Elements.ToDictionary(e => e.Id.ToString("D"), e => e.Title, StringComparer.OrdinalIgnoreCase);
        var rawReply = await InvokeLlmStreamingAsync(chatClient, resolvedClient.Provider, resolvedClient.ModelId, messages, chatOptions, elementTitlesById, repairAttempt: 0, onProgress, ct);
        var llmDraft = ParseLlmDraft(rawReply);

        onProgress?.Invoke(new AiJobProgressUpdate(
            Stage: "validating",
            StatusMessage: $"Prüfe {notation}-Metamodellregeln & matche Bestandselemente …",
            AppendStep: true));

        var repairAttempts = 0;
        var maxRepairs = Math.Clamp(_options.MaxRepairAttempts, 0, 2);

        ResolvedDraft resolved = ResolveAndValidateDraft(
            llmDraft,
            snapshot,
            mode,
            notation,
            requestedViewType,
            request.ViewName,
            targetPackageId,
            request.ReuseOnly,
            editablePackageIds);

        while (resolved.RepairableErrors.Count > 0 && repairAttempts < maxRepairs)
        {
            repairAttempts++;
            _logger.LogInformation(
                "AI draft for project {ProjectId} triggered self-repair attempt {Attempt} due to {Count} metamodel error(s).",
                projectId,
                repairAttempts,
                resolved.RepairableErrors.Count);

            onProgress?.Invoke(new AiJobProgressUpdate(
                Stage: "repairing",
                StatusMessage: $"Metamodell-Korrektur (Durchlauf {repairAttempts}): {resolved.RepairableErrors.Count} Regelverstösse werden automatisch behoben …",
                RepairAttempt: repairAttempts,
                AppendStep: true));

            messages.Add(new ChatMessage(ChatRole.Assistant, rawReply));
            messages.Add(new ChatMessage(ChatRole.User, BuildRepairPrompt(resolved.RepairableErrors)));

            rawReply = await InvokeLlmStreamingAsync(chatClient, resolvedClient.Provider, resolvedClient.ModelId, messages, chatOptions, elementTitlesById, repairAttempts, onProgress, ct);
            var repairedLlmDraft = ParseLlmDraft(rawReply);

            resolved = ResolveAndValidateDraft(
                repairedLlmDraft,
                snapshot,
                mode,
                notation,
                requestedViewType,
                request.ViewName,
                targetPackageId,
                request.ReuseOnly,
                editablePackageIds);
        }

        // Convert any remaining unrepairable errors into user-visible warnings and finalize cleanly
        var finalWarnings = new List<string>(resolved.Warnings);
        foreach (var err in resolved.RepairableErrors)
        {
            finalWarnings.Add($"Hinweis (übersprungen): {err}");
        }

        var defaultRootName = notation switch
        {
            ModelNotations.Uml => "UML Modell",
            ModelNotations.Bpmn => "Geschäftsprozesse (BPMN 2.0.2)",
            _ => "ArchiMate Modell"
        };

        var defaultPkgName = !string.IsNullOrWhiteSpace(resolved.ProposedViewName)
            ? resolved.ProposedViewName
            : "Allgemein";

        var stats = new AiDraftStatsDto(
            ReusedElements: resolved.Elements.Count(e => e.IsExisting),
            NewElements: resolved.Elements.Count(e => !e.IsExisting),
            ReusedRelationships: resolved.Relationships.Count(r => r.IsExisting),
            NewRelationships: resolved.Relationships.Count(r => !r.IsExisting),
            RepairAttempts: repairAttempts);

        return new AiDiagramDraftResponse(
            Mode: mode,
            Notation: notation,
            TargetViewId: snapshot.ActiveView?.Id,
            ProposedViewName: resolved.ProposedViewName,
            ProposedViewType: resolved.ProposedViewType,
            ProposedViewDescription: resolved.ProposedViewDescription,
            TargetPackageId: targetPackageId,
            SuggestedModelRootName: targetPackageId.HasValue ? null : defaultRootName,
            SuggestedModelNotation: targetPackageId.HasValue ? null : notation,
            SuggestedPackageName: targetPackageId.HasValue ? null : defaultPkgName,
            Elements: resolved.Elements,
            Relationships: resolved.Relationships,
            Warnings: finalWarnings,
            Stats: stats);
    }

    public async Task<ApplyAiDiagramResponse> ApplyDraftAsync(
        Guid projectId,
        ApplyAiDiagramRequest request,
        CancellationToken ct,
        ProjectAccessResult access)
    {
        var projectExists = await _db.Projects.AsNoTracking().AnyAsync(p => p.Id == projectId, ct);
        if (!projectExists)
        {
            throw new KeyNotFoundException("Workspace nicht gefunden.");
        }

        if (!access.CanEdit)
        {
            throw new AiDraftForbiddenException("Keine Schreibberechtigung für diesen Workspace.");
        }

        var mode = string.Equals(request.Mode, "extendView", StringComparison.OrdinalIgnoreCase)
            ? "extendView"
            : "createView";

        if (!ViewTypes.IsValid(request.ViewType))
        {
            throw new ArgumentException($"Ungültiger ViewType '{request.ViewType}'.");
        }

        if (mode == "createView" && string.IsNullOrWhiteSpace(request.ViewName))
        {
            throw new ArgumentException("View-Name ist erforderlich.");
        }

        // 1. Load existing project metadata, package authorities, elements, and relationships read-only
        var packageOwners = await new ProjectAccessService(_db).ResolveEffectivePackageOwnersAsync(projectId, ct);

        var existingElementsById = await _db.ModelElements
            .AsNoTracking()
            .Where(e => e.ProjectId == projectId)
            .ToDictionaryAsync(e => e.Id, ct);

        var existingRelationships = await _db.ModelRelationships
            .AsNoTracking()
            .Where(r => r.ProjectId == projectId)
            .ToListAsync(ct);

        var existingRelByKey = existingRelationships
            .GroupBy(r => (r.SourceElementId, r.TargetElementId, r.RelationshipType))
            .ToDictionary(g => g.Key, g => g.First());

        // 2. Load & authorize target view (extendView) before any mutations
        DiagramView? existingTargetView = null;
        var existingViewNodesById = new Dictionary<Guid, ViewNode>();
        var existingEdgeKeys = new HashSet<(Guid RelationshipId, Guid SourceNodeId, Guid TargetNodeId)>();

        if (mode == "extendView")
        {
            if (!request.TargetViewId.HasValue)
            {
                throw new ArgumentException("TargetViewId ist für extendView erforderlich.");
            }

            existingTargetView = await _db.DiagramViews
                .Include(v => v.Nodes)
                .Include(v => v.Edges)
                .SingleOrDefaultAsync(v => v.Id == request.TargetViewId.Value && v.ProjectId == projectId, ct)
                ?? throw new KeyNotFoundException("Ziel-View wurde nicht gefunden.");

            if (!access.CanEditEntityContent(packageOwners.GetValueOrDefault(existingTargetView.PackageId), existingTargetView.OwnerUserId))
            {
                throw new AiDraftForbiddenException("Keine Schreibberechtigung: Diese View steht unter der Pflegehoheit einer anderen Abteilung.");
            }

            if (existingTargetView.IsLocked)
            {
                throw new AiDraftConflictException("Die View ist schreibgeschützt. Bitte hebe zuerst den Schreibschutz auf.");
            }

            foreach (var n in existingTargetView.Nodes)
            {
                existingViewNodesById[n.Id] = n;
            }

            foreach (var e in existingTargetView.Edges)
            {
                if (e.SourceNodeId is { } sourceNodeId && e.TargetNodeId is { } targetNodeId)
                    existingEdgeKeys.Add((e.RelationshipId, sourceNodeId, targetNodeId));
            }
        }

        // 3. Resolve & authorize target package (or prepare ModelRoot + Package in empty workspace)
        Guid resolvedTargetPackageId;
        var targetPackageEditable = false;
        ModelRoot? pendingModelRoot = null;
        Package? pendingPackage = null;

        if (request.TargetPackageId.HasValue)
        {
            if (!packageOwners.ContainsKey(request.TargetPackageId.Value))
            {
                throw new ArgumentException("Ziel-Package wurde im Workspace nicht gefunden.");
            }

            var pkgEditable = access.CanEditPackageOwner(packageOwners.GetValueOrDefault(request.TargetPackageId.Value));
            if (mode == "createView" && !pkgEditable)
            {
                throw new AiDraftForbiddenException("Keine Schreibberechtigung: Das ausgewählte Ziel-Package steht unter der Pflegehoheit einer anderen Abteilung.");
            }

            if (mode == "extendView" &&
                request.TargetPackageId.Value != existingTargetView!.PackageId &&
                !pkgEditable)
            {
                throw new AiDraftForbiddenException("Keine Schreibberechtigung: Das ausgewählte Ziel-Package steht unter der Pflegehoheit einer anderen Abteilung.");
            }

            resolvedTargetPackageId = request.TargetPackageId.Value;
            targetPackageEditable = pkgEditable;
        }
        else if (mode == "extendView")
        {
            resolvedTargetPackageId = existingTargetView!.PackageId;
            targetPackageEditable = access.CanEditPackageOwner(packageOwners.GetValueOrDefault(resolvedTargetPackageId));
        }
        else
        {
            var orderedPackageIds = await _db.Packages
                .AsNoTracking()
                .Where(p => p.ProjectId == projectId)
                .OrderBy(p => p.SortOrder)
                .ThenBy(p => p.Name)
                .Select(p => p.Id)
                .ToListAsync(ct);

            if (orderedPackageIds.Count > 0)
            {
                var editablePkgId = orderedPackageIds
                    .Cast<Guid?>()
                    .FirstOrDefault(id => access.CanEditPackageOwner(packageOwners.GetValueOrDefault(id!.Value)));

                if (!editablePkgId.HasValue)
                {
                    throw new AiDraftForbiddenException("Keine Schreibberechtigung: Im Workspace existiert kein Package unter deiner Pflegehoheit.");
                }

                resolvedTargetPackageId = editablePkgId.Value;
                targetPackageEditable = true;
            }
            else
            {
                if (!access.IsProjectOwnerEditor)
                {
                    throw new AiDraftForbiddenException("Nur Mitglieder des Workspace-Owner-Teams mit der Rolle Bearbeiten können neue Modelle und Top-Level-Packages anlegen.");
                }

                var inferredNotation = !string.IsNullOrWhiteSpace(request.SuggestedModelNotation) &&
                                       ModelNotations.IsValid(request.SuggestedModelNotation)
                    ? request.SuggestedModelNotation
                    : AiModelContextBuilder.InferNotationFromViewType(request.ViewType);

                pendingModelRoot = new ModelRoot
                {
                    Id = Guid.NewGuid(),
                    ProjectId = projectId,
                    Name = string.IsNullOrWhiteSpace(request.SuggestedModelRootName)
                        ? $"{inferredNotation} Modell"
                        : request.SuggestedModelRootName.Trim(),
                    Notation = inferredNotation,
                    SortOrder = 0
                };

                pendingPackage = new Package
                {
                    Id = Guid.NewGuid(),
                    ProjectId = projectId,
                    ModelRootId = pendingModelRoot.Id,
                    ParentPackageId = null,
                    Name = string.IsNullOrWhiteSpace(request.SuggestedPackageName)
                        ? "Allgemein"
                        : request.SuggestedPackageName.Trim(),
                    Description = "Automatisch durch KI-Diagrammassistent angelegt.",
                    SortOrder = 0
                };

                resolvedTargetPackageId = pendingPackage.Id;
                targetPackageEditable = true;
            }
        }

        // 4. Validate & authorize all new ModelElements in memory before any DB write
        var createdModelRoots = pendingModelRoot is not null ? new List<ModelRoot> { pendingModelRoot } : new List<ModelRoot>();
        var createdPackages = pendingPackage is not null ? new List<Package> { pendingPackage } : new List<Package>();
        var createdElements = new List<ModelElement>();
        var createdRelationships = new List<ModelRelationship>();
        var createdViewNodes = new List<ViewNode>();
        var createdViewEdges = new List<ViewEdge>();

        var refToElement = new Dictionary<string, (Guid ElementId, string ElementType)>(StringComparer.Ordinal);

        foreach (var nodeReq in request.Nodes)
        {
            if (string.IsNullOrWhiteSpace(nodeReq.RefId) || refToElement.ContainsKey(nodeReq.RefId))
            {
                continue;
            }

            if (nodeReq.IsExisting && nodeReq.ExistingElementId.HasValue &&
                existingElementsById.TryGetValue(nodeReq.ExistingElementId.Value, out var existingEl))
            {
                refToElement[nodeReq.RefId] = (existingEl.Id, existingEl.ElementType);
                continue;
            }

            if (!ElementTypes.IsValid(nodeReq.ElementType))
            {
                throw new ArgumentException($"Ungültiger ElementType '{nodeReq.ElementType}' für '{nodeReq.Title}'.");
            }

            if (string.IsNullOrWhiteSpace(nodeReq.Title) && !ElementTypes.IsJunction(nodeReq.ElementType))
            {
                throw new ArgumentException("Jedes neue Element benötigt einen Titel.");
            }

            var trimmedTitle = nodeReq.Title?.Trim() ?? string.Empty;
            Guid pkgId;
            if (nodeReq.PackageId.HasValue)
            {
                if (!packageOwners.ContainsKey(nodeReq.PackageId.Value))
                {
                    throw new ArgumentException($"Ziel-Package '{nodeReq.PackageId.Value}' für Element „{trimmedTitle}“ wurde im Workspace nicht gefunden.");
                }

                if (!access.CanEditPackageOwner(packageOwners.GetValueOrDefault(nodeReq.PackageId.Value)))
                {
                    throw new AiDraftForbiddenException($"Keine Schreibberechtigung: Das Ziel-Package für Element „{trimmedTitle}“ steht unter der Pflegehoheit einer anderen Abteilung.");
                }

                pkgId = nodeReq.PackageId.Value;
            }
            else
            {
                if (!targetPackageEditable)
                {
                    throw new AiDraftForbiddenException($"Keine Schreibberechtigung: Das Ziel-Package für Element „{trimmedTitle}“ steht unter der Pflegehoheit einer anderen Abteilung.");
                }

                pkgId = resolvedTargetPackageId;
            }

            var cleanEventDef = CleanBpmnEventDef(nodeReq.ElementType, nodeReq.BpmnEventDefinition);
            var cleanLoop = CleanBpmnLoop(nodeReq.ElementType, nodeReq.BpmnLoopCharacteristic);
            var cleanDataState = string.IsNullOrWhiteSpace(nodeReq.BpmnDataState) ? null : nodeReq.BpmnDataState.Trim();
            var isBpmn = BpmnRelationshipMatrix.IsBpmnElement(nodeReq.ElementType);

            if (isBpmn && !BpmnRelationshipMatrix.ValidateElementProperties(
                    nodeReq.ElementType,
                    cleanEventDef,
                    nodeReq.BpmnIsInterrupting,
                    cleanLoop,
                    nodeReq.BpmnIsForCompensation,
                    nodeReq.BpmnIsAdHoc,
                    nodeReq.BpmnIsExpanded,
                    nodeReq.BpmnIsCollection,
                    cleanDataState,
                    out var bpmnPropError))
            {
                throw new ArgumentException($"Ungültige BPMN-Eigenschaften bei '{nodeReq.Title}': {bpmnPropError}");
            }

            var newElement = new ModelElement
            {
                Id = Guid.NewGuid(),
                ProjectId = projectId,
                PackageId = pkgId,
                ElementType = nodeReq.ElementType,
                Title = trimmedTitle,
                Alias = (nodeReq.Alias ?? string.Empty).Trim(),
                Description = (nodeReq.Description ?? string.Empty).Trim(),
                Stereotype = string.IsNullOrWhiteSpace(nodeReq.Stereotype) ? null : Truncate(nodeReq.Stereotype.Trim(), 100),
                AttributesJson = DtoMapper.SerializeStringList(nodeReq.Attributes),
                OperationsJson = DtoMapper.SerializeStringList(nodeReq.Operations),
                BpmnEventDefinition = isBpmn ? cleanEventDef : null,
                BpmnIsInterrupting = isBpmn ? nodeReq.BpmnIsInterrupting : null,
                BpmnLoopCharacteristic = isBpmn ? cleanLoop : null,
                BpmnIsForCompensation = isBpmn ? nodeReq.BpmnIsForCompensation : null,
                BpmnIsAdHoc = isBpmn ? nodeReq.BpmnIsAdHoc : null,
                BpmnIsExpanded = isBpmn ? nodeReq.BpmnIsExpanded : null,
                BpmnIsCollection = isBpmn ? nodeReq.BpmnIsCollection : null,
                BpmnDataState = isBpmn ? cleanDataState : null,
                UpdatedAt = DateTime.UtcNow
            };

            createdElements.Add(newElement);
            refToElement[nodeReq.RefId] = (newElement.Id, newElement.ElementType);
        }

        // 5. Prepare ViewNodes in topological ParentRefId order in memory
        var targetViewId = existingTargetView?.Id ?? Guid.NewGuid();
        var orderedNodes = OrderNodesTopologically(request.Nodes);
        var refToViewNodeId = new Dictionary<string, Guid>(StringComparer.Ordinal);
        var nodeIdToElementType = new Dictionary<Guid, string>();

        foreach (var existingNode in existingViewNodesById.Values)
        {
            if (existingElementsById.TryGetValue(existingNode.ElementId, out var el))
            {
                nodeIdToElementType[existingNode.Id] = el.ElementType;
            }
        }

        foreach (var nodeReq in orderedNodes)
        {
            if (!refToElement.TryGetValue(nodeReq.RefId, out var elInfo))
            {
                continue;
            }

            if (nodeReq.AlreadyOnTargetView && nodeReq.ExistingViewNodeId.HasValue &&
                existingViewNodesById.ContainsKey(nodeReq.ExistingViewNodeId.Value))
            {
                refToViewNodeId[nodeReq.RefId] = nodeReq.ExistingViewNodeId.Value;
                continue;
            }

            Guid? parentNodeId = null;
            if (!string.IsNullOrWhiteSpace(nodeReq.ParentRefId) &&
                refToViewNodeId.TryGetValue(nodeReq.ParentRefId, out var resolvedParentNodeId) &&
                nodeIdToElementType.TryGetValue(resolvedParentNodeId, out var parentElType) &&
                IsAllowedAiParentChild(parentElType, elInfo.ElementType, out _))
            {
                parentNodeId = resolvedParentNodeId;
            }

            var (defaultW, defaultH) = ElementTypes.IsJunction(elInfo.ElementType) ? (20d, 20d)
            : BpmnRelationshipMatrix.IsBpmnElement(elInfo.ElementType)
                ? BpmnRelationshipMatrix.GetDefaultNodeSize(elInfo.ElementType)
                : (220d, 100d);

            var viewNode = new ViewNode
            {
                Id = Guid.NewGuid(),
                ViewId = targetViewId,
                ElementId = elInfo.ElementId,
                ParentNodeId = parentNodeId,
                X = double.IsFinite(nodeReq.X) ? Math.Round(nodeReq.X) : 80,
                Y = double.IsFinite(nodeReq.Y) ? Math.Round(nodeReq.Y) : 80,
                Width = double.IsFinite(nodeReq.Width) && nodeReq.Width > 0 ? Math.Round(nodeReq.Width) : defaultW,
                Height = double.IsFinite(nodeReq.Height) && nodeReq.Height > 0 ? Math.Round(nodeReq.Height) : defaultH
            };

            createdViewNodes.Add(viewNode);
            refToViewNodeId[nodeReq.RefId] = viewNode.Id;
            nodeIdToElementType[viewNode.Id] = elInfo.ElementType;
        }

        // 6. Validate & prepare new ModelRelationships & ViewEdges in memory
        bool CanAuthorEndpoint(Guid id) =>
            !existingElementsById.TryGetValue(id, out var endpoint) ||
            access.CanAuthorRelationshipEndpoint(endpoint.CatalogEntryId, packageOwners.GetValueOrDefault(endpoint.PackageId), endpoint.OwnerUserId);

        foreach (var edgeReq in request.Edges)
        {
            if (edgeReq.AlreadyOnTargetView)
            {
                continue;
            }

            if (!refToElement.TryGetValue(edgeReq.SourceRefId, out var srcEl) ||
                !refToElement.TryGetValue(edgeReq.TargetRefId, out var tgtEl) ||
                !refToViewNodeId.TryGetValue(edgeReq.SourceRefId, out var srcNodeId) ||
                !refToViewNodeId.TryGetValue(edgeReq.TargetRefId, out var tgtNodeId))
            {
                continue;
            }

            Guid relationshipId;
            var relKey = (srcEl.ElementId, tgtEl.ElementId, edgeReq.RelationshipType);

            if (edgeReq.IsExisting && edgeReq.ExistingRelationshipId.HasValue &&
                existingRelationships.Any(r => r.Id == edgeReq.ExistingRelationshipId.Value))
            {
                relationshipId = edgeReq.ExistingRelationshipId.Value;
            }
            else if (existingRelByKey.TryGetValue(relKey, out var existingRel))
            {
                relationshipId = existingRel.Id;
            }
            else
            {
                var accessType = edgeReq.RelationshipType == RelationshipTypes.Access && AccessTypes.IsValid(edgeReq.AccessType)
                    ? edgeReq.AccessType
                    : null;
                var influenceMod = edgeReq.RelationshipType == RelationshipTypes.Influence && !string.IsNullOrWhiteSpace(edgeReq.InfluenceModifier)
                    ? Truncate(edgeReq.InfluenceModifier.Trim(), 20)
                    : null;
                var isDirected = edgeReq.RelationshipType == RelationshipTypes.Association ? edgeReq.IsDirected : null;
                var supportsMult = UmlRelationshipMatrix.MultiplicityRelationships.Contains(edgeReq.RelationshipType);
                var srcMult = supportsMult && !string.IsNullOrWhiteSpace(edgeReq.SourceMultiplicity) ? Truncate(edgeReq.SourceMultiplicity.Trim(), 40) : null;
                var tgtMult = supportsMult && !string.IsNullOrWhiteSpace(edgeReq.TargetMultiplicity) ? Truncate(edgeReq.TargetMultiplicity.Trim(), 40) : null;
                var srcRole = supportsMult && !string.IsNullOrWhiteSpace(edgeReq.SourceRole) ? Truncate(edgeReq.SourceRole.Trim(), 100) : null;
                var tgtRole = supportsMult && !string.IsNullOrWhiteSpace(edgeReq.TargetRole) ? Truncate(edgeReq.TargetRole.Trim(), 100) : null;
                var stereo = !string.IsNullOrWhiteSpace(edgeReq.Stereotype) ? Truncate(edgeReq.Stereotype.Trim(), 100) : null;
                var isDefaultFlow = edgeReq.RelationshipType == RelationshipTypes.SequenceFlow ? edgeReq.IsDefaultFlow : null;
                var condExpr = edgeReq.RelationshipType == RelationshipTypes.SequenceFlow && isDefaultFlow != true && !string.IsNullOrWhiteSpace(edgeReq.ConditionExpression)
                    ? Truncate(edgeReq.ConditionExpression.Trim(), 500)
                    : null;

                if (!ArchiMateRelationshipMatrix.ValidateRelationship(
                        srcEl.ElementType,
                        tgtEl.ElementType,
                        edgeReq.RelationshipType,
                        accessType,
                        influenceMod,
                        isDirected,
                        out var relError,
                        out _,
                        srcMult,
                        tgtMult,
                        srcRole,
                        tgtRole,
                        stereo,
                        isDefaultFlow,
                        condExpr))
                {
                    _logger.LogWarning("Skipping invalid relationship during AI apply: {Error}", relError);
                    continue;
                }

                if (!CanAuthorEndpoint(srcEl.ElementId) && !CanAuthorEndpoint(tgtEl.ElementId))
                {
                    throw new AiDraftForbiddenException("Keine Pflegeberechtigung für die Endpunkte dieser Beziehung.");
                }

                var newRel = new ModelRelationship
                {
                    Id = Guid.NewGuid(),
                    ProjectId = projectId,
                    SourceElementId = srcEl.ElementId,
                    TargetElementId = tgtEl.ElementId,
                    RelationshipType = edgeReq.RelationshipType,
                    Name = (edgeReq.Name ?? string.Empty).Trim(),
                    Description = (edgeReq.Description ?? string.Empty).Trim(),
                    AccessType = accessType,
                    InfluenceModifier = influenceMod,
                    IsDirected = isDirected,
                    SourceMultiplicity = srcMult,
                    TargetMultiplicity = tgtMult,
                    SourceRole = srcRole,
                    TargetRole = tgtRole,
                    Stereotype = stereo,
                    IsDefaultFlow = isDefaultFlow,
                    ConditionExpression = condExpr
                };

                createdRelationships.Add(newRel);
                existingRelByKey[relKey] = newRel;
                relationshipId = newRel.Id;
            }

            if (existingEdgeKeys.Add((relationshipId, srcNodeId, tgtNodeId)))
            {
                var viewEdge = new ViewEdge
                {
                    Id = Guid.NewGuid(),
                    ViewId = targetViewId,
                    RelationshipId = relationshipId,
                    SourceNodeId = srcNodeId,
                    TargetNodeId = tgtNodeId,
                    SourceHandle = EdgeHandles.IsValidOrNull(edgeReq.SourceHandle) ? edgeReq.SourceHandle : null,
                    TargetHandle = EdgeHandles.IsValidOrNull(edgeReq.TargetHandle) ? edgeReq.TargetHandle : null
                };
                createdViewEdges.Add(viewEdge);
            }
        }

        // 7. Persist atomically only after all permissions and validations passed
        DiagramView targetView;
        string? generatedShortCode = mode == "createView"
            ? await ViewShortCodeGenerator.GenerateUniqueAsync(_db, ct: ct)
            : null;

        await using var tx = await _db.Database.BeginTransactionAsync(ct);
        if (mode == "createView" && request.ViewpointId.HasValue)
        {
            var viewpoints = new ViewpointService(_db);
            await viewpoints.LockWorkspaceTenantAsync(projectId, ct);
            var error = await viewpoints.ValidateAssignmentAsync(projectId, request.ViewpointId, request.ViewType, ct);
            if (error is not null) throw new ArgumentException(error);
        }

        var junctionRules = await RelationshipRuleService.ValidateJunctionChangesAsync(
            _db, projectId, createdRelationships.Select(JunctionGraphRelationship.From).ToList(),
            createdElements.ToDictionary(element => element.Id, element => element.ElementType), ct);
        if (junctionRules.Errors.FirstOrDefault() is { } violation)
            throw new ArgumentException(violation.Message);

        if (pendingModelRoot is not null && pendingPackage is not null)
        {
            _db.ModelRoots.Add(pendingModelRoot);
            _db.Packages.Add(pendingPackage);
            await _db.SaveChangesAsync(ct);
        }

        if (mode == "createView")
        {
            targetView = new DiagramView
            {
                Id = targetViewId,
                ProjectId = projectId,
                PackageId = resolvedTargetPackageId,
                ShortCode = generatedShortCode!,
                Name = request.ViewName.Trim(),
                ViewType = request.ViewType,
                ViewpointId = request.ViewpointId,
                Description = request.ViewDescription?.Trim() ?? string.Empty,
                UpdatedAt = DateTime.UtcNow,
                UpdatedByUserId = access.UserId == Guid.Empty ? null : access.UserId
            };
            _db.DiagramViews.Add(targetView);
            await _db.SaveChangesAsync(ct);
        }
        else
        {
            targetView = existingTargetView!;
            if (createdViewNodes.Count > 0 || createdViewEdges.Count > 0)
            {
                targetView.UpdatedAt = DateTime.UtcNow;
                targetView.UpdatedByUserId = access.UserId == Guid.Empty ? null : access.UserId;
            }
        }

        if (createdElements.Count > 0)
        {
            _db.ModelElements.AddRange(createdElements);
            await _db.SaveChangesAsync(ct);
        }

        if (createdViewNodes.Count > 0)
        {
            _db.ViewNodes.AddRange(createdViewNodes);
            await _db.SaveChangesAsync(ct);
        }

        if (createdRelationships.Count > 0)
        {
            _db.ModelRelationships.AddRange(createdRelationships);
        }

        if (createdViewEdges.Count > 0)
        {
            _db.ViewEdges.AddRange(createdViewEdges);
        }

        await _db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);

        // Reload full view DTO for return
        var finalView = await _db.DiagramViews
            .AsNoTracking()
            .AsSplitQuery()
            .Include(v => v.Nodes)
            .Include(v => v.Edges)
            .SingleAsync(v => v.Id == targetView.Id, ct);

        var rootDtos = createdModelRoots.Select(r => r.ToDto()).ToList();
        var pkgDtos = createdPackages.Select(p => p.ToDto()).ToList();
        var elDtos = createdElements.Select(e => e.ToDto()).ToList();
        var relDtos = createdRelationships.Select(r => r.ToDto()).ToList();
        var nodeDtos = createdViewNodes.Select(n => n.ToDto()).ToList();
        var edgeDtos = createdViewEdges.Select(e => e.ToDto()).ToList();
        var viewDto = finalView.ToDto();

        // Broadcast SignalR collaboration events in dependency order
        foreach (var r in rootDtos) await _notifier.ModelRootCreatedAsync(projectId, r, ct);
        foreach (var p in pkgDtos) await _notifier.PackageCreatedAsync(projectId, p, ct);
        foreach (var e in elDtos) await _notifier.ElementCreatedAsync(projectId, e, ct);
        foreach (var r in relDtos) await _notifier.RelationshipCreatedAsync(projectId, r, ct);

        if (mode == "createView")
        {
            await _notifier.ViewCreatedAsync(projectId, viewDto, ct);
        }
        else
        {
            foreach (var n in nodeDtos) await _notifier.ViewNodeAddedAsync(projectId, n, ct);
            foreach (var e in edgeDtos) await _notifier.ViewEdgeAddedAsync(projectId, e, ct);
        }

        return new ApplyAiDiagramResponse(
            View: viewDto,
            CreatedModelRoots: rootDtos,
            CreatedPackages: pkgDtos,
            CreatedElements: elDtos,
            CreatedRelationships: relDtos,
            CreatedViewNodes: nodeDtos,
            CreatedViewEdges: edgeDtos);
    }

    private async Task<AiProjectSnapshot> LoadProjectSnapshotAsync(Guid projectId, Guid? targetViewId, CancellationToken ct)
    {
        var project = await _db.Projects
            .AsNoTracking()
            .SingleOrDefaultAsync(p => p.Id == projectId, ct)
            ?? throw new KeyNotFoundException("Workspace nicht gefunden.");

        var modelRoots = await _db.ModelRoots
            .AsNoTracking()
            .Where(r => r.ProjectId == projectId)
            .OrderBy(r => r.SortOrder)
            .ThenBy(r => r.Name)
            .ToListAsync(ct);

        var packages = await _db.Packages
            .AsNoTracking()
            .Where(p => p.ProjectId == projectId)
            .OrderBy(p => p.SortOrder)
            .ThenBy(p => p.Name)
            .ToListAsync(ct);

        var elements = await _db.ModelElements
            .AsNoTracking()
            .Include(e => e.Tags)
            .Where(e => e.ProjectId == projectId)
            .ToListAsync(ct);

        var relationships = await _db.ModelRelationships
            .AsNoTracking()
            .Where(r => r.ProjectId == projectId)
            .ToListAsync(ct);

        DiagramView? activeView = null;
        if (targetViewId.HasValue)
        {
            activeView = await _db.DiagramViews
                .AsNoTracking()
                .AsSplitQuery()
                .Include(v => v.Nodes)
                .Include(v => v.Edges)
                .SingleOrDefaultAsync(v => v.Id == targetViewId.Value && v.ProjectId == projectId, ct);
        }

        var rootById = modelRoots.ToDictionary(r => r.Id);
        var pkgById = packages.ToDictionary(p => p.Id);
        var pkgPaths = new Dictionary<Guid, string>();
        foreach (var pkg in packages)
        {
            var segments = new List<string>();
            var cur = pkg;
            var visited = new HashSet<Guid>();
            while (cur is not null && visited.Add(cur.Id))
            {
                segments.Insert(0, cur.Name);
                cur = cur.ParentPackageId.HasValue && pkgById.TryGetValue(cur.ParentPackageId.Value, out var parent)
                    ? parent
                    : null;
            }
            if (rootById.TryGetValue(pkg.ModelRootId, out var root))
            {
                segments.Insert(0, root.Name);
            }
            pkgPaths[pkg.Id] = string.Join(" / ", segments);
        }

        var viewpoint = await new ViewpointService(_db).FindForWorkspaceAsync(projectId, activeView?.ViewpointId, ct);
        return new AiProjectSnapshot(project.Id, project.Name, modelRoots, packages, elements, relationships, activeView, pkgPaths, viewpoint);
    }

    private static string ResolveNotation(GenerateAiDiagramRequest request, AiProjectSnapshot snapshot)
    {
        if (snapshot.ActiveView is not null)
        {
            return AiModelContextBuilder.InferNotationFromViewType(snapshot.ActiveView.ViewType);
        }

        if (!string.IsNullOrWhiteSpace(request.ViewType) && ViewTypes.IsValid(request.ViewType))
        {
            return AiModelContextBuilder.InferNotationFromViewType(request.ViewType);
        }

        if (!string.IsNullOrWhiteSpace(request.Notation))
        {
            if (request.Notation.Equals(ModelNotations.Uml, StringComparison.OrdinalIgnoreCase)) return ModelNotations.Uml;
            if (request.Notation.Equals(ModelNotations.Bpmn, StringComparison.OrdinalIgnoreCase)) return ModelNotations.Bpmn;
            if (request.Notation.Equals(ModelNotations.ArchiMate, StringComparison.OrdinalIgnoreCase)) return ModelNotations.ArchiMate;
        }

        if (request.TargetPackageId.HasValue)
        {
            var pkg = snapshot.Packages.FirstOrDefault(p => p.Id == request.TargetPackageId.Value);
            var root = pkg is not null ? snapshot.ModelRoots.FirstOrDefault(r => r.Id == pkg.ModelRootId) : null;
            if (root?.Notation is ModelNotations.ArchiMate or ModelNotations.Uml or ModelNotations.Bpmn)
            {
                return root.Notation;
            }
        }

        return ModelNotations.ArchiMate;
    }

    private static Guid? ResolveTargetPackageId(
        Guid? requestedPkgId,
        AiProjectSnapshot snapshot,
        string notation,
        IReadOnlySet<Guid>? editablePackageIds = null)
    {
        bool IsPackageAllowed(Guid pkgId) => editablePackageIds is null || editablePackageIds.Contains(pkgId);

        if (snapshot.ActiveView is not null && IsPackageAllowed(snapshot.ActiveView.PackageId))
        {
            return snapshot.ActiveView.PackageId;
        }

        if (requestedPkgId.HasValue &&
            snapshot.Packages.Any(p => p.Id == requestedPkgId.Value) &&
            IsPackageAllowed(requestedPkgId.Value))
        {
            return requestedPkgId.Value;
        }

        var rootIdsForNotation = snapshot.ModelRoots
            .Where(r => r.Notation.Equals(notation, StringComparison.OrdinalIgnoreCase))
            .Select(r => r.Id)
            .ToHashSet();

        var matchingPkg = snapshot.Packages.FirstOrDefault(p =>
            rootIdsForNotation.Contains(p.ModelRootId) && IsPackageAllowed(p.Id));
        if (matchingPkg is not null)
        {
            return matchingPkg.Id;
        }

        return snapshot.Packages.FirstOrDefault(p => IsPackageAllowed(p.Id))?.Id;
    }

    private static string? GetEffectiveReasoningEffortLabel(string? requestOverride, string providerName)
    {
        var raw = !string.IsNullOrWhiteSpace(requestOverride)
            ? requestOverride.Trim()
            : null;

        if (!string.IsNullOrWhiteSpace(raw))
        {
            return raw.ToLowerInvariant();
        }

        // For Gemini (especially Gemini 4 thinking models), default to "medium" so thinking doesn't starve output or stall latency
        if (providerName.Equals(AiProviders.Gemini, StringComparison.OrdinalIgnoreCase))
        {
            return "medium";
        }

        return null;
    }

    private static ReasoningOptions? BuildReasoningOptions(string? requestOverride, string providerName)
    {
        var label = GetEffectiveReasoningEffortLabel(requestOverride, providerName);
        if (string.IsNullOrWhiteSpace(label))
        {
            return null;
        }

        ReasoningEffort? effort = label switch
        {
            "none" => ReasoningEffort.None,
            "minimal" or "low" => ReasoningEffort.Low,
            "medium" => ReasoningEffort.Medium,
            "high" => ReasoningEffort.High,
            "xhigh" or "extrahigh" => ReasoningEffort.ExtraHigh,
            _ => null
        };

        return effort.HasValue ? new ReasoningOptions { Effort = effort.Value } : null;
    }

    private async Task<string> InvokeLlmStreamingAsync(
        IChatClient chatClient,
        string providerName,
        string modelId,
        IList<ChatMessage> messages,
        ChatOptions options,
        IReadOnlyDictionary<string, string> existingTitlesById,
        int repairAttempt,
        Action<AiJobProgressUpdate>? onProgress,
        CancellationToken ct)
    {
        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeoutCts.CancelAfter(TimeSpan.FromSeconds(Math.Clamp(_options.TimeoutSeconds, 30, 300)));

        var textBuffer = new StringBuilder();
        var thinkingBuffer = new StringBuilder();
        string? finishReason = null;
        long? outTokens = null;
        var lastEmitUtc = DateTime.MinValue;
        var enteredGenerating = false;

        await foreach (var update in chatClient.GetStreamingResponseAsync(messages, options, timeoutCts.Token))
        {
            if (update.FinishReason.HasValue)
            {
                finishReason = update.FinishReason.Value.Value;
            }

            var hasContentItems = false;
            foreach (var content in update.Contents)
            {
                if (content is TextReasoningContent reasoningContent && !string.IsNullOrEmpty(reasoningContent.Text))
                {
                    hasContentItems = true;
                    thinkingBuffer.Append(reasoningContent.Text);
                }
                else if (content is TextContent textContent && !string.IsNullOrEmpty(textContent.Text))
                {
                    hasContentItems = true;
                    textBuffer.Append(textContent.Text);
                }
                else if (content is UsageContent usageContent && usageContent.Details.OutputTokenCount.HasValue)
                {
                    outTokens = usageContent.Details.OutputTokenCount.Value;
                }
            }

            if (!hasContentItems && !string.IsNullOrEmpty(update.Text))
            {
                textBuffer.Append(update.Text);
            }

            if (onProgress is not null)
            {
                var now = DateTime.UtcNow;
                var firstOutputJustArrived = !enteredGenerating && textBuffer.Length > 0;
                if (firstOutputJustArrived || (now - lastEmitUtc).TotalMilliseconds >= 350)
                {
                    lastEmitUtc = now;
                    var preview = thinkingBuffer.Length > 0
                        ? TailText(thinkingBuffer.ToString(), 600)
                        : null;

                    if (textBuffer.Length > 0)
                    {
                        var currentText = textBuffer.ToString();
                        var discovered = ExtractDiscoveredTitles(currentText, existingTitlesById);
                        var relCount = StreamRelTypeRegex.Matches(currentText).Count;

                        var msg = repairAttempt > 0
                            ? $"Korrigierter Entwurf wird empfangen ({discovered.Count} Elemente, {relCount} Beziehungen) …"
                            : discovered.Count > 0 || relCount > 0
                                ? $"KI erstellt View: {discovered.Count} Elemente & {relCount} Beziehungen erkannt …"
                                : $"KI schreibt View-Entwurf ({textBuffer.Length} Zeichen) …";

                        onProgress(new AiJobProgressUpdate(
                            Stage: repairAttempt > 0 ? "repairing" : "generating",
                            StatusMessage: msg,
                            ThinkingPreview: preview,
                            DiscoveredTitles: discovered,
                            ReceivedChars: textBuffer.Length,
                            RepairAttempt: repairAttempt,
                            AppendStep: firstOutputJustArrived));
                        enteredGenerating = true;
                    }
                    else if (preview is not null)
                    {
                        onProgress(new AiJobProgressUpdate(
                            Stage: repairAttempt > 0 ? "repairing" : "thinking",
                            StatusMessage: repairAttempt > 0
                                ? $"KI denkt über Regelkorrektur nach ({thinkingBuffer.Length} Zeichen) …"
                                : $"KI denkt nach ({thinkingBuffer.Length} Zeichen Gedanken) …",
                            ThinkingPreview: preview,
                            ReceivedChars: 0,
                            RepairAttempt: repairAttempt));
                    }
                }
            }
        }

        var text = textBuffer.ToString();
        if (string.IsNullOrWhiteSpace(text))
        {
            var fr = finishReason ?? "unknown";
            _logger.LogWarning(
                "LLM returned empty content. Provider={Provider}, Model={Model}, FinishReason={FinishReason}, OutputTokens={OutputTokens}",
                providerName,
                modelId,
                fr,
                outTokens);

            if (string.Equals(fr, "length", StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException(
                    $"Das KI-Modell hat das Output-/Thinking-Token-Limit erreicht (FinishReason=length, OutputTokens={outTokens?.ToString() ?? "?"}), bevor JSON ausgegeben wurde. " +
                    "Bitte eine niedrigere Denktiefe (z. B. Low/Medium) wählen.");
            }

            throw new InvalidOperationException(
                $"Das KI-Modell ({modelId}) hat eine leere Antwort zurückgeliefert (FinishReason={fr}).");
        }

        return text;
    }

    private static List<string> ExtractDiscoveredTitles(
        string partialJson,
        IReadOnlyDictionary<string, string> existingTitlesById)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var list = new List<string>();

        foreach (Match m in StreamReuseIdRegex.Matches(partialJson))
        {
            var id = m.Groups[1].Value;
            if (existingTitlesById.TryGetValue(id, out var title) && seen.Add(title))
            {
                list.Add($"● {title}");
            }
        }

        foreach (Match m in StreamTitleRegex.Matches(partialJson))
        {
            var title = m.Groups[1].Value.Trim();
            if (!string.IsNullOrWhiteSpace(title) && seen.Add(title))
            {
                list.Add($"✦ {title}");
            }
        }

        return list.Take(24).ToList();
    }

    private static string TailText(string text, int maxChars)
    {
        var trimmed = text.Trim();
        if (trimmed.Length <= maxChars) return trimmed;
        return "…" + trimmed[^maxChars..];
    }

    private static LlmDiagramDraft ParseLlmDraft(string rawText)
    {
        var json = ExtractJsonObject(rawText);
        try
        {
            var parsed = JsonSerializer.Deserialize<LlmDiagramDraft>(json, LlmJsonOptions);
            if (parsed is null)
            {
                throw new InvalidOperationException("KI-Antwort konnte nicht als View-Entwurf gelesen werden.");
            }
            return parsed;
        }
        catch (JsonException ex)
        {
            throw new InvalidOperationException($"KI-Antwort enthält kein gültiges JSON: {ex.Message}");
        }
    }

    private static string ExtractJsonObject(string raw)
    {
        var trimmed = raw.Trim();

        // Strip markdown ```json ... ``` fences if present
        if (trimmed.StartsWith("```", StringComparison.Ordinal))
        {
            var firstNewline = trimmed.IndexOf('\n');
            if (firstNewline >= 0)
            {
                trimmed = trimmed[(firstNewline + 1)..];
            }
            var lastFence = trimmed.LastIndexOf("```", StringComparison.Ordinal);
            if (lastFence >= 0)
            {
                trimmed = trimmed[..lastFence];
            }
            trimmed = trimmed.Trim();
        }

        var start = trimmed.IndexOf('{');
        var end = trimmed.LastIndexOf('}');
        if (start >= 0 && end > start)
        {
            return trimmed[start..(end + 1)];
        }

        return trimmed;
    }

    private ResolvedDraft ResolveAndValidateDraft(
        LlmDiagramDraft llmDraft,
        AiProjectSnapshot snapshot,
        string mode,
        string notation,
        string? requestedViewType,
        string? requestedViewName,
        Guid? targetPackageId,
        bool reuseOnly,
        IReadOnlySet<Guid>? editablePackageIds = null)
    {
        var warnings = new List<string>();
        var repairableErrors = new List<string>();

        var allowedViewTypes = AiModelContextBuilder.GetViewTypesForNotation(notation);
        var proposedViewType = !string.IsNullOrWhiteSpace(requestedViewType)
            ? requestedViewType
            : (!string.IsNullOrWhiteSpace(llmDraft.ViewType) && allowedViewTypes.Contains(llmDraft.ViewType)
                ? llmDraft.ViewType
                : AiModelContextBuilder.DefaultViewTypeForNotation(notation));

        var proposedViewName = !string.IsNullOrWhiteSpace(requestedViewName)
            ? requestedViewName.Trim()
            : (!string.IsNullOrWhiteSpace(llmDraft.ViewName)
                ? llmDraft.ViewName.Trim()
                : (snapshot.ActiveView?.Name ?? $"KI-View ({notation})"));

        var proposedViewDesc = llmDraft.ViewDescription?.Trim() ?? string.Empty;

        var elementsById = snapshot.Elements.ToDictionary(e => e.Id);
        var validPackageIds = editablePackageIds is null
            ? snapshot.Packages.Select(p => p.Id).ToHashSet()
            : new HashSet<Guid>(editablePackageIds);

        // Active view lookup (ElementId -> ViewNode.Id)
        var activeViewNodeByElementId = new Dictionary<Guid, Guid>();
        if (snapshot.ActiveView is not null)
        {
            foreach (var n in snapshot.ActiveView.Nodes)
            {
                activeViewNodeByElementId.TryAdd(n.ElementId, n.Id);
            }
        }

        // Build normalized title & alias lookup indexes for deterministic reuse deduplication
        var existingByNormTitle = new Dictionary<string, List<ModelElement>>(StringComparer.Ordinal);
        var existingByNormAlias = new Dictionary<string, List<ModelElement>>(StringComparer.Ordinal);

        foreach (var el in snapshot.Elements)
        {
            var nt = NormalizeKey(el.Title);
            if (!string.IsNullOrEmpty(nt))
            {
                if (!existingByNormTitle.TryGetValue(nt, out var list))
                {
                    list = new List<ModelElement>();
                    existingByNormTitle[nt] = list;
                }
                list.Add(el);
            }

            var na = NormalizeKey(el.Alias);
            if (!string.IsNullOrEmpty(na) && na.Length >= 2)
            {
                if (!existingByNormAlias.TryGetValue(na, out var alist))
                {
                    alist = new List<ModelElement>();
                    existingByNormAlias[na] = alist;
                }
                alist.Add(el);
            }
        }

        // Map LLM refs (existingElementId or tempId) -> canonical RefId in our staged response
        var llmRefToCanonicalRef = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var stagedByRef = new Dictionary<string, AiStagedElementDto>(StringComparer.Ordinal);
        var rawParentRefByCanonical = new Dictionary<string, string?>(StringComparer.Ordinal);
        var newCounter = 0;

        foreach (var rawEl in llmDraft.Elements ?? [])
        {
            var rawKey = !string.IsNullOrWhiteSpace(rawEl.ExistingElementId)
                ? rawEl.ExistingElementId.Trim()
                : (!string.IsNullOrWhiteSpace(rawEl.TempId) ? rawEl.TempId.Trim() : null);

            // 1. Direct reuse by UUID
            if (Guid.TryParse(rawEl.ExistingElementId, out var parsedId) &&
                elementsById.TryGetValue(parsedId, out var directExisting))
            {
                var canonicalRef = directExisting.Id.ToString("D");
                if (rawKey is not null) llmRefToCanonicalRef[rawKey] = canonicalRef;
                if (!string.IsNullOrWhiteSpace(rawEl.TempId)) llmRefToCanonicalRef[rawEl.TempId.Trim()] = canonicalRef;

                if (!stagedByRef.ContainsKey(canonicalRef))
                {
                    var onView = activeViewNodeByElementId.TryGetValue(directExisting.Id, out var existingNodeId);
                    stagedByRef[canonicalRef] = CreateStagedFromExisting(
                        directExisting,
                        onView,
                        onView ? existingNodeId : null,
                        snapshot.PackagePaths,
                        matchedBy: onView ? "active-view" : "llm-id");
                    rawParentRefByCanonical[canonicalRef] = rawEl.ParentRefId?.Trim();
                }
                continue;
            }

            // 2. Deterministic Reuse-First deduplication for LLM "create" items
            var proposedType = rawEl.ElementType?.Trim() ?? string.Empty;
            var proposedTitle = rawEl.Title?.Trim() ?? string.Empty;
            var proposedAlias = rawEl.Alias?.Trim() ?? string.Empty;

            if (string.IsNullOrWhiteSpace(proposedTitle) && !ElementTypes.IsJunction(proposedType))
            {
                continue;
            }

            string? matchedBy = null;
            var matchedExisting = ElementTypes.IsJunction(proposedType) ? null : TryFindExistingElementMatch(
                proposedTitle,
                proposedAlias,
                proposedType,
                targetPackageId,
                activeViewNodeByElementId,
                existingByNormTitle,
                existingByNormAlias,
                out matchedBy);

            if (matchedExisting is not null)
            {
                var canonicalRef = matchedExisting.Id.ToString("D");
                if (rawKey is not null) llmRefToCanonicalRef[rawKey] = canonicalRef;
                if (!string.IsNullOrWhiteSpace(rawEl.TempId)) llmRefToCanonicalRef[rawEl.TempId.Trim()] = canonicalRef;

                if (!stagedByRef.ContainsKey(canonicalRef))
                {
                    var onView = activeViewNodeByElementId.TryGetValue(matchedExisting.Id, out var existingNodeId);
                    stagedByRef[canonicalRef] = CreateStagedFromExisting(
                        matchedExisting,
                        onView,
                        onView ? existingNodeId : null,
                        snapshot.PackagePaths,
                        matchedBy: matchedBy);
                    rawParentRefByCanonical[canonicalRef] = rawEl.ParentRefId?.Trim();
                }
                continue;
            }

            // 3. ReuseOnly guardrail
            if (reuseOnly)
            {
                warnings.Add($"Element „{proposedTitle}“ wurde im Modus „Nur Bestandselemente“ übersprungen (nicht im Modell vorhanden).");
                continue;
            }

            // 4. Validate ElementType for new elements
            if (!ElementTypes.IsValid(proposedType))
            {
                repairableErrors.Add($"Ungültiger ElementType '{proposedType}' für Element '{proposedTitle}'.");
                continue;
            }

            newCounter++;
            var newRefId = !string.IsNullOrWhiteSpace(rawEl.TempId) ? rawEl.TempId.Trim() : $"new-el-{newCounter}";
            if (stagedByRef.ContainsKey(newRefId))
            {
                newRefId = $"new-el-{newCounter}-{Guid.NewGuid().ToString("N")[..4]}";
            }

            if (rawKey is not null) llmRefToCanonicalRef[rawKey] = newRefId;
            if (!string.IsNullOrWhiteSpace(rawEl.TempId)) llmRefToCanonicalRef[rawEl.TempId.Trim()] = newRefId;

            Guid? pkgId = Guid.TryParse(rawEl.PackageId, out var parsedPkg) && validPackageIds.Contains(parsedPkg)
                ? parsedPkg
                : targetPackageId;

            var pkgName = pkgId.HasValue && snapshot.PackagePaths.TryGetValue(pkgId.Value, out var path)
                ? path
                : proposedViewName;

            var isBpmn = BpmnRelationshipMatrix.IsBpmnElement(proposedType);
            var cleanEventDef = isBpmn ? CleanBpmnEventDef(proposedType, rawEl.BpmnEventDefinition) : null;
            var cleanLoop = isBpmn ? CleanBpmnLoop(proposedType, rawEl.BpmnLoopCharacteristic) : null;
            var cleanExpanded = isBpmn && (proposedType == ElementTypes.BpmnPool || BpmnRelationshipMatrix.SubProcessElements.Contains(proposedType))
                ? (rawEl.BpmnIsExpanded ?? true)
                : (bool?)null;
            var cleanInterrupting = isBpmn && proposedType is ElementTypes.BpmnBoundaryEvent or ElementTypes.BpmnStartEvent
                ? rawEl.BpmnIsInterrupting
                : null;
            var cleanForComp = isBpmn && BpmnRelationshipMatrix.ActivityElements.Contains(proposedType)
                ? rawEl.BpmnIsForCompensation
                : null;
            var cleanAdHoc = isBpmn && proposedType == ElementTypes.BpmnSubProcess ? rawEl.BpmnIsAdHoc : null;
            var cleanCollection = isBpmn && BpmnRelationshipMatrix.DataElements.Contains(proposedType) ? rawEl.BpmnIsCollection : null;
            var cleanDataState = isBpmn && BpmnRelationshipMatrix.DataElements.Contains(proposedType) && !string.IsNullOrWhiteSpace(rawEl.BpmnDataState)
                ? Truncate(rawEl.BpmnDataState.Trim(), 100)
                : null;

            stagedByRef[newRefId] = new AiStagedElementDto(
                RefId: newRefId,
                IsExisting: false,
                ExistingElementId: null,
                AlreadyOnTargetView: false,
                ExistingViewNodeId: null,
                ParentRefId: null,
                PackageId: pkgId,
                SuggestedPackageName: pkgName,
                ElementType: proposedType,
                Title: proposedTitle,
                Alias: proposedAlias,
                Description: rawEl.Description?.Trim() ?? string.Empty,
                Stereotype: string.IsNullOrWhiteSpace(rawEl.Stereotype) ? null : Truncate(rawEl.Stereotype.Trim(), 100),
                Attributes: CleanCompartmentList(rawEl.Attributes),
                Operations: CleanCompartmentList(rawEl.Operations),
                BpmnEventDefinition: cleanEventDef,
                BpmnIsInterrupting: cleanInterrupting,
                BpmnLoopCharacteristic: cleanLoop,
                BpmnIsForCompensation: cleanForComp,
                BpmnIsAdHoc: cleanAdHoc,
                BpmnIsExpanded: cleanExpanded,
                BpmnIsCollection: cleanCollection,
                BpmnDataState: cleanDataState,
                MatchedBy: null);
            rawParentRefByCanonical[newRefId] = rawEl.ParentRefId?.Trim();
        }

        // Resolve and validate ParentRefId containment: structural for BPMN containers & BoundaryEvents,
        // visual enclosure for ArchiMate_Grouping/Location/Node/Plateau and UML packages/frames (see DiagramContainment).
        // Visual enclosure needs both nodes to be newly placed; otherwise the hint falls back to a semantic relationship.
        var resolvedElements = new Dictionary<string, AiStagedElementDto>(StringComparer.Ordinal);
        var strippedNonBpmnParents = new List<(string ParentRefId, string ChildRefId)>();
        foreach (var (refId, el) in stagedByRef)
        {
            string? resolvedParent = null;
            if (rawParentRefByCanonical.TryGetValue(refId, out var rawParent) &&
                !string.IsNullOrWhiteSpace(rawParent))
            {
                var candidateParent = llmRefToCanonicalRef.TryGetValue(rawParent, out var mapped)
                    ? mapped
                    : (stagedByRef.ContainsKey(rawParent) ? rawParent : null);

                if (candidateParent is not null && candidateParent != refId &&
                    stagedByRef.TryGetValue(candidateParent, out var parentEl))
                {
                    var containment = DiagramContainment.Resolve(parentEl.ElementType, el.ElementType, out var parentErr);
                    if (containment == ContainmentMode.Structural ||
                        (containment == ContainmentMode.Visual && !parentEl.AlreadyOnTargetView && !el.AlreadyOnTargetView))
                    {
                        resolvedParent = candidateParent;
                    }
                    else if (!BpmnRelationshipMatrix.IsBpmnElement(parentEl.ElementType) ||
                             !BpmnRelationshipMatrix.IsBpmnElement(el.ElementType))
                    {
                        strippedNonBpmnParents.Add((candidateParent, refId));
                    }
                    else
                    {
                        warnings.Add($"Verschachtelung ignoriert ({el.Title} in {parentEl.Title}): {parentErr}");
                    }
                }
            }

            resolvedElements[refId] = el with { ParentRefId = resolvedParent };
        }

        // Break any accidental ParentRefId cycles defensively
        foreach (var refId in resolvedElements.Keys.ToList())
        {
            var visited = new HashSet<string>(StringComparer.Ordinal) { refId };
            var cur = resolvedElements[refId].ParentRefId;
            while (cur is not null && resolvedElements.TryGetValue(cur, out var p))
            {
                if (!visited.Add(cur))
                {
                    resolvedElements[refId] = resolvedElements[refId] with { ParentRefId = null };
                    break;
                }
                cur = p.ParentRefId;
            }
        }

        // Build existing relationship index
        var existingRelByTuple = snapshot.Relationships
            .GroupBy(r => (r.SourceElementId, r.TargetElementId, r.RelationshipType))
            .ToDictionary(g => g.Key, g => g.First());

        var activeViewRelIds = snapshot.ActiveView?.Edges.Select(e => e.RelationshipId).ToHashSet()
            ?? new HashSet<Guid>();

        // Resolve & validate relationships
        var stagedRelationships = new List<AiStagedRelationshipDto>();
        var seenEdgeTuples = new HashSet<(string SourceRef, string TargetRef, string RelType)>();
        var relCounter = 0;

        foreach (var rawRel in llmDraft.Relationships ?? [])
        {
            if (string.IsNullOrWhiteSpace(rawRel.SourceRef) || string.IsNullOrWhiteSpace(rawRel.TargetRef))
            {
                continue;
            }

            var srcRef = llmRefToCanonicalRef.TryGetValue(rawRel.SourceRef.Trim(), out var mappedSrc)
                ? mappedSrc
                : rawRel.SourceRef.Trim();
            var tgtRef = llmRefToCanonicalRef.TryGetValue(rawRel.TargetRef.Trim(), out var mappedTgt)
                ? mappedTgt
                : rawRel.TargetRef.Trim();

            if (!resolvedElements.TryGetValue(srcRef, out var srcEl) ||
                !resolvedElements.TryGetValue(tgtRef, out var tgtEl))
            {
                continue;
            }

            var relType = rawRel.RelationshipType?.Trim() ?? string.Empty;
            if (!RelationshipTypes.IsValid(relType))
            {
                var allowed = ArchiMateRelationshipMatrix.GetAllowedRelationships(srcEl.ElementType, tgtEl.ElementType);
                repairableErrors.Add(
                    $"Ungültiger RelationshipType '{relType}' zwischen '{srcEl.Title}' ({srcEl.ElementType}) und '{tgtEl.Title}' ({tgtEl.ElementType}). Erlaubt: {string.Join(", ", allowed)}.");
                continue;
            }

            // BPMN Cross-Pool guardrail: SequenceFlow cannot cross Pool boundaries -> convert to MessageFlow if valid
            if (relType == RelationshipTypes.SequenceFlow &&
                BpmnRelationshipMatrix.IsBpmnElement(srcEl.ElementType) &&
                BpmnRelationshipMatrix.IsBpmnElement(tgtEl.ElementType))
            {
                var srcPool = FindEnclosingBpmnPool(srcRef, resolvedElements);
                var tgtPool = FindEnclosingBpmnPool(tgtRef, resolvedElements);
                if (srcPool is not null && tgtPool is not null && !string.Equals(srcPool, tgtPool, StringComparison.Ordinal))
                {
                    if (BpmnRelationshipMatrix.IsRelationshipAllowed(srcEl.ElementType, tgtEl.ElementType, RelationshipTypes.MessageFlow))
                    {
                        relType = RelationshipTypes.MessageFlow;
                        warnings.Add($"Pool-übergreifender Fluss zwischen „{srcEl.Title}“ und „{tgtEl.Title}“ automatisch auf BPMN MessageFlow korrigiert.");
                    }
                    else
                    {
                        repairableErrors.Add($"BPMN SequenceFlow darf keine Pool-Grenzen überschreiten ('{srcEl.Title}' -> '{tgtEl.Title}'). Verwende MessageFlow zwischen gültigen Teilnehmern/Tasks/Events.");
                        continue;
                    }
                }
            }

            var accessType = relType == RelationshipTypes.Access && AccessTypes.IsValid(rawRel.AccessType)
                ? rawRel.AccessType
                : null;
            var influenceMod = relType == RelationshipTypes.Influence && !string.IsNullOrWhiteSpace(rawRel.InfluenceModifier)
                ? Truncate(rawRel.InfluenceModifier.Trim(), 20)
                : null;
            var isDirected = relType == RelationshipTypes.Association ? rawRel.IsDirected : null;
            var supportsMult = UmlRelationshipMatrix.MultiplicityRelationships.Contains(relType);
            var srcMult = supportsMult && !string.IsNullOrWhiteSpace(rawRel.SourceMultiplicity) ? Truncate(rawRel.SourceMultiplicity.Trim(), 40) : null;
            var tgtMult = supportsMult && !string.IsNullOrWhiteSpace(rawRel.TargetMultiplicity) ? Truncate(rawRel.TargetMultiplicity.Trim(), 40) : null;
            var srcRole = supportsMult && !string.IsNullOrWhiteSpace(rawRel.SourceRole) ? Truncate(rawRel.SourceRole.Trim(), 100) : null;
            var tgtRole = supportsMult && !string.IsNullOrWhiteSpace(rawRel.TargetRole) ? Truncate(rawRel.TargetRole.Trim(), 100) : null;
            var stereo = !string.IsNullOrWhiteSpace(rawRel.Stereotype) ? Truncate(rawRel.Stereotype.Trim(), 100) : null;
            var isDefaultFlow = relType == RelationshipTypes.SequenceFlow ? rawRel.IsDefaultFlow : null;
            var condExpr = relType == RelationshipTypes.SequenceFlow && isDefaultFlow != true && !string.IsNullOrWhiteSpace(rawRel.ConditionExpression)
                ? Truncate(rawRel.ConditionExpression.Trim(), 500)
                : null;

            // Validate against normative ArchiMate 3.2 / UML 2.5.1 / BPMN 2.0.2 matrices
            if (!ArchiMateRelationshipMatrix.ValidateRelationship(
                    srcEl.ElementType,
                    tgtEl.ElementType,
                    relType,
                    accessType,
                    influenceMod,
                    isDirected,
                    out var valError,
                    out var allowedTypes,
                    srcMult,
                    tgtMult,
                    srcRole,
                    tgtRole,
                    stereo,
                    isDefaultFlow,
                    condExpr))
            {
                // Auto-direction-fix for classic LLM inversions (e.g. Serving, Realization, InterfaceRealization, Generalization)
                if (ArchiMateRelationshipMatrix.ValidateRelationship(
                        tgtEl.ElementType,
                        srcEl.ElementType,
                        relType,
                        accessType,
                        influenceMod,
                        isDirected,
                        out _,
                        out _,
                        tgtMult,
                        srcMult,
                        tgtRole,
                        srcRole,
                        stereo,
                        isDefaultFlow,
                        condExpr))
                {
                    (srcRef, tgtRef) = (tgtRef, srcRef);
                    (srcEl, tgtEl) = (tgtEl, srcEl);
                    (srcMult, tgtMult) = (tgtMult, srcMult);
                    (srcRole, tgtRole) = (tgtRole, srcRole);
                    warnings.Add($"Beziehungsrichtung für {relType} automatisch korrigiert: „{srcEl.Title}“ → „{tgtEl.Title}“.");
                }
                else
                {
                    repairableErrors.Add(
                        $"Beziehung '{srcEl.Title}' ({srcEl.ElementType}) --[{relType}]--> '{tgtEl.Title}' ({tgtEl.ElementType}) ungültig: {valError}" +
                        (allowedTypes is { Count: > 0 } ? $" Erlaubt: {string.Join(", ", allowedTypes)}." : ""));
                    continue;
                }
            }

            if (!seenEdgeTuples.Add((srcRef, tgtRef, relType)))
            {
                continue;
            }

            // Deduplicate against existing semantic ModelRelationships
            ModelRelationship? existingRel = null;
            if (srcEl.ExistingElementId.HasValue && tgtEl.ExistingElementId.HasValue)
            {
                existingRelByTuple.TryGetValue((srcEl.ExistingElementId.Value, tgtEl.ExistingElementId.Value, relType), out existingRel);
            }

            relCounter++;
            var relRefId = existingRel is not null ? existingRel.Id.ToString("D") : $"new-rel-{relCounter}";
            var alreadyOnView = existingRel is not null && activeViewRelIds.Contains(existingRel.Id) &&
                                srcEl.AlreadyOnTargetView && tgtEl.AlreadyOnTargetView;

            stagedRelationships.Add(new AiStagedRelationshipDto(
                RefId: relRefId,
                IsExisting: existingRel is not null,
                ExistingRelationshipId: existingRel?.Id,
                AlreadyOnTargetView: alreadyOnView,
                SourceRefId: srcRef,
                TargetRefId: tgtRef,
                RelationshipType: relType,
                Name: existingRel?.Name ?? (rawRel.Name?.Trim() ?? string.Empty),
                Description: existingRel?.Description ?? (rawRel.Description?.Trim() ?? string.Empty),
                AccessType: existingRel?.AccessType ?? accessType,
                InfluenceModifier: existingRel?.InfluenceModifier ?? influenceMod,
                IsDirected: existingRel?.IsDirected ?? isDirected,
                SourceMultiplicity: existingRel?.SourceMultiplicity ?? srcMult,
                TargetMultiplicity: existingRel?.TargetMultiplicity ?? tgtMult,
                SourceRole: existingRel?.SourceRole ?? srcRole,
                TargetRole: existingRel?.TargetRole ?? tgtRole,
                Stereotype: existingRel?.Stereotype ?? stereo,
                IsDefaultFlow: existingRel?.IsDefaultFlow ?? isDefaultFlow,
                ConditionExpression: existingRel?.ConditionExpression ?? condExpr));
        }

        // Also auto-surface existing semantic relationships between reused elements placed together on the diagram
        var existingPlacedByElementId = resolvedElements.Values
            .Where(e => e.ExistingElementId.HasValue)
            .GroupBy(e => e.ExistingElementId!.Value)
            .ToDictionary(g => g.Key, g => g.First());

        if (existingPlacedByElementId.Count >= 2)
        {
            foreach (var rel in snapshot.Relationships.Where(r => r.IsElementToElement()))
            {
                if (!existingPlacedByElementId.TryGetValue(rel.SourceElementId!.Value, out var srcStaged) ||
                    !existingPlacedByElementId.TryGetValue(rel.TargetElementId!.Value, out var tgtStaged))
                {
                    continue;
                }

                if (!seenEdgeTuples.Add((srcStaged.RefId, tgtStaged.RefId, rel.RelationshipType)))
                {
                    continue;
                }

                var alreadyOnView = activeViewRelIds.Contains(rel.Id) &&
                                    srcStaged.AlreadyOnTargetView && tgtStaged.AlreadyOnTargetView;

                stagedRelationships.Add(new AiStagedRelationshipDto(
                    RefId: rel.Id.ToString("D"),
                    IsExisting: true,
                    ExistingRelationshipId: rel.Id,
                    AlreadyOnTargetView: alreadyOnView,
                    SourceRefId: srcStaged.RefId,
                    TargetRefId: tgtStaged.RefId,
                    RelationshipType: rel.RelationshipType,
                    Name: rel.Name,
                    Description: rel.Description,
                    AccessType: rel.AccessType,
                    InfluenceModifier: rel.InfluenceModifier,
                    IsDirected: rel.IsDirected,
                    SourceMultiplicity: rel.SourceMultiplicity,
                    TargetMultiplicity: rel.TargetMultiplicity,
                    SourceRole: rel.SourceRole,
                    TargetRole: rel.TargetRole,
                    Stereotype: rel.Stereotype,
                    IsDefaultFlow: rel.IsDefaultFlow,
                    ConditionExpression: rel.ConditionExpression));
            }
        }

        // Convert stripped non-BPMN parentRefId hints into valid semantic ArchiMate Composition/Aggregation relationships
        // when the elements are not already connected, so hierarchical intent is preserved without invisible canvas grouping.
        if (strippedNonBpmnParents.Count > 0)
        {
            var connectedPairs = new HashSet<(string A, string B)>();
            foreach (var r in stagedRelationships)
            {
                connectedPairs.Add((r.SourceRefId, r.TargetRefId));
                connectedPairs.Add((r.TargetRefId, r.SourceRefId));
            }

            foreach (var (parentRef, childRef) in strippedNonBpmnParents)
            {
                if (!resolvedElements.TryGetValue(parentRef, out var parentEl) ||
                    !resolvedElements.TryGetValue(childRef, out var childEl))
                {
                    continue;
                }

                if (connectedPairs.Contains((parentRef, childRef)))
                {
                    warnings.Add(
                        $"Container-Verschachtelung für „{childEl.Title}“ in „{parentEl.Title}“ entfernt (nur für BPMN-Container unterstützt; bestehende Beziehung bleibt erhalten).");
                    continue;
                }

                string? convertedRelType = null;
                if (parentEl.ElementType.StartsWith("ArchiMate_", StringComparison.Ordinal) &&
                    childEl.ElementType.StartsWith("ArchiMate_", StringComparison.Ordinal))
                {
                    if (ArchiMateRelationshipMatrix.ValidateRelationship(
                            parentEl.ElementType, childEl.ElementType, RelationshipTypes.Composition,
                            null, null, null, out _, out _))
                    {
                        convertedRelType = RelationshipTypes.Composition;
                    }
                    else if (ArchiMateRelationshipMatrix.ValidateRelationship(
                            parentEl.ElementType, childEl.ElementType, RelationshipTypes.Aggregation,
                            null, null, null, out _, out _))
                    {
                        convertedRelType = RelationshipTypes.Aggregation;
                    }
                }

                if (convertedRelType is not null && seenEdgeTuples.Add((parentRef, childRef, convertedRelType)))
                {
                    ModelRelationship? existingRel = null;
                    if (parentEl.ExistingElementId.HasValue && childEl.ExistingElementId.HasValue)
                    {
                        existingRelByTuple.TryGetValue(
                            (parentEl.ExistingElementId.Value, childEl.ExistingElementId.Value, convertedRelType),
                            out existingRel);
                    }

                    relCounter++;
                    var relRefId = existingRel is not null ? existingRel.Id.ToString("D") : $"new-rel-{relCounter}";
                    var alreadyOnView = existingRel is not null && activeViewRelIds.Contains(existingRel.Id) &&
                                        parentEl.AlreadyOnTargetView && childEl.AlreadyOnTargetView;

                    stagedRelationships.Add(new AiStagedRelationshipDto(
                        RefId: relRefId,
                        IsExisting: existingRel is not null,
                        ExistingRelationshipId: existingRel?.Id,
                        AlreadyOnTargetView: alreadyOnView,
                        SourceRefId: parentRef,
                        TargetRefId: childRef,
                        RelationshipType: convertedRelType,
                        Name: existingRel?.Name ?? string.Empty,
                        Description: existingRel?.Description ?? string.Empty,
                        AccessType: existingRel?.AccessType,
                        InfluenceModifier: existingRel?.InfluenceModifier,
                        IsDirected: existingRel?.IsDirected,
                        SourceMultiplicity: existingRel?.SourceMultiplicity,
                        TargetMultiplicity: existingRel?.TargetMultiplicity,
                        SourceRole: existingRel?.SourceRole,
                        TargetRole: existingRel?.TargetRole,
                        Stereotype: existingRel?.Stereotype,
                        IsDefaultFlow: existingRel?.IsDefaultFlow,
                        ConditionExpression: existingRel?.ConditionExpression));

                    connectedPairs.Add((parentRef, childRef));
                    connectedPairs.Add((childRef, parentRef));

                    warnings.Add(
                        $"Container-Verschachtelung „{childEl.Title}“ in „{parentEl.Title}“ wurde als {convertedRelType}-Beziehung übernommen („{parentEl.Title}“ ist hier kein Container).");
                }
                else
                {
                    warnings.Add(
                        $"Verschachtelung ignoriert ({childEl.Title} in {parentEl.Title}): „{parentEl.Title}“ kann dieses Element hier nicht als Container aufnehmen.");
                }
            }
        }

        if (resolvedElements.Values.Any(element => ElementTypes.IsJunction(element.ElementType)))
        {
            var types = snapshot.Elements.ToDictionary(element => element.Id, element => element.ElementType);
            var idsByRef = resolvedElements.Values.ToDictionary(element => element.RefId,
                element => element.ExistingElementId ?? Guid.NewGuid());
            foreach (var element in resolvedElements.Values) types[idsByRef[element.RefId]] = element.ElementType;
            var candidates = stagedRelationships.Where(rel => !rel.IsExisting).Select(rel =>
                new JunctionGraphRelationship(Guid.NewGuid(), idsByRef[rel.SourceRefId], idsByRef[rel.TargetRefId], rel.RelationshipType)).ToList();
            var junctionRules = ArchiMateJunctionRules.Validate(types, snapshot.Relationships.Where(relationship => relationship.IsElementToElement()).Select(JunctionGraphRelationship.From)
                .Concat(candidates), candidates.Select(rel => rel.Id).ToHashSet());
            repairableErrors.AddRange(junctionRules.Errors.Select(error => error.Message));
        }

        NestGroupingMembers(resolvedElements, stagedRelationships, warnings);

        return new ResolvedDraft(
            proposedViewName,
            proposedViewType,
            proposedViewDesc,
            resolvedElements.Values.ToList(),
            stagedRelationships,
            warnings,
            repairableErrors);
    }

    private static ModelElement? TryFindExistingElementMatch(
        string proposedTitle,
        string proposedAlias,
        string proposedType,
        Guid? targetPackageId,
        Dictionary<Guid, Guid> activeViewNodeByElementId,
        Dictionary<string, List<ModelElement>> byNormTitle,
        Dictionary<string, List<ModelElement>> byNormAlias,
        out string? matchedBy)
    {
        matchedBy = null;
        var normTitle = NormalizeKey(proposedTitle);
        var normAlias = NormalizeKey(proposedAlias);
        var isScopedBpmn = ScopedBpmnElementTypes.Contains(proposedType);

        // 1. Match by normalized title
        if (!string.IsNullOrEmpty(normTitle) && byNormTitle.TryGetValue(normTitle, out var titleCandidates))
        {
            var best = PickBestCandidate(titleCandidates, proposedType, targetPackageId, activeViewNodeByElementId, isScopedBpmn);
            if (best is not null)
            {
                matchedBy = string.Equals(best.Title.Trim(), proposedTitle.Trim(), StringComparison.OrdinalIgnoreCase)
                    ? "exact-title"
                    : "normalized-title";
                return best;
            }
        }

        // 2. Match proposed title against existing aliases (e.g. user/LLM wrote "GPM" or "ERP")
        if (!string.IsNullOrEmpty(normTitle) && normTitle.Length >= 2 && byNormAlias.TryGetValue(normTitle, out var titleAsAliasCandidates))
        {
            var best = PickBestCandidate(titleAsAliasCandidates, proposedType, targetPackageId, activeViewNodeByElementId, isScopedBpmn);
            if (best is not null)
            {
                matchedBy = "alias";
                return best;
            }
        }

        // 3. Match proposed alias against existing aliases
        if (!string.IsNullOrEmpty(normAlias) && normAlias.Length >= 2 && byNormAlias.TryGetValue(normAlias, out var aliasCandidates))
        {
            var best = PickBestCandidate(aliasCandidates, proposedType, targetPackageId, activeViewNodeByElementId, isScopedBpmn);
            if (best is not null)
            {
                matchedBy = "alias";
                return best;
            }
        }

        return null;
    }

    private static ModelElement? PickBestCandidate(
        List<ModelElement> candidates,
        string proposedType,
        Guid? targetPackageId,
        Dictionary<Guid, Guid> activeViewNodeByElementId,
        bool isScopedBpmn)
    {
        IEnumerable<ModelElement> filtered = candidates;
        if (isScopedBpmn)
        {
            // Avoid accidentally reusing generic Start/End/Gateway nodes from unrelated BPMN processes
            filtered = candidates.Where(c =>
                activeViewNodeByElementId.ContainsKey(c.Id) ||
                (targetPackageId.HasValue && c.PackageId == targetPackageId.Value));
        }

        return filtered
            .OrderByDescending(c => activeViewNodeByElementId.ContainsKey(c.Id) ? 100 : 0)
            .ThenByDescending(c => string.Equals(c.ElementType, proposedType, StringComparison.Ordinal) ? 50 : 0)
            .ThenByDescending(c => HasSameNotationPrefix(c.ElementType, proposedType) ? 25 : 0)
            .ThenByDescending(c => targetPackageId.HasValue && c.PackageId == targetPackageId.Value ? 10 : 0)
            .FirstOrDefault();
    }

    private static bool HasSameNotationPrefix(string a, string b)
    {
        if (string.IsNullOrEmpty(a) || string.IsNullOrEmpty(b)) return false;
        var aIdx = a.IndexOf('_');
        var bIdx = b.IndexOf('_');
        if (aIdx <= 0 || bIdx <= 0) return false;
        return a[..aIdx].Equals(b[..bIdx], StringComparison.Ordinal);
    }

    /// <summary>
    /// An ArchiMate_Grouping shows its members by enclosing them. Composition/Aggregation edges from a Grouping
    /// to its members would only duplicate that nesting and clutter the view, so new ones are turned into
    /// visual nesting (members without a container) or dropped (members already nested in that Grouping).
    /// Existing relationships and Groupings already placed on the target view are left untouched.
    /// </summary>
    private static void NestGroupingMembers(
        Dictionary<string, AiStagedElementDto> elements,
        List<AiStagedRelationshipDto> relationships,
        List<string> warnings)
    {
        bool IsAncestorOrSelf(string candidateAncestor, string refId)
        {
            var visited = new HashSet<string>(StringComparer.Ordinal);
            string? cur = refId;
            while (cur is not null && visited.Add(cur))
            {
                if (cur == candidateAncestor) return true;
                cur = elements.TryGetValue(cur, out var e) ? e.ParentRefId : null;
            }
            return false;
        }

        relationships.RemoveAll(rel =>
        {
            if (rel.IsExisting ||
                (rel.RelationshipType != RelationshipTypes.Composition &&
                 rel.RelationshipType != RelationshipTypes.Aggregation) ||
                !elements.TryGetValue(rel.SourceRefId, out var grouping) ||
                grouping.ElementType != ElementTypes.ArchiMateGrouping ||
                grouping.AlreadyOnTargetView ||
                !elements.TryGetValue(rel.TargetRefId, out var member) ||
                member.AlreadyOnTargetView)
            {
                return false;
            }

            if (member.ParentRefId == rel.SourceRefId)
            {
                warnings.Add($"{rel.RelationshipType}-Beziehung „{grouping.Title}“ → „{member.Title}“ weggelassen: Das Element liegt bereits im Grouping.");
                return true;
            }

            if (member.ParentRefId is null &&
                !IsAncestorOrSelf(rel.TargetRefId, rel.SourceRefId) &&
                DiagramContainment.Resolve(grouping.ElementType, member.ElementType, out _) == ContainmentMode.Visual)
            {
                elements[rel.TargetRefId] = member with { ParentRefId = rel.SourceRefId };
                warnings.Add($"{rel.RelationshipType}-Beziehung „{grouping.Title}“ → „{member.Title}“ als Verschachtelung im Grouping dargestellt.");
                return true;
            }

            return false;
        });
    }

    private static bool IsAllowedAiParentChild(string parentElementType, string childElementType, out string? error)
        => DiagramContainment.Resolve(parentElementType, childElementType, out error) == ContainmentMode.Structural;

    private static string? FindEnclosingBpmnPool(string refId, Dictionary<string, AiStagedElementDto> elements)
    {
        var cur = refId;
        var visited = new HashSet<string>(StringComparer.Ordinal);
        while (cur is not null && visited.Add(cur) && elements.TryGetValue(cur, out var el))
        {
            if (el.ElementType == ElementTypes.BpmnPool)
            {
                return el.RefId;
            }
            cur = el.ParentRefId;
        }
        return null;
    }

    private static AiStagedElementDto CreateStagedFromExisting(
        ModelElement existing,
        bool alreadyOnTargetView,
        Guid? existingViewNodeId,
        IReadOnlyDictionary<Guid, string> packagePaths,
        string? matchedBy)
    {
        var pkgName = packagePaths.TryGetValue(existing.PackageId, out var path) ? path : string.Empty;
        return new AiStagedElementDto(
            RefId: existing.Id.ToString("D"),
            IsExisting: true,
            ExistingElementId: existing.Id,
            AlreadyOnTargetView: alreadyOnTargetView,
            ExistingViewNodeId: existingViewNodeId,
            ParentRefId: null,
            PackageId: existing.PackageId,
            SuggestedPackageName: pkgName,
            ElementType: existing.ElementType,
            Title: existing.Title,
            Alias: existing.Alias,
            Description: existing.Description,
            Stereotype: existing.Stereotype,
            Attributes: DtoMapper.DeserializeStringList(existing.AttributesJson),
            Operations: DtoMapper.DeserializeStringList(existing.OperationsJson),
            BpmnEventDefinition: existing.BpmnEventDefinition,
            BpmnIsInterrupting: existing.BpmnIsInterrupting,
            BpmnLoopCharacteristic: existing.BpmnLoopCharacteristic,
            BpmnIsForCompensation: existing.BpmnIsForCompensation,
            BpmnIsAdHoc: existing.BpmnIsAdHoc,
            BpmnIsExpanded: existing.BpmnIsExpanded,
            BpmnIsCollection: existing.BpmnIsCollection,
            BpmnDataState: existing.BpmnDataState,
            MatchedBy: matchedBy);
    }

    private static string BuildRepairPrompt(IReadOnlyList<string> errors)
    {
        var sb = new StringBuilder();
        sb.AppendLine("Dein vorheriger JSON-Entwurf enthält folgende Metamodell-Validierungsfehler:");
        foreach (var err in errors)
        {
            sb.AppendLine($"- {err}");
        }
        sb.AppendLine();
        sb.AppendLine("Bitte korrigiere diese Fehler unter strikter Beachtung der erlaubten Element- und Beziehungstypen (und behalte alle wiederverwendeten `existingElementId`s bei).");
        sb.AppendLine("Antworte erneut AUSSCHLIESSLICH mit dem vollständigen korrigierten JSON-Objekt.");
        return sb.ToString();
    }

    private static List<ApplyAiNodeRequest> OrderNodesTopologically(IReadOnlyList<ApplyAiNodeRequest> nodes)
    {
        var byRef = nodes.GroupBy(n => n.RefId).ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);
        var depthMemo = new Dictionary<string, int>(StringComparer.Ordinal);

        int GetDepth(string refId, HashSet<string> stack)
        {
            if (depthMemo.TryGetValue(refId, out var cached)) return cached;
            if (!stack.Add(refId)) return 0;
            if (!byRef.TryGetValue(refId, out var node) ||
                string.IsNullOrWhiteSpace(node.ParentRefId) ||
                !byRef.ContainsKey(node.ParentRefId))
            {
                depthMemo[refId] = 0;
                return 0;
            }
            var depth = 1 + GetDepth(node.ParentRefId, stack);
            depthMemo[refId] = depth;
            return depth;
        }

        return nodes
            .OrderBy(n => GetDepth(n.RefId, new HashSet<string>(StringComparer.Ordinal)))
            .ToList();
    }

    private static string NormalizeKey(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return string.Empty;
        return NormalizeRegex.Replace(value.Trim().ToLowerInvariant(), string.Empty);
    }

    private static IReadOnlyList<string>? CleanCompartmentList(IReadOnlyList<string>? items)
    {
        if (items is null || items.Count == 0) return null;
        var cleaned = items
            .Where(s => !string.IsNullOrWhiteSpace(s))
            .Select(s => Truncate(s.Trim(), 300))
            .Take(100)
            .ToList();
        return cleaned.Count == 0 ? null : cleaned;
    }

    private static string? CleanBpmnEventDef(string elementType, string? value)
    {
        if (!BpmnRelationshipMatrix.EventElements.Contains(elementType)) return null;
        if (string.IsNullOrWhiteSpace(value)) return BpmnEventDefinitions.None;
        var trimmed = value.Trim();
        return BpmnEventDefinitions.IsValid(trimmed) ? trimmed : BpmnEventDefinitions.None;
    }

    private static string? CleanBpmnLoop(string elementType, string? value)
    {
        if (!BpmnRelationshipMatrix.ActivityElements.Contains(elementType)) return null;
        if (string.IsNullOrWhiteSpace(value)) return null;
        var trimmed = value.Trim();
        return BpmnLoopCharacteristics.IsValid(trimmed) ? trimmed : null;
    }

    private static string Truncate(string value, int maxLen) =>
        value.Length <= maxLen ? value : value[..maxLen];

    private sealed record ResolvedDraft(
        string ProposedViewName,
        string ProposedViewType,
        string ProposedViewDescription,
        IReadOnlyList<AiStagedElementDto> Elements,
        IReadOnlyList<AiStagedRelationshipDto> Relationships,
        IReadOnlyList<string> Warnings,
        IReadOnlyList<string> RepairableErrors);

    // Internal deserialization models for LLM JSON output
    private sealed class LlmDiagramDraft
    {
        [JsonPropertyName("viewName")]
        public string? ViewName { get; set; }

        [JsonPropertyName("viewType")]
        public string? ViewType { get; set; }

        [JsonPropertyName("viewDescription")]
        public string? ViewDescription { get; set; }

        [JsonPropertyName("elements")]
        public List<LlmDraftElement>? Elements { get; set; }

        [JsonPropertyName("relationships")]
        public List<LlmDraftRelationship>? Relationships { get; set; }
    }

    private sealed class LlmDraftElement
    {
        [JsonPropertyName("action")]
        public string? Action { get; set; }

        [JsonPropertyName("existingElementId")]
        public string? ExistingElementId { get; set; }

        [JsonPropertyName("tempId")]
        public string? TempId { get; set; }

        [JsonPropertyName("parentRefId")]
        public string? ParentRefId { get; set; }

        [JsonPropertyName("packageId")]
        public string? PackageId { get; set; }

        [JsonPropertyName("elementType")]
        public string? ElementType { get; set; }

        [JsonPropertyName("title")]
        public string? Title { get; set; }

        [JsonPropertyName("alias")]
        public string? Alias { get; set; }

        [JsonPropertyName("description")]
        public string? Description { get; set; }

        [JsonPropertyName("stereotype")]
        public string? Stereotype { get; set; }

        [JsonPropertyName("attributes")]
        public List<string>? Attributes { get; set; }

        [JsonPropertyName("operations")]
        public List<string>? Operations { get; set; }

        [JsonPropertyName("bpmnEventDefinition")]
        public string? BpmnEventDefinition { get; set; }

        [JsonPropertyName("bpmnIsInterrupting")]
        public bool? BpmnIsInterrupting { get; set; }

        [JsonPropertyName("bpmnLoopCharacteristic")]
        public string? BpmnLoopCharacteristic { get; set; }

        [JsonPropertyName("bpmnIsForCompensation")]
        public bool? BpmnIsForCompensation { get; set; }

        [JsonPropertyName("bpmnIsAdHoc")]
        public bool? BpmnIsAdHoc { get; set; }

        [JsonPropertyName("bpmnIsExpanded")]
        public bool? BpmnIsExpanded { get; set; }

        [JsonPropertyName("bpmnIsCollection")]
        public bool? BpmnIsCollection { get; set; }

        [JsonPropertyName("bpmnDataState")]
        public string? BpmnDataState { get; set; }
    }

    private sealed class LlmDraftRelationship
    {
        [JsonPropertyName("sourceRef")]
        public string? SourceRef { get; set; }

        [JsonPropertyName("targetRef")]
        public string? TargetRef { get; set; }

        [JsonPropertyName("relationshipType")]
        public string? RelationshipType { get; set; }

        [JsonPropertyName("name")]
        public string? Name { get; set; }

        [JsonPropertyName("description")]
        public string? Description { get; set; }

        [JsonPropertyName("accessType")]
        public string? AccessType { get; set; }

        [JsonPropertyName("influenceModifier")]
        public string? InfluenceModifier { get; set; }

        [JsonPropertyName("isDirected")]
        public bool? IsDirected { get; set; }

        [JsonPropertyName("sourceMultiplicity")]
        public string? SourceMultiplicity { get; set; }

        [JsonPropertyName("targetMultiplicity")]
        public string? TargetMultiplicity { get; set; }

        [JsonPropertyName("sourceRole")]
        public string? SourceRole { get; set; }

        [JsonPropertyName("targetRole")]
        public string? TargetRole { get; set; }

        [JsonPropertyName("stereotype")]
        public string? Stereotype { get; set; }

        [JsonPropertyName("isDefaultFlow")]
        public bool? IsDefaultFlow { get; set; }

        [JsonPropertyName("conditionExpression")]
        public string? ConditionExpression { get; set; }
    }
}
