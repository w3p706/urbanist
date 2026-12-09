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
[Route("api/projects/{projectId:guid}/model-roots")]
public sealed class ModelRootsController : ControllerBase
{
    private readonly EaToolDbContext _db;
    private readonly CollaborationNotifier _notifier;

    public ModelRootsController(EaToolDbContext db, CollaborationNotifier notifier)
    {
        _db = db;
        _notifier = notifier;
    }

    [HttpPost]
    public async Task<ActionResult<ModelRootDto>> CreateModelRoot(
        Guid projectId,
        [FromBody] CreateModelRootRequest request,
        CancellationToken ct)
    {
        var access = HttpContext.Items[nameof(ProjectAccessResult)] as ProjectAccessResult;
        if (access is null || !access.IsProjectOwnerEditor)
        {
            return StatusCode(StatusCodes.Status403Forbidden, new
            {
                message = "Nur Mitglieder des Workspace-Owner-Teams mit der Rolle Bearbeiten können neue Modelle anlegen."
            });
        }

        if (!await _db.Projects.AnyAsync(p => p.Id == projectId, ct))
        {
            return NotFound(new { message = "Project not found." });
        }

        if (string.IsNullOrWhiteSpace(request.Name))
        {
            return BadRequest(new { message = "Model root name is required." });
        }

        if (!ModelNotations.IsValid(request.Notation))
        {
            return BadRequest(new { message = $"Invalid notation '{request.Notation}'. Allowed values: {string.Join(", ", ModelNotations.Allowed)}." });
        }

        var nextSortOrder = request.SortOrder ??
            (await _db.ModelRoots
                .Where(m => m.ProjectId == projectId)
                .Select(m => (int?)m.SortOrder)
                .MaxAsync(ct) ?? -1) + 1;

        var modelRoot = new ModelRoot
        {
            Id = Guid.NewGuid(),
            ProjectId = projectId,
            Name = request.Name.Trim(),
            Notation = request.Notation,
            SortOrder = nextSortOrder
        };

        _db.ModelRoots.Add(modelRoot);
        await _db.SaveChangesAsync(ct);

        var dto = modelRoot.ToDto();
        await _notifier.ModelRootCreatedAsync(projectId, dto, ct);

        return StatusCode(StatusCodes.Status201Created, dto);
    }

    [HttpDelete("{modelRootId:guid}")]
    public async Task<IActionResult> DeleteModelRoot(Guid projectId, Guid modelRootId, CancellationToken ct)
    {
        var access = HttpContext.Items[nameof(ProjectAccessResult)] as ProjectAccessResult;
        if (access is null || !access.IsProjectOwnerEditor)
        {
            return StatusCode(StatusCodes.Status403Forbidden, new
            {
                message = "Nur Mitglieder des Workspace-Owner-Teams mit der Rolle Bearbeiten können Modelle löschen."
            });
        }

        var exists = await _db.ModelRoots.AnyAsync(m => m.Id == modelRootId && m.ProjectId == projectId, ct);
        if (!exists)
        {
            return NotFound(new { message = "Model root not found." });
        }

        var packageIds = await _db.Packages
            .Where(p => p.ProjectId == projectId && p.ModelRootId == modelRootId)
            .Select(p => p.Id)
            .ToListAsync(ct);

        var rootElementIds = await _db.ModelElements
            .AsNoTracking()
            .Where(e => e.ProjectId == projectId && packageIds.Contains(e.PackageId))
            .Select(e => e.Id)
            .ToListAsync(ct);
        var plateauConflict = await SynchronizationPointCleanupHelper.FindBlockingPlateauReferenceAsync(_db, projectId, rootElementIds, ct);
        if (plateauConflict is not null)
        {
            return Conflict(new { message = plateauConflict });
        }

        await using var tx = await _db.Database.BeginTransactionAsync(ct);
        await RelationshipRuleService.LockWorkspaceAsync(_db, projectId, ct);

        var clearedDefault = 0;
        if (packageIds.Count > 0)
        {
            var viewIds = await _db.DiagramViews
                .Where(v => v.ProjectId == projectId && packageIds.Contains(v.PackageId))
                .Select(v => v.Id)
                .ToListAsync(ct);

            var elementIds = await _db.ModelElements
                .Where(e => e.ProjectId == projectId && packageIds.Contains(e.PackageId))
                .Select(e => e.Id)
                .ToListAsync(ct);

            if (await _db.CatalogEntries.AnyAsync(e => elementIds.Contains(e.SourceElementId), ct))
                return Conflict(new { message = "In diesem Bereich bestehen Veröffentlichungen. Bitte zuerst zurücknehmen." });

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
                .Where(p => packageIds.Contains(p.Id) && p.ParentPackageId != null)
                .ExecuteUpdateAsync(s => s.SetProperty(p => p.ParentPackageId, (Guid?)null), ct);
            await _db.Packages.Where(p => packageIds.Contains(p.Id)).ExecuteDeleteAsync(ct);
        }

        await _db.ModelRoots.Where(m => m.Id == modelRootId && m.ProjectId == projectId).ExecuteDeleteAsync(ct);

        await tx.CommitAsync(ct);
        await _notifier.ModelRootDeletedAsync(projectId, modelRootId, ct);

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
