using EaTool.Api.Data;
using EaTool.Api.Domain;
using Microsoft.EntityFrameworkCore;

namespace EaTool.Api.Services.Mcp;

public sealed record McpAuthContext(
    Guid TokenId,
    Guid UserId,
    string UserDisplayName,
    string UserEmail,
    bool CanManageTenant,
    IReadOnlySet<string> PatScopes,
    Guid? TokenScopedProjectId,
    Guid? EffectivePinnedProjectId,
    string? PinnedProjectRole,
    string? HighestRole,
    IReadOnlyDictionary<Guid, string> TeamRolesByTeamId)
{
    public bool CanInviteTeamMembers => CanManageTenant && EffectivePinnedProjectId is null && PatScopes.Contains(McpScopes.Write);

    public string? EffectiveListingRole => EffectivePinnedProjectId.HasValue ? PinnedProjectRole : HighestRole;

    public bool CanListTool(string requiredScope, bool requiresCommentRole, bool requiresEditRole)
    {
        if (!PatScopes.Contains(requiredScope))
        {
            return false;
        }

        var role = EffectiveListingRole;
        if (EffectivePinnedProjectId.HasValue && role is null)
        {
            return false;
        }

        if (requiresCommentRole && !TeamRoles.CanComment(role))
        {
            return false;
        }

        if (requiresEditRole && !TeamRoles.CanEdit(role))
        {
            return false;
        }

        return true;
    }
}

public sealed record McpAuthResult(
    bool Succeeded,
    int StatusCode,
    string? ErrorMessage,
    McpAuthContext? Context)
{
    public static McpAuthResult Fail(int statusCode, string message) =>
        new(false, statusCode, message, null);

    public static McpAuthResult Ok(McpAuthContext context) =>
        new(true, StatusCodes.Status200OK, null, context);
}

public sealed class McpAuthService
{
    private static readonly TimeSpan LastUsedUpdateInterval = TimeSpan.FromMinutes(1);

    private readonly EaToolDbContext _db;
    private readonly ProjectAccessService _accessService;
    private readonly TimeProvider _timeProvider;

    public McpAuthService(
        EaToolDbContext db,
        ProjectAccessService accessService,
        TimeProvider timeProvider)
    {
        _db = db;
        _accessService = accessService;
        _timeProvider = timeProvider;
    }

    public async Task<McpAuthResult> AuthenticateAsync(
        HttpRequest request,
        Guid? routeProjectId,
        CancellationToken ct)
    {
        var rawToken = ExtractBearerToken(request);
        if (!PersonalAccessTokenHelper.LooksLikePersonalAccessToken(rawToken))
        {
            return McpAuthResult.Fail(
                StatusCodes.Status401Unauthorized,
                "Ein gültiges Personal Access Token (Authorization: Bearer urb_pat_...) ist erforderlich.");
        }

        var tokenHash = PersonalAccessTokenHelper.ComputeHash(rawToken!);
        var now = _timeProvider.GetUtcNow().UtcDateTime;

        var token = await _db.PersonalAccessTokens
            .AsNoTracking()
            .Include(t => t.User)
            .ThenInclude(u => u!.TeamMemberships)
            .SingleOrDefaultAsync(t => t.TokenHash == tokenHash, ct);

        if (token is null || token.User is null || !token.User.IsActive)
        {
            return McpAuthResult.Fail(
                StatusCodes.Status401Unauthorized,
                "Personal Access Token ist ungültig oder der Benutzer wurde deaktiviert.");
        }

        if (token.RevokedAt.HasValue)
        {
            return McpAuthResult.Fail(
                StatusCodes.Status401Unauthorized,
                "Dieses Personal Access Token wurde widerrufen.");
        }

        if (token.ExpiresAt.HasValue && token.ExpiresAt.Value <= now)
        {
            return McpAuthResult.Fail(
                StatusCodes.Status401Unauthorized,
                "Dieses Personal Access Token ist abgelaufen.");
        }

        _db.ActiveTenantId = token.TenantId;
        var membership = await _db.ActiveTenantMemberships.AsNoTracking().SingleOrDefaultAsync(
            m => m.UserId == token.UserId && m.TenantId == token.TenantId, ct);
        if (membership is null)
            return McpAuthResult.Fail(404, "Mandant nicht gefunden.");

        // Enforce route-level project isolation & PAT project pinning
        Guid? effectivePinnedProjectId = routeProjectId ?? token.ScopedProjectId;
        string? pinnedProjectRole = null;

        if (routeProjectId.HasValue)
        {
            var routeAccess = await _accessService.GetProjectAccessAsync(token.UserId, routeProjectId.Value, ct);
            if (!routeAccess.HasAccess)
            {
                // Anti-probing rule: always 404 for projects outside user's teams
                return McpAuthResult.Fail(StatusCodes.Status404NotFound, "Workspace nicht gefunden.");
            }

            if (token.ScopedProjectId.HasValue && token.ScopedProjectId.Value != routeProjectId.Value)
            {
                return McpAuthResult.Fail(
                    StatusCodes.Status403Forbidden,
                    "Dieses Personal Access Token ist auf einen anderen Workspace beschränkt.");
            }

            pinnedProjectRole = routeAccess.Role;
        }
        else if (token.ScopedProjectId.HasValue)
        {
            var pinnedAccess = await _accessService.GetProjectAccessAsync(token.UserId, token.ScopedProjectId.Value, ct);
            pinnedProjectRole = pinnedAccess.HasAccess ? pinnedAccess.Role : null;
        }

        // Throttled update of LastUsedAt without polluting tracked DbContext state
        if (!token.LastUsedAt.HasValue || (now - token.LastUsedAt.Value) >= LastUsedUpdateInterval)
        {
            await _db.PersonalAccessTokens
                .Where(t => t.Id == token.Id)
                .ExecuteUpdateAsync(s => s.SetProperty(t => t.LastUsedAt, now), ct);
        }

        var teamRoles = await _db.TeamMembers.Where(m => m.UserId == token.UserId).ToDictionaryAsync(m => m.TeamId, m => m.Role, ct);
        var highestRole = McpScopes.GetHighestRole(teamRoles.Values);
        var patScopes = McpScopes.ParseCsv(token.Scopes).ToHashSet(StringComparer.Ordinal);

        return McpAuthResult.Ok(new McpAuthContext(
            TokenId: token.Id,
            UserId: token.UserId,
            UserDisplayName: token.User.DisplayName,
            UserEmail: token.User.Email,
            CanManageTenant: membership.IsTenantAdmin || token.User.IsSuperAdmin,
            PatScopes: patScopes,
            TokenScopedProjectId: token.ScopedProjectId,
            EffectivePinnedProjectId: effectivePinnedProjectId,
            PinnedProjectRole: pinnedProjectRole,
            HighestRole: highestRole,
            TeamRolesByTeamId: teamRoles));
    }

    private static string? ExtractBearerToken(HttpRequest request)
    {
        if (!request.Headers.TryGetValue("Authorization", out var values))
        {
            return null;
        }

        var header = values.FirstOrDefault();
        if (string.IsNullOrWhiteSpace(header))
        {
            return null;
        }

        const string bearerPrefix = "Bearer ";
        if (!header.StartsWith(bearerPrefix, StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        return header[bearerPrefix.Length..].Trim();
    }
}
