using System.Security.Claims;
using EaTool.Api.Contracts;
using EaTool.Api.Data;
using EaTool.Api.Domain;
using EaTool.Api.Services.Ai;
using EaTool.Api.Services.Dashboard;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace EaTool.Api.Controllers;

/// <summary>
/// Tenant overview across all readable workspaces of the active tenant. The path lives under <c>/api/me</c>, so the
/// tenant middleware resolves the active tenant. Comments are not part of it, so every role (also Viewer) may read it.
/// </summary>
[ApiController]
[Authorize]
public sealed class DashboardController : ControllerBase
{
    private readonly TenantDashboardService _dashboard;
    private readonly TenantDashboardBriefingService _briefing;
    private readonly AiJobConcurrencyLimiter _concurrencyLimiter;
    private readonly ILogger<DashboardController> _logger;
    private readonly EaToolDbContext _db;

    public DashboardController(
        TenantDashboardService dashboard,
        TenantDashboardBriefingService briefing,
        AiJobConcurrencyLimiter concurrencyLimiter,
        EaToolDbContext db,
        ILogger<DashboardController> logger)
    {
        _db = db;
        _dashboard = dashboard;
        _briefing = briefing;
        _concurrencyLimiter = concurrencyLimiter;
        _logger = logger;
    }

    [HttpGet("api/me/dashboard")]
    public async Task<ActionResult<TenantDashboardDto>> Get(
        [FromQuery] string? scope,
        [FromQuery] Guid? teamId,
        [FromQuery] Guid? projectId,
        [FromQuery] Guid? plateauId,
        [FromQuery] string? refresh,
        CancellationToken ct)
    {
        if (!TryGetUserId(out var userId))
        {
            return Unauthorized();
        }

        var result = await _dashboard.GetAsync(userId, new DashboardFilterRequest(scope, teamId, projectId, plateauId), IsTruthy(refresh), ct);
        return result.IsSuccess
            ? Ok(result.Value)
            : StatusCode(result.StatusCode, new { message = result.Error });
    }

    [HttpPost("api/me/dashboard/briefing")]
    public async Task<ActionResult<DashboardBriefingDto>> CreateBriefing(
        [FromBody] DashboardFilterRequest filter,
        [FromQuery] string? audience,
        CancellationToken ct)
    {
        if (!TryGetUserId(out var userId))
        {
            return Unauthorized();
        }

        // Optional one-off audience; without it the personal default of the user applies.
        if (!string.IsNullOrWhiteSpace(audience) && !AiAudiences.IsValid(audience.Trim()))
        {
            return BadRequest(new { message = "Unbekannte KI-Zielgruppe." });
        }

        var result = await _dashboard.GetAsync(userId, filter, refresh: false, ct);
        if (!result.IsSuccess)
        {
            return StatusCode(result.StatusCode, new { message = result.Error });
        }

        try
        {
            var tenantId = _db.ActiveTenantId ?? Guid.Empty;
            using var lease = _concurrencyLimiter.Acquire(userId, tenantId);
            var effectiveAudience = string.IsNullOrWhiteSpace(audience)
                ? await _db.Users.Where(u => u.Id == userId).Select(u => u.AiAudience).SingleOrDefaultAsync(ct)
                : audience.Trim();
            return Ok(await _briefing.GenerateAsync(result.Value!, effectiveAudience, ct));
        }
        catch (AiConcurrencyLimitExceededException ex)
        {
            return StatusCode(StatusCodes.Status429TooManyRequests, new { message = ex.Message });
        }
        catch (AiNotConfiguredException ex)
        {
            return StatusCode(StatusCodes.Status503ServiceUnavailable, new { message = ex.Message });
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogWarning(ex, "Dashboard briefing failed");
            return StatusCode(StatusCodes.Status502BadGateway, new { message = "Der KI-Lagebericht konnte nicht erstellt werden. Bitte versuche es später erneut." });
        }
    }

    /// <summary>The plan documents <c>refresh=1</c>; <c>true</c> works as well.</summary>
    private static bool IsTruthy(string? value) =>
        value is "1" || string.Equals(value, "true", StringComparison.OrdinalIgnoreCase);

    private bool TryGetUserId(out Guid userId)
    {
        var raw = User.FindFirstValue(ClaimTypes.NameIdentifier) ?? User.FindFirstValue("sub");
        return Guid.TryParse(raw, out userId);
    }
}
