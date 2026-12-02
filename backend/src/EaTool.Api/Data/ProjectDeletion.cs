using Microsoft.EntityFrameworkCore;

namespace EaTool.Api.Data;

internal static class ProjectDeletion
{
    internal static async Task DeleteAsync(EaToolDbContext db, Guid projectId, CancellationToken ct)
    {
        var chatThreadIds = await db.ModelChatThreads
            .Where(t => t.ProjectId == projectId)
            .Select(t => t.Id)
            .ToListAsync(ct);
        if (chatThreadIds.Count > 0)
        {
            await db.ModelChatMessages.Where(m => chatThreadIds.Contains(m.ThreadId)).ExecuteDeleteAsync(ct);
            await db.ModelChatThreads.Where(t => t.ProjectId == projectId).ExecuteDeleteAsync(ct);
        }

        await CommentCleanupHelper.DeleteForProjectAsync(db, projectId, ct);
        await SynchronizationPointCleanupHelper.DeleteForProjectAsync(db, projectId, ct);

        var viewIds = await db.DiagramViews
            .Where(v => v.ProjectId == projectId)
            .Select(v => v.Id)
            .ToListAsync(ct);

        if (viewIds.Count > 0)
        {
            await db.ViewEdges.Where(e => viewIds.Contains(e.ViewId)).ExecuteDeleteAsync(ct);
            await db.ViewNodes.Where(n => viewIds.Contains(n.ViewId)).ExecuteDeleteAsync(ct);
            await db.DiagramViews.Where(v => v.ProjectId == projectId).ExecuteDeleteAsync(ct);
        }

        await db.ModelRelationships.Where(r => r.ProjectId == projectId).ExecuteDeleteAsync(ct);

        var elementIds = await db.ModelElements
            .Where(e => e.ProjectId == projectId)
            .Select(e => e.Id)
            .ToListAsync(ct);

        if (elementIds.Count > 0)
        {
            await db.ElementTags.Where(t => elementIds.Contains(t.ElementId)).ExecuteDeleteAsync(ct);
            await db.ModelElements.Where(e => e.ProjectId == projectId).ExecuteDeleteAsync(ct);
        }

        // Clear self-referencing ParentPackageId before deleting packages
        await db.Packages
            .Where(p => p.ProjectId == projectId && p.ParentPackageId != null)
            .ExecuteUpdateAsync(s => s.SetProperty(p => p.ParentPackageId, (Guid?)null), ct);
        await db.Packages.Where(p => p.ProjectId == projectId).ExecuteDeleteAsync(ct);
        await db.ModelRoots.Where(mr => mr.ProjectId == projectId).ExecuteDeleteAsync(ct);
        await db.Projects.Where(p => p.Id == projectId).ExecuteDeleteAsync(ct);
    }
}
