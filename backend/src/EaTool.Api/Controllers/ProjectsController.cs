using System.Security.Claims;
using System.Text.Json;
using EaTool.Api.Contracts;
using EaTool.Api.Data;
using EaTool.Api.Domain;
using EaTool.Api.Filters;
using EaTool.Api.Services;
using EaTool.Api.Services.Email;
using EaTool.Api.Services.Governance;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace EaTool.Api.Controllers;

[ApiController]
[Authorize]
[Route("api/projects")]
public sealed class ProjectsController : ControllerBase
{
    private readonly EaToolDbContext _db;
    private readonly CollaborationNotifier _notifier;
    private readonly ProjectAccessService _accessService;
    private readonly CommentNotificationService _commentNotifications;
    private readonly OwnershipService _ownership;
    private readonly SynchronizationPointService _syncPoints;

    public ProjectsController(
        EaToolDbContext db,
        CollaborationNotifier notifier,
        ProjectAccessService accessService,
        CommentNotificationService commentNotifications,
        OwnershipService ownership,
        SynchronizationPointService syncPoints)
    {
        _db = db;
        _notifier = notifier;
        _accessService = accessService;
        _commentNotifications = commentNotifications;
        _ownership = ownership;
        _syncPoints = syncPoints;
    }

    [HttpGet]
    public async Task<ActionResult<IReadOnlyList<ProjectSummaryDto>>> GetProjects(
        [FromQuery] Guid? teamId,
        CancellationToken ct)
    {
        var userId = GetCurrentUserId();
        if (userId == Guid.Empty)
        {
            return Unauthorized();
        }

        var memberships = await _db.TeamMembers
            .AsNoTracking()
            .Where(m => m.UserId == userId)
            .Select(m => new { m.TeamId, m.Role })
            .ToListAsync(ct);

        if (memberships.Count == 0)
        {
            return Ok(Array.Empty<ProjectSummaryDto>());
        }

        var roleByTeam = memberships.ToDictionary(m => m.TeamId, m => m.Role);
        var userTeamIds = roleByTeam.Keys.ToHashSet();

        if (teamId.HasValue && !userTeamIds.Contains(teamId.Value))
        {
            return Ok(Array.Empty<ProjectSummaryDto>());
        }

        var sharedProjectIdsForFilter = await _db.ProjectTeamShares
            .AsNoTracking()
            .Where(s => teamId.HasValue ? s.TeamId == teamId.Value : userTeamIds.Contains(s.TeamId))
            .Select(s => s.ProjectId)
            .Distinct()
            .ToListAsync(ct);

        var candidateProjects = await _db.Projects
            .AsNoTracking()
            .Where(p =>
                (teamId.HasValue ? p.TeamId == teamId.Value : userTeamIds.Contains(p.TeamId)) ||
                sharedProjectIdsForFilter.Contains(p.Id))
            .OrderByDescending(p => p.CreatedAt)
            .Select(p => new
            {
                p.Id,
                p.TeamId,
                TeamName = p.Team!.Name,
                p.Name,
                p.Description,
                p.CreatedAt,
                p.CreatedByUserId,
                p.DefaultViewId,
                IsEmpty = !p.ModelRoots.Any() && !p.Packages.Any() && !p.Elements.Any() && !p.Relationships.Any() && !p.Views.Any(),
                ElementCount = p.Elements.Count(),
                ViewCount = p.Views.Count(),
                SharedTeamCount = p.TeamShares.Count(),
                Shares = p.TeamShares.Select(s => new { s.TeamId, s.Role }).ToList()
            })
            .ToListAsync(ct);

        var summaries = new List<ProjectSummaryDto>(candidateProjects.Count);
        foreach (var p in candidateProjects)
        {
            string? bestRole = null;
            var isOwnerEditor = false;
            var editableTeamIds = new List<Guid>();

            if (roleByTeam.TryGetValue(p.TeamId, out var primaryRole))
            {
                bestRole = TeamRoles.MaxRole(bestRole, primaryRole);
                if (TeamRoles.CanEdit(primaryRole))
                {
                    isOwnerEditor = true;
                    editableTeamIds.Add(p.TeamId);
                }
            }

            foreach (var s in p.Shares)
            {
                if (!roleByTeam.TryGetValue(s.TeamId, out var memberRole))
                {
                    continue;
                }

                var effective = TeamRoles.MinRole(memberRole, s.Role);
                if (effective is null)
                {
                    continue;
                }

                bestRole = TeamRoles.MaxRole(bestRole, effective);
                if (TeamRoles.CanEdit(effective) && !editableTeamIds.Contains(s.TeamId))
                {
                    editableTeamIds.Add(s.TeamId);
                }
            }

            if (bestRole is null)
            {
                continue;
            }

            summaries.Add(new ProjectSummaryDto(
                p.Id,
                p.TeamId,
                p.TeamName,
                bestRole,
                p.Name,
                p.Description,
                p.CreatedAt,
                p.CreatedByUserId,
                p.IsEmpty,
                p.ElementCount,
                p.ViewCount,
                p.DefaultViewId,
                isOwnerEditor,
                editableTeamIds,
                p.SharedTeamCount));
        }

        return Ok(summaries);
    }

    [HttpPost]
    public async Task<ActionResult<ProjectSummaryDto>> CreateProject(
        [FromBody] CreateProjectRequest request, [FromServices] ProjectCreationService projectCreation, CancellationToken ct)
    {
        var userId = GetCurrentUserId();
        if (userId == Guid.Empty)
        {
            return Unauthorized();
        }

        var result = await projectCreation.CreateAsync(userId, request, ct);
        if (result.Error is not null)
        {
            return StatusCode(result.StatusCode, new { message = result.Error });
        }

        return StatusCode(result.StatusCode, result.Project);
    }

    [HttpPost("import")]
    [RequestSizeLimit(50 * 1024 * 1024)]
    public async Task<ActionResult<CreateProjectFromImportResultDto>> CreateProjectFromImport(
        [FromBody] CreateProjectFromImportRequest request,
        [FromServices] ModelImportService modelImport,
        CancellationToken ct)
    {
        var userId = GetCurrentUserId();
        if (userId == Guid.Empty)
        {
            return Unauthorized();
        }

        var trimmedName = request.Name?.Trim() ?? string.Empty;
        if (trimmedName.Length is 0 or > 200)
        {
            return BadRequest(new ImportErrorResponse(
                "Der Workspace-Name muss zwischen 1 und 200 Zeichen lang sein.",
                [new ImportErrorDto("$.name", null, "Der Workspace-Name muss zwischen 1 und 200 Zeichen lang sein.")]));
        }

        var trimmedDescription = request.Description?.Trim() ?? string.Empty;
        if (trimmedDescription.Length > 2000)
        {
            return BadRequest(new ImportErrorResponse(
                "Die Beschreibung darf höchstens 2000 Zeichen lang sein.",
                [new ImportErrorDto("$.description", null, "Die Beschreibung darf höchstens 2000 Zeichen lang sein.")]));
        }

        if (request.Model.ValueKind != JsonValueKind.Object)
        {
            return BadRequest(new ImportErrorResponse(
                "Bitte wähle eine gültige JSON-Datei im Format ea-model-v1 aus.",
                [new ImportErrorDto("$.model", null, "Das Modell muss ein JSON-Objekt sein.")]));
        }

        var targetMembership = await _db.TeamMembers
            .AsNoTracking()
            .Include(m => m.Team)
            .SingleOrDefaultAsync(m => m.UserId == userId && m.TeamId == request.TeamId, ct);

        if (targetMembership is null || targetMembership.Team is null)
        {
            return NotFound(new { message = "Team nicht gefunden." });
        }

        if (!TeamRoles.CanEdit(targetMembership.Role))
        {
            return StatusCode(StatusCodes.Status403Forbidden, new
            {
                message = "Zum Anlegen eines Workspaces ist die Rolle Bearbeiten im Zielteam erforderlich."
            });
        }

        await using var tx = await _db.Database.BeginTransactionAsync(ct);

        var project = new Project
        {
            Id = Guid.NewGuid(),
            TenantId = targetMembership.Team.TenantId,
            TeamId = targetMembership.TeamId,
            Name = trimmedName,
            Description = trimmedDescription,
            CreatedAt = DateTime.UtcNow,
            CreatedByUserId = userId
        };

        _db.Projects.Add(project);
        await _db.SaveChangesAsync(ct);

        var importOutcome = await modelImport.ImportAsync(project.Id, request.Model.GetRawText(), ct, userId, User.HasClaim("isSuperAdmin", "true"));
        if (importOutcome.Result is null)
        {
            await tx.RollbackAsync(ct);
            return StatusCode(importOutcome.StatusCode, importOutcome.Error);
        }

        await _db.Entry(project).ReloadAsync(ct);
        await tx.CommitAsync(ct);

        var importResult = importOutcome.Result;
        var isEmpty =
            importResult.ModelRootsImported == 0 &&
            importResult.PackagesImported == 0 &&
            importResult.ElementsImported == 0 &&
            importResult.RelationshipsImported == 0 &&
            importResult.ViewsImported == 0;

        var projectDto = new ProjectSummaryDto(
            project.Id,
            project.TeamId,
            targetMembership.Team.Name,
            targetMembership.Role,
            project.Name,
            project.Description,
            project.CreatedAt,
            project.CreatedByUserId,
            isEmpty,
            importResult.ElementsImported,
            importResult.ViewsImported,
            project.DefaultViewId,
            CanManageProject: true,
            EditableTeamIds: [project.TeamId],
            SharedTeamCount: 0);

        await _notifier.ProjectUpdatedAsync(
            project.Id,
            new ProjectUpdatedEventDto(project.Id, project.Name, project.Description, project.DefaultViewId),
            ct);
        await _notifier.ProjectImportedAsync(project.Id, importResult, ct);
        if (request.Model.TryGetProperty("viewpoints", out var importedViewpoints) &&
            importedViewpoints.ValueKind == JsonValueKind.Array && importedViewpoints.GetArrayLength() > 0)
            await new ViewpointService(_db).NotifyChangedAsync(project.TenantId, _notifier, ct);

        return StatusCode(
            StatusCodes.Status201Created,
            new CreateProjectFromImportResultDto(projectDto, importResult));
    }

    [HttpPatch("{projectId:guid}")]
    [RequireProjectAccess(ProjectAccessLevel.Edit)]
    public async Task<ActionResult<ProjectSummaryDto>> PatchProject(
        Guid projectId,
        [FromBody] PatchProjectRequest request,
        CancellationToken ct)
    {
        var access = HttpContext.Items[nameof(ProjectAccessResult)] as ProjectAccessResult;
        if (access is null || !access.IsProjectOwnerEditor)
        {
            return StatusCode(StatusCodes.Status403Forbidden, new
            {
                message = "Nur Mitglieder des Workspace-Owner-Teams mit der Rolle Bearbeiten können Workspace-Einstellungen ändern."
            });
        }

        var project = await _db.Projects.SingleOrDefaultAsync(p => p.Id == projectId, ct);
        if (project is null)
        {
            return NotFound(new { message = "Project not found." });
        }

        if (request.Name is not null)
        {
            var trimmedName = request.Name.Trim();
            if (string.IsNullOrWhiteSpace(trimmedName))
            {
                return BadRequest(new { message = "Project name cannot be empty." });
            }

            if (trimmedName.Length > 200)
            {
                return BadRequest(new { message = "Project name cannot exceed 200 characters." });
            }

            project.Name = trimmedName;
        }

        if (request.Description is not null)
        {
            project.Description = request.Description.Trim();
        }

        if (request.DefaultViewIdSpecified)
        {
            if (request.DefaultViewId.HasValue)
            {
                var viewExists = await _db.DiagramViews
                    .AsNoTracking()
                    .AnyAsync(v => v.Id == request.DefaultViewId.Value && v.ProjectId == projectId, ct);
                if (!viewExists)
                {
                    return BadRequest(new { message = "Default view not found in this project." });
                }

                project.DefaultViewId = request.DefaultViewId.Value;
            }
            else
            {
                project.DefaultViewId = null;
            }
        }

        await _db.SaveChangesAsync(ct);

        await _notifier.ProjectUpdatedAsync(
            projectId,
            new ProjectUpdatedEventDto(project.Id, project.Name, project.Description, project.DefaultViewId),
            ct);

        var teamName = access.TeamName;
        var currentUserRole = access.Role ?? TeamRoles.Editor;
        var sharedTeamCount = await _db.ProjectTeamShares.CountAsync(s => s.ProjectId == projectId, ct);

        var elementCount = await _db.ModelElements.CountAsync(e => e.ProjectId == projectId, ct);
        var viewCount = await _db.DiagramViews.CountAsync(v => v.ProjectId == projectId, ct);
        var isEmpty =
            elementCount == 0 &&
            viewCount == 0 &&
            !await _db.ModelRoots.AnyAsync(mr => mr.ProjectId == projectId, ct) &&
            !await _db.Packages.AnyAsync(pkg => pkg.ProjectId == projectId, ct) &&
            !await _db.ModelRelationships.AnyAsync(r => r.ProjectId == projectId, ct);

        var dto = new ProjectSummaryDto(
            project.Id,
            project.TeamId,
            teamName,
            currentUserRole,
            project.Name,
            project.Description,
            project.CreatedAt,
            project.CreatedByUserId,
            isEmpty,
            elementCount,
            viewCount,
            project.DefaultViewId,
            access.IsProjectOwnerEditor,
            access.EffectiveEditableTeamIds.ToList(),
            sharedTeamCount);

        return Ok(dto);
    }

    [HttpDelete("{projectId:guid}")]
    [RequireProjectAccess(ProjectAccessLevel.Edit)]
    public async Task<IActionResult> DeleteProject(Guid projectId, CancellationToken ct)
    {
        var access = HttpContext.Items[nameof(ProjectAccessResult)] as ProjectAccessResult;
        if (access is null || !access.IsProjectOwnerEditor)
        {
            return StatusCode(StatusCodes.Status403Forbidden, new
            {
                message = "Nur Mitglieder des Workspace-Owner-Teams mit der Rolle Bearbeiten können den Workspace löschen."
            });
        }

        var project = await _db.Projects.SingleOrDefaultAsync(p => p.Id == projectId, ct);
        if (project is null)
        {
            return NotFound(new { message = "Project not found." });
        }

        if (await _db.CatalogEntries.AnyAsync(e => e.ProjectId == projectId, ct))
            return Conflict(new { message = "In diesem Bereich bestehen Veröffentlichungen. Bitte zuerst zurücknehmen." });

        await using var tx = await _db.Database.BeginTransactionAsync(ct);

        await ProjectDeletion.DeleteAsync(_db, projectId, ct);
        await tx.CommitAsync(ct);
        return NoContent();
    }

    [HttpGet("{projectId:guid}/workspace")]
    [RequireProjectAccess(ProjectAccessLevel.Read)]
    public async Task<ActionResult<ProjectWorkspaceDto>> GetWorkspace(Guid projectId, [FromServices] ViewpointService viewpoints, CancellationToken ct)
    {
        var project = await _db.Projects
            .AsNoTracking()
            .SingleOrDefaultAsync(p => p.Id == projectId, ct);

        if (project is null)
        {
            return NotFound(new { message = "Project not found." });
        }

        var access = HttpContext.Items[nameof(ProjectAccessResult)] as ProjectAccessResult;
        var teamName = access?.TeamName ?? string.Empty;
        var currentUserRole = access?.Role ?? TeamRoles.Viewer;

        var modelRoots = await _db.ModelRoots
            .AsNoTracking()
            .Where(mr => mr.ProjectId == projectId)
            .OrderBy(mr => mr.SortOrder)
            .ThenBy(mr => mr.Name)
            .ToListAsync(ct);

        var packages = await _db.Packages
            .AsNoTracking()
            .Where(pkg => pkg.ProjectId == projectId)
            .OrderBy(pkg => pkg.SortOrder)
            .ThenBy(pkg => pkg.Name)
            .ToListAsync(ct);

        var elements = await _db.ModelElements
            .AsNoTracking()
            .Include(e => e.Tags)
            .Include(e => e.LastReviewedByUser)
            .Include(e => e.OwnerUser)
            .Where(e => e.ProjectId == projectId)
            .OrderBy(e => e.SortOrder)
            .ThenBy(e => e.Title)
            .ToListAsync(ct);

        var relationships = await _db.ModelRelationships
            .AsNoTracking()
            .Include(r => r.ExchangedObjects)
            .Where(r => r.ProjectId == projectId)
            .OrderBy(r => r.Id)
            .ToListAsync(ct);

        var views = await _db.DiagramViews
            .AsNoTracking()
            .AsSplitQuery()
            .Include(v => v.Nodes)
            .Include(v => v.Edges)
            .Include(v => v.UpdatedByUser)
            .Include(v => v.OwnerUser)
            .Where(v => v.ProjectId == projectId)
            .OrderBy(v => v.SortOrder)
            .ThenBy(v => v.Name)
            .ToListAsync(ct);

        var teamShares = await (
            from s in _db.ProjectTeamShares.AsNoTracking()
            join t in _db.Teams.AsNoTracking() on s.TeamId equals t.Id
            where s.ProjectId == projectId
            orderby t.Name
            select new ProjectTeamShareDto(s.TeamId, t.Name, s.Role, s.CreatedAt)
        ).ToListAsync(ct);

        var participatingTeams = new List<ProjectTeamOptionDto>
        {
            new(project.TeamId, teamName)
        };
        participatingTeams.AddRange(teamShares.Select(s => new ProjectTeamOptionDto(s.TeamId, s.TeamName)));
        participatingTeams = participatingTeams
            .OrderBy(t => t.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();

        var (commentDtos, mentionableUsers, assignableOwners) = await LoadRoleGatedDataAsync(projectId, access, ct);

        var synchronizationPoints = await _syncPoints.GetForProjectAsync(projectId, ct);

        var isEmpty =
            modelRoots.Count == 0 &&
            packages.Count == 0 &&
            elements.Count == 0 &&
            relationships.Count == 0 &&
            views.Count == 0;

        var summary = new ProjectSummaryDto(
            project.Id,
            project.TeamId,
            teamName,
            currentUserRole,
            project.Name,
            project.Description,
            project.CreatedAt,
            project.CreatedByUserId,
            isEmpty,
            elements.Count,
            views.Count,
            project.DefaultViewId,
            access?.IsProjectOwnerEditor ?? false,
            access?.EffectiveEditableTeamIds.ToList() ?? [],
            teamShares.Count);

        var workspace = new ProjectWorkspaceDto(
            summary,
            modelRoots.Select(mr => mr.ToDto()).ToList(),
            packages.Select(p => p.ToDto()).ToList(),
            elements.Select(e => e.ToDto()).ToList(),
            relationships.Select(r => r.ToDto()).ToList(),
            views.Select(v => v.ToDto()).ToList(),
            commentDtos,
            mentionableUsers,
            teamShares,
            participatingTeams,
            assignableOwners,
            synchronizationPoints,
            await viewpoints.ListAsync(project.TenantId, false, ct),
            project.TenantId,
            await viewpoints.CanManageAsync(project.TenantId, GetCurrentUserId(), User.HasClaim("isSuperAdmin", "true"), ct));

        return Ok(workspace);
    }

    /// <summary>
    /// Effective permissions of the current user plus role-gated data. Used by open clients after a live
    /// role change (<c>ProjectAccessChanged</c>) or a SignalR reconnect, without reloading the whole model.
    /// </summary>
    [HttpGet("{projectId:guid}/access")]
    [RequireProjectAccess(ProjectAccessLevel.Read)]
    public async Task<ActionResult<ProjectAccessSnapshotDto>> GetAccess(Guid projectId, CancellationToken ct)
    {
        var access = HttpContext.Items[nameof(ProjectAccessResult)] as ProjectAccessResult;
        var (comments, mentionableUsers, assignableOwners) = await LoadRoleGatedDataAsync(projectId, access, ct);
        return Ok(new ProjectAccessSnapshotDto(
            projectId,
            access?.Role ?? TeamRoles.Viewer,
            access?.IsProjectOwnerEditor ?? false,
            access?.EffectiveEditableTeamIds.ToList() ?? [],
            comments,
            mentionableUsers,
            assignableOwners));
    }

    private async Task<(IReadOnlyList<CommentDto> Comments, IReadOnlyList<MentionableUserDto> MentionableUsers, IReadOnlyList<AssignableOwnerDto> AssignableOwners)>
        LoadRoleGatedDataAsync(Guid projectId, ProjectAccessResult? access, CancellationToken ct)
    {
        // Viewers must not see comments or mentionable users; only load for Editor / Commenter roles.
        IReadOnlyList<CommentDto> commentDtos = Array.Empty<CommentDto>();
        IReadOnlyList<MentionableUserDto> mentionableUsers = Array.Empty<MentionableUserDto>();
        if (access?.CanComment == true)
        {
            var comments = await _db.ModelComments
                .AsNoTracking()
                .Include(c => c.AuthorUser)
                .Include(c => c.ResolvedByUser)
                .Where(c => c.ProjectId == projectId)
                .OrderBy(c => c.CreatedAt)
                .ThenBy(c => c.Id)
                .ToListAsync(ct);
            commentDtos = comments.Select(c => c.ToDto()).ToList();

            mentionableUsers = await _commentNotifications.GetMentionableUsersAsync(projectId, ct);
        }

        // Data minimisation: only Editors receive the member directory for owner assignment.
        IReadOnlyList<AssignableOwnerDto> assignableOwners = access?.CanEdit == true
            ? await _ownership.GetAssignableOwnersAsync(projectId, ct)
            : Array.Empty<AssignableOwnerDto>();

        return (commentDtos, mentionableUsers, assignableOwners);
    }

    [HttpPost("{projectId:guid}/tree/reorder")]
    [RequireProjectAccess(ProjectAccessLevel.Edit)]
    public async Task<ActionResult<TreeReorderedEventDto>> ReorderTreeItems(
        Guid projectId,
        [FromBody] ReorderTreeItemsRequest request,
        CancellationToken ct)
    {
        if (request.OrderedIds is null || request.OrderedIds.Count == 0)
        {
            return BadRequest(new { message = "orderedIds must contain at least one item." });
        }

        var distinctIds = request.OrderedIds.Distinct().ToList();
        if (distinctIds.Count != request.OrderedIds.Count)
        {
            return BadRequest(new { message = "orderedIds must not contain duplicates." });
        }

        var access = HttpContext.Items[nameof(ProjectAccessResult)] as ProjectAccessResult ?? ProjectAccessResult.Denied;
        var packageOwners = await _accessService.ResolveEffectivePackageOwnersAsync(projectId, ct);

        Guid? resolvedTargetPackageId = request.TargetPackageId;
        Guid? resolvedTargetModelRootId = request.TargetModelRootId;

        await using var tx = await _db.Database.BeginTransactionAsync(ct);

        switch (request.ItemType)
        {
            case "ModelRoot":
            {
                if (!access.IsProjectOwnerEditor)
                {
                    return StatusCode(StatusCodes.Status403Forbidden, new
                    {
                        message = "Nur Mitglieder des Workspace-Owner-Teams mit der Rolle Bearbeiten können Modelle neu anordnen."
                    });
                }

                var roots = await _db.ModelRoots
                    .Where(r => r.ProjectId == projectId && distinctIds.Contains(r.Id))
                    .ToDictionaryAsync(r => r.Id, ct);

                if (roots.Count != distinctIds.Count)
                {
                    return BadRequest(new { message = "One or more model roots were not found in this project." });
                }

                for (var i = 0; i < distinctIds.Count; i++)
                {
                    roots[distinctIds[i]].SortOrder = i;
                }

                resolvedTargetPackageId = null;
                resolvedTargetModelRootId = null;
                break;
            }

            case "Package":
            {
                var allPackages = await _db.Packages
                    .Where(p => p.ProjectId == projectId)
                    .ToDictionaryAsync(p => p.Id, ct);

                Guid targetModelRootId;
                if (request.TargetPackageId.HasValue)
                {
                    if (!allPackages.TryGetValue(request.TargetPackageId.Value, out var parentPkg))
                    {
                        return BadRequest(new { message = "Target parent package not found in this project." });
                    }
                    if (!access.CanEditPackageOwner(packageOwners.GetValueOrDefault(parentPkg.Id)))
                    {
                        return StatusCode(StatusCodes.Status403Forbidden, new
                        {
                            message = "Keine Schreibberechtigung für das Ziel-Package."
                        });
                    }
                    targetModelRootId = parentPkg.ModelRootId;
                }
                else
                {
                    if (!access.IsProjectOwnerEditor)
                    {
                        return StatusCode(StatusCodes.Status403Forbidden, new
                        {
                            message = "Nur Mitglieder des Workspace-Owner-Teams mit der Rolle Bearbeiten können Top-Level-Packages verschieben."
                        });
                    }

                    if (!request.TargetModelRootId.HasValue)
                    {
                        return BadRequest(new { message = "targetModelRootId is required when moving top-level packages." });
                    }

                    var rootExists = await _db.ModelRoots
                        .AsNoTracking()
                        .AnyAsync(r => r.Id == request.TargetModelRootId.Value && r.ProjectId == projectId, ct);
                    if (!rootExists)
                    {
                        return BadRequest(new { message = "Target model root not found in this project." });
                    }
                    targetModelRootId = request.TargetModelRootId.Value;
                }

                resolvedTargetModelRootId = targetModelRootId;

                foreach (var pkgId in distinctIds)
                {
                    if (!allPackages.TryGetValue(pkgId, out var pkg))
                    {
                        return BadRequest(new { message = "One or more packages were not found in this project." });
                    }

                    if (!access.CanEditPackageOwner(packageOwners.GetValueOrDefault(pkgId)))
                    {
                        return StatusCode(StatusCodes.Status403Forbidden, new
                        {
                            message = $"Keine Schreibberechtigung für Package '{pkg.Name}'."
                        });
                    }

                    if (request.TargetPackageId.HasValue)
                    {
                        if (request.TargetPackageId.Value == pkgId)
                        {
                            return BadRequest(new { message = "A package cannot be moved into itself." });
                        }

                        // Cycle detection: walk from targetParent up to root
                        Guid? cursor = request.TargetPackageId.Value;
                        var visited = new HashSet<Guid> { pkgId };
                        while (cursor.HasValue)
                        {
                            if (!visited.Add(cursor.Value))
                            {
                                return BadRequest(new { message = "Circular package hierarchy is not allowed." });
                            }

                            cursor = allPackages.TryGetValue(cursor.Value, out var curPkg)
                                ? curPkg.ParentPackageId
                                : null;
                        }
                    }
                }

                var packagesByParent = allPackages.Values
                    .Where(p => p.ParentPackageId.HasValue)
                    .GroupBy(p => p.ParentPackageId!.Value)
                    .ToDictionary(g => g.Key, g => g.ToList());

                for (var i = 0; i < distinctIds.Count; i++)
                {
                    var pkg = allPackages[distinctIds[i]];
                    pkg.ParentPackageId = request.TargetPackageId;
                    pkg.SortOrder = i;

                    if (pkg.ModelRootId != targetModelRootId)
                    {
                        // Propagate ModelRootId to entire package subtree
                        var queue = new Queue<Package>();
                        queue.Enqueue(pkg);
                        while (queue.Count > 0)
                        {
                            var current = queue.Dequeue();
                            current.ModelRootId = targetModelRootId;
                            if (packagesByParent.TryGetValue(current.Id, out var children))
                            {
                                foreach (var child in children)
                                {
                                    queue.Enqueue(child);
                                }
                            }
                        }
                    }
                }

                break;
            }

            case "View":
            {
                if (!request.TargetPackageId.HasValue)
                {
                    return BadRequest(new { message = "targetPackageId is required when reordering views." });
                }

                var targetPkgExists = await _db.Packages
                    .AsNoTracking()
                    .AnyAsync(p => p.Id == request.TargetPackageId.Value && p.ProjectId == projectId, ct);
                if (!targetPkgExists)
                {
                    return BadRequest(new { message = "Target package not found in this project." });
                }

                if (!access.CanEditPackageOwner(packageOwners.GetValueOrDefault(request.TargetPackageId.Value)))
                {
                    return StatusCode(StatusCodes.Status403Forbidden, new
                    {
                        message = "Keine Schreibberechtigung für das Ziel-Package."
                    });
                }

                var views = await _db.DiagramViews
                    .Where(v => v.ProjectId == projectId && distinctIds.Contains(v.Id))
                    .ToDictionaryAsync(v => v.Id, ct);

                if (views.Count != distinctIds.Count)
                {
                    return BadRequest(new { message = "One or more views were not found in this project." });
                }

                foreach (var v in views.Values)
                {
                    if (!access.CanEditPackageOwner(packageOwners.GetValueOrDefault(v.PackageId)))
                    {
                        return StatusCode(StatusCodes.Status403Forbidden, new
                        {
                            message = $"Keine Schreibberechtigung für View '{v.Name}'."
                        });
                    }

                    if (v.IsLocked && v.PackageId != request.TargetPackageId.Value)
                    {
                        return Conflict(new
                        {
                            message = $"View '{v.Name}' ist schreibgeschützt und kann nicht verschoben werden."
                        });
                    }
                }

                for (var i = 0; i < distinctIds.Count; i++)
                {
                    var view = views[distinctIds[i]];
                    view.PackageId = request.TargetPackageId.Value;
                    view.SortOrder = i;
                }

                resolvedTargetModelRootId = null;
                break;
            }

            case "Element":
            {
                if (!request.TargetPackageId.HasValue)
                {
                    return BadRequest(new { message = "targetPackageId is required when reordering elements." });
                }

                var targetPkgExists = await _db.Packages
                    .AsNoTracking()
                    .AnyAsync(p => p.Id == request.TargetPackageId.Value && p.ProjectId == projectId, ct);
                if (!targetPkgExists)
                {
                    return BadRequest(new { message = "Target package not found in this project." });
                }

                if (!access.CanEditPackageOwner(packageOwners.GetValueOrDefault(request.TargetPackageId.Value)))
                {
                    return StatusCode(StatusCodes.Status403Forbidden, new
                    {
                        message = "Keine Schreibberechtigung für das Ziel-Package."
                    });
                }

                var elements = await _db.ModelElements
                    .Where(e => e.ProjectId == projectId && distinctIds.Contains(e.Id))
                    .ToDictionaryAsync(e => e.Id, ct);

                if (elements.Count != distinctIds.Count)
                {
                    return BadRequest(new { message = "One or more elements were not found in this project." });
                }

                foreach (var el in elements.Values)
                {
                    if (el.CatalogEntryId.HasValue && el.PackageId != request.TargetPackageId.Value)
                        return StatusCode(403, new { message = "Katalogreferenzen können nicht in ein anderes Package verschoben werden." });

                    if (!access.CanEditPackageOwner(packageOwners.GetValueOrDefault(el.PackageId)))
                    {
                        return StatusCode(StatusCodes.Status403Forbidden, new
                        {
                            message = $"Keine Schreibberechtigung für Element '{el.Title}'."
                        });
                    }
                }

                for (var i = 0; i < distinctIds.Count; i++)
                {
                    var el = elements[distinctIds[i]];
                    el.PackageId = request.TargetPackageId.Value;
                    el.SortOrder = i;
                }

                resolvedTargetModelRootId = null;
                break;
            }

            default:
                return BadRequest(new { message = $"Invalid itemType '{request.ItemType}'. Allowed: ModelRoot, Package, View, Element." });
        }

        await _db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);

        var evt = new TreeReorderedEventDto(
            projectId,
            request.ItemType,
            resolvedTargetPackageId,
            resolvedTargetModelRootId,
            distinctIds);

        await _notifier.TreeReorderedAsync(projectId, evt, ct);

        return Ok(evt);
    }

    private Guid GetCurrentUserId()
    {
        var userIdStr = User.FindFirstValue(ClaimTypes.NameIdentifier) ?? User.FindFirstValue("sub");
        return Guid.TryParse(userIdStr, out var userId) ? userId : Guid.Empty;
    }
}
