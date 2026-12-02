using System.ComponentModel;
using System.Text.Json;
using EaTool.Api.Contracts;
using EaTool.Api.Data;
using EaTool.Api.Domain;
using EaTool.Api.Services.Dashboard;
using EaTool.Api.Services.Governance;
using EaTool.Api.Services.Mcp;
using Microsoft.Extensions.AI;

namespace EaTool.Api.Services.Ai;

/// <summary>An <see cref="AIFunction"/> with an externally supplied schema and invocation (adds <c>projectId</c> to a workspace tool).</summary>
public sealed class ProjectScopedAIFunction : AIFunction
{
    private readonly AIFunction _inner;
    private readonly JsonElement _schema;
    private readonly Func<AIFunctionArguments, CancellationToken, ValueTask<object?>> _invoke;

    public ProjectScopedAIFunction(
        AIFunction inner,
        JsonElement schema,
        Func<AIFunctionArguments, CancellationToken, ValueTask<object?>> invoke)
    {
        _inner = inner;
        _schema = schema;
        _invoke = invoke;
    }

    public override string Name => _inner.Name;
    public override string Description => _inner.Description;
    public override JsonElement JsonSchema => _schema;

    protected override ValueTask<object?> InvokeCoreAsync(AIFunctionArguments arguments, CancellationToken cancellationToken) =>
        _invoke(arguments, cancellationToken);
}

public sealed record TenantEntityCardInput(
    [property: Description("UUID des Workspaces, in dem die Entität liegt.")] string ProjectId,
    [property: Description("UUID des Elements bzw. der View.")] string EntityId,
    [property: Description("'Element' (Standard) oder 'View'.")] string? EntityKind = null,
    [property: Description("Kurze Begründung (ein Satz), warum diese Entität relevant ist.")] string? Reason = null);

/// <summary>
/// Tool host of the tenant chat on the home page: tenant-wide tools plus every workspace tool with a mandatory
/// <c>projectId</c>, executed through the <see cref="ProjectToolDispatcher"/> with live per-workspace RBAC.
/// </summary>
public sealed class TenantChatToolHost : IChatToolHost
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true
    };

    /// <summary>Diagram drafts need the studio canvas; the home page has none.</summary>
    private static readonly HashSet<string> ExcludedTools = new(StringComparer.Ordinal)
    {
        "propose_new_diagram_view",
        "propose_extend_diagram_view",
        "show_entity_cards"
    };

    private enum ToolLevel { Read = 0, CommentRead = 1, CommentWrite = 2, ModelWrite = 3 }

    private sealed record ScopedToolTemplate(AIFunction Function, ToolLevel Level);

    private static readonly Lazy<IReadOnlyList<ScopedToolTemplate>> ScopedTemplates = new(() =>
    {
        IReadOnlyList<AIFunction> Build(string role, bool allowMutations) =>
            new AiModelChatTools(
                db: null!, diagramService: null!, notifier: null!, commentNotifications: null!,
                timeProvider: TimeProvider.System, projectId: Guid.Empty, userId: Guid.Empty,
                userRole: role, allowMutations: allowMutations).BuildAllowedFunctions();

        var read = Build(TeamRoles.Viewer, false).Select(f => f.Name).ToHashSet(StringComparer.Ordinal);
        var commentRead = Build(TeamRoles.Commenter, false).Select(f => f.Name).ToHashSet(StringComparer.Ordinal);
        var commentWrite = Build(TeamRoles.Commenter, true).Select(f => f.Name).ToHashSet(StringComparer.Ordinal);

        return Build(TeamRoles.Editor, true)
            .Where(f => !ExcludedTools.Contains(f.Name))
            .Select(f => new ScopedToolTemplate(
                f,
                read.Contains(f.Name) ? ToolLevel.Read
                : commentRead.Contains(f.Name) ? ToolLevel.CommentRead
                : commentWrite.Contains(f.Name) ? ToolLevel.CommentWrite
                : ToolLevel.ModelWrite))
            .ToList();
    });

    private readonly EaToolDbContext _db;
    private readonly ProjectToolDispatcher _dispatcher;
    private readonly TenantDashboardService _dashboard;
    private readonly EntityQualityService _quality;
    private readonly Guid _userId;
    private readonly bool _allowMutations;
    private readonly Action<AiChatToolCallDto>? _onToolExecuted;
    private readonly ProjectToolBindOptions _bindOptions;
    private readonly List<AiChatToolCallDto> _executedCalls = new();
    private readonly List<AiChatCardRefDto> _cards = new();

    public TenantChatToolHost(
        EaToolDbContext db,
        ProjectToolDispatcher dispatcher,
        TenantDashboardService dashboard,
        EntityQualityService quality,
        Guid userId,
        bool allowMutations,
        string? provider = null,
        string? modelId = null,
        string? reasoningEffort = null,
        Action<AiChatToolCallDto>? onToolExecuted = null)
    {
        _db = db;
        _dispatcher = dispatcher;
        _dashboard = dashboard;
        _quality = quality;
        _userId = userId;
        _allowMutations = allowMutations;
        _onToolExecuted = onToolExecuted;
        _bindOptions = new ProjectToolBindOptions(
            Provider: provider,
            ModelId: modelId,
            ReasoningEffort: reasoningEffort,
            // Workspace tool engines record their own calls (with projectId); forward them to this host.
            OnToolExecuted: Record,
            OnCardPresented: card => _cards.Add(card));
    }

    public IReadOnlyList<AiChatToolCallDto> ExecutedCalls => _executedCalls;
    public IReadOnlyList<AiChatCardRefDto> PresentedCards => _cards;
    public AiDiagramDraftResponse? GeneratedDiagramDraft => null;
    public string? GeneratedDiagramPrompt => null;

    private void Record(AiChatToolCallDto call)
    {
        _executedCalls.Add(call);
        _onToolExecuted?.Invoke(call);
    }

    private object Fail(string tool, string kind, string message, Guid? projectId = null)
    {
        Record(new AiChatToolCallDto(tool, kind, message, false, Error: message, ProjectId: projectId));
        return new { error = message };
    }

    public IReadOnlyList<AIFunction> BuildFunctions()
    {
        var list = new List<AIFunction>
        {
            AiModelChatTools.CreateTool(
                ListWorkspacesAsync,
                "list_workspaces",
                "Listet alle für dich lesbaren Workspaces des Mandanten inkl. Team, deiner Rolle (Bearbeiten/Kommentieren/Lesen) sowie Element- und View-Anzahl. Rufe es auf, um die projectId eines Workspaces zu ermitteln."),
            AiModelChatTools.CreateTool(
                GetTenantDashboardAsync,
                "get_tenant_dashboard",
                "Liefert die Mandanten-Übersicht über alle lesbaren Workspaces: Portfolio (Handlungsempfehlungen, Kosten je Währung), Transformation (Synchronisationspunkte, Ablösungen, Ausnahmen), Risiken (Single Points of Failure, Support-Ende, Konsistenz-Check), Qualität sowie die wichtigsten Befunde. Beginne bei Übersichtsfragen hiermit."),
            AiModelChatTools.CreateTool(
                GetMyOwnedEntitiesAsync,
                "get_my_owned_entities",
                "Liefert alle Elemente und Views, für die du Owner bist, über alle lesbaren Workspaces inkl. Qualitätsscore, Ampel und konkreten Mängeln (am schlechtesten zuerst)."),
            AiModelChatTools.CreateTool(
                GetMetamodelReferenceAsync,
                "get_metamodel_reference",
                "Liefert die normativen Element-, Beziehungs- und View-Typen (ArchiMate, UML, BPMN) bzw. prüft, ob eine Beziehung zwischen zwei Elementtypen erlaubt ist."),
            AiModelChatTools.CreateTool(
                ShowEntityCardsAsync,
                "show_entity_cards",
                "Zeigt konkrete Elemente oder Views als Karten mit Live-Daten (Qualität, Owner, Review) und Aktionen unter der Antwort an (höchstens 12, jeweils mit projectId). Nutze es, sobald du konkrete Entitäten empfiehlst. Die Karte zeigt Zahlen selbst, wiederhole sie nicht im Text.")
        };

        foreach (var template in ScopedTemplates.Value)
        {
            if (template.Level >= ToolLevel.CommentWrite && !_allowMutations)
            {
                continue;
            }

            var schema = ProjectToolDispatcher.BuildProjectToolInputSchema(template.Function.JsonSchema, isPinned: false);
            var schemaElement = JsonSerializer.SerializeToElement(schema);
            var name = template.Function.Name;
            var level = template.Level;
            list.Add(new ProjectScopedAIFunction(
                template.Function,
                schemaElement,
                (args, ct) => InvokeScopedAsync(name, level, args, ct)));
        }

        return list;
    }

    // ------------------------------------------------------------------ workspace tools

    private async ValueTask<object?> InvokeScopedAsync(
        string toolName,
        ToolLevel level,
        AIFunctionArguments arguments,
        CancellationToken ct)
    {
        if (!TryGetProjectId(arguments, out var projectId))
        {
            // Short message for the tool chip; the model additionally gets the readable workspaces so one retry suffices.
            const string message = "Parameter 'projectId' (gültige Workspace-UUID) ist erforderlich.";
            Record(new AiChatToolCallDto(toolName, level == ToolLevel.Read ? "read" : "edit", message, false, Error: message));
            var workspaces = await WorkspaceListing.LoadAsync(_db, _userId, null, null, ct, includeShared: true);
            return new
            {
                error = message + " Wähle eine der folgenden Workspaces und wiederhole den Aufruf mit deren projectId.",
                workspaces = workspaces.Take(40).Select(w => new { projectId = w.Id, w.Name, role = TeamRoles.Label(w.Role) })
            };
        }

        var (binding, error) = await _dispatcher.BindAsync(
            _userId,
            projectId,
            access =>
            {
                if (level == ToolLevel.ModelWrite && !access.CanEdit)
                {
                    return ProjectToolCapabilities.Denied($"Deine Rolle '{TeamRoles.Label(access.Role)}' in diesem Workspace erlaubt keine Modelländerungen.");
                }

                if (level is ToolLevel.CommentRead or ToolLevel.CommentWrite && !access.CanComment)
                {
                    return ProjectToolCapabilities.Denied($"Deine Rolle '{TeamRoles.Label(access.Role)}' in diesem Workspace hat keinen Zugriff auf Kommentare.");
                }

                return new ProjectToolCapabilities(
                    AllowCommentMutations: _allowMutations && access.CanComment,
                    AllowModelMutations: _allowMutations && access.CanEdit);
            },
            _bindOptions,
            ct);

        if (binding is null)
        {
            return Fail(toolName, level == ToolLevel.Read ? "read" : "edit", error!, projectId);
        }

        var function = binding.Tools.BuildAllowedFunctions()
            .FirstOrDefault(f => string.Equals(f.Name, toolName, StringComparison.Ordinal));
        if (function is null)
        {
            return Fail(
                toolName,
                level == ToolLevel.Read ? "read" : "edit",
                $"Tool '{toolName}' ist in diesem Workspace für deine Rolle '{TeamRoles.Label(binding.Access.Role)}' nicht verfügbar.",
                projectId);
        }

        var scopedArgs = new AIFunctionArguments();
        foreach (var (key, value) in arguments)
        {
            if (!string.Equals(key, "projectId", StringComparison.OrdinalIgnoreCase))
            {
                scopedArgs[key] = value;
            }
        }

        return await function.InvokeAsync(scopedArgs, ct);
    }

    private static bool TryGetProjectId(AIFunctionArguments arguments, out Guid projectId)
    {
        projectId = Guid.Empty;
        foreach (var (key, value) in arguments)
        {
            if (!string.Equals(key, "projectId", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var raw = value switch
            {
                JsonElement { ValueKind: JsonValueKind.String } je => je.GetString(),
                string s => s,
                Guid g => g.ToString(),
                _ => null
            };
            return Guid.TryParse(raw?.Trim(), out projectId);
        }

        return false;
    }

    // ------------------------------------------------------------------ tenant tools

    private async Task<object> ListWorkspacesAsync(
        [Description("Optionaler Suchbegriff zur Filterung nach Workspace- oder Teamname.")] string? query = null,
        CancellationToken ct = default)
    {
        var items = await WorkspaceListing.LoadAsync(_db, _userId, null, query, ct, includeShared: true);
        Record(new AiChatToolCallDto("list_workspaces", "read", $"Workspaces geladen ({items.Count})", true));
        return new
        {
            count = items.Count,
            workspaces = items.Select(x => new
            {
                projectId = x.Id,
                x.Name,
                x.Description,
                x.TeamId,
                x.TeamName,
                role = TeamRoles.Label(x.Role),
                canEdit = TeamRoles.CanEdit(x.Role),
                canComment = TeamRoles.CanComment(x.Role),
                x.ElementCount,
                x.ViewCount,
                x.DefaultViewId
            })
        };
    }

    private async Task<object> GetTenantDashboardAsync(
        [Description("Optional: 'tenant' (Standard), 'team' oder 'mine'.")] string? scope = null,
        [Description("Optional: UUID eines Teams (bei scope 'team').")] string? teamId = null,
        [Description("Optional: UUID eines Workspaces, auf den die Übersicht beschränkt wird.")] string? projectId = null,
        [Description("Optional: UUID eines Zielbild-Plateaus.")] string? plateauId = null,
        CancellationToken ct = default)
    {
        static Guid? ParseGuid(string? raw) => Guid.TryParse(raw?.Trim(), out var g) ? g : null;

        var filter = new DashboardFilterRequest(scope, ParseGuid(teamId), ParseGuid(projectId), ParseGuid(plateauId));
        var result = await _dashboard.GetAsync(_userId, filter, refresh: false, ct);
        if (!result.IsSuccess)
        {
            return Fail("get_tenant_dashboard", "read", result.Error ?? "Mandanten-Übersicht konnte nicht ermittelt werden.");
        }

        Record(new AiChatToolCallDto("get_tenant_dashboard", "read", "Mandanten-Übersicht geladen", true));
        return TenantDashboardPayload.ForAgents(result.Value!);
    }

    private async Task<object> GetMyOwnedEntitiesAsync(
        [Description("Maximale Anzahl gelieferter Entitäten (Standard 40, maximal 150).")] int limit = 40,
        CancellationToken ct = default)
    {
        var owned = await _quality.GetMyOwnedEntitiesAsync(_userId, ct);
        var page = owned.Items.Take(Math.Clamp(limit <= 0 ? 40 : limit, 1, 150)).ToList();
        Record(new AiChatToolCallDto("get_my_owned_entities", "read", $"Meine Entitäten: {owned.Items.Count} (Ø {owned.AverageQuality} %)", true));
        return new
        {
            total = owned.Items.Count,
            CriticalCount = owned.CriticalCount,
            OpenIssueCount = owned.OpenIssueCount,
            AverageQuality = owned.AverageQuality,
            returned = page.Count,
            entities = page.Select(i => new
            {
                projectId = i.ProjectId,
                projectName = i.ProjectName,
                i.EntityKind,
                i.EntityId,
                i.Title,
                i.TypeKey,
                i.Category,
                i.PackagePath,
                i.QualityScore,
                i.QualityLevel,
                issues = i.Issues.Select(x => new { x.Code, x.Severity, x.Message }),
                i.LastReviewedAt,
                i.ViewStatus,
                i.CanEdit
            })
        };
    }

    private Task<object> GetMetamodelReferenceAsync(
        [Description("Optional: 'ArchiMate', 'UML' oder 'BPMN'.")] string? notation = null,
        [Description("Optional: Quell-Elementtyp für die Beziehungsprüfung.")] string? sourceElementType = null,
        [Description("Optional: Ziel-Elementtyp für die Beziehungsprüfung.")] string? targetElementType = null,
        CancellationToken ct = default)
    {
        var (payload, isError) = McpToolCatalogService.ExecuteMetamodelReference(notation, sourceElementType, targetElementType);
        Record(new AiChatToolCallDto(
            "get_metamodel_reference", "read",
            isError ? "Metamodell-Referenz: Eingabe ungültig" : "Metamodell-Referenz geladen",
            !isError, Error: isError ? "Ungültige Eingabe" : null));
        return Task.FromResult(payload);
    }

    private async Task<object> ShowEntityCardsAsync(
        [Description("Die darzustellenden Entitäten (höchstens 12), jeweils mit projectId.")] IReadOnlyList<TenantEntityCardInput>? items,
        CancellationToken ct = default)
    {
        if (items is null || items.Count == 0)
        {
            return Fail("show_entity_cards", "read", "items darf nicht leer sein.");
        }

        var rejected = new List<string>();
        var shown = 0;
        foreach (var group in items.GroupBy(i => i.ProjectId?.Trim() ?? string.Empty, StringComparer.OrdinalIgnoreCase))
        {
            if (!Guid.TryParse(group.Key, out var projectId))
            {
                rejected.AddRange(group.Select(i => $"{i.EntityId}: Ungültige projectId."));
                continue;
            }

            var (binding, error) = await _dispatcher.BindAsync(
                _userId, projectId, _ => new ProjectToolCapabilities(false, false), _bindOptions, ct);
            if (binding is null)
            {
                Fail("show_entity_cards", "read", error!, projectId);
                rejected.AddRange(group.Select(i => $"{i.EntityId}: {error}"));
                continue;
            }

            var before = _cards.Count;
            var room = AiModelChatTools.MaxEntityCards - before;
            var batch = group.Take(Math.Max(0, room))
                .Select(i => new EntityCardInput(i.EntityId, i.EntityKind, i.Reason))
                .ToList();
            if (batch.Count == 0)
            {
                rejected.AddRange(group.Select(i => $"{i.EntityId}: Maximal {AiModelChatTools.MaxEntityCards} Karten pro Antwort."));
                continue;
            }

            // The workspace engine validates existence and records the call; cards flow in through OnCardPresented.
            await binding.Tools.ShowEntityCardsAsync(batch, ct);
            shown += _cards.Count - before;
        }

        if (rejected.Count > 0)
        {
            return new { shown, rejected };
        }

        return new { shown };
    }
}
