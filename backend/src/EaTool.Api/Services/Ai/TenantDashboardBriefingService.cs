using System.Text.Json;
using EaTool.Api.Contracts;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Options;

namespace EaTool.Api.Services.Ai;

/// <summary>Thrown when no AI model is configured; the controller maps it to <c>503</c>.</summary>
public sealed class AiNotConfiguredException : Exception
{
    public AiNotConfiguredException(string message, Exception? inner = null) : base(message, inner)
    {
    }
}

/// <summary>
/// Writes a short management briefing for the tenant overview. One plain model call without tool calling: the model only
/// sees the already aggregated, permission-filtered numbers and top findings of the person asking.
/// </summary>
public sealed class TenantDashboardBriefingService
{
    private const int MaxFindingsInContext = 15;
    private const int MaxWorkspacesInContext = 10;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = false
    };

    internal static string BuildSystemPrompt(string? audience) =>
        "Du bist Architekturberatung für ein Enterprise-Architecture-Team und schreibst einen Lagebericht zur Architekturlage. " +
        "Du bekommst die Kennzahlen der Mandanten-Übersicht als JSON. Beschreibe die Lage in genau drei Stichpunkten auf Deutsch, " +
        "per du und in Schweizer Rechtschreibung (immer „ss“, nie das Eszett). Jeder Stichpunkt nennt die betroffenen Workspaces mit Namen, " +
        "eine konkrete Zahl aus den Daten und was als Nächstes zu tun ist. " +
        "Verwende die Begriffe Workspace, Applikation, Synchronisationspunkt, Abnahmekriterium, Owner, Befund, Pflegehoheit und Mandant. " +
        "Kosten nennst du immer mit ihrer Währung und rechnest sie nie um. Erfinde nichts, was nicht im JSON steht. " +
        "Antworte ausschliesslich mit einer Markdown-Liste (drei Zeilen mit „- “), ohne Einleitung und ohne Schluss.\n\n" +
        AiAudiencePrompt.BuildSection(audience) + "\n" +
        "Das Format (genau drei Stichpunkte) hat Vorrang vor allen Hinweisen zur Zielgruppe.";

    private readonly IAiChatClientProvider _clients;
    private readonly AiOptions _options;
    private readonly TimeProvider _time;

    public TenantDashboardBriefingService(
        IAiChatClientProvider clients,
        IOptions<AiOptions> options,
        TimeProvider time)
    {
        _clients = clients;
        _options = options.Value;
        _time = time;
    }

    public async Task<DashboardBriefingDto> GenerateAsync(TenantDashboardDto dashboard, string? audience = null, CancellationToken ct = default)
    {
        ResolvedAiClient resolved;
        try
        {
            resolved = await _clients.ResolveClientAsync(null, null, ct);
        }
        catch (InvalidOperationException ex)
        {
            throw new AiNotConfiguredException(ex.Message, ex);
        }

        var messages = new List<ChatMessage>
        {
            new(ChatRole.System, BuildSystemPrompt(audience)),
            new(ChatRole.User, BuildContextJson(dashboard))
        };
        // Do not cap MaxOutputTokens low, because thinking/reasoning models share this budget with thought tokens.
        var response = await resolved.Client.GetResponseAsync(
            messages,
            new ChatOptions { MaxOutputTokens = _options.MaxOutputTokens },
            ct);
        var markdown = response.Text?.Trim();
        if (string.IsNullOrWhiteSpace(markdown))
        {
            throw new InvalidOperationException("Das KI-Modell hat keinen Lagebericht geliefert.");
        }

        return new DashboardBriefingDto(markdown, _time.GetUtcNow().UtcDateTime, resolved.DisplayName);
    }

    /// <summary>Compact JSON context: KPIs, worst workspaces and the most severe findings.</summary>
    internal static string BuildContextJson(TenantDashboardDto d)
    {
        var context = new
        {
            scope = d.Filter.Scope,
            workspaceCount = d.WorkspaceCount,
            portfolio = new
            {
                applications = d.Portfolio.TotalApplications,
                time = d.Portfolio.Time,
                costsByCurrency = d.Portfolio.Costs,
                uncoveredCapabilities = d.Portfolio.UncoveredCapabilities,
                redundantCapabilities = d.Portfolio.RedundantCapabilities,
                outOfTarget = d.Portfolio.OutOfTarget
            },
            transformation = d.Transformation,
            risk = new
            {
                d.Risk.SpofCount,
                d.Risk.SpofWithSlaCount,
                d.Risk.SlaDowntimeBudgetHours,
                d.Risk.TechSupportExpired,
                d.Risk.TechSupportExpiringSoon,
                d.Risk.ConsistencyErrors,
                d.Risk.ConsistencyWarnings
            },
            governance = d.Governance,
            workspaces = d.WorkspaceHealth.Take(MaxWorkspacesInContext),
            topFindings = d.Findings
                .Take(MaxFindingsInContext)
                .Select(f => new { f.Severity, f.Code, workspace = f.ProjectName, f.Message })
        };
        return JsonSerializer.Serialize(context, JsonOptions);
    }
}
