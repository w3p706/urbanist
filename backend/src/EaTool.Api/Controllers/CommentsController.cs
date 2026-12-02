using System.Security.Claims;
using EaTool.Api.Contracts;
using EaTool.Api.Data;
using EaTool.Api.Domain;
using EaTool.Api.Filters;
using EaTool.Api.Services;
using EaTool.Api.Services.Email;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace EaTool.Api.Controllers;

[ApiController]
[Authorize]
[RequireProjectAccess(ProjectAccessLevel.Comment)]
[Route("api/projects/{projectId:guid}/comments")]
public sealed class CommentsController : ControllerBase
{
    private const int MaxBodyLength = 4000;

    private readonly EaToolDbContext _db;
    private readonly CollaborationNotifier _notifier;
    private readonly CommentNotificationService _notifications;
    private readonly TimeProvider _timeProvider;

    public CommentsController(
        EaToolDbContext db,
        CollaborationNotifier notifier,
        CommentNotificationService notifications,
        TimeProvider timeProvider)
    {
        _db = db;
        _notifier = notifier;
        _notifications = notifications;
        _timeProvider = timeProvider;
    }

    [HttpGet("mentionable-users")]
    public async Task<ActionResult<IReadOnlyList<MentionableUserDto>>> GetMentionableUsers(
        Guid projectId,
        CancellationToken ct = default)
    {
        var users = await _notifications.GetMentionableUsersAsync(projectId, ct);
        return Ok(users);
    }

    [HttpGet]
    public async Task<ActionResult<IReadOnlyList<CommentDto>>> GetComments(
        Guid projectId,
        [FromQuery] string? targetType,
        [FromQuery] Guid? targetId,
        [FromQuery] bool includeResolved = true,
        CancellationToken ct = default)
    {
        if (targetType is not null && !CommentTargetTypes.IsValid(targetType))
        {
            return BadRequest(new
            {
                message = $"Invalid targetType '{targetType}'. Allowed values: {string.Join(", ", CommentTargetTypes.Allowed)}."
            });
        }

        var query = _db.ModelComments
            .AsNoTracking()
            .Include(c => c.AuthorUser)
            .Include(c => c.ResolvedByUser)
            .Where(c => c.ProjectId == projectId);

        if (targetType is not null)
        {
            query = query.Where(c => c.TargetType == targetType);
        }

        if (targetId.HasValue)
        {
            query = query.Where(c => c.TargetId == targetId.Value);
        }

        var items = await query
            .OrderBy(c => c.CreatedAt)
            .ThenBy(c => c.Id)
            .ToListAsync(ct);

        if (!includeResolved)
        {
            var resolvedRootIds = items
                .Where(c => c.ParentCommentId is null && c.IsResolved)
                .Select(c => c.Id)
                .ToHashSet();

            items = items
                .Where(c => !resolvedRootIds.Contains(c.Id) &&
                            (!c.ParentCommentId.HasValue || !resolvedRootIds.Contains(c.ParentCommentId.Value)))
                .ToList();
        }

        return Ok(items.Select(c => c.ToDto()).ToList());
    }

    [HttpPost]
    public async Task<ActionResult<CommentDto>> CreateComment(
        Guid projectId,
        [FromBody] CreateCommentRequest request,
        CancellationToken ct)
    {
        var userId = GetCurrentUserId();
        if (userId == Guid.Empty)
        {
            return Unauthorized();
        }

        if (!CommentTargetTypes.IsValid(request.TargetType))
        {
            return BadRequest(new
            {
                message = $"Invalid targetType '{request.TargetType}'. Allowed values: {string.Join(", ", CommentTargetTypes.Allowed)}."
            });
        }

        var trimmedBody = request.Body?.Trim() ?? string.Empty;
        if (trimmedBody.Length == 0)
        {
            return BadRequest(new { message = "Comment body is required." });
        }

        if (trimmedBody.Length > MaxBodyLength)
        {
            return BadRequest(new { message = $"Comment body cannot exceed {MaxBodyLength} characters." });
        }

        var targetExists = await TargetExistsAsync(projectId, request.TargetType, request.TargetId, ct);
        if (!targetExists)
        {
            return NotFound(new { message = $"Target {request.TargetType} not found in this project." });
        }

        if (request.ParentCommentId.HasValue)
        {
            var parent = await _db.ModelComments
                .AsNoTracking()
                .SingleOrDefaultAsync(c => c.Id == request.ParentCommentId.Value && c.ProjectId == projectId, ct);

            if (parent is null)
            {
                return NotFound(new { message = "Parent comment not found in this project." });
            }

            if (parent.ParentCommentId.HasValue)
            {
                return BadRequest(new { message = "Nested replies to replies are not supported. Reply to the root comment instead." });
            }

            if (!string.Equals(parent.TargetType, request.TargetType, StringComparison.Ordinal) ||
                parent.TargetId != request.TargetId)
            {
                return BadRequest(new { message = "Reply target must match the parent comment target." });
            }
        }

        var comment = new ModelComment
        {
            Id = Guid.NewGuid(),
            ProjectId = projectId,
            TargetType = request.TargetType,
            TargetId = request.TargetId,
            ParentCommentId = request.ParentCommentId,
            AuthorUserId = userId,
            Body = trimmedBody,
            IsResolved = false,
            CreatedAt = _timeProvider.GetUtcNow().UtcDateTime
        };

        _db.ModelComments.Add(comment);
        await _notifications.QueueForNewCommentAsync(comment, request.MentionedUserIds, ct);
        await _db.SaveChangesAsync(ct);

        var loaded = await _db.ModelComments
            .AsNoTracking()
            .Include(c => c.AuthorUser)
            .Include(c => c.ResolvedByUser)
            .SingleAsync(c => c.Id == comment.Id, ct);

        var dto = loaded.ToDto();
        await _notifier.CommentCreatedAsync(projectId, dto, ct);
        await _notifications.PublishInboxAsync(ct);

        return StatusCode(StatusCodes.Status201Created, dto);
    }

    [HttpPatch("{commentId:guid}")]
    public async Task<ActionResult<CommentDto>> UpdateComment(
        Guid projectId,
        Guid commentId,
        [FromBody] UpdateCommentRequest request,
        CancellationToken ct)
    {
        var userId = GetCurrentUserId();
        if (userId == Guid.Empty)
        {
            return Unauthorized();
        }

        var trimmedBody = request.Body?.Trim() ?? string.Empty;
        if (trimmedBody.Length == 0)
        {
            return BadRequest(new { message = "Comment body cannot be empty." });
        }

        if (trimmedBody.Length > MaxBodyLength)
        {
            return BadRequest(new { message = $"Comment body cannot exceed {MaxBodyLength} characters." });
        }

        var comment = await _db.ModelComments
            .Include(c => c.AuthorUser)
            .Include(c => c.ResolvedByUser)
            .SingleOrDefaultAsync(c => c.Id == commentId && c.ProjectId == projectId, ct);

        if (comment is null)
        {
            return NotFound(new { message = "Comment not found." });
        }

        if (comment.AuthorUserId != userId)
        {
            return StatusCode(StatusCodes.Status403Forbidden, new
            {
                message = "Only the author of a comment can edit its content."
            });
        }

        comment.Body = trimmedBody;
        comment.UpdatedAt = _timeProvider.GetUtcNow().UtcDateTime;

        await _notifications.QueueNewMentionsOnEditAsync(comment, request.MentionedUserIds, ct);
        await _db.SaveChangesAsync(ct);

        var dto = comment.ToDto();
        await _notifier.CommentUpdatedAsync(projectId, dto, ct);
        await _notifications.PublishInboxAsync(ct);

        return Ok(dto);
    }

    [HttpPatch("{commentId:guid}/resolve")]
    public async Task<ActionResult<CommentDto>> ResolveComment(
        Guid projectId,
        Guid commentId,
        [FromBody] ResolveCommentRequest request,
        CancellationToken ct)
    {
        var userId = GetCurrentUserId();
        if (userId == Guid.Empty)
        {
            return Unauthorized();
        }

        var comment = await _db.ModelComments
            .Include(c => c.AuthorUser)
            .Include(c => c.ResolvedByUser)
            .SingleOrDefaultAsync(c => c.Id == commentId && c.ProjectId == projectId, ct);

        if (comment is null)
        {
            return NotFound(new { message = "Comment not found." });
        }

        if (comment.ParentCommentId.HasValue)
        {
            return BadRequest(new { message = "Only root comment threads can be resolved or reopened." });
        }

        comment.IsResolved = request.IsResolved;
        if (request.IsResolved)
        {
            comment.ResolvedAt = DateTime.UtcNow;
            comment.ResolvedByUserId = userId;
        }
        else
        {
            comment.ResolvedAt = null;
            comment.ResolvedByUserId = null;
        }

        await _db.SaveChangesAsync(ct);

        var reloaded = await _db.ModelComments
            .AsNoTracking()
            .Include(c => c.AuthorUser)
            .Include(c => c.ResolvedByUser)
            .SingleAsync(c => c.Id == comment.Id, ct);

        var dto = reloaded.ToDto();
        await _notifier.CommentUpdatedAsync(projectId, dto, ct);

        return Ok(dto);
    }

    [HttpDelete("{commentId:guid}")]
    public async Task<IActionResult> DeleteComment(
        Guid projectId,
        Guid commentId,
        CancellationToken ct)
    {
        var userId = GetCurrentUserId();
        if (userId == Guid.Empty)
        {
            return Unauthorized();
        }

        var comment = await _db.ModelComments
            .AsNoTracking()
            .SingleOrDefaultAsync(c => c.Id == commentId && c.ProjectId == projectId, ct);

        if (comment is null)
        {
            return NotFound(new { message = "Comment not found." });
        }

        var access = HttpContext.Items[nameof(ProjectAccessResult)] as ProjectAccessResult;
        var canDelete = comment.AuthorUserId == userId || (access?.CanEdit ?? false);
        if (!canDelete)
        {
            return StatusCode(StatusCodes.Status403Forbidden, new
            {
                message = "Nur die Autorin oder der Autor des Kommentars oder Mitglieder mit der Rolle Bearbeiten können diesen Kommentar löschen."
            });
        }

        await using var tx = await _db.Database.BeginTransactionAsync(ct);

        var replyIds = await _db.ModelComments
            .Where(c => c.ProjectId == projectId && c.ParentCommentId == commentId)
            .Select(c => c.Id)
            .ToListAsync(ct);

        var allDeletedIds = new List<Guid>(replyIds.Count + 1) { commentId };
        allDeletedIds.AddRange(replyIds);

        await _db.PendingCommentNotifications
            .Where(n => allDeletedIds.Contains(n.CommentId))
            .ExecuteDeleteAsync(ct);

        var inboxRecipientIds = await _db.InboxNotifications
            .Where(n => allDeletedIds.Contains(n.CommentId))
            .Select(n => n.RecipientUserId)
            .Distinct()
            .ToListAsync(ct);
        await _db.InboxNotifications
            .Where(n => allDeletedIds.Contains(n.CommentId))
            .ExecuteDeleteAsync(ct);

        // Delete replies first (self-referencing FK uses DeleteBehavior.Restrict)
        await _db.ModelComments
            .Where(c => c.ProjectId == projectId && c.ParentCommentId == commentId)
            .ExecuteDeleteAsync(ct);

        await _db.ModelComments
            .Where(c => c.Id == commentId && c.ProjectId == projectId)
            .ExecuteDeleteAsync(ct);

        await tx.CommitAsync(ct);
        await _notifier.CommentDeletedAsync(projectId, commentId, ct);
        foreach (var recipientId in inboxRecipientIds)
        {
            await _notifier.InboxInvalidatedAsync(recipientId, ct);
        }

        return NoContent();
    }

    private Task<bool> TargetExistsAsync(Guid projectId, string targetType, Guid targetId, CancellationToken ct) =>
        targetType switch
        {
            CommentTargetTypes.View => _db.DiagramViews.AsNoTracking().AnyAsync(v => v.Id == targetId && v.ProjectId == projectId, ct),
            CommentTargetTypes.Element => _db.ModelElements.AsNoTracking().AnyAsync(e => e.Id == targetId && e.ProjectId == projectId, ct),
            CommentTargetTypes.Relationship => _db.ModelRelationships.AsNoTracking().AnyAsync(r => r.Id == targetId && r.ProjectId == projectId, ct),
            _ => Task.FromResult(false)
        };

    private Guid GetCurrentUserId()
    {
        var userIdStr = User.FindFirstValue(ClaimTypes.NameIdentifier) ?? User.FindFirstValue("sub");
        return Guid.TryParse(userIdStr, out var userId) ? userId : Guid.Empty;
    }
}
