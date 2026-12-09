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
[RequireProjectAccess(ProjectAccessLevel.Edit)]
[Route("api/projects/{projectId:guid}/packages")]
public sealed class PackagesController : ControllerBase
{
    private readonly EaToolDbContext _db;
    private readonly CollaborationNotifier _notifier;
    private readonly ProjectAccessService _accessService;

    public PackagesController(
        EaToolDbContext db,
        CollaborationNotifier notifier,
        ProjectAccessService accessService)
    {
        _db = db;
        _notifier = notifier;
        _accessService = accessService;
    }

    [HttpPost]
    public async Task<ActionResult<PackageDto>> CreatePackage(
        Guid projectId,
        [FromBody] CreatePackageRequest request,
        CancellationToken ct)
    {
        var access = HttpContext.Items[nameof(ProjectAccessResult)] as ProjectAccessResult ?? ProjectAccessResult.Denied;

        if (string.IsNullOrWhiteSpace(request.Name))
        {
            return BadRequest(new { message = "Package name is required." });
        }

        var modelRootExists = await _db.ModelRoots
            .AnyAsync(m => m.Id == request.ModelRootId && m.ProjectId == projectId, ct);
        if (!modelRootExists)
        {
            return BadRequest(new { message = "Model root not found in this project." });
        }

        if (request.ParentPackageId.HasValue)
        {
            var parent = await _db.Packages
                .AsNoTracking()
                .SingleOrDefaultAsync(p => p.Id == request.ParentPackageId.Value && p.ProjectId == projectId, ct);
            if (parent is null)
            {
                return BadRequest(new { message = "Parent package not found in this project." });
            }

            if (parent.ModelRootId != request.ModelRootId)
            {
                return BadRequest(new { message = "Parent package must belong to the same model root." });
            }

            if (!await _accessService.CanEditPackageAsync(access, projectId, parent.Id, ct))
            {
                return StatusCode(StatusCodes.Status403Forbidden, new
                {
                    message = "Keine Schreibberechtigung für das übergeordnete Package."
                });
            }
        }
        else if (!access.IsProjectOwnerEditor)
        {
            return StatusCode(StatusCodes.Status403Forbidden, new
            {
                message = "Nur Mitglieder des Workspace-Owner-Teams mit der Rolle Bearbeiten können Top-Level-Packages anlegen."
            });
        }

        Guid? validatedOwnerTeamId = null;
        if (request.OwnerTeamId.HasValue)
        {
            var participating = await _accessService.GetParticipatingTeamIdsAsync(projectId, ct);
            if (!participating.Contains(request.OwnerTeamId.Value))
            {
                return BadRequest(new { message = "Das zugewiesene Abteilungs-Team hat keinen Zugriff auf diesen Workspace." });
            }

            if (!access.IsProjectOwnerEditor && !access.EffectiveEditableTeamIds.Contains(request.OwnerTeamId.Value))
            {
                return StatusCode(StatusCodes.Status403Forbidden, new
                {
                    message = "Du kannst Unter-Packages nur deiner eigenen Abteilung zuweisen."
                });
            }

            validatedOwnerTeamId = request.OwnerTeamId.Value;
        }

        var nextSortOrder = request.SortOrder ??
            (await _db.Packages
                .Where(p => p.ProjectId == projectId && p.ModelRootId == request.ModelRootId && p.ParentPackageId == request.ParentPackageId)
                .Select(p => (int?)p.SortOrder)
                .MaxAsync(ct) ?? -1) + 1;

        var pkg = new Package
        {
            Id = Guid.NewGuid(),
            ProjectId = projectId,
            ModelRootId = request.ModelRootId,
            ParentPackageId = request.ParentPackageId,
            OwnerTeamId = validatedOwnerTeamId,
            Name = request.Name.Trim(),
            Description = request.Description ?? string.Empty,
            SortOrder = nextSortOrder
        };

        _db.Packages.Add(pkg);
        await _db.SaveChangesAsync(ct);

        var dto = pkg.ToDto();
        await _notifier.PackageCreatedAsync(projectId, dto, ct);

        return StatusCode(StatusCodes.Status201Created, dto);
    }

    [HttpPatch("{packageId:guid}")]
    public async Task<ActionResult<PackageDto>> PatchPackage(
        Guid projectId,
        Guid packageId,
        [FromBody] PatchPackageRequest request,
        CancellationToken ct)
    {
        var access = HttpContext.Items[nameof(ProjectAccessResult)] as ProjectAccessResult ?? ProjectAccessResult.Denied;

        var pkg = await _db.Packages
            .SingleOrDefaultAsync(p => p.Id == packageId && p.ProjectId == projectId, ct);

        if (pkg is null)
        {
            return NotFound(new { message = "Package not found." });
        }

        var owners = await _accessService.ResolveEffectivePackageOwnersAsync(projectId, ct);
        if (!access.CanEditPackageOwner(owners.GetValueOrDefault(packageId)))
        {
            return StatusCode(StatusCodes.Status403Forbidden, new
            {
                message = "Keine Schreibberechtigung für dieses Package."
            });
        }

        if (request.Name is not null)
        {
            if (string.IsNullOrWhiteSpace(request.Name))
            {
                return BadRequest(new { message = "Package name cannot be empty." });
            }

            pkg.Name = request.Name.Trim();
        }

        if (request.Description is not null)
        {
            pkg.Description = request.Description;
        }

        if (request.ParentPackageIdSpecified)
        {
            if (request.ParentPackageId.HasValue)
            {
                var newParentId = request.ParentPackageId.Value;
                if (newParentId == packageId)
                {
                    return BadRequest(new { message = "A package cannot be its own parent." });
                }

                var allPackages = await _db.Packages
                    .AsNoTracking()
                    .Where(p => p.ProjectId == projectId && p.ModelRootId == pkg.ModelRootId)
                    .ToDictionaryAsync(p => p.Id, ct);

                if (!allPackages.TryGetValue(newParentId, out _))
                {
                    return BadRequest(new { message = "Parent package not found in the same model root." });
                }

                // Cycle check
                Guid? cursor = newParentId;
                var visited = new HashSet<Guid> { packageId };
                while (cursor.HasValue)
                {
                    if (!visited.Add(cursor.Value))
                    {
                        return BadRequest(new { message = "Circular package hierarchy is not allowed." });
                    }

                    cursor = allPackages.TryGetValue(cursor.Value, out var parentPkg)
                        ? parentPkg.ParentPackageId
                        : null;
                }

                if (!access.CanEditPackageOwner(owners.GetValueOrDefault(newParentId)))
                {
                    return StatusCode(StatusCodes.Status403Forbidden, new
                    {
                        message = "Keine Schreibberechtigung für das Ziel-Package."
                    });
                }

                pkg.ParentPackageId = newParentId;
            }
            else
            {
                if (!access.IsProjectOwnerEditor)
                {
                    return StatusCode(StatusCodes.Status403Forbidden, new
                    {
                        message = "Nur Mitglieder des Workspace-Owner-Teams mit der Rolle Bearbeiten können Packages auf die oberste Ebene verschieben."
                    });
                }

                pkg.ParentPackageId = null;
            }
        }

        if (request.OwnerTeamIdSpecified)
        {
            if (!access.IsProjectOwnerEditor)
            {
                return StatusCode(StatusCodes.Status403Forbidden, new
                {
                    message = "Nur Mitglieder des Workspace-Owner-Teams mit der Rolle Bearbeiten können die Pflegehoheit eines Packages ändern."
                });
            }

            if (request.OwnerTeamId.HasValue)
            {
                var participating = await _accessService.GetParticipatingTeamIdsAsync(projectId, ct);
                if (!participating.Contains(request.OwnerTeamId.Value))
                {
                    return BadRequest(new { message = "Das zugewiesene Abteilungs-Team hat keinen Zugriff auf diesen Workspace." });
                }

                pkg.OwnerTeamId = request.OwnerTeamId.Value;
            }
            else
            {
                pkg.OwnerTeamId = null;
            }
        }

        await _db.SaveChangesAsync(ct);

        var dto = pkg.ToDto();
        await _notifier.PackageUpdatedAsync(projectId, dto, ct);

        return Ok(dto);
    }

    [HttpDelete("{packageId:guid}")]
    public async Task<IActionResult> DeletePackage(Guid projectId, Guid packageId, CancellationToken ct)
    {
        var access = HttpContext.Items[nameof(ProjectAccessResult)] as ProjectAccessResult ?? ProjectAccessResult.Denied;

        var allPackages = await _db.Packages
            .AsNoTracking()
            .Where(p => p.ProjectId == projectId)
            .Select(p => new { p.Id, p.ParentPackageId })
            .ToListAsync(ct);

        if (!allPackages.Any(p => p.Id == packageId))
        {
            return NotFound(new { message = "Package not found." });
        }

        var owners = await _accessService.ResolveEffectivePackageOwnersAsync(projectId, ct);

        // Collect packageId and all descendants via BFS
        var subtreeIds = new HashSet<Guid> { packageId };
        var queue = new Queue<Guid>();
        queue.Enqueue(packageId);

        while (queue.Count > 0)
        {
            var current = queue.Dequeue();
            foreach (var child in allPackages.Where(p => p.ParentPackageId == current))
            {
                if (subtreeIds.Add(child.Id))
                {
                    queue.Enqueue(child.Id);
                }
            }
        }

        foreach (var idInSubtree in subtreeIds)
        {
            if (!access.CanEditPackageOwner(owners.GetValueOrDefault(idInSubtree)))
            {
                return StatusCode(StatusCodes.Status403Forbidden, new
                {
                    message = "Keine Schreibberechtigung zum Löschen dieses Packages oder eines enthaltenen Abteilungs-Unterordners."
                });
            }
        }

        var packageIdList = subtreeIds.ToList();

        var lockedViewNames = await _db.DiagramViews
            .AsNoTracking()
            .Where(v => v.ProjectId == projectId && packageIdList.Contains(v.PackageId) && v.IsLocked)
            .Select(v => v.Name)
            .Take(5)
            .ToListAsync(ct);

        if (lockedViewNames.Count > 0)
        {
            return Conflict(new
            {
                message = $"Das Package enthält schreibgeschützte Views ({string.Join(", ", lockedViewNames)}). Bitte hebe zuerst den Schreibschutz auf."
            });
        }

        var elementIds = await _db.ModelElements
            .Where(e => e.ProjectId == projectId && packageIdList.Contains(e.PackageId))
            .Select(e => e.Id)
            .ToListAsync(ct);

        if (await _db.CatalogEntries.AnyAsync(e => elementIds.Contains(e.SourceElementId), ct))
            return Conflict(new { message = "In diesem Bereich bestehen Veröffentlichungen. Bitte zuerst zurücknehmen." });

        var plateauConflict = await SynchronizationPointCleanupHelper.FindBlockingPlateauReferenceAsync(_db, projectId, elementIds, ct);
        if (plateauConflict is not null)
        {
            return Conflict(new { message = plateauConflict });
        }

        await using var tx = await _db.Database.BeginTransactionAsync(ct);
        await RelationshipRuleService.LockWorkspaceAsync(_db, projectId, ct);

        var viewIds = await _db.DiagramViews
            .Where(v => v.ProjectId == projectId && packageIdList.Contains(v.PackageId))
            .Select(v => v.Id)
            .ToListAsync(ct);

        if (elementIds.Count > 0)
        {
            var relIds = await _db.ModelRelationships
                .Where(r => r.ProjectId == projectId && (elementIds.Contains(r.SourceElementId!.Value) || elementIds.Contains(r.TargetElementId!.Value)))
                .Select(r => r.Id)
                .ToListAsync(ct);
            relIds = await RelationshipCascadeHelper.CollectRelationshipsAsync(_db, projectId, relIds, ct);

            var nodeIdsForElements = await _db.ViewNodes
                .Where(n => elementIds.Contains(n.ElementId))
                .Select(n => n.Id)
                .ToListAsync(ct);

            if (relIds.Count > 0)
            {
                await _db.ViewEdges.Where(e => relIds.Contains(e.RelationshipId)).ExecuteDeleteAsync(ct);
            }

            if (nodeIdsForElements.Count > 0)
            {
                await _db.ViewEdges.Where(e => nodeIdsForElements.Contains(e.SourceNodeId!.Value) || nodeIdsForElements.Contains(e.TargetNodeId!.Value)).ExecuteDeleteAsync(ct);
                await _db.ViewNodes.Where(n => nodeIdsForElements.Contains(n.Id)).ExecuteDeleteAsync(ct);
            }

            if (relIds.Count > 0)
            {
                await CommentCleanupHelper.DeleteForTargetsAsync(_db, projectId, CommentTargetTypes.Relationship, relIds, ct);
                await _db.ModelRelationships.Where(r => relIds.Contains(r.Id)).ExecuteDeleteAsync(ct);
            }

            await CommentCleanupHelper.DeleteForTargetsAsync(_db, projectId, CommentTargetTypes.Element, elementIds, ct);
            await SynchronizationPointCleanupHelper.CleanupForDeletedElementsAsync(_db, projectId, elementIds, ct);
            await _db.ElementTags.Where(t => elementIds.Contains(t.ElementId)).ExecuteDeleteAsync(ct);
            await _db.ApplicationSuccessions.Where(s => elementIds.Contains(s.PredecessorElementId) || elementIds.Contains(s.SuccessorElementId)).ExecuteDeleteAsync(ct);
            await _db.ModelElements.Where(e => elementIds.Contains(e.Id)).ExecuteDeleteAsync(ct);
        }

        var clearedDefault = 0;
        if (viewIds.Count > 0)
        {
            clearedDefault = await _db.Projects
                .Where(p => p.Id == projectId && p.DefaultViewId != null && viewIds.Contains(p.DefaultViewId.Value))
                .ExecuteUpdateAsync(s => s.SetProperty(p => p.DefaultViewId, (Guid?)null), ct);
            await CommentCleanupHelper.DeleteForTargetsAsync(_db, projectId, CommentTargetTypes.View, viewIds, ct);
            await _db.ViewEdges.Where(e => viewIds.Contains(e.ViewId)).ExecuteDeleteAsync(ct);
            await _db.ViewNodes.Where(n => viewIds.Contains(n.ViewId)).ExecuteDeleteAsync(ct);
            await _db.DiagramViews.Where(v => viewIds.Contains(v.Id)).ExecuteDeleteAsync(ct);
        }

        await _db.Packages
            .Where(p => packageIdList.Contains(p.Id) && p.ParentPackageId != null)
            .ExecuteUpdateAsync(s => s.SetProperty(p => p.ParentPackageId, (Guid?)null), ct);
        await _db.Packages.Where(p => packageIdList.Contains(p.Id)).ExecuteDeleteAsync(ct);

        await tx.CommitAsync(ct);
        await _notifier.PackageDeletedAsync(projectId, packageId, ct);

        if (clearedDefault > 0)
        {
            var proj = await _db.Projects
                .AsNoTracking()
                .Where(p => p.Id == projectId)
                .Select(p => new ProjectUpdatedEventDto(p.Id, p.Name, p.Description, p.DefaultViewId))
                .SingleOrDefaultAsync(ct);
            if (proj is not null)
            {
                await _notifier.ProjectUpdatedAsync(projectId, proj, ct);
            }
        }

        return NoContent();
    }
}
