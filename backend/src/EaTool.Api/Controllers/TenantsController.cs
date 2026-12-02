using System.Security.Claims;
using EaTool.Api.Data;
using EaTool.Api.Domain;
using EaTool.Api.Services;
using EaTool.Api.Filters;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace EaTool.Api.Controllers;

[ApiController]
[Authorize]
[Route("api/tenants")]
public sealed class TenantsController(EaToolDbContext db) : ControllerBase
{
    public sealed record CreateTenantRequest(string Name, Guid AdministratorUserId);

    [HttpGet]
    public async Task<IActionResult> List(CancellationToken ct)
    {
        var userId = Guid.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);
        var tenants = await (from m in db.TenantMemberships
                             join t in db.Tenants on m.TenantId equals t.Id
                             where m.UserId == userId && t.IsActive
                             orderby t.Name
                             select new { t.Id, t.Name, m.IsTenantAdmin,
                                 TeamIds = db.TeamMembers.Where(x => x.UserId == userId && x.Team!.TenantId == t.Id)
                                     .Select(x => x.TeamId).ToList() }).ToListAsync(ct);
        return Ok(tenants);
    }

    public sealed record SetAdministratorRequest(bool IsTenantAdmin);

    [Authorize(Policy = AuthorizationPolicies.SuperAdmin)]
    [HttpGet("~/api/admin/tenants")]
    public async Task<IActionResult> ListAll(CancellationToken ct) =>
        Ok(await db.Tenants.OrderBy(t => t.Name).Select(t => new { t.Id, t.Name, t.IsActive }).ToListAsync(ct));

    public sealed record UpdateTenantRequest(string? Name, bool? IsActive);

    [Authorize(Policy = AuthorizationPolicies.SuperAdmin)]
    [HttpPatch("~/api/admin/tenants/{id:guid}")]
    public async Task<IActionResult> Update(Guid id, UpdateTenantRequest request, [FromServices] CollaborationNotifier notifier, CancellationToken ct)
    {
        var tenant = await db.Tenants.FindAsync([id], ct);
        if (tenant == null) return NotFound();
        if (request.Name is not null)
        {
            var name = request.Name.Trim();
            if (name.Length is 0 or > 200) return BadRequest();
            tenant.Name = name;
        }
        if (request.IsActive.HasValue) tenant.IsActive = request.IsActive.Value;
        await db.SaveChangesAsync(ct);
        if (request.IsActive == false)
        {
            var projects = await db.Projects.Where(p => p.TenantId == id).Select(p => p.Id).ToListAsync(ct);
            var members = await db.TenantMemberships.Where(m => m.TenantId == id).Select(m => m.UserId).ToListAsync(ct);
            var ids = projects.ToHashSet();
            foreach (var user in members) await notifier.RevokeUserAccessAsync(user, ids, ct);
        }
        return NoContent();
    }

    [Authorize(Policy = AuthorizationPolicies.SuperAdmin)]
    [HttpGet("~/api/admin/tenants/{id:guid}/export")]
    public async Task<IActionResult> Export(Guid id, [FromServices] ModelExportService exporter, CancellationToken ct)
    {
        db.ActiveTenantId = id;
        await using var tx = await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable, ct);
        var tenant = await db.Tenants.AsNoTracking().SingleOrDefaultAsync(t => t.Id == id, ct);
        if (tenant == null) return NotFound();
        var teams = await db.Teams.OrderBy(t => t.Name).Select(t => new { t.Id, t.Name, t.Description }).ToListAsync(ct);
        var members = await (from m in db.TenantMemberships join u in db.Users on m.UserId equals u.Id
                             where m.TenantId == id select new { u.Id, u.Email, u.DisplayName, m.IsTenantAdmin }).ToListAsync(ct);
        var teamMembers = await db.TeamMembers.Select(m => new { m.TeamId, m.UserId, m.Role }).ToListAsync(ct);
        var shares = await db.ProjectTeamShares.Select(s => new { s.ProjectId, s.TeamId, s.Role }).ToListAsync(ct);
        var projects = await db.Projects.OrderBy(p => p.Name).Select(p => new { p.Id, p.TeamId, p.Name, p.Description }).ToListAsync(ct);
        var workspaces = new List<object>();
        foreach (var project in projects)
        {
            var model = await exporter.ExportAsync(project.Id, ct);
            workspaces.Add(new { project.Id, project.TeamId, project.Name, project.Description, model = System.Text.Json.JsonSerializer.Deserialize<System.Text.Json.JsonElement>(model!.JsonBytes) });
        }
        await tx.CommitAsync(ct);
        return Ok(new { format = "urbanist-tenant-v1", tenant, teams, members, teamMembers, shares, workspaces });
    }

    [Authorize(Policy = AuthorizationPolicies.SuperAdmin)]
    [HttpDelete("~/api/admin/tenants/{id:guid}")]
    public async Task<IActionResult> Delete(Guid id, [FromServices] CollaborationNotifier notifier, CancellationToken ct)
    {
        db.ActiveTenantId = id;
        await using var tx = await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable, ct);
        if (!await db.Tenants.AnyAsync(t => t.Id == id, ct)) return NotFound();
        var projects = await db.Projects.Select(p => p.Id).ToListAsync(ct);
        var members = await db.TenantMemberships.Where(m => m.TenantId == id).Select(m => m.UserId).ToListAsync(ct);
        await db.PersonalAccessTokens.Where(t => t.TenantId == id).ExecuteDeleteAsync(ct);
        await db.ModelElements.Where(e => e.CatalogTenantId == id)
            .ExecuteUpdateAsync(s => s.SetProperty(e => e.CatalogTenantId, (Guid?)null).SetProperty(e => e.CatalogEntryId, (Guid?)null), ct);
        await db.CatalogEntries.Where(e => e.TenantId == id).ExecuteDeleteAsync(ct);
        foreach (var project in projects) await ProjectDeletion.DeleteAsync(db, project, ct);
        await db.Teams.Where(t => t.TenantId == id).ExecuteDeleteAsync(ct);
        await db.Tenants.Where(t => t.Id == id).ExecuteDeleteAsync(ct);
        await tx.CommitAsync(ct);
        var ids = projects.ToHashSet();
        foreach (var user in members) await notifier.RevokeUserAccessAsync(user, ids, ct);
        return NoContent();
    }

    [Authorize(Policy = AuthorizationPolicies.SuperAdmin)]
    [HttpPut("{tenantId:guid}/administrators/{userId:guid}")]
    public async Task<IActionResult> SetAdministrator(Guid tenantId, Guid userId, SetAdministratorRequest request, CancellationToken ct)
    {
        if (!await db.Tenants.AnyAsync(t => t.Id == tenantId, ct) || !await db.Users.AnyAsync(u => u.Id == userId, ct)) return NotFound();
        var membership = await db.TenantMemberships.FindAsync([tenantId, userId], ct);
        if (membership == null)
        {
            if (!request.IsTenantAdmin) return NotFound();
            membership = new TenantMembership { TenantId = tenantId, UserId = userId };
            db.TenantMemberships.Add(membership);
        }
        membership.IsTenantAdmin = request.IsTenantAdmin;
        await db.SaveChangesAsync(ct);
        return NoContent();
    }

    [HttpGet("{tenantId:guid}/members")]
    [RequireTenantManagement]
    public async Task<IActionResult> Members(Guid tenantId, CancellationToken ct) =>
        Ok(await (from m in db.TenantMemberships
                  join u in db.Users on m.UserId equals u.Id
                  where m.TenantId == tenantId
                  orderby u.DisplayName
                  select new { u.Id, u.DisplayName, u.Email, m.IsTenantAdmin }).ToListAsync(ct));

    [HttpDelete("{tenantId:guid}/members/{userId:guid}")]
    [RequireTenantManagement]
    public async Task<IActionResult> RemoveMember(Guid tenantId, Guid userId, [FromServices] CollaborationNotifier notifier, CancellationToken ct)
    {
        var membership = await db.TenantMemberships.FindAsync([tenantId, userId], ct);
        if (membership == null) return NotFound();
        if (membership.IsTenantAdmin && !User.HasClaim("isSuperAdmin", "true")) return Forbid();
        var projects = await db.Projects.Select(p => p.Id).ToListAsync(ct);
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await db.TeamMembers.Where(m => m.UserId == userId).ExecuteDeleteAsync(ct);
        await db.PersonalAccessTokens.Where(t => t.UserId == userId && t.RevokedAt == null)
            .ExecuteUpdateAsync(s => s.SetProperty(t => t.RevokedAt, DateTime.UtcNow), ct);
        var email = await db.Users.Where(u => u.Id == userId).Select(u => u.Email).SingleAsync(ct);
        await db.UserInvitations.Where(i => i.Email == email && i.AcceptedAt == null && i.RevokedAt == null)
            .ExecuteUpdateAsync(s => s.SetProperty(i => i.RevokedAt, DateTime.UtcNow), ct);
        db.TenantMemberships.Remove(membership);
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        await notifier.RevokeUserAccessAsync(userId, projects.ToHashSet(), ct);
        return NoContent();
    }

    [HttpPost]
    [Authorize(Policy = AuthorizationPolicies.SuperAdmin)]
    public async Task<IActionResult> Create(CreateTenantRequest request, CancellationToken ct)
    {
        var name = request.Name.Trim();
        if (name.Length is 0 or > 200) return BadRequest();
        if (!await db.Users.AnyAsync(u => u.Id == request.AdministratorUserId && u.IsActive, ct)) return NotFound();
        var tenant = new Tenant { Id = Guid.NewGuid(), Name = name };
        db.Tenants.Add(tenant);
        db.TenantMemberships.Add(new TenantMembership { TenantId = tenant.Id, UserId = request.AdministratorUserId, IsTenantAdmin = true });
        await db.SaveChangesAsync(ct);
        return StatusCode(201, new { tenant.Id, tenant.Name });
    }
}
