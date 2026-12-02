using System.Net.Http.Headers;
using System.Text.Json;
using EaTool.Api.Contracts;

namespace EaTool.Api.Services.Ai;

/// <summary>
/// Queries OpenAI, Anthropic, and Google Gemini APIs live using the admin-provided API key
/// to validate credentials and discover available chat/reasoning models.
/// </summary>
public interface IAiModelCatalogService
{
    Task<IReadOnlyList<DiscoveredAiModelDto>> FetchAvailableModelsAsync(
        string provider,
        string apiKey,
        CancellationToken ct);
}

public sealed class AiModelCatalogService : IAiModelCatalogService
{
    private readonly IHttpClientFactory _httpClientFactory;
    private readonly ILogger<AiModelCatalogService> _logger;

    public AiModelCatalogService(
        IHttpClientFactory httpClientFactory,
        ILogger<AiModelCatalogService> logger)
    {
        _httpClientFactory = httpClientFactory;
        _logger = logger;
    }

    public async Task<IReadOnlyList<DiscoveredAiModelDto>> FetchAvailableModelsAsync(
        string provider,
        string apiKey,
        CancellationToken ct)
    {
        var normalized = AiProviders.Normalize(provider)
            ?? throw new ArgumentException($"Unbekannter KI-Provider '{provider}'. Erlaubt: OpenAI, Anthropic, Gemini.");

        var trimmedKey = apiKey.Trim();
        if (string.IsNullOrWhiteSpace(trimmedKey))
        {
            throw new ArgumentException("API-Key darf nicht leer sein.");
        }

        return normalized switch
        {
            AiProviders.OpenAI => await FetchOpenAiModelsAsync(trimmedKey, ct),
            AiProviders.Anthropic => await FetchAnthropicModelsAsync(trimmedKey, ct),
            AiProviders.Gemini => await FetchGeminiModelsAsync(trimmedKey, ct),
            _ => throw new ArgumentException($"Unbekannter KI-Provider '{provider}'.")
        };
    }

    private async Task<IReadOnlyList<DiscoveredAiModelDto>> FetchOpenAiModelsAsync(string apiKey, CancellationToken ct)
    {
        using var client = _httpClientFactory.CreateClient();
        client.Timeout = TimeSpan.FromSeconds(25);

        using var req = new HttpRequestMessage(HttpMethod.Get, "https://api.openai.com/v1/models");
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", apiKey);
        req.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));

        using var resp = await client.SendAsync(req, ct);
        var body = await resp.Content.ReadAsStringAsync(ct);

        if (!resp.IsSuccessStatusCode)
        {
            var errMsg = ExtractApiErrorMessage(body) ?? $"HTTP {(int)resp.StatusCode}";
            throw new InvalidOperationException($"OpenAI API-Key konnte nicht verifiziert werden: {errMsg}");
        }

        var results = new List<DiscoveredAiModelDto>();
        using var doc = JsonDocument.Parse(body);
        if (doc.RootElement.TryGetProperty("data", out var dataArr) && dataArr.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in dataArr.EnumerateArray())
            {
                var id = item.TryGetProperty("id", out var idProp) ? idProp.GetString() : null;
                if (string.IsNullOrWhiteSpace(id) || !IsRelevantOpenAiChatModel(id))
                {
                    continue;
                }

                results.Add(new DiscoveredAiModelDto(
                    ModelId: id,
                    DisplayName: id,
                    SupportsThinking: IsOpenAiThinkingModel(id)));
            }
        }

        return results
            .DistinctBy(m => m.ModelId, StringComparer.OrdinalIgnoreCase)
            .OrderByDescending(m => ScoreOpenAiModel(m.ModelId))
            .ThenBy(m => m.ModelId, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private async Task<IReadOnlyList<DiscoveredAiModelDto>> FetchAnthropicModelsAsync(string apiKey, CancellationToken ct)
    {
        using var client = _httpClientFactory.CreateClient();
        client.Timeout = TimeSpan.FromSeconds(25);

        using var req = new HttpRequestMessage(HttpMethod.Get, "https://api.anthropic.com/v1/models?limit=100");
        req.Headers.Add("x-api-key", apiKey);
        req.Headers.Add("anthropic-version", "2023-06-01");
        req.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));

        using var resp = await client.SendAsync(req, ct);
        var body = await resp.Content.ReadAsStringAsync(ct);

        if (!resp.IsSuccessStatusCode)
        {
            var errMsg = ExtractApiErrorMessage(body) ?? $"HTTP {(int)resp.StatusCode}";
            throw new InvalidOperationException($"Anthropic API-Key konnte nicht verifiziert werden: {errMsg}");
        }

        var results = new List<DiscoveredAiModelDto>();
        using var doc = JsonDocument.Parse(body);
        if (doc.RootElement.TryGetProperty("data", out var dataArr) && dataArr.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in dataArr.EnumerateArray())
            {
                var id = item.TryGetProperty("id", out var idProp) ? idProp.GetString() : null;
                if (string.IsNullOrWhiteSpace(id)) continue;

                var displayName = item.TryGetProperty("display_name", out var dnProp) && !string.IsNullOrWhiteSpace(dnProp.GetString())
                    ? dnProp.GetString()!
                    : id;

                results.Add(new DiscoveredAiModelDto(
                    ModelId: id,
                    DisplayName: displayName,
                    SupportsThinking: IsAnthropicThinkingModel(id)));
            }
        }

        return results
            .DistinctBy(m => m.ModelId, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private async Task<IReadOnlyList<DiscoveredAiModelDto>> FetchGeminiModelsAsync(string apiKey, CancellationToken ct)
    {
        using var client = _httpClientFactory.CreateClient();
        client.Timeout = TimeSpan.FromSeconds(25);

        var url = $"https://generativelanguage.googleapis.com/v1beta/models?pageSize=200&key={Uri.EscapeDataString(apiKey)}";
        using var req = new HttpRequestMessage(HttpMethod.Get, url);
        req.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));

        using var resp = await client.SendAsync(req, ct);
        var body = await resp.Content.ReadAsStringAsync(ct);

        if (!resp.IsSuccessStatusCode)
        {
            var errMsg = ExtractApiErrorMessage(body) ?? $"HTTP {(int)resp.StatusCode}";
            throw new InvalidOperationException($"Google Gemini API-Key konnte nicht verifiziert werden: {errMsg}");
        }

        var results = new List<DiscoveredAiModelDto>();
        using var doc = JsonDocument.Parse(body);
        if (doc.RootElement.TryGetProperty("models", out var modelsArr) && modelsArr.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in modelsArr.EnumerateArray())
            {
                var rawName = item.TryGetProperty("name", out var nameProp) ? nameProp.GetString() : null;
                if (string.IsNullOrWhiteSpace(rawName)) continue;

                var modelId = rawName.StartsWith("models/", StringComparison.OrdinalIgnoreCase)
                    ? rawName["models/".Length..]
                    : rawName;

                if (!IsRelevantGeminiModel(modelId, item))
                {
                    continue;
                }

                var displayName = item.TryGetProperty("displayName", out var dnProp) && !string.IsNullOrWhiteSpace(dnProp.GetString())
                    ? dnProp.GetString()!
                    : modelId;

                var supportsThinking =
                    (item.TryGetProperty("thinking", out var thProp) && thProp.ValueKind == JsonValueKind.True) ||
                    IsGeminiThinkingModel(modelId);

                results.Add(new DiscoveredAiModelDto(
                    ModelId: modelId,
                    DisplayName: displayName,
                    SupportsThinking: supportsThinking));
            }
        }

        return results
            .DistinctBy(m => m.ModelId, StringComparer.OrdinalIgnoreCase)
            .OrderByDescending(m => ScoreGeminiModel(m.ModelId))
            .ThenBy(m => m.ModelId, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private static bool IsRelevantOpenAiChatModel(string id)
    {
        var lower = id.ToLowerInvariant();
        if (lower.Contains("embed") || lower.Contains("whisper") || lower.Contains("tts") ||
            lower.Contains("dall-e") || lower.Contains("moderation") || lower.Contains("transcribe") ||
            lower.Contains("realtime") || lower.Contains("audio") || lower.Contains("image") ||
            lower.Contains("search") || lower.Contains("sora") || lower.Contains("babbage") ||
            lower.Contains("davinci") || lower.Contains("instruct") || lower.Contains("codex-mini"))
        {
            return false;
        }

        return lower.StartsWith("gpt-", StringComparison.Ordinal) ||
               lower.StartsWith("chatgpt-", StringComparison.Ordinal) ||
               IsOpenAiOSeries(lower);
    }

    private static bool IsOpenAiOSeries(string lower) =>
        lower.Length >= 2 && lower[0] == 'o' && char.IsDigit(lower[1]);

    private static int? ExtractGptMajorVersion(string lower)
    {
        if (!lower.StartsWith("gpt-", StringComparison.Ordinal) || lower.Length < 5)
        {
            return null;
        }

        var idx = 4;
        var end = idx;
        while (end < lower.Length && char.IsDigit(lower[end]))
        {
            end++;
        }

        return end > idx && int.TryParse(lower[idx..end], out var major) ? major : null;
    }

    private static bool IsOpenAiThinkingModel(string id)
    {
        var lower = id.ToLowerInvariant();
        if (IsOpenAiOSeries(lower))
        {
            return true;
        }

        var gptMajor = ExtractGptMajorVersion(lower);
        return gptMajor is >= 5;
    }

    private static int ScoreOpenAiModel(string id)
    {
        var lower = id.ToLowerInvariant();
        var gptMajor = ExtractGptMajorVersion(lower);
        if (gptMajor is >= 6) return 60 + gptMajor.Value;
        if (gptMajor == 5) return 50;
        if (IsOpenAiOSeries(lower)) return 45;
        if (lower.StartsWith("gpt-4.1", StringComparison.Ordinal)) return 35;
        if (lower.StartsWith("gpt-4o", StringComparison.Ordinal)) return 30;
        if (gptMajor == 4) return 25;
        return 10;
    }

    private static bool IsAnthropicThinkingModel(string id)
    {
        var lower = id.ToLowerInvariant();
        return lower.Contains("3-7", StringComparison.Ordinal) ||
               lower.Contains("3.7", StringComparison.Ordinal) ||
               lower.Contains("-4", StringComparison.Ordinal) ||
               lower.Contains("-5", StringComparison.Ordinal) ||
               lower.Contains("-6", StringComparison.Ordinal) ||
               lower.Contains("4.", StringComparison.Ordinal) ||
               lower.Contains("5.", StringComparison.Ordinal) ||
               lower.Contains("6.", StringComparison.Ordinal);
    }

    private static bool IsRelevantGeminiModel(string modelId, JsonElement item)
    {
        var lower = modelId.ToLowerInvariant();
        if (!lower.StartsWith("gemini-", StringComparison.Ordinal))
        {
            return false;
        }

        if (lower.Contains("embedding") || lower.Contains("aqa") || lower.Contains("imagen") ||
            lower.Contains("veo") || lower.Contains("tts") || lower.Contains("robotics") ||
            lower.Contains("computer-use") || lower.Contains("image-generation"))
        {
            return false;
        }

        if (item.TryGetProperty("supportedGenerationMethods", out var methods) && methods.ValueKind == JsonValueKind.Array)
        {
            var supportsGenerate = false;
            foreach (var m in methods.EnumerateArray())
            {
                if (string.Equals(m.GetString(), "generateContent", StringComparison.OrdinalIgnoreCase))
                {
                    supportsGenerate = true;
                    break;
                }
            }
            return supportsGenerate;
        }

        return true;
    }

    private static bool IsGeminiThinkingModel(string id)
    {
        var lower = id.ToLowerInvariant();
        return lower.Contains("2.5", StringComparison.Ordinal) ||
               lower.Contains("gemini-3", StringComparison.Ordinal) ||
               lower.Contains("gemini-4", StringComparison.Ordinal) ||
               lower.Contains("thinking", StringComparison.Ordinal);
    }

    private static int ScoreGeminiModel(string id)
    {
        var lower = id.ToLowerInvariant();
        if (lower.Contains("gemini-4", StringComparison.Ordinal)) return 60;
        if (lower.Contains("gemini-3", StringComparison.Ordinal)) return 50;
        if (lower.Contains("gemini-2.5-pro", StringComparison.Ordinal)) return 45;
        if (lower.Contains("gemini-2.5-flash", StringComparison.Ordinal)) return 40;
        if (lower.Contains("gemini-2.0", StringComparison.Ordinal)) return 30;
        return 10;
    }

    private static string? ExtractApiErrorMessage(string body)
    {
        if (string.IsNullOrWhiteSpace(body)) return null;
        try
        {
            using var doc = JsonDocument.Parse(body);
            if (doc.RootElement.TryGetProperty("error", out var errProp))
            {
                if (errProp.ValueKind == JsonValueKind.Object &&
                    errProp.TryGetProperty("message", out var msgProp))
                {
                    return msgProp.GetString();
                }
                if (errProp.ValueKind == JsonValueKind.String)
                {
                    return errProp.GetString();
                }
            }
        }
        catch
        {
            // ignore
        }

        return body.Length <= 200 ? body : body[..200];
    }
}
