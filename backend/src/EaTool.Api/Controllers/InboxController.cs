using System.Security.Claims;
using EaTool.Api.Contracts;
using EaTool.Api.Data;
using EaTool.Api.Services.Inbox;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace EaTool.Api.Controllers;

/// <summary>
/// Personal inbox across all tenants of the signed-in user. Notifications (mentions, thread replies) are persisted
/// events; tasks are computed from the current state. Entries of workspaces the user cannot (or can no longer) access
/// behave as non-existent: <c>404</c>, never <c>403</c>.
/// </summary>
[ApiController]
[Authorize]
[Route("api/me/inbox")]
public sealed class InboxController : ControllerBase
{
    private readonly EaToolDbContext _db;
    private readonly InboxService _inbox;

    public InboxController(EaToolDbContext db, InboxService inbox)
    {
        _db = db;
        _inbox = inbox;
    }

    [HttpGet("summary")]
    public async Task<ActionResult<InboxSummaryDto>> GetSummary(CancellationToken ct)
    {
        if (!TryGetUserId(out var userId))
        {
            return Unauthorized();
        }

        return Ok(await _inbox.GetSummaryAsync(userId, ct));
    }

    [HttpGet]
    public async Task<ActionResult<InboxPageDto>> List(
        [FromQuery] Guid tenantId,
        [FromQuery] string kind = "notifications",
        [FromQuery] string? cursor = null,
        CancellationToken ct = default)
    {
        if (!TryGetUserId(out var userId))
        {
            return Unauthorized();
        }

        var normalizedKind = kind switch
        {
            "notifications" => InboxKinds.Notification,
            "tasks" => InboxKinds.Task,
            _ => null
        };
        if (normalizedKind is null)
        {
            return BadRequest(new { message = "kind must be 'notifications' or 'tasks'." });
        }

        if (!await IsTenantMemberAsync(userId, tenantId, ct))
        {
            return NotFound();
        }

        return Ok(await _inbox.ListAsync(userId, tenantId, normalizedKind, cursor, ct));
    }

    [HttpGet("{id:guid}")]
    public async Task<ActionResult<InboxItemDto>> Get(Guid id, CancellationToken ct)
    {
        if (!TryGetUserId(out var userId))
        {
            return Unauthorized();
        }

        var item = await _inbox.GetNotificationAsync(userId, id, ct);
        return item is null ? NotFound() : Ok(item);
    }

    [HttpPost("{id:guid}/read")]
    public async Task<IActionResult> MarkRead(Guid id, CancellationToken ct)
    {
        if (!TryGetUserId(out var userId))
        {
            return Unauthorized();
        }

        return await _inbox.MarkReadAsync(userId, id, ct) ? NoContent() : NotFound();
    }

    [HttpPost("read-all")]
    public async Task<IActionResult> MarkAllRead([FromQuery] Guid tenantId, CancellationToken ct)
    {
        if (!TryGetUserId(out var userId))
        {
            return Unauthorized();
        }

        if (!await IsTenantMemberAsync(userId, tenantId, ct))
        {
            return NotFound();
        }

        await _inbox.MarkAllReadAsync(userId, tenantId, ct);
        return NoContent();
    }

    private Task<bool> IsTenantMemberAsync(Guid userId, Guid tenantId, CancellationToken ct) =>
        _db.ActiveTenantMemberships.AsNoTracking().AnyAsync(m => m.UserId == userId && m.TenantId == tenantId, ct);

    private bool TryGetUserId(out Guid userId)
    {
        var raw = User.FindFirstValue(ClaimTypes.NameIdentifier) ?? User.FindFirstValue("sub");
        return Guid.TryParse(raw, out userId);
    }
}
