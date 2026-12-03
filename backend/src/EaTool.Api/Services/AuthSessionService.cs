using System.Security.Claims;
using EaTool.Api.Contracts;
using EaTool.Api.Data;
using EaTool.Api.Domain;
using Microsoft.EntityFrameworkCore;

namespace EaTool.Api.Services;

public sealed class AuthSessionService
{
    private readonly EaToolDbContext _db;
    private readonly JwtTokenService _jwtTokenService;
    private readonly CollaborationNotifier _notifier;
    private readonly TimeProvider _timeProvider;

    public AuthSessionService(
        EaToolDbContext db,
        JwtTokenService jwtTokenService,
        CollaborationNotifier notifier,
        TimeProvider timeProvider)
    {
        _db = db;
        _jwtTokenService = jwtTokenService;
        _notifier = notifier;
        _timeProvider = timeProvider;
    }

    public async Task<(string AccessToken, string RefreshToken, Guid SessionId)> CreateSessionAsync(
        AppUser user,
        CancellationToken ct)
    {
        var now = _timeProvider.GetUtcNow().UtcDateTime;
        var revokeRetentionCutoff = now.AddDays(-7);

        await _db.UserSessions
            .Where(s => s.UserId == user.Id &&
                        (s.ExpiresAt <= now || (s.RevokedAt != null && s.RevokedAt <= revokeRetentionCutoff)))
            .ExecuteDeleteAsync(ct);

        var sessionId = Guid.NewGuid();
        var accessToken = _jwtTokenService.GenerateToken(user, sessionId, out var accessExpiresAt);
        var refreshToken = _jwtTokenService.GenerateRefreshToken(user, sessionId, out var refreshExpiresAt);

        _db.UserSessions.Add(new UserSession
        {
            Id = sessionId,
            UserId = user.Id,
            RefreshTokenHash = InvitationTokenHelper.ComputeHash(refreshToken),
            CreatedAt = now,
            ExpiresAt = refreshExpiresAt > accessExpiresAt ? refreshExpiresAt : accessExpiresAt
        });

        await _db.SaveChangesAsync(ct);
        return (accessToken, refreshToken, sessionId);
    }

    public async Task<(int StatusCode, string? ErrorMessage, AuthResponse? Response)> RefreshSessionAsync(
        string? rawRefreshToken,
        CancellationToken ct)
    {
        if (!_jwtTokenService.TryValidateRefreshToken(
                rawRefreshToken,
                out var userId,
                out var sessionId,
                out var passwordFingerprint))
        {
            return (StatusCodes.Status401Unauthorized, "Deine Sitzung ist abgelaufen. Bitte melde dich erneut an.", null);
        }

        var user = await _db.Users
            .AsNoTracking()
            .Include(u => u.TeamMemberships)
            .ThenInclude(m => m.Team)
            .SingleOrDefaultAsync(u => u.Id == userId, ct);

        if (user is null || !user.IsActive)
        {
            return (StatusCodes.Status401Unauthorized, "Dieses Benutzerkonto ist nicht aktiv.", null);
        }

        var expectedFingerprint = JwtTokenService.ComputePasswordFingerprint(user.PasswordHash);
        if (!string.Equals(passwordFingerprint, expectedFingerprint, StringComparison.Ordinal))
        {
            return (StatusCodes.Status401Unauthorized, "Deine Sitzung ist abgelaufen. Bitte melde dich erneut an.", null);
        }

        var now = _timeProvider.GetUtcNow().UtcDateTime;
        var incomingHash = InvitationTokenHelper.ComputeHash(rawRefreshToken!);

        var newAccessToken = _jwtTokenService.GenerateToken(user, sessionId, out var newAccessExpiresAt);
        var newRefreshToken = _jwtTokenService.GenerateRefreshToken(user, sessionId, out var newRefreshExpiresAt);
        var newHash = InvitationTokenHelper.ComputeHash(newRefreshToken);
        var newSessionExpiresAt = newRefreshExpiresAt > newAccessExpiresAt ? newRefreshExpiresAt : newAccessExpiresAt;

        var updated = await _db.UserSessions
            .Where(s => s.Id == sessionId
                     && s.UserId == userId
                     && s.RevokedAt == null
                     && s.ExpiresAt > now
                     && s.RefreshTokenHash == incomingHash)
            .ExecuteUpdateAsync(setters => setters
                .SetProperty(s => s.RefreshTokenHash, newHash)
                .SetProperty(s => s.ExpiresAt, newSessionExpiresAt)
                .SetProperty(s => s.LastRefreshedAt, now), ct);

        if (updated == 0)
        {
            return (StatusCodes.Status401Unauthorized, "Deine Sitzung ist abgelaufen. Bitte melde dich erneut an.", null);
        }

        return (StatusCodes.Status200OK, null, new AuthResponse(newAccessToken, user.ToDto(), newRefreshToken));
    }

    public async Task<bool> RevokeSessionAsync(
        ClaimsPrincipal? principal,
        string? rawRefreshToken,
        CancellationToken ct)
    {
        var targets = new HashSet<(Guid UserId, Guid SessionId)>();

        if (principal?.Identity?.IsAuthenticated == true &&
            TryReadPrincipalIdentifiers(principal, out var principalUserId, out var principalSessionId, out _))
        {
            targets.Add((principalUserId, principalSessionId));
        }

        if (_jwtTokenService.TryValidateRefreshToken(rawRefreshToken, out var rtUserId, out var rtSessionId, out _))
        {
            targets.Add((rtUserId, rtSessionId));
        }

        if (targets.Count == 0)
        {
            return false;
        }

        var now = _timeProvider.GetUtcNow().UtcDateTime;
        var anyRevoked = principal?.Identity?.IsAuthenticated == true;

        foreach (var (uid, sid) in targets)
        {
            var rows = await _db.UserSessions
                .Where(s => s.Id == sid && s.UserId == uid && s.RevokedAt == null)
                .ExecuteUpdateAsync(s => s.SetProperty(x => x.RevokedAt, now), ct);

            if (rows > 0)
            {
                anyRevoked = true;
            }

            if (rows > 0 || principal?.Identity?.IsAuthenticated == true)
            {
                await _notifier.RevokeSessionAccessAsync(uid, sid, ct);
            }
        }

        return anyRevoked;
    }

    public Task<int> RevokeAllUserSessionsAsync(Guid userId, DateTime utcNow, CancellationToken ct) =>
        _db.UserSessions
            .Where(s => s.UserId == userId && s.RevokedAt == null)
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.RevokedAt, utcNow), ct);

    public static async Task<(bool IsValid, Guid UserId, Guid SessionId, bool IsSuperAdmin)> ValidateActivePrincipalSessionAsync(
        EaToolDbContext db,
        TimeProvider timeProvider,
        ClaimsPrincipal? principal,
        CancellationToken ct)
    {
        if (!TryReadPrincipalIdentifiers(principal, out var userId, out var sessionId, out var passwordFingerprint))
        {
            return (false, Guid.Empty, Guid.Empty, false);
        }

        var sessionState = await db.UserSessions
            .AsNoTracking()
            .Where(s => s.Id == sessionId && s.UserId == userId)
            .Select(s => new
            {
                s.RevokedAt,
                s.ExpiresAt,
                UserIsActive = s.User!.IsActive,
                UserIsSuperAdmin = s.User.IsSuperAdmin,
                UserPasswordHash = s.User.PasswordHash
            })
            .SingleOrDefaultAsync(ct);

        var now = timeProvider.GetUtcNow().UtcDateTime;
        if (sessionState is null ||
            sessionState.RevokedAt is not null ||
            sessionState.ExpiresAt <= now ||
            !sessionState.UserIsActive)
        {
            return (false, Guid.Empty, Guid.Empty, false);
        }

        var expectedFingerprint = JwtTokenService.ComputePasswordFingerprint(sessionState.UserPasswordHash);
        if (!string.Equals(passwordFingerprint, expectedFingerprint, StringComparison.Ordinal))
        {
            return (false, Guid.Empty, Guid.Empty, false);
        }

        return (true, userId, sessionId, sessionState.UserIsSuperAdmin);
    }

    private static bool TryReadPrincipalIdentifiers(
        ClaimsPrincipal? principal,
        out Guid userId,
        out Guid sessionId,
        out string passwordFingerprint)
    {
        userId = Guid.Empty;
        sessionId = Guid.Empty;
        passwordFingerprint = string.Empty;

        if (principal is null)
        {
            return false;
        }

        var userIdStr = principal.FindFirstValue(ClaimTypes.NameIdentifier)
            ?? principal.FindFirstValue("sub");
        var sessionIdStr = principal.FindFirstValue(JwtTokenService.SessionIdClaim);
        var fp = principal.FindFirstValue(JwtTokenService.PasswordFingerprintClaim);

        if (!Guid.TryParse(userIdStr, out userId) || userId == Guid.Empty ||
            !Guid.TryParse(sessionIdStr, out sessionId) || sessionId == Guid.Empty ||
            string.IsNullOrWhiteSpace(fp))
        {
            userId = Guid.Empty;
            sessionId = Guid.Empty;
            return false;
        }

        passwordFingerprint = fp;
        return true;
    }
}
