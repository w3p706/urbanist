using EaTool.Api.Contracts;
using EaTool.Api.Data;
using EaTool.Api.Domain;
using Microsoft.EntityFrameworkCore;

namespace EaTool.Api.Services;

public sealed record ProjectAccessResult(
    bool HasAccess,
    Guid TeamId,
    string TeamName,
    string? Role,
    bool IsProjectOwnerEditor = false,
    IReadOnlySet<Guid>? EditableTeamIds = null,
    IReadOnlySet<Guid>? MemberTeamIds = null,
    Guid UserId = default,
    Guid TenantId = default)
{
    private static readonly IReadOnlySet<Guid> EmptySet = new HashSet<Guid>();

    public static readonly ProjectAccessResult Denied = new(
        false,
        Guid.Empty,
        string.Empty,
        null,
        false,
        EmptySet,
        EmptySet);

    public IReadOnlySet<Guid> EffectiveEditableTeamIds => EditableTeamIds ?? EmptySet;
    public IReadOnlySet<Guid> EffectiveMemberTeamIds => MemberTeamIds ?? EmptySet;

    public bool CanRead => HasAccess && TeamRoles.CanRead(Role);
    public bool CanComment => HasAccess && TeamRoles.CanComment(Role);
    public bool CanEdit => HasAccess && TeamRoles.CanEdit(Role);

    public bool CanEditPackageOwner(Guid? effectiveOwnerTeamId)
    {
        if (!CanEdit)
        {
            return false;
        }

        if (IsProjectOwnerEditor)
        {
            return true;
        }

        if (!effectiveOwnerTeamId.HasValue)
        {
            return true;
        }

        return EffectiveEditableTeamIds.Contains(effectiveOwnerTeamId.Value);
    }

    /// <summary>
    /// True when the current user is an Editor in this project and is registered as personal owner
    /// (<c>OwnerUserId</c>) of the entity. Grants content edits even inside another department's package.
    /// </summary>
    public bool IsEntityOwner(Guid? ownerUserId) =>
        CanEdit && UserId != Guid.Empty && ownerUserId.HasValue && ownerUserId.Value == UserId;

    /// <summary>
    /// Content edit permission for an element/view: department package authority OR personal ownership.
    /// Structural operations (move package, delete, reassign owner) must keep using <see cref="CanEditPackageOwner"/>.
    /// </summary>
    public bool CanEditEntityContent(Guid? effectivePackageOwnerTeamId, Guid? ownerUserId) =>
        CanEditPackageOwner(effectivePackageOwnerTeamId) || IsEntityOwner(ownerUserId);

    public bool CanAuthorRelationshipEndpoint(Guid? catalogEntryId, Guid? packageOwnerTeamId, Guid? ownerUserId) =>
        !catalogEntryId.HasValue && CanEditEntityContent(packageOwnerTeamId, ownerUserId);

    /// <summary>Only package authorities may assign or change the personal owner of an entity.</summary>
    public bool CanAssignOwner(Guid? effectivePackageOwnerTeamId) => CanEditPackageOwner(effectivePackageOwnerTeamId);
}

public sealed class ProjectAccessService
{
    private readonly EaToolDbContext _db;

    public ProjectAccessService(EaToolDbContext db)
    {
        _db = db;
    }

    public async Task<ProjectAccessResult> GetProjectAccessAsync(
        Guid userId,
        Guid projectId,
        CancellationToken ct = default)
    {
        var projectInfo = await (
            from p in _db.Projects.AsNoTracking()
            join t in _db.Teams.AsNoTracking() on p.TeamId equals t.Id
            where p.Id == projectId
                  && _db.Users.Any(u => u.Id == userId && u.IsActive)
                  && _db.ActiveTenantMemberships.Any(m => m.UserId == userId && m.TenantId == p.TenantId)
            select new { p.TenantId, p.TeamId, TeamName = t.Name }
        ).SingleOrDefaultAsync(ct);

        if (projectInfo is null)
        {
            return ProjectAccessResult.Denied;
        }

        var userMemberships = await _db.TeamMembers
            .AsNoTracking()
            .Where(m => m.UserId == userId)
            .Select(m => new { m.TeamId, m.Role })
            .ToListAsync(ct);

        if (userMemberships.Count == 0)
        {
            return ProjectAccessResult.Denied;
        }

        var membershipByTeam = userMemberships.ToDictionary(m => m.TeamId, m => m.Role);

        var shares = await _db.ProjectTeamShares
            .AsNoTracking()
            .Where(s => s.ProjectId == projectId)
            .Select(s => new { s.TeamId, s.Role })
            .ToListAsync(ct);

        string? bestRole = null;
        var isOwnerEditor = false;
        var editableTeamIds = new HashSet<Guid>();
        var memberTeamIds = new HashSet<Guid>();

        if (membershipByTeam.TryGetValue(projectInfo.TeamId, out var primaryRole))
        {
            bestRole = TeamRoles.MaxRole(bestRole, primaryRole);
            memberTeamIds.Add(projectInfo.TeamId);
            if (TeamRoles.CanEdit(primaryRole))
            {
                isOwnerEditor = true;
                editableTeamIds.Add(projectInfo.TeamId);
            }
        }

        foreach (var share in shares)
        {
            if (!membershipByTeam.TryGetValue(share.TeamId, out var teamMemberRole))
            {
                continue;
            }

            var effectiveRole = TeamRoles.MinRole(teamMemberRole, share.Role);
            if (effectiveRole is null)
            {
                continue;
            }

            bestRole = TeamRoles.MaxRole(bestRole, effectiveRole);
            memberTeamIds.Add(share.TeamId);
            if (TeamRoles.CanEdit(effectiveRole))
            {
                editableTeamIds.Add(share.TeamId);
            }
        }

        if (bestRole is null)
        {
            return ProjectAccessResult.Denied;
        }

        return new ProjectAccessResult(
            HasAccess: true,
            TeamId: projectInfo.TeamId,
            TeamName: projectInfo.TeamName,
            Role: bestRole,
            IsProjectOwnerEditor: isOwnerEditor,
            EditableTeamIds: editableTeamIds,
            MemberTeamIds: memberTeamIds,
            UserId: userId,
            TenantId: projectInfo.TenantId);
    }

    public async Task<string?> GetTeamRoleAsync(Guid userId, Guid teamId, CancellationToken ct = default)
    {
        return await _db.TeamMembers
            .AsNoTracking()
            .Where(m => m.TeamId == teamId && m.UserId == userId)
            .Select(m => m.Role)
            .SingleOrDefaultAsync(ct);
    }

    /// <summary>
    /// Resolves effective OwnerTeamId for every package in a project by walking up ParentPackageId.
    /// </summary>
    public async Task<Dictionary<Guid, Guid?>> ResolveEffectivePackageOwnersAsync(
        Guid projectId,
        CancellationToken ct = default)
    {
        var pkgs = await _db.Packages
            .AsNoTracking()
            .Where(p => p.ProjectId == projectId)
            .Select(p => new { p.Id, p.ParentPackageId, p.OwnerTeamId })
            .ToListAsync(ct);

        var byId = pkgs.ToDictionary(p => p.Id);
        var resolved = new Dictionary<Guid, Guid?>(pkgs.Count);

        Guid? Resolve(Guid id, HashSet<Guid> visiting)
        {
            if (resolved.TryGetValue(id, out var cached))
            {
                return cached;
            }

            if (!byId.TryGetValue(id, out var pkg) || !visiting.Add(id))
            {
                return null;
            }

            Guid? owner = pkg.OwnerTeamId;
            if (!owner.HasValue && pkg.ParentPackageId.HasValue)
            {
                owner = Resolve(pkg.ParentPackageId.Value, visiting);
            }

            resolved[id] = owner;
            return owner;
        }

        foreach (var pkg in pkgs)
        {
            Resolve(pkg.Id, new HashSet<Guid>());
        }

        return resolved;
    }

    public async Task<bool> CanEditPackageAsync(
        ProjectAccessResult access,
        Guid projectId,
        Guid packageId,
        CancellationToken ct = default)
    {
        if (!access.CanEdit)
        {
            return false;
        }

        if (access.IsProjectOwnerEditor)
        {
            return true;
        }

        var owners = await ResolveEffectivePackageOwnersAsync(projectId, ct);
        if (!owners.TryGetValue(packageId, out var effectiveOwner))
        {
            return false;
        }

        return access.CanEditPackageOwner(effectiveOwner);
    }

    /// <summary>
    /// Content edit check honouring the personal owner privilege (see <see cref="ProjectAccessResult.CanEditEntityContent"/>).
    /// </summary>
    public async Task<bool> CanEditEntityContentAsync(
        ProjectAccessResult access,
        Guid projectId,
        Guid packageId,
        Guid? ownerUserId,
        CancellationToken ct = default)
    {
        if (access.IsEntityOwner(ownerUserId))
        {
            return true;
        }

        return await CanEditPackageAsync(access, projectId, packageId, ct);
    }

    public async Task<IReadOnlySet<Guid>> GetParticipatingTeamIdsAsync(
        Guid projectId,
        CancellationToken ct = default)
    {
        var primaryTeamId = await _db.Projects
            .AsNoTracking()
            .Where(p => p.Id == projectId)
            .Select(p => (Guid?)p.TeamId)
            .SingleOrDefaultAsync(ct);

        var set = new HashSet<Guid>();
        if (primaryTeamId.HasValue)
        {
            set.Add(primaryTeamId.Value);
        }

        var sharedTeamIds = await _db.ProjectTeamShares
            .AsNoTracking()
            .Where(s => s.ProjectId == projectId)
            .Select(s => s.TeamId)
            .ToListAsync(ct);

        foreach (var id in sharedTeamIds)
        {
            set.Add(id);
        }

        return set;
    }

    public async Task<IReadOnlyList<Guid>> GetProjectIdsAssociatedWithTeamAsync(
        Guid teamId,
        CancellationToken ct = default)
    {
        var ownedIds = await _db.Projects
            .AsNoTracking()
            .Where(p => p.TeamId == teamId)
            .Select(p => p.Id)
            .ToListAsync(ct);

        var sharedIds = await _db.ProjectTeamShares
            .AsNoTracking()
            .Where(s => s.TeamId == teamId)
            .Select(s => s.ProjectId)
            .ToListAsync(ct);

        return ownedIds.Union(sharedIds).ToList();
    }

    /// <summary>
    /// Re-evaluates the user's effective access for the candidate projects after a role/membership/share change
    /// and pushes the result to open SignalR sessions: full revocation (AccessRevoked), comment-group alignment
    /// plus <c>ProjectAccessChanged</c> for still-readable projects, and <c>MentionableUsersChanged</c> so other
    /// members refresh their @mention suggestions.
    /// </summary>
    public async Task SyncUserSignalRAccessAsync(
        Guid userId,
        IEnumerable<Guid> candidateProjectIds,
        CollaborationNotifier notifier,
        CancellationToken ct = default)
    {
        var projectIds = candidateProjectIds.Distinct().ToList();
        var revokeAll = new HashSet<Guid>();
        var changedRoles = new Dictionary<Guid, string>();

        foreach (var projectId in projectIds)
        {
            var access = await GetProjectAccessAsync(userId, projectId, ct);
            if (!access.CanRead)
            {
                revokeAll.Add(projectId);
            }
            else
            {
                changedRoles[projectId] = access.Role!;
            }
        }

        if (revokeAll.Count > 0)
        {
            await notifier.RevokeUserAccessAsync(userId, revokeAll, ct);
        }

        if (changedRoles.Count > 0)
        {
            await notifier.UserProjectAccessChangedAsync(userId, changedRoles, ct);
        }

        foreach (var projectId in projectIds)
        {
            await notifier.MentionableUsersChangedAsync(projectId, ct);
        }
    }

    public async Task<IReadOnlyList<ProjectTeamShareDto>> GetProjectTeamSharesAsync(
        Guid projectId,
        CancellationToken ct = default)
    {
        return await (
            from s in _db.ProjectTeamShares.AsNoTracking()
            join t in _db.Teams.AsNoTracking() on s.TeamId equals t.Id
            where s.ProjectId == projectId
            orderby t.Name
            select new ProjectTeamShareDto(s.TeamId, t.Name, s.Role, s.CreatedAt)
        ).ToListAsync(ct);
    }

    public async Task BroadcastProjectSharesUpdatedAsync(
        Guid projectId,
        CollaborationNotifier notifier,
        CancellationToken ct = default)
    {
        var owner = await (
            from p in _db.Projects.AsNoTracking()
            join t in _db.Teams.AsNoTracking() on p.TeamId equals t.Id
            where p.Id == projectId
            select new ProjectTeamOptionDto(t.Id, t.Name)
        ).SingleOrDefaultAsync(ct);

        var shares = await GetProjectTeamSharesAsync(projectId, ct);
        var participating = new List<ProjectTeamOptionDto>();
        if (owner is not null)
        {
            participating.Add(owner);
        }
        participating.AddRange(shares.Select(s => new ProjectTeamOptionDto(s.TeamId, s.TeamName)));
        participating = participating
            .OrderBy(t => t.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();

        await notifier.ProjectSharesUpdatedAsync(
            projectId,
            new ProjectSharesUpdatedEventDto(projectId, shares, participating),
            ct);
    }
}
