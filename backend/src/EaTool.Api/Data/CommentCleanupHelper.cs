using Microsoft.EntityFrameworkCore;

namespace EaTool.Api.Data;

public static class CommentCleanupHelper
{
    public static async Task DeleteForTargetsAsync(
        EaToolDbContext db,
        Guid projectId,
        string targetType,
        IReadOnlyCollection<Guid> targetIds,
        CancellationToken ct = default)
    {
        if (targetIds.Count == 0)
        {
            return;
        }

        var commentIds = await db.ModelComments
            .Where(c => c.ProjectId == projectId &&
                        c.TargetType == targetType &&
                        targetIds.Contains(c.TargetId))
            .Select(c => c.Id)
            .ToListAsync(ct);

        if (commentIds.Count == 0)
        {
            return;
        }

        await db.PendingCommentNotifications
            .Where(n => commentIds.Contains(n.CommentId))
            .ExecuteDeleteAsync(ct);

        await db.InboxNotifications
            .Where(n => commentIds.Contains(n.CommentId))
            .ExecuteDeleteAsync(ct);

        // Delete replies first to satisfy self-referencing FK (DeleteBehavior.Restrict)
        await db.ModelComments
            .Where(c => c.ProjectId == projectId &&
                        c.TargetType == targetType &&
                        targetIds.Contains(c.TargetId) &&
                        c.ParentCommentId != null)
            .ExecuteDeleteAsync(ct);

        await db.ModelComments
            .Where(c => c.ProjectId == projectId &&
                        c.TargetType == targetType &&
                        targetIds.Contains(c.TargetId))
            .ExecuteDeleteAsync(ct);
    }

    public static async Task DeleteForProjectAsync(
        EaToolDbContext db,
        Guid projectId,
        CancellationToken ct = default)
    {
        await db.PendingCommentNotifications
            .Where(n => n.ProjectId == projectId)
            .ExecuteDeleteAsync(ct);

        await db.InboxNotifications
            .Where(n => n.ProjectId == projectId)
            .ExecuteDeleteAsync(ct);

        await db.ModelComments
            .Where(c => c.ProjectId == projectId && c.ParentCommentId != null)
            .ExecuteDeleteAsync(ct);

        await db.ModelComments
            .Where(c => c.ProjectId == projectId)
            .ExecuteDeleteAsync(ct);
    }
}
