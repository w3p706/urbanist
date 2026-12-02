using System.Security.Claims;
using EaTool.Api.Contracts;
using EaTool.Api.Data;
using EaTool.Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace EaTool.Api.Controllers;

[ApiController]
[Authorize]
[Route("api/views")]
public sealed class ViewLinksController : ControllerBase
{
    private readonly EaToolDbContext _db;
    private readonly ProjectAccessService _accessService;

    public ViewLinksController(EaToolDbContext db, ProjectAccessService accessService)
    {
        _db = db;
        _accessService = accessService;
    }

    [HttpGet("by-code/{shortCode}")]
    public async Task<ActionResult<ResolvedViewLinkDto>> ResolveByCode(string shortCode, CancellationToken ct)
    {
        var userIdStr = User.FindFirstValue(ClaimTypes.NameIdentifier) ?? User.FindFirstValue("sub");
        if (!Guid.TryParse(userIdStr, out var userId))
        {
            return Unauthorized();
        }

        if (!ViewShortCodeGenerator.IsValidFormat(shortCode))
        {
            return NotFound(new { message = "View not found." });
        }

        var normalizedCode = ViewShortCodeGenerator.Normalize(shortCode);

        var match = await (
            from v in _db.DiagramViews.AsNoTracking()
            join p in _db.Projects.AsNoTracking() on v.ProjectId equals p.Id
            where v.ShortCode == normalizedCode
            select new
            {
                p.TenantId,
                v.ProjectId,
                ViewId = v.Id,
                v.ShortCode,
                ViewName = v.Name,
                ProjectName = p.Name
            }
        ).SingleOrDefaultAsync(ct);

        if (match is null)
        {
            return NotFound(new { message = "View not found." });
        }

        var access = await _accessService.GetProjectAccessAsync(userId, match.ProjectId, ct);
        if (!access.HasAccess || !access.CanRead)
        {
            // Return 404 (never 403) to prevent cross-tenant short-code probing.
            return NotFound(new { message = "View not found." });
        }

        return Ok(new ResolvedViewLinkDto(
            match.TenantId,
            match.ProjectId,
            match.ViewId,
            match.ShortCode,
            match.ViewName,
            match.ProjectName));
    }
}
