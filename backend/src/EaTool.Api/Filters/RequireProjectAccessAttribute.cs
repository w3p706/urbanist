using System.Security.Claims;
using EaTool.Api.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;

namespace EaTool.Api.Filters;

public enum ProjectAccessLevel
{
    Read,
    Comment,
    Edit
}

[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method, AllowMultiple = false, Inherited = true)]
public sealed class RequireProjectAccessAttribute : Attribute, IFilterFactory
{
    public ProjectAccessLevel RequiredLevel { get; }
    public bool IsReusable => false;

    public RequireProjectAccessAttribute(ProjectAccessLevel requiredLevel)
    {
        RequiredLevel = requiredLevel;
    }

    public IFilterMetadata CreateInstance(IServiceProvider serviceProvider)
    {
        var accessService = serviceProvider.GetRequiredService<ProjectAccessService>();
        return new ProjectAccessActionFilter(accessService, RequiredLevel);
    }
}

internal sealed class ProjectAccessActionFilter : IAsyncActionFilter
{
    private readonly ProjectAccessService _accessService;
    private readonly ProjectAccessLevel _requiredLevel;

    public ProjectAccessActionFilter(ProjectAccessService accessService, ProjectAccessLevel requiredLevel)
    {
        _accessService = accessService;
        _requiredLevel = requiredLevel;
    }

    public async Task OnActionExecutionAsync(ActionExecutingContext context, ActionExecutionDelegate next)
    {
        var userIdStr = context.HttpContext.User.FindFirstValue(ClaimTypes.NameIdentifier)
            ?? context.HttpContext.User.FindFirstValue("sub");

        if (!Guid.TryParse(userIdStr, out var userId))
        {
            context.Result = new UnauthorizedResult();
            return;
        }

        Guid projectId = Guid.Empty;
        if (context.ActionArguments.TryGetValue("projectId", out var argVal) && argVal is Guid parsedArg)
        {
            projectId = parsedArg;
        }
        else if (context.RouteData.Values.TryGetValue("projectId", out var routeVal) &&
                 routeVal is string routeStr &&
                 Guid.TryParse(routeStr, out var parsedRoute))
        {
            projectId = parsedRoute;
        }

        if (projectId == Guid.Empty)
        {
            context.Result = new NotFoundObjectResult(new { message = "Project not found." });
            return;
        }

        var access = await _accessService.GetProjectAccessAsync(userId, projectId, context.HttpContext.RequestAborted);
        if (!access.HasAccess)
        {
            // Return 404 (never 403) for projects in other teams to prevent cross-tenant UUID probing.
            context.Result = new NotFoundObjectResult(new { message = "Project not found." });
            return;
        }

        var allowed = _requiredLevel switch
        {
            ProjectAccessLevel.Read => access.CanRead,
            ProjectAccessLevel.Comment => access.CanComment,
            ProjectAccessLevel.Edit => access.CanEdit,
            _ => false
        };

        if (!allowed)
        {
            context.Result = new ObjectResult(new
            {
                message = $"Insufficient permissions. Role '{access.Role}' cannot perform this operation."
            })
            {
                StatusCode = StatusCodes.Status403Forbidden
            };
            return;
        }

        context.HttpContext.Items[nameof(ProjectAccessResult)] = access;
        await next();
    }
}
