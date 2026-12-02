using System.Collections.Concurrent;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json.Nodes;

namespace EaTool.Api.Services.Ai;

/// <summary>
/// Preserves Gemini's provider-specific <c>extra_content.google.thought_signature</c> metadata
/// on OpenAI-compatible <c>tool_calls</c> across multi-turn tool-calling loops.
/// The standard OpenAI .NET SDK drops unrecognized properties like <c>extra_content</c> when
/// deserializing/re-serializing assistant tool calls, which causes Gemini 2.5/3/4 thinking models
/// to reject subsequent turns with HTTP 400 ("Function call is missing a thought_signature").
/// </summary>
public sealed class GeminiThoughtSignatureHandler : DelegatingHandler
{
    private const int MaxCachedEntries = 512;

    private readonly ConcurrentDictionary<string, (string ExtraContentJson, DateTime CachedAtUtc)> _cache =
        new(StringComparer.Ordinal);

    public GeminiThoughtSignatureHandler(HttpMessageHandler innerHandler)
        : base(innerHandler)
    {
    }

    protected override async Task<HttpResponseMessage> SendAsync(
        HttpRequestMessage request,
        CancellationToken cancellationToken)
    {
        if (request.Method == HttpMethod.Post && request.Content is not null)
        {
            await TryInjectExtraContentIntoRequestAsync(request, cancellationToken);
        }

        var response = await base.SendAsync(request, cancellationToken);

        if (response.IsSuccessStatusCode && response.Content is not null)
        {
            var mediaType = response.Content.Headers.ContentType?.MediaType;
            var isSse = string.Equals(mediaType, "text/event-stream", StringComparison.OrdinalIgnoreCase);
            var isJson = string.Equals(mediaType, "application/json", StringComparison.OrdinalIgnoreCase);

            if (isSse || isJson)
            {
                var originalContent = response.Content;
                var originalStream = await originalContent.ReadAsStreamAsync(cancellationToken);
                // Gemini omits `index` on parallel streamed tool calls; give each call its own index before the SDK merges them.
                Stream source = isSse ? new GeminiSseToolCallIndexFixStream(originalStream) : originalStream;
                var wrappedStream = new InspectingResponseStream(source, isSse, CacheExtraContent);
                var wrappedContent = new StreamContent(wrappedStream);

                foreach (var header in originalContent.Headers)
                {
                    // Skip Content-Length for SSE or keep exact headers for JSON
                    if (!isSse || !string.Equals(header.Key, "Content-Length", StringComparison.OrdinalIgnoreCase))
                    {
                        wrappedContent.Headers.TryAddWithoutValidation(header.Key, header.Value);
                    }
                }

                response.Content = wrappedContent;
            }
        }

        return response;
    }

    private async Task TryInjectExtraContentIntoRequestAsync(HttpRequestMessage request, CancellationToken ct)
    {
        if (_cache.IsEmpty)
        {
            return;
        }

        var rawBody = await request.Content!.ReadAsStringAsync(ct);
        if (!rawBody.Contains("\"tool_calls\"", StringComparison.Ordinal))
        {
            // Restore readable content because ReadAsStringAsync may have consumed a non-buffered stream
            var restored = new StringContent(rawBody, Encoding.UTF8, "application/json");
            CopyContentHeaders(request.Content.Headers, restored.Headers);
            request.Content = restored;
            return;
        }

        JsonNode? root;
        try
        {
            root = JsonNode.Parse(rawBody);
        }
        catch
        {
            var restored = new StringContent(rawBody, Encoding.UTF8, "application/json");
            CopyContentHeaders(request.Content.Headers, restored.Headers);
            request.Content = restored;
            return;
        }

        var modified = false;
        if (root is JsonObject rootObj && rootObj["messages"] is JsonArray messagesArr)
        {
            foreach (var msgNode in messagesArr)
            {
                if (msgNode is not JsonObject msgObj) continue;
                if (!string.Equals(msgObj["role"]?.GetValue<string>(), "assistant", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                if (msgObj["tool_calls"] is not JsonArray toolCallsArr) continue;

                foreach (var tcNode in toolCallsArr)
                {
                    if (tcNode is not JsonObject tcObj) continue;
                    if (tcObj["extra_content"] is not null) continue;

                    var callId = tcObj["id"]?.GetValue<string>();
                    if (!string.IsNullOrEmpty(callId) && _cache.TryGetValue(callId, out var cached))
                    {
                        var extraNode = JsonNode.Parse(cached.ExtraContentJson);
                        if (extraNode is not null)
                        {
                            tcObj["extra_content"] = extraNode;
                            modified = true;
                        }
                    }
                }
            }
        }

        var finalBody = modified ? root!.ToJsonString() : rawBody;
        var updatedContent = new StringContent(finalBody, Encoding.UTF8, "application/json");
        CopyContentHeaders(request.Content.Headers, updatedContent.Headers);
        request.Content = updatedContent;
    }

    private static void CopyContentHeaders(HttpContentHeaders source, HttpContentHeaders target)
    {
        foreach (var header in source)
        {
            if (string.Equals(header.Key, "Content-Type", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(header.Key, "Content-Length", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }
            target.TryAddWithoutValidation(header.Key, header.Value);
        }
    }

    private void CacheExtraContent(string callId, JsonNode extraContent)
    {
        if (string.IsNullOrWhiteSpace(callId)) return;

        if (_cache.Count >= MaxCachedEntries)
        {
            var oldestKeys = _cache
                .OrderBy(kvp => kvp.Value.CachedAtUtc)
                .Take(MaxCachedEntries / 4)
                .Select(kvp => kvp.Key)
                .ToList();
            foreach (var key in oldestKeys)
            {
                _cache.TryRemove(key, out _);
            }
        }

        _cache[callId] = (extraContent.ToJsonString(), DateTime.UtcNow);
    }

    /// <summary>
    /// Zero-buffering passthrough stream that inspects SSE <c>data:</c> lines (or a full JSON response on EOF)
    /// to capture <c>tool_calls[].extra_content</c> keyed by <c>tool_calls[].id</c>.
    /// </summary>
    private sealed class InspectingResponseStream : Stream
    {
        private readonly Stream _inner;
        private readonly bool _isSse;
        private readonly Action<string, JsonNode> _onExtraContent;
        private readonly MemoryStream _lineBuffer = new();
        private readonly Dictionary<int, string> _indexToCallId = new();
        private readonly Dictionary<int, JsonNode> _pendingExtraByIndex = new();
        private bool _eofProcessed;

        public InspectingResponseStream(Stream inner, bool isSse, Action<string, JsonNode> onExtraContent)
        {
            _inner = inner;
            _isSse = isSse;
            _onExtraContent = onExtraContent;
        }

        public override bool CanRead => _inner.CanRead;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }

        public override void Flush() => _inner.Flush();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        public override int Read(byte[] buffer, int offset, int count)
        {
            var read = _inner.Read(buffer, offset, count);
            InspectChunk(buffer.AsSpan(offset, read), read == 0);
            return read;
        }

        public override async Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
        {
            var read = await _inner.ReadAsync(buffer, offset, count, cancellationToken);
            InspectChunk(buffer.AsSpan(offset, read), read == 0);
            return read;
        }

        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            var read = await _inner.ReadAsync(buffer, cancellationToken);
            InspectChunk(buffer.Span[..read], read == 0);
            return read;
        }

        private void InspectChunk(ReadOnlySpan<byte> span, bool isEof)
        {
            if (!_isSse)
            {
                if (span.Length > 0)
                {
                    _lineBuffer.Write(span);
                }

                if (isEof && !_eofProcessed)
                {
                    _eofProcessed = true;
                    var fullText = Encoding.UTF8.GetString(_lineBuffer.GetBuffer(), 0, (int)_lineBuffer.Length);
                    ProcessJsonPayload(fullText);
                    _lineBuffer.SetLength(0);
                }
                return;
            }

            // SSE mode: scan line-by-line so streaming tokens flow immediately without waiting for EOF
            var start = 0;
            for (var i = 0; i < span.Length; i++)
            {
                if (span[i] == (byte)'\n')
                {
                    var slice = span[start..i];
                    _lineBuffer.Write(slice);
                    FlushSseLine();
                    start = i + 1;
                }
            }

            if (start < span.Length)
            {
                _lineBuffer.Write(span[start..]);
            }

            if (isEof && !_eofProcessed)
            {
                _eofProcessed = true;
                if (_lineBuffer.Length > 0)
                {
                    FlushSseLine();
                }
            }
        }

        private void FlushSseLine()
        {
            var line = Encoding.UTF8.GetString(_lineBuffer.GetBuffer(), 0, (int)_lineBuffer.Length).Trim();
            _lineBuffer.SetLength(0);

            if (!line.StartsWith("data:", StringComparison.Ordinal))
            {
                return;
            }

            var payload = line[5..].Trim();
            if (payload.Length == 0 || payload == "[DONE]")
            {
                return;
            }

            ProcessJsonPayload(payload);
        }

        private void ProcessJsonPayload(string json)
        {
            if (!json.Contains("\"tool_calls\"", StringComparison.Ordinal))
            {
                return;
            }

            try
            {
                var node = JsonNode.Parse(json);
                if (node is not JsonObject root || root["choices"] is not JsonArray choices)
                {
                    return;
                }

                foreach (var choiceNode in choices)
                {
                    if (choiceNode is not JsonObject choiceObj) continue;

                    var container = (choiceObj["delta"] as JsonObject) ?? (choiceObj["message"] as JsonObject);
                    if (container?["tool_calls"] is not JsonArray toolCalls) continue;

                    var fallbackIdx = 0;
                    foreach (var tcNode in toolCalls)
                    {
                        if (tcNode is not JsonObject tcObj)
                        {
                            fallbackIdx++;
                            continue;
                        }

                        var idx = tcObj["index"]?.GetValue<int>() ?? fallbackIdx;
                        fallbackIdx++;

                        var id = tcObj["id"]?.GetValue<string>();
                        if (!string.IsNullOrWhiteSpace(id))
                        {
                            _indexToCallId[idx] = id;
                            if (_pendingExtraByIndex.Remove(idx, out var pendingExtra))
                            {
                                _onExtraContent(id, pendingExtra);
                            }
                        }

                        var extra = tcObj["extra_content"];
                        if (extra is not null)
                        {
                            if (!string.IsNullOrWhiteSpace(id))
                            {
                                _onExtraContent(id, extra);
                            }
                            else if (_indexToCallId.TryGetValue(idx, out var knownId))
                            {
                                _onExtraContent(knownId, extra);
                            }
                            else
                            {
                                _pendingExtraByIndex[idx] = extra.DeepClone();
                            }
                        }
                    }
                }
            }
            catch
            {
                // Best-effort inspection; never break streaming on unexpected chunks
            }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                _lineBuffer.Dispose();
                _inner.Dispose();
            }
            base.Dispose(disposing);
        }

        public override async ValueTask DisposeAsync()
        {
            _lineBuffer.Dispose();
            await _inner.DisposeAsync();
            await base.DisposeAsync();
        }
    }
}
