using System.ClientModel;
using System.ClientModel.Primitives;
using System.Collections.Concurrent;
using System.Net.Http.Headers;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using EaTool.Api.Contracts;
using EaTool.Api.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Options;
using OpenAI;

namespace EaTool.Api.Services.Ai;

public sealed record ResolvedAiClient(
    IChatClient Client,
    string Provider,
    string ModelId,
    string DisplayName,
    bool SupportsThinking);

public interface IAiChatClientProvider
{
    Task<AiStatusResponse> GetStatusAsync(CancellationToken ct = default);
    Task<ResolvedAiClient> ResolveClientAsync(string? requestedProvider, string? requestedModelId, CancellationToken ct = default);
    void InvalidateProviderCache(string provider);
}

public sealed class AiChatClientProvider : IAiChatClientProvider
{
    private const string DefaultGeminiOpenAiEndpoint = "https://generativelanguage.googleapis.com/v1beta/openai/";
    private const string DefaultAnthropicEndpoint = "https://api.anthropic.com/v1/messages";

    private readonly IServiceScopeFactory _scopeFactory;
    private readonly AiSecretProtector _secretProtector;
    private readonly IHttpClientFactory _httpClientFactory;
    private readonly AiOptions _options;
    private readonly IChatClient? _overrideClient;
    private readonly ConcurrentDictionary<string, IChatClient> _clientCache = new(StringComparer.Ordinal);

    public AiChatClientProvider(
        IServiceScopeFactory scopeFactory,
        AiSecretProtector secretProtector,
        IHttpClientFactory httpClientFactory,
        IOptions<AiOptions> options,
        IChatClient? overrideClient = null)
    {
        _scopeFactory = scopeFactory;
        _secretProtector = secretProtector;
        _httpClientFactory = httpClientFactory;
        _options = options.Value;
        _overrideClient = overrideClient;
    }

    public async Task<AiStatusResponse> GetStatusAsync(CancellationToken ct = default)
    {
        if (_overrideClient is not null)
        {
            var testModel = new AvailableAiModelDto("Custom", "test-model", "Test-Modell", true, true);
            return new AiStatusResponse(
                Configured: true,
                Provider: testModel.Provider,
                Model: testModel.ModelId,
                DefaultProvider: testModel.Provider,
                DefaultModelId: testModel.ModelId,
                Models: [testModel]);
        }

        using var scope = _scopeFactory.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<EaToolDbContext>();

        var enabledModels = await db.AiEnabledModels
            .AsNoTracking()
            .Include(m => m.ProviderConfig)
            .Where(m => m.ProviderConfig != null &&
                        m.ProviderConfig.IsEnabled &&
                        m.ProviderConfig.EncryptedApiKey != string.Empty)
            .OrderByDescending(m => m.IsDefault)
            .ThenBy(m => m.Provider)
            .ThenBy(m => m.SortOrder)
            .ThenBy(m => m.DisplayName)
            .Select(m => new AvailableAiModelDto(
                m.Provider,
                m.ModelId,
                m.DisplayName,
                m.SupportsThinking,
                m.IsDefault))
            .ToListAsync(ct);

        if (enabledModels.Count == 0)
        {
            return new AiStatusResponse(
                Configured: false,
                Provider: string.Empty,
                Model: string.Empty,
                DefaultProvider: null,
                DefaultModelId: null,
                Models: Array.Empty<AvailableAiModelDto>());
        }

        var defaultModel = enabledModels.FirstOrDefault(m => m.IsDefault) ?? enabledModels[0];
        return new AiStatusResponse(
            Configured: true,
            Provider: defaultModel.Provider,
            Model: defaultModel.ModelId,
            DefaultProvider: defaultModel.Provider,
            DefaultModelId: defaultModel.ModelId,
            Models: enabledModels);
    }

    public async Task<ResolvedAiClient> ResolveClientAsync(
        string? requestedProvider,
        string? requestedModelId,
        CancellationToken ct = default)
    {
        if (_overrideClient is not null)
        {
            var prov = AiProviders.Normalize(requestedProvider) ?? "Custom";
            var mod = string.IsNullOrWhiteSpace(requestedModelId) ? "test-model" : requestedModelId.Trim();
            return new ResolvedAiClient(_overrideClient, prov, mod, mod, true);
        }

        using var scope = _scopeFactory.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<EaToolDbContext>();

        var enabledModels = await db.AiEnabledModels
            .AsNoTracking()
            .Include(m => m.ProviderConfig)
            .Where(m => m.ProviderConfig != null &&
                        m.ProviderConfig.IsEnabled &&
                        m.ProviderConfig.EncryptedApiKey != string.Empty)
            .OrderByDescending(m => m.IsDefault)
            .ThenBy(m => m.Provider)
            .ThenBy(m => m.SortOrder)
            .ToListAsync(ct);

        if (enabledModels.Count == 0)
        {
            throw new InvalidOperationException(
                "Es ist aktuell kein KI-Modell konfiguriert und aktiviert. " +
                "Bitte in der Administration (/admin -> KI-Anbieter & Modelle) mindestens einen API-Key hinterlegen und Modelle aktivieren.");
        }

        var normProv = AiProviders.Normalize(requestedProvider);
        var trimmedModel = requestedModelId?.Trim();

        Domain.AiEnabledModel? selected = null;
        if (!string.IsNullOrWhiteSpace(trimmedModel))
        {
            selected = enabledModels.FirstOrDefault(m =>
                (normProv is null || m.Provider.Equals(normProv, StringComparison.OrdinalIgnoreCase)) &&
                m.ModelId.Equals(trimmedModel, StringComparison.OrdinalIgnoreCase));
        }

        selected ??= normProv is not null
            ? enabledModels.FirstOrDefault(m => m.Provider.Equals(normProv, StringComparison.OrdinalIgnoreCase))
            : null;

        selected ??= enabledModels.FirstOrDefault(m => m.IsDefault) ?? enabledModels[0];

        var apiKey = _secretProtector.Unprotect(selected.ProviderConfig!.EncryptedApiKey);
        if (string.IsNullOrWhiteSpace(apiKey))
        {
            throw new InvalidOperationException($"Für Provider '{selected.Provider}' ist kein gültiger API-Key hinterlegt.");
        }

        var keyHash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(apiKey)))[..16];
        var cacheKey = $"{selected.Provider}|{selected.ModelId}|{keyHash}";
        var client = _clientCache.GetOrAdd(cacheKey, _ => CreateClient(selected.Provider, selected.ModelId, apiKey));

        return new ResolvedAiClient(
            Client: client,
            Provider: selected.Provider,
            ModelId: selected.ModelId,
            DisplayName: selected.DisplayName,
            SupportsThinking: selected.SupportsThinking);
    }

    public void InvalidateProviderCache(string provider)
    {
        var prefix = $"{provider}|";
        foreach (var key in _clientCache.Keys)
        {
            if (key.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            {
                _clientCache.TryRemove(key, out _);
            }
        }
    }

    private IChatClient CreateClient(string provider, string modelId, string apiKey)
    {
        var networkTimeout = TimeSpan.FromSeconds(Math.Clamp(_options.TimeoutSeconds, 30, 300));

        if (provider.Equals(AiProviders.Anthropic, StringComparison.OrdinalIgnoreCase))
        {
            return new AnthropicMessagesChatClient(
                _httpClientFactory,
                DefaultAnthropicEndpoint,
                apiKey.Trim(),
                modelId.Trim(),
                networkTimeout);
        }

        if (provider.Equals(AiProviders.Gemini, StringComparison.OrdinalIgnoreCase))
        {
            var geminiHttpClient = new HttpClient(new GeminiThoughtSignatureHandler(
                new SocketsHttpHandler { PooledConnectionLifetime = TimeSpan.FromMinutes(5) }))
            {
                Timeout = networkTimeout
            };
            var client = new OpenAIClient(
                new ApiKeyCredential(apiKey.Trim()),
                new OpenAIClientOptions
                {
                    Endpoint = new Uri(DefaultGeminiOpenAiEndpoint),
                    NetworkTimeout = networkTimeout,
                    Transport = new HttpClientPipelineTransport(geminiHttpClient)
                });
            return client.GetChatClient(modelId.Trim()).AsIChatClient();
        }

        // OpenAI: use the Responses API (/v1/responses) which supports function tools together with
        // reasoning_effort and reasoning summaries on gpt-5 / gpt-6 / o-series models as well as gpt-4o/4.1.
        var openAi = new OpenAIClient(
            new ApiKeyCredential(apiKey.Trim()),
            new OpenAIClientOptions { NetworkTimeout = networkTimeout });
#pragma warning disable OPENAI001
        return openAi.GetResponsesClient().AsIChatClient(modelId.Trim());
#pragma warning restore OPENAI001
    }

    /// <summary>
    /// Streaming-capable Microsoft.Extensions.AI IChatClient adapter for Anthropic Messages API (/v1/messages),
    /// with full Extended Thinking (thinking_delta + signature_delta) and multi-turn tool-calling support.
    /// </summary>
    private sealed class AnthropicMessagesChatClient : IChatClient
    {
        private const string SignaturePropertyKey = "anthropic_signature";

        private readonly IHttpClientFactory _httpClientFactory;
        private readonly string _endpoint;
        private readonly string _apiKey;
        private readonly string _model;
        private readonly TimeSpan _timeout;

        public AnthropicMessagesChatClient(
            IHttpClientFactory httpClientFactory,
            string endpoint,
            string apiKey,
            string model,
            TimeSpan timeout)
        {
            _httpClientFactory = httpClientFactory;
            _endpoint = endpoint;
            _apiKey = apiKey;
            _model = model;
            _timeout = timeout;
        }

        public async Task<ChatResponse> GetResponseAsync(
            IEnumerable<ChatMessage> messages,
            ChatOptions? options = null,
            CancellationToken cancellationToken = default)
        {
            var updates = new List<ChatResponseUpdate>();
            await foreach (var update in GetStreamingResponseAsync(messages, options, cancellationToken))
            {
                updates.Add(update);
            }

            if (updates.Count == 0)
            {
                return new ChatResponse(new ChatMessage(ChatRole.Assistant, string.Empty)) { ModelId = _model };
            }

            return updates.ToChatResponse();
        }

        public async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
            IEnumerable<ChatMessage> messages,
            ChatOptions? options = null,
            [EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            var payload = BuildRequestPayload(messages, options, stream: true);

            using var client = _httpClientFactory.CreateClient();
            client.Timeout = _timeout;

            using var req = new HttpRequestMessage(HttpMethod.Post, _endpoint);
            req.Headers.Add("x-api-key", _apiKey);
            req.Headers.Add("anthropic-version", "2023-06-01");
            req.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("text/event-stream"));
            req.Content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json");

            using var resp = await client.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
            if (!resp.IsSuccessStatusCode)
            {
                var errBody = await resp.Content.ReadAsStringAsync(cancellationToken);
                throw new InvalidOperationException(
                    $"Anthropic API Fehler ({(int)resp.StatusCode}): {errBody[..Math.Min(errBody.Length, 400)]}");
            }

            await using var stream = await resp.Content.ReadAsStreamAsync(cancellationToken);
            using var reader = new StreamReader(stream, Encoding.UTF8);

            // Track active content blocks by index for tool_use JSON assembly and thinking signature capture
            var toolBlocks = new Dictionary<int, (string Id, string Name, StringBuilder JsonArgs)>();
            var thinkingBlocks = new Dictionary<int, (StringBuilder Text, StringBuilder Signature)>();

            while (!cancellationToken.IsCancellationRequested)
            {
                var line = await reader.ReadLineAsync(cancellationToken);
                if (line is null) break;
                if (!line.StartsWith("data:", StringComparison.Ordinal)) continue;

                var data = line[5..].Trim();
                if (data.Length == 0 || data == "[DONE]") continue;

                JsonDocument? doc;
                try
                {
                    doc = JsonDocument.Parse(data);
                }
                catch
                {
                    continue;
                }

                using (doc)
                {
                    var root = doc.RootElement;
                    if (!root.TryGetProperty("type", out var typeProp)) continue;
                    var evType = typeProp.GetString();

                    if (evType == "content_block_start" &&
                        root.TryGetProperty("index", out var idxProp) &&
                        root.TryGetProperty("content_block", out var cb))
                    {
                        var idx = idxProp.GetInt32();
                        var cbType = cb.TryGetProperty("type", out var cbt) ? cbt.GetString() : null;
                        if (cbType == "tool_use")
                        {
                            var id = cb.TryGetProperty("id", out var idp) ? idp.GetString() ?? Guid.NewGuid().ToString("N") : Guid.NewGuid().ToString("N");
                            var name = cb.TryGetProperty("name", out var np) ? np.GetString() ?? string.Empty : string.Empty;
                            toolBlocks[idx] = (id, name, new StringBuilder());
                        }
                        else if (cbType == "thinking")
                        {
                            thinkingBlocks[idx] = (new StringBuilder(), new StringBuilder());
                        }
                    }
                    else if (evType == "content_block_delta" &&
                             root.TryGetProperty("index", out var dIdxProp) &&
                             root.TryGetProperty("delta", out var delta))
                    {
                        var idx = dIdxProp.GetInt32();
                        var dType = delta.TryGetProperty("type", out var dtp) ? dtp.GetString() : null;

                        if (dType == "text_delta" && delta.TryGetProperty("text", out var textProp))
                        {
                            var text = textProp.GetString();
                            if (!string.IsNullOrEmpty(text))
                            {
                                yield return new ChatResponseUpdate
                                {
                                    Role = ChatRole.Assistant,
                                    Contents = [new TextContent(text)]
                                };
                            }
                        }
                        else if (dType == "thinking_delta" && delta.TryGetProperty("thinking", out var thProp))
                        {
                            var thought = thProp.GetString();
                            if (!string.IsNullOrEmpty(thought))
                            {
                                if (thinkingBlocks.TryGetValue(idx, out var tb))
                                {
                                    tb.Text.Append(thought);
                                }
                                yield return new ChatResponseUpdate
                                {
                                    Role = ChatRole.Assistant,
                                    Contents = [new TextReasoningContent(thought)]
                                };
                            }
                        }
                        else if (dType == "signature_delta" && delta.TryGetProperty("signature", out var sigProp))
                        {
                            var sig = sigProp.GetString();
                            if (!string.IsNullOrEmpty(sig) && thinkingBlocks.TryGetValue(idx, out var tb))
                            {
                                tb.Signature.Append(sig);
                            }
                        }
                        else if (dType == "input_json_delta" && delta.TryGetProperty("partial_json", out var pjProp))
                        {
                            var part = pjProp.GetString();
                            if (!string.IsNullOrEmpty(part) && toolBlocks.TryGetValue(idx, out var tool))
                            {
                                tool.JsonArgs.Append(part);
                            }
                        }
                    }
                    else if (evType == "content_block_stop" && root.TryGetProperty("index", out var stopIdxProp))
                    {
                        var idx = stopIdxProp.GetInt32();
                        if (thinkingBlocks.Remove(idx, out var tb) && tb.Signature.Length > 0)
                        {
                            // Emit a signature carrier so multi-turn tool calls can echo back Anthropic's thinking block
                            var sigCarrier = new TextReasoningContent(string.Empty)
                            {
                                AdditionalProperties = new AdditionalPropertiesDictionary
                                {
                                    [SignaturePropertyKey] = tb.Signature.ToString(),
                                    ["anthropic_full_thinking"] = tb.Text.ToString()
                                }
                            };
                            yield return new ChatResponseUpdate
                            {
                                Role = ChatRole.Assistant,
                                Contents = [sigCarrier]
                            };
                        }
                        else if (toolBlocks.Remove(idx, out var tool))
                        {
                            var args = ParseToolArguments(tool.JsonArgs.ToString());
                            yield return new ChatResponseUpdate
                            {
                                Role = ChatRole.Assistant,
                                Contents = [new FunctionCallContent(tool.Id, tool.Name, args)]
                            };
                        }
                    }
                    else if (evType == "message_delta" && root.TryGetProperty("delta", out var msgDelta))
                    {
                        if (msgDelta.TryGetProperty("stop_reason", out var srProp))
                        {
                            var sr = srProp.GetString();
                            var finishReason = sr switch
                            {
                                "max_tokens" => ChatFinishReason.Length,
                                "tool_use" => ChatFinishReason.ToolCalls,
                                _ => ChatFinishReason.Stop
                            };
                            yield return new ChatResponseUpdate
                            {
                                Role = ChatRole.Assistant,
                                FinishReason = finishReason
                            };
                        }
                    }
                    else if (evType == "error" && root.TryGetProperty("error", out var errObj))
                    {
                        var errMsg = errObj.TryGetProperty("message", out var mp) ? mp.GetString() : errObj.GetRawText();
                        throw new InvalidOperationException($"Anthropic Stream-Fehler: {errMsg}");
                    }
                }
            }
        }

        private Dictionary<string, object?> BuildRequestPayload(
            IEnumerable<ChatMessage> messages,
            ChatOptions? options,
            bool stream)
        {
            var systemParts = new List<string>();
            var anthropicMessages = new List<object>();

            foreach (var msg in messages)
            {
                if (msg.Role == ChatRole.System)
                {
                    var sysText = msg.Text;
                    if (!string.IsNullOrWhiteSpace(sysText))
                    {
                        systemParts.Add(sysText);
                    }
                    continue;
                }

                if (msg.Role == ChatRole.Tool)
                {
                    var toolBlocks = new List<object>();
                    foreach (var item in msg.Contents)
                    {
                        if (item is FunctionResultContent frc)
                        {
                            var resultStr = frc.Result switch
                            {
                                null => string.Empty,
                                string s => s,
                                JsonElement je => je.GetRawText(),
                                _ => JsonSerializer.Serialize(frc.Result)
                            };
                            toolBlocks.Add(new
                            {
                                type = "tool_result",
                                tool_use_id = frc.CallId,
                                content = resultStr,
                                is_error = frc.Exception is not null
                            });
                        }
                    }

                    if (toolBlocks.Count > 0)
                    {
                        anthropicMessages.Add(new { role = "user", content = toolBlocks });
                    }
                    continue;
                }

                if (msg.Role == ChatRole.Assistant)
                {
                    var assistantBlocks = new List<object>();
                    foreach (var item in msg.Contents)
                    {
                        if (item is TextReasoningContent rc &&
                            rc.AdditionalProperties is not null &&
                            rc.AdditionalProperties.TryGetValue(SignaturePropertyKey, out var sigObj) &&
                            sigObj is string sig && !string.IsNullOrEmpty(sig))
                        {
                            var fullThought = rc.AdditionalProperties.TryGetValue("anthropic_full_thinking", out var ftObj) && ftObj is string ft
                                ? ft
                                : rc.Text ?? string.Empty;
                            assistantBlocks.Add(new { type = "thinking", thinking = fullThought, signature = sig });
                        }
                        else if (item is TextContent tc && !string.IsNullOrEmpty(tc.Text))
                        {
                            assistantBlocks.Add(new { type = "text", text = tc.Text });
                        }
                        else if (item is FunctionCallContent fcc)
                        {
                            assistantBlocks.Add(new
                            {
                                type = "tool_use",
                                id = fcc.CallId,
                                name = fcc.Name,
                                input = fcc.Arguments ?? new Dictionary<string, object?>()
                            });
                        }
                    }

                    if (assistantBlocks.Count > 0)
                    {
                        anthropicMessages.Add(new { role = "assistant", content = assistantBlocks });
                    }
                    else
                    {
                        anthropicMessages.Add(new { role = "assistant", content = msg.Text ?? string.Empty });
                    }
                    continue;
                }

                anthropicMessages.Add(new { role = "user", content = msg.Text ?? string.Empty });
            }

            var hasTools = options?.Tools is { Count: > 0 };
            var thinkingBudget = options?.Reasoning?.Effort switch
            {
                ReasoningEffort.Low => 2048,
                ReasoningEffort.Medium => 6144,
                ReasoningEffort.High => 12288,
                ReasoningEffort.ExtraHigh => 20480,
                _ => (int?)null
            };

            var defaultMaxTokens = thinkingBudget.HasValue ? thinkingBudget.Value + 8192 : 8192;
            var payload = new Dictionary<string, object?>
            {
                ["model"] = options?.ModelId ?? _model,
                ["max_tokens"] = options?.MaxOutputTokens ?? defaultMaxTokens,
                ["messages"] = anthropicMessages,
                ["stream"] = stream
            };

            if (hasTools && options?.Tools is not null)
            {
                var toolDefs = new List<object>();
                foreach (var tool in options.Tools)
                {
                    if (tool is AIFunction fn)
                    {
                        toolDefs.Add(new
                        {
                            name = fn.Name,
                            description = fn.Description ?? string.Empty,
                            input_schema = fn.JsonSchema
                        });
                    }
                }

                if (toolDefs.Count > 0)
                {
                    payload["tools"] = toolDefs;
                    if (options.ToolMode is NoneChatToolMode)
                    {
                        payload["tool_choice"] = new { type = "none" };
                    }
                }
            }

            if (thinkingBudget.HasValue)
            {
                payload["thinking"] = new { type = "enabled", budget_tokens = thinkingBudget.Value };
            }
            // Note: omit 'temperature' for Anthropic because newer Claude models (e.g. Claude 5.5) deprecate/reject it.

            if (systemParts.Count > 0)
            {
                payload["system"] = string.Join("\n\n", systemParts);
            }

            return payload;
        }

        private static IDictionary<string, object?> ParseToolArguments(string rawJson)
        {
            var args = new Dictionary<string, object?>();
            if (string.IsNullOrWhiteSpace(rawJson)) return args;
            try
            {
                using var doc = JsonDocument.Parse(rawJson);
                if (doc.RootElement.ValueKind == JsonValueKind.Object)
                {
                    foreach (var prop in doc.RootElement.EnumerateObject())
                    {
                        args[prop.Name] = prop.Value.Clone();
                    }
                }
            }
            catch
            {
                // fallback to empty args
            }
            return args;
        }

        public object? GetService(Type serviceType, object? serviceKey = null) =>
            serviceKey is null && serviceType == typeof(IChatClient) ? this : null;

        public void Dispose()
        {
        }
    }
}
