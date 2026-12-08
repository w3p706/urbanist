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
    private readonly InformationFlowService _informationFlowService;

    public AnalysisController(
        ModelAnalysisService analysisService,
        InformationFlowService informationFlowService)
    {
        _analysisService = analysisService;
        _informationFlowService = informationFlowService;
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

    [HttpGet("information-flow")]
    [RequireProjectAccess(ProjectAccessLevel.Read)]
    public async Task<ActionResult<InformationFlowResponseDto>> GetInformationFlow(
        Guid projectId,
        [FromQuery] bool includeFlow = true,
        [FromQuery] bool includeInterfacesAndServices = true,
        [FromQuery] bool includeCrudDerived = true,
        [FromQuery] bool includeCollaborations = true,
        [FromQuery] bool onlyActiveLifecycle = false,
        [FromQuery] bool includeLinkedWorkspaces = false,
        [FromQuery] int minHubPartners = 4,
        [FromQuery] decimal minHubBetweenness = 0.15m,
        [FromQuery] Guid? focusElementId = null,
        [FromQuery] int hops = 1,
        CancellationToken ct = default)
    {
        var access = HttpContext.Items[nameof(Services.ProjectAccessResult)] as Services.ProjectAccessResult;
        var options = new InformationFlowOptions(
            IncludeFlow: includeFlow,
            IncludeInterfacesAndServices: includeInterfacesAndServices,
            IncludeCrudDerived: includeCrudDerived,
            IncludeCollaborations: includeCollaborations,
            OnlyActiveLifecycle: onlyActiveLifecycle,
            IncludeLinkedWorkspaces: includeLinkedWorkspaces,
            MinHubPartners: minHubPartners,
            MinHubBetweenness: minHubBetweenness,
            FocusElementId: focusElementId,
            Hops: hops);

        var result = await _informationFlowService.AnalyzeAsync(
            projectId,
            options,
            includeLinkedWorkspaces ? access?.UserId : null,
            ct);

        if (!result.IsSuccess)
        {
            return StatusCode(result.StatusCode, new { message = result.ErrorMessage });
        }

        return Ok(result.Value);
    }

    [HttpPost("information-flow/save-view")]
    [RequireProjectAccess(ProjectAccessLevel.Edit)]
    public async Task<ActionResult<SaveInformationFlowViewResponseDto>> SaveInformationFlowView(
        Guid projectId,
        [FromBody] SaveInformationFlowViewRequest request,
        CancellationToken ct = default)
    {
        var access = HttpContext.Items[nameof(Services.ProjectAccessResult)] as Services.ProjectAccessResult ?? Services.ProjectAccessResult.Denied;
        var result = await _informationFlowService.SaveAsDiagramViewAsync(projectId, request, access, ct);

        if (!result.IsSuccess)
        {
            return StatusCode(result.StatusCode, new { message = result.ErrorMessage });
        }

        return StatusCode(StatusCodes.Status201Created, result.Value);
    }
}
