using EaTool.Api.Contracts;
using EaTool.Api.Data;
using EaTool.Api.Domain;
using Microsoft.EntityFrameworkCore;

namespace EaTool.Api.Services.Governance;

/// <summary>
/// Resolves project members eligible as personal owners and validates owner assignments.
/// </summary>
public sealed class OwnershipService
{
    private readonly EaToolDbContext _db;

    public OwnershipService(EaToolDbContext db)
    {
        _db = db;
    }

    /// <summary>
    /// All active users with (at least) read access to the project, with their best effective role.
    /// Mirrors <see cref="ProjectAccessService.GetProjectAccessAsync"/> semantics (owner team + shares, MinRole).
    /// </summary>
    public async Task<IReadOnlyList<AssignableOwnerDto>> GetAssignableOwnersAsync(Guid projectId, CancellationToken ct = default)
    {
        var projectTeamId = await _db.Projects
            .AsNoTracking()
            .Where(p => p.Id == projectId)
            .Select(p => (Guid?)p.TeamId)
            .SingleOrDefaultAsync(ct);

        if (!projectTeamId.HasValue)
        {
            return Array.Empty<AssignableOwnerDto>();
        }

        var shareRolesByTeam = (await _db.ProjectTeamShares
                .AsNoTracking()
                .Where(s => s.ProjectId == projectId)
                .Select(s => new { s.TeamId, s.Role })
                .ToListAsync(ct))
            .ToDictionary(s => s.TeamId, s => s.Role);

        var teamIds = new HashSet<Guid>(shareRolesByTeam.Keys) { projectTeamId.Value };

        var candidates = await (
            from m in _db.TeamMembers.AsNoTracking()
            join u in _db.Users.AsNoTracking() on m.UserId equals u.Id
            where teamIds.Contains(m.TeamId) && u.IsActive
            select new { u.Id, u.DisplayName, u.Email, m.TeamId, m.Role }
        ).ToListAsync(ct);

        var bestByUser = new Dictionary<Guid, AssignableOwnerDto>();
        foreach (var c in candidates)
        {
            var effectiveRole = c.TeamId == projectTeamId.Value
                ? c.Role
                : (shareRolesByTeam.TryGetValue(c.TeamId, out var shareRole) ? TeamRoles.MinRole(c.Role, shareRole) : null);

            if (!TeamRoles.CanRead(effectiveRole))
            {
                continue;
            }

            if (!bestByUser.TryGetValue(c.Id, out var existing) ||
                TeamRoles.Rank(effectiveRole) > TeamRoles.Rank(existing.Role))
            {
                bestByUser[c.Id] = new AssignableOwnerDto(c.Id, c.DisplayName, c.Email, effectiveRole!);
            }
        }

        return bestByUser.Values
            .OrderBy(u => u.DisplayName, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    public async Task<IReadOnlySet<Guid>> GetActiveReadableUserIdsAsync(Guid projectId, CancellationToken ct = default) =>
        (await GetAssignableOwnersAsync(projectId, ct)).Select(o => o.UserId).ToHashSet();

    /// <summary>
    /// Returns an error message (German UI copy) when <paramref name="ownerUserId"/> cannot be assigned, otherwise null.
    /// </summary>
    public async Task<string?> ValidateOwnerAsync(Guid projectId, Guid ownerUserId, CancellationToken ct = default)
    {
        var owners = await GetAssignableOwnersAsync(projectId, ct);
        return owners.Any(o => o.UserId == ownerUserId)
            ? null
            : "Als Owner können nur aktive Benutzer mit Zugriff auf diesen Workspace eingetragen werden.";
    }

    public static string? ValidateOwnerElementType(string elementType) =>
        OwnerRelevantElementTypes.IsSupported(elementType)
            ? null
            : $"Für Elemente vom Typ '{elementType}' kann kein persönlicher Owner geführt werden.";
}
