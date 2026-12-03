using System.Collections.Concurrent;

namespace EaTool.Api.Services;

public sealed record SignalRTicketGrant(
    string Ticket,
    string InternalJwt,
    Guid UserId,
    Guid SessionId,
    DateTime CreatedAtUtc,
    DateTime ExpiresAtUtc);

/// <summary>
/// Issues short-lived, single-use opaque WebSocket/SignalR hub tickets so session JWTs
/// never appear in query strings or reverse-proxy access logs.
/// </summary>
public sealed class SignalRTicketManager
{
    public const string TicketPrefix = "wst_";
    public static readonly TimeSpan DefaultTicketTtl = TimeSpan.FromSeconds(30);

    private readonly ConcurrentDictionary<string, SignalRTicketGrant> _grants = new(StringComparer.Ordinal);
    private readonly TimeProvider _timeProvider;

    public SignalRTicketManager(TimeProvider timeProvider)
    {
        _timeProvider = timeProvider;
    }

    public SignalRTicketGrant IssueTicket(
        Guid userId,
        Guid sessionId,
        string internalJwt,
        TimeSpan? ttl = null)
    {
        PruneExpired();
        var now = _timeProvider.GetUtcNow().UtcDateTime;
        var effectiveTtl = ttl is { TotalSeconds: >= 1 } ? ttl.Value : DefaultTicketTtl;
        var ticket = TicketPrefix + InvitationTokenHelper.GenerateRawToken();
        var grant = new SignalRTicketGrant(
            Ticket: ticket,
            InternalJwt: internalJwt,
            UserId: userId,
            SessionId: sessionId,
            CreatedAtUtc: now,
            ExpiresAtUtc: now.Add(effectiveTtl));

        _grants[ticket] = grant;
        return grant;
    }

    /// <summary>
    /// Atomically consumes a query-string hub ticket once (single-use) for WebSocket/SSE upgrade.
    /// </summary>
    public bool TryConsumeQueryTicket(string? ticket, out string? internalJwt)
    {
        internalJwt = null;
        if (!TryNormalizeTicket(ticket, out var trimmed))
        {
            return false;
        }

        if (!_grants.TryRemove(trimmed, out var grant))
        {
            return false;
        }

        var now = _timeProvider.GetUtcNow().UtcDateTime;
        if (grant.ExpiresAtUtc <= now)
        {
            return false;
        }

        internalJwt = grant.InternalJwt;
        return true;
    }

    /// <summary>
    /// Resolves a hub ticket passed via Authorization header (e.g. SignalR negotiate or LongPolling)
    /// without consuming its single-use WebSocket query allowance.
    /// </summary>
    public bool TryResolveHeaderTicket(string? ticket, out string? internalJwt)
    {
        internalJwt = null;
        if (!TryNormalizeTicket(ticket, out var trimmed))
        {
            return false;
        }

        if (!_grants.TryGetValue(trimmed, out var grant))
        {
            return false;
        }

        var now = _timeProvider.GetUtcNow().UtcDateTime;
        if (grant.ExpiresAtUtc <= now)
        {
            _grants.TryRemove(trimmed, out _);
            return false;
        }

        internalJwt = grant.InternalJwt;
        return true;
    }

    private static bool TryNormalizeTicket(string? raw, out string trimmed)
    {
        trimmed = string.Empty;
        if (string.IsNullOrWhiteSpace(raw))
        {
            return false;
        }

        var candidate = raw.Trim();
        if (!candidate.StartsWith(TicketPrefix, StringComparison.Ordinal))
        {
            return false;
        }

        trimmed = candidate;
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
