using System.Security.Claims;
using EaTool.Api.Data;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.EntityFrameworkCore;

namespace EaTool.Api.Filters;

[AttributeUsage(AttributeTargets.Method)]
public sealed class RequireTenantManagementAttribute : Attribute, IAsyncAuthorizationFilter
{
    public async Task OnAuthorizationAsync(AuthorizationFilterContext context)
    {
        var http = context.HttpContext;
        var platformAdmin = http.User.HasClaim("isSuperAdmin", "true");
        if (!Guid.TryParse(context.RouteData.Values["tenantId"]?.ToString(), out var tenantId))
        {
            if (!platformAdmin) context.Result = new ForbidResult();
            return;
        }

        var db = http.RequestServices.GetRequiredService<EaToolDbContext>();
        if (!Guid.TryParse(http.User.FindFirstValue(ClaimTypes.NameIdentifier), out var userId))
        {
            context.Result = new UnauthorizedResult();
            return;
        }
        var membership = await db.TenantMemberships.FindAsync([tenantId, userId], http.RequestAborted);
        if (!platformAdmin && membership == null) context.Result = new NotFoundResult();
        else if (!platformAdmin && !membership!.IsTenantAdmin) context.Result = new ForbidResult();
        else if (!await db.Tenants.AnyAsync(t => t.Id == tenantId && (platformAdmin || t.IsActive), http.RequestAborted)) context.Result = new NotFoundResult();
        else db.ActiveTenantId = tenantId;
    }
}
