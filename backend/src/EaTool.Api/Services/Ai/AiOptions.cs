namespace EaTool.Api.Services.Ai;

public static class AiProviders
{
    public const string OpenAI = "OpenAI";
    public const string Anthropic = "Anthropic";
    public const string Gemini = "Gemini";

    public static readonly string[] All = [OpenAI, Anthropic, Gemini];

    public static string? Normalize(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return null;
        var trimmed = raw.Trim();
        if (trimmed.Equals("OpenAI", StringComparison.OrdinalIgnoreCase)) return OpenAI;
        if (trimmed.Equals("Anthropic", StringComparison.OrdinalIgnoreCase) ||
            trimmed.Equals("Claude", StringComparison.OrdinalIgnoreCase)) return Anthropic;
        if (trimmed.Equals("Gemini", StringComparison.OrdinalIgnoreCase) ||
            trimmed.Equals("Google", StringComparison.OrdinalIgnoreCase) ||
            trimmed.Equals("GoogleGemini", StringComparison.OrdinalIgnoreCase)) return Gemini;
        return null;
    }

    public static string GetDisplayName(string provider) => provider switch
    {
        OpenAI => "OpenAI",
        Anthropic => "Anthropic (Claude)",
        Gemini => "Google (Gemini)",
        _ => provider
    };
}

public sealed class AiOptions
{
    public const string SectionName = "Ai";

    /// <summary>
    /// Optional maximum output tokens (including thinking tokens for reasoning models). Null uses the provider's full default limit.
    /// </summary>
    public int? MaxOutputTokens { get; set; }

    /// <summary>
    /// Maximum automatic metamodel self-repair passes when relationships violate ArchiMate/UML/BPMN rules.
    /// </summary>
    public int MaxRepairAttempts { get; set; } = 1;

    /// <summary>
    /// Request timeout in seconds for LLM calls.
    /// </summary>
    public int TimeoutSeconds { get; set; } = 180;

    /// <summary>
    /// Maximum number of concurrent AI executions per user across chat, diagram, layout, and briefing endpoints.
    /// </summary>
    public int MaxConcurrentJobsPerUser { get; set; } = 2;

    /// <summary>
    /// Maximum number of concurrent AI executions per tenant across all users.
    /// </summary>
    public int MaxConcurrentJobsPerTenant { get; set; } = 6;
}
