using System.Collections.Concurrent;

namespace EaTool.Api.Services.Mcp;

public sealed record McpSession(
    string SessionId,
    Guid UserId,
    Guid TokenId,
    Guid? PinnedProjectId,
    string ProtocolVersion,
    DateTime LastAccessedUtc);

public sealed class McpSessionManager
{
    private static readonly TimeSpan SessionTtl = TimeSpan.FromHours(24);
    private readonly ConcurrentDictionary<string, McpSession> _sessions = new(StringComparer.Ordinal);
    private readonly TimeProvider _timeProvider;

    public McpSessionManager(TimeProvider timeProvider)
    {
        _timeProvider = timeProvider;
    }

    public McpSession CreateSession(
        Guid userId,
        Guid tokenId,
        Guid? pinnedProjectId,
        string protocolVersion)
    {
        PruneExpired();
        var now = _timeProvider.GetUtcNow().UtcDateTime;
        var sessionId = InvitationTokenHelper.GenerateRawToken();
        var session = new McpSession(sessionId, userId, tokenId, pinnedProjectId, protocolVersion, now);
        _sessions[sessionId] = session;
        return session;
    }

    public bool TryValidateSession(
        string sessionId,
        Guid userId,
        Guid tokenId,
        Guid? pinnedProjectId,
        out McpSession? session)
    {
        session = null;
        if (!_sessions.TryGetValue(sessionId, out var existing))
        {
            return false;
        }

        var now = _timeProvider.GetUtcNow().UtcDateTime;
        if ((now - existing.LastAccessedUtc) > SessionTtl)
        {
            _sessions.TryRemove(sessionId, out _);
            return false;
        }

        if (existing.UserId != userId ||
            existing.TokenId != tokenId ||
            existing.PinnedProjectId != pinnedProjectId)
        {
            return false;
        }

        var refreshed = existing with { LastAccessedUtc = now };
        _sessions[sessionId] = refreshed;
        session = refreshed;
        return true;
    }

    public bool RemoveSession(string sessionId, Guid userId, Guid tokenId)
    {
        if (_sessions.TryGetValue(sessionId, out var existing) &&
            existing.UserId == userId &&
            existing.TokenId == tokenId)
        {
            return _sessions.TryRemove(sessionId, out _);
        }

        return false;
    }

    private void PruneExpired()
    {
        if (_sessions.Count < 256)
        {
            return;
        }

        var cutoff = _timeProvider.GetUtcNow().UtcDateTime - SessionTtl;
        foreach (var kvp in _sessions)
        {
            if (kvp.Value.LastAccessedUtc < cutoff)
            {
                _sessions.TryRemove(kvp.Key, out _);
            }
        }
    }
}
