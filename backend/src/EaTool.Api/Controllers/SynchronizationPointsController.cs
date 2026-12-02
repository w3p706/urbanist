using EaTool.Api.Contracts;
using EaTool.Api.Filters;
using EaTool.Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace EaTool.Api.Controllers;

[ApiController]
[Authorize]
[Route("api/projects/{projectId:guid}")]
public sealed class SynchronizationPointsController : ControllerBase
{
    private readonly SynchronizationPointService _service;

    public SynchronizationPointsController(SynchronizationPointService service)
    {
        _service = service;
    }

    private ProjectAccessResult Access =>
        HttpContext.Items[nameof(ProjectAccessResult)] as ProjectAccessResult ?? ProjectAccessResult.Denied;

    [HttpGet("synchronization-points")]
    [RequireProjectAccess(ProjectAccessLevel.Read)]
    public async Task<ActionResult<IReadOnlyList<SynchronizationPointDto>>> List(Guid projectId, CancellationToken ct) =>
        Ok(await _service.GetForProjectAsync(projectId, ct));

    [HttpGet("elements/{elementId:guid}/synchronization-point")]
    [RequireProjectAccess(ProjectAccessLevel.Read)]
    public async Task<ActionResult<SynchronizationPointDto>> Get(Guid projectId, Guid elementId, CancellationToken ct)
    {
        var dto = await _service.GetForElementAsync(projectId, elementId, ct);
        return dto is null
            ? NotFound(new { message = "Für dieses Element ist kein Synchronisationspunkt erfasst." })
            : Ok(dto);
    }

    [HttpPut("elements/{elementId:guid}/synchronization-point")]
    [RequireProjectAccess(ProjectAccessLevel.Edit)]
    public async Task<IActionResult> Upsert(
        Guid projectId,
        Guid elementId,
        [FromBody] UpsertSynchronizationPointRequest request,
        CancellationToken ct) =>
        ToResult(await _service.UpsertAsync(projectId, elementId, request, Access, ct), createdAsOk: true);

    [HttpDelete("elements/{elementId:guid}/synchronization-point")]
    [RequireProjectAccess(ProjectAccessLevel.Edit)]
    public async Task<IActionResult> Delete(Guid projectId, Guid elementId, CancellationToken ct) =>
        ToResult(await _service.DeleteAsync(projectId, elementId, Access, ct));

    [HttpPost("elements/{elementId:guid}/synchronization-point/criteria")]
    [RequireProjectAccess(ProjectAccessLevel.Edit)]
    public async Task<IActionResult> AddCriterion(
        Guid projectId,
        Guid elementId,
        [FromBody] CreateSynchronizationPointCriterionRequest request,
        CancellationToken ct) =>
        ToResult(await _service.AddCriterionAsync(projectId, elementId, request, Access, ct));

    [HttpPatch("elements/{elementId:guid}/synchronization-point/criteria/{criterionId:guid}")]
    [RequireProjectAccess(ProjectAccessLevel.Edit)]
    public async Task<IActionResult> PatchCriterion(
        Guid projectId,
        Guid elementId,
        Guid criterionId,
        [FromBody] PatchSynchronizationPointCriterionRequest request,
        CancellationToken ct) =>
        ToResult(await _service.PatchCriterionAsync(projectId, elementId, criterionId, request, Access, ct));

    [HttpPut("elements/{elementId:guid}/synchronization-point/criteria/{criterionId:guid}/confirmation")]
    [RequireProjectAccess(ProjectAccessLevel.Edit)]
    public async Task<IActionResult> ConfirmCriterion(
        Guid projectId,
        Guid elementId,
        Guid criterionId,
        [FromBody] ConfirmSynchronizationPointCriterionRequest request,
        CancellationToken ct) =>
        ToResult(await _service.ConfirmCriterionAsync(projectId, elementId, criterionId, request, Access, ct));

    [HttpDelete("elements/{elementId:guid}/synchronization-point/criteria/{criterionId:guid}")]
    [RequireProjectAccess(ProjectAccessLevel.Edit)]
    public async Task<IActionResult> DeleteCriterion(Guid projectId, Guid elementId, Guid criterionId, CancellationToken ct) =>
        ToResult(await _service.DeleteCriterionAsync(projectId, elementId, criterionId, Access, ct));

    private IActionResult ToResult(SyncPointResult result, bool createdAsOk = false) => result.Outcome switch
    {
        SyncPointOutcome.Ok => Ok(result.Value),
        SyncPointOutcome.Created when createdAsOk => Ok(result.Value),
        SyncPointOutcome.Created => StatusCode(StatusCodes.Status201Created, result.Value),
        SyncPointOutcome.NoContent => NoContent(),
        SyncPointOutcome.BadRequest => BadRequest(new { message = result.Error }),
        SyncPointOutcome.Forbidden => StatusCode(StatusCodes.Status403Forbidden, new { message = result.Error }),
        SyncPointOutcome.NotFound => NotFound(new { message = result.Error }),
        SyncPointOutcome.Conflict => Conflict(new { message = result.Error }),
        _ => StatusCode(StatusCodes.Status500InternalServerError)
    };
}
