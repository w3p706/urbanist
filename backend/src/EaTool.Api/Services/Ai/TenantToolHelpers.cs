using EaTool.Api.Contracts;
using EaTool.Api.Data;
using EaTool.Api.Domain;
using Microsoft.EntityFrameworkCore;

namespace EaTool.Api.Services.Ai;

public sealed record WorkspaceListItem(
    Guid Id,
    string Name,
    string Description,
    Guid TeamId,
    string TeamName,
    string Role,
    Guid? DefaultViewId,
    DateTime CreatedAt,
    int ElementCount,
    int ViewCount);

/// <summary>Shared by the MCP and tenant chat <c>list_workspaces</c> tools.</summary>
public static class WorkspaceListing
{
    /// <param name="includeShared">
    /// Also lists workspaces that a team of the user can read through a share (effective role = min(team role, share role)).
    /// The MCP tool keeps listing owned-team workspaces only.
    /// </param>
    public static async Task<List<WorkspaceListItem>> LoadAsync(
        EaToolDbContext db,
        Guid userId,
        Guid? pinnedProjectId,
        string? query,
        CancellationToken ct,
        bool includeShared = false)
    {
        var memberships = await db.TeamMembers.AsNoTracking()
            .Where(m => m.UserId == userId)
            .Select(m => new { m.TeamId, m.Role })
            .ToListAsync(ct);
        var roleByTeam = memberships.ToDictionary(m => m.TeamId, m => m.Role);
        var userTeamIds = roleByTeam.Keys.ToList();

        var shares = includeShared
            ? await db.ProjectTeamShares.AsNoTracking()
                .Where(s => userTeamIds.Contains(s.TeamId))
                .Select(s => new { s.ProjectId, s.TeamId, s.Role })
                .ToListAsync(ct)
            : [];
        var sharedProjectIds = shares.Select(x => x.ProjectId).Distinct().ToList();

        var dbQuery = db.Projects.AsNoTracking()
            .Where(p => userTeamIds.Contains(p.TeamId) || sharedProjectIds.Contains(p.Id));
        if (pinnedProjectId.HasValue)
        {
            var pinned = pinnedProjectId.Value;
            dbQuery = dbQuery.Where(p => p.Id == pinned);
        }

        var rows = await dbQuery
            .OrderByDescending(p => p.CreatedAt)
            .Select(p => new
            {
                p.Id,
                p.Name,
                p.Description,
                p.TeamId,
                TeamName = p.Team!.Name,
                p.DefaultViewId,
                p.CreatedAt,
                ElementCount = p.Elements.Count(),
                ViewCount = p.Views.Count()
            })
            .ToListAsync(ct);

        var items = new List<WorkspaceListItem>(rows.Count);
        foreach (var r in rows)
        {
            string? role = roleByTeam.GetValueOrDefault(r.TeamId);
            foreach (var share in shares.Where(x => x.ProjectId == r.Id))
            {
                if (roleByTeam.TryGetValue(share.TeamId, out var memberRole))
                {
                    role = TeamRoles.MaxRole(role, TeamRoles.MinRole(memberRole, share.Role));
                }
            }

            if (role is null)
            {
                continue;
            }

            items.Add(new WorkspaceListItem(
                r.Id, r.Name, r.Description, r.TeamId, r.TeamName, role, r.DefaultViewId, r.CreatedAt, r.ElementCount, r.ViewCount));
        }

        if (!string.IsNullOrWhiteSpace(query))
        {
            var needle = query.Trim();
            items = items.Where(x =>
                x.Name.Contains(needle, StringComparison.OrdinalIgnoreCase) ||
                x.Description.Contains(needle, StringComparison.OrdinalIgnoreCase) ||
                x.TeamName.Contains(needle, StringComparison.OrdinalIgnoreCase)).ToList();
        }

        return items;
    }
}

public static class TenantDashboardPayload
{
    /// <summary>Keeps the payload small for agents: the application list and the action center are UI helpers.</summary>
    public static TenantDashboardDto ForAgents(TenantDashboardDto value) =>
        value with
        {
            Portfolio = value.Portfolio with { Applications = Array.Empty<DashboardApplicationDto>() },
            Actions = Array.Empty<InboxItemDto>(),
            Findings = value.Findings.Take(100).ToList()
        };
}
