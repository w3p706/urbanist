using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using EaTool.Api.Contracts;
using EaTool.Api.Data;
using EaTool.Api.Services;
using EaTool.Api.Services.Mcp;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace EaTool.Api.Controllers;

/// <summary>
/// MCP Streamable HTTP endpoint (MCP spec 2025-06-18 / 2025-03-26 / 2024-11-05).
/// Supports both the global user endpoint (/api/mcp) and project-pinned endpoint (/api/projects/{projectId}/mcp),
/// authenticated exclusively via individual Personal Access Tokens (PATs) with live RBAC capping.
/// </summary>
[ApiController]
[AllowAnonymous]
public sealed class McpController : ControllerBase
{
    public const string SessionIdHeader = "Mcp-Session-Id";
    public const string ProtocolVersionHeader = "MCP-Protocol-Version";

    private static readonly string[] SupportedProtocolVersions =
    [
        "2025-06-18",
        "2025-03-26",
        "2024-11-05"
    ];

    private const string DefaultProtocolVersion = "2025-06-18";

    private static readonly JsonSerializerOptions JsonWriteOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = false
    };

    private readonly McpAuthService _authService;
    private readonly McpSessionManager _sessionManager;
    private readonly McpToolCatalogService _toolCatalog;
    private readonly McpViewExportTokenManager _viewExportTokens;
    private readonly EaToolDbContext _db;
    private readonly ProjectAccessService _accessService;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<McpController> _logger;

    public McpController(
        McpAuthService authService,
        McpSessionManager sessionManager,
        McpToolCatalogService toolCatalog,
        McpViewExportTokenManager viewExportTokens,
        EaToolDbContext db,
        ProjectAccessService accessService,
        TimeProvider timeProvider,
        ILogger<McpController> logger)
    {
        _authService = authService;
        _sessionManager = sessionManager;
        _toolCatalog = toolCatalog;
        _viewExportTokens = viewExportTokens;
        _db = db;
        _accessService = accessService;
        _timeProvider = timeProvider;
        _logger = logger;
    }

    // =========================================================================
    // Global Endpoint (/api/mcp)
    // =========================================================================

    [HttpPost("api/mcp")]
    public Task<IActionResult> PostGlobal(CancellationToken ct) => HandlePostAsync(null, ct);

    [HttpGet("api/mcp")]
    public Task<IActionResult> GetGlobal(CancellationToken ct) => HandleGetAsync(null, ct);

    [HttpDelete("api/mcp")]
    public Task<IActionResult> DeleteGlobal(CancellationToken ct) => HandleDeleteAsync(null, ct);

    // =========================================================================
    // Project-Pinned Endpoint (/api/projects/{projectId}/mcp)
    // =========================================================================

    [HttpPost("api/projects/{projectId:guid}/mcp")]
    public Task<IActionResult> PostProject(Guid projectId, CancellationToken ct) => HandlePostAsync(projectId, ct);

    [HttpGet("api/projects/{projectId:guid}/mcp")]
    public Task<IActionResult> GetProject(Guid projectId, CancellationToken ct) => HandleGetAsync(projectId, ct);

    [HttpDelete("api/projects/{projectId:guid}/mcp")]
    public Task<IActionResult> DeleteProject(Guid projectId, CancellationToken ct) => HandleDeleteAsync(projectId, ct);

    // =========================================================================
    // Ephemeral Passwordless Read-Only View Export Snapshot
    // =========================================================================

    [HttpPost("api/mcp/view-exports/snapshot")]
    public async Task<ActionResult<McpViewExportSnapshotDto>> GetViewExportSnapshot(
        [FromBody] InspectTokenRequest? request,
        CancellationToken ct)
    {
        Response.Headers["Cache-Control"] = "no-store";

        var exportToken = request?.Token;
        if (!_viewExportTokens.TryGetValidGrant(exportToken, out var grant) || grant is null)
        {
            return NotFound(new { message = "Export-Link ist ungültig oder abgelaufen." });
        }

        var now = _timeProvider.GetUtcNow().UtcDateTime;

        // Live re-verification of PAT, user active state, and current RBAC project read access
        var patState = await _db.PersonalAccessTokens
            .AsNoTracking()
            .Where(t => t.Id == grant.PersonalAccessTokenId && t.UserId == grant.UserId)
            .Select(t => new
            {
                t.TenantId,
                t.RevokedAt,
                t.ExpiresAt,
                UserIsActive = t.User != null && t.User.IsActive
            })
            .SingleOrDefaultAsync(ct);

        if (patState is null ||
            !patState.UserIsActive ||
            patState.RevokedAt.HasValue ||
            (patState.ExpiresAt.HasValue && patState.ExpiresAt.Value <= now))
        {
            return NotFound(new { message = "Export-Link ist ungültig oder abgelaufen." });
        }

        _db.ActiveTenantId = patState.TenantId;
        var access = await _accessService.GetProjectAccessAsync(grant.UserId, grant.ProjectId, ct);
        if (!access.CanRead)
        {
            return NotFound(new { message = "Export-Link ist ungültig oder abgelaufen." });
        }

        var project = await _db.Projects
            .AsNoTracking()
            .Where(p => p.Id == grant.ProjectId)
            .Select(p => new { p.Id, p.Name })
            .SingleOrDefaultAsync(ct);

        var view = await _db.DiagramViews
            .AsNoTracking()
            .AsSplitQuery()
            .Include(v => v.Nodes)
            .Include(v => v.Edges)
            .SingleOrDefaultAsync(v => v.Id == grant.ViewId && v.ProjectId == grant.ProjectId, ct);

        if (project is null || view is null)
        {
            return NotFound(new { message = "View wurde nicht gefunden." });
        }

        var elementIds = view.Nodes.Select(n => n.ElementId).Distinct().ToList();
        var relationshipIds = view.Edges.Select(e => e.RelationshipId).Distinct().ToList();

        var elements = elementIds.Count == 0
            ? new List<ModelElementDto>()
            : (await _db.ModelElements
                .AsNoTracking()
                .Include(e => e.Tags)
                .Where(e => e.ProjectId == grant.ProjectId && elementIds.Contains(e.Id))
                .ToListAsync(ct))
                .Select(e => e.ToDto())
                .ToList();

        var relationships = relationshipIds.Count == 0
            ? new List<ModelRelationshipDto>()
            : (await _db.ModelRelationships
                .AsNoTracking()
                .Include(r => r.ExchangedObjects)
                .Where(r => r.ProjectId == grant.ProjectId && relationshipIds.Contains(r.Id))
                .ToListAsync(ct))
                .Select(r => r.ToDto())
                .ToList();

        var modelRoots = (await _db.ModelRoots
            .AsNoTracking()
            .Where(r => r.ProjectId == grant.ProjectId)
            .OrderBy(r => r.SortOrder)
            .ThenBy(r => r.Name)
            .ToListAsync(ct))
            .Select(r => r.ToDto())
            .ToList();

        var packages = (await _db.Packages
            .AsNoTracking()
            .Where(p => p.ProjectId == grant.ProjectId)
            .OrderBy(p => p.SortOrder)
            .ThenBy(p => p.Name)
            .ToListAsync(ct))
            .Select(p => p.ToDto())
            .ToList();

        return Ok(new McpViewExportSnapshotDto(
            ProjectId: project.Id,
            ProjectName: project.Name,
            View: view.ToDto(),
            ModelRoots: modelRoots,
            Packages: packages,
            Elements: elements,
            Relationships: relationships,
            ExpiresAtUtc: grant.ExpiresAtUtc));
    }

    // =========================================================================
    // Core Streamable HTTP Handlers
    // =========================================================================

    private async Task<IActionResult> HandlePostAsync(Guid? routeProjectId, CancellationToken ct)
    {
        var authResult = await _authService.AuthenticateAsync(Request, routeProjectId, ct);
        if (!authResult.Succeeded || authResult.Context is null)
        {
            return AuthFailureResult(authResult);
        }

        var auth = authResult.Context;

        JsonDocument? doc;
        try
        {
            doc = await JsonDocument.ParseAsync(Request.Body, cancellationToken: ct);
        }
        catch (JsonException ex)
        {
            return JsonRpcErrorResponse(null, -32700, $"Parse error: {ex.Message}");
        }

        using (doc)
        {
            var root = doc.RootElement;
            if (root.ValueKind == JsonValueKind.Array)
            {
                if (root.GetArrayLength() == 0)
                {
                    return JsonRpcErrorResponse(null, -32600, "Invalid Request: empty batch.");
                }

                var responses = new JsonArray();
                foreach (var item in root.EnumerateArray())
                {
                    var (resp, earlyHttpError) = await ProcessSingleMessageAsync(auth, item, ct);
                    if (earlyHttpError is not null)
                    {
                        return earlyHttpError;
                    }
                    if (resp is not null)
                    {
                        responses.Add(resp);
                    }
                }

                if (responses.Count == 0)
                {
                    return Accepted();
                }

                Response.Headers["Cache-Control"] = "no-cache";
                return Content(responses.ToJsonString(JsonWriteOptions), "application/json", Encoding.UTF8);
            }

            if (root.ValueKind != JsonValueKind.Object)
            {
                return JsonRpcErrorResponse(null, -32600, "Invalid Request: expected JSON-RPC object or batch array.");
            }

            var (singleResponse, httpError) = await ProcessSingleMessageAsync(auth, root, ct);
            if (httpError is not null)
            {
                return httpError;
            }

            if (singleResponse is null)
            {
                return Accepted();
            }

            Response.Headers["Cache-Control"] = "no-cache";
            return Content(singleResponse.ToJsonString(JsonWriteOptions), "application/json", Encoding.UTF8);
        }
    }

    private async Task<IActionResult> HandleGetAsync(Guid? routeProjectId, CancellationToken ct)
    {
        var authResult = await _authService.AuthenticateAsync(Request, routeProjectId, ct);
        if (!authResult.Succeeded || authResult.Context is null)
        {
            return AuthFailureResult(authResult);
        }

        var accept = Request.Headers.Accept.ToString();
        if (!accept.Contains("text/event-stream", StringComparison.OrdinalIgnoreCase))
        {
            return StatusCode(StatusCodes.Status405MethodNotAllowed, new
            {
                message = "GET erfordert 'Accept: text/event-stream' gemäss MCP Streamable HTTP."
            });
        }

        var sessionId = Request.Headers[SessionIdHeader].FirstOrDefault();
        if (!string.IsNullOrWhiteSpace(sessionId) &&
            !_sessionManager.TryValidateSession(sessionId, authResult.Context.UserId, authResult.Context.TokenId, authResult.Context.EffectivePinnedProjectId, out _))
        {
            return NotFound(new { message = "MCP-Session nicht gefunden oder abgelaufen." });
        }

        Response.StatusCode = StatusCodes.Status200OK;
        Response.Headers["Content-Type"] = "text/event-stream; charset=utf-8";
        Response.Headers["Cache-Control"] = "no-cache, no-transform";
        Response.Headers["Connection"] = "keep-alive";
        Response.Headers["X-Accel-Buffering"] = "no";

        await Response.WriteAsync(": urbanist-mcp-stream-ready\n\n", ct);
        await Response.Body.FlushAsync(ct);

        try
        {
            while (!ct.IsCancellationRequested)
            {
                await Task.Delay(TimeSpan.FromSeconds(25), ct);
                await Response.WriteAsync(": ping\n\n", ct);
                await Response.Body.FlushAsync(ct);
            }
        }
        catch (OperationCanceledException)
        {
            // Normal client disconnect
        }

        return new EmptyResult();
    }

    private async Task<IActionResult> HandleDeleteAsync(Guid? routeProjectId, CancellationToken ct)
    {
        var authResult = await _authService.AuthenticateAsync(Request, routeProjectId, ct);
        if (!authResult.Succeeded || authResult.Context is null)
        {
            return AuthFailureResult(authResult);
        }

        var sessionId = Request.Headers[SessionIdHeader].FirstOrDefault();
        if (!string.IsNullOrWhiteSpace(sessionId))
        {
            _sessionManager.RemoveSession(sessionId, authResult.Context.UserId, authResult.Context.TokenId);
        }

        return NoContent();
    }

    // =========================================================================
    // JSON-RPC 2.0 Message Dispatch
    // =========================================================================

    private async Task<(JsonObject? Response, IActionResult? HttpError)> ProcessSingleMessageAsync(
        McpAuthContext auth,
        JsonElement message,
        CancellationToken ct)
    {
        if (message.ValueKind != JsonValueKind.Object)
        {
            return (BuildErrorObject(null, -32600, "Invalid Request."), null);
        }

        var hasId = message.TryGetProperty("id", out var idElement) && idElement.ValueKind != JsonValueKind.Null;
        JsonNode? idNode = hasId ? JsonNode.Parse(idElement.GetRawText()) : null;

        if (!message.TryGetProperty("method", out var methodElement) || methodElement.ValueKind != JsonValueKind.String)
        {
            // Client JSON-RPC response (no method) -> accept silently per Streamable HTTP
            if (!hasId || message.TryGetProperty("result", out _) || message.TryGetProperty("error", out _))
            {
                return (null, null);
            }

            return (BuildErrorObject(idNode, -32600, "Invalid Request: missing method."), null);
        }

        var method = methodElement.GetString()!;
        JsonElement? paramsElement = message.TryGetProperty("params", out var p) ? p : null;

        // Validate optional Mcp-Session-Id header on non-initialize messages
        var incomingSessionId = Request.Headers[SessionIdHeader].FirstOrDefault();
        if (!string.Equals(method, "initialize", StringComparison.Ordinal) &&
            !string.IsNullOrWhiteSpace(incomingSessionId))
        {
            if (!_sessionManager.TryValidateSession(incomingSessionId, auth.UserId, auth.TokenId, auth.EffectivePinnedProjectId, out _))
            {
                return (null, NotFound(new { message = "MCP-Session nicht gefunden oder abgelaufen. Bitte erneut initialisieren." }));
            }
        }

        // Notifications (no id) -> 202 Accepted
        if (!hasId)
        {
            return (null, null);
        }

        try
        {
            switch (method)
            {
                case "initialize":
                {
                    var requestedVersion = GetNestedString(paramsElement, "protocolVersion");
                    var negotiatedVersion = !string.IsNullOrWhiteSpace(requestedVersion) &&
                                            SupportedProtocolVersions.Contains(requestedVersion, StringComparer.Ordinal)
                        ? requestedVersion
                        : DefaultProtocolVersion;

                    var session = _sessionManager.CreateSession(
                        auth.UserId,
                        auth.TokenId,
                        auth.EffectivePinnedProjectId,
                        negotiatedVersion);

                    Response.Headers[SessionIdHeader] = session.SessionId;
                    Response.Headers[ProtocolVersionHeader] = negotiatedVersion;

                    var result = new JsonObject
                    {
                        ["protocolVersion"] = negotiatedVersion,
                        ["capabilities"] = new JsonObject
                        {
                            ["tools"] = new JsonObject
                            {
                                ["listChanged"] = false
                            }
                        },
                        ["serverInfo"] = new JsonObject
                        {
                            ["name"] = "urbanist-mcp",
                            ["title"] = "Urbanist Enterprise Architecture MCP Server",
                            ["version"] = "1.0.0"
                        },
                        ["instructions"] = BuildServerInstructions(auth)
                    };

                    return (BuildResultObject(idNode, result), null);
                }

                case "ping":
                    return (BuildResultObject(idNode, new JsonObject()), null);

                case "tools/list":
                {
                    var tools = _toolCatalog.BuildToolsListPayload(auth);
                    var result = new JsonObject
                    {
                        ["tools"] = tools
                    };
                    return (BuildResultObject(idNode, result), null);
                }

                case "tools/call":
                {
                    var toolName = GetNestedString(paramsElement, "name");
                    if (string.IsNullOrWhiteSpace(toolName))
                    {
                        return (BuildErrorObject(idNode, -32602, "Invalid params: 'name' ist erforderlich."), null);
                    }

                    JsonElement? toolArgs = null;
                    if (paramsElement.HasValue &&
                        paramsElement.Value.ValueKind == JsonValueKind.Object &&
                        paramsElement.Value.TryGetProperty("arguments", out var argsEl))
                    {
                        toolArgs = argsEl;
                    }

                    var outcome = await _toolCatalog.ExecuteToolAsync(auth, toolName, toolArgs, ct);
                    if (outcome.ToolNotFound)
                    {
                        return (BuildErrorObject(idNode, -32602, $"Unbekanntes Tool '{toolName}'."), null);
                    }

                    var callResult = new JsonObject
                    {
                        ["content"] = new JsonArray
                        {
                            new JsonObject
                            {
                                ["type"] = "text",
                                ["text"] = outcome.TextJson
                            }
                        },
                        ["isError"] = outcome.IsError
                    };

                    return (BuildResultObject(idNode, callResult), null);
                }

                case "resources/list":
                    return (BuildResultObject(idNode, new JsonObject { ["resources"] = new JsonArray() }), null);

                case "prompts/list":
                    return (BuildResultObject(idNode, new JsonObject { ["prompts"] = new JsonArray() }), null);

                default:
                    return (BuildErrorObject(idNode, -32601, $"Method not found: '{method}'."), null);
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogError(ex, "Unhandled MCP error while executing method {Method} for user {UserId}.", method, auth.UserId);
            return (BuildErrorObject(idNode, -32603, "Interner Serverfehler bei der Verarbeitung der MCP-Anfrage."), null);
        }
    }

    private IActionResult AuthFailureResult(McpAuthResult authResult)
    {
        if (authResult.StatusCode == StatusCodes.Status401Unauthorized)
        {
            Response.Headers["WWW-Authenticate"] = "Bearer realm=\"urbanist-mcp\"";
        }

        return StatusCode(authResult.StatusCode, new
        {
            message = authResult.ErrorMessage ?? "Authentifizierung fehlgeschlagen."
        });
    }

    private ContentResult JsonRpcErrorResponse(JsonNode? id, int code, string message)
    {
        var obj = BuildErrorObject(id, code, message);
        Response.StatusCode = StatusCodes.Status400BadRequest;
        return Content(obj.ToJsonString(JsonWriteOptions), "application/json", Encoding.UTF8);
    }

    private static JsonObject BuildResultObject(JsonNode? id, JsonNode result) => new()
    {
        ["jsonrpc"] = "2.0",
        ["id"] = id?.DeepClone(),
        ["result"] = result
    };

    private static JsonObject BuildErrorObject(JsonNode? id, int code, string message) => new()
    {
        ["jsonrpc"] = "2.0",
        ["id"] = id?.DeepClone(),
        ["error"] = new JsonObject
        {
            ["code"] = code,
            ["message"] = message
        }
    };

    private static string? GetNestedString(JsonElement? parent, string propertyName)
    {
        if (!parent.HasValue || parent.Value.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        return parent.Value.TryGetProperty(propertyName, out var val) && val.ValueKind == JsonValueKind.String
            ? val.GetString()
            : null;
    }

    private static string BuildServerInstructions(McpAuthContext auth)
    {
        var scopeText = string.Join(", ", Domain.McpScopes.CanonicalOrder.Where(auth.PatScopes.Contains));
        var scopeHint = auth.EffectivePinnedProjectId.HasValue
            ? $"Diese Verbindung ist fest auf Workspace {auth.EffectivePinnedProjectId.Value} gebunden (projectId ist optional)."
            : "Rufe zuerst 'list_workspaces' auf, um verfügbare Workspaces (inkl. projectId, Rolle und effektiver Scopes) zu ermitteln.";

        return $"Du bist mit dem Urbanist Enterprise Architecture Studio (ArchiMate 3.2, OMG UML 2.5.1, OMG BPMN 2.0.2) als {auth.UserDisplayName} verbunden (Token-Scopes: {scopeText}; effektiv gedeckelt durch Live-Team-RBAC). {scopeHint} Nutze 'get_metamodel_reference', um vor Schreiboperationen normative Element-, Beziehungs- und View-Typen zu prüfen. Alle Änderungen und Kommentare werden live per SignalR an geöffnete Studio-Clients synchronisiert.";
    }
}
