using System.Security.Claims;
using EaTool.Api.Services;
using EaTool.Api.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;

namespace EaTool.Api.Hubs;

[Authorize]
public sealed class CollaborationHub : Hub
{
    private readonly PresenceTracker _presence;
    private readonly ProjectAccessService _projectAccess;

    private readonly EaToolDbContext _db;

    public CollaborationHub(PresenceTracker presence, ProjectAccessService projectAccess, EaToolDbContext db)
    {
        _db = db;
        _presence = presence;
        _projectAccess = projectAccess;
    }

    public override async Task OnConnectedAsync()
    {
        // Personal group for inbox events: works on every page, independent of an open workspace.
        var idStr = Context.User?.FindFirstValue(ClaimTypes.NameIdentifier) ?? Context.User?.FindFirstValue("sub");
        if (Guid.TryParse(idStr, out var userId))
        {
            await Groups.AddToGroupAsync(Context.ConnectionId, CollaborationNotifier.UserGroup(userId));
        }

        await base.OnConnectedAsync();
    }

    public async Task JoinProject(string projectId)
    {
        if (!Guid.TryParse(projectId, out var parsedProjectId))
        {
            throw new HubException("Invalid projectId.");
        }

        var (userId, displayName, email) = GetCurrentUser();
        await BindTenantAsync(userId);
        var access = await _projectAccess.GetProjectAccessAsync(userId, parsedProjectId, Context.ConnectionAborted);
        if (!access.CanRead)
        {
            throw new HubException("Project not found.");
        }

        var groupName = CollaborationNotifier.ProjectGroup(parsedProjectId);

        await Groups.AddToGroupAsync(Context.ConnectionId, groupName);
        if (access.CanComment)
        {
            await Groups.AddToGroupAsync(Context.ConnectionId, CollaborationNotifier.ProjectCommentsGroup(parsedProjectId));
        }
        else
        {
            await Groups.RemoveFromGroupAsync(Context.ConnectionId, CollaborationNotifier.ProjectCommentsGroup(parsedProjectId));
        }

        var users = _presence.JoinProject(Context.ConnectionId, userId, displayName, email, parsedProjectId);
        await Clients.Group(groupName).SendAsync("PresenceUpdated", users);
    }

    public async Task LeaveProject(string projectId)
    {
        if (!Guid.TryParse(projectId, out var parsedProjectId))
        {
            return;
        }

        var groupName = CollaborationNotifier.ProjectGroup(parsedProjectId);
        await Groups.RemoveFromGroupAsync(Context.ConnectionId, groupName);
        await Groups.RemoveFromGroupAsync(Context.ConnectionId, CollaborationNotifier.ProjectCommentsGroup(parsedProjectId));
        var users = _presence.LeaveProject(Context.ConnectionId, parsedProjectId);
        await Clients.Group(groupName).SendAsync("PresenceUpdated", users);
    }

    public async Task SetActiveView(string projectId, string? viewId)
    {
        if (!Guid.TryParse(projectId, out var parsedProjectId))
        {
            throw new HubException("Invalid projectId.");
        }

        Guid? parsedViewId = null;
        if (!string.IsNullOrWhiteSpace(viewId))
        {
            if (!Guid.TryParse(viewId, out var vid))
            {
                throw new HubException("Invalid viewId.");
            }

            parsedViewId = vid;
        }

        var (userId, displayName, email) = GetCurrentUser();
        await BindTenantAsync(userId);
        var access = await _projectAccess.GetProjectAccessAsync(userId, parsedProjectId, Context.ConnectionAborted);
        if (!access.CanRead)
        {
            throw new HubException("Project not found.");
        }

        var groupName = CollaborationNotifier.ProjectGroup(parsedProjectId);

        var users = _presence.SetActiveView(Context.ConnectionId, userId, displayName, email, parsedProjectId, parsedViewId);
        await Clients.Group(groupName).SendAsync("PresenceUpdated", users);
    }

    private async Task BindTenantAsync(Guid userId)
    {
        var memberships = _db.ActiveTenantMemberships.Where(m => m.UserId == userId);
        var selection = Context.GetHttpContext()?.Request.Query["tenantId"].ToString();
        if (!string.IsNullOrEmpty(selection))
        {
            if (!Guid.TryParse(selection, out var id) || !await memberships.AnyAsync(m => m.TenantId == id, Context.ConnectionAborted))
                throw new HubException("Workspace nicht gefunden.");
            _db.ActiveTenantId = id;
            return;
        }
        var ids = await memberships.Select(m => m.TenantId).Take(2).ToListAsync(Context.ConnectionAborted);
        if (ids.Count != 1) throw new HubException("Bitte einen Mandanten auswählen.");
        _db.ActiveTenantId = ids[0];
    }

    public override async Task OnDisconnectedAsync(Exception? exception)
    {
        var updates = _presence.Disconnect(Context.ConnectionId);
        foreach (var (projectId, users) in updates)
        {
            var groupName = CollaborationNotifier.ProjectGroup(projectId);
            await Clients.Group(groupName).SendAsync("PresenceUpdated", users);
        }

        await base.OnDisconnectedAsync(exception);
    }

    private (Guid UserId, string DisplayName, string Email) GetCurrentUser()
    {
        var user = Context.User ?? throw new HubException("Unauthenticated connection.");
        var idStr = user.FindFirstValue(ClaimTypes.NameIdentifier) ?? user.FindFirstValue("sub");
        if (!Guid.TryParse(idStr, out var userId))
        {
            throw new HubException("Invalid user identifier claim.");
        }

        var displayName = user.FindFirstValue("displayName")
            ?? user.FindFirstValue(ClaimTypes.Name)
            ?? "Unknown";
        var email = user.FindFirstValue(ClaimTypes.Email)
            ?? user.FindFirstValue("email")
            ?? string.Empty;

        return (userId, displayName, email);
    }
}
