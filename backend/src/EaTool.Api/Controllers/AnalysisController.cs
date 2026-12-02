using EaTool.Api.Contracts;
using EaTool.Api.Filters;
using EaTool.Api.Services.Analysis;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace EaTool.Api.Controllers;

[ApiController]
[Authorize]
[Route("api/projects/{projectId:guid}/analysis")]
public sealed class AnalysisController : ControllerBase
{
    private readonly ModelAnalysisService _analysisService;

    public AnalysisController(ModelAnalysisService analysisService)
    {
        _analysisService = analysisService;
    }

    [HttpGet("impact")]
    [RequireProjectAccess(ProjectAccessLevel.Read)]
    public async Task<ActionResult<ImpactAnalysisResponseDto>> GetImpact(
        Guid projectId,
        [FromQuery] string elementId,
        [FromQuery] string? direction = ImpactAnalysisDirections.Downstream,
        [FromQuery] string? targetElementId = null,
        [FromQuery] int maxDepth = 10,
        [FromQuery] bool includeInfluence = false,
        [FromQuery] bool includeAssociations = false,
        [FromQuery] bool onlyActiveLifecycle = false,
        [FromQuery] bool includeLinkedWorkspaces = false,
        CancellationToken ct = default)
    {
        var result = await _analysisService.AnalyzeImpactAsync(
            projectId,
            elementId,
            direction,
            targetElementId,
            maxDepth,
            includeInfluence,
            includeAssociations,
            onlyActiveLifecycle,
            ct,
            includeLinkedWorkspaces ? ((Services.ProjectAccessResult)HttpContext.Items[nameof(Services.ProjectAccessResult)]!).UserId : null);

        if (!result.IsSuccess)
        {
            return StatusCode(result.StatusCode, new { message = result.ErrorMessage });
        }

        return Ok(result.Value);
    }

    [HttpGet("consistency")]
    [RequireProjectAccess(ProjectAccessLevel.Read)]
    public async Task<ActionResult<ConsistencyCheckResponseDto>> GetConsistency(
        Guid projectId,
        [FromQuery] Guid? packageId = null,
        [FromQuery] Guid? viewId = null,
        CancellationToken ct = default)
    {
        var result = await _analysisService.CheckConsistencyAsync(projectId, packageId, viewId, ct);
        if (!result.IsSuccess)
        {
            return StatusCode(result.StatusCode, new { message = result.ErrorMessage });
        }

        return Ok(result.Value);
    }
}
