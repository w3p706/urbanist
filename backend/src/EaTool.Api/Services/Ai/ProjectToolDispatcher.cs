using System.Text.Json;
using System.Text.Json.Nodes;
using EaTool.Api.Contracts;
using EaTool.Api.Data;
using EaTool.Api.Domain;
using EaTool.Api.Services.Analysis;
using EaTool.Api.Services.Email;
using EaTool.Api.Services.Portfolio;
using Microsoft.Extensions.AI;

namespace EaTool.Api.Services.Ai;

/// <summary>Result of the caller-specific capability check (PAT scopes ∩ role for MCP, "allow changes" ∩ role for chat).</summary>
public sealed record ProjectToolCapabilities(bool AllowCommentMutations, bool AllowModelMutations, string? Error = null)
{
    public static ProjectToolCapabilities Denied(string error) => new(false, false, error);
}

public sealed record ProjectToolBindOptions(
    bool ProjectPinned = false,
    string? PublicBaseUrl = null,
    Guid? ActiveViewId = null,
    string? Provider = null,
    string? ModelId = null,
    string? ReasoningEffort = null,
    Action<AiChatToolCallDto>? OnToolExecuted = null,
    Action<string>? OnDiagramProgress = null,
    Action<AiChatCardRefDto>? OnCardPresented = null);

public sealed record ProjectToolBinding(ProjectAccessResult Access, AiModelChatTools Tools);

/// <summary>
/// Shared "tool with projectId → live RBAC → <see cref="AiModelChatTools"/> for that workspace" dispatcher.
/// Used by the global MCP endpoint and by the tenant-wide AI chat on the home page.
/// </summary>
public sealed class ProjectToolDispatcher
{
    public const string NotFoundMessage = "Workspace nicht gefunden.";

    private readonly EaToolDbContext _db;
    private readonly AiDiagramService _diagramService;
    private readonly CollaborationNotifier _notifier;
    private readonly CommentNotificationService _commentNotifications;
    private readonly ProjectAccessService _accessService;
    private readonly PortfolioService _portfolioService;
    private readonly ModelAnalysisService _analysisService;
    private readonly TimeProvider _timeProvider;

    public ProjectToolDispatcher(
        EaToolDbContext db,
        AiDiagramService diagramService,
        CollaborationNotifier notifier,
        CommentNotificationService commentNotifications,
        ProjectAccessService accessService,
        PortfolioService portfolioService,
        ModelAnalysisService analysisService,
        TimeProvider timeProvider)
    {
        _db = db;
        _diagramService = diagramService;
        _notifier = notifier;
        _commentNotifications = commentNotifications;
        _accessService = accessService;
        _portfolioService = portfolioService;
        _analysisService = analysisService;
        _timeProvider = timeProvider;
    }

    /// <summary>
    /// Checks live access (neutral "Workspace nicht gefunden." without access), lets the caller cap the capabilities
    /// and builds the tool engine for the target workspace. Returns either a binding or an error message.
    /// </summary>
    public async Task<(ProjectToolBinding? Binding, string? Error)> BindAsync(
        Guid userId,
        Guid projectId,
        Func<ProjectAccessResult, ProjectToolCapabilities> authorize,
        ProjectToolBindOptions? options,
        CancellationToken ct)
    {
        var access = await _accessService.GetProjectAccessAsync(userId, projectId, ct);
        if (!access.HasAccess)
        {
            return (null, NotFoundMessage);
        }

        var capabilities = authorize(access);
        if (capabilities.Error is not null)
        {
            return (null, capabilities.Error);
        }

        options ??= new ProjectToolBindOptions();
        var tools = new AiModelChatTools(
            db: _db,
            diagramService: _diagramService,
            notifier: _notifier,
            commentNotifications: _commentNotifications,
            timeProvider: _timeProvider,
            projectId: projectId,
            userId: userId,
            userRole: access.Role!,
            allowMutations: false,
            activeViewId: options.ActiveViewId,
            provider: options.Provider,
            modelId: options.ModelId,
            reasoningEffort: options.ReasoningEffort,
            onToolExecuted: options.OnToolExecuted,
            onDiagramProgress: options.OnDiagramProgress,
            allowCommentMutations: capabilities.AllowCommentMutations,
            allowModelMutations: capabilities.AllowModelMutations,
            publicBaseUrl: options.PublicBaseUrl,
            accessService: _accessService,
            portfolioService: _portfolioService,
            analysisService: _analysisService,
            projectPinned: options.ProjectPinned,
            onCardPresented: options.OnCardPresented);

        return (new ProjectToolBinding(access, tools), null);
    }

    /// <summary>Adds the mandatory <c>projectId</c> property to a tool input schema (required unless the project is pinned).</summary>
    public static JsonObject BuildProjectToolInputSchema(JsonElement baseSchema, bool isPinned)
    {
        var schemaNode = JsonNode.Parse(baseSchema.GetRawText()) as JsonObject ?? new JsonObject();
        schemaNode["type"] = "object";

        if (schemaNode["properties"] is not JsonObject properties)
        {
            properties = new JsonObject();
            schemaNode["properties"] = properties;
        }

        var orderedProperties = new JsonObject
        {
            ["projectId"] = new JsonObject
            {
                ["type"] = "string",
                ["description"] = isPinned
                    ? "Optionale Workspace-UUID (standardmässig der fest gebundene Workspace dieses Tokens bzw. Endpunkts)."
                    : "UUID des Urbanist-Workspaces (ermittelbar über das Tool 'list_workspaces')."
            }
        };

        foreach (var kvp in properties)
        {
            if (string.Equals(kvp.Key, "projectId", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }
            orderedProperties[kvp.Key] = kvp.Value?.DeepClone();
        }

        schemaNode["properties"] = orderedProperties;

        if (!isPinned)
        {
            var required = schemaNode["required"] as JsonArray ?? new JsonArray();
            var hasProjectId = required.Any(n => string.Equals(n?.GetValue<string>(), "projectId", StringComparison.Ordinal));
            if (!hasProjectId)
            {
                var nextRequired = new JsonArray { "projectId" };
                foreach (var item in required)
                {
                    if (item is not null)
                    {
                        nextRequired.Add(item.DeepClone());
                    }
                }
                schemaNode["required"] = nextRequired;
            }
        }

        return schemaNode;
    }

    /// <summary>Converts raw JSON tool arguments to <see cref="AIFunctionArguments"/> (without <c>projectId</c>).</summary>
    public static AIFunctionArguments BuildFunctionArguments(JsonElement? arguments)
    {
        var aiArgs = new AIFunctionArguments();
        if (!arguments.HasValue || arguments.Value.ValueKind != JsonValueKind.Object)
        {
            return aiArgs;
        }

        foreach (var prop in arguments.Value.EnumerateObject())
        {
            if (string.Equals(prop.Name, "projectId", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (prop.Value.ValueKind == JsonValueKind.Null)
            {
                aiArgs[prop.Name] = null;
            }
            else
            {
                aiArgs[prop.Name] = prop.Value.Clone();
            }
        }

        return aiArgs;
    }

    /// <summary>Serializes the raw result of a tool invocation like the MCP endpoint does.</summary>
    public static string SerializeResult(object? invocationResult, JsonSerializerOptions jsonOptions) =>
        invocationResult switch
        {
            JsonElement je => je.GetRawText(),
            string s => s,
            _ => JsonSerializer.Serialize(invocationResult ?? new { ok = true }, jsonOptions)
        };
}
