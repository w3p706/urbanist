using System.Security.Claims;
using System.Text.Json;
using EaTool.Api.Contracts;
using EaTool.Api.Data;
using EaTool.Api.Domain;
using EaTool.Api.Services;
using EaTool.Api.Services.Ai;
using EaTool.Api.Services.Email;
using EaTool.Api.Services.Mcp;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace EaTool.Api.Controllers;

[ApiController]
[Authorize]
[Route("api/admin")]
public sealed class AdminController : ControllerBase
{
    private static readonly JsonSerializerOptions AiJsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true
    };

    private readonly EaToolDbContext _db;
    private readonly IPasswordHasher<AppUser> _passwordHasher;
    private readonly EmailOutboxService _emailOutbox;
    private readonly CollaborationNotifier _notifier;
    private readonly AiSecretProtector _secretProtector;
    private readonly IAiModelCatalogService _aiModelCatalog;
    private readonly IAiChatClientProvider _aiClientProvider;
    private readonly TimeProvider _timeProvider;
    private readonly ProjectAccessService _accessService;
    private readonly AuthSessionService _authSessionService;

    public AdminController(
        EaToolDbContext db,
        IPasswordHasher<AppUser> passwordHasher,
        EmailOutboxService emailOutbox,
        CollaborationNotifier notifier,
        AiSecretProtector secretProtector,
        IAiModelCatalogService aiModelCatalog,
        IAiChatClientProvider aiClientProvider,
        TimeProvider timeProvider,
        ProjectAccessService accessService,
        AuthSessionService authSessionService)
    {
        _db = db;
        _passwordHasher = passwordHasher;
        _emailOutbox = emailOutbox;
        _notifier = notifier;
        _secretProtector = secretProtector;
        _aiModelCatalog = aiModelCatalog;
        _aiClientProvider = aiClientProvider;
        _timeProvider = timeProvider;
        _accessService = accessService;
        _authSessionService = authSessionService;
    }

    // -------------------------------------------------------------------------
    // Teams
    // -------------------------------------------------------------------------

    [HttpGet("teams")]
    [HttpGet("~/api/tenants/{tenantId:guid}/teams")]
    [EaTool.Api.Filters.RequireTenantManagement]
    public async Task<ActionResult<IReadOnlyList<AdminTeamDto>>> GetTeams(CancellationToken ct)
    {
        var now = DateTime.UtcNow;
        var teams = await _db.Teams
            .AsNoTracking()
            .OrderBy(t => t.Name)
            .Select(t => new AdminTeamDto(
                t.Id,
                t.Name,
                t.Description,
                t.CreatedAt,
                t.Members.Count(),
                t.Projects.Count(),
                t.Invitations.Count(i => i.AcceptedAt == null && i.RevokedAt == null && i.ExpiresAt > now)))
            .ToListAsync(ct);

        return Ok(teams);
    }

    [HttpPost("teams")]
    [HttpPost("~/api/tenants/{tenantId:guid}/teams")]
    [EaTool.Api.Filters.RequireTenantManagement]
    public async Task<ActionResult<AdminTeamDto>> CreateTeam([FromBody] CreateTeamRequest request, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(request.Name))
        {
            return BadRequest(new { message = "Team name is required." });
        }

        var trimmedName = request.Name.Trim();
        if (trimmedName.Length > 200)
        {
            return BadRequest(new { message = "Team name cannot exceed 200 characters." });
        }

        var tenantId = _db.ActiveTenantId ?? request.TenantId ?? Tenant.InitialTenantId;
        if (!await _db.Tenants.AnyAsync(t => t.Id == tenantId, ct))
        {
            if (request.TenantId.HasValue) return NotFound();
            _db.Tenants.Add(new Tenant { Id = tenantId, Name = "Standard-Mandant" });
        }

        var exists = await _db.Teams.AnyAsync(t => t.TenantId == tenantId && t.Name.ToLower() == trimmedName.ToLower(), ct);
        if (exists)
        {
            return Conflict(new { message = $"A team named '{trimmedName}' already exists." });
        }

        var team = new Team
        {
            TenantId = tenantId,
            Id = Guid.NewGuid(),
            Name = trimmedName,
            Description = request.Description?.Trim() ?? string.Empty,
            CreatedAt = DateTime.UtcNow
        };

        _db.Teams.Add(team);
        await _db.SaveChangesAsync(ct);

        var dto = new AdminTeamDto(team.Id, team.Name, team.Description, team.CreatedAt, 0, 0, 0);
        return StatusCode(StatusCodes.Status201Created, dto);
    }

    [HttpPatch("teams/{teamId:guid}")]
    [HttpPatch("~/api/tenants/{tenantId:guid}/teams/{teamId:guid}")]
    [EaTool.Api.Filters.RequireTenantManagement]
    public async Task<ActionResult<AdminTeamDto>> UpdateTeam(
        Guid teamId,
        [FromBody] UpdateTeamRequest request,
        CancellationToken ct)
    {
        var team = await _db.Teams.SingleOrDefaultAsync(t => t.Id == teamId, ct);
        if (team is null)
        {
            return NotFound(new { message = "Team not found." });
        }

        if (request.Name is not null)
        {
            var trimmedName = request.Name.Trim();
            if (string.IsNullOrWhiteSpace(trimmedName))
            {
                return BadRequest(new { message = "Team name cannot be empty." });
            }

            if (trimmedName.Length > 200)
            {
                return BadRequest(new { message = "Team name cannot exceed 200 characters." });
            }

            var duplicate = await _db.Teams.AnyAsync(
                t => t.Id != teamId && t.TenantId == team.TenantId && t.Name.ToLower() == trimmedName.ToLower(), ct);
            if (duplicate)
            {
                return Conflict(new { message = $"A team named '{trimmedName}' already exists." });
            }

            team.Name = trimmedName;
        }

        if (request.Description is not null)
        {
            team.Description = request.Description.Trim();
        }

        await _db.SaveChangesAsync(ct);

        var now = DateTime.UtcNow;
        var memberCount = await _db.TeamMembers.CountAsync(m => m.TeamId == teamId, ct);
        var projectCount = await _db.Projects.CountAsync(p => p.TeamId == teamId, ct);
        var pendingInvites = await _db.UserInvitations.CountAsync(
            i => i.TeamId == teamId && i.AcceptedAt == null && i.RevokedAt == null && i.ExpiresAt > now, ct);

        return Ok(new AdminTeamDto(team.Id, team.Name, team.Description, team.CreatedAt, memberCount, projectCount, pendingInvites));
    }

    [HttpDelete("teams/{teamId:guid}")]
    [HttpDelete("~/api/tenants/{tenantId:guid}/teams/{teamId:guid}")]
    [EaTool.Api.Filters.RequireTenantManagement]
    public async Task<IActionResult> DeleteTeam(Guid teamId, CancellationToken ct)
    {
        var team = await _db.Teams.SingleOrDefaultAsync(t => t.Id == teamId, ct);
        if (team is null)
        {
            return NotFound(new { message = "Team not found." });
        }

        var hasProjects = await _db.Projects.AnyAsync(p => p.TeamId == teamId, ct);
        if (hasProjects)
        {
            return Conflict(new { message = "Cannot delete a team that still owns projects. Delete its projects first." });
        }

        var sharedProjectIds = await _db.ProjectTeamShares
            .AsNoTracking()
            .Where(s => s.TeamId == teamId)
            .Select(s => s.ProjectId)
            .Distinct()
            .ToListAsync(ct);
        var packageProjectIds = await _db.Packages
            .AsNoTracking()
            .Where(p => p.OwnerTeamId == teamId)
            .Select(p => p.ProjectId)
            .Distinct()
            .ToListAsync(ct);
        var memberUserIds = await _db.TeamMembers
            .AsNoTracking()
            .Where(m => m.TeamId == teamId)
            .Select(m => m.UserId)
            .Distinct()
            .ToListAsync(ct);

        _db.Teams.Remove(team);
        await _db.SaveChangesAsync(ct);

        if (sharedProjectIds.Count > 0)
        {
            foreach (var memberUserId in memberUserIds)
            {
                await _accessService.SyncUserSignalRAccessAsync(memberUserId, sharedProjectIds, _notifier, ct);
            }
        }
        else
        {
            foreach (var memberUserId in memberUserIds)
            {
                await _notifier.InboxInvalidatedAsync(memberUserId, ct);
            }
        }

        foreach (var projectId in sharedProjectIds.Union(packageProjectIds).Distinct())
        {
            await _accessService.BroadcastProjectSharesUpdatedAsync(projectId, _notifier, ct);
        }

        return NoContent();
    }

    // -------------------------------------------------------------------------
    // Team Members
    // -------------------------------------------------------------------------

    [HttpGet("teams/{teamId:guid}/members")]
    [HttpGet("~/api/tenants/{tenantId:guid}/teams/{teamId:guid}/members")]
    [EaTool.Api.Filters.RequireTenantManagement]
    public async Task<ActionResult<IReadOnlyList<AdminTeamMemberDto>>> GetTeamMembers(Guid teamId, CancellationToken ct)
    {
        var teamExists = await _db.Teams.AnyAsync(t => t.Id == teamId, ct);
        if (!teamExists)
        {
            return NotFound(new { message = "Team not found." });
        }

        var members = await _db.TeamMembers
            .AsNoTracking()
            .Where(m => m.TeamId == teamId)
            .OrderBy(m => m.User!.DisplayName)
            .Select(m => new AdminTeamMemberDto(
                m.TeamId,
                m.UserId,
                m.User!.Email,
                m.User!.DisplayName,
                m.User!.IsActive,
                m.Role,
                m.CreatedAt))
            .ToListAsync(ct);

        return Ok(members);
    }

    [HttpPut("teams/{teamId:guid}/members/{userId:guid}")]
    [HttpPut("~/api/tenants/{tenantId:guid}/teams/{teamId:guid}/members/{userId:guid}")]
    [EaTool.Api.Filters.RequireTenantManagement]
    public async Task<ActionResult<AdminTeamMemberDto>> UpsertTeamMember(
        Guid teamId,
        Guid userId,
        [FromBody] UpsertTeamMemberRequest request,
        CancellationToken ct)
    {
        if (!TeamRoles.IsValid(request.Role))
        {
            return BadRequest(new { message = $"Invalid role '{request.Role}'. Allowed values: {string.Join(", ", TeamRoles.Allowed)}." });
        }

        var teamExists = await _db.Teams.AnyAsync(t => t.Id == teamId, ct);
        if (!teamExists)
        {
            return NotFound(new { message = "Team not found." });
        }

        if (!User.HasClaim("isSuperAdmin", "true") && _db.ActiveTenantId.HasValue && !await _db.TenantMemberships.AnyAsync(m => m.TenantId == _db.ActiveTenantId && m.UserId == userId, ct))
            return NotFound();

        var user = await _db.Users.AsNoTracking().SingleOrDefaultAsync(u => u.Id == userId, ct);
        if (user is null)
        {
            return NotFound(new { message = "User not found." });
        }

        var existing = await _db.TeamMembers.SingleOrDefaultAsync(
            m => m.TeamId == teamId && m.UserId == userId, ct);

        if (existing is null)
        {
            var memberTenantId = await _db.EnsureTenantMembershipAsync(teamId, userId, ct);
            existing = new TeamMember
            {
                TenantId = memberTenantId,
                TeamId = teamId,
                UserId = userId,
                Role = request.Role,
                CreatedAt = DateTime.UtcNow
            };
            _db.TeamMembers.Add(existing);
        }
        else
        {
            existing.Role = request.Role;
        }

        await _db.SaveChangesAsync(ct);

        // Re-evaluate effective access across owned & shared projects and push it live to open sessions
        // (downgrades, upgrades and @mention suggestions of other members).
        var associatedProjectIds = await _accessService.GetProjectIdsAssociatedWithTeamAsync(teamId, ct);
        if (associatedProjectIds.Count > 0)
        {
            await _accessService.SyncUserSignalRAccessAsync(userId, associatedProjectIds, _notifier, ct);
        }

        return Ok(new AdminTeamMemberDto(
            teamId,
            user.Id,
            user.Email,
            user.DisplayName,
            user.IsActive,
            existing.Role,
            existing.CreatedAt));
    }

    [HttpDelete("teams/{teamId:guid}/members/{userId:guid}")]
    [HttpDelete("~/api/tenants/{tenantId:guid}/teams/{teamId:guid}/members/{userId:guid}")]
    [EaTool.Api.Filters.RequireTenantManagement]
    public async Task<IActionResult> RemoveTeamMember(Guid teamId, Guid userId, CancellationToken ct)
    {
        var membership = await _db.TeamMembers.SingleOrDefaultAsync(
            m => m.TeamId == teamId && m.UserId == userId, ct);
        if (membership is null)
        {
            return NotFound(new { message = "Team membership not found." });
        }

        var associatedProjectIds = await _accessService.GetProjectIdsAssociatedWithTeamAsync(teamId, ct);

        _db.TeamMembers.Remove(membership);
        await _db.SaveChangesAsync(ct);

        if (associatedProjectIds.Count > 0)
        {
            await _accessService.SyncUserSignalRAccessAsync(userId, associatedProjectIds, _notifier, ct);
        }

        return NoContent();
    }

    // -------------------------------------------------------------------------
    // Team Invitations (Transactional Outbox)
    // -------------------------------------------------------------------------

    [HttpGet("teams/{teamId:guid}/invitations")]
    [HttpGet("~/api/tenants/{tenantId:guid}/teams/{teamId:guid}/invitations")]
    [EaTool.Api.Filters.RequireTenantManagement]
    public async Task<ActionResult<IReadOnlyList<AdminInvitationDto>>> GetTeamInvitations(Guid teamId, CancellationToken ct)
    {
        var team = await _db.Teams.AsNoTracking().SingleOrDefaultAsync(t => t.Id == teamId, ct);
        if (team is null)
        {
            return NotFound(new { message = "Team not found." });
        }

        var now = DateTime.UtcNow;
        var invitations = await _db.UserInvitations
            .AsNoTracking()
            .Where(i => i.TeamId == teamId)
            .OrderByDescending(i => i.CreatedAt)
            .ToListAsync(ct);

        var dtos = invitations
            .Select(i => TeamInvitationService.ToDto(i, team.Name, now))
            .ToList();

        return Ok(dtos);
    }

    [HttpPost("teams/{teamId:guid}/invitations")]
    [HttpPost("~/api/tenants/{tenantId:guid}/teams/{teamId:guid}/invitations")]
    [EaTool.Api.Filters.RequireTenantManagement]
    public async Task<ActionResult<AdminInvitationDto>> CreateTeamInvitation(
        Guid teamId,
        [FromBody] CreateInvitationRequest request,
        [FromServices] TeamInvitationService invitations,
        CancellationToken ct)
    {
        var result = await invitations.CreateAsync(GetCurrentUserId(), teamId, request, ct);
        if (result.Invitation is not null) return StatusCode(result.Status, result.Invitation);
        if (result.Status == 401) return Unauthorized();
        return StatusCode(result.Status, new { message = result.Error });
    }

    [HttpDelete("invitations/{invitationId:guid}")]
    [HttpDelete("~/api/tenants/{tenantId:guid}/invitations/{invitationId:guid}")]
    [EaTool.Api.Filters.RequireTenantManagement]
    public async Task<IActionResult> RevokeInvitation(Guid invitationId, CancellationToken ct)
    {
        var invitation = await _db.UserInvitations.SingleOrDefaultAsync(i => i.Id == invitationId, ct);
        if (invitation is null)
        {
            return NotFound(new { message = "Invitation not found." });
        }

        if (invitation.AcceptedAt is not null)
        {
            return Conflict(new { message = "Cannot revoke an invitation that has already been accepted." });
        }

        if (invitation.RevokedAt is null)
        {
            invitation.RevokedAt = DateTime.UtcNow;
            await _db.SaveChangesAsync(ct);
        }

        return NoContent();
    }

    // -------------------------------------------------------------------------
    // Users
    // -------------------------------------------------------------------------

    [Authorize(Policy = AuthorizationPolicies.SuperAdmin)]
    [HttpGet("users")]
    public async Task<ActionResult<IReadOnlyList<AdminUserDto>>> GetUsers(CancellationToken ct)
    {
        var users = await _db.Users
            .AsNoTracking()
            .IgnoreQueryFilters()
            .Include(u => u.TeamMemberships)
            .ThenInclude(m => m.Team)
            .OrderBy(u => u.DisplayName)
            .ToListAsync(ct);

        var tenantNames = await _db.Tenants
            .AsNoTracking()
            .ToDictionaryAsync(t => t.Id, t => t.Name, ct);

        var tenantMembershipsByUser = (await _db.TenantMemberships
                .AsNoTracking()
                .ToListAsync(ct))
            .GroupBy(m => m.UserId)
            .ToDictionary(g => g.Key, g => (IReadOnlyList<TenantMembership>)g.ToList());

        var dtos = users
            .Select(u => ToAdminUserDto(
                u,
                tenantNames,
                tenantMembershipsByUser.GetValueOrDefault(u.Id, Array.Empty<TenantMembership>())))
            .ToList();
        return Ok(dtos);
    }

    [Authorize(Policy = AuthorizationPolicies.SuperAdmin)]
    [HttpPost("users")]
    public async Task<ActionResult<AdminUserDto>> CreateUser([FromBody] CreateUserRequest request, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(request.Email) || !request.Email.Contains('@'))
        {
            return BadRequest(new { message = "A valid email address is required." });
        }

        if (string.IsNullOrWhiteSpace(request.DisplayName))
        {
            return BadRequest(new { message = "Display name is required." });
        }

        if (string.IsNullOrWhiteSpace(request.Password) || request.Password.Length < 8)
        {
            return BadRequest(new { message = "Password must be at least 8 characters long." });
        }

        var normalizedEmail = request.Email.Trim().ToLowerInvariant();
        if (await _db.Users.AnyAsync(u => u.Email == normalizedEmail, ct))
        {
            return Conflict(new { message = "A user with this email already exists." });
        }

        Team? initialTeam = null;
        var initialRole = request.InitialTeamRole ?? TeamRoles.Viewer;
        if (request.InitialTeamId.HasValue)
        {
            if (!TeamRoles.IsValid(initialRole))
            {
                return BadRequest(new { message = $"Invalid role '{initialRole}'." });
            }

            initialTeam = await _db.Teams.AsNoTracking().SingleOrDefaultAsync(t => t.Id == request.InitialTeamId.Value, ct);
            if (initialTeam is null)
            {
                return BadRequest(new { message = "Initial team not found." });
            }
        }

        var user = new AppUser
        {
            Id = Guid.NewGuid(),
            Email = normalizedEmail,
            DisplayName = request.DisplayName.Trim(),
            IsSuperAdmin = request.IsSuperAdmin,
            IsActive = true,
            CreatedAt = DateTime.UtcNow
        };
        user.PasswordHash = _passwordHasher.HashPassword(user, request.Password);

        _db.Users.Add(user);

        if (initialTeam is not null)
        {
            var memberTenantId = await _db.EnsureTenantMembershipAsync(initialTeam.Id, user.Id, ct);
            _db.TeamMembers.Add(new TeamMember
            {
                TenantId = memberTenantId,
                TeamId = initialTeam.Id,
                UserId = user.Id,
                Role = initialRole,
                CreatedAt = DateTime.UtcNow
            });
        }

        await _db.SaveChangesAsync(ct);

        var memberships = initialTeam is not null
            ? new List<UserTeamMembershipDto> { new(initialTeam.Id, initialTeam.Name, initialRole) }
            : new List<UserTeamMembershipDto>();

        var initialTenantName = initialTeam is not null
            ? await _db.Tenants.AsNoTracking()
                .Where(t => t.Id == initialTeam.TenantId)
                .Select(t => t.Name)
                .SingleOrDefaultAsync(ct) ?? string.Empty
            : string.Empty;

        var tenants = initialTeam is not null
            ? new List<AdminUserTenantDto> { new(initialTeam.TenantId, initialTenantName, false) }
            : new List<AdminUserTenantDto>();

        var teamMemberships = initialTeam is not null
            ? new List<AdminUserTeamMembershipDto> { new(initialTeam.Id, initialTeam.Name, initialRole, initialTeam.TenantId, initialTenantName) }
            : new List<AdminUserTeamMembershipDto>();

        var dto = new AdminUserDto(
            user.Id,
            user.Email,
            user.DisplayName,
            user.IsSuperAdmin,
            user.IsActive,
            user.CreatedAt,
            memberships,
            tenants,
            teamMemberships);

        return StatusCode(StatusCodes.Status201Created, dto);
    }

    [Authorize(Policy = AuthorizationPolicies.SuperAdmin)]
    [HttpPatch("users/{userId:guid}")]
    public async Task<ActionResult<AdminUserDto>> UpdateUser(
        Guid userId,
        [FromBody] UpdateUserRequest request,
        CancellationToken ct)
    {
        var user = await _db.Users
            .IgnoreQueryFilters()
            .Include(u => u.TeamMemberships)
            .ThenInclude(m => m.Team)
            .SingleOrDefaultAsync(u => u.Id == userId, ct);

        if (user is null)
        {
            return NotFound(new { message = "User not found." });
        }

        var willRemoveSuperAdmin =
            (request.IsSuperAdmin.HasValue && !request.IsSuperAdmin.Value && user.IsSuperAdmin) ||
            (request.IsActive.HasValue && !request.IsActive.Value && user.IsSuperAdmin && user.IsActive);

        if (willRemoveSuperAdmin)
        {
            var otherActiveSuperAdmins = await _db.Users.CountAsync(
                u => u.Id != userId && u.IsSuperAdmin && u.IsActive, ct);
            if (otherActiveSuperAdmins == 0)
            {
                return Conflict(new { message = "Cannot deactivate or demote the last active Super Admin." });
            }
        }

        if (request.DisplayName is not null)
        {
            if (string.IsNullOrWhiteSpace(request.DisplayName))
            {
                return BadRequest(new { message = "Display name cannot be empty." });
            }

            user.DisplayName = request.DisplayName.Trim();
        }

        if (request.IsSuperAdmin.HasValue)
        {
            user.IsSuperAdmin = request.IsSuperAdmin.Value;
        }

        var deactivated = false;
        if (request.IsActive.HasValue)
        {
            deactivated = user.IsActive && !request.IsActive.Value;
            user.IsActive = request.IsActive.Value;
        }

        var passwordChanged = false;
        if (request.NewPassword is not null)
        {
            if (request.NewPassword.Length < 8)
            {
                return BadRequest(new { message = "Password must be at least 8 characters long." });
            }

            user.PasswordHash = _passwordHasher.HashPassword(user, request.NewPassword);
            passwordChanged = true;
        }

        if (deactivated)
        {
            var now = _timeProvider.GetUtcNow().UtcDateTime;
            var adminId = GetCurrentUserId();
            var activePats = await _db.PersonalAccessTokens
                .Where(t => t.UserId == user.Id && t.RevokedAt == null)
                .ToListAsync(ct);
            foreach (var pat in activePats)
            {
                pat.RevokedAt = now;
                pat.RevokedByUserId = adminId == Guid.Empty ? null : adminId;
            }
        }

        await _db.SaveChangesAsync(ct);

        if (deactivated || passwordChanged)
        {
            await _authSessionService.RevokeAllUserSessionsAsync(user.Id, _timeProvider.GetUtcNow().UtcDateTime, ct);
            await _notifier.RevokeUserAccessAsync(user.Id, projectIds: null, ct);
        }

        var tenantNames = await _db.Tenants
            .AsNoTracking()
            .ToDictionaryAsync(t => t.Id, t => t.Name, ct);
        var userTenantMemberships = await _db.TenantMemberships
            .AsNoTracking()
            .Where(m => m.UserId == user.Id)
            .ToListAsync(ct);

        return Ok(ToAdminUserDto(user, tenantNames, userTenantMemberships));
    }

    [Authorize(Policy = AuthorizationPolicies.SuperAdmin)]
    [HttpPost("users/{userId:guid}/send-password-reset")]
    public async Task<IActionResult> SendPasswordReset(Guid userId, CancellationToken ct)
    {
        var user = await _db.Users.AsNoTracking().SingleOrDefaultAsync(u => u.Id == userId, ct);
        if (user is null)
        {
            return NotFound(new { message = "User not found." });
        }

        if (!user.IsActive)
        {
            return Conflict(new { message = "Cannot send a password reset to a deactivated user." });
        }

        var now = DateTime.UtcNow;
        var expiresAt = now.AddHours(24);
        var rawToken = InvitationTokenHelper.GenerateRawToken();
        var tokenHash = InvitationTokenHelper.ComputeHash(rawToken);

        await using var tx = await _db.Database.BeginTransactionAsync(ct);

        var oldTokens = await _db.PasswordResetTokens
            .Where(t => t.UserId == user.Id && t.UsedAt == null)
            .ToListAsync(ct);
        foreach (var old in oldTokens)
        {
            old.UsedAt = now;
        }

        _db.PasswordResetTokens.Add(new PasswordResetToken
        {
            Id = Guid.NewGuid(),
            UserId = user.Id,
            TokenHash = tokenHash,
            ExpiresAt = expiresAt,
            CreatedAt = now
        });

        _emailOutbox.EnqueuePasswordReset(_db, user.Email, user.DisplayName, rawToken, expiresAt);

        await _db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);

        _emailOutbox.NotifyWorker();

        return Ok(new { message = $"Password reset email queued for '{user.Email}'." });
    }

    // -------------------------------------------------------------------------
    // AI Multi-Provider & Model Configuration (OpenAI, Anthropic, Gemini)
    // -------------------------------------------------------------------------

    [Authorize(Policy = AuthorizationPolicies.SuperAdmin)]
    [HttpGet("ai/providers")]
    public async Task<ActionResult<IReadOnlyList<AdminAiProviderConfigDto>>> GetAiProviders(CancellationToken ct)
    {
        var configs = await _db.AiProviderConfigs
            .AsNoTracking()
            .Include(c => c.EnabledModels)
            .ToListAsync(ct);

        var byProvider = configs.ToDictionary(c => c.Provider, StringComparer.OrdinalIgnoreCase);
        var result = AiProviders.All
            .Select(p => byProvider.TryGetValue(p, out var cfg)
                ? ToAdminAiProviderDto(cfg)
                : new AdminAiProviderConfigDto(
                    Provider: p,
                    DisplayName: AiProviders.GetDisplayName(p),
                    HasApiKey: false,
                    ApiKeyHint: string.Empty,
                    IsEnabled: false,
                    UpdatedAt: null,
                    AvailableModels: Array.Empty<DiscoveredAiModelDto>(),
                    EnabledModels: Array.Empty<AdminAiEnabledModelDto>()))
            .ToList();

        return Ok(result);
    }

    [Authorize(Policy = AuthorizationPolicies.SuperAdmin)]
    [HttpPut("ai/providers/{provider}")]
    public async Task<ActionResult<AdminAiProviderConfigDto>> UpsertAiProvider(
        string provider,
        [FromBody] UpsertAiProviderRequest request,
        CancellationToken ct)
    {
        var normalized = AiProviders.Normalize(provider);
        if (normalized is null)
        {
            return BadRequest(new { message = $"Unbekannter KI-Provider '{provider}'. Erlaubt: OpenAI, Anthropic, Gemini." });
        }

        var existing = await _db.AiProviderConfigs
            .Include(c => c.EnabledModels)
            .SingleOrDefaultAsync(c => c.Provider == normalized, ct);

        var newKeyProvided = !string.IsNullOrWhiteSpace(request.ApiKey);
        if (!newKeyProvided && existing is null)
        {
            return BadRequest(new { message = "Bitte einen API-Key für den KI-Provider eingeben." });
        }

        string effectivePlainKey;
        if (newKeyProvided)
        {
            effectivePlainKey = request.ApiKey!.Trim();
        }
        else
        {
            effectivePlainKey = _secretProtector.Unprotect(existing!.EncryptedApiKey);
        }

        IReadOnlyList<DiscoveredAiModelDto>? discoveredModels = null;
        if (newKeyProvided)
        {
            try
            {
                discoveredModels = await _aiModelCatalog.FetchAvailableModelsAsync(normalized, effectivePlainKey, ct);
            }
            catch (Exception ex) when (ex is InvalidOperationException or ArgumentException or HttpRequestException or TaskCanceledException)
            {
                return BadRequest(new { message = ex.Message });
            }
        }

        var now = DateTime.UtcNow;
        if (existing is null)
        {
            existing = new AiProviderConfig
            {
                Id = Guid.NewGuid(),
                Provider = normalized,
                EncryptedApiKey = _secretProtector.Protect(effectivePlainKey),
                ApiKeyHint = AiSecretProtector.BuildKeyHint(effectivePlainKey),
                IsEnabled = request.IsEnabled ?? true,
                CachedModelsJson = discoveredModels is not null
                    ? JsonSerializer.Serialize(discoveredModels, AiJsonOptions)
                    : null,
                UpdatedAt = now
            };
            _db.AiProviderConfigs.Add(existing);
        }
        else
        {
            if (newKeyProvided)
            {
                existing.EncryptedApiKey = _secretProtector.Protect(effectivePlainKey);
                existing.ApiKeyHint = AiSecretProtector.BuildKeyHint(effectivePlainKey);
                existing.CachedModelsJson = JsonSerializer.Serialize(discoveredModels, AiJsonOptions);
            }

            if (request.IsEnabled.HasValue)
            {
                existing.IsEnabled = request.IsEnabled.Value;
            }

            existing.UpdatedAt = now;
        }

        await _db.SaveChangesAsync(ct);
        _aiClientProvider.InvalidateProviderCache(normalized);

        return Ok(ToAdminAiProviderDto(existing));
    }

    [Authorize(Policy = AuthorizationPolicies.SuperAdmin)]
    [HttpPost("ai/providers/{provider}/refresh-models")]
    public async Task<ActionResult<AdminAiProviderConfigDto>> RefreshAiProviderModels(
        string provider,
        CancellationToken ct)
    {
        var normalized = AiProviders.Normalize(provider);
        if (normalized is null)
        {
            return BadRequest(new { message = $"Unbekannter KI-Provider '{provider}'." });
        }

        var config = await _db.AiProviderConfigs
            .Include(c => c.EnabledModels)
            .SingleOrDefaultAsync(c => c.Provider == normalized, ct);

        if (config is null || string.IsNullOrWhiteSpace(config.EncryptedApiKey))
        {
            return NotFound(new { message = $"Für '{normalized}' ist noch kein API-Key hinterlegt." });
        }

        var plainKey = _secretProtector.Unprotect(config.EncryptedApiKey);
        IReadOnlyList<DiscoveredAiModelDto> discovered;
        try
        {
            discovered = await _aiModelCatalog.FetchAvailableModelsAsync(normalized, plainKey, ct);
        }
        catch (Exception ex) when (ex is InvalidOperationException or ArgumentException or HttpRequestException or TaskCanceledException)
        {
            return BadRequest(new { message = ex.Message });
        }

        config.CachedModelsJson = JsonSerializer.Serialize(discovered, AiJsonOptions);
        config.UpdatedAt = DateTime.UtcNow;
        await _db.SaveChangesAsync(ct);

        return Ok(ToAdminAiProviderDto(config));
    }

    [Authorize(Policy = AuthorizationPolicies.SuperAdmin)]
    [HttpPut("ai/providers/{provider}/models")]
    public async Task<ActionResult<AdminAiProviderConfigDto>> UpdateAiProviderModels(
        string provider,
        [FromBody] UpdateAiProviderModelsRequest request,
        CancellationToken ct)
    {
        var normalized = AiProviders.Normalize(provider);
        if (normalized is null)
        {
            return BadRequest(new { message = $"Unbekannter KI-Provider '{provider}'." });
        }

        var config = await _db.AiProviderConfigs
            .Include(c => c.EnabledModels)
            .SingleOrDefaultAsync(c => c.Provider == normalized, ct);

        if (config is null || string.IsNullOrWhiteSpace(config.EncryptedApiKey))
        {
            return NotFound(new { message = $"Für '{normalized}' ist noch kein API-Key hinterlegt." });
        }

        var incoming = (request.Models ?? Array.Empty<EnableAiModelInput>())
            .Where(m => !string.IsNullOrWhiteSpace(m.ModelId))
            .DistinctBy(m => m.ModelId.Trim(), StringComparer.OrdinalIgnoreCase)
            .ToList();

        var existingDefaultModelId = config.EnabledModels.FirstOrDefault(m => m.IsDefault)?.ModelId;
        var hasOtherProviderDefault = await _db.AiEnabledModels
            .AnyAsync(m => m.ProviderConfigId != config.Id && m.IsDefault, ct);

        _db.AiEnabledModels.RemoveRange(config.EnabledModels);
        config.EnabledModels.Clear();

        var now = DateTime.UtcNow;
        var sort = 0;
        foreach (var item in incoming)
        {
            var trimmedId = item.ModelId.Trim();
            var displayName = string.IsNullOrWhiteSpace(item.DisplayName) ? trimmedId : item.DisplayName.Trim();
            var modelEntity = new AiEnabledModel
            {
                Id = Guid.NewGuid(),
                ProviderConfigId = config.Id,
                Provider = normalized,
                ModelId = trimmedId,
                DisplayName = displayName,
                SupportsThinking = item.SupportsThinking,
                IsDefault = existingDefaultModelId is not null &&
                            trimmedId.Equals(existingDefaultModelId, StringComparison.OrdinalIgnoreCase),
                SortOrder = sort++,
                CreatedAt = now
            };
            config.EnabledModels.Add(modelEntity);
            _db.AiEnabledModels.Add(modelEntity);
        }

        // Ensure there is always a default model if any enabled models exist
        if (!hasOtherProviderDefault && config.EnabledModels.Count > 0 && !config.EnabledModels.Any(m => m.IsDefault))
        {
            config.EnabledModels.First().IsDefault = true;
        }

        config.UpdatedAt = now;
        await _db.SaveChangesAsync(ct);

        // If we removed the global default and another provider has models, promote the first remaining one
        var anyDefault = await _db.AiEnabledModels.AnyAsync(m => m.IsDefault, ct);
        if (!anyDefault)
        {
            var firstOther = await _db.AiEnabledModels
                .OrderBy(m => m.Provider)
                .ThenBy(m => m.SortOrder)
                .FirstOrDefaultAsync(ct);
            if (firstOther is not null)
            {
                firstOther.IsDefault = true;
                await _db.SaveChangesAsync(ct);
            }
        }

        _aiClientProvider.InvalidateProviderCache(normalized);
        return Ok(ToAdminAiProviderDto(config));
    }

    [Authorize(Policy = AuthorizationPolicies.SuperAdmin)]
    [HttpPut("ai/default-model")]
    public async Task<IActionResult> SetDefaultAiModel(
        [FromBody] SetDefaultAiModelRequest request,
        CancellationToken ct)
    {
        var normalized = AiProviders.Normalize(request.Provider);
        if (normalized is null || string.IsNullOrWhiteSpace(request.ModelId))
        {
            return BadRequest(new { message = "Provider und ModelId sind erforderlich." });
        }

        var allModels = await _db.AiEnabledModels.ToListAsync(ct);
        var target = allModels.FirstOrDefault(m =>
            m.Provider.Equals(normalized, StringComparison.OrdinalIgnoreCase) &&
            m.ModelId.Equals(request.ModelId.Trim(), StringComparison.OrdinalIgnoreCase));

        if (target is null)
        {
            return NotFound(new { message = "Das ausgewählte Modell ist nicht aktiviert." });
        }

        foreach (var m in allModels)
        {
            m.IsDefault = m.Id == target.Id;
        }

        await _db.SaveChangesAsync(ct);
        return Ok(new { provider = target.Provider, modelId = target.ModelId });
    }

    [Authorize(Policy = AuthorizationPolicies.SuperAdmin)]
    [HttpDelete("ai/providers/{provider}")]
    public async Task<IActionResult> DeleteAiProvider(string provider, CancellationToken ct)
    {
        var normalized = AiProviders.Normalize(provider);
        if (normalized is null)
        {
            return BadRequest(new { message = $"Unbekannter KI-Provider '{provider}'." });
        }

        var config = await _db.AiProviderConfigs
            .Include(c => c.EnabledModels)
            .SingleOrDefaultAsync(c => c.Provider == normalized, ct);

        if (config is null)
        {
            return NoContent();
        }

        _db.AiProviderConfigs.Remove(config);
        await _db.SaveChangesAsync(ct);

        // Ensure another enabled model becomes default if the deleted provider held the default
        var anyDefault = await _db.AiEnabledModels.AnyAsync(m => m.IsDefault, ct);
        if (!anyDefault)
        {
            var nextDefault = await _db.AiEnabledModels
                .OrderBy(m => m.Provider)
                .ThenBy(m => m.SortOrder)
                .FirstOrDefaultAsync(ct);
            if (nextDefault is not null)
            {
                nextDefault.IsDefault = true;
                await _db.SaveChangesAsync(ct);
            }
        }

        _aiClientProvider.InvalidateProviderCache(normalized);
        return NoContent();
    }

    // -------------------------------------------------------------------------
    // MCP Personal Access Tokens (SuperAdmin oversight & revocation)
    // -------------------------------------------------------------------------

    [Authorize(Policy = AuthorizationPolicies.SuperAdmin)]
    [HttpGet("mcp-tokens")]
    public async Task<ActionResult<IReadOnlyList<AdminPersonalAccessTokenDto>>> GetMcpTokens(
        [FromQuery] Guid? userId,
        CancellationToken ct)
    {
        var now = _timeProvider.GetUtcNow().UtcDateTime;

        var query = _db.PersonalAccessTokens
            .AsNoTracking()
            .IgnoreQueryFilters()
            .Include(t => t.User)
            .Include(t => t.ScopedProject)
            .AsQueryable();

        if (userId.HasValue)
        {
            query = query.Where(t => t.UserId == userId.Value);
        }

        var tokens = await query
            .OrderByDescending(t => t.RevokedAt == null)
            .ThenByDescending(t => t.CreatedAt)
            .ToListAsync(ct);

        var tenantNames = await _db.Tenants
            .AsNoTracking()
            .ToDictionaryAsync(t => t.Id, t => t.Name, ct);

        var dtos = tokens.Select(t => new AdminPersonalAccessTokenDto(
            Id: t.Id,
            UserId: t.UserId,
            UserDisplayName: t.User?.DisplayName ?? "Unbekannt",
            UserEmail: t.User?.Email ?? string.Empty,
            UserIsActive: t.User?.IsActive ?? false,
            Name: t.Name,
            TokenHint: t.TokenHint,
            Scopes: McpScopes.ParseCsv(t.Scopes),
            ScopedProjectId: t.ScopedProjectId,
            ScopedProjectName: t.ScopedProject?.Name,
            CreatedAt: t.CreatedAt,
            ExpiresAt: t.ExpiresAt,
            LastUsedAt: t.LastUsedAt,
            RevokedAt: t.RevokedAt,
            Status: PersonalAccessTokenHelper.GetStatus(t, now),
            TenantId: t.TenantId,
            TenantName: tenantNames.GetValueOrDefault(t.TenantId, string.Empty))).ToList();

        return Ok(dtos);
    }

    [Authorize(Policy = AuthorizationPolicies.SuperAdmin)]
    [HttpDelete("mcp-tokens/{tokenId:guid}")]
    public async Task<IActionResult> RevokeMcpToken(Guid tokenId, CancellationToken ct)
    {
        var token = await _db.PersonalAccessTokens.SingleOrDefaultAsync(t => t.Id == tokenId, ct);
        if (token is null)
        {
            return NotFound(new { message = "Token not found." });
        }

        if (token.RevokedAt is null)
        {
            var adminId = GetCurrentUserId();
            token.RevokedAt = _timeProvider.GetUtcNow().UtcDateTime;
            token.RevokedByUserId = adminId == Guid.Empty ? null : adminId;
            await _db.SaveChangesAsync(ct);
        }

        return NoContent();
    }

    private static AdminAiProviderConfigDto ToAdminAiProviderDto(AiProviderConfig config)
    {
        IReadOnlyList<DiscoveredAiModelDto> available = Array.Empty<DiscoveredAiModelDto>();
        if (!string.IsNullOrWhiteSpace(config.CachedModelsJson))
        {
            try
            {
                available = JsonSerializer.Deserialize<List<DiscoveredAiModelDto>>(config.CachedModelsJson, AiJsonOptions)
                            ?? (IReadOnlyList<DiscoveredAiModelDto>)Array.Empty<DiscoveredAiModelDto>();
            }
            catch
            {
                available = Array.Empty<DiscoveredAiModelDto>();
            }
        }

        var enabled = config.EnabledModels
            .OrderBy(m => m.SortOrder)
            .ThenBy(m => m.DisplayName)
            .Select(m => new AdminAiEnabledModelDto(
                m.Id,
                m.Provider,
                m.ModelId,
                m.DisplayName,
                m.SupportsThinking,
                m.IsDefault,
                m.SortOrder))
            .ToList();

        return new AdminAiProviderConfigDto(
            Provider: config.Provider,
            DisplayName: AiProviders.GetDisplayName(config.Provider),
            HasApiKey: !string.IsNullOrWhiteSpace(config.EncryptedApiKey),
            ApiKeyHint: config.ApiKeyHint,
            IsEnabled: config.IsEnabled,
            UpdatedAt: config.UpdatedAt,
            AvailableModels: available,
            EnabledModels: enabled);
    }

    private Guid GetCurrentUserId()
    {
        var idStr = User.FindFirstValue(ClaimTypes.NameIdentifier) ?? User.FindFirstValue("sub");
        return Guid.TryParse(idStr, out var id) ? id : Guid.Empty;
    }

    private static AdminUserDto ToAdminUserDto(
        AppUser user,
        IReadOnlyDictionary<Guid, string> tenantNames,
        IReadOnlyList<TenantMembership> tenantMemberships)
    {
        var memberships = user.TeamMemberships
            .Where(m => m.Team is not null)
            .OrderBy(m => m.Team!.Name, StringComparer.OrdinalIgnoreCase)
            .Select(m => new UserTeamMembershipDto(m.TeamId, m.Team!.Name, m.Role))
            .ToList();

        var tenants = tenantMemberships
            .Select(tm => new AdminUserTenantDto(
                tm.TenantId,
                tenantNames.GetValueOrDefault(tm.TenantId, string.Empty),
                tm.IsTenantAdmin))
            .OrderBy(t => t.TenantName, StringComparer.OrdinalIgnoreCase)
            .ToList();

        var teamMemberships = user.TeamMemberships
            .Where(m => m.Team is not null)
            .Select(m => new AdminUserTeamMembershipDto(
                m.TeamId,
                m.Team!.Name,
                m.Role,
                m.Team.TenantId,
                tenantNames.GetValueOrDefault(m.Team.TenantId, string.Empty)))
            .OrderBy(m => m.TenantName, StringComparer.OrdinalIgnoreCase)
            .ThenBy(m => m.TeamName, StringComparer.OrdinalIgnoreCase)
            .ToList();

        return new AdminUserDto(
            user.Id,
            user.Email,
            user.DisplayName,
            user.IsSuperAdmin,
            user.IsActive,
            user.CreatedAt,
            memberships,
            tenants,
            teamMemberships);
    }

}
