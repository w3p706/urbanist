using System.Security.Claims;
using EaTool.Api.Contracts;
using EaTool.Api.Data;
using EaTool.Api.Domain;
using EaTool.Api.Filters;
using EaTool.Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace EaTool.Api.Controllers;

[ApiController]
[Authorize]
public sealed class ViewpointsController(
    EaToolDbContext db, ViewpointService viewpoints, CollaborationNotifier notifier) : ControllerBase
{
    private Guid UserId => Guid.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);

    [HttpGet("api/projects/{projectId:guid}/viewpoints")]
    [RequireProjectAccess(ProjectAccessLevel.Read)]
    public async Task<ActionResult<IReadOnlyList<ViewpointDto>>> ListForWorkspace(Guid projectId, CancellationToken ct) =>
        Ok(await viewpoints.ListAsync(await viewpoints.GetTenantIdAsync(projectId, ct), false, ct));

    [HttpGet("api/tenants/{tenantId:guid}/viewpoints")]
    public async Task<ActionResult<IReadOnlyList<ViewpointDto>>> ListForTenant(Guid tenantId, CancellationToken ct)
    {
        if (!User.HasClaim("isSuperAdmin", "true") &&
            !await db.ActiveTenantMemberships.AnyAsync(m => m.TenantId == tenantId && m.UserId == UserId, ct))
            return NotFound();
        if (!await db.Tenants.AnyAsync(t => t.Id == tenantId, ct)) return NotFound();

        return Ok(await viewpoints.ListAsync(tenantId, true, ct));
    }

    [HttpPost("api/tenants/{tenantId:guid}/viewpoints")]
    [RequireTenantManagement]
    public async Task<ActionResult<ViewpointDto>> Create(Guid tenantId, SaveViewpointRequest request, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await viewpoints.LockTenantAsync(tenantId, ct);
        var definition = new Viewpoint { Id = Guid.NewGuid(), TenantId = tenantId };
        var error = await ApplyAsync(definition, request with
        {
            RelationshipTypes = request.RelationshipTypes ?? ArchiMateExampleViewpoints.ArchiMateRelationshipTypes,
        }, ct);
        if (error is not null) return BadRequest(new { message = error });

        db.Viewpoints.Add(definition);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        await NotifyAsync(tenantId, ct);
        return StatusCode(StatusCodes.Status201Created, ViewpointService.ToDto(definition));
    }

    [HttpPatch("api/tenants/{tenantId:guid}/viewpoints/{viewpointId:guid}")]
    [RequireTenantManagement]
    public async Task<ActionResult<ViewpointDto>> Update(Guid tenantId, Guid viewpointId, SaveViewpointRequest request, CancellationToken ct)
    {
        if (ArchiMateExampleViewpoints.ById.ContainsKey(viewpointId))
            return BadRequest(new { message = "Beispiel-Viewpoints lassen sich nicht ändern." });

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await viewpoints.LockTenantAsync(tenantId, ct);
        var definition = await FindAsync(tenantId, viewpointId, ct);
        if (definition is null) return NotFound();

        var error = await ApplyAsync(definition, request, ct);
        if (error is not null) return BadRequest(new { message = error });

        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        await NotifyAsync(tenantId, ct);
        return Ok(ViewpointService.ToDto(definition));
    }

    [HttpDelete("api/tenants/{tenantId:guid}/viewpoints/{viewpointId:guid}")]
    [RequireTenantManagement]
    public async Task<IActionResult> Delete(Guid tenantId, Guid viewpointId, CancellationToken ct)
    {
        if (ArchiMateExampleViewpoints.ById.ContainsKey(viewpointId))
            return BadRequest(new { message = "Beispiel-Viewpoints lassen sich nicht löschen." });

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await viewpoints.LockTenantAsync(tenantId, ct);
        var definition = await FindAsync(tenantId, viewpointId, ct);
        if (definition is null) return NotFound();

        var affectedViews = await db.DiagramViews
            .Where(v => v.ViewpointId == viewpointId && v.Project!.TenantId == tenantId)
            .Include(v => v.Nodes).Include(v => v.Edges).Include(v => v.OwnerUser)
            .AsSplitQuery().ToListAsync(ct);
        foreach (var view in affectedViews)
        {
            view.ViewpointId = null;
            view.UpdatedAt = DateTime.UtcNow;
            view.UpdatedByUserId = UserId;
        }

        db.Viewpoints.Remove(definition);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        var updatedBy = await db.Users.Where(u => u.Id == UserId).Select(u => u.DisplayName).SingleAsync(ct);
        foreach (var view in affectedViews)
            await notifier.ViewUpdatedAsync(view.ProjectId, view.ToDto() with { UpdatedByDisplayName = updatedBy }, ct);

        await NotifyAsync(tenantId, ct);
        return NoContent();
    }

    private Task<Viewpoint?> FindAsync(Guid tenantId, Guid viewpointId, CancellationToken ct) =>
        db.Viewpoints.SingleOrDefaultAsync(v => v.TenantId == tenantId && v.Id == viewpointId, ct);

    private Task NotifyAsync(Guid tenantId, CancellationToken ct) => viewpoints.NotifyChangedAsync(tenantId, notifier, ct);

    private async Task<string?> ApplyAsync(Viewpoint definition, SaveViewpointRequest request, CancellationToken ct)
    {
        var name = request.Name?.Trim() ?? definition.Name;
        if (name.Length == 0) return "Gib dem Viewpoint einen Namen.";
        if (name.Length > 200) return "Der Name darf höchstens 200 Zeichen lang sein.";
        if (ArchiMateExampleViewpoints.FindByName(name) is not null)
            return "Wähle einen Namen, der von keinem Beispiel-Viewpoint verwendet wird.";

        var normalizedName = name.ToUpperInvariant();
        if (await db.Viewpoints.AnyAsync(v => v.TenantId == definition.TenantId &&
                v.Id != definition.Id && v.NormalizedName == normalizedName, ct))
            return "Es gibt bereits einen Viewpoint mit diesem Namen.";

        var existing = ViewpointService.ToExport(definition);
        var proposed = new ImportViewpoint
        {
            Name = name,
            Stakeholders = request.Stakeholders?.Trim() ?? existing.Stakeholders,
            Concerns = request.Concerns?.Trim() ?? existing.Concerns,
            Description = request.Description?.Trim() ?? existing.Description,
            ElementTypes = request.ElementTypes?.Distinct().ToList() ?? existing.ElementTypes,
            RelationshipTypes = request.RelationshipTypes?.Distinct().ToList() ?? existing.RelationshipTypes,
            Purposes = request.Purposes?.Distinct().ToList() ?? existing.Purposes,
            Contents = request.Contents?.Distinct().ToList() ?? existing.Contents,
        };
        var error = ViewpointService.ValidateDefinition(proposed);
        if (error is not null) return error;

        ViewpointService.ApplyDefinition(definition, proposed, UserId);
        return null;
    }
}
