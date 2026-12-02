using System.Security.Claims;
using EaTool.Api.Contracts;
using EaTool.Api.Data;
using EaTool.Api.Domain;
using EaTool.Api.Services;
using EaTool.Api.Services.Mcp;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace EaTool.Api.Controllers;

[ApiController]
[Authorize]
[Route("api/mcp/tokens")]
public sealed class McpTokensController : ControllerBase
{
    private readonly EaToolDbContext _db;
    private readonly ProjectAccessService _accessService;
    private readonly TimeProvider _timeProvider;

    public McpTokensController(
        EaToolDbContext db,
        ProjectAccessService accessService,
        TimeProvider timeProvider)
    {
        _db = db;
        _accessService = accessService;
        _timeProvider = timeProvider;
    }

    [HttpGet]
    public async Task<ActionResult<PersonalAccessTokensOverviewDto>> GetMyTokens(CancellationToken ct)
    {
        var userId = GetCurrentUserId();
        if (userId == Guid.Empty)
        {
            return Unauthorized();
        }

        var now = _timeProvider.GetUtcNow().UtcDateTime;

        var memberships = await _db.TeamMembers
            .AsNoTracking()
            .Where(m => m.UserId == userId)
            .Select(m => new { m.TeamId, m.Role })
            .ToListAsync(ct);

        var roleByTeam = memberships.ToDictionary(m => m.TeamId, m => m.Role);
        var highestRole = McpScopes.GetHighestRole(memberships.Select(m => m.Role));
        var allowedScopes = McpScopes.GetCreatableScopesForUserRoles(memberships.Select(m => m.Role));

        var tokens = await _db.PersonalAccessTokens
            .AsNoTracking()
            .Include(t => t.ScopedProject)
            .Where(t => t.UserId == userId)
            .OrderByDescending(t => t.RevokedAt == null)
            .ThenByDescending(t => t.CreatedAt)
            .ToListAsync(ct);

        var dtos = tokens.Select(t =>
        {
            var tokenScopes = McpScopes.ParseCsv(t.Scopes);
            IReadOnlyList<string> effectiveMax;
            if (t.ScopedProjectId.HasValue)
            {
                var teamRole = t.ScopedProject is not null && roleByTeam.TryGetValue(t.ScopedProject.TeamId, out var r)
                    ? r
                    : null;
                effectiveMax = McpScopes.IntersectWithRole(tokenScopes, teamRole);
            }
            else
            {
                effectiveMax = highestRole is null
                    ? Array.Empty<string>()
                    : McpScopes.IntersectWithRole(tokenScopes, highestRole);
            }

            return new PersonalAccessTokenDto(
                Id: t.Id,
                Name: t.Name,
                TokenHint: t.TokenHint,
                Scopes: tokenScopes,
                EffectiveMaxScopes: effectiveMax,
                ScopedProjectId: t.ScopedProjectId,
                ScopedProjectName: t.ScopedProject?.Name,
                CreatedAt: t.CreatedAt,
                ExpiresAt: t.ExpiresAt,
                LastUsedAt: t.LastUsedAt,
                RevokedAt: t.RevokedAt,
                Status: PersonalAccessTokenHelper.GetStatus(t, now));
        }).ToList();

        return Ok(new PersonalAccessTokensOverviewDto(allowedScopes, dtos));
    }

    [HttpPost]
    public async Task<ActionResult<CreatePersonalAccessTokenResponse>> CreateToken(
        [FromBody] CreatePersonalAccessTokenRequest request,
        CancellationToken ct)
    {
        var userId = GetCurrentUserId();
        if (userId == Guid.Empty)
        {
            return Unauthorized();
        }

        var trimmedName = request.Name?.Trim() ?? string.Empty;
        if (trimmedName.Length == 0)
        {
            return BadRequest(new { message = "Ein Token-Name ist erforderlich." });
        }

        if (trimmedName.Length > 120)
        {
            return BadRequest(new { message = "Der Token-Name darf maximal 120 Zeichen lang sein." });
        }

        if (request.Scopes is not null && request.Scopes.Any(s => !McpScopes.IsValid(s)))
        {
            return BadRequest(new { message = "Ungültiger Scope angegeben. Erlaubt sind: read, comment, write." });
        }

        var normalizedScopes = McpScopes.Normalize(request.Scopes);

        if (request.ExpiresInDays.HasValue && (request.ExpiresInDays.Value < 1 || request.ExpiresInDays.Value > 3650))
        {
            return BadRequest(new { message = "Die Gültigkeit muss zwischen 1 und 3650 Tagen liegen (oder unbegrenzt sein)." });
        }

        string? scopedProjectName = null;
        IReadOnlyList<string> maxAllowedScopes;

        if (request.ScopedProjectId.HasValue)
        {
            var access = await _accessService.GetProjectAccessAsync(userId, request.ScopedProjectId.Value, ct);
            if (!access.HasAccess)
            {
                // Anti-probing: never return 403 for foreign tenant project IDs
                return NotFound(new { message = "Workspace nicht gefunden." });
            }

            scopedProjectName = await _db.Projects
                .AsNoTracking()
                .Where(p => p.Id == request.ScopedProjectId.Value)
                .Select(p => p.Name)
                .SingleOrDefaultAsync(ct);

            maxAllowedScopes = McpScopes.GetMaxAllowedScopesForRole(access.Role);
        }
        else
        {
            var roles = await _db.TeamMembers
                .AsNoTracking()
                .Where(m => m.UserId == userId)
                .Select(m => m.Role)
                .ToListAsync(ct);

            maxAllowedScopes = McpScopes.GetCreatableScopesForUserRoles(roles);
        }

        var maxAllowedSet = maxAllowedScopes.ToHashSet(StringComparer.Ordinal);
        var disallowed = normalizedScopes.Where(s => !maxAllowedSet.Contains(s)).ToList();
        if (disallowed.Count > 0)
        {
            return StatusCode(StatusCodes.Status403Forbidden, new
            {
                message = $"Deine aktuelle Rolle erlaubt die angeforderten Scopes nicht: {string.Join(", ", disallowed)}."
            });
        }

        var now = _timeProvider.GetUtcNow().UtcDateTime;
        var rawToken = PersonalAccessTokenHelper.GenerateRawToken();
        var tokenHash = PersonalAccessTokenHelper.ComputeHash(rawToken);
        var tokenHint = PersonalAccessTokenHelper.BuildHint(rawToken);
        var expiresAt = request.ExpiresInDays.HasValue ? now.AddDays(request.ExpiresInDays.Value) : (DateTime?)null;

        var entity = new PersonalAccessToken
        {
            TenantId = _db.ActiveTenantId ?? Tenant.InitialTenantId,
            Id = Guid.NewGuid(),
            UserId = userId,
            Name = trimmedName,
            TokenHash = tokenHash,
            TokenHint = tokenHint,
            Scopes = McpScopes.ToCsv(normalizedScopes),
            ScopedProjectId = request.ScopedProjectId,
            ExpiresAt = expiresAt,
            CreatedAt = now
        };

        _db.PersonalAccessTokens.Add(entity);
        await _db.SaveChangesAsync(ct);

        var dto = new PersonalAccessTokenDto(
            Id: entity.Id,
            Name: entity.Name,
            TokenHint: entity.TokenHint,
            Scopes: normalizedScopes,
            EffectiveMaxScopes: normalizedScopes,
            ScopedProjectId: entity.ScopedProjectId,
            ScopedProjectName: scopedProjectName,
            CreatedAt: entity.CreatedAt,
            ExpiresAt: entity.ExpiresAt,
            LastUsedAt: entity.LastUsedAt,
            RevokedAt: entity.RevokedAt,
            Status: PersonalAccessTokenHelper.GetStatus(entity, now));

        return StatusCode(StatusCodes.Status201Created, new CreatePersonalAccessTokenResponse(rawToken, dto));
    }

    [HttpDelete("{tokenId:guid}")]
    public async Task<IActionResult> RevokeMyToken(Guid tokenId, CancellationToken ct)
    {
        var userId = GetCurrentUserId();
        if (userId == Guid.Empty)
        {
            return Unauthorized();
        }

        var token = await _db.PersonalAccessTokens
            .SingleOrDefaultAsync(t => t.Id == tokenId && t.UserId == userId, ct);

        if (token is null)
        {
            return NotFound(new { message = "Token nicht gefunden." });
        }

        if (token.RevokedAt is null)
        {
            token.RevokedAt = _timeProvider.GetUtcNow().UtcDateTime;
            token.RevokedByUserId = userId;
            await _db.SaveChangesAsync(ct);
        }

        return NoContent();
    }

    private Guid GetCurrentUserId()
    {
        var idStr = User.FindFirstValue(ClaimTypes.NameIdentifier) ?? User.FindFirstValue("sub");
        return Guid.TryParse(idStr, out var id) ? id : Guid.Empty;
    }
}
