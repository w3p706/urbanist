using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace EaTool.Api.Services.Ai;

/// <summary>
/// Gemini's OpenAI-compatible streaming endpoint sends parallel tool calls as separate chunks whose
/// <c>tool_calls[]</c> entries have no <c>index</c>. The OpenAI SDK's stream accumulator then treats every call as
/// index 0 and concatenates their arguments (<c>{"projectId":"a"}{"projectId":"b"}</c>), which is invalid JSON and
/// arrives as a tool call without arguments. This stream rewrites SSE <c>data:</c> lines so that entries without
/// <c>index</c> get one: a new call id gets the next index, a continuation chunk without id keeps the last one.
/// Entries that already carry an index are left alone.
/// </summary>
public sealed class GeminiSseToolCallIndexFixStream : Stream
{
    private static readonly JsonSerializerOptions WriteOptions = new()
    {
        // Keep the payload byte-compatible where possible (thought signatures contain '+' and '/').
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    private readonly Stream _inner;
    private readonly MemoryStream _lineBuffer = new();
    private readonly Queue<byte[]> _output = new();
    private readonly Dictionary<string, int> _idToIndex = new(StringComparer.Ordinal);
    private int _nextIndex;
    private int _lastIndex;
    private byte[]? _current;
    private int _currentOffset;
    private bool _eof;

    public GeminiSseToolCallIndexFixStream(Stream inner) => _inner = inner;

    public override bool CanRead => _inner.CanRead;
    public override bool CanSeek => false;
    public override bool CanWrite => false;
    public override long Length => throw new NotSupportedException();
    public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }

    public override void Flush() => _inner.Flush();
    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
    public override void SetLength(long value) => throw new NotSupportedException();
    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

    public override int Read(byte[] buffer, int offset, int count) =>
        ReadAsync(buffer.AsMemory(offset, count), CancellationToken.None).AsTask().GetAwaiter().GetResult();

    public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
        ReadAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();

    public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
    {
        var scratch = new byte[8192];
        while (true)
        {
            if (_current is null && _output.Count > 0)
            {
                _current = _output.Dequeue();
                _currentOffset = 0;
            }

            if (_current is not null)
            {
                var n = Math.Min(buffer.Length, _current.Length - _currentOffset);
                _current.AsSpan(_currentOffset, n).CopyTo(buffer.Span);
                _currentOffset += n;
                if (_currentOffset >= _current.Length)
                {
                    _current = null;
                }
                return n;
            }

            if (_eof)
            {
                return 0;
            }

            var read = await _inner.ReadAsync(scratch, cancellationToken);
            if (read == 0)
            {
                _eof = true;
                if (_lineBuffer.Length > 0)
                {
                    // Trailing partial line without newline: pass through unchanged.
                    _output.Enqueue(_lineBuffer.ToArray());
                    _lineBuffer.SetLength(0);
                }
                continue;
            }

            var start = 0;
            for (var i = 0; i < read; i++)
            {
                if (scratch[i] != (byte)'\n')
                {
                    continue;
                }

                _lineBuffer.Write(scratch, start, i - start);
                _output.Enqueue(RewriteLine(_lineBuffer.ToArray()));
                _lineBuffer.SetLength(0);
                start = i + 1;
            }

            if (start < read)
            {
                _lineBuffer.Write(scratch, start, read - start);
            }
        }
    }

    /// <summary>Returns the line including its trailing '\n', rewritten when it is a tool-call chunk without indexes.</summary>
    private byte[] RewriteLine(byte[] lineWithoutNewline)
    {
        var line = Encoding.UTF8.GetString(lineWithoutNewline);
        var rewritten = TryRewrite(line);
        return Encoding.UTF8.GetBytes((rewritten ?? line) + "\n");
    }

    private string? TryRewrite(string line)
    {
        if (!line.StartsWith("data:", StringComparison.Ordinal) ||
            !line.Contains("\"tool_calls\"", StringComparison.Ordinal))
        {
            return null;
        }

        var cr = line.EndsWith('\r') ? "\r" : string.Empty;
        var payload = line[5..].Trim();
        if (payload.Length == 0 || payload == "[DONE]")
        {
            return null;
        }

        try
        {
            if (JsonNode.Parse(payload) is not JsonObject root || root["choices"] is not JsonArray choices)
            {
                return null;
            }

            var changed = false;
            foreach (var choice in choices)
            {
                if ((choice as JsonObject)?["delta"] is not JsonObject delta || delta["tool_calls"] is not JsonArray calls)
                {
                    continue;
                }

                foreach (var call in calls)
                {
                    if (call is not JsonObject obj)
                    {
                        continue;
                    }

                    if (obj["index"] is not null)
                    {
                        _lastIndex = obj["index"]!.GetValue<int>();
                        continue;
                    }

                    var id = obj["id"]?.GetValue<string>();
                    if (!string.IsNullOrWhiteSpace(id))
                    {
                        if (!_idToIndex.TryGetValue(id, out var index))
                        {
                            index = _nextIndex++;
                            _idToIndex[id] = index;
                        }
                        _lastIndex = index;
                    }

                    obj["index"] = _lastIndex;
                    changed = true;
                }
            }

            return changed ? "data: " + root.ToJsonString(WriteOptions) + cr : null;
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or FormatException)
        {
            return null;
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _inner.Dispose();
        }
        base.Dispose(disposing);
    }
}
