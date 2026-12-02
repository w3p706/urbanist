using System.Security.Claims;
using System.Text.Json;
using System.Text.Json.Serialization;
using EaTool.Api.Contracts;
using EaTool.Api.Data;
using EaTool.Api.Domain;
using EaTool.Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace EaTool.Api.Controllers;

[ApiController]
[Authorize(Policy = AuthorizationPolicies.SuperAdmin)]
[Route("api/admin/tenants/import")]
public sealed class TenantImportController(EaToolDbContext db, ModelImportService importer, CollaborationNotifier notifier) : ControllerBase
{
    public sealed record Header(Guid Id, string Name, [property: JsonRequired] bool IsActive);
    public sealed record TeamRow(Guid Id, string Name, string Description);
    public sealed record Member(Guid Id, string Email, [property: JsonRequired] bool IsTenantAdmin);
    public sealed record Assignment(Guid TeamId, Guid UserId, string Role);
    public sealed record Share(Guid ProjectId, Guid TeamId, string Role);
    public sealed record Workspace(Guid Id, Guid TeamId, string Name, string Description, JsonElement Model);
    public sealed record Archive(string Format, Header Tenant, TeamRow[] Teams, Member[] Members,
        Assignment[] TeamMembers, Share[] Shares, Workspace[] Workspaces);

    private static bool ValidName(string? name) => !string.IsNullOrWhiteSpace(name) && name.Length <= 200;

    [HttpPost]
    public async Task<IActionResult> Import(Archive archive, CancellationToken ct)
    {
        if (archive.Format != "urbanist-tenant-v1" || archive.Tenant.Id == Guid.Empty || !ValidName(archive.Tenant.Name))
            return BadRequest(new { message = "Bitte einen gültigen Mandantenexport im Format urbanist-tenant-v1 auswählen." });

        if (archive.Teams.Any(t => t == null || t.Id == Guid.Empty || !ValidName(t.Name)) ||
            archive.Workspaces.Any(w => w == null || w.Id == Guid.Empty || !ValidName(w.Name) || w.Model.ValueKind != JsonValueKind.Object) ||
            archive.Members.Any(m => m == null || m.Id == Guid.Empty || string.IsNullOrWhiteSpace(m.Email)) ||
            archive.Teams.DistinctBy(t => t.Id).Count() != archive.Teams.Length ||
            archive.Teams.DistinctBy(t => t.Name).Count() != archive.Teams.Length ||
            archive.Members.DistinctBy(m => m.Id).Count() != archive.Members.Length ||
            archive.Members.DistinctBy(m => m.Email, StringComparer.OrdinalIgnoreCase).Count() != archive.Members.Length ||
            archive.Workspaces.DistinctBy(w => w.Id).Count() != archive.Workspaces.Length)
            return BadRequest(new { message = "Mandantendaten enthalten ungültige oder doppelte Einträge." });

        var teams = archive.Teams.ToDictionary(t => t.Id, t => Guid.NewGuid());
        var projects = archive.Workspaces.ToDictionary(w => w.Id);
        var members = archive.Members.Select(m => m.Id).ToHashSet();
        if (archive.Workspaces.Any(w => !teams.ContainsKey(w.TeamId)) ||
            archive.TeamMembers.Any(m => m == null || !teams.ContainsKey(m.TeamId) || !members.Contains(m.UserId) || !TeamRoles.IsValid(m.Role)) ||
            archive.TeamMembers.DistinctBy(m => (m.TeamId, m.UserId)).Count() != archive.TeamMembers.Length ||
            archive.Shares.Any(s => s == null || !projects.TryGetValue(s.ProjectId, out var w) || w.TeamId == s.TeamId ||
                !teams.ContainsKey(s.TeamId) || !TeamRoles.IsValid(s.Role)) ||
            archive.Shares.DistinctBy(s => (s.ProjectId, s.TeamId)).Count() != archive.Shares.Length)
            return BadRequest(new { message = "Teamzuordnung, Workspace-Freigabe oder Rolle ist ungültig." });

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var emails = archive.Members.Select(m => m.Email.ToLowerInvariant()).ToArray();
        var accounts = await db.Users.Where(u => emails.Contains(u.Email.ToLower()))
            .Select(u => new { u.Id, u.Email }).ToDictionaryAsync(u => u.Email, u => u.Id, StringComparer.OrdinalIgnoreCase, ct);
        var users = new Dictionary<Guid, Guid>();
        foreach (var member in archive.Members)
        {
            if (!accounts.TryGetValue(member.Email, out var userId))
                return BadRequest(new { message = $"Das Benutzerkonto {member.Email} muss vor dem Import angelegt werden." });
            users.Add(member.Id, userId);
        }

        var tenant = new Tenant { Id = Guid.NewGuid(), Name = archive.Tenant.Name, IsActive = archive.Tenant.IsActive };
        db.ActiveTenantId = tenant.Id;
        db.Tenants.Add(tenant);
        db.TenantMemberships.AddRange(archive.Members.Select(m => new TenantMembership
        {
            TenantId = tenant.Id, UserId = users[m.Id], IsTenantAdmin = m.IsTenantAdmin
        }));
        db.Teams.AddRange(archive.Teams.Select(t => new Team
        {
            TenantId = tenant.Id, Id = teams[t.Id], Name = t.Name, Description = t.Description
        }));
        db.TeamMembers.AddRange(archive.TeamMembers.Select(m => new TeamMember
        {
            TenantId = tenant.Id, TeamId = teams[m.TeamId], UserId = users[m.UserId], Role = m.Role
        }));
        var actor = Guid.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);
        var workspaceIds = archive.Workspaces.ToDictionary(w => w.Id, w => Guid.NewGuid());
        db.Projects.AddRange(archive.Workspaces.Select(w => new Project
        {
            Id = workspaceIds[w.Id], TenantId = tenant.Id, TeamId = teams[w.TeamId],
            Name = w.Name, Description = w.Description, CreatedByUserId = actor
        }));
        db.ProjectTeamShares.AddRange(archive.Shares.Select(s => new ProjectTeamShare
        {
            TenantId = tenant.Id, ProjectId = workspaceIds[s.ProjectId], TeamId = teams[s.TeamId],
            Role = s.Role, GrantedByUserId = actor
        }));
        await db.SaveChangesAsync(ct);
        var imported = new Dictionary<Guid, ImportResultDto>();
        foreach (var workspace in archive.Workspaces)
        {
            var id = workspaceIds[workspace.Id];
            var outcome = await importer.ImportAsync(id, workspace.Model.GetRawText(), ct);
            if (outcome.Result == null)
                return BadRequest(new { message = $"Das Modell im Workspace „{workspace.Name}“ konnte nicht importiert werden.", errors = outcome.Error?.Errors });
            imported.Add(id, outcome.Result);
        }
        await tx.CommitAsync(ct);
        foreach (var (id, result) in imported) await notifier.ProjectImportedAsync(id, result, ct);
        return StatusCode(201, new { tenant.Id, tenant.Name });
    }
}
