using System.Text;
using System.Text.Json;
using EaTool.Api.Contracts;
using EaTool.Api.Data;
using EaTool.Api.Domain;
using EaTool.Api.Services.Dashboard;
using EaTool.Api.Services.Email;
using EaTool.Api.Services.Governance;
using EaTool.Api.Services.Portfolio;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Options;

namespace EaTool.Api.Services.Ai;

public sealed record AiChatProgressUpdate(
    string Stage,
    string StatusMessage,
    string? ThinkingPreview = null,
    string? ThinkingContent = null,
    string? StreamingAnswerPreview = null,
    AiChatToolCallDto? NewToolCall = null,
    bool AppendStep = false);

public sealed record AiChatTurnResult(
    AiChatMessageDto AssistantMessage,
    string ThreadTitle,
    AiDiagramDraftResponse? StagedDiagramDraft = null,
    string? StagedDiagramPrompt = null);

public sealed class AiModelChatService
{
    private const int MaxToolRounds = 8;
    private const int MaxHistoryMessages = 24;
    private const int MaxMessageLength = 8000;
    private const string DefaultThreadTitle = "Neuer Modell-Chat";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true
    };

    private readonly EaToolDbContext _db;
    private readonly IAiChatClientProvider _chatClientProvider;
    private readonly AiDiagramService _diagramService;
    private readonly CollaborationNotifier _notifier;
    private readonly CommentNotificationService _commentNotifications;
    private readonly ProjectAccessService _accessService;
    private readonly PortfolioService _portfolioService;
    private readonly ProjectToolDispatcher _dispatcher;
    private readonly TenantDashboardService _dashboard;
    private readonly EntityQualityService _quality;
    private readonly AiChatCardResolver _cardResolver;
    private readonly TimeProvider _timeProvider;
    private readonly AiOptions _options;
    private readonly ILogger<AiModelChatService> _logger;

    public AiModelChatService(
        EaToolDbContext db,
        IAiChatClientProvider chatClientProvider,
        AiDiagramService diagramService,
        CollaborationNotifier notifier,
        CommentNotificationService commentNotifications,
        ProjectAccessService accessService,
        PortfolioService portfolioService,
        ProjectToolDispatcher dispatcher,
        TenantDashboardService dashboard,
        EntityQualityService quality,
        AiChatCardResolver cardResolver,
        TimeProvider timeProvider,
        IOptions<AiOptions> options,
        ILogger<AiModelChatService> logger)
    {
        _db = db;
        _chatClientProvider = chatClientProvider;
        _diagramService = diagramService;
        _notifier = notifier;
        _commentNotifications = commentNotifications;
        _accessService = accessService;
        _portfolioService = portfolioService;
        _dispatcher = dispatcher;
        _dashboard = dashboard;
        _quality = quality;
        _cardResolver = cardResolver;
        _timeProvider = timeProvider;
        _options = options.Value;
        _logger = logger;
    }

    public async Task<IReadOnlyList<AiChatThreadSummaryDto>> GetThreadsAsync(
        Guid? projectId,
        Guid userId,
        CancellationToken ct)
    {
        var threads = await _db.ModelChatThreads
            .AsNoTracking()
            .Where(t => t.ProjectId == projectId && t.UserId == userId)
            .OrderByDescending(t => t.UpdatedAt)
            .ThenByDescending(t => t.CreatedAt)
            .Select(t => new AiChatThreadSummaryDto(
                t.Id,
                t.ProjectId,
                t.Title,
                t.AllowMutations,
                t.Messages.Count,
                t.CreatedAt,
                t.UpdatedAt,
                t.PreferredProvider,
                t.PreferredModelId,
                t.ReasoningEffort,
                t.AiAudience))
            .ToListAsync(ct);

        return threads;
    }

    public async Task<AiChatThreadDetailDto> CreateThreadAsync(
        Guid? projectId,
        Guid userId,
        string? userRole,
        CreateAiChatThreadRequest? request,
        CancellationToken ct)
    {
        var now = _timeProvider.GetUtcNow().UtcDateTime;
        var canMutate = userRole is null || TeamRoles.CanComment(userRole) || TeamRoles.CanEdit(userRole);
        var allowMutations = canMutate && (request?.AllowMutations ?? true);
        var title = string.IsNullOrWhiteSpace(request?.Title)
            ? DefaultThreadTitle
            : Truncate(request.Title.Trim(), 200);

        var thread = new ModelChatThread
        {
            Id = Guid.NewGuid(),
            ProjectId = projectId,
            TenantId = await ResolveTenantIdAsync(projectId, ct),
            UserId = userId,
            Title = title,
            AllowMutations = allowMutations,
            PreferredProvider = AiProviders.Normalize(request?.PreferredProvider),
            PreferredModelId = string.IsNullOrWhiteSpace(request?.PreferredModelId) ? null : request.PreferredModelId.Trim(),
            ReasoningEffort = string.IsNullOrWhiteSpace(request?.ReasoningEffort) ? null : request.ReasoningEffort.Trim().ToLowerInvariant(),
            AiAudience = AiAudiences.IsValid(request?.AiAudience?.Trim()) ? request!.AiAudience!.Trim() : null,
            CreatedAt = now,
            UpdatedAt = now
        };

        _db.ModelChatThreads.Add(thread);
        await _db.SaveChangesAsync(ct);

        return new AiChatThreadDetailDto(
            thread.Id,
            thread.ProjectId,
            thread.Title,
            thread.AllowMutations,
            thread.CreatedAt,
            thread.UpdatedAt,
            Array.Empty<AiChatMessageDto>(),
            thread.PreferredProvider,
            thread.PreferredModelId,
            thread.ReasoningEffort,
            thread.AiAudience);
    }

    public async Task<AiChatThreadDetailDto?> GetThreadDetailAsync(
        Guid? projectId,
        Guid threadId,
        Guid userId,
        CancellationToken ct)
    {
        var thread = await _db.ModelChatThreads
            .AsNoTracking()
            .Include(t => t.Messages)
            .SingleOrDefaultAsync(t => t.Id == threadId && t.ProjectId == projectId && t.UserId == userId, ct);

        if (thread is null)
        {
            return null;
        }

        var ordered = thread.Messages
            .OrderBy(m => m.CreatedAt)
            .ThenBy(m => m.Id)
            .ToList();

        // Resolve all card references of the thread in one pass (one quality evaluation per workspace).
        var cardsByMessage = new Dictionary<Guid, IReadOnlyList<AiChatCardRefDto>>();
        foreach (var m in ordered)
        {
            var refs = ParseCardRefs(m.CardsJson);
            if (refs.Count > 0)
            {
                cardsByMessage[m.Id] = refs;
            }
        }

        var resolvedByMessage = new Dictionary<Guid, IReadOnlyList<AiChatEntityCardDto>>();
        if (cardsByMessage.Count > 0)
        {
            var all = cardsByMessage.SelectMany(kv => kv.Value.Select(r => (kv.Key, Ref: r))).ToList();
            var resolved = await _cardResolver.ResolveAsync(userId, all.Select(x => x.Ref).ToList(), ct);
            for (var i = 0; i < all.Count; i++)
            {
                if (!resolvedByMessage.TryGetValue(all[i].Key, out var list))
                {
                    list = new List<AiChatEntityCardDto>();
                    resolvedByMessage[all[i].Key] = list;
                }
                ((List<AiChatEntityCardDto>)list).Add(resolved[i]);
            }
        }

        var messages = ordered
            .Select(m => ToMessageDto(m, resolvedByMessage.GetValueOrDefault(m.Id)))
            .ToList();

        return new AiChatThreadDetailDto(
            thread.Id,
            thread.ProjectId,
            thread.Title,
            thread.AllowMutations,
            thread.CreatedAt,
            thread.UpdatedAt,
            messages,
            thread.PreferredProvider,
            thread.PreferredModelId,
            thread.ReasoningEffort,
            thread.AiAudience);
    }

    public async Task<AiChatThreadSummaryDto?> UpdateThreadAsync(
        Guid? projectId,
        Guid threadId,
        Guid userId,
        string? userRole,
        UpdateAiChatThreadRequest request,
        CancellationToken ct)
    {
        var thread = await _db.ModelChatThreads
            .Include(t => t.Messages)
            .SingleOrDefaultAsync(t => t.Id == threadId && t.ProjectId == projectId && t.UserId == userId, ct);

        if (thread is null)
        {
            return null;
        }

        if (request.Title is not null)
        {
            var trimmed = request.Title.Trim();
            if (trimmed.Length == 0)
            {
                throw new ArgumentException("Der Chat-Titel darf nicht leer sein.");
            }
            thread.Title = Truncate(trimmed, 200);
        }

        if (request.AllowMutations.HasValue)
        {
            var canMutate = userRole is null || TeamRoles.CanComment(userRole) || TeamRoles.CanEdit(userRole);
            thread.AllowMutations = canMutate && request.AllowMutations.Value;
        }

        if (request.PreferredProvider is not null)
        {
            thread.PreferredProvider = AiProviders.Normalize(request.PreferredProvider);
        }

        if (request.PreferredModelId is not null)
        {
            thread.PreferredModelId = string.IsNullOrWhiteSpace(request.PreferredModelId) ? null : request.PreferredModelId.Trim();
        }

        if (request.ReasoningEffort is not null)
        {
            thread.ReasoningEffort = string.IsNullOrWhiteSpace(request.ReasoningEffort) ? null : request.ReasoningEffort.Trim().ToLowerInvariant();
        }

        // Empty string clears the override (back to the personal default); omitted keeps it.
        if (request.AiAudience is not null)
        {
            var requested = request.AiAudience.Trim();
            if (requested.Length > 0 && !AiAudiences.IsValid(requested))
            {
                throw new ArgumentException("Unbekannte KI-Zielgruppe.");
            }
            thread.AiAudience = requested.Length == 0 ? null : requested;
        }

        thread.UpdatedAt = _timeProvider.GetUtcNow().UtcDateTime;
        await _db.SaveChangesAsync(ct);

        return new AiChatThreadSummaryDto(
            thread.Id,
            thread.ProjectId,
            thread.Title,
            thread.AllowMutations,
            thread.Messages.Count,
            thread.CreatedAt,
            thread.UpdatedAt,
            thread.PreferredProvider,
            thread.PreferredModelId,
            thread.ReasoningEffort,
            thread.AiAudience);
    }

    public async Task<bool> DeleteThreadAsync(
        Guid? projectId,
        Guid threadId,
        Guid userId,
        CancellationToken ct)
    {
        var thread = await _db.ModelChatThreads
            .SingleOrDefaultAsync(t => t.Id == threadId && t.ProjectId == projectId && t.UserId == userId, ct);

        if (thread is null)
        {
            return false;
        }

        await _db.ModelChatMessages.Where(m => m.ThreadId == threadId).ExecuteDeleteAsync(ct);
        _db.ModelChatThreads.Remove(thread);
        await _db.SaveChangesAsync(ct);
        return true;
    }

    public async Task EnsureCanAppendMessageAsync(
        Guid? projectId,
        Guid threadId,
        Guid userId,
        SendAiChatMessageRequest request,
        CancellationToken ct)
    {
        var trimmed = request.Message?.Trim() ?? string.Empty;
        if (trimmed.Length == 0)
        {
            throw new ArgumentException("Bitte eine Frage oder Anweisung eingeben.");
        }

        if (trimmed.Length > MaxMessageLength)
        {
            throw new ArgumentException($"Die Nachricht darf maximal {MaxMessageLength} Zeichen enthalten.");
        }

        var exists = await _db.ModelChatThreads
            .AsNoTracking()
            .AnyAsync(t => t.Id == threadId && t.ProjectId == projectId && t.UserId == userId, ct);

        if (!exists)
        {
            throw new KeyNotFoundException("Chat-Thread wurde nicht gefunden.");
        }
    }

    public async Task<(AiChatMessageDto UserMessage, string ThreadTitle, bool EffectiveAllowMutations)> AppendUserMessageAsync(
        Guid? projectId,
        Guid threadId,
        Guid userId,
        string? userRole,
        SendAiChatMessageRequest request,
        CancellationToken ct)
    {
        var trimmed = request.Message?.Trim() ?? string.Empty;
        if (trimmed.Length == 0)
        {
            throw new ArgumentException("Bitte eine Frage oder Anweisung eingeben.");
        }

        if (trimmed.Length > MaxMessageLength)
        {
            throw new ArgumentException($"Die Nachricht darf maximal {MaxMessageLength} Zeichen enthalten.");
        }

        var thread = await _db.ModelChatThreads
            .SingleOrDefaultAsync(t => t.Id == threadId && t.ProjectId == projectId && t.UserId == userId, ct);

        if (thread is null)
        {
            throw new KeyNotFoundException("Chat-Thread wurde nicht gefunden.");
        }

        var canMutate = userRole is null || TeamRoles.CanComment(userRole) || TeamRoles.CanEdit(userRole);
        var effectiveAllowMutations = canMutate && (request.AllowMutations ?? thread.AllowMutations);
        thread.AllowMutations = effectiveAllowMutations;
        if (!string.IsNullOrWhiteSpace(request.Provider))
        {
            thread.PreferredProvider = AiProviders.Normalize(request.Provider);
        }
        if (!string.IsNullOrWhiteSpace(request.ModelId))
        {
            thread.PreferredModelId = request.ModelId.Trim();
        }
        if (request.ReasoningEffort is not null)
        {
            thread.ReasoningEffort = string.IsNullOrWhiteSpace(request.ReasoningEffort)
                ? null
                : request.ReasoningEffort.Trim().ToLowerInvariant();
        }

        var now = _timeProvider.GetUtcNow().UtcDateTime;
        if (string.Equals(thread.Title, DefaultThreadTitle, StringComparison.Ordinal))
        {
            thread.Title = DeriveThreadTitle(trimmed);
        }
        thread.UpdatedAt = now;

        var userMessage = new ModelChatMessage
        {
            Id = Guid.NewGuid(),
            ThreadId = threadId,
            Role = "user",
            Content = trimmed,
            CreatedAt = now
        };

        _db.ModelChatMessages.Add(userMessage);
        await _db.SaveChangesAsync(ct);

        return (ToMessageDto(userMessage), thread.Title, effectiveAllowMutations);
    }

    public async Task<AiChatTurnResult> RunAssistantTurnAsync(
        Guid? projectId,
        Guid threadId,
        Guid userId,
        string? userRole,
        bool allowMutations,
        AiChatUiContextDto? uiContext,
        string? reasoningEffort,
        string? provider,
        string? modelId,
        CancellationToken ct,
        Action<AiChatProgressUpdate>? onProgress = null)
    {
        onProgress?.Invoke(new AiChatProgressUpdate(
            Stage: "loading_context",
            StatusMessage: projectId.HasValue
                ? "Lade Workspace-Kontext und Chat-Verlauf …"
                : "Lade Mandanten-Kontext und Chat-Verlauf …",
            AppendStep: true));

        var thread = await _db.ModelChatThreads
            .SingleOrDefaultAsync(t => t.Id == threadId && t.ProjectId == projectId && t.UserId == userId, ct)
            ?? throw new KeyNotFoundException("Chat-Thread wurde nicht gefunden.");

        var effectiveProvider = !string.IsNullOrWhiteSpace(provider) ? provider : thread.PreferredProvider;
        var effectiveModelId = !string.IsNullOrWhiteSpace(modelId) ? modelId : thread.PreferredModelId;
        var effectiveEffort = !string.IsNullOrWhiteSpace(reasoningEffort) ? reasoningEffort : thread.ReasoningEffort;

        var resolvedClient = await _chatClientProvider.ResolveClientAsync(effectiveProvider, effectiveModelId, ct);

        // Read at turn time, so a changed audience applies to the very next message.
        // The thread override wins over the personal default.
        var audience = thread.AiAudience;
        if (!AiAudiences.IsValid(audience))
        {
            audience = await _db.Users
                .Where(u => u.Id == userId)
                .Select(u => u.AiAudience)
                .SingleOrDefaultAsync(ct);
        }

        void ToolExecuted(AiChatToolCallDto call) =>
            onProgress?.Invoke(new AiChatProgressUpdate(
                Stage: "tool_calling",
                StatusMessage: call.Summary,
                NewToolCall: call,
                AppendStep: true));

        string systemPrompt;
        IChatToolHost toolsHost;
        if (projectId.HasValue)
        {
            var role = userRole ?? TeamRoles.Viewer;
            var canComment = TeamRoles.CanComment(role);
            var canEdit = TeamRoles.CanEdit(role);
            var effectiveAllowMutations = allowMutations && (canComment || canEdit);

            systemPrompt = await BuildSystemPromptAsync(projectId.Value, role, effectiveAllowMutations, uiContext, audience, ct);
            toolsHost = new AiModelChatTools(
                _db,
                _diagramService,
                _notifier,
                _commentNotifications,
                _timeProvider,
                projectId.Value,
                userId,
                role,
                effectiveAllowMutations,
                activeViewId: uiContext?.ActiveViewId,
                provider: resolvedClient.Provider,
                modelId: resolvedClient.ModelId,
                reasoningEffort: effectiveEffort,
                onToolExecuted: ToolExecuted,
                onDiagramProgress: statusMsg =>
                {
                    onProgress?.Invoke(new AiChatProgressUpdate(
                        Stage: "tool_calling",
                        StatusMessage: statusMsg));
                },
                accessService: _accessService,
                portfolioService: _portfolioService);
        }
        else
        {
            systemPrompt = await BuildTenantSystemPromptAsync(userId, allowMutations, uiContext, audience, ct);
            toolsHost = new TenantChatToolHost(
                _db,
                _dispatcher,
                _dashboard,
                _quality,
                userId,
                allowMutations,
                provider: resolvedClient.Provider,
                modelId: resolvedClient.ModelId,
                reasoningEffort: effectiveEffort,
                onToolExecuted: ToolExecuted);
        }

        return await RunTurnCoreAsync(thread, systemPrompt, toolsHost, resolvedClient, effectiveEffort, userId, onProgress, ct);
    }

    private async Task<AiChatTurnResult> RunTurnCoreAsync(
        ModelChatThread thread,
        string systemPrompt,
        IChatToolHost toolsHost,
        ResolvedAiClient resolvedClient,
        string? effectiveEffort,
        Guid userId,
        Action<AiChatProgressUpdate>? onProgress,
        CancellationToken ct)
    {
        var threadId = thread.Id;

        var recentHistory = await _db.ModelChatMessages
            .AsNoTracking()
            .Where(m => m.ThreadId == threadId)
            .OrderByDescending(m => m.CreatedAt)
            .ThenByDescending(m => m.Id)
            .Take(MaxHistoryMessages)
            .ToListAsync(ct);
        recentHistory.Reverse();

        var messages = new List<ChatMessage>
        {
            new(ChatRole.System, systemPrompt)
        };

        foreach (var msg in recentHistory)
        {
            var role = string.Equals(msg.Role, "assistant", StringComparison.OrdinalIgnoreCase)
                ? ChatRole.Assistant
                : ChatRole.User;
            messages.Add(new ChatMessage(role, msg.Content));
        }

        var functions = toolsHost.BuildFunctions();
        var functionMap = functions.ToDictionary(f => f.Name, StringComparer.OrdinalIgnoreCase);

        var chatClient = resolvedClient.Client;
        var reasoningOptions = BuildReasoningOptions(effectiveEffort, resolvedClient.Provider);
        var omitTemperature = resolvedClient.SupportsThinking ||
                              reasoningOptions is not null ||
                              resolvedClient.Provider.Equals(AiProviders.Gemini, StringComparison.OrdinalIgnoreCase) ||
                              resolvedClient.Provider.Equals(AiProviders.Anthropic, StringComparison.OrdinalIgnoreCase);

        var chatOptions = new ChatOptions
        {
            Temperature = omitTemperature ? null : 0.25f,
            MaxOutputTokens = _options.MaxOutputTokens,
            Reasoning = reasoningOptions,
            Tools = functions.Cast<AITool>().ToList()
        };

        var finalAnswerText = string.Empty;
        var accumulatedThinking = new StringBuilder();
        string? lastFinishReason = null;

        for (var round = 0; round <= MaxToolRounds; round++)
        {
            ct.ThrowIfCancellationRequested();

            // After reaching the tool-round limit, force a final text answer (tool_choice: none)
            var optionsForRound = round == MaxToolRounds
                ? new ChatOptions
                {
                    Temperature = chatOptions.Temperature,
                    MaxOutputTokens = chatOptions.MaxOutputTokens,
                    Reasoning = chatOptions.Reasoning,
                    Tools = chatOptions.Tools,
                    ToolMode = ChatToolMode.None
                }
                : chatOptions;

            onProgress?.Invoke(new AiChatProgressUpdate(
                Stage: "thinking",
                StatusMessage: round == 0
                    ? $"{resolvedClient.Provider} ({resolvedClient.DisplayName}) analysiert deine Frage …"
                    : $"KI wertet Tool-Ergebnisse aus (Schritt {round + 1}) …",
                AppendStep: round == 0));

            var roundResult = await InvokeStreamingRoundAsync(chatClient, messages, optionsForRound, accumulatedThinking, onProgress, ct);
            var roundResponse = roundResult.Response;
            lastFinishReason = roundResult.FinishReason;

            var functionCalls = roundResponse.Messages
                .SelectMany(m => m.Contents)
                .OfType<FunctionCallContent>()
                .ToList();

            var extractedText = ExtractTextFromResponse(roundResponse);
            var roundText = !string.IsNullOrWhiteSpace(extractedText)
                ? extractedText
                : roundResult.StreamedText;

            if (functionCalls.Count == 0 || round == MaxToolRounds)
            {
                finalAnswerText = roundText;
                if (string.IsNullOrWhiteSpace(finalAnswerText))
                {
                    _logger.LogWarning(
                        "AI chat round {Round} in thread {ThreadId} returned empty text (FinishReason={FinishReason}, ThinkingChars={ThinkingChars}, ExecutedTools={ToolCount}).",
                        round,
                        threadId,
                        roundResult.FinishReason ?? "none",
                        roundResult.ThinkingChars,
                        toolsHost.ExecutedCalls.Count);
                }
                break;
            }

            // Preserve the assistant's tool-call turn in the conversation
            foreach (var respMsg in roundResponse.Messages)
            {
                messages.Add(respMsg);
            }

            // Execute each requested tool call and return FunctionResultContent
            var resultContents = new List<AIContent>(functionCalls.Count);
            foreach (var call in functionCalls)
            {
                ct.ThrowIfCancellationRequested();

                if (!functionMap.TryGetValue(call.Name, out var fn))
                {
                    var unknownError = $"Tool '{call.Name}' ist nicht verfügbar oder für die aktuelle Rolle/Einstellung nicht erlaubt.";
                    var unknownEntry = new AiChatToolCallDto(call.Name, "read", unknownError, false, Error: unknownError);
                    onProgress?.Invoke(new AiChatProgressUpdate(
                        Stage: "tool_calling",
                        StatusMessage: unknownError,
                        NewToolCall: unknownEntry,
                        AppendStep: true));
                    resultContents.Add(new FunctionResultContent(call.CallId, new { error = unknownError }));
                    continue;
                }

                try
                {
                    var args = call.Arguments is not null
                        ? new AIFunctionArguments(call.Arguments)
                        : new AIFunctionArguments();
                    var result = await fn.InvokeAsync(args, ct);
                    resultContents.Add(new FunctionResultContent(call.CallId, result));
                }
                catch (OperationCanceledException)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    _logger.LogWarning(ex, "Tool {ToolName} threw exception in chat thread {ThreadId}.", call.Name, threadId);
                    var errText = $"Fehler bei Tool '{call.Name}': {ex.Message}";
                    resultContents.Add(new FunctionResultContent(call.CallId, new { error = errText }));
                }
            }

            messages.Add(new ChatMessage(ChatRole.Tool, resultContents));
        }

        // Recovery pass: if a reasoning model (e.g. Gemini 4) returned empty visible text after tool calls
        // (for instance because thinking consumed the turn budget), run one clean synthesis pass without tools
        // and with low reasoning effort so the answer is written out reliably.
        if (string.IsNullOrWhiteSpace(finalAnswerText) && toolsHost.ExecutedCalls.Count > 0)
        {
            onProgress?.Invoke(new AiChatProgressUpdate(
                Stage: "responding",
                StatusMessage: "KI fasst die abgerufenen Modelldaten als Antwort zusammen …",
                AppendStep: true));

            messages.Add(new ChatMessage(
                ChatRole.User,
                "Beantworte jetzt bitte meine ursprüngliche Frage ausführlich, klar strukturiert und in Markdown auf Basis der bereits abgerufenen Tool-Ergebnisse (keine weiteren Tool-Aufrufe nötig)."));

            var synthesisOptions = new ChatOptions
            {
                Temperature = omitTemperature ? null : 0.25f,
                MaxOutputTokens = _options.MaxOutputTokens,
                Reasoning = (resolvedClient.SupportsThinking || reasoningOptions is not null)
                    ? new ReasoningOptions { Effort = ReasoningEffort.Low }
                    : null,
                Tools = chatOptions.Tools,
                ToolMode = ChatToolMode.None
            };

            var synthesisResult = await InvokeStreamingRoundAsync(chatClient, messages, synthesisOptions, accumulatedThinking, onProgress, ct);
            lastFinishReason = synthesisResult.FinishReason;
            var synthText = ExtractTextFromResponse(synthesisResult.Response);
            finalAnswerText = !string.IsNullOrWhiteSpace(synthText) ? synthText : synthesisResult.StreamedText;

            if (string.IsNullOrWhiteSpace(finalAnswerText))
            {
                _logger.LogWarning(
                    "AI chat synthesis retry in thread {ThreadId} still returned empty text (FinishReason={FinishReason}, ThinkingChars={ThinkingChars}).",
                    threadId,
                    synthesisResult.FinishReason ?? "none",
                    synthesisResult.ThinkingChars);
            }
        }

        if (string.IsNullOrWhiteSpace(finalAnswerText))
        {
            var mutations = toolsHost.ExecutedCalls
                .Where(c => c.Success && c.Kind is "edit" or "comment" or "diagram")
                .ToList();

            if (mutations.Count > 0)
            {
                finalAnswerText = "Folgende Aktionen wurden ausgeführt:\n" +
                    string.Join("\n", mutations.Select(m => $"- {m.Summary}"));
            }
            else if (string.Equals(lastFinishReason, "length", StringComparison.OrdinalIgnoreCase))
            {
                finalAnswerText = "Die KI hat das Output-Token-Budget bereits während des Denkens aufgebraucht und keinen Antworttext ausgegeben. Bitte wähle oben eine niedrigere Denktiefe (z. B. **Niedrig**) und stelle die Frage erneut.";
            }
            else
            {
                finalAnswerText = "Die KI hat zwar Modelldaten abgerufen, aber keinen Antworttext zurückgegeben. Bitte stelle die Frage noch einmal oder wähle oben eine niedrigere Denktiefe (z. B. **Niedrig**).";
            }
        }

        var now = _timeProvider.GetUtcNow().UtcDateTime;
        var executedCalls = toolsHost.ExecutedCalls;
        var presentedCards = toolsHost.PresentedCards;
        var fullThinking = accumulatedThinking.Length > 0 ? accumulatedThinking.ToString().Trim() : null;
        var modelLabel = $"{resolvedClient.Provider} · {resolvedClient.DisplayName}";

        var assistantEntity = new ModelChatMessage
        {
            Id = Guid.NewGuid(),
            ThreadId = threadId,
            Role = "assistant",
            Content = finalAnswerText.Trim(),
            ThinkingContent = fullThinking,
            ModelLabel = Truncate(modelLabel, 200),
            ToolCallsJson = executedCalls.Count > 0
                ? JsonSerializer.Serialize(executedCalls, JsonOptions)
                : null,
            CardsJson = presentedCards.Count > 0
                ? JsonSerializer.Serialize(presentedCards, JsonOptions)
                : null,
            CreatedAt = now
        };

        _db.ModelChatMessages.Add(assistantEntity);
        thread.UpdatedAt = now;
        await _db.SaveChangesAsync(ct);

        var resolvedCards = presentedCards.Count > 0
            ? await _cardResolver.ResolveAsync(userId, presentedCards, ct)
            : Array.Empty<AiChatEntityCardDto>();

        return new AiChatTurnResult(
            ToMessageDto(assistantEntity, resolvedCards),
            thread.Title,
            toolsHost.GeneratedDiagramDraft,
            toolsHost.GeneratedDiagramPrompt);
    }

    private sealed record RoundInvocationResult(
        ChatResponse Response,
        string StreamedText,
        int ThinkingChars,
        string? FinishReason);

    private async Task<RoundInvocationResult> InvokeStreamingRoundAsync(
        IChatClient chatClient,
        IList<ChatMessage> messages,
        ChatOptions options,
        StringBuilder accumulatedThinking,
        Action<AiChatProgressUpdate>? onProgress,
        CancellationToken ct)
    {
        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeoutCts.CancelAfter(TimeSpan.FromSeconds(Math.Clamp(_options.TimeoutSeconds, 30, 300)));

        var updates = new List<ChatResponseUpdate>();
        var textBuffer = new StringBuilder();
        var thinkingBuffer = new StringBuilder();
        string? finishReason = null;
        var lastEmitUtc = DateTime.MinValue;
        var enteredResponding = false;

        if (accumulatedThinking.Length > 0)
        {
            accumulatedThinking.Append("\n\n---\n\n");
        }
        var prefixLen = accumulatedThinking.Length;

        await foreach (var update in chatClient.GetStreamingResponseAsync(messages, options, timeoutCts.Token))
        {
            updates.Add(update);
            if (update.FinishReason.HasValue)
            {
                finishReason = update.FinishReason.Value.Value;
            }

            var hasContentItems = false;
            foreach (var content in update.Contents)
            {
                if (content is TextReasoningContent reasoning && !string.IsNullOrEmpty(reasoning.Text))
                {
                    hasContentItems = true;
                    thinkingBuffer.Append(reasoning.Text);
                    accumulatedThinking.Append(reasoning.Text);
                }
                else if (content is TextContent text && !string.IsNullOrEmpty(text.Text))
                {
                    hasContentItems = true;
                    textBuffer.Append(text.Text);
                }
            }

            if (!hasContentItems && !string.IsNullOrEmpty(update.Text))
            {
                textBuffer.Append(update.Text);
            }

            if (onProgress is not null)
            {
                var now = DateTime.UtcNow;
                var firstOutputJustArrived = !enteredResponding && textBuffer.Length > 0;
                if (firstOutputJustArrived || (now - lastEmitUtc).TotalMilliseconds >= 250)
                {
                    lastEmitUtc = now;
                    var fullThinkingText = accumulatedThinking.Length > 0
                        ? accumulatedThinking.ToString().Trim()
                        : null;
                    var thinkingPreview = thinkingBuffer.Length > 0
                        ? TailText(thinkingBuffer.ToString(), 500)
                        : null;

                    if (textBuffer.Length > 0)
                    {
                        enteredResponding = true;
                        onProgress(new AiChatProgressUpdate(
                            Stage: "responding",
                            StatusMessage: "KI formuliert Antwort …",
                            ThinkingPreview: thinkingPreview,
                            ThinkingContent: fullThinkingText,
                            StreamingAnswerPreview: textBuffer.ToString(),
                            AppendStep: firstOutputJustArrived));
                    }
                    else if (thinkingPreview is not null)
                    {
                        onProgress(new AiChatProgressUpdate(
                            Stage: "thinking",
                            StatusMessage: "KI denkt nach …",
                            ThinkingPreview: thinkingPreview,
                            ThinkingContent: fullThinkingText));
                    }
                }
            }
        }

        // Remove separator if this round produced no thinking text
        if (thinkingBuffer.Length == 0 && prefixLen > 0 && accumulatedThinking.Length == prefixLen)
        {
            accumulatedThinking.Length = Math.Max(0, prefixLen - 7);
        }

        if (updates.Count == 0)
        {
            return new RoundInvocationResult(
                new ChatResponse(new ChatMessage(ChatRole.Assistant, string.Empty)),
                string.Empty,
                thinkingBuffer.Length,
                finishReason);
        }

        var response = updates.ToChatResponse();
        return new RoundInvocationResult(
            response,
            textBuffer.ToString(),
            thinkingBuffer.Length,
            finishReason ?? response.FinishReason?.Value);
    }

    private async Task<string> BuildSystemPromptAsync(
        Guid projectId,
        string userRole,
        bool allowMutations,
        AiChatUiContextDto? uiContext,
        string? audience,
        CancellationToken ct)
    {
        var project = await _db.Projects
            .AsNoTracking()
            .Where(p => p.Id == projectId)
            .Select(p => new { p.Name, p.Description })
            .SingleOrDefaultAsync(ct);

        var roots = await _db.ModelRoots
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

        var packagePaths = AiModelChatTools.BuildPackagePaths(roots, packages);

        var elementCount = await _db.ModelElements.AsNoTracking().CountAsync(e => e.ProjectId == projectId, ct);
        var relCount = await _db.ModelRelationships.AsNoTracking().CountAsync(r => r.ProjectId == projectId, ct);

        var views = await _db.DiagramViews
            .AsNoTracking()
            .Where(v => v.ProjectId == projectId)
            .OrderBy(v => v.Name)
            .Select(v => new { v.Id, v.Name, v.ViewType, NodeCount = v.Nodes.Count })
            .Take(60)
            .ToListAsync(ct);

        var canComment = TeamRoles.CanComment(userRole);
        var canEdit = TeamRoles.CanEdit(userRole);

        var sb = new StringBuilder();
        sb.AppendLine("Du bist der integrierte Modell-Assistent („Talk with your Model“) in Urbanist (Enterprise Architecture & Modellierungs-Tool für ArchiMate, UML und BPMN).");
        sb.AppendLine("Antworte standardmässig auf Deutsch (oder in der Sprache des Nutzers), präzise, fachlich fundiert und gut strukturiert in Markdown.");
        sb.AppendLine();
        sb.AppendLine(AiAudiencePrompt.BuildSection(audience));
        sb.AppendLine();
        sb.AppendLine("## BEGRIFFE (verwende exakt diese Wörter, auch wenn Tool-Ergebnisse oder Nutzende andere verwenden)");
        sb.AppendLine("- **Workspace** (nicht Projekt/Arbeitsbereich), **Mandant** (nicht Tenant), **Modell**, **Package** (nicht Ordner/Paket), **Element**, **Beziehung** (nicht Relation/Kante), **View** (nicht Diagramm-View/Diagramm/Ansicht), **Darstellung** (Vorkommen eines Elements in einer View, nicht Knoten).");
        sb.AppendLine("- **Auswirkung** (nicht Impact), **Wirkungsbereich** (nicht Blast Radius; alles, was von einem Ausfall betroffen wäre), **Abhängigkeiten** (nicht Upstream/Unterbau), **Hervorhebung** (nicht Overlay).");
        sb.AppendLine("- **Owner** (verantwortliche Person eines Elements oder einer View), **Pflegehoheit** (Zuständigkeit einer Abteilung für ein Package), **Qualität** und **Mangel** (nicht Governance/Issue), **Review** / „als geprüft markieren“, **Konsistenz-Check** und **Befund**.");
        sb.AppendLine("- **Freigabe** nur für den Zugriff eines weiteren Teams auf einen Workspace; **Veröffentlichung** und **Version** für den Mandantenkatalog; **Referenz** für einen übernommenen Katalogeintrag; **Abnahme** und **Abnahmekriterium** bei Synchronisationspunkten.");
        sb.AppendLine("- **Applikation** (nicht Anwendung/App), **Handlungsempfehlung** (TIME), **Zielbild**, **Plateau**, **Synchronisationspunkt**. Typnamen der Notationen bleiben englisch (z. B. Application Component, Business Process).");
        sb.AppendLine("- Rollen heissen **Bearbeiten**, **Kommentieren** und **Lesen**. Duze Nutzende und schreibe in Schweizer Rechtschreibung (ss statt ß).");
        sb.AppendLine();
        sb.AppendLine("## DEINE ARBEITSWEISE & REGELN");
        sb.AppendLine("1. **Faktenbasiert durch Tools**: Erfinde niemals Elemente, Beziehungen, Tags, Notizen, Portfolio-Daten oder Kommentare! Nutze die bereitgestellten Tools (`search_elements`, `get_element_details`, `search_relationships`, `get_view_details`, `get_model_overview`, `get_application_portfolio`, `get_technology_portfolio`, `get_data_portfolio`, `get_crud_matrix`, `get_model_review_status`, `get_application_portfolio_history`, `analyze_element_impact`, `check_model_consistency`), um gezielt echte Modelldaten abzurufen. Bei Fragen zu Ausfallwirkungen, Wirkungsbereich, Abhängigkeiten oder Wirkungsketten rufe IMMER `analyze_element_impact` auf; bei Fragen zu Modellqualität, Waisen, SPoFs, Redundanzen oder Konsistenz rufe IMMER `check_model_consistency` auf.");
        sb.AppendLine("2. **Kein ungewolltes Schreiben**: Rufe schreibende Tools (`update_*`, `assess_application_portfolio`, `set_application_target_status`, `manage_application_exception`, `manage_application_succession`, `update_technology_governance`, `update_data_governance`, `mark_element_reviewed`, `create_comment`, `resolve_comment_thread`) AUSSCHLIESSLICH dann auf, wenn der Benutzer explizit um eine Änderung, Ergänzung oder Kommentarerfassung bittet. Bei reinen Analyse- oder Verständnisfragen darfst du niemals Daten verändern.");
        sb.AppendLine("3. **Vor dem Bearbeiten prüfen**: Wenn du Felder eines Elements oder einer Beziehung ändern sollst und die UUID oder bisherigen Werte noch nicht sicher kennst, rufe zuerst `search_elements` / `get_element_details` auf, damit keine bestehenden Inhalte versehentlich verloren gehen.");
        sb.AppendLine("4. **Transparenz**: Nenne in deinen Antworten die exakten Namen der gefundenen/geänderten Elemente, Views oder Beziehungen und fasse durchgeführte Änderungen klar zusammen.");
        sb.AppendLine("   **Karten**: Nutze `show_entity_cards`, sobald du konkrete Elemente oder Views empfiehlst. Liste keine Zahlen auf, die die Karte ohnehin zeigt (Qualitätsscore, Ampel, Mängel).");

        if (!allowMutations)
        {
            sb.AppendLine("5. **Aktiver Modus: NUR LESEN**: Schreib- und Kommentar-Aktionen sind aktuell deaktiviert. Falls der Nutzer eine Änderung oder einen Kommentar anfragt, erkläre kurz, dass der Chat-Schalter auf „Nur Lesen“ steht (bzw. bei Rolle Lesen keine Schreibrechte bestehen).");
        }
        else if (canEdit)
        {
            sb.AppendLine("5. **Aktiver Modus: BEARBEITEN, VIEWS & KOMMENTARE ERLAUBT (Rolle Bearbeiten)**: Du darfst auf expliziten Wunsch bestehende Element-, Beziehungs-, View- und Package-Felder bearbeiten, Kommentare erfassen/auflösen sowie **neue Views entwerfen (`propose_new_diagram_view`) oder bestehende Views erweitern (`propose_extend_diagram_view`)**.");
            sb.AppendLine("6. **View-Workflow**: Wenn der Nutzer eine neue View erstellen oder die aktuelle View um Elemente/Beziehungen erweitern möchte, rufe `propose_new_diagram_view` bzw. `propose_extend_diagram_view` auf. Der Entwurf wird automatisch als interaktive Vorschau auf dem Canvas angezeigt und erst gespeichert, wenn der Nutzer oben auf „Übernehmen & Speichern“ klickt. Erkläre in deiner Antwort kurz, welche bestehenden und neuen Elemente im Vorschau-Entwurf enthalten sind.");
            sb.AppendLine("7. **Layout aufräumen**: Möchte der Nutzer eine gespeicherte View ordnen, ausrichten oder gerade Verbindungen, rufe `align_view_rows` auf (ohne viewId für die geöffnete View). Das wirkt sofort wie „Anordnen → Zeilen ausrichten“ und erzeugt keinen Entwurf.");
        }
        else if (canComment)
        {
            sb.AppendLine("5. **Aktiver Modus: KOMMENTARE ERLAUBT (Rolle Kommentieren)**: Du darfst auf expliziten Wunsch Kommentare erfassen/auflösen, aber keine Modellfelder bearbeiten.");
        }

        sb.AppendLine();
        sb.AppendLine("## WORKSPACE-ÜBERSICHT");
        sb.AppendLine($"- Workspace: {project?.Name ?? "Unbekannt"}");
        if (!string.IsNullOrWhiteSpace(project?.Description))
        {
            sb.AppendLine($"- Beschreibung: {project.Description}");
        }
        sb.AppendLine($"- Benutzerrolle: {TeamRoles.Label(userRole)}");
        sb.AppendLine($"- Umfang: {elementCount} Elemente, {relCount} Beziehungen, {views.Count} Views, {packages.Count} Packages");

        if (packages.Count > 0)
        {
            sb.AppendLine("- Packages:");
            foreach (var p in packages.Take(40))
            {
                sb.AppendLine($"  - {p.Id:D} | {packagePaths.GetValueOrDefault(p.Id, p.Name)}");
            }
        }

        if (views.Count > 0)
        {
            sb.AppendLine("- Views:");
            foreach (var v in views)
            {
                sb.AppendLine($"  - {v.Id:D} | {v.Name} ({v.ViewType}, {v.NodeCount} Darstellungen)");
            }
        }

        // Attach live UI focus context if user has an active view / selected element / relationship
        if (uiContext is not null &&
            (uiContext.ActiveViewId.HasValue || uiContext.SelectedElementId.HasValue || uiContext.SelectedRelationshipId.HasValue))
        {
            sb.AppendLine();
            sb.AppendLine("## AKTUELLER FOKUS DES BENUTZERS IM STUDIO");
            sb.AppendLine("(Wenn der Nutzer von „dieser View“, „diesem Element“ oder „hier“ spricht, meint er in der Regel diesen Fokus.)");

            if (uiContext.ActiveViewId.HasValue)
            {
                var activeView = await _db.DiagramViews
                    .AsNoTracking()
                    .Include(v => v.Nodes).ThenInclude(n => n.Element)
                    .SingleOrDefaultAsync(v => v.Id == uiContext.ActiveViewId.Value && v.ProjectId == projectId, ct);

                if (activeView is not null)
                {
                    sb.AppendLine($"- Aktive View: \"{activeView.Name}\" (viewId={activeView.Id:D}, viewType={activeView.ViewType}, {activeView.Nodes.Count} Darstellungen)");
                    var viewpoint = await new ViewpointService(_db).FindForWorkspaceAsync(projectId, activeView.ViewpointId, ct);
                    if (viewpoint is not null) sb.AppendLine($"  - {ViewpointService.PromptContext(viewpoint)}");
                    var nodePreview = activeView.Nodes
                        .Where(n => n.Element is not null)
                        .Take(25)
                        .Select(n => $"{n.Element!.Title} [{n.Element.ElementType}, id={n.ElementId:D}]");
                    if (activeView.Nodes.Count > 0)
                    {
                        sb.AppendLine($"  - Elemente in aktiver View: {string.Join("; ", nodePreview)}");
                    }
                }
            }

            if (uiContext.SelectedElementId.HasValue)
            {
                var selEl = await _db.ModelElements
                    .AsNoTracking()
                    .Where(e => e.Id == uiContext.SelectedElementId.Value && e.ProjectId == projectId)
                    .Select(e => new { e.Id, e.Title, e.Alias, e.ElementType })
                    .SingleOrDefaultAsync(ct);

                if (selEl is not null)
                {
                    var alias = string.IsNullOrWhiteSpace(selEl.Alias) ? "" : $" (Alias: {selEl.Alias})";
                    sb.AppendLine($"- Ausgewähltes Element: \"{selEl.Title}\"{alias} [{selEl.ElementType}, elementId={selEl.Id:D}]");
                }
            }

            if (uiContext.SelectedRelationshipId.HasValue)
            {
                var selRel = await _db.ModelRelationships
                    .AsNoTracking()
                    .Include(r => r.SourceElement)
                    .Include(r => r.TargetElement)
                    .SingleOrDefaultAsync(r => r.Id == uiContext.SelectedRelationshipId.Value && r.ProjectId == projectId, ct);

                if (selRel is not null)
                {
                    var source = selRel.SourceRelationshipId is { } sourceId
                        ? (await RelationshipEndpointResolver.ResolveAsync(_db, projectId, null, sourceId, ct))?.Label
                        : selRel.SourceElement?.Title;
                    var target = selRel.TargetRelationshipId is { } targetId
                        ? (await RelationshipEndpointResolver.ResolveAsync(_db, projectId, null, targetId, ct))?.Label
                        : selRel.TargetElement?.Title;
                    sb.AppendLine($"- Ausgewählte Beziehung: {source} --[{selRel.RelationshipType} {selRel.Name}]--> {target} (relationshipId={selRel.Id:D})");
                }
            }
        }

        return sb.ToString();
    }

    private async Task<string> BuildTenantSystemPromptAsync(
        Guid userId,
        bool allowMutations,
        AiChatUiContextDto? uiContext,
        string? audience,
        CancellationToken ct)
    {
        var workspaces = await WorkspaceListing.LoadAsync(_db, userId, null, null, ct, includeShared: true);
        var today = _timeProvider.GetUtcNow().UtcDateTime.ToString("yyyy-MM-dd");

        var sb = new StringBuilder();
        sb.AppendLine("Du bist der Mandanten-Assistent („KI-Chat“) auf der Startseite von Urbanist (Enterprise Architecture & Modellierungs-Tool für ArchiMate, UML und BPMN). Du arbeitest über alle Workspaces, die der Nutzer lesen darf.");
        sb.AppendLine("Antworte standardmässig auf Deutsch (oder in der Sprache des Nutzers), präzise, fachlich fundiert und gut strukturiert in Markdown.");
        sb.AppendLine();
        sb.AppendLine(AiAudiencePrompt.BuildSection(audience));
        sb.AppendLine($"Heutiges Datum: {today}.");
        sb.AppendLine();
        sb.AppendLine("## BEGRIFFE (verwende exakt diese Wörter, auch wenn Tool-Ergebnisse oder Nutzende andere verwenden)");
        sb.AppendLine("- **Workspace** (nicht Projekt/Arbeitsbereich), **Mandant** (nicht Tenant), **Modell**, **Package** (nicht Ordner/Paket), **Element**, **Beziehung** (nicht Relation/Kante), **View** (nicht Diagramm-View/Diagramm/Ansicht), **Darstellung** (Vorkommen eines Elements in einer View, nicht Knoten).");
        sb.AppendLine("- **Auswirkung** (nicht Impact), **Wirkungsbereich**, **Abhängigkeiten**, **Owner**, **Pflegehoheit**, **Qualität** und **Mangel**, **Review** / „als geprüft markieren“, **Konsistenz-Check** und **Befund**.");
        sb.AppendLine("- **Applikation** (nicht Anwendung/App), **Handlungsempfehlung** (TIME), **Zielbild**, **Plateau**, **Synchronisationspunkt**. Typnamen der Notationen bleiben englisch (z. B. Application Component, Business Process).");
        sb.AppendLine("- Rollen heissen **Bearbeiten**, **Kommentieren** und **Lesen**. Duze Nutzende und schreibe in Schweizer Rechtschreibung (ss statt ß).");
        sb.AppendLine();
        sb.AppendLine("## DEINE ARBEITSWEISE & REGELN");
        sb.AppendLine("1. **Faktenbasiert durch Tools**: Erfinde niemals Elemente, Zahlen oder Befunde. Beginne bei Übersichtsfragen mit den aggregierten Tools (`get_tenant_dashboard`, `get_my_owned_entities`) und gehe erst dann gezielt pro Workspace vor.");
        sb.AppendLine("2. **Workspace-Tools brauchen `projectId`**: Jedes Workspace-Tool (z. B. `search_elements`, `get_element_details`, `analyze_element_impact`) verlangt die `projectId` des Ziel-Workspaces. Nimm sie aus der Liste unten, aus Tool-Ergebnissen oder rufe `list_workspaces` auf. Deine Rolle gilt pro Workspace; das System lehnt unzulässige Aufrufe ab.");
        sb.AppendLine("3. **Karten**: Nutze `show_entity_cards` (mit `projectId` je Eintrag), sobald du konkrete Elemente oder Views empfiehlst. Liste keine Zahlen auf, die die Karte ohnehin zeigt (Qualitätsscore, Ampel, Mängel).");
        sb.AppendLine("4. **Transparenz**: Nenne die exakten Namen der Entitäten samt Workspace und fasse durchgeführte Änderungen klar zusammen.");
        if (!allowMutations)
        {
            sb.AppendLine("5. **Aktiver Modus: NUR LESEN**: Schreib- und Kommentar-Aktionen sind aktuell deaktiviert. Falls der Nutzer eine Änderung anfragt, erkläre kurz, dass der Schalter „Änderungen erlauben“ aus ist.");
        }
        else
        {
            sb.AppendLine("5. **Aktiver Modus: ÄNDERUNGEN ERLAUBT**: Rufe schreibende Tools (`update_*`, `assess_application_portfolio`, `set_application_target_status`, `manage_*`, `mark_element_reviewed`, `create_comment`, `resolve_comment_thread`) AUSSCHLIESSLICH auf, wenn der Nutzer ausdrücklich um eine Änderung bittet, und prüfe vorher mit `search_elements` / `get_element_details`, was geändert wird. In Workspaces mit der Rolle Lesen ist nichts erlaubt, mit Kommentieren nur Kommentare.");
            sb.AppendLine("6. **Keine View-Entwürfe**: Neue Views oder View-Erweiterungen sind hier nicht möglich (kein Canvas). Verweise dafür auf das Studio.");
        }

        sb.AppendLine();
        sb.AppendLine("## LESBARE WORKSPACES (projectId | Name | Team | deine Rolle)");
        foreach (var w in workspaces.Take(40))
        {
            sb.AppendLine($"- {w.Id:D} | {w.Name} | {w.TeamName} | {TeamRoles.Label(w.Role)}");
        }
        if (workspaces.Count > 40)
        {
            sb.AppendLine($"- … und {workspaces.Count - 40} weitere (siehe `list_workspaces`).");
        }

        var focus = uiContext?.Focus;
        if (focus is not null && !string.IsNullOrWhiteSpace(focus.Label))
        {
            sb.AppendLine();
            sb.AppendLine("## BEZUG DES NUTZERS");
            sb.AppendLine("(Der Nutzer hat den Chat aus diesem Kontext geöffnet; „das hier“ meint in der Regel diesen Bezug.)");
            sb.AppendLine($"- Herkunft: {focus.Source}");
            sb.AppendLine($"- Bezeichnung: {Truncate(focus.Label.Trim(), 300)}");
            if (focus.ProjectId.HasValue)
            {
                var name = workspaces.FirstOrDefault(w => w.Id == focus.ProjectId.Value)?.Name;
                if (name is not null)
                {
                    sb.AppendLine($"- Workspace: {name} (projectId={focus.ProjectId.Value:D})");
                }
            }
            if (focus.EntityId.HasValue)
            {
                sb.AppendLine($"- Entität: entityId={focus.EntityId.Value:D}");
            }
            if (!string.IsNullOrWhiteSpace(focus.DashboardFilter))
            {
                sb.AppendLine($"- Filter der Mandanten-Übersicht: {Truncate(focus.DashboardFilter.Trim(), 200)}");
            }
        }

        return sb.ToString();
    }

    private static ReasoningOptions? BuildReasoningOptions(string? requestOverride, string providerName)
    {
        var raw = !string.IsNullOrWhiteSpace(requestOverride)
            ? requestOverride.Trim().ToLowerInvariant()
            : null;

        if (string.IsNullOrWhiteSpace(raw) &&
            providerName.Equals(AiProviders.Gemini, StringComparison.OrdinalIgnoreCase))
        {
            // Match AiDiagramService: default Gemini (especially Gemini 4 thinking models) to "medium"
            // so thinking tokens don't starve visible answer output after large tool results.
            raw = "medium";
        }

        if (string.IsNullOrWhiteSpace(raw))
        {
            return null;
        }

        ReasoningEffort? effort = raw switch
        {
            "none" => ReasoningEffort.None,
            "minimal" or "low" => ReasoningEffort.Low,
            "medium" => ReasoningEffort.Medium,
            "high" => ReasoningEffort.High,
            "xhigh" or "extrahigh" => ReasoningEffort.ExtraHigh,
            _ => null
        };

        return effort.HasValue
            ? new ReasoningOptions
            {
                Effort = effort.Value,
                Output = providerName.Equals(AiProviders.OpenAI, StringComparison.OrdinalIgnoreCase) && effort.Value != ReasoningEffort.None
                    ? ReasoningOutput.Summary
                    : null
            }
            : null;
    }

    private static string ExtractTextFromResponse(ChatResponse response)
    {
        var sb = new StringBuilder();
        foreach (var msg in response.Messages)
        {
            var foundTextContent = false;
            foreach (var content in msg.Contents)
            {
                if (content is TextContent tc && !string.IsNullOrEmpty(tc.Text))
                {
                    foundTextContent = true;
                    sb.Append(tc.Text);
                }
            }
            if (!foundTextContent && !string.IsNullOrEmpty(msg.Text))
            {
                sb.Append(msg.Text);
            }
        }
        return sb.ToString();
    }

    private async Task<Guid> ResolveTenantIdAsync(Guid? projectId, CancellationToken ct)
    {
        if (projectId.HasValue)
        {
            return await _db.Projects.AsNoTracking()
                .Where(p => p.Id == projectId.Value)
                .Select(p => p.TenantId)
                .SingleAsync(ct);
        }

        return _db.ActiveTenantId ?? throw new InvalidOperationException("Kein aktiver Mandant ausgewählt.");
    }

    private static IReadOnlyList<AiChatCardRefDto> ParseCardRefs(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return Array.Empty<AiChatCardRefDto>();
        }

        try
        {
            return JsonSerializer.Deserialize<List<AiChatCardRefDto>>(json, JsonOptions)
                   ?? (IReadOnlyList<AiChatCardRefDto>)Array.Empty<AiChatCardRefDto>();
        }
        catch (JsonException)
        {
            return Array.Empty<AiChatCardRefDto>();
        }
    }

    private static AiChatMessageDto ToMessageDto(ModelChatMessage entity, IReadOnlyList<AiChatEntityCardDto>? cards = null)
    {
        IReadOnlyList<AiChatToolCallDto> toolCalls = Array.Empty<AiChatToolCallDto>();
        if (!string.IsNullOrWhiteSpace(entity.ToolCallsJson))
        {
            try
            {
                toolCalls = JsonSerializer.Deserialize<List<AiChatToolCallDto>>(entity.ToolCallsJson, JsonOptions)
                            ?? (IReadOnlyList<AiChatToolCallDto>)Array.Empty<AiChatToolCallDto>();
            }
            catch (JsonException)
            {
                toolCalls = Array.Empty<AiChatToolCallDto>();
            }
        }

        return new AiChatMessageDto(
            entity.Id,
            entity.ThreadId,
            entity.Role,
            entity.Content,
            toolCalls,
            entity.CreatedAt,
            entity.ThinkingContent,
            entity.ModelLabel,
            cards ?? Array.Empty<AiChatEntityCardDto>());
    }

    private static string DeriveThreadTitle(string firstMessage)
    {
        var singleLine = firstMessage.Replace('\r', ' ').Replace('\n', ' ').Trim();
        while (singleLine.Contains("  ", StringComparison.Ordinal))
        {
            singleLine = singleLine.Replace("  ", " ", StringComparison.Ordinal);
        }
        return singleLine.Length <= 64 ? singleLine : singleLine[..61].TrimEnd() + "…";
    }

    private static string TailText(string text, int maxLen) =>
        text.Length <= maxLen ? text : "…" + text[^maxLen..];

    private static string Truncate(string text, int maxLen) =>
        text.Length <= maxLen ? text : text[..maxLen];
}
