using System.Security.Claims;
using EaTool.Api.Contracts;
using EaTool.Api.Data;
using EaTool.Api.Domain;
using EaTool.Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace EaTool.Api.Controllers;

[ApiController]
[Route("api/invitations")]
public sealed class InvitationsController : ControllerBase
{
    private readonly EaToolDbContext _db;
    private readonly IPasswordHasher<AppUser> _passwordHasher;
    private readonly AuthSessionService _authSessionService;
    private readonly ProjectAccessService _accessService;
    private readonly CollaborationNotifier _notifier;
    private readonly TimeProvider _timeProvider;

    public InvitationsController(
        EaToolDbContext db,
        IPasswordHasher<AppUser> passwordHasher,
        AuthSessionService authSessionService,
        ProjectAccessService accessService,
        CollaborationNotifier notifier,
        TimeProvider timeProvider)
    {
        _db = db;
        _passwordHasher = passwordHasher;
        _authSessionService = authSessionService;
        _accessService = accessService;
        _notifier = notifier;
        _timeProvider = timeProvider;
    }

    [HttpPost("inspect")]
    [AllowAnonymous]
    public async Task<ActionResult<InvitationPreviewDto>> Inspect([FromBody] InspectTokenRequest? request, CancellationToken ct)
    {
        Response.Headers.CacheControl = "no-store";

        var token = request?.Token;
        if (string.IsNullOrWhiteSpace(token))
        {
            return BadRequest(new { message = "Invitation token is required." });
        }

        var tokenHash = InvitationTokenHelper.ComputeHash(token);
        var invitation = await _db.UserInvitations
            .AsNoTracking()
            .Include(i => i.Team)
            .SingleOrDefaultAsync(i => i.TokenHash == tokenHash && _db.Tenants.Any(t => t.Id == i.Team!.TenantId && t.IsActive), ct);

        var validationError = ValidateInvitationState(invitation, _timeProvider.GetUtcNow().UtcDateTime);
        if (validationError is not null)
        {
            return validationError;
        }

        var userAlreadyExists = await _db.Users.AnyAsync(u => u.Email == invitation!.Email, ct);

        return Ok(new InvitationPreviewDto(
            invitation!.Email,
            invitation.TeamId,
            invitation.Team!.Name,
            invitation.Role,
            invitation.ExpiresAt,
            userAlreadyExists));
    }

    [HttpPost("accept")]
    [AllowAnonymous]
    public async Task<ActionResult<AuthResponse>> Accept([FromBody] AcceptInvitationRequest request, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(request.Token))
        {
            return BadRequest(new { message = "Invitation token is required." });
        }

        var now = _timeProvider.GetUtcNow().UtcDateTime;
        var tokenHash = InvitationTokenHelper.ComputeHash(request.Token);

        await using var tx = await _db.Database.BeginTransactionAsync(ct);

        var invitation = await _db.UserInvitations
            .Include(i => i.Team)
            .SingleOrDefaultAsync(i => i.TokenHash == tokenHash && _db.Tenants.Any(t => t.Id == i.Team!.TenantId && t.IsActive), ct);

        var validationError = ValidateInvitationState(invitation, now);
        if (validationError is not null)
        {
            return validationError;
        }

        var existingUser = await _db.Users
            .Include(u => u.TeamMemberships)
            .ThenInclude(m => m.Team)
            .SingleOrDefaultAsync(u => u.Email == invitation!.Email, ct);

        AppUser targetUser;
        if (existingUser is null)
        {
            if (string.IsNullOrWhiteSpace(request.DisplayName))
            {
                return BadRequest(new { message = "Display name is required to create your account." });
            }

            if (string.IsNullOrWhiteSpace(request.Password) || request.Password.Length < 8)
            {
                return BadRequest(new { message = "Password must be at least 8 characters long." });
            }

            targetUser = new AppUser
            {
                Id = Guid.NewGuid(),
                Email = invitation!.Email,
                DisplayName = request.DisplayName.Trim(),
                IsSuperAdmin = false,
                IsActive = true,
                CreatedAt = now
            };
            targetUser.PasswordHash = _passwordHasher.HashPassword(targetUser, request.Password);
            _db.Users.Add(targetUser);
        }
        else
        {
            if (!existingUser.IsActive)
            {
                return StatusCode(StatusCodes.Status403Forbidden, new { message = "This user account is deactivated." });
            }

            // Require either an authenticated session matching the invited email or password confirmation
            var authenticatedUserIdStr = User.FindFirstValue(ClaimTypes.NameIdentifier) ?? User.FindFirstValue("sub");
            var authenticatedAsSameUser = Guid.TryParse(authenticatedUserIdStr, out var authUid) && authUid == existingUser.Id;

            if (!authenticatedAsSameUser)
            {
                if (string.IsNullOrEmpty(request.Password))
                {
                    return Unauthorized(new { message = "Please enter your existing account password to accept this invitation." });
                }

                var verify = _passwordHasher.VerifyHashedPassword(existingUser, existingUser.PasswordHash, request.Password);
                if (verify == PasswordVerificationResult.Failed)
                {
                    return Unauthorized(new { message = "Invalid password for this account." });
                }
            }

            targetUser = existingUser;
        }

        var existingMembership = await _db.TeamMembers.SingleOrDefaultAsync(
            m => m.TeamId == invitation!.TeamId && m.UserId == targetUser.Id, ct);

        if (existingMembership is null)
        {
            var memberTenantId = await _db.EnsureTenantMembershipAsync(invitation!.TeamId, targetUser.Id, ct);
            _db.TeamMembers.Add(new TeamMember
            {
                TenantId = memberTenantId,
                TeamId = invitation!.TeamId,
                UserId = targetUser.Id,
                Role = invitation.Role,
                CreatedAt = now
            });
        }
        else
        {
            existingMembership.Role = invitation!.Role;
        }

        invitation!.AcceptedAt = now;

        await _db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);

        // Accepting an invitation can change an existing member's role: push it to open sessions.
        var associatedProjectIds = await _accessService.GetProjectIdsAssociatedWithTeamAsync(invitation.TeamId, ct);
        if (associatedProjectIds.Count > 0)
        {
            await _accessService.SyncUserSignalRAccessAsync(targetUser.Id, associatedProjectIds, _notifier, ct);
        }

        var reloadedUser = await _db.Users
            .AsNoTracking()
            .Include(u => u.TeamMemberships)
            .ThenInclude(m => m.Team)
            .SingleAsync(u => u.Id == targetUser.Id, ct);

        var (jwt, refreshToken, _) = await _authSessionService.CreateSessionAsync(reloadedUser, ct);
        return Ok(new AuthResponse(jwt, reloadedUser.ToDto(), refreshToken));
    }

    private static ActionResult? ValidateInvitationState(UserInvitation? invitation, DateTime now)
    {
        if (invitation is null || invitation.Team is null)
        {
            return new NotFoundObjectResult(new { message = "Invitation link is invalid." });
        }

        if (invitation.RevokedAt is not null)
        {
            return new ObjectResult(new { message = "This invitation has been revoked." })
            {
                StatusCode = StatusCodes.Status410Gone
            };
        }

        if (invitation.AcceptedAt is not null)
        {
            return new ObjectResult(new { message = "This invitation has already been accepted." })
            {
                StatusCode = StatusCodes.Status410Gone
            };
        }

        if (invitation.ExpiresAt <= now)
        {
            return new ObjectResult(new { message = "This invitation has expired." })
            {
                StatusCode = StatusCodes.Status410Gone
            };
        }

        return null;
    }
}
