using System.Security.Claims;
using EaTool.Api.Contracts;
using EaTool.Api.Data;
using EaTool.Api.Domain;
using EaTool.Api.Filters;
using EaTool.Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace EaTool.Api.Controllers;

[ApiController]
[Authorize]
[Route("api/projects/{projectId:guid}/shares")]
public sealed class ProjectSharesController : ControllerBase
{
    private readonly EaToolDbContext _db;
    private readonly ProjectAccessService _accessService;
    private readonly CollaborationNotifier _notifier;

    public ProjectSharesController(
        EaToolDbContext db,
        ProjectAccessService accessService,
        CollaborationNotifier notifier)
    {
        _db = db;
        _accessService = accessService;
        _notifier = notifier;
    }

    [HttpGet]
    [RequireProjectAccess(ProjectAccessLevel.Read)]
    public async Task<ActionResult<ProjectSharesResponseDto>> GetShares(Guid projectId, CancellationToken ct)
    {
        var project = await _db.Projects
            .AsNoTracking()
            .Include(p => p.Team)
            .SingleOrDefaultAsync(p => p.Id == projectId, ct);

        if (project is null || project.Team is null)
        {
            return NotFound(new { message = "Project not found." });
        }

        var shares = await LoadShareDtosAsync(projectId, ct);
        return Ok(new ProjectSharesResponseDto(project.Id, project.TeamId, project.Team.Name, shares));
    }

    [HttpGet("available-teams")]
    [RequireProjectAccess(ProjectAccessLevel.Edit)]
    public async Task<ActionResult<IReadOnlyList<ProjectTeamOptionDto>>> GetAvailableTeams(Guid projectId, CancellationToken ct)
    {
        var access = HttpContext.Items[nameof(ProjectAccessResult)] as ProjectAccessResult;
        if (access is null || !access.IsProjectOwnerEditor)
        {
            return StatusCode(StatusCodes.Status403Forbidden, new
            {
                message = "Nur Mitglieder des Workspace-Owner-Teams mit der Rolle Bearbeiten können Freigaben verwalten."
            });
        }

        var tenantId = await _db.Projects.Where(p => p.Id == projectId).Select(p => p.TenantId).SingleAsync(ct);
        var teams = await _db.Teams.Where(t => t.TenantId == tenantId)
            .AsNoTracking()
            .OrderBy(t => t.Name)
            .Select(t => new ProjectTeamOptionDto(t.Id, t.Name))
            .ToListAsync(ct);

        return Ok(teams);
    }

    [HttpPut("{teamId:guid}")]
    [RequireProjectAccess(ProjectAccessLevel.Edit)]
    public async Task<ActionResult<ProjectTeamShareDto>> UpsertShare(
        Guid projectId,
        Guid teamId,
        [FromBody] UpsertProjectTeamShareRequest request,
        CancellationToken ct)
    {
        var access = HttpContext.Items[nameof(ProjectAccessResult)] as ProjectAccessResult;
        if (access is null || !access.IsProjectOwnerEditor)
        {
            return StatusCode(StatusCodes.Status403Forbidden, new
            {
                message = "Nur Mitglieder des Workspace-Owner-Teams mit der Rolle Bearbeiten können Freigaben verwalten."
            });
        }

        if (!TeamRoles.IsValid(request.Role))
        {
            return BadRequest(new { message = $"Invalid role '{request.Role}'. Allowed values: {string.Join(", ", TeamRoles.Allowed)}." });
        }

        var project = await _db.Projects
            .AsNoTracking()
            .SingleOrDefaultAsync(p => p.Id == projectId, ct);
        if (project is null)
        {
            return NotFound(new { message = "Project not found." });
        }

        if (project.TeamId == teamId)
        {
            return BadRequest(new { message = "Das primäre Owner-Team des Workspaces hat bereits Vollzugriff." });
        }

        var team = await _db.Teams
            .AsNoTracking()
            .SingleOrDefaultAsync(t => t.Id == teamId && t.TenantId == project.TenantId, ct);
        if (team is null)
        {
            return NotFound(new { message = "Team not found." });
        }

        var userId = GetCurrentUserId();
        var existing = await _db.ProjectTeamShares
            .SingleOrDefaultAsync(s => s.ProjectId == projectId && s.TeamId == teamId, ct);

        if (existing is null)
        {
            existing = new ProjectTeamShare
            {
                TenantId = project.TenantId,
                ProjectId = projectId,
                TeamId = teamId,
                Role = request.Role,
                GrantedByUserId = userId,
                CreatedAt = DateTime.UtcNow
            };
            _db.ProjectTeamShares.Add(existing);
        }
        else
        {
            existing.Role = request.Role;
        }

        await _db.SaveChangesAsync(ct);

        var affectedUserIds = await _db.TeamMembers
            .AsNoTracking()
            .Where(m => m.TeamId == teamId)
            .Select(m => m.UserId)
            .ToListAsync(ct);

        foreach (var affectedUserId in affectedUserIds)
        {
            await _accessService.SyncUserSignalRAccessAsync(affectedUserId, [projectId], _notifier, ct);
        }

        await BroadcastSharesUpdatedAsync(projectId, ct);

        return Ok(new ProjectTeamShareDto(team.Id, team.Name, existing.Role, existing.CreatedAt));
    }

    [HttpDelete("{teamId:guid}")]
    [RequireProjectAccess(ProjectAccessLevel.Edit)]
    public async Task<IActionResult> DeleteShare(Guid projectId, Guid teamId, CancellationToken ct)
    {
        var access = HttpContext.Items[nameof(ProjectAccessResult)] as ProjectAccessResult;
        if (access is null || !access.IsProjectOwnerEditor)
        {
            return StatusCode(StatusCodes.Status403Forbidden, new
            {
                message = "Nur Mitglieder des Workspace-Owner-Teams mit der Rolle Bearbeiten können Freigaben verwalten."
            });
        }

        var share = await _db.ProjectTeamShares
            .SingleOrDefaultAsync(s => s.ProjectId == projectId && s.TeamId == teamId, ct);
        if (share is null)
        {
            return NotFound(new { message = "Project team share not found." });
        }

        var affectedUserIds = await _db.TeamMembers
            .AsNoTracking()
            .Where(m => m.TeamId == teamId)
            .Select(m => m.UserId)
            .ToListAsync(ct);

        _db.ProjectTeamShares.Remove(share);
        await _db.SaveChangesAsync(ct);

        foreach (var affectedUserId in affectedUserIds)
        {
            await _accessService.SyncUserSignalRAccessAsync(affectedUserId, [projectId], _notifier, ct);
        }

        await BroadcastSharesUpdatedAsync(projectId, ct);

        return NoContent();
    }

    private async Task<IReadOnlyList<ProjectTeamShareDto>> LoadShareDtosAsync(Guid projectId, CancellationToken ct)
    {
        return await (
            from s in _db.ProjectTeamShares.AsNoTracking()
            join t in _db.Teams.AsNoTracking() on s.TeamId equals t.Id
            where s.ProjectId == projectId
            orderby t.Name
            select new ProjectTeamShareDto(s.TeamId, t.Name, s.Role, s.CreatedAt)
        ).ToListAsync(ct);
    }

    private async Task BroadcastSharesUpdatedAsync(Guid projectId, CancellationToken ct)
    {
        var owner = await (
            from p in _db.Projects.AsNoTracking()
            join t in _db.Teams.AsNoTracking() on p.TeamId equals t.Id
            where p.Id == projectId
            select new ProjectTeamOptionDto(t.Id, t.Name)
        ).SingleOrDefaultAsync(ct);

        var shares = await LoadShareDtosAsync(projectId, ct);
        var participating = new List<ProjectTeamOptionDto>();
        if (owner is not null)
        {
            participating.Add(owner);
        }
        participating.AddRange(shares.Select(s => new ProjectTeamOptionDto(s.TeamId, s.TeamName)));
        participating = participating
            .OrderBy(t => t.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();

        await _notifier.ProjectSharesUpdatedAsync(
            projectId,
            new ProjectSharesUpdatedEventDto(projectId, shares, participating),
            ct);
    }

    private Guid GetCurrentUserId()
    {
        var userIdStr = User.FindFirstValue(ClaimTypes.NameIdentifier) ?? User.FindFirstValue("sub");
        return Guid.TryParse(userIdStr, out var userId) ? userId : Guid.Empty;
    }
}
