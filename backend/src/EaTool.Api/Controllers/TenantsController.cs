using System.Security.Claims;
using System.Text;
using EaTool.Api.Contracts;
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
    public async Task<ActionResult<IReadOnlyList<AdminTenantSummaryDto>>> ListAll(CancellationToken ct)
    {
        var teamsByTenant = await db.Teams.AsNoTracking().IgnoreQueryFilters()
            .GroupBy(t => t.TenantId)
            .Select(g => new { TenantId = g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.TenantId, x => x.Count, ct);
        var membersByTenant = await db.TenantMemberships.AsNoTracking()
            .GroupBy(m => m.TenantId)
            .Select(g => new { TenantId = g.Key, MemberCount = g.Count(), AdminCount = g.Count(m => m.IsTenantAdmin) })
            .ToDictionaryAsync(x => x.TenantId, ct);
        var workspacesByTenant = await db.Projects.AsNoTracking().IgnoreQueryFilters()
            .GroupBy(p => p.TenantId)
            .Select(g => new { TenantId = g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.TenantId, x => x.Count, ct);

        var tenants = await db.Tenants.AsNoTracking()
            .OrderBy(t => t.Name)
            .Select(t => new { t.Id, t.Name, t.IsActive })
            .ToListAsync(ct);

        var result = tenants.Select(t =>
        {
            membersByTenant.TryGetValue(t.Id, out var mem);
            return new AdminTenantSummaryDto(
                t.Id,
                t.Name,
                t.IsActive,
                teamsByTenant.GetValueOrDefault(t.Id, 0),
                mem?.MemberCount ?? 0,
                workspacesByTenant.GetValueOrDefault(t.Id, 0),
                mem?.AdminCount ?? 0);
        }).ToList();

        return Ok(result);
    }

    [HttpGet("{tenantId:guid}/summary")]
    [RequireTenantManagement]
    public async Task<ActionResult<AdminTenantSummaryDto>> GetSummary(Guid tenantId, CancellationToken ct)
    {
        var tenant = await db.Tenants.AsNoTracking().SingleOrDefaultAsync(t => t.Id == tenantId, ct);
        if (tenant is null) return NotFound();

        var teamCount = await db.Teams.AsNoTracking().IgnoreQueryFilters().CountAsync(t => t.TenantId == tenantId, ct);
        var memberCount = await db.TenantMemberships.AsNoTracking().CountAsync(m => m.TenantId == tenantId, ct);
        var adminCount = await db.TenantMemberships.AsNoTracking().CountAsync(m => m.TenantId == tenantId && m.IsTenantAdmin, ct);
        var workspaceCount = await db.Projects.AsNoTracking().IgnoreQueryFilters().CountAsync(p => p.TenantId == tenantId, ct);

        return Ok(new AdminTenantSummaryDto(
            tenant.Id,
            tenant.Name,
            tenant.IsActive,
            teamCount,
            memberCount,
            workspaceCount,
            adminCount));
    }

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

    [RequireTenantManagement]
    [HttpGet("{tenantId:guid}/export")]
    [HttpGet("~/api/admin/tenants/{tenantId:guid}/export")]
    [Produces("application/json")]
    public async Task<IActionResult> Export(Guid tenantId, [FromServices] TenantExportService exporter, CancellationToken ct)
    {
        var result = await exporter.ExportAsync(tenantId, ct);
        if (result is null)
        {
            return NotFound(new { message = "Mandant nicht gefunden." });
        }

        return File(result.JsonBytes, "application/json; charset=utf-8", result.FileName);
    }

    [RequireTenantManagement]
    [HttpGet("{tenantId:guid}/export/archimate")]
    [HttpGet("~/api/admin/tenants/{tenantId:guid}/export/archimate")]
    public async Task<IActionResult> ExportArchiMate(
        Guid tenantId,
        [FromServices] ArchiMateExchangeExportService archiMateExporter,
        CancellationToken ct)
    {
        var outcome = await archiMateExporter.ExportTenantAsync(tenantId, ct);
        if (!outcome.Found)
        {
            return NotFound(new { message = "Mandant nicht gefunden." });
        }

        if (!outcome.HasContent || outcome.Result is null)
        {
            return BadRequest(new { message = outcome.ErrorMessage ?? "Dieser Mandant enthält keine ArchiMate-Elemente für den XML-Export." });
        }

        var res = outcome.Result;
        Response.Headers["X-Export-Skipped-Elements"] = res.SkippedElements.ToString(System.Globalization.CultureInfo.InvariantCulture);
        Response.Headers["X-Export-Skipped-Relationships"] = res.SkippedRelationships.ToString(System.Globalization.CultureInfo.InvariantCulture);
        Response.Headers["X-Export-Skipped-Views"] = res.SkippedViews.ToString(System.Globalization.CultureInfo.InvariantCulture);
        return File(res.XmlBytes, "application/xml; charset=utf-8", res.FileName);
    }

    [RequireTenantManagement]
    [HttpPost("{tenantId:guid}/import/archimate")]
    [HttpPost("~/api/admin/tenants/{tenantId:guid}/import/archimate")]
    [Consumes("application/xml", "text/xml")]
    [RequestSizeLimit(50 * 1024 * 1024)]
    public async Task<IActionResult> ImportArchiMate(
        Guid tenantId,
        [FromServices] ArchiMateExchangeImportService archiMateImporter,
        [FromQuery] Guid teamId,
        [FromQuery] string? workspaceMode,
        [FromQuery] bool strict = false,
        [FromQuery] bool dryRun = false,
        CancellationToken ct = default)
    {
        var actorUserId = Guid.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);
        using var reader = new StreamReader(Request.Body, Encoding.UTF8);
        var rawXml = await reader.ReadToEndAsync(ct);

        var outcome = await archiMateImporter.ImportToTenantAsync(
            tenantId,
            teamId,
            rawXml,
            workspaceMode,
            strict,
            dryRun,
            actorUserId,
            ct);

        if (outcome.StatusCode == StatusCodes.Status200OK && outcome.Result is not null)
        {
            return Ok(outcome.Result);
        }

        return StatusCode(outcome.StatusCode, outcome.Error);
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
                  select new { u.Id, u.DisplayName, u.Email, m.IsTenantAdmin, u.IsActive }).ToListAsync(ct));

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
