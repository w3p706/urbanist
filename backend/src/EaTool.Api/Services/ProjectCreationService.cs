using EaTool.Api.Contracts;
using EaTool.Api.Data;
using EaTool.Api.Domain;
using Microsoft.EntityFrameworkCore;

namespace EaTool.Api.Services;

public sealed class ProjectCreationService(EaToolDbContext db, CollaborationNotifier notifier)
{
    public async Task<(ProjectSummaryDto? Project, int StatusCode, string? Error)> CreateAsync(
        Guid userId, CreateProjectRequest request, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(request.Name))
        {
            return (null, 400, "Bitte gib einen Workspace-Namen an.");
        }

        if (request.Name.Trim().Length > 200)
        {
            return (null, 400, "Der Workspace-Name darf höchstens 200 Zeichen enthalten.");
        }

        TeamMember? targetMembership;
        if (request.TeamId.HasValue)
        {
            targetMembership = await db.TeamMembers
                .AsNoTracking()
                .Include(m => m.Team)
                .SingleOrDefaultAsync(m => m.UserId == userId && m.TeamId == request.TeamId.Value, ct);

            if (targetMembership is null || targetMembership.Team is null)
            {
                return (null, 404, "Team nicht gefunden.");
            }

            if (!TeamRoles.CanEdit(targetMembership.Role))
            {
                return (null, 403, "Zum Anlegen eines Workspaces ist die Rolle Bearbeiten im Zielteam erforderlich.");
            }
        }
        else
        {
            var editorMemberships = await db.TeamMembers
                .AsNoTracking()
                .Include(m => m.Team)
                .Where(m => m.UserId == userId && m.Role == TeamRoles.Editor)
                .ToListAsync(ct);

            if (editorMemberships.Count == 0)
            {
                return (null, 403, "Du hast in keinem Team die Rolle Bearbeiten.");
            }

            if (editorMemberships.Count > 1)
            {
                var teams = string.Join(", ", editorMemberships.Select(m => $"{m.Team!.Name} ({m.TeamId})"));
                return (null, 400, $"Bitte wähle mit teamId eines deiner Teams mit der Rolle Bearbeiten: {teams}.");
            }

            targetMembership = editorMemberships[0];
        }

        var project = new Project
        {
            Id = Guid.NewGuid(),
            TenantId = targetMembership.Team!.TenantId,
            TeamId = targetMembership.TeamId,
            Name = request.Name.Trim(),
            Description = request.Description?.Trim() ?? string.Empty,
            CreatedAt = DateTime.UtcNow,
            CreatedByUserId = userId
        };

        db.Projects.Add(project);
        await db.SaveChangesAsync(ct);

        var dto = new ProjectSummaryDto(
            project.Id,
            project.TeamId,
            targetMembership.Team!.Name,
            targetMembership.Role,
            project.Name,
            project.Description,
            project.CreatedAt,
            project.CreatedByUserId,
            IsEmpty: true,
            ElementCount: 0,
            ViewCount: 0,
            DefaultViewId: project.DefaultViewId,
            CanManageProject: true,
            EditableTeamIds: [project.TeamId],
            SharedTeamCount: 0);

        await notifier.ProjectUpdatedAsync(project.Id,
            new ProjectUpdatedEventDto(project.Id, project.Name, project.Description, project.DefaultViewId), ct);
        return (dto, 201, null);
    }
}
