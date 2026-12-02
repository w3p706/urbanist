using System.Security.Claims;
using EaTool.Api.Contracts;
using EaTool.Api.Filters;
using EaTool.Api.Services;
using EaTool.Api.Services.Governance;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace EaTool.Api.Controllers;

[ApiController]
[Authorize]
public sealed class GovernanceController : ControllerBase
{
    private readonly EntityQualityService _quality;
    private readonly OwnershipService _ownership;

    public GovernanceController(EntityQualityService quality, OwnershipService ownership)
    {
        _quality = quality;
        _ownership = ownership;
    }

    [HttpGet("api/projects/{projectId:guid}/governance/ownership")]
    [RequireProjectAccess(ProjectAccessLevel.Read)]
    public async Task<ActionResult<ProjectOwnershipOverviewDto>> GetOwnershipOverview(Guid projectId, CancellationToken ct)
    {
        var access = HttpContext.Items[nameof(ProjectAccessResult)] as ProjectAccessResult ?? ProjectAccessResult.Denied;
        return Ok(await _quality.GetProjectOverviewAsync(projectId, access, ct));
    }

    /// <summary>
    /// Active workspace members who can be assigned as owner (includes the Viewer role). Same list the workspace
    /// snapshot carries, available on its own for places without a loaded workspace (e.g. entity cards on the home page).
    /// </summary>
    [HttpGet("api/projects/{projectId:guid}/governance/assignable-owners")]
    [RequireProjectAccess(ProjectAccessLevel.Edit)]
    public async Task<ActionResult<IReadOnlyList<AssignableOwnerDto>>> GetAssignableOwners(Guid projectId, CancellationToken ct) =>
        Ok(await _ownership.GetAssignableOwnersAsync(projectId, ct));

    [HttpGet("api/me/owned-entities")]
    public async Task<ActionResult<MyOwnedEntitiesDto>> GetMyOwnedEntities(CancellationToken ct)
    {
        var raw = User.FindFirstValue(ClaimTypes.NameIdentifier) ?? User.FindFirstValue("sub");
        if (!Guid.TryParse(raw, out var userId))
        {
            return Unauthorized();
        }

        return Ok(await _quality.GetMyOwnedEntitiesAsync(userId, ct));
    }
}
