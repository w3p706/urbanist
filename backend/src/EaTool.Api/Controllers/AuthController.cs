using System.Security.Claims;
using EaTool.Api.Contracts;
using EaTool.Api.Data;
using EaTool.Api.Domain;
using EaTool.Api.Services;
using EaTool.Api.Services.Email;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace EaTool.Api.Controllers;

[ApiController]
[Route("api/auth")]
public sealed class AuthController : ControllerBase
{
    private readonly EaToolDbContext _db;
    private readonly IPasswordHasher<AppUser> _passwordHasher;
    private readonly JwtTokenService _jwtTokenService;
    private readonly EmailOutboxService _emailOutbox;

    public AuthController(
        EaToolDbContext db,
        IPasswordHasher<AppUser> passwordHasher,
        JwtTokenService jwtTokenService,
        EmailOutboxService emailOutbox)
    {
        _db = db;
        _passwordHasher = passwordHasher;
        _jwtTokenService = jwtTokenService;
        _emailOutbox = emailOutbox;
    }

    [HttpPost("login")]
    [AllowAnonymous]
    public async Task<ActionResult<AuthResponse>> Login([FromBody] LoginRequest request, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(request.Email) || string.IsNullOrEmpty(request.Password))
        {
            return BadRequest(new { message = "Email and password are required." });
        }

        var normalizedEmail = request.Email.Trim().ToLowerInvariant();
        var user = await _db.Users
            .AsNoTracking()
            .Include(u => u.TeamMemberships)
            .ThenInclude(m => m.Team)
            .SingleOrDefaultAsync(u => u.Email == normalizedEmail, ct);

        if (user is null)
        {
            return Unauthorized(new { message = "Invalid email or password." });
        }

        if (!user.IsActive)
        {
            return Unauthorized(new { message = "This user account has been deactivated." });
        }

        var verification = _passwordHasher.VerifyHashedPassword(user, user.PasswordHash, request.Password);
        if (verification == PasswordVerificationResult.Failed)
        {
            return Unauthorized(new { message = "Invalid email or password." });
        }

        var token = _jwtTokenService.GenerateToken(user);
        var refreshToken = _jwtTokenService.GenerateRefreshToken(user);
        return Ok(new AuthResponse(token, user.ToDto(), refreshToken));
    }

    [HttpPost("refresh")]
    [AllowAnonymous]
    public async Task<ActionResult<AuthResponse>> Refresh([FromBody] RefreshTokenRequest? request, CancellationToken ct)
    {
        if (request is null || !_jwtTokenService.TryValidateRefreshToken(request.RefreshToken, out var userId, out var passwordFingerprint))
        {
            return Unauthorized(new { message = "Deine Sitzung ist abgelaufen. Bitte melde dich erneut an." });
        }

        var user = await _db.Users
            .AsNoTracking()
            .Include(u => u.TeamMemberships)
            .ThenInclude(m => m.Team)
            .SingleOrDefaultAsync(u => u.Id == userId, ct);

        if (user is null || !user.IsActive)
        {
            return Unauthorized(new { message = "Dieses Benutzerkonto ist nicht aktiv." });
        }

        var expectedFingerprint = JwtTokenService.ComputePasswordFingerprint(user.PasswordHash);
        if (!string.Equals(passwordFingerprint, expectedFingerprint, StringComparison.Ordinal))
        {
            return Unauthorized(new { message = "Deine Sitzung ist abgelaufen. Bitte melde dich erneut an." });
        }

        var token = _jwtTokenService.GenerateToken(user);
        var refreshToken = _jwtTokenService.GenerateRefreshToken(user);
        return Ok(new AuthResponse(token, user.ToDto(), refreshToken));
    }

    [HttpGet("me")]
    [Authorize]
    public async Task<ActionResult<UserDto>> Me(CancellationToken ct)
    {
        var userIdStr = User.FindFirstValue(ClaimTypes.NameIdentifier) ?? User.FindFirstValue("sub");
        if (!Guid.TryParse(userIdStr, out var userId))
        {
            return Unauthorized();
        }

        var user = await _db.Users
            .AsNoTracking()
            .Include(u => u.TeamMemberships)
            .ThenInclude(m => m.Team)
            .SingleOrDefaultAsync(u => u.Id == userId, ct);

        if (user is null || !user.IsActive)
        {
            return Unauthorized();
        }

        return Ok(user.ToDto());
    }

    /// <summary>
    /// Personal preferences. Lives under <c>/api/auth</c> (not <c>/api/me</c>) because it belongs to the person, not to a tenant,
    /// so no active tenant is required. No SignalR broadcast: the value is private to the user.
    /// </summary>
    [HttpPut("preferences")]
    [Authorize]
    public async Task<ActionResult<UserDto>> UpdatePreferences([FromBody] UpdateMyPreferencesRequest request, CancellationToken ct)
    {
        var userIdStr = User.FindFirstValue(ClaimTypes.NameIdentifier) ?? User.FindFirstValue("sub");
        if (!Guid.TryParse(userIdStr, out var userId))
        {
            return Unauthorized();
        }

        if (!AiAudiences.IsValid(request.AiAudience))
        {
            return BadRequest(new { message = "Unbekannte KI-Zielgruppe." });
        }

        var user = await _db.Users
            .Include(u => u.TeamMemberships)
            .ThenInclude(m => m.Team)
            .SingleOrDefaultAsync(u => u.Id == userId, ct);

        if (user is null || !user.IsActive)
        {
            return Unauthorized();
        }

        user.AiAudience = request.AiAudience;
        await _db.SaveChangesAsync(ct);
        return Ok(user.ToDto());
    }

    [HttpPost("forgot-password")]
    [AllowAnonymous]
    public async Task<IActionResult> ForgotPassword([FromBody] ForgotPasswordRequest request, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(request.Email) || !request.Email.Contains('@'))
        {
            return BadRequest(new { message = "A valid email address is required." });
        }

        var normalizedEmail = request.Email.Trim().ToLowerInvariant();
        var user = await _db.Users.AsNoTracking().SingleOrDefaultAsync(u => u.Email == normalizedEmail, ct);

        // Always return 200 OK to prevent email enumeration
        if (user is not null && user.IsActive)
        {
            var now = DateTime.UtcNow;
            var expiresAt = now.AddHours(1);
            var rawToken = InvitationTokenHelper.GenerateRawToken();
            var tokenHash = InvitationTokenHelper.ComputeHash(rawToken);

            await using var tx = await _db.Database.BeginTransactionAsync(ct);

            // Invalidate any previous unused reset tokens for this user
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
        }

        return Ok(new
        {
            message = "If an active account exists for this email address, a password reset link has been sent."
        });
    }

    [HttpGet("reset-password/inspect")]
    [AllowAnonymous]
    public async Task<ActionResult<ResetPasswordPreviewDto>> InspectResetToken([FromQuery] string? token, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(token))
        {
            return BadRequest(new { message = "Reset token is required." });
        }

        var tokenHash = InvitationTokenHelper.ComputeHash(token);
        var record = await _db.PasswordResetTokens
            .AsNoTracking()
            .Include(t => t.User)
            .SingleOrDefaultAsync(t => t.TokenHash == tokenHash, ct);

        var error = ValidateResetTokenState(record, DateTime.UtcNow);
        if (error is not null)
        {
            return error;
        }

        return Ok(new ResetPasswordPreviewDto(
            record!.User!.Email,
            record.User.DisplayName,
            record.ExpiresAt));
    }

    [HttpPost("reset-password")]
    [AllowAnonymous]
    public async Task<IActionResult> ResetPassword([FromBody] ResetPasswordRequest request, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(request.Token))
        {
            return BadRequest(new { message = "Reset token is required." });
        }

        if (string.IsNullOrWhiteSpace(request.NewPassword) || request.NewPassword.Length < 8)
        {
            return BadRequest(new { message = "Password must be at least 8 characters long." });
        }

        var now = DateTime.UtcNow;
        var tokenHash = InvitationTokenHelper.ComputeHash(request.Token);

        await using var tx = await _db.Database.BeginTransactionAsync(ct);

        var record = await _db.PasswordResetTokens
            .Include(t => t.User)
            .SingleOrDefaultAsync(t => t.TokenHash == tokenHash, ct);

        var error = ValidateResetTokenState(record, now);
        if (error is not null)
        {
            return error;
        }

        record!.User!.PasswordHash = _passwordHasher.HashPassword(record.User, request.NewPassword);
        record.UsedAt = now;

        await _db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);

        return Ok(new { message = "Password has been updated successfully." });
    }

    private static ActionResult? ValidateResetTokenState(PasswordResetToken? record, DateTime now)
    {
        if (record is null || record.User is null)
        {
            return new NotFoundObjectResult(new { message = "Password reset link is invalid." });
        }

        if (!record.User.IsActive)
        {
            return new ObjectResult(new { message = "This user account has been deactivated." })
            {
                StatusCode = StatusCodes.Status403Forbidden
            };
        }

        if (record.UsedAt is not null)
        {
            return new ObjectResult(new { message = "This password reset link has already been used." })
            {
                StatusCode = StatusCodes.Status410Gone
            };
        }

        if (record.ExpiresAt <= now)
        {
            return new ObjectResult(new { message = "This password reset link has expired." })
            {
                StatusCode = StatusCodes.Status410Gone
            };
        }

        return null;
    }
}
