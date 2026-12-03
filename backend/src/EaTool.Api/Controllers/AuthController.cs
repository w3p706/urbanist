using System.Globalization;
using System.Security.Claims;
using EaTool.Api.Contracts;
using EaTool.Api.Data;
using EaTool.Api.Domain;
using EaTool.Api.Services;
using EaTool.Api.Services.Email;
using EaTool.Api.Services.Security;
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
    private readonly AuthSessionService _authSessionService;
    private readonly EmailOutboxService _emailOutbox;
    private readonly CollaborationNotifier _notifier;
    private readonly TimeProvider _timeProvider;
    private readonly AuthRateLimiter _rateLimiter;
    private readonly JwtTokenService _jwtTokenService;
    private readonly SignalRTicketManager _hubTickets;

    public AuthController(
        EaToolDbContext db,
        IPasswordHasher<AppUser> passwordHasher,
        AuthSessionService authSessionService,
        EmailOutboxService emailOutbox,
        CollaborationNotifier notifier,
        TimeProvider timeProvider,
        AuthRateLimiter rateLimiter,
        JwtTokenService jwtTokenService,
        SignalRTicketManager hubTickets)
    {
        _db = db;
        _passwordHasher = passwordHasher;
        _authSessionService = authSessionService;
        _emailOutbox = emailOutbox;
        _notifier = notifier;
        _timeProvider = timeProvider;
        _rateLimiter = rateLimiter;
        _jwtTokenService = jwtTokenService;
        _hubTickets = hubTickets;
    }

    [HttpPost("login")]
    [AllowAnonymous]
    public async Task<ActionResult<AuthResponse>> Login([FromBody] LoginRequest request, CancellationToken ct)
    {
        var normalizedEmail = string.IsNullOrWhiteSpace(request.Email) ? null : request.Email.Trim().ToLowerInvariant();
        var rateCheck = _rateLimiter.TryAcquireLogin(HttpContext, normalizedEmail);
        if (!rateCheck.Allowed)
        {
            Response.Headers.RetryAfter = rateCheck.RetryAfterSeconds.ToString(CultureInfo.InvariantCulture);
            return StatusCode(
                StatusCodes.Status429TooManyRequests,
                new { message = "Zu viele Anmeldeversuche. Bitte warte einen Moment und versuche es erneut." });
        }

        if (normalizedEmail is null || string.IsNullOrEmpty(request.Password))
        {
            return BadRequest(new { message = "Email and password are required." });
        }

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

        var (token, refreshToken, _) = await _authSessionService.CreateSessionAsync(user, ct);
        return Ok(new AuthResponse(token, user.ToDto(), refreshToken));
    }

    [HttpPost("refresh")]
    [AllowAnonymous]
    public async Task<ActionResult<AuthResponse>> Refresh([FromBody] RefreshTokenRequest? request, CancellationToken ct)
    {
        var (status, error, response) = await _authSessionService.RefreshSessionAsync(request?.RefreshToken, ct);
        if (response is not null)
        {
            return Ok(response);
        }

        return StatusCode(status, new { message = error });
    }

    [HttpPost("logout")]
    [AllowAnonymous]
    public async Task<IActionResult> Logout(CancellationToken ct)
    {
        LogoutRequest? body = null;
        if (Request.ContentLength is > 0 || Request.HasJsonContentType())
        {
            try
            {
                body = await Request.ReadFromJsonAsync<LogoutRequest>(cancellationToken: ct);
            }
            catch (System.Text.Json.JsonException)
            {
                // Ignore malformed optional body and fall back to Bearer principal if present.
            }
        }

        var revoked = await _authSessionService.RevokeSessionAsync(User, body?.RefreshToken, ct);
        if (!revoked)
        {
            return Unauthorized(new { message = "Deine Sitzung ist abgelaufen. Bitte melde dich erneut an." });
        }

        return NoContent();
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

    [HttpPost("hub-ticket")]
    [Authorize]
    public async Task<ActionResult<HubTicketResponse>> CreateHubTicket(CancellationToken ct)
    {
        Response.Headers.CacheControl = "no-store";

        var userIdStr = User.FindFirstValue(ClaimTypes.NameIdentifier) ?? User.FindFirstValue("sub");
        var sessionIdStr = User.FindFirstValue(JwtTokenService.SessionIdClaim);
        if (!Guid.TryParse(userIdStr, out var userId) || !Guid.TryParse(sessionIdStr, out var sessionId))
        {
            return Unauthorized();
        }

        var user = await _db.Users
            .AsNoTracking()
            .SingleOrDefaultAsync(u => u.Id == userId && u.IsActive, ct);

        if (user is null)
        {
            return Unauthorized();
        }

        var internalJwt = _jwtTokenService.GenerateTokenWithLifetime(
            user,
            sessionId,
            SignalRTicketManager.DefaultTicketTtl,
            out _);

        var grant = _hubTickets.IssueTicket(user.Id, sessionId, internalJwt, SignalRTicketManager.DefaultTicketTtl);
        return Ok(new HubTicketResponse(grant.Ticket, grant.ExpiresAtUtc));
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
        var hasValidShape = !string.IsNullOrWhiteSpace(request.Email) && request.Email.Contains('@');
        var normalizedEmail = hasValidShape ? request.Email.Trim().ToLowerInvariant() : null;
        var rateCheck = _rateLimiter.TryAcquirePasswordResetRequest(HttpContext, normalizedEmail);
        if (!rateCheck.Allowed)
        {
            Response.Headers.RetryAfter = rateCheck.RetryAfterSeconds.ToString(CultureInfo.InvariantCulture);
            return StatusCode(
                StatusCodes.Status429TooManyRequests,
                new { message = "Zu viele Anfragen zum Zurücksetzen des Passworts. Bitte warte einen Moment und versuche es erneut." });
        }

        if (normalizedEmail is null)
        {
            return BadRequest(new { message = "A valid email address is required." });
        }

        var user = await _db.Users.AsNoTracking().SingleOrDefaultAsync(u => u.Email == normalizedEmail, ct);

        // Always return 200 OK to prevent email enumeration
        if (user is not null && user.IsActive)
        {
            var now = _timeProvider.GetUtcNow().UtcDateTime;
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

    [HttpPost("reset-password/inspect")]
    [AllowAnonymous]
    public async Task<ActionResult<ResetPasswordPreviewDto>> InspectResetToken([FromBody] InspectTokenRequest? request, CancellationToken ct)
    {
        Response.Headers.CacheControl = "no-store";

        var rateCheck = _rateLimiter.TryAcquirePasswordResetVerification(HttpContext);
        if (!rateCheck.Allowed)
        {
            Response.Headers.RetryAfter = rateCheck.RetryAfterSeconds.ToString(CultureInfo.InvariantCulture);
            return StatusCode(
                StatusCodes.Status429TooManyRequests,
                new { message = "Zu viele Anfragen zum Zurücksetzen des Passworts. Bitte warte einen Moment und versuche es erneut." });
        }

        var token = request?.Token;
        if (string.IsNullOrWhiteSpace(token))
        {
            return BadRequest(new { message = "Reset token is required." });
        }

        var tokenHash = InvitationTokenHelper.ComputeHash(token);
        var record = await _db.PasswordResetTokens
            .AsNoTracking()
            .Include(t => t.User)
            .SingleOrDefaultAsync(t => t.TokenHash == tokenHash, ct);

        var error = ValidateResetTokenState(record, _timeProvider.GetUtcNow().UtcDateTime);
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
        var rateCheck = _rateLimiter.TryAcquirePasswordResetVerification(HttpContext);
        if (!rateCheck.Allowed)
        {
            Response.Headers.RetryAfter = rateCheck.RetryAfterSeconds.ToString(CultureInfo.InvariantCulture);
            return StatusCode(
                StatusCodes.Status429TooManyRequests,
                new { message = "Zu viele Anfragen zum Zurücksetzen des Passworts. Bitte warte einen Moment und versuche es erneut." });
        }

        if (string.IsNullOrWhiteSpace(request.Token))
        {
            return BadRequest(new { message = "Reset token is required." });
        }

        if (string.IsNullOrWhiteSpace(request.NewPassword) || request.NewPassword.Length < 8)
        {
            return BadRequest(new { message = "Password must be at least 8 characters long." });
        }

        var now = _timeProvider.GetUtcNow().UtcDateTime;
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
        await _authSessionService.RevokeAllUserSessionsAsync(record.User.Id, now, ct);
        await tx.CommitAsync(ct);

        await _notifier.RevokeUserAccessAsync(record.User.Id, projectIds: null, ct);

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
