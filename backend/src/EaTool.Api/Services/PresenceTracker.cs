using EaTool.Api.Contracts;

namespace EaTool.Api.Services;

public sealed class PresenceTracker
{
    private readonly object _lock = new();
    private readonly Dictionary<string, ConnectionPresence> _connections = new(StringComparer.Ordinal);

    private sealed class ConnectionPresence
    {
        public Guid UserId { get; init; }
        public string DisplayName { get; init; } = string.Empty;
        public string Email { get; init; } = string.Empty;
        public Dictionary<Guid, Guid?> ProjectViews { get; } = new();
    }

    public IReadOnlyList<PresenceUserDto> JoinProject(string connectionId, Guid userId, string displayName, string email, Guid projectId)
    {
        lock (_lock)
        {
            if (!_connections.TryGetValue(connectionId, out var conn))
            {
                conn = new ConnectionPresence
                {
                    UserId = userId,
                    DisplayName = displayName,
                    Email = email
                };
                _connections[connectionId] = conn;
            }

            if (!conn.ProjectViews.ContainsKey(projectId))
            {
                conn.ProjectViews[projectId] = null;
            }

            return GetUsersForProjectUnlocked(projectId);
        }
    }

    public IReadOnlyList<PresenceUserDto> LeaveProject(string connectionId, Guid projectId)
    {
        lock (_lock)
        {
            if (_connections.TryGetValue(connectionId, out var conn))
            {
                conn.ProjectViews.Remove(projectId);
                if (conn.ProjectViews.Count == 0)
                {
                    _connections.Remove(connectionId);
                }
            }

            return GetUsersForProjectUnlocked(projectId);
        }
    }

    public IReadOnlyList<PresenceUserDto> SetActiveView(string connectionId, Guid userId, string displayName, string email, Guid projectId, Guid? viewId)
    {
        lock (_lock)
        {
            if (!_connections.TryGetValue(connectionId, out var conn))
            {
                conn = new ConnectionPresence
                {
                    UserId = userId,
                    DisplayName = displayName,
                    Email = email
                };
                _connections[connectionId] = conn;
            }

            conn.ProjectViews[projectId] = viewId;
            return GetUsersForProjectUnlocked(projectId);
        }
    }

    public Dictionary<Guid, IReadOnlyList<PresenceUserDto>> Disconnect(string connectionId)
    {
        lock (_lock)
        {
            var updates = new Dictionary<Guid, IReadOnlyList<PresenceUserDto>>();
            if (!_connections.Remove(connectionId, out var conn))
            {
                return updates;
            }

            foreach (var projectId in conn.ProjectViews.Keys)
            {
                updates[projectId] = GetUsersForProjectUnlocked(projectId);
            }

            return updates;
        }
    }

    public IReadOnlyList<PresenceUserDto> GetUsersForProject(Guid projectId)
    {
        lock (_lock)
        {
            return GetUsersForProjectUnlocked(projectId);
        }
    }

    public sealed record RevokedConnectionInfo(
        string ConnectionId,
        Guid ProjectId,
        IReadOnlyList<PresenceUserDto> UpdatedPresence);

    public IReadOnlyList<(string ConnectionId, Guid ProjectId)> GetUserProjectConnections(
        Guid userId,
        IReadOnlySet<Guid>? projectIds = null)
    {
        lock (_lock)
        {
            var result = new List<(string ConnectionId, Guid ProjectId)>();
            foreach (var (connectionId, conn) in _connections)
            {
                if (conn.UserId != userId)
                {
                    continue;
                }

                foreach (var pid in conn.ProjectViews.Keys)
                {
                    if (projectIds is null || projectIds.Contains(pid))
                    {
                        result.Add((connectionId, pid));
                    }
                }
            }

            return result;
        }
    }

    public IReadOnlyList<RevokedConnectionInfo> RemoveUserFromProjects(Guid userId, IReadOnlySet<Guid>? projectIds = null)
    {
        lock (_lock)
        {
            var revoked = new List<(string ConnectionId, Guid ProjectId)>();
            var emptyConnections = new List<string>();

            foreach (var (connectionId, conn) in _connections)
            {
                if (conn.UserId != userId)
                {
                    continue;
                }

                var matchingProjects = conn.ProjectViews.Keys
                    .Where(pid => projectIds is null || projectIds.Contains(pid))
                    .ToList();

                foreach (var pid in matchingProjects)
                {
                    conn.ProjectViews.Remove(pid);
                    revoked.Add((connectionId, pid));
                }

                if (conn.ProjectViews.Count == 0)
                {
                    emptyConnections.Add(connectionId);
                }
            }

            foreach (var connectionId in emptyConnections)
            {
                _connections.Remove(connectionId);
            }

            var presenceByProject = new Dictionary<Guid, IReadOnlyList<PresenceUserDto>>();
            var results = new List<RevokedConnectionInfo>(revoked.Count);
            foreach (var (connectionId, projectId) in revoked)
            {
                if (!presenceByProject.TryGetValue(projectId, out var presence))
                {
                    presence = GetUsersForProjectUnlocked(projectId);
                    presenceByProject[projectId] = presence;
                }

                results.Add(new RevokedConnectionInfo(connectionId, projectId, presence));
            }

            return results;
        }
    }

    private IReadOnlyList<PresenceUserDto> GetUsersForProjectUnlocked(Guid projectId)
    {
        // Group by userId so multiple tabs by the same user show cleanly with the most recent non-null viewId
        var byUser = new Dictionary<Guid, PresenceUserDto>();
        foreach (var conn in _connections.Values)
        {
            if (!conn.ProjectViews.TryGetValue(projectId, out var viewId))
            {
                continue;
            }

            if (!byUser.TryGetValue(conn.UserId, out var existing) || (existing.ViewId is null && viewId is not null))
            {
                byUser[conn.UserId] = new PresenceUserDto(conn.UserId, conn.DisplayName, conn.Email, viewId);
            }
        }

        return byUser.Values
            .OrderBy(u => u.DisplayName, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }
}
