using System.Text.Json;
using System.Text.Json.Nodes;
using EaTool.Api.Contracts;
using EaTool.Api.Data;
using EaTool.Api.Domain;
using EaTool.Api.Services.Ai;
using EaTool.Api.Services.Analysis;
using EaTool.Api.Services.Dashboard;
using EaTool.Api.Services.Email;
using EaTool.Api.Services.Portfolio;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.AI;

namespace EaTool.Api.Services.Mcp;

public sealed record McpToolCallOutcome(
    bool ToolNotFound,
    bool IsError,
    string TextJson);

public sealed class McpToolCatalogService
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true
    };

    private sealed record CachedProjectToolSchema(
        string Name,
        string Description,
        string RequiredScope,
        bool RequiresCommentRole,
        bool RequiresEditRole,
        McpToolAnnotations Annotations,
        JsonElement BaseInputSchema);

    private static readonly Lazy<IReadOnlyList<CachedProjectToolSchema>> ProjectToolSchemas = new(() =>
    {
        var template = new AiModelChatTools(
            db: null!,
            diagramService: null!,
            notifier: null!,
            commentNotifications: null!,
            timeProvider: TimeProvider.System,
            projectId: Guid.Empty,
            userId: Guid.Empty,
            userRole: TeamRoles.Editor,
            allowMutations: true);

        return template.BuildMcpProjectTools(includeAllForSchema: true)
            .Select(t => new CachedProjectToolSchema(
                Name: t.Function.Name,
                Description: t.Function.Description,
                RequiredScope: t.RequiredScope,
                RequiresCommentRole: t.RequiresCommentRole,
                RequiresEditRole: t.RequiresEditRole,
                Annotations: t.Annotations,
                BaseInputSchema: t.Function.JsonSchema.Clone()))
            .ToList();
    });

    private readonly EaToolDbContext _db;
    private readonly TeamInvitationService _invitations;
    private readonly ProjectCreationService _projectCreation;
    private readonly ProjectAccessService _accessService;
    private readonly McpViewExportTokenManager _viewExportTokens;
    private readonly TenantDashboardService _dashboard;
    private readonly IConfiguration _configuration;
    private readonly ProjectToolDispatcher _dispatcher;

    public McpToolCatalogService(
        EaToolDbContext db,
        ProjectCreationService projectCreation,
        TeamInvitationService invitations,
        ProjectAccessService accessService,
        McpViewExportTokenManager viewExportTokens,
        TenantDashboardService dashboard,
        IConfiguration configuration,
        ProjectToolDispatcher dispatcher)
    {
        _db = db;
        _projectCreation = projectCreation;
        _invitations = invitations;
        _accessService = accessService;
        _viewExportTokens = viewExportTokens;
        _dashboard = dashboard;
        _configuration = configuration;
        _dispatcher = dispatcher;
    }

    private string PublicBaseUrl =>
        (_configuration["App:PublicBaseUrl"] ?? "http://localhost:8080").Trim().TrimEnd('/');

    public JsonArray BuildToolsListPayload(McpAuthContext auth)
    {
        var tools = new JsonArray();
        var isPinned = auth.EffectivePinnedProjectId.HasValue;

        // 1. Global read tools (readOnlyHint = true)
        if (auth.PatScopes.Contains(McpScopes.Read))
        {
            tools.Add(CreateToolJson(
                name: "list_workspaces",
                description: "Listet alle für den authentifizierten Benutzer zugänglichen Urbanist-Workspaces inkl. Team, aktueller RBAC-Rolle, effektiver MCP-Scopes sowie Element- und View-Anzahl.",
                annotations: new McpToolAnnotations("Workspaces auflisten", ReadOnlyHint: true, DestructiveHint: false, IdempotentHint: true, OpenWorldHint: false),
                inputSchema: new JsonObject
                {
                    ["type"] = "object",
                    ["properties"] = new JsonObject
                    {
                        ["query"] = new JsonObject
                        {
                            ["type"] = "string",
                            ["description"] = "Optionaler Suchbegriff zur Filterung nach Workspace- oder Teamname."
                        }
                    }
                }));

            tools.Add(CreateToolJson(
                name: "get_tenant_dashboard",
                description: "Liefert die Mandanten-Übersicht über alle lesbaren Workspaces: Portfolio (Handlungsempfehlungen, Kosten je Währung), Transformation (Synchronisationspunkte, Ablösungen, Ausnahmen), Risiken (Single Points of Failure, Support-Ende, Konsistenz-Check), Qualität sowie die wichtigsten Befunde mit Ziel im Studio. Mit einem auf einen Workspace beschränkten Token wird automatisch nur dieser Workspace ausgewertet.",
                annotations: new McpToolAnnotations("Mandanten-Übersicht abrufen", ReadOnlyHint: true, DestructiveHint: false, IdempotentHint: true, OpenWorldHint: false),
                inputSchema: new JsonObject
                {
                    ["type"] = "object",
                    ["properties"] = new JsonObject
                    {
                        ["scope"] = new JsonObject
                        {
                            ["type"] = "string",
                            ["enum"] = new JsonArray("tenant", "team", "mine"),
                            ["description"] = "Betrachtungsbereich: 'tenant' (alle lesbaren Workspaces, Standard), 'team' (eine Abteilung, teamId erforderlich) oder 'mine' (nur Elemente, für die du Owner bist)."
                        },
                        ["teamId"] = new JsonObject { ["type"] = "string", ["format"] = "uuid", ["description"] = "UUID der Abteilung bei scope 'team'." },
                        ["projectId"] = new JsonObject { ["type"] = "string", ["format"] = "uuid", ["description"] = "Optional: nur diesen Workspace auswerten." },
                        ["plateauId"] = new JsonObject { ["type"] = "string", ["format"] = "uuid", ["description"] = "Optional: Zielbild (Plateau) des gewählten Workspaces für den Zielstatus." }
                    }
                }));

            tools.Add(CreateToolJson(
                name: "get_metamodel_reference",
                description: "Liefert gültige ArchiMate 3.2-, OMG UML 2.5.1- und OMG BPMN 2.0.2-Elementtypen, Beziehungstypen, ViewTypes und die 25 ArchiMate-Beispiel-Viewpoints oder – bei Angabe von sourceElementType und targetElementType – exakt die normativ erlaubten Beziehungen zwischen diesen beiden Typen.",
                annotations: new McpToolAnnotations("Metamodell-Referenz abrufen", ReadOnlyHint: true, DestructiveHint: false, IdempotentHint: true, OpenWorldHint: false),
                inputSchema: new JsonObject
                {
                    ["type"] = "object",
                    ["properties"] = new JsonObject
                    {
                        ["notation"] = new JsonObject
                        {
                            ["type"] = "string",
                            ["description"] = "Optionale Filterung auf eine Notation: 'ArchiMate', 'UML' oder 'BPMN'."
                        },
                        ["sourceElementType"] = new JsonObject
                        {
                            ["type"] = "string",
                            ["description"] = "Optionaler Quell-Elementtyp oder Relationship zur Prüfung erlaubter Beziehungen (zusammen mit targetElementType)."
                        },
                        ["targetElementType"] = new JsonObject
                        {
                            ["type"] = "string",
                            ["description"] = "Optionaler Ziel-Elementtyp oder Relationship zur Prüfung erlaubter Beziehungen (zusammen mit sourceElementType)."
                        }
                    }
                }));
        }

        if (auth.CanInviteTeamMembers)
        {
            tools.Add(CreateToolJson(
                name: "invite_team_member",
                description: "Versendet eine Einladung per E-Mail in ein Team des aktuellen Mandanten. Eine erneute Einladung ersetzt die offene Einladung für dieselbe Adresse im Team.",
                annotations: new McpToolAnnotations("Teammitglied einladen", ReadOnlyHint: false, DestructiveHint: true, IdempotentHint: false, OpenWorldHint: true),
                inputSchema: new JsonObject
                {
                    ["type"] = "object",
                    ["properties"] = new JsonObject
                    {
                        ["teamId"] = new JsonObject { ["type"] = "string", ["format"] = "uuid" },
                        ["email"] = new JsonObject { ["type"] = "string", ["format"] = "email" },
                        ["role"] = new JsonObject { ["type"] = "string", ["enum"] = new JsonArray("Viewer", "Commenter", "Editor") },
                        ["expiresInDays"] = new JsonObject { ["type"] = "integer", ["minimum"] = 1, ["maximum"] = 30, ["default"] = 7 }
                    },
                    ["required"] = new JsonArray("teamId", "email", "role")
                }));
        }

        if (!isPinned && auth.CanListTool(McpScopes.Write, requiresCommentRole: false, requiresEditRole: true))
        {
            tools.Add(CreateToolJson(
                name: "create_project",
                description: "Legt einen leeren Workspace in einem Team an und liefert die Workspace-ID im Feld id zurück.",
                annotations: new McpToolAnnotations("Workspace anlegen", ReadOnlyHint: false, DestructiveHint: false, IdempotentHint: false, OpenWorldHint: false),
                inputSchema: new JsonObject
                {
                    ["type"] = "object",
                    ["properties"] = new JsonObject
                    {
                        ["name"] = new JsonObject { ["type"] = "string", ["minLength"] = 1, ["maxLength"] = 200 },
                        ["description"] = new JsonObject { ["type"] = "string" },
                        ["teamId"] = new JsonObject
                        {
                            ["type"] = "string", ["format"] = "uuid",
                            ["description"] = "UUID des Zielteams. Bei mehreren Teams mit der Rolle Bearbeiten erforderlich."
                        }
                    },
                    ["required"] = new JsonArray("name")
                }));
        }

        // 2. Project-scoped tools from AiModelChatTools filtered by PAT Scopes ∩ Live RBAC
        foreach (var schema in ProjectToolSchemas.Value)
        {
            if (!auth.CanListTool(schema.RequiredScope, schema.RequiresCommentRole, schema.RequiresEditRole))
            {
                continue;
            }

            var inputSchema = ProjectToolDispatcher.BuildProjectToolInputSchema(schema.BaseInputSchema, isPinned);
            tools.Add(CreateToolJson(schema.Name, schema.Description, schema.Annotations, inputSchema));
        }

        // 3. Browser-Agent View Export Link tool (readOnlyHint = true, Viewer+, read scope)
        if (auth.CanListTool(McpScopes.Read, requiresCommentRole: false, requiresEditRole: false))
        {
            var exportProps = new JsonObject
            {
                ["projectId"] = new JsonObject
                {
                    ["type"] = "string",
                    ["description"] = isPinned
                        ? "Optionale Workspace-UUID (standardmässig der fest gebundene Workspace dieses Tokens bzw. Endpunkts)."
                        : "UUID des Urbanist-Workspaces (ermittelbar über 'list_workspaces')."
                },
                ["viewIdOrName"] = new JsonObject
                {
                    ["type"] = "string",
                    ["description"] = "UUID, ShortCode oder Name der zu exportierenden View."
                },
                ["format"] = new JsonObject
                {
                    ["type"] = "string",
                    ["description"] = "Optionales Zielformat für selectedUrl: 'view' (Standard, öffnet die reine Export-Ansicht mit PNG-/PDF-Buttons), 'png' (startet sofort PNG-Download) oder 'pdf' (startet sofort PDF-Download)."
                },
                ["expiresInMinutes"] = new JsonObject
                {
                    ["type"] = "integer",
                    ["description"] = "Optionale Gültigkeit des temporären Export-Links in Minuten (1–10, Standard: 3)."
                }
            };

            var exportRequired = new JsonArray();
            if (!isPinned)
            {
                exportRequired.Add("projectId");
            }
            exportRequired.Add("viewIdOrName");

            tools.Add(CreateToolJson(
                name: "get_view_export_link",
                description: "Erzeugt einen kurzlebigen, strikt schreibgeschützten und passwortlosen Browser-Export-Link (Standard: 3 Min. gültig) für eine einzelne View (ohne Kommentare). Ein KI-Agent mit Browser kann diesen Link direkt öffnen, um 1:1-PNG- oder PDF-Exporte herunterzuladen oder einen Screenshot zu erstellen.",
                annotations: new McpToolAnnotations("Export-Link für View erzeugen", ReadOnlyHint: true, DestructiveHint: false, IdempotentHint: false, OpenWorldHint: false),
                inputSchema: new JsonObject
                {
                    ["type"] = "object",
                    ["properties"] = exportProps,
                    ["required"] = exportRequired
                }));
        }

        return tools;
    }

    public async Task<McpToolCallOutcome> ExecuteToolAsync(
        McpAuthContext auth,
        string toolName,
        JsonElement? arguments,
        CancellationToken ct)
    {
        if (toolName == "invite_team_member")
        {
            if (!auth.CanInviteTeamMembers)
                return ErrorOutcome("Team-Einladungen erfordern Mandantenverwaltung und einen workspaceübergreifenden Token mit Scope 'write'.");

            if (arguments is not { ValueKind: JsonValueKind.Object } args ||
                !args.TryGetProperty("teamId", out var team) || team.ValueKind != JsonValueKind.String || !team.TryGetGuid(out var teamId))
                return ErrorOutcome("Bitte gib die UUID des Zielteams an.");

            CreateInvitationRequest? request;
            try
            {
                request = args.Deserialize<CreateInvitationRequest>(JsonOptions);
            }
            catch (JsonException)
            {
                return ErrorOutcome("Ungültige Einladungsdaten.");
            }
            if (request is null || !System.Net.Mail.MailAddress.TryCreate(request.Email, out var address) ||
                address.Address != request.Email.Trim() || !TeamRoles.IsValid(request.Role) || request.ExpiresInDays is < 1 or > 30)
                return ErrorOutcome("Bitte gib eine gültige E-Mail-Adresse, eine Teamrolle und eine Gültigkeit von 1 bis 30 Tagen an.");

            var result = await _invitations.CreateAsync(auth.UserId, teamId, request, ct);
            if (result.Invitation is not null) return SuccessOutcome(result.Invitation);
            return ErrorOutcome(result.Status switch
            {
                404 => "Team nicht gefunden.",
                409 => "Die Person ist bereits Mitglied dieses Teams.",
                _ => "Einladung konnte nicht erstellt werden."
            });
        }

        if (toolName == "create_project")
        {
            if (auth.EffectivePinnedProjectId.HasValue || !auth.PatScopes.Contains(McpScopes.Write))
            {
                return ErrorOutcome("Workspaces können nur über /api/mcp mit einem workspaceübergreifenden Token mit Scope 'write' angelegt werden.");
            }

            CreateProjectRequest? request;
            try
            {
                request = arguments?.Deserialize<CreateProjectRequest>(JsonOptions);
            }
            catch (JsonException)
            {
                return ErrorOutcome("Ungültige Argumente. Name und Beschreibung müssen Text sein, teamId eine UUID.");
            }

            if (request is null)
            {
                return ErrorOutcome("Bitte gib einen Workspace-Namen an.");
            }

            var result = await _projectCreation.CreateAsync(auth.UserId, request, ct);
            return result.Project is not null ? SuccessOutcome(result.Project) : ErrorOutcome(result.Error!);
        }

        if (string.Equals(toolName, "list_workspaces", StringComparison.Ordinal))
        {
            if (!auth.PatScopes.Contains(McpScopes.Read))
            {
                return ErrorOutcome("Dein Personal Access Token besitzt nicht den erforderlichen Scope 'read'.");
            }

            var query = GetStringArg(arguments, "query");
            var result = await ExecuteListProjectsAsync(auth, query, ct);
            return SuccessOutcome(result);
        }

        if (string.Equals(toolName, "get_tenant_dashboard", StringComparison.Ordinal))
        {
            if (!auth.PatScopes.Contains(McpScopes.Read))
            {
                return ErrorOutcome("Dein Personal Access Token besitzt nicht den erforderlichen Scope 'read'.");
            }

            var rawProject = GetStringArg(arguments, "projectId");
            Guid? dashboardProjectId = null;
            if (!string.IsNullOrWhiteSpace(rawProject))
            {
                if (!Guid.TryParse(rawProject.Trim(), out var parsedProject))
                {
                    return ErrorOutcome($"Ungültige projectId '{rawProject}'.");
                }

                dashboardProjectId = parsedProject;
            }

            if (auth.EffectivePinnedProjectId.HasValue)
            {
                if (dashboardProjectId.HasValue && dashboardProjectId.Value != auth.EffectivePinnedProjectId.Value)
                {
                    return ErrorOutcome("Dieses Personal Access Token bzw. dieser MCP-Endpunkt ist auf einen anderen Workspace beschränkt.");
                }

                dashboardProjectId = auth.EffectivePinnedProjectId.Value;
            }

            Guid? ParseGuidArg(string name) =>
                Guid.TryParse(GetStringArg(arguments, name)?.Trim(), out var g) ? g : null;

            var filter = new DashboardFilterRequest(
                GetStringArg(arguments, "scope"),
                ParseGuidArg("teamId"),
                dashboardProjectId,
                ParseGuidArg("plateauId"));
            var dashboard = await _dashboard.GetAsync(auth.UserId, filter, refresh: false, ct);
            if (!dashboard.IsSuccess)
            {
                return ErrorOutcome(dashboard.Error ?? "Mandanten-Übersicht konnte nicht ermittelt werden.");
            }

            var value = TenantDashboardPayload.ForAgents(dashboard.Value!);
            return SuccessOutcome(value);
        }

        if (string.Equals(toolName, "get_metamodel_reference", StringComparison.Ordinal))
        {
            if (!auth.PatScopes.Contains(McpScopes.Read))
            {
                return ErrorOutcome("Dein Personal Access Token besitzt nicht den erforderlichen Scope 'read'.");
            }

            var notation = GetStringArg(arguments, "notation");
            var srcType = GetStringArg(arguments, "sourceElementType");
            var tgtType = GetStringArg(arguments, "targetElementType");
            var (payload, isError) = ExecuteMetamodelReference(notation, srcType, tgtType);
            return new McpToolCallOutcome(false, isError, JsonSerializer.Serialize(payload, JsonOptions));
        }

        if (string.Equals(toolName, "get_view_export_link", StringComparison.Ordinal))
        {
            return await ExecuteGetViewExportLinkAsync(auth, arguments, ct);
        }

        var descriptor = ProjectToolSchemas.Value.FirstOrDefault(s =>
            string.Equals(s.Name, toolName, StringComparison.Ordinal));

        if (descriptor is null)
        {
            return new McpToolCallOutcome(
                ToolNotFound: true,
                IsError: true,
                TextJson: JsonSerializer.Serialize(new { error = $"Unbekanntes Tool '{toolName}'." }, JsonOptions));
        }

        // Resolve target projectId (either from pinned context or explicit argument)
        var rawProjectId = GetStringArg(arguments, "projectId");
        Guid targetProjectId;

        if (auth.EffectivePinnedProjectId.HasValue)
        {
            if (!string.IsNullOrWhiteSpace(rawProjectId))
            {
                if (!Guid.TryParse(rawProjectId.Trim(), out var parsedArgProjectId))
                {
                    return ErrorOutcome($"Ungültige projectId '{rawProjectId}'.");
                }

                if (parsedArgProjectId != auth.EffectivePinnedProjectId.Value)
                {
                    return ErrorOutcome("Dieses Personal Access Token bzw. dieser MCP-Endpunkt ist auf einen anderen Workspace beschränkt.");
                }
            }

            targetProjectId = auth.EffectivePinnedProjectId.Value;
        }
        else
        {
            if (string.IsNullOrWhiteSpace(rawProjectId) || !Guid.TryParse(rawProjectId.Trim(), out targetProjectId))
            {
                return ErrorOutcome("Parameter 'projectId' (gültige Workspace-UUID) ist erforderlich. Rufe zuerst 'list_workspaces' auf.");
            }
        }

        // Live project RBAC check + two-stage cap (PAT scopes ∩ live project role); anti-probing: neutral
        // "Workspace nicht gefunden." for foreign teams.
        var (binding, bindError) = await _dispatcher.BindAsync(
            auth.UserId,
            targetProjectId,
            access =>
            {
                if (!auth.PatScopes.Contains(descriptor.RequiredScope))
                {
                    return ProjectToolCapabilities.Denied($"Dieses Personal Access Token besitzt nicht den erforderlichen Scope '{descriptor.RequiredScope}' für '{toolName}'.");
                }

                var effectiveScopes = McpScopes.IntersectWithRole(auth.PatScopes, access.Role);
                if (descriptor.RequiresCommentRole && !access.CanComment)
                {
                    return ProjectToolCapabilities.Denied($"Deine Rolle '{access.Role}' in diesem Workspace hat keinen Zugriff auf Kommentare.");
                }

                if (descriptor.RequiresEditRole && !access.CanEdit)
                {
                    return ProjectToolCapabilities.Denied($"Deine Rolle '{access.Role}' in diesem Workspace erlaubt keine Modelländerungen (RBAC-Deckelung).");
                }

                if (!effectiveScopes.Contains(descriptor.RequiredScope, StringComparer.Ordinal))
                {
                    return ProjectToolCapabilities.Denied($"Der Scope '{descriptor.RequiredScope}' ist durch deine aktuelle Workspace-Rolle '{access.Role}' gedeckelt.");
                }

                return new ProjectToolCapabilities(
                    AllowCommentMutations: access.CanComment && effectiveScopes.Contains(McpScopes.Comment, StringComparer.Ordinal),
                    AllowModelMutations: access.CanEdit && effectiveScopes.Contains(McpScopes.Write, StringComparer.Ordinal));
            },
            new ProjectToolBindOptions(ProjectPinned: auth.EffectivePinnedProjectId.HasValue, PublicBaseUrl: PublicBaseUrl),
            ct);

        if (binding is null)
        {
            return ErrorOutcome(bindError!);
        }

        var access = binding.Access;
        var toolsEngine = binding.Tools;

        var boundTool = toolsEngine.BuildMcpProjectTools(includeAllForSchema: false)
            .FirstOrDefault(t => string.Equals(t.Function.Name, toolName, StringComparison.Ordinal));

        if (boundTool is null)
        {
            return ErrorOutcome($"Tool '{toolName}' ist für deine aktuelle Rolle '{access.Role}' und Token-Scopes nicht freigegeben.");
        }

        var aiArgs = ProjectToolDispatcher.BuildFunctionArguments(arguments);

        try
        {
            var invocationResult = await boundTool.Function.InvokeAsync(aiArgs, ct);
            var lastCall = toolsEngine.ExecutedCalls.LastOrDefault();
            var isError = lastCall is { Success: false };

            string serialized;
            if (invocationResult is JsonElement je)
            {
                serialized = je.GetRawText();
            }
            else if (invocationResult is string s)
            {
                serialized = s;
            }
            else
            {
                serialized = JsonSerializer.Serialize(invocationResult ?? new { ok = true }, JsonOptions);
            }

            return new McpToolCallOutcome(false, isError, serialized);
        }
        catch (Exception ex) when (ex is ArgumentException or JsonException or FormatException)
        {
            return ErrorOutcome($"Ungültige Parameter für '{toolName}': {ex.Message}");
        }
    }

    private async Task<object> ExecuteListProjectsAsync(McpAuthContext auth, string? query, CancellationToken ct)
    {
        var items = await WorkspaceListing.LoadAsync(_db, auth.UserId, auth.EffectivePinnedProjectId, query, ct);

        return new
        {
            user = new
            {
                id = auth.UserId,
                displayName = auth.UserDisplayName,
                email = auth.UserEmail
            },
            pinnedProjectId = auth.EffectivePinnedProjectId,
            tokenScopes = McpScopes.CanonicalOrder.Where(auth.PatScopes.Contains).ToArray(),
            count = items.Count,
            projects = items.Select(x =>
            {
                var effScopes = McpScopes.IntersectWithRole(auth.PatScopes, x.Role);
                return new
                {
                    x.Id,
                    x.Name,
                    x.Description,
                    x.TeamId,
                    x.TeamName,
                    role = x.Role,
                    effectiveScopes = effScopes,
                    canReadComments = TeamRoles.CanComment(x.Role),
                    canCreateComments = TeamRoles.CanComment(x.Role) && effScopes.Contains(McpScopes.Comment, StringComparer.Ordinal),
                    canEditModel = TeamRoles.CanEdit(x.Role) && effScopes.Contains(McpScopes.Write, StringComparer.Ordinal),
                    x.ElementCount,
                    x.ViewCount,
                    x.DefaultViewId
                };
            })
        };
    }

    internal static (object Payload, bool IsError) ExecuteMetamodelReference(
        string? notation,
        string? sourceElementType,
        string? targetElementType)
    {
        if (!string.IsNullOrWhiteSpace(sourceElementType) || !string.IsNullOrWhiteSpace(targetElementType))
        {
            if (string.IsNullOrWhiteSpace(sourceElementType) || string.IsNullOrWhiteSpace(targetElementType))
            {
                return (new { error = "Für eine Beziehungsprüfung müssen sowohl sourceElementType als auch targetElementType angegeben werden." }, true);
            }

            var src = sourceElementType.Trim();
            var tgt = targetElementType.Trim();
            if (src != "Relationship" && !ElementTypes.IsValid(src))
            {
                return (new { error = $"Ungültiger sourceElementType '{src}'." }, true);
            }

            if (tgt != "Relationship" && !ElementTypes.IsValid(tgt))
            {
                return (new { error = $"Ungültiger targetElementType '{tgt}'." }, true);
            }

            var allowed = ArchiMateRelationshipEndpointRules.GetAllowedRelationships(
                src == "Relationship" ? RelationshipEndpointType.ForRelationship(true) : RelationshipEndpointType.ForElement(src),
                tgt == "Relationship" ? RelationshipEndpointType.ForRelationship(true) : RelationshipEndpointType.ForElement(tgt));
            return (new
            {
                sourceElementType = src,
                targetElementType = tgt,
                allowedRelationshipTypes = allowed,
                note = src == "Relationship" && tgt == "Relationship" ? "Zwischen zwei Beziehungen ist keine Beziehung zulässig." : null,
                count = allowed.Count
            }, false);
        }

        var normNotation = notation?.Trim();
        IEnumerable<string> elementTypes = ElementTypes.Allowed.OrderBy(x => x, StringComparer.Ordinal);
        IEnumerable<string> viewTypes = ViewTypes.Allowed.OrderBy(x => x, StringComparer.Ordinal);

        if (!string.IsNullOrWhiteSpace(normNotation))
        {
            if (string.Equals(normNotation, ModelNotations.ArchiMate, StringComparison.OrdinalIgnoreCase))
            {
                elementTypes = elementTypes.Where(e => e.StartsWith("ArchiMate_", StringComparison.Ordinal));
                viewTypes = viewTypes.Where(v => v.StartsWith("ArchiMate", StringComparison.Ordinal));
            }
            else if (string.Equals(normNotation, ModelNotations.Uml, StringComparison.OrdinalIgnoreCase))
            {
                elementTypes = elementTypes.Where(e => e.StartsWith("UML_", StringComparison.Ordinal));
                viewTypes = viewTypes.Where(v => v.StartsWith("Uml", StringComparison.Ordinal));
            }
            else if (string.Equals(normNotation, ModelNotations.Bpmn, StringComparison.OrdinalIgnoreCase))
            {
                elementTypes = elementTypes.Where(e => e.StartsWith("BPMN_", StringComparison.Ordinal));
                viewTypes = viewTypes.Where(v => v.StartsWith("Bpmn", StringComparison.Ordinal));
            }
        }

        return (new
        {
            relationshipEndpointRules = "Association verbindet ArchiMate-Elemente und Beziehungen in beiden Richtungen. Grouping, Location und Plateau können Beziehungen aggregieren und komponieren. Konnektoren und Verbindungen zwischen zwei Beziehungen sind ausgeschlossen.",
            relationshipConnectors = new
            {
                elementTypes = new[] { ElementTypes.ArchiMateAndJunction, ElementTypes.ArchiMateOrJunction },
                chainRelationshipTypes = ArchiMateJunctionRules.ChainRelationshipTypes.Order(),
                containmentSourceTypes = new[] { ElementTypes.ArchiMatePlateau, ElementTypes.ArchiMateGrouping, ElementTypes.ArchiMateLocation },
                rules = "Alle Kettenbeziehungen haben denselben Typ. Dieser Typ muss für jedes über den Konnektor verbundene Paar direkt erlaubt sein."
            },
            notations = ModelNotations.Allowed.OrderBy(x => x, StringComparer.Ordinal).ToArray(),
            elementTypes = elementTypes.ToArray(),
            relationshipTypes = RelationshipTypes.Allowed.OrderBy(x => x, StringComparer.Ordinal).ToArray(),
            viewTypes = viewTypes.ToArray(),
            exampleViewpoints = string.IsNullOrWhiteSpace(normNotation) ||
                string.Equals(normNotation, ModelNotations.ArchiMate, StringComparison.OrdinalIgnoreCase)
                ? ArchiMateExampleViewpoints.All.Select(v => new { v.Id, v.Name, v.Section }).ToArray() : null,
            accessTypes = AccessTypes.Allowed.OrderBy(x => x, StringComparer.Ordinal).ToArray(),
            crudFlags = "Teilmenge der Buchstaben C, R, U, D (nur bei Access-Beziehungen), z. B. CRU; ohne Angabe wird sie aus dem AccessType abgeleitet",
            dataGovernanceElementTypes = DataGovernanceElementTypes.Allowed.OrderBy(x => x, StringComparer.Ordinal).ToArray(),
            dataGranularities = DataGranularities.Allowed.OrderBy(x => x, StringComparer.Ordinal).ToArray(),
            dataClassifications = DataClassifications.Allowed.OrderBy(x => x, StringComparer.Ordinal).ToArray(),
            dataLegalBases = DataLegalBases.Allowed.OrderBy(x => x, StringComparer.Ordinal).ToArray(),
            dataResidencies = DataResidencies.Allowed.OrderBy(x => x, StringComparer.Ordinal).ToArray(),
            dataProtectionLevels = ProtectionLevels.Allowed.OrderBy(x => x, StringComparer.Ordinal).ToArray(),
            bpmnEventDefinitions = BpmnEventDefinitions.Allowed.OrderBy(x => x, StringComparer.Ordinal).ToArray(),
            bpmnLoopCharacteristics = BpmnLoopCharacteristics.Allowed.OrderBy(x => x, StringComparer.Ordinal).ToArray(),
            commentTargetTypes = CommentTargetTypes.Allowed.OrderBy(x => x, StringComparer.Ordinal).ToArray(),
            technologyElementTypes = TechnologyElementTypes.Allowed.OrderBy(x => x, StringComparer.Ordinal).ToArray(),
            technologyStandardStatuses = TechnologyStandardStatuses.Allowed.OrderBy(x => x, StringComparer.Ordinal).ToArray(),
            portfolioTargetStatuses = PortfolioTargetStatuses.Allowed.OrderBy(x => x, StringComparer.Ordinal).ToArray(),
            exceptionLinkElementTypes = ExceptionLinkElementTypes.Allowed.OrderBy(x => x, StringComparer.Ordinal).ToArray(),
            portfolioCriticalities = PortfolioCriticalities.Allowed.OrderBy(x => x, StringComparer.Ordinal).ToArray(),
            portfolioLifecycleStatuses = PortfolioLifecycleStatuses.Allowed.OrderBy(x => x, StringComparer.Ordinal).ToArray()
        }, false);
    }

    private static JsonObject CreateToolJson(
        string name,
        string description,
        McpToolAnnotations annotations,
        JsonObject inputSchema)
    {
        return new JsonObject
        {
            ["name"] = name,
            ["title"] = annotations.Title,
            ["description"] = description,
            ["inputSchema"] = inputSchema,
            ["annotations"] = new JsonObject
            {
                ["title"] = annotations.Title,
                ["readOnlyHint"] = annotations.ReadOnlyHint,
                ["destructiveHint"] = annotations.DestructiveHint,
                ["idempotentHint"] = annotations.IdempotentHint,
                ["openWorldHint"] = annotations.OpenWorldHint
            }
        };
    }

    private static string? GetStringArg(JsonElement? arguments, string name)
    {
        if (!arguments.HasValue || arguments.Value.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        foreach (var prop in arguments.Value.EnumerateObject())
        {
            if (string.Equals(prop.Name, name, StringComparison.OrdinalIgnoreCase))
            {
                return prop.Value.ValueKind == JsonValueKind.String ? prop.Value.GetString() : null;
            }
        }

        return null;
    }

    private async Task<McpToolCallOutcome> ExecuteGetViewExportLinkAsync(
        McpAuthContext auth,
        JsonElement? arguments,
        CancellationToken ct)
    {
        if (!auth.PatScopes.Contains(McpScopes.Read))
        {
            return ErrorOutcome("Dieses Personal Access Token besitzt nicht den erforderlichen Scope 'read' für 'get_view_export_link'.");
        }

        var rawProjectId = GetStringArg(arguments, "projectId");
        Guid targetProjectId;
        if (auth.EffectivePinnedProjectId.HasValue)
        {
            if (!string.IsNullOrWhiteSpace(rawProjectId))
            {
                if (!Guid.TryParse(rawProjectId.Trim(), out var parsedArgProjectId))
                {
                    return ErrorOutcome($"Ungültige projectId '{rawProjectId}'.");
                }
                if (parsedArgProjectId != auth.EffectivePinnedProjectId.Value)
                {
                    return ErrorOutcome("Dieses Personal Access Token bzw. dieser MCP-Endpunkt ist auf einen anderen Workspace beschränkt.");
                }
            }
            targetProjectId = auth.EffectivePinnedProjectId.Value;
        }
        else if (string.IsNullOrWhiteSpace(rawProjectId) || !Guid.TryParse(rawProjectId.Trim(), out targetProjectId))
        {
            return ErrorOutcome("Parameter 'projectId' (gültige Workspace-UUID) ist erforderlich. Rufe zuerst 'list_workspaces' auf.");
        }

        var access = await _accessService.GetProjectAccessAsync(auth.UserId, targetProjectId, ct);
        if (!access.HasAccess)
        {
            return ErrorOutcome("Workspace nicht gefunden.");
        }

        var viewIdOrName = GetStringArg(arguments, "viewIdOrName")?.Trim();
        if (string.IsNullOrWhiteSpace(viewIdOrName))
        {
            return ErrorOutcome("Parameter 'viewIdOrName' (UUID, ShortCode oder View-Name) ist erforderlich.");
        }

        var allViews = await _db.DiagramViews
            .AsNoTracking()
            .Where(v => v.ProjectId == targetProjectId)
            .Select(v => new { v.Id, v.Name, v.ViewType, v.ShortCode })
            .ToListAsync(ct);

        var matchedView = Guid.TryParse(viewIdOrName, out var parsedViewId)
            ? allViews.FirstOrDefault(v => v.Id == parsedViewId)
            : allViews.FirstOrDefault(v => string.Equals(v.ShortCode, viewIdOrName, StringComparison.OrdinalIgnoreCase))
              ?? allViews.FirstOrDefault(v => string.Equals(v.Name, viewIdOrName, StringComparison.OrdinalIgnoreCase))
              ?? allViews.FirstOrDefault(v => v.Name.Contains(viewIdOrName, StringComparison.OrdinalIgnoreCase));

        if (matchedView is null)
        {
            return ErrorOutcome($"View '{viewIdOrName}' wurde im Workspace nicht gefunden.");
        }

        var expiresMinutes = GetIntArg(arguments, "expiresInMinutes") ?? 3;
        var clampedMinutes = Math.Clamp(expiresMinutes, 1, 10);
        var grant = _viewExportTokens.IssueGrant(
            viewId: matchedView.Id,
            projectId: targetProjectId,
            userId: auth.UserId,
            personalAccessTokenId: auth.TokenId,
            ttl: TimeSpan.FromMinutes(clampedMinutes));

        var baseUrl = PublicBaseUrl;
        var studioUrl = $"{baseUrl}/v/{Uri.EscapeDataString(matchedView.ShortCode.Trim().ToLowerInvariant())}";
        var encodedToken = Uri.EscapeDataString(grant.Token);
        var exportUrl = $"{baseUrl}/export/view#token={encodedToken}";
        var pngExportUrl = $"{baseUrl}/export/view?autoExport=png#token={encodedToken}";
        var pdfExportUrl = $"{baseUrl}/export/view?autoExport=pdf#token={encodedToken}";

        var format = (GetStringArg(arguments, "format") ?? "view").Trim().ToLowerInvariant();
        var selectedUrl = format switch
        {
            "png" => pngExportUrl,
            "pdf" => pdfExportUrl,
            _ => exportUrl
        };

        return SuccessOutcome(new
        {
            viewId = matchedView.Id,
            viewName = matchedView.Name,
            viewType = matchedView.ViewType,
            shortCode = matchedView.ShortCode,
            studioUrl,
            exportUrl,
            pngExportUrl,
            pdfExportUrl,
            selectedFormat = format is "png" or "pdf" ? format : "view",
            selectedUrl,
            expiresAtUtc = grant.ExpiresAtUtc,
            instructions = "Öffne 'exportUrl' (oder 'pngExportUrl' / 'pdfExportUrl' für direkten Auto-Download) in einem Browser ohne Anmeldung. Die Ansicht ist strikt schreibgeschützt, enthält keine Kommentare und bietet 1:1 PNG- und PDF-Download-Buttons."
        });
    }

    private static int? GetIntArg(JsonElement? arguments, string name)
    {
        if (!arguments.HasValue || arguments.Value.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        foreach (var prop in arguments.Value.EnumerateObject())
        {
            if (string.Equals(prop.Name, name, StringComparison.OrdinalIgnoreCase))
            {
                if (prop.Value.ValueKind == JsonValueKind.Number && prop.Value.TryGetInt32(out var val))
                {
                    return val;
                }
                if (prop.Value.ValueKind == JsonValueKind.String && int.TryParse(prop.Value.GetString(), out var parsed))
                {
                    return parsed;
                }
            }
        }

        return null;
    }

    private static McpToolCallOutcome SuccessOutcome(object payload) =>
        new(false, false, JsonSerializer.Serialize(payload, JsonOptions));

    private static McpToolCallOutcome ErrorOutcome(string message) =>
        new(false, true, JsonSerializer.Serialize(new { error = message }, JsonOptions));
}
