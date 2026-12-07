using System.Security.Claims;
using EaTool.Api.Contracts;
using EaTool.Api.Data;
using EaTool.Api.Filters;
using EaTool.Api.Services;
using EaTool.Api.Services.Portfolio;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace EaTool.Api.Controllers;

[ApiController]
[Authorize]
[Route("api/projects/{projectId:guid}/portfolio")]
public sealed class PortfolioController : ControllerBase
{
    private readonly EaToolDbContext _db;
    private readonly PortfolioService _portfolioService;

    public PortfolioController(EaToolDbContext db, PortfolioService portfolioService)
    {
        _db = db;
        _portfolioService = portfolioService;
    }

    [HttpGet]
    [RequireProjectAccess(ProjectAccessLevel.Read)]
    public async Task<ActionResult<PortfolioOverviewDto>> GetOverview(Guid projectId, CancellationToken ct)
    {
        var access = HttpContext.Items[nameof(ProjectAccessResult)] as ProjectAccessResult ?? ProjectAccessResult.Denied;
        var overview = await _portfolioService.GetOverviewAsync(projectId, access, ct);
        return Ok(overview);
    }

    [HttpPut("config")]
    [RequireProjectAccess(ProjectAccessLevel.Edit)]
    public async Task<ActionResult<PortfolioOverviewDto>> UpdateConfig(
        Guid projectId,
        [FromBody] UpdatePortfolioConfigRequest request,
        CancellationToken ct)
    {
        var access = HttpContext.Items[nameof(ProjectAccessResult)] as ProjectAccessResult ?? ProjectAccessResult.Denied;
        var (userId, displayName) = await GetCurrentUserInfoAsync(ct);
        if (userId == Guid.Empty)
        {
            return Unauthorized();
        }

        var result = await _portfolioService.UpdateConfigAsync(projectId, userId, displayName, request, access, ct);
        if (!result.IsSuccess)
        {
            return StatusCode(result.StatusCode, new { message = result.ErrorMessage });
        }

        return Ok(result.Value);
    }

    [HttpPut("active-plateau")]
    [RequireProjectAccess(ProjectAccessLevel.Edit)]
    public async Task<ActionResult<PortfolioOverviewDto>> UpdateActivePlateau(
        Guid projectId,
        [FromBody] UpdateActivePlateauRequest request,
        CancellationToken ct)
    {
        var access = HttpContext.Items[nameof(ProjectAccessResult)] as ProjectAccessResult ?? ProjectAccessResult.Denied;
        var (userId, displayName) = await GetCurrentUserInfoAsync(ct);
        if (userId == Guid.Empty)
        {
            return Unauthorized();
        }

        var result = await _portfolioService.UpdateActivePlateauAsync(projectId, userId, displayName, request, access, ct);
        if (!result.IsSuccess)
        {
            return StatusCode(result.StatusCode, new { message = result.ErrorMessage });
        }

        return Ok(result.Value);
    }

    [HttpPut("elements/{elementId:guid}/assessment")]
    [RequireProjectAccess(ProjectAccessLevel.Edit)]
    public async Task<ActionResult<ApplicationPortfolioItemDto>> UpdateAssessmentScores(
        Guid projectId,
        Guid elementId,
        [FromBody] UpdateApplicationAssessmentRequest request,
        CancellationToken ct)
    {
        var access = HttpContext.Items[nameof(ProjectAccessResult)] as ProjectAccessResult ?? ProjectAccessResult.Denied;
        var (userId, displayName) = await GetCurrentUserInfoAsync(ct);
        if (userId == Guid.Empty)
        {
            return Unauthorized();
        }

        var result = await _portfolioService.UpdateAssessmentScoresAsync(
            projectId,
            elementId,
            userId,
            displayName,
            request,
            access,
            ct);

        if (!result.IsSuccess)
        {
            return StatusCode(result.StatusCode, new { message = result.ErrorMessage });
        }

        return Ok(result.Value);
    }

    [HttpPut("elements/{elementId:guid}/recommendation")]
    [RequireProjectAccess(ProjectAccessLevel.Edit)]
    public async Task<ActionResult<ApplicationPortfolioItemDto>> UpdateManualRecommendation(
        Guid projectId,
        Guid elementId,
        [FromBody] UpdateManualRecommendationRequest request,
        CancellationToken ct)
    {
        var access = HttpContext.Items[nameof(ProjectAccessResult)] as ProjectAccessResult ?? ProjectAccessResult.Denied;
        var (userId, displayName) = await GetCurrentUserInfoAsync(ct);
        if (userId == Guid.Empty)
        {
            return Unauthorized();
        }

        var result = await _portfolioService.UpdateManualRecommendationAsync(
            projectId,
            elementId,
            userId,
            displayName,
            request,
            access,
            ct);

        if (!result.IsSuccess)
        {
            return StatusCode(result.StatusCode, new { message = result.ErrorMessage });
        }

        return Ok(result.Value);
    }

    [HttpPatch("elements/{elementId:guid}/metadata")]
    [RequireProjectAccess(ProjectAccessLevel.Edit)]
    public async Task<ActionResult<ApplicationPortfolioItemDto>> PatchMetadata(
        Guid projectId,
        Guid elementId,
        [FromBody] PatchPortfolioMetadataRequest request,
        CancellationToken ct)
    {
        var access = HttpContext.Items[nameof(ProjectAccessResult)] as ProjectAccessResult ?? ProjectAccessResult.Denied;
        var (userId, displayName) = await GetCurrentUserInfoAsync(ct);
        if (userId == Guid.Empty)
        {
            return Unauthorized();
        }

        var result = await _portfolioService.PatchMetadataAsync(
            projectId,
            elementId,
            userId,
            displayName,
            request,
            access,
            ct);

        if (!result.IsSuccess)
        {
            return StatusCode(result.StatusCode, new { message = result.ErrorMessage });
        }

        return Ok(result.Value);
    }

    [HttpPut("elements/{elementId:guid}/plateaus/{plateauElementId:guid}")]
    [RequireProjectAccess(ProjectAccessLevel.Edit)]
    public async Task<ActionResult<ApplicationPortfolioItemDto>> SetApplicationPlateauStatus(
        Guid projectId,
        Guid elementId,
        Guid plateauElementId,
        [FromBody] SetApplicationPlateauStatusRequest request,
        CancellationToken ct)
    {
        var access = HttpContext.Items[nameof(ProjectAccessResult)] as ProjectAccessResult ?? ProjectAccessResult.Denied;
        var (userId, displayName) = await GetCurrentUserInfoAsync(ct);
        if (userId == Guid.Empty)
        {
            return Unauthorized();
        }

        var result = await _portfolioService.SetApplicationPlateauStatusAsync(
            projectId,
            elementId,
            plateauElementId,
            userId,
            displayName,
            request,
            access,
            ct);

        if (!result.IsSuccess)
        {
            return StatusCode(result.StatusCode, new { message = result.ErrorMessage });
        }

        return Ok(result.Value);
    }

    [HttpPost("elements/{elementId:guid}/exceptions")]
    [RequireProjectAccess(ProjectAccessLevel.Edit)]
    public async Task<ActionResult<ApplicationPortfolioItemDto>> CreateApplicationException(
        Guid projectId,
        Guid elementId,
        [FromBody] CreateApplicationExceptionRequest request,
        CancellationToken ct)
    {
        var access = HttpContext.Items[nameof(ProjectAccessResult)] as ProjectAccessResult ?? ProjectAccessResult.Denied;
        var (userId, displayName) = await GetCurrentUserInfoAsync(ct);
        if (userId == Guid.Empty)
        {
            return Unauthorized();
        }

        var result = await _portfolioService.CreateApplicationExceptionAsync(
            projectId,
            elementId,
            userId,
            displayName,
            request,
            access,
            ct);

        if (!result.IsSuccess)
        {
            return StatusCode(result.StatusCode, new { message = result.ErrorMessage });
        }

        return StatusCode(StatusCodes.Status201Created, result.Value);
    }

    [HttpPatch("elements/{elementId:guid}/exceptions/{exceptionId:guid}")]
    [RequireProjectAccess(ProjectAccessLevel.Edit)]
    public async Task<ActionResult<ApplicationPortfolioItemDto>> PatchApplicationException(
        Guid projectId,
        Guid elementId,
        Guid exceptionId,
        [FromBody] PatchApplicationExceptionRequest request,
        CancellationToken ct)
    {
        var access = HttpContext.Items[nameof(ProjectAccessResult)] as ProjectAccessResult ?? ProjectAccessResult.Denied;
        var (userId, displayName) = await GetCurrentUserInfoAsync(ct);
        if (userId == Guid.Empty)
        {
            return Unauthorized();
        }

        var result = await _portfolioService.PatchApplicationExceptionAsync(
            projectId,
            elementId,
            exceptionId,
            userId,
            displayName,
            request,
            access,
            ct);

        if (!result.IsSuccess)
        {
            return StatusCode(result.StatusCode, new { message = result.ErrorMessage });
        }

        return Ok(result.Value);
    }

    [HttpPost("elements/{elementId:guid}/exceptions/{exceptionId:guid}/close")]
    [RequireProjectAccess(ProjectAccessLevel.Edit)]
    public async Task<ActionResult<ApplicationPortfolioItemDto>> CloseApplicationException(
        Guid projectId,
        Guid elementId,
        Guid exceptionId,
        [FromBody] CloseApplicationExceptionRequest? request,
        CancellationToken ct)
    {
        var access = HttpContext.Items[nameof(ProjectAccessResult)] as ProjectAccessResult ?? ProjectAccessResult.Denied;
        var (userId, displayName) = await GetCurrentUserInfoAsync(ct);
        if (userId == Guid.Empty)
        {
            return Unauthorized();
        }

        var result = await _portfolioService.CloseApplicationExceptionAsync(
            projectId,
            elementId,
            exceptionId,
            userId,
            displayName,
            request ?? new CloseApplicationExceptionRequest(),
            access,
            ct);

        if (!result.IsSuccess)
        {
            return StatusCode(result.StatusCode, new { message = result.ErrorMessage });
        }

        return Ok(result.Value);
    }

    [HttpDelete("elements/{elementId:guid}/exceptions/{exceptionId:guid}")]
    [RequireProjectAccess(ProjectAccessLevel.Edit)]
    public async Task<ActionResult<ApplicationPortfolioItemDto>> DeleteApplicationException(
        Guid projectId,
        Guid elementId,
        Guid exceptionId,
        CancellationToken ct)
    {
        var access = HttpContext.Items[nameof(ProjectAccessResult)] as ProjectAccessResult ?? ProjectAccessResult.Denied;
        var (userId, displayName) = await GetCurrentUserInfoAsync(ct);
        if (userId == Guid.Empty)
        {
            return Unauthorized();
        }

        var result = await _portfolioService.DeleteApplicationExceptionAsync(
            projectId,
            elementId,
            exceptionId,
            userId,
            displayName,
            access,
            ct);

        if (!result.IsSuccess)
        {
            return StatusCode(result.StatusCode, new { message = result.ErrorMessage });
        }

        return Ok(result.Value);
    }

    [HttpPost("elements/{elementId:guid}/successors")]
    [RequireProjectAccess(ProjectAccessLevel.Edit)]
    public async Task<ActionResult<ApplicationPortfolioItemDto>> CreateApplicationSuccession(
        Guid projectId,
        Guid elementId,
        [FromBody] CreateApplicationSuccessionRequest request,
        CancellationToken ct)
    {
        var access = HttpContext.Items[nameof(ProjectAccessResult)] as ProjectAccessResult ?? ProjectAccessResult.Denied;
        var (userId, displayName) = await GetCurrentUserInfoAsync(ct);
        if (userId == Guid.Empty)
        {
            return Unauthorized();
        }

        var result = await _portfolioService.CreateApplicationSuccessionAsync(projectId, elementId, userId, displayName, request, access, ct);

        if (!result.IsSuccess)
        {
            return StatusCode(result.StatusCode, new { message = result.ErrorMessage });
        }

        return StatusCode(StatusCodes.Status201Created, result.Value);
    }

    [HttpPatch("elements/{elementId:guid}/successors/{successionId:guid}")]
    [RequireProjectAccess(ProjectAccessLevel.Edit)]
    public async Task<ActionResult<ApplicationPortfolioItemDto>> PatchApplicationSuccession(
        Guid projectId,
        Guid elementId,
        Guid successionId,
        [FromBody] PatchApplicationSuccessionRequest request,
        CancellationToken ct)
    {
        var access = HttpContext.Items[nameof(ProjectAccessResult)] as ProjectAccessResult ?? ProjectAccessResult.Denied;
        var (userId, displayName) = await GetCurrentUserInfoAsync(ct);
        if (userId == Guid.Empty)
        {
            return Unauthorized();
        }

        var result = await _portfolioService.PatchApplicationSuccessionAsync(projectId, elementId, successionId, userId, displayName, request, access, ct);

        if (!result.IsSuccess)
        {
            return StatusCode(result.StatusCode, new { message = result.ErrorMessage });
        }

        return Ok(result.Value);
    }

    [HttpDelete("elements/{elementId:guid}/successors/{successionId:guid}")]
    [RequireProjectAccess(ProjectAccessLevel.Edit)]
    public async Task<ActionResult<ApplicationPortfolioItemDto>> DeleteApplicationSuccession(
        Guid projectId,
        Guid elementId,
        Guid successionId,
        [FromQuery] string? justification,
        CancellationToken ct)
    {
        var access = HttpContext.Items[nameof(ProjectAccessResult)] as ProjectAccessResult ?? ProjectAccessResult.Denied;
        var (userId, displayName) = await GetCurrentUserInfoAsync(ct);
        if (userId == Guid.Empty)
        {
            return Unauthorized();
        }

        var result = await _portfolioService.DeleteApplicationSuccessionAsync(projectId, elementId, successionId, userId, displayName, justification, access, ct);

        if (!result.IsSuccess)
        {
            return StatusCode(result.StatusCode, new { message = result.ErrorMessage });
        }

        return Ok(result.Value);
    }

    [HttpPatch("technologies/{elementId:guid}")]
    [RequireProjectAccess(ProjectAccessLevel.Edit)]
    public async Task<ActionResult<TechnologyPortfolioItemDto>> PatchTechnologyGovernance(
        Guid projectId,
        Guid elementId,
        [FromBody] PatchTechnologyGovernanceRequest request,
        CancellationToken ct)
    {
        var access = HttpContext.Items[nameof(ProjectAccessResult)] as ProjectAccessResult ?? ProjectAccessResult.Denied;
        var (userId, displayName) = await GetCurrentUserInfoAsync(ct);
        if (userId == Guid.Empty)
        {
            return Unauthorized();
        }

        var result = await _portfolioService.PatchTechnologyGovernanceAsync(
            projectId,
            elementId,
            userId,
            displayName,
            request,
            access,
            ct);

        if (!result.IsSuccess)
        {
            return StatusCode(result.StatusCode, new { message = result.ErrorMessage });
        }

        return Ok(result.Value);
    }

    [HttpGet("data")]
    [RequireProjectAccess(ProjectAccessLevel.Read)]
    public async Task<ActionResult<DataPortfolioDto>> GetDataPortfolio(
        Guid projectId,
        [FromQuery] string? axis,
        [FromServices] DataPortfolioService dataPortfolioService,
        CancellationToken ct)
    {
        if (!string.IsNullOrWhiteSpace(axis) && !DataPortfolioAxes.IsValid(axis))
        {
            return BadRequest(new { message = "Ungültige Achse. Erlaubt: applications, processes." });
        }

        var access = HttpContext.Items[nameof(ProjectAccessResult)] as ProjectAccessResult ?? ProjectAccessResult.Denied;
        return Ok(await dataPortfolioService.GetDataPortfolioAsync(projectId, axis, access, ct));
    }

    [HttpPatch("data/{elementId:guid}")]
    [RequireProjectAccess(ProjectAccessLevel.Edit)]
    public async Task<ActionResult<DataObjectPortfolioItemDto>> PatchDataGovernance(
        Guid projectId,
        Guid elementId,
        [FromBody] PatchDataGovernanceRequest request,
        [FromServices] DataPortfolioService dataPortfolioService,
        CancellationToken ct)
    {
        var access = HttpContext.Items[nameof(ProjectAccessResult)] as ProjectAccessResult ?? ProjectAccessResult.Denied;
        var (userId, displayName) = await GetCurrentUserInfoAsync(ct);
        if (userId == Guid.Empty)
        {
            return Unauthorized();
        }

        var result = await dataPortfolioService.PatchDataGovernanceAsync(
            projectId, elementId, userId, displayName, request, access, ct);

        if (!result.IsSuccess)
        {
            return StatusCode(result.StatusCode, new { message = result.ErrorMessage });
        }

        return Ok(result.Value);
    }

    [HttpPatch("elements/{elementId:guid}/review")]
    [RequireProjectAccess(ProjectAccessLevel.Edit)]
    public async Task<ActionResult<ModelElementReviewItemDto>> PatchElementReview(
        Guid projectId,
        Guid elementId,
        [FromBody] PatchElementReviewRequest request,
        CancellationToken ct)
    {
        var access = HttpContext.Items[nameof(ProjectAccessResult)] as ProjectAccessResult ?? ProjectAccessResult.Denied;
        var (userId, displayName) = await GetCurrentUserInfoAsync(ct);
        if (userId == Guid.Empty)
        {
            return Unauthorized();
        }

        var result = await _portfolioService.PatchElementReviewAsync(
            projectId,
            elementId,
            userId,
            displayName,
            request,
            access,
            ct);

        if (!result.IsSuccess)
        {
            return StatusCode(result.StatusCode, new { message = result.ErrorMessage });
        }

        return Ok(result.Value);
    }

    [HttpPost("elements/{elementId:guid}/review/confirm")]
    [RequireProjectAccess(ProjectAccessLevel.Edit)]
    public async Task<ActionResult<ModelElementReviewItemDto>> ConfirmElementReview(
        Guid projectId,
        Guid elementId,
        [FromBody] ConfirmElementReviewRequest? request,
        CancellationToken ct)
    {
        var access = HttpContext.Items[nameof(ProjectAccessResult)] as ProjectAccessResult ?? ProjectAccessResult.Denied;
        var (userId, displayName) = await GetCurrentUserInfoAsync(ct);
        if (userId == Guid.Empty)
        {
            return Unauthorized();
        }

        var result = await _portfolioService.ConfirmElementReviewAsync(
            projectId,
            elementId,
            userId,
            displayName,
            request ?? new ConfirmElementReviewRequest(),
            access,
            ct);

        if (!result.IsSuccess)
        {
            return StatusCode(result.StatusCode, new { message = result.ErrorMessage });
        }

        return Ok(result.Value);
    }

    [HttpGet("history")]
    [RequireProjectAccess(ProjectAccessLevel.Read)]
    public async Task<ActionResult<IReadOnlyList<PortfolioHistoryEntryDto>>> GetHistory(
        Guid projectId,
        [FromQuery] Guid? elementId,
        [FromQuery] string? changeType,
        [FromQuery] int limit = 100,
        CancellationToken ct = default)
    {
        var history = await _portfolioService.GetHistoryAsync(projectId, elementId, changeType, limit, ct);
        return Ok(history);
    }

    [HttpPatch("capabilities/{elementId:guid}")]
    [RequireProjectAccess(ProjectAccessLevel.Edit)]
    public async Task<ActionResult<CapabilityPortfolioItemDto>> PatchCapabilityPortfolio(
        Guid projectId,
        Guid elementId,
        [FromBody] PatchCapabilityPortfolioRequest request,
        CancellationToken ct)
    {
        var access = HttpContext.Items[nameof(ProjectAccessResult)] as ProjectAccessResult ?? ProjectAccessResult.Denied;
        var (userId, displayName) = await GetCurrentUserInfoAsync(ct);
        if (userId == Guid.Empty)
        {
            return Unauthorized();
        }

        var result = await _portfolioService.PatchCapabilityAssessmentAsync(
            projectId,
            elementId,
            userId,
            displayName,
            request,
            access,
            ct);

        if (!result.IsSuccess)
        {
            return StatusCode(result.StatusCode, new { message = result.ErrorMessage });
        }

        return Ok(result.Value);
    }

    [HttpPut("capabilities/{elementId:guid}/plateaus/{plateauElementId:guid}")]
    [RequireProjectAccess(ProjectAccessLevel.Edit)]
    public async Task<ActionResult<CapabilityPortfolioItemDto>> SetCapabilityPlateauDecision(
        Guid projectId,
        Guid elementId,
        Guid plateauElementId,
        [FromBody] SetCapabilityPlateauDecisionRequest request,
        CancellationToken ct)
    {
        var access = HttpContext.Items[nameof(ProjectAccessResult)] as ProjectAccessResult ?? ProjectAccessResult.Denied;
        var (userId, displayName) = await GetCurrentUserInfoAsync(ct);
        if (userId == Guid.Empty)
        {
            return Unauthorized();
        }

        var result = await _portfolioService.SetCapabilityPlateauDecisionAsync(
            projectId,
            elementId,
            plateauElementId,
            userId,
            displayName,
            request,
            access,
            ct);

        if (!result.IsSuccess)
        {
            return StatusCode(result.StatusCode, new { message = result.ErrorMessage });
        }

        return Ok(result.Value);
    }

    private async Task<(Guid UserId, string DisplayName)> GetCurrentUserInfoAsync(CancellationToken ct)
    {
        var userIdStr = User.FindFirstValue(ClaimTypes.NameIdentifier) ?? User.FindFirstValue("sub");
        if (!Guid.TryParse(userIdStr, out var userId))
        {
            return (Guid.Empty, string.Empty);
        }

        var displayName = await _db.Users
            .AsNoTracking()
            .Where(u => u.Id == userId)
            .Select(u => u.DisplayName)
            .SingleOrDefaultAsync(ct) ?? User.FindFirstValue(ClaimTypes.Name) ?? "Unbekannt";

        return (userId, displayName);
    }
}
