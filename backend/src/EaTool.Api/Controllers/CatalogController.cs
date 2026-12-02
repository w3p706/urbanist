using static EaTool.Api.Services.WorkspaceCatalogService;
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

[Authorize]
[ApiController]
[CatalogConflict]
public sealed class CatalogController(EaToolDbContext db, WorkspaceCatalogService catalog) : ControllerBase
{
    private Guid UserId => Guid.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);
    private ProjectAccessResult Access => (ProjectAccessResult)HttpContext.Items[nameof(ProjectAccessResult)]!;

    private async Task<bool> CanReadCatalog(Guid tenantId, CancellationToken ct)
    {
        if (Request.Headers.TryGetValue("X-Tenant-Id", out var header) &&
            (!Guid.TryParse(header, out var selected) || selected != tenantId)) return false;
        return await db.ActiveTenantMemberships.AnyAsync(m => m.TenantId == tenantId && m.UserId == UserId, ct);
    }

    private IActionResult Respond(CatalogResult result) =>
        result.Value == null ? StatusCode(result.Status) : StatusCode(result.Status, result.Value);

    [HttpGet("api/projects/{projectId:guid}/catalog")]
    [RequireProjectAccess(ProjectAccessLevel.Read)]
    public async Task<IActionResult> WorkspaceCatalog(Guid projectId, CancellationToken ct) =>
        Respond(await catalog.WorkspaceCatalog(projectId, ct));

    [HttpGet("api/tenants/{tenantId:guid}/catalog")]
    public async Task<IActionResult> List(Guid tenantId, CancellationToken ct)
    {
        if (!await CanReadCatalog(tenantId, ct)) return NotFound();
        return Respond(await catalog.List(tenantId, ct));
    }

    [HttpGet("api/tenants/{tenantId:guid}/catalog/{entryId:guid}")]
    public async Task<IActionResult> Get(Guid tenantId, Guid entryId, CancellationToken ct)
    {
        if (!await CanReadCatalog(tenantId, ct)) return NotFound();
        return Respond(await catalog.Get(tenantId, entryId, ct));
    }

    [HttpGet("api/projects/{projectId:guid}/catalog-references/{referenceId:guid}/usage")]
    [RequireProjectAccess(ProjectAccessLevel.Read)]
    public async Task<IActionResult> ReferenceUsage(Guid projectId, Guid referenceId, CancellationToken ct) =>
        Respond(await catalog.ReferenceUsage(projectId, referenceId, UserId, ct));

    [RequireProjectAccess(ProjectAccessLevel.Edit)]
    [HttpGet("api/projects/{projectId:guid}/elements/{elementId:guid}/publication")]
    public async Task<IActionResult> Source(Guid projectId, Guid elementId, CancellationToken ct) =>
        Respond(await catalog.Source(projectId, elementId, Access, UserId, ct));

    [RequireProjectAccess(ProjectAccessLevel.Edit)]
    [HttpPost("api/projects/{projectId:guid}/elements/{elementId:guid}/publications")]
    public async Task<IActionResult> Publish(Guid projectId, Guid elementId, Publication request, CancellationToken ct) =>
        Respond(await catalog.Publish(projectId, elementId, request, Access, UserId, ct));

    [RequireProjectAccess(ProjectAccessLevel.Edit)]
    [HttpPost("api/projects/{projectId:guid}/catalog-references")]
    public async Task<IActionResult> Adopt(Guid projectId, Adoption request, CancellationToken ct) =>
        Respond(await catalog.Adopt(projectId, request, Access, UserId, ct));

    [RequireProjectAccess(ProjectAccessLevel.Edit)]
    [HttpPost("api/projects/{projectId:guid}/elements/{elementId:guid}/publication/deprecate")]
    [HttpDelete("api/projects/{projectId:guid}/elements/{elementId:guid}/publication")]
    public async Task<IActionResult> Retire(Guid projectId, Guid elementId, CancellationToken ct) =>
        Respond(await catalog.Retire(projectId, elementId, Access, HttpMethods.IsDelete(Request.Method), ct));

    [RequireProjectAccess(ProjectAccessLevel.Edit)]
    [HttpDelete("api/projects/{projectId:guid}/catalog-references/{referenceId:guid}")]
    public async Task<IActionResult> Release(Guid projectId, Guid referenceId, CancellationToken ct) =>
        Respond(await catalog.Release(projectId, referenceId, Access, ct));
}
