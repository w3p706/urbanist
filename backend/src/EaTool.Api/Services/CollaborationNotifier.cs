using EaTool.Api.Contracts;
using EaTool.Api.Domain;
using EaTool.Api.Hubs;
using Microsoft.AspNetCore.SignalR;

namespace EaTool.Api.Services;

public sealed class CollaborationNotifier
{
    private readonly IHubContext<CollaborationHub> _hubContext;
    private readonly PresenceTracker _presence;

    public CollaborationNotifier(IHubContext<CollaborationHub> hubContext, PresenceTracker presence)
    {
        _hubContext = hubContext;
        _presence = presence;
    }

    public static string ProjectGroup(Guid projectId) => $"project:{projectId:D}";

    public static string ProjectCommentsGroup(Guid projectId) => $"project:{projectId:D}:comments";

    /// <summary>Personal group of all open connections (tabs/devices) of one user, independent of any workspace.</summary>
    public static string UserGroup(Guid userId) => $"user:{userId:D}";

    public Task InboxItemCreatedAsync(Guid userId, InboxItemDto dto, CancellationToken ct = default) =>
        _hubContext.Clients.Group(UserGroup(userId)).SendAsync("InboxItemCreated", dto, ct);

    public Task InboxItemsReadAsync(Guid userId, InboxItemsReadEventDto dto, CancellationToken ct = default) =>
        _hubContext.Clients.Group(UserGroup(userId)).SendAsync("InboxItemsRead", dto, ct);

    /// <summary>Tells every open client of the user to reload inbox counters and lists (access or comments changed).</summary>
    public Task InboxInvalidatedAsync(Guid userId, CancellationToken ct = default) =>
        _hubContext.Clients.Group(UserGroup(userId)).SendAsync("InboxInvalidated", ct);

    public async Task RevokeSessionAccessAsync(Guid userId, Guid sessionId, CancellationToken ct = default)
    {
        var result = _presence.RemoveSession(userId, sessionId);
        await EvictConnectionsAsync(userId, result, ct);
    }

    public async Task RevokeUserAccessAsync(Guid userId, IReadOnlySet<Guid>? projectIds = null, CancellationToken ct = default)
    {
        if (projectIds is null)
        {
            var result = _presence.RemoveAllUserConnections(userId);
            await EvictConnectionsAsync(userId, result, ct);
            return;
        }

        await InboxInvalidatedAsync(userId, ct);
        var revoked = _presence.RemoveUserFromProjects(userId, projectIds);
        await EvictProjectConnectionsAsync(revoked, ct);
    }

    private async Task EvictConnectionsAsync(
        Guid userId,
        PresenceTracker.RevokedSessionResult result,
        CancellationToken ct)
    {
        var userGroup = UserGroup(userId);
        foreach (var connectionId in result.ConnectionIds)
        {
            await _hubContext.Groups.RemoveFromGroupAsync(connectionId, userGroup, ct);
        }

        await EvictProjectConnectionsAsync(result.ProjectRevocations, ct);

        foreach (var abort in result.AbortActions)
        {
            try
            {
                abort();
            }
            catch
            {
                // Connection may already be closed or disposed.
            }
        }
    }

    private async Task EvictProjectConnectionsAsync(
        IReadOnlyList<PresenceTracker.RevokedConnectionInfo> revoked,
        CancellationToken ct)
    {
        if (revoked.Count == 0)
        {
            return;
        }

        var updatedProjects = new Dictionary<Guid, IReadOnlyList<PresenceUserDto>>();
        foreach (var item in revoked)
        {
            var groupName = ProjectGroup(item.ProjectId);
            var commentsGroupName = ProjectCommentsGroup(item.ProjectId);
            await _hubContext.Groups.RemoveFromGroupAsync(item.ConnectionId, groupName, ct);
            await _hubContext.Groups.RemoveFromGroupAsync(item.ConnectionId, commentsGroupName, ct);
            await _hubContext.Clients.Client(item.ConnectionId)
                .SendAsync("AccessRevoked", new { projectId = item.ProjectId }, ct);
            updatedProjects[item.ProjectId] = item.UpdatedPresence;
        }

        foreach (var (projectId, presence) in updatedProjects)
        {
            await PresenceUpdatedAsync(projectId, presence, ct);
        }
    }

    public async Task RevokeUserCommentAccessAsync(Guid userId, IReadOnlySet<Guid>? projectIds = null, CancellationToken ct = default)
    {
        await InboxInvalidatedAsync(userId, ct);
        var connections = _presence.GetUserProjectConnections(userId, projectIds);
        foreach (var (connectionId, projectId) in connections)
        {
            await _hubContext.Groups.RemoveFromGroupAsync(connectionId, ProjectCommentsGroup(projectId), ct);
        }
    }

    /// <summary>
    /// Pushes a changed (but still readable) effective workspace role to every open connection of the user
    /// in the given projects and re-aligns their membership in the comments group (added for Editor/Commenter,
    /// removed for Viewer).
    /// </summary>
    public async Task UserProjectAccessChangedAsync(
        Guid userId,
        IReadOnlyDictionary<Guid, string> rolesByProject,
        CancellationToken ct = default)
    {
        if (rolesByProject.Count == 0)
        {
            return;
        }

        await InboxInvalidatedAsync(userId, ct);
        var connections = _presence.GetUserProjectConnections(userId, rolesByProject.Keys.ToHashSet());
        foreach (var (connectionId, projectId) in connections)
        {
            var role = rolesByProject[projectId];
            var commentsGroupName = ProjectCommentsGroup(projectId);
            if (TeamRoles.CanComment(role))
            {
                await _hubContext.Groups.AddToGroupAsync(connectionId, commentsGroupName, ct);
            }
            else
            {
                await _hubContext.Groups.RemoveFromGroupAsync(connectionId, commentsGroupName, ct);
            }

            await _hubContext.Clients.Client(connectionId)
                .SendAsync("ProjectAccessChanged", new ProjectAccessChangedEventDto(projectId, role), ct);
        }
    }

    /// <summary>Tells comment-capable clients of a project to reload their @mention suggestions.</summary>
    public Task MentionableUsersChangedAsync(Guid projectId, CancellationToken ct = default) =>
        BroadcastCommentsAsync(projectId, "MentionableUsersChanged", new { projectId }, ct);

    private Task BroadcastAsync(Guid projectId, string eventName, object payload, CancellationToken ct) =>
        _hubContext.Clients.Group(ProjectGroup(projectId)).SendAsync(eventName, payload, ct);

    private Task BroadcastCommentsAsync(Guid projectId, string eventName, object payload, CancellationToken ct) =>
        _hubContext.Clients.Group(ProjectCommentsGroup(projectId)).SendAsync(eventName, payload, ct);

    public Task PresenceUpdatedAsync(Guid projectId, IReadOnlyList<PresenceUserDto> users, CancellationToken ct = default) =>
        BroadcastAsync(projectId, "PresenceUpdated", users, ct);

    public Task ModelRootCreatedAsync(Guid projectId, ModelRootDto dto, CancellationToken ct = default) =>
        BroadcastAsync(projectId, "ModelRootCreated", dto, ct);

    public Task ModelRootDeletedAsync(Guid projectId, Guid modelRootId, CancellationToken ct = default) =>
        BroadcastAsync(projectId, "ModelRootDeleted", new { id = modelRootId, projectId }, ct);

    public Task PackageCreatedAsync(Guid projectId, PackageDto dto, CancellationToken ct = default) =>
        BroadcastAsync(projectId, "PackageCreated", dto, ct);

    public Task PackageUpdatedAsync(Guid projectId, PackageDto dto, CancellationToken ct = default) =>
        BroadcastAsync(projectId, "PackageUpdated", dto, ct);

    public Task PackageDeletedAsync(Guid projectId, Guid packageId, CancellationToken ct = default) =>
        BroadcastAsync(projectId, "PackageDeleted", new { id = packageId, projectId }, ct);

    public Task ViewpointsChangedAsync(IEnumerable<Guid> workspaceIds, CancellationToken ct) =>
        _hubContext.Clients.Groups(workspaceIds.Select(ProjectGroup).ToList()).SendAsync("ViewpointsChanged", ct);

    public Task CatalogChangedAsync(IEnumerable<Guid> workspaceIds, CancellationToken ct) =>
        _hubContext.Clients.Groups(workspaceIds.Select(ProjectGroup).ToList()).SendAsync("CatalogChanged", ct);

    public Task ElementCreatedAsync(Guid projectId, ModelElementDto dto, CancellationToken ct = default) =>
        BroadcastAsync(projectId, "ElementCreated", dto, ct);

    public Task ElementUpdatedAsync(Guid projectId, ModelElementDto dto, CancellationToken ct = default) =>
        BroadcastAsync(projectId, "ElementUpdated", dto, ct);

    public Task ElementDeletedAsync(Guid projectId, Guid elementId, CancellationToken ct = default) =>
        BroadcastAsync(projectId, "ElementDeleted", new { id = elementId, projectId }, ct);

    public Task RelationshipCreatedAsync(Guid projectId, ModelRelationshipDto dto, CancellationToken ct = default) =>
        BroadcastAsync(projectId, "RelationshipCreated", dto, ct);

    public Task RelationshipUpdatedAsync(Guid projectId, ModelRelationshipDto dto, CancellationToken ct = default) =>
        BroadcastAsync(projectId, "RelationshipUpdated", dto, ct);

    public Task RelationshipDeletedAsync(Guid projectId, Guid relationshipId, CancellationToken ct = default) =>
        BroadcastAsync(projectId, "RelationshipDeleted", new { id = relationshipId, projectId }, ct);

    public Task ViewCreatedAsync(Guid projectId, DiagramViewDto dto, CancellationToken ct = default) =>
        BroadcastAsync(projectId, "ViewCreated", dto, ct);

    public Task ViewUpdatedAsync(Guid projectId, DiagramViewDto dto, CancellationToken ct = default) =>
        BroadcastAsync(projectId, "ViewUpdated", dto, ct);

    public Task ViewDeletedAsync(Guid projectId, Guid viewId, CancellationToken ct = default) =>
        BroadcastAsync(projectId, "ViewDeleted", new { id = viewId, projectId }, ct);

    public Task ViewNodeAddedAsync(Guid projectId, ViewNodeDto dto, CancellationToken ct = default) =>
        BroadcastAsync(projectId, "ViewNodeAdded", dto, ct);

    public Task ViewNodeMovedAsync(Guid projectId, ViewNodeDto dto, CancellationToken ct = default) =>
        BroadcastAsync(projectId, "ViewNodeMoved", dto, ct);

    public Task ViewNodeRemovedAsync(Guid projectId, Guid viewId, Guid nodeId, CancellationToken ct = default) =>
        BroadcastAsync(projectId, "ViewNodeRemoved", new { id = nodeId, viewId, projectId }, ct);

    public Task ViewEdgeAddedAsync(Guid projectId, ViewEdgeDto dto, CancellationToken ct = default) =>
        BroadcastAsync(projectId, "ViewEdgeAdded", dto, ct);

    public Task ViewEdgeUpdatedAsync(Guid projectId, ViewEdgeDto dto, CancellationToken ct = default) =>
        BroadcastAsync(projectId, "ViewEdgeUpdated", dto, ct);

    public Task ViewEdgeRemovedAsync(Guid projectId, Guid viewId, Guid edgeId, CancellationToken ct = default) =>
        BroadcastAsync(projectId, "ViewEdgeRemoved", new { id = edgeId, viewId, projectId }, ct);

    public Task ProjectUpdatedAsync(Guid projectId, ProjectUpdatedEventDto dto, CancellationToken ct = default) =>
        BroadcastAsync(projectId, "ProjectUpdated", dto, ct);

    public Task ProjectSharesUpdatedAsync(Guid projectId, ProjectSharesUpdatedEventDto dto, CancellationToken ct = default) =>
        BroadcastAsync(projectId, "ProjectSharesUpdated", dto, ct);

    public Task TreeReorderedAsync(Guid projectId, TreeReorderedEventDto dto, CancellationToken ct = default) =>
        BroadcastAsync(projectId, "TreeReordered", dto, ct);

    public Task ProjectImportedAsync(Guid projectId, ImportResultDto result, CancellationToken ct = default) =>
        BroadcastAsync(projectId, "ProjectImported", new { projectId, result }, ct);

    public Task CommentCreatedAsync(Guid projectId, CommentDto dto, CancellationToken ct = default) =>
        BroadcastCommentsAsync(projectId, "CommentCreated", dto, ct);

    public Task CommentUpdatedAsync(Guid projectId, CommentDto dto, CancellationToken ct = default) =>
        BroadcastCommentsAsync(projectId, "CommentUpdated", dto, ct);

    public Task CommentDeletedAsync(Guid projectId, Guid commentId, CancellationToken ct = default) =>
        BroadcastCommentsAsync(projectId, "CommentDeleted", new { id = commentId, projectId }, ct);

    public Task PortfolioConfigUpdatedAsync(Guid projectId, PortfolioConfigUpdatedEventDto dto, CancellationToken ct = default) =>
        BroadcastAsync(projectId, "PortfolioConfigUpdated", dto, ct);

    public Task PortfolioAssessmentUpdatedAsync(Guid projectId, PortfolioAssessmentUpdatedEventDto dto, CancellationToken ct = default) =>
        BroadcastAsync(projectId, "PortfolioAssessmentUpdated", dto, ct);

    public Task PortfolioTechnologyUpdatedAsync(Guid projectId, PortfolioTechnologyUpdatedEventDto dto, CancellationToken ct = default) =>
        BroadcastAsync(projectId, "PortfolioTechnologyUpdated", dto, ct);

    public Task PortfolioDataUpdatedAsync(Guid projectId, PortfolioDataUpdatedEventDto dto, CancellationToken ct = default) =>
        BroadcastAsync(projectId, "PortfolioDataUpdated", dto, ct);

    public Task SynchronizationPointUpdatedAsync(Guid projectId, SynchronizationPointDto dto, CancellationToken ct = default) =>
        BroadcastAsync(projectId, "SynchronizationPointUpdated", dto, ct);

    public Task SynchronizationPointDeletedAsync(Guid projectId, SynchronizationPointDeletedEventDto dto, CancellationToken ct = default) =>
        BroadcastAsync(projectId, "SynchronizationPointDeleted", dto, ct);

    public Task PortfolioElementReviewUpdatedAsync(Guid projectId, PortfolioElementReviewUpdatedEventDto dto, CancellationToken ct = default) =>
        BroadcastAsync(projectId, "PortfolioElementReviewUpdated", dto, ct);

    public Task PortfolioCapabilityUpdatedAsync(Guid projectId, PortfolioCapabilityUpdatedEventDto dto, CancellationToken ct = default) =>
        BroadcastAsync(projectId, "PortfolioCapabilityUpdated", dto, ct);
}
