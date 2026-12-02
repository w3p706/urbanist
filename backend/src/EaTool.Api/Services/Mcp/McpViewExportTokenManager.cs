using System.Collections.Concurrent;

namespace EaTool.Api.Services.Mcp;

public sealed record McpViewExportGrant(
    string Token,
    Guid ViewId,
    Guid ProjectId,
    Guid UserId,
    Guid PersonalAccessTokenId,
    DateTime CreatedAtUtc,
    DateTime ExpiresAtUtc);

public sealed class McpViewExportTokenManager
{
    public const string TokenPrefix = "exp_";
    private readonly ConcurrentDictionary<string, McpViewExportGrant> _grants = new(StringComparer.Ordinal);
    private readonly TimeProvider _timeProvider;

    public McpViewExportTokenManager(TimeProvider timeProvider)
    {
        _timeProvider = timeProvider;
    }

    public McpViewExportGrant IssueGrant(
        Guid viewId,
        Guid projectId,
        Guid userId,
        Guid personalAccessTokenId,
        TimeSpan ttl)
    {
        PruneExpired();
        var now = _timeProvider.GetUtcNow().UtcDateTime;
        var clampedTtl = TimeSpan.FromMinutes(Math.Clamp(ttl.TotalMinutes, 1, 10));
        var token = TokenPrefix + InvitationTokenHelper.GenerateRawToken();
        var grant = new McpViewExportGrant(
            Token: token,
            ViewId: viewId,
            ProjectId: projectId,
            UserId: userId,
            PersonalAccessTokenId: personalAccessTokenId,
            CreatedAtUtc: now,
            ExpiresAtUtc: now.Add(clampedTtl));

        _grants[token] = grant;
        return grant;
    }

    public bool TryGetValidGrant(string? token, out McpViewExportGrant? grant)
    {
        grant = null;
        if (string.IsNullOrWhiteSpace(token))
        {
            return false;
        }

        var trimmed = token.Trim();
        if (!_grants.TryGetValue(trimmed, out var existing))
        {
            return false;
        }

        var now = _timeProvider.GetUtcNow().UtcDateTime;
        if (existing.ExpiresAtUtc <= now)
        {
            _grants.TryRemove(trimmed, out _);
            return false;
        }

        grant = existing;
        return true;
    }

    private void PruneExpired()
    {
        if (_grants.Count < 128)
        {
            return;
        }

        var now = _timeProvider.GetUtcNow().UtcDateTime;
        foreach (var kvp in _grants)
        {
            if (kvp.Value.ExpiresAtUtc <= now)
            {
                _grants.TryRemove(kvp.Key, out _);
            }
        }
    }
}
