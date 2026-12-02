using EaTool.Api.Contracts;
using EaTool.Api.Data;
using EaTool.Api.Domain;
using EaTool.Api.Services.Email;
using EaTool.Api.Services.Governance;
using Microsoft.EntityFrameworkCore;

namespace EaTool.Api.Services.Inbox;

public static class InboxKinds
{
    public const string Notification = "notification";
    public const string Task = "task";

    public static bool IsValid(string? kind) => kind is Notification or Task;
}

public static class InboxItemTypes
{
    public const string AcceptanceCriterion = "AcceptanceCriterion";
    public const string OverdueReviews = "OverdueReviews";
}

/// <summary>
/// Per-user inbox: <b>notifications</b> (persisted events: mention / thread reply, mark-as-read) and
/// <b>tasks</b> (computed from the current state: open acceptance criteria, overdue reviews).
/// All queries re-check workspace access so that foreign or no-longer-accessible entries are invisible (404).
/// Methods are called without an active tenant filter; the tenant is always an explicit parameter.
/// </summary>
public sealed class InboxService
{
    public const int PageSize = 30;
    public const int ReadRetentionDays = 90;

    private readonly EaToolDbContext _db;
    private readonly ProjectAccessService _access;
    private readonly EntityQualityService _quality;
    private readonly CollaborationNotifier _notifier;
    private readonly TimeProvider _timeProvider;

    public InboxService(
        EaToolDbContext db,
        ProjectAccessService access,
        EntityQualityService quality,
        CollaborationNotifier notifier,
        TimeProvider timeProvider)
    {
        _db = db;
        _access = access;
        _quality = quality;
        _notifier = notifier;
        _timeProvider = timeProvider;
    }

    private sealed record ProjectRef(Guid Id, Guid TenantId, string Name);

    // ---------------------------------------------------------------- summary

    public async Task<InboxSummaryDto> GetSummaryAsync(Guid userId, CancellationToken ct = default)
    {
        var tenants = await (
            from m in _db.ActiveTenantMemberships.AsNoTracking()
            join t in _db.Tenants.AsNoTracking() on m.TenantId equals t.Id
            where m.UserId == userId
            orderby t.Name
            select new { t.Id, t.Name }).ToListAsync(ct);

        var unreadPerProject = await _db.InboxNotifications.AsNoTracking()
            .Where(n => n.RecipientUserId == userId && n.ReadAt == null)
            .GroupBy(n => n.ProjectId)
            .Select(g => new { ProjectId = g.Key, Count = g.Count() })
            .ToListAsync(ct);

        var projectIds = unreadPerProject.Select(x => x.ProjectId).ToList();
        var projects = await LoadProjectRefsAsync(projectIds, ct);
        var accessCache = new Dictionary<Guid, ProjectAccessResult>();

        var unreadByTenant = new Dictionary<Guid, int>();
        foreach (var row in unreadPerProject)
        {
            if (!projects.TryGetValue(row.ProjectId, out var project))
            {
                continue;
            }

            var access = await GetAccessAsync(userId, row.ProjectId, accessCache, ct);
            if (!access.CanComment)
            {
                continue;
            }

            unreadByTenant[project.TenantId] = unreadByTenant.GetValueOrDefault(project.TenantId) + row.Count;
        }

        var tasks = await LoadTasksAsync(userId, tenantId: null, accessCache, ct);
        var tasksByTenant = tasks.GroupBy(t => t.TenantId).ToDictionary(g => g.Key, g => g.Count());

        return new InboxSummaryDto(tenants
            .Select(t => new InboxTenantSummaryDto(
                t.Id,
                t.Name,
                unreadByTenant.GetValueOrDefault(t.Id),
                tasksByTenant.GetValueOrDefault(t.Id)))
            .ToList());
    }

    /// <summary>Open tasks (acceptance criteria, overdue reviews) of one tenant, for the action center of the dashboard.</summary>
    public async Task<IReadOnlyList<InboxItemDto>> GetTasksAsync(Guid userId, Guid? tenantId, CancellationToken ct = default) =>
        await LoadTasksAsync(userId, tenantId, new Dictionary<Guid, ProjectAccessResult>(), ct);

    // ---------------------------------------------------------------- listing

    public async Task<InboxPageDto> ListAsync(
        Guid userId,
        Guid tenantId,
        string kind,
        string? cursor,
        CancellationToken ct = default)
    {
        var skip = ParseCursor(cursor);
        if (kind == InboxKinds.Task)
        {
            var tasks = await LoadTasksAsync(userId, tenantId, new Dictionary<Guid, ProjectAccessResult>(), ct);
            var page = tasks.Skip(skip).Take(PageSize).ToList();
            var next = skip + page.Count < tasks.Count ? (skip + page.Count).ToString() : null;
            return new InboxPageDto(page, next);
        }

        var visibleProjectIds = await GetVisibleNotificationProjectIdsAsync(userId, tenantId, ct);
        if (visibleProjectIds.Count == 0)
        {
            return new InboxPageDto(Array.Empty<InboxItemDto>(), null);
        }

        var cutoff = _timeProvider.GetUtcNow().UtcDateTime.AddDays(-ReadRetentionDays);
        var rows = await _db.InboxNotifications.AsNoTracking()
            .Where(n => n.RecipientUserId == userId &&
                        visibleProjectIds.Contains(n.ProjectId) &&
                        (n.ReadAt == null || n.ReadAt > cutoff))
            .OrderByDescending(n => n.CreatedAt)
            .ThenByDescending(n => n.Id)
            .Skip(skip)
            .Take(PageSize + 1)
            .ToListAsync(ct);

        var hasMore = rows.Count > PageSize;
        if (hasMore)
        {
            rows.RemoveAt(rows.Count - 1);
        }

        var items = await BuildNotificationDtosAsync(rows, ct);
        return new InboxPageDto(items, hasMore ? (skip + rows.Count).ToString() : null);
    }

    public async Task<InboxItemDto?> GetNotificationAsync(Guid userId, Guid id, CancellationToken ct = default)
    {
        var row = await FindVisibleNotificationAsync(userId, id, asTracking: false, ct);
        if (row is null)
        {
            return null;
        }

        return (await BuildNotificationDtosAsync(new[] { row }, ct)).SingleOrDefault();
    }

    // ---------------------------------------------------------------- read state

    /// <summary>Marks one notification as read. Returns false (→ 404) if it is not visible to the user.</summary>
    public async Task<bool> MarkReadAsync(Guid userId, Guid id, CancellationToken ct = default)
    {
        var row = await FindVisibleNotificationAsync(userId, id, asTracking: true, ct);
        if (row is null)
        {
            return false;
        }

        if (row.ReadAt is null)
        {
            row.ReadAt = _timeProvider.GetUtcNow().UtcDateTime;
            await _db.SaveChangesAsync(ct);
        }

        await _notifier.InboxItemsReadAsync(userId, new InboxItemsReadEventDto(new[] { id }, null, false), ct);
        return true;
    }

    public async Task MarkAllReadAsync(Guid userId, Guid tenantId, CancellationToken ct = default)
    {
        var visibleProjectIds = await GetVisibleNotificationProjectIdsAsync(userId, tenantId, ct);
        if (visibleProjectIds.Count > 0)
        {
            var now = _timeProvider.GetUtcNow().UtcDateTime;
            await _db.InboxNotifications
                .Where(n => n.RecipientUserId == userId && n.ReadAt == null && visibleProjectIds.Contains(n.ProjectId))
                .ExecuteUpdateAsync(s => s.SetProperty(n => n.ReadAt, now), ct);
        }

        await _notifier.InboxItemsReadAsync(userId, new InboxItemsReadEventDto(null, tenantId, true), ct);
    }

    /// <summary>Deletes read notifications older than the retention period (GL-47). Unread ones are kept.</summary>
    public Task<int> PurgeReadAsync(CancellationToken ct = default)
    {
        var cutoff = _timeProvider.GetUtcNow().UtcDateTime.AddDays(-ReadRetentionDays);
        return _db.InboxNotifications
            .Where(n => n.ReadAt != null && n.ReadAt < cutoff)
            .ExecuteDeleteAsync(ct);
    }

    // ---------------------------------------------------------------- live push

    public async Task PublishCreatedAsync(IReadOnlyCollection<InboxNotification> created, CancellationToken ct = default)
    {
        if (created.Count == 0)
        {
            return;
        }

        var dtos = await BuildNotificationDtosAsync(created.ToList(), ct);
        var byId = dtos.ToDictionary(d => d.Id);
        foreach (var entry in created)
        {
            if (byId.TryGetValue(entry.Id.ToString("D"), out var dto))
            {
                await _notifier.InboxItemCreatedAsync(entry.RecipientUserId, dto, ct);
            }
        }
    }

    // ---------------------------------------------------------------- internals

    private static int ParseCursor(string? cursor) =>
        int.TryParse(cursor, out var skip) && skip > 0 ? skip : 0;

    private async Task<ProjectAccessResult> GetAccessAsync(
        Guid userId,
        Guid projectId,
        Dictionary<Guid, ProjectAccessResult> cache,
        CancellationToken ct)
    {
        if (!cache.TryGetValue(projectId, out var access))
        {
            access = await _access.GetProjectAccessAsync(userId, projectId, ct);
            cache[projectId] = access;
        }

        return access;
    }

    private async Task<Dictionary<Guid, ProjectRef>> LoadProjectRefsAsync(
        IReadOnlyCollection<Guid> projectIds,
        CancellationToken ct)
    {
        if (projectIds.Count == 0)
        {
            return new Dictionary<Guid, ProjectRef>();
        }

        return await _db.Projects.AsNoTracking()
            .Where(p => projectIds.Contains(p.Id))
            .Select(p => new ProjectRef(p.Id, p.TenantId, p.Name))
            .ToDictionaryAsync(p => p.Id, ct);
    }

    /// <summary>Projects of the tenant in which the user has notifications AND may still comment (R-01, R-03).</summary>
    private async Task<List<Guid>> GetVisibleNotificationProjectIdsAsync(
        Guid userId,
        Guid tenantId,
        CancellationToken ct)
    {
        var candidates = await (
            from n in _db.InboxNotifications.AsNoTracking()
            join p in _db.Projects.AsNoTracking() on n.ProjectId equals p.Id
            where n.RecipientUserId == userId && p.TenantId == tenantId
            select n.ProjectId).Distinct().ToListAsync(ct);

        var visible = new List<Guid>(candidates.Count);
        var cache = new Dictionary<Guid, ProjectAccessResult>();
        foreach (var projectId in candidates)
        {
            if ((await GetAccessAsync(userId, projectId, cache, ct)).CanComment)
            {
                visible.Add(projectId);
            }
        }

        return visible;
    }

    private async Task<InboxNotification?> FindVisibleNotificationAsync(
        Guid userId,
        Guid id,
        bool asTracking,
        CancellationToken ct)
    {
        var query = asTracking ? _db.InboxNotifications.AsQueryable() : _db.InboxNotifications.AsNoTracking();
        var row = await query.SingleOrDefaultAsync(n => n.Id == id && n.RecipientUserId == userId, ct);
        if (row is null)
        {
            return null;
        }

        var access = await _access.GetProjectAccessAsync(userId, row.ProjectId, ct);
        return access.CanComment ? row : null;
    }

    private async Task<IReadOnlyList<InboxItemDto>> BuildNotificationDtosAsync(
        IReadOnlyList<InboxNotification> rows,
        CancellationToken ct)
    {
        if (rows.Count == 0)
        {
            return Array.Empty<InboxItemDto>();
        }

        var projectIds = rows.Select(r => r.ProjectId).Distinct().ToList();
        var projects = await LoadProjectRefsAsync(projectIds, ct);

        var commentIds = rows.Select(r => r.CommentId).Distinct().ToList();
        var comments = await _db.ModelComments.AsNoTracking()
            .Where(c => commentIds.Contains(c.Id))
            .ToDictionaryAsync(c => c.Id, ct);

        var actorIds = rows.Select(r => r.ActorUserId).Distinct().ToList();
        var actors = await _db.Users.AsNoTracking()
            .Where(u => actorIds.Contains(u.Id))
            .ToDictionaryAsync(u => u.Id, u => u.DisplayName, ct);

        var labels = new Dictionary<(string TargetType, Guid TargetId), string>();
        foreach (var projectGroup in comments.Values.GroupBy(c => c.ProjectId))
        {
            var resolved = await CommentTargetLabelResolver.ResolveAsync(_db, projectGroup.Key, projectGroup, ct);
            foreach (var (key, value) in resolved)
            {
                labels[key] = value;
            }
        }

        var items = new List<InboxItemDto>(rows.Count);
        foreach (var row in rows)
        {
            if (!projects.TryGetValue(row.ProjectId, out var project) ||
                !comments.TryGetValue(row.CommentId, out var comment))
            {
                continue;
            }

            var label = labels.TryGetValue((comment.TargetType, comment.TargetId), out var l) ? l : comment.TargetType;
            items.Add(new InboxItemDto(
                Id: row.Id.ToString("D"),
                Kind: InboxKinds.Notification,
                Type: row.Reason,
                TenantId: project.TenantId,
                ProjectId: project.Id,
                ProjectName: project.Name,
                TargetType: comment.TargetType,
                TargetId: comment.TargetId,
                TargetLabel: label,
                ActorUserId: row.ActorUserId,
                ActorDisplayName: actors.GetValueOrDefault(row.ActorUserId),
                Excerpt: MarkdownExcerpt.ToPlainText(comment.Body),
                DueDate: null,
                Count: null,
                CreatedAt: DateTime.SpecifyKind(row.CreatedAt, DateTimeKind.Utc),
                IsRead: row.ReadAt.HasValue));
        }

        return items;
    }

    /// <summary>
    /// Tasks derived from the current state. Roles do not matter (R-02: Viewers get tasks too), but the workspace must
    /// still be readable. Acceptance criteria first (due date ascending, overdue ones therefore first), then one
    /// "n reviews overdue" entry per workspace.
    /// </summary>
    private async Task<List<InboxItemDto>> LoadTasksAsync(
        Guid userId,
        Guid? tenantId,
        Dictionary<Guid, ProjectAccessResult> accessCache,
        CancellationToken ct)
    {
        var criteria = await (
            from c in _db.SynchronizationPointCriteria.AsNoTracking()
            join sp in _db.SynchronizationPoints.AsNoTracking() on c.SynchronizationPointId equals sp.Id
            join e in _db.ModelElements.AsNoTracking() on sp.ElementId equals e.Id
            join p in _db.Projects.AsNoTracking() on c.ProjectId equals p.Id
            where c.ResponsibleUserId == userId &&
                  c.ConfirmedAt == null &&
                  (tenantId == null || p.TenantId == tenantId)
            select new
            {
                c.Id,
                c.Condition,
                c.UpdatedAt,
                sp.TargetDate,
                EventId = sp.ElementId,
                EventTitle = e.Title,
                ProjectId = p.Id,
                p.TenantId,
                ProjectName = p.Name
            }).ToListAsync(ct);

        var items = new List<InboxItemDto>();
        var ordered = criteria
            .OrderBy(c => c.TargetDate.HasValue ? 0 : 1)
            .ThenBy(c => c.TargetDate)
            .ThenBy(c => c.Condition, StringComparer.OrdinalIgnoreCase);
        foreach (var c in ordered)
        {
            if (!(await GetAccessAsync(userId, c.ProjectId, accessCache, ct)).CanRead)
            {
                continue;
            }

            items.Add(new InboxItemDto(
                Id: $"task-criterion:{c.Id:D}",
                Kind: InboxKinds.Task,
                Type: InboxItemTypes.AcceptanceCriterion,
                TenantId: c.TenantId,
                ProjectId: c.ProjectId,
                ProjectName: c.ProjectName,
                TargetType: CommentTargetTypes.Element,
                TargetId: c.EventId,
                TargetLabel: c.EventTitle,
                ActorUserId: null,
                ActorDisplayName: null,
                Excerpt: MarkdownExcerpt.ToPlainText(c.Condition),
                DueDate: c.TargetDate,
                Count: null,
                CreatedAt: DateTime.SpecifyKind(c.UpdatedAt, DateTimeKind.Utc),
                IsRead: false));
        }

        var overdue = await _quality.GetOverdueReviewCountsAsync(userId, ct);
        if (overdue.Count > 0)
        {
            var projects = await LoadProjectRefsAsync(overdue.Keys.ToList(), ct);
            var now = _timeProvider.GetUtcNow().UtcDateTime;
            foreach (var (projectId, count) in overdue.OrderByDescending(o => o.Value))
            {
                if (!projects.TryGetValue(projectId, out var project) ||
                    (tenantId.HasValue && project.TenantId != tenantId.Value) ||
                    !(await GetAccessAsync(userId, projectId, accessCache, ct)).CanRead)
                {
                    continue;
                }

                items.Add(new InboxItemDto(
                    Id: $"task-reviews:{projectId:D}",
                    Kind: InboxKinds.Task,
                    Type: InboxItemTypes.OverdueReviews,
                    TenantId: project.TenantId,
                    ProjectId: projectId,
                    ProjectName: project.Name,
                    TargetType: null,
                    TargetId: null,
                    TargetLabel: null,
                    ActorUserId: null,
                    ActorDisplayName: null,
                    Excerpt: null,
                    DueDate: null,
                    Count: count,
                    CreatedAt: now,
                    IsRead: false));
            }
        }

        return items;
    }
}
