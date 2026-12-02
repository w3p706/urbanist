using System.Text.RegularExpressions;
using EaTool.Api.Contracts;
using EaTool.Api.Data;
using EaTool.Api.Domain;
using EaTool.Api.Services.Inbox;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace EaTool.Api.Services.Email;

public sealed class CommentNotificationService
{
    private readonly EaToolDbContext _db;
    private readonly EmailOutboxService _emailOutbox;
    private readonly IOptions<EmailOptions> _emailOptions;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<CommentNotificationService> _logger;
    private readonly InboxService _inbox;
    private readonly List<InboxNotification> _createdInbox = new();

    public CommentNotificationService(
        EaToolDbContext db,
        EmailOutboxService emailOutbox,
        IOptions<EmailOptions> emailOptions,
        TimeProvider timeProvider,
        ILogger<CommentNotificationService> logger,
        InboxService inbox)
    {
        _inbox = inbox;
        _db = db;
        _emailOutbox = emailOutbox;
        _emailOptions = emailOptions;
        _timeProvider = timeProvider;
        _logger = logger;
    }

    /// <summary>
    /// Returns all active team members with commenting permissions (Editor or Commenter) for the given project.
    /// Viewers are strictly excluded.
    /// </summary>
    public async Task<IReadOnlyList<MentionableUserDto>> GetMentionableUsersAsync(
        Guid projectId,
        CancellationToken ct = default)
    {
        var projectTeamId = await _db.Projects
            .AsNoTracking()
            .Where(p => p.Id == projectId)
            .Select(p => (Guid?)p.TeamId)
            .SingleOrDefaultAsync(ct);

        if (!projectTeamId.HasValue)
        {
            return Array.Empty<MentionableUserDto>();
        }

        var shareRolesByTeam = (await _db.ProjectTeamShares
            .AsNoTracking()
            .Where(s => s.ProjectId == projectId)
            .Select(s => new { s.TeamId, s.Role })
            .ToListAsync(ct))
            .ToDictionary(s => s.TeamId, s => s.Role);

        var teamIds = new HashSet<Guid> { projectTeamId.Value };
        foreach (var sharedTeamId in shareRolesByTeam.Keys)
        {
            teamIds.Add(sharedTeamId);
        }

        var candidates = await (
            from m in _db.TeamMembers.AsNoTracking()
            join u in _db.Users.AsNoTracking() on m.UserId equals u.Id
            where teamIds.Contains(m.TeamId) && u.IsActive
            select new { u.Id, u.DisplayName, u.Email, m.TeamId, m.Role }
        ).ToListAsync(ct);

        var bestByUser = new Dictionary<Guid, MentionableUserDto>();
        foreach (var c in candidates)
        {
            string? effectiveRole = c.TeamId == projectTeamId.Value
                ? c.Role
                : (shareRolesByTeam.TryGetValue(c.TeamId, out var shareRole)
                    ? TeamRoles.MinRole(c.Role, shareRole)
                    : null);

            if (!TeamRoles.CanComment(effectiveRole))
            {
                continue;
            }

            if (!bestByUser.TryGetValue(c.Id, out var existing) ||
                TeamRoles.Rank(effectiveRole) > TeamRoles.Rank(existing.Role))
            {
                bestByUser[c.Id] = new MentionableUserDto(c.Id, c.DisplayName, c.Email, effectiveRole!);
            }
        }

        return bestByUser.Values
            .OrderBy(u => u.DisplayName, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    /// <summary>
    /// Extracts mentioned eligible user IDs from comment text (@DisplayName, @[DisplayName], @email)
    /// and merges with validated explicit mention IDs.
    /// </summary>
    public static HashSet<Guid> ExtractMentionedUserIds(
        string body,
        IReadOnlyList<MentionableUserDto> eligibleUsers,
        IReadOnlyCollection<Guid>? explicitMentionIds = null)
    {
        var result = new HashSet<Guid>();
        if (eligibleUsers.Count == 0)
        {
            return result;
        }

        var eligibleById = eligibleUsers.ToDictionary(u => u.Id);

        if (explicitMentionIds is not null)
        {
            foreach (var id in explicitMentionIds)
            {
                if (eligibleById.ContainsKey(id))
                {
                    result.Add(id);
                }
            }
        }

        if (string.IsNullOrWhiteSpace(body) || !body.Contains('@'))
        {
            return result;
        }

        // Order longest DisplayName first so e.g. "@Alice Weber" matches before "@Alice"
        var orderedCandidates = eligibleUsers
            .OrderByDescending(u => u.DisplayName.Length)
            .ThenByDescending(u => u.Email.Length)
            .ToList();

        foreach (var candidate in orderedCandidates)
        {
            if (result.Contains(candidate.Id))
            {
                continue;
            }

            if (ContainsMentionToken(body, candidate.DisplayName) ||
                ContainsMentionToken(body, candidate.Email))
            {
                result.Add(candidate.Id);
            }
        }

        return result;
    }

    private static bool ContainsMentionToken(string body, string rawToken)
    {
        var token = rawToken?.Trim();
        if (string.IsNullOrEmpty(token))
        {
            return false;
        }

        var escaped = Regex.Escape(token);
        // Match either @[Token] or @Token preceded by start/non-word char and followed by end/non-word char
        var pattern = $@"(?i)(?:^|(?<=[^\p{{L}}\p{{N}}_]))@(?:\[{escaped}\]|{escaped})(?=$|[^\p{{L}}\p{{N}}_])";
        return Regex.IsMatch(body, pattern);
    }

    /// <summary>
    /// Enqueues delayed (5-minute digest) notification entries for @mentions and thread participants
    /// when a new comment or reply is created. Does not call SaveChangesAsync so caller commits atomically.
    /// </summary>
    public async Task QueueForNewCommentAsync(
        ModelComment comment,
        IReadOnlyCollection<Guid>? explicitMentionIds,
        CancellationToken ct = default)
    {
        var eligibleUsers = await GetMentionableUsersAsync(comment.ProjectId, ct);
        if (eligibleUsers.Count == 0)
        {
            return;
        }

        var eligibleIds = eligibleUsers.Select(u => u.Id).ToHashSet();
        var recipients = new Dictionary<Guid, string>();

        // 1. Thread reply -> notify all participants (root author + all prior reply authors)
        if (comment.ParentCommentId.HasValue)
        {
            var rootId = comment.ParentCommentId.Value;
            var participantIds = await _db.ModelComments
                .AsNoTracking()
                .Where(c => c.ProjectId == comment.ProjectId &&
                            (c.Id == rootId || c.ParentCommentId == rootId))
                .Select(c => c.AuthorUserId)
                .Distinct()
                .ToListAsync(ct);

            foreach (var participantId in participantIds)
            {
                if (participantId != comment.AuthorUserId && eligibleIds.Contains(participantId))
                {
                    recipients[participantId] = CommentNotificationReasons.ThreadReply;
                }
            }
        }

        // 2. @Mentions -> higher priority reason ("Mention") overrides ThreadReply for the same recipient
        var mentionedIds = ExtractMentionedUserIds(comment.Body, eligibleUsers, explicitMentionIds);
        foreach (var mentionedId in mentionedIds)
        {
            if (mentionedId != comment.AuthorUserId)
            {
                recipients[mentionedId] = CommentNotificationReasons.Mention;
            }
        }

        if (recipients.Count == 0)
        {
            return;
        }

        var now = _timeProvider.GetUtcNow().UtcDateTime;
        var delaySeconds = Math.Max(0, _emailOptions.Value.Outbox.CommentDigestDelaySeconds);
        var scheduledSendAt = now.AddSeconds(delaySeconds);

        foreach (var (recipientId, reason) in recipients)
        {
            _db.PendingCommentNotifications.Add(new PendingCommentNotification
            {
                Id = Guid.NewGuid(),
                ProjectId = comment.ProjectId,
                CommentId = comment.Id,
                RecipientUserId = recipientId,
                Reason = reason,
                CreatedAt = now,
                ScheduledSendAt = scheduledSendAt
            });
            AddInboxNotification(comment, recipientId, reason, now);
        }
    }

    /// <summary>
    /// Creates the in-app inbox entry (shown immediately, independent of the e-mail digest delay).
    /// Rows are saved by the caller together with the comment; call <see cref="PublishInboxAsync"/> afterwards.
    /// </summary>
    private void AddInboxNotification(ModelComment comment, Guid recipientId, string reason, DateTime now)
    {
        var entry = new InboxNotification
        {
            Id = Guid.NewGuid(),
            RecipientUserId = recipientId,
            ProjectId = comment.ProjectId,
            CommentId = comment.Id,
            Reason = reason,
            ActorUserId = comment.AuthorUserId,
            CreatedAt = now
        };
        _db.InboxNotifications.Add(entry);
        _createdInbox.Add(entry);
    }

    /// <summary>Pushes inbox entries created since the last call to the recipients' personal SignalR groups.</summary>
    public async Task PublishInboxAsync(CancellationToken ct = default)
    {
        if (_createdInbox.Count == 0)
        {
            return;
        }

        var created = _createdInbox.ToList();
        _createdInbox.Clear();
        try
        {
            await _inbox.PublishCreatedAsync(created, ct);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            // The comment is already persisted; a failed live push must not fail the request.
            _logger.LogWarning(ex, "Failed to publish {Count} inbox notification(s).", created.Count);
        }
    }

    /// <summary>
    /// Enqueues notifications for newly added @mentions when an existing comment is edited.
    /// Skips users who already have a notification record for this comment.
    /// </summary>
    public async Task QueueNewMentionsOnEditAsync(
        ModelComment comment,
        IReadOnlyCollection<Guid>? explicitMentionIds,
        CancellationToken ct = default)
    {
        var eligibleUsers = await GetMentionableUsersAsync(comment.ProjectId, ct);
        if (eligibleUsers.Count == 0)
        {
            return;
        }

        var mentionedIds = ExtractMentionedUserIds(comment.Body, eligibleUsers, explicitMentionIds);
        mentionedIds.Remove(comment.AuthorUserId);
        if (mentionedIds.Count == 0)
        {
            return;
        }

        var alreadyNotifiedIds = (await _db.PendingCommentNotifications
            .AsNoTracking()
            .Where(n => n.CommentId == comment.Id)
            .Select(n => n.RecipientUserId)
            .ToListAsync(ct))
            .ToHashSet();
        var alreadyInboxIds = (await _db.InboxNotifications
            .AsNoTracking()
            .Where(n => n.CommentId == comment.Id)
            .Select(n => n.RecipientUserId)
            .ToListAsync(ct))
            .ToHashSet();

        // Digest and inbox are independent: each side only skips people it already has an entry for.
        var newlyInboxMentioned = mentionedIds.Where(id => !alreadyInboxIds.Contains(id)).ToList();

        var newlyMentioned = mentionedIds.Where(id => !alreadyNotifiedIds.Contains(id)).ToList();
        if (newlyMentioned.Count == 0 && newlyInboxMentioned.Count == 0)
        {
            return;
        }

        var now = _timeProvider.GetUtcNow().UtcDateTime;
        foreach (var recipientId in newlyInboxMentioned)
        {
            AddInboxNotification(comment, recipientId, CommentNotificationReasons.Mention, now);
        }

        var delaySeconds = Math.Max(0, _emailOptions.Value.Outbox.CommentDigestDelaySeconds);
        var scheduledSendAt = now.AddSeconds(delaySeconds);

        foreach (var recipientId in newlyMentioned)
        {
            _db.PendingCommentNotifications.Add(new PendingCommentNotification
            {
                Id = Guid.NewGuid(),
                ProjectId = comment.ProjectId,
                CommentId = comment.Id,
                RecipientUserId = recipientId,
                Reason = CommentNotificationReasons.Mention,
                CreatedAt = now,
                ScheduledSendAt = scheduledSendAt
            });
        }
    }

    /// <summary>
    /// Finds all (RecipientUserId, ProjectId) buckets with at least one pending notification whose
    /// 5-minute delay has elapsed, bundles ALL pending notifications in that bucket into a single
    /// EmailOutboxMessage, and marks them processed atomically.
    /// </summary>
    public async Task<int> ProcessDueDigestsAsync(CancellationToken ct = default)
    {
        var now = _timeProvider.GetUtcNow().UtcDateTime;

        var dueBuckets = await _db.PendingCommentNotifications
            .AsNoTracking()
            .Where(n => n.ProcessedAt == null && n.ScheduledSendAt <= now)
            .Select(n => new { n.RecipientUserId, n.ProjectId })
            .Distinct()
            .ToListAsync(ct);

        if (dueBuckets.Count == 0)
        {
            return 0;
        }

        var enqueuedCount = 0;

        foreach (var bucket in dueBuckets)
        {
            ct.ThrowIfCancellationRequested();

            try
            {
                var didEnqueue = await ProcessSingleBucketAsync(bucket.RecipientUserId, bucket.ProjectId, now, ct);
                if (didEnqueue)
                {
                    enqueuedCount++;
                }
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex,
                    "Failed to process comment notification digest for user {UserId} in project {ProjectId}.",
                    bucket.RecipientUserId, bucket.ProjectId);
            }
        }

        if (enqueuedCount > 0)
        {
            _emailOutbox.NotifyWorker();
        }

        return enqueuedCount;
    }

    private async Task<bool> ProcessSingleBucketAsync(
        Guid recipientUserId,
        Guid projectId,
        DateTime now,
        CancellationToken ct)
    {
        await using var tx = await _db.Database.BeginTransactionAsync(ct);

        // Collect all pending notifications for this recipient & project (bundling everything within the window)
        var pending = await _db.PendingCommentNotifications
            .AsNoTracking()
            .Where(n => n.RecipientUserId == recipientUserId &&
                        n.ProjectId == projectId &&
                        n.ProcessedAt == null)
            .OrderBy(n => n.CreatedAt)
            .ThenBy(n => n.Id)
            .ToListAsync(ct);

        if (pending.Count == 0 || !pending.Any(n => n.ScheduledSendAt <= now))
        {
            await tx.CommitAsync(ct);
            return false;
        }

        // Atomically claim the pending rows so concurrent workers/replicas can never double-send the same digest
        var pendingIds = pending.Select(n => n.Id).ToList();
        var claimedCount = await _db.PendingCommentNotifications
            .Where(n => pendingIds.Contains(n.Id) && n.ProcessedAt == null)
            .ExecuteUpdateAsync(s => s.SetProperty(n => n.ProcessedAt, now), ct);

        if (claimedCount == 0)
        {
            await tx.CommitAsync(ct);
            return false;
        }

        // Re-verify project, active user, and Editor/Commenter membership right before sending (Viewers never receive comment emails!)
        var access = await new ProjectAccessService(_db).GetProjectAccessAsync(recipientUserId, projectId, ct);
        if (!access.CanComment)
        {
            await tx.CommitAsync(ct);
            return false;
        }

        var recipientInfo = await (
            from p in _db.Projects.AsNoTracking()
            from u in _db.Users.AsNoTracking()
            where p.Id == projectId && u.Id == recipientUserId && u.IsActive
            select new
            {
                ProjectName = p.Name,
                u.Email,
                u.DisplayName
            }
        ).SingleOrDefaultAsync(ct);

        if (recipientInfo is null)
        {
            await tx.CommitAsync(ct);
            return false;
        }

        var commentIds = pending.Select(n => n.CommentId).Distinct().ToList();
        var commentsById = await _db.ModelComments
            .AsNoTracking()
            .Include(c => c.AuthorUser)
            .Where(c => c.ProjectId == projectId && commentIds.Contains(c.Id))
            .ToDictionaryAsync(c => c.Id, ct);

        if (commentsById.Count == 0)
        {
            await tx.CommitAsync(ct);
            return false;
        }

        var targetLabels = await ResolveTargetLabelsAsync(projectId, commentsById.Values, ct);

        var digestItems = new List<CommentDigestItem>(pending.Count);
        foreach (var n in pending)
        {
            if (!commentsById.TryGetValue(n.CommentId, out var comment))
            {
                continue;
            }

            var key = (comment.TargetType, comment.TargetId);
            var targetLabel = targetLabels.TryGetValue(key, out var label) ? label : comment.TargetType;

            digestItems.Add(new CommentDigestItem(
                comment.Id,
                comment.TargetType,
                comment.TargetId,
                targetLabel,
                n.Reason,
                comment.AuthorUser?.DisplayName ?? "Unbekannt",
                comment.Body,
                comment.CreatedAt));
        }

        var enqueued = false;
        if (digestItems.Count > 0)
        {
            var message = _emailOutbox.EnqueueCommentDigest(
                _db,
                recipientInfo.Email,
                recipientInfo.DisplayName,
                projectId,
                recipientInfo.ProjectName,
                digestItems);
            message.CommentProjectId = projectId;
            message.CommentRecipientId = recipientUserId;
            await _db.SaveChangesAsync(ct);
            enqueued = true;
        }

        await tx.CommitAsync(ct);
        return enqueued;
    }

    private Task<Dictionary<(string TargetType, Guid TargetId), string>> ResolveTargetLabelsAsync(
        Guid projectId,
        IEnumerable<ModelComment> comments,
        CancellationToken ct) =>
        CommentTargetLabelResolver.ResolveAsync(_db, projectId, comments, ct);
}
