using System.Security.Claims;
using EaTool.Api.Contracts;
using EaTool.Api.Data;
using EaTool.Api.Filters;
using EaTool.Api.Services;
using EaTool.Api.Services.Ai;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace EaTool.Api.Controllers;

[ApiController]
[Authorize]
public sealed class AiController : ControllerBase
{
    private readonly AiDiagramService _aiService;
    private readonly AiDiagramJobManager _jobManager;
    private readonly EaToolDbContext _db;
    private readonly ProjectAccessService _accessService;
    private readonly ILogger<AiController> _logger;

    public AiController(
        AiDiagramService aiService,
        AiDiagramJobManager jobManager,
        EaToolDbContext db,
        ProjectAccessService accessService,
        ILogger<AiController> logger)
    {
        _aiService = aiService;
        _jobManager = jobManager;
        _db = db;
        _accessService = accessService;
        _logger = logger;
    }

    private Guid? CurrentUserId
    {
        get
        {
            var raw = User.FindFirstValue(ClaimTypes.NameIdentifier) ?? User.FindFirstValue("sub");
            return Guid.TryParse(raw, out var id) ? id : null;
        }
    }

    [HttpGet("api/ai/status")]
    public async Task<ActionResult<AiStatusResponse>> GetStatus(CancellationToken ct)
    {
        return Ok(await _aiService.GetStatusAsync(ct));
    }

    [HttpPost("api/projects/{projectId:guid}/ai/generate-diagram/jobs")]
    [RequireProjectAccess(ProjectAccessLevel.Edit)]
    public ActionResult<AiDiagramJobStatusResponse> StartGenerateDiagramJob(
        Guid projectId,
        [FromBody] GenerateAiDiagramRequest request)
    {
        if (string.IsNullOrWhiteSpace(request.Prompt))
        {
            return BadRequest(new { message = "Bitte eine Textbeschreibung für die View eingeben." });
        }

        var job = _jobManager.StartJob(projectId, CurrentUserId, request);
        return StatusCode(StatusCodes.Status202Accepted, job);
    }

    [HttpGet("api/projects/{projectId:guid}/ai/generate-diagram/jobs/{jobId:guid}")]
    [RequireProjectAccess(ProjectAccessLevel.Edit)]
    public ActionResult<AiDiagramJobStatusResponse> GetGenerateDiagramJob(
        Guid projectId,
        Guid jobId)
    {
        var job = _jobManager.GetJob(projectId, jobId, CurrentUserId);
        if (job is null)
        {
            return NotFound(new { message = "KI-Generierungsjob wurde nicht gefunden oder ist abgelaufen." });
        }

        return Ok(job);
    }

    [HttpDelete("api/projects/{projectId:guid}/ai/generate-diagram/jobs/{jobId:guid}")]
    [RequireProjectAccess(ProjectAccessLevel.Edit)]
    public IActionResult CancelGenerateDiagramJob(
        Guid projectId,
        Guid jobId)
    {
        _jobManager.CancelJob(projectId, jobId, CurrentUserId);
        return NoContent();
    }

    [HttpPost("api/projects/{projectId:guid}/ai/optimize-layout/jobs")]
    [RequireProjectAccess(ProjectAccessLevel.Edit)]
    public ActionResult<AiLayoutJobStatusResponse> StartOptimizeLayoutJob(
        Guid projectId,
        [FromBody] OptimizeAiLayoutRequest request)
    {
        if (request.Nodes is null || request.Nodes.Count == 0)
        {
            return BadRequest(new { message = "Keine Knoten für die Layout-Optimierung übergeben." });
        }

        var job = _jobManager.StartLayoutJob(projectId, CurrentUserId, request);
        return StatusCode(StatusCodes.Status202Accepted, job);
    }

    [HttpGet("api/projects/{projectId:guid}/ai/optimize-layout/jobs/{jobId:guid}")]
    [RequireProjectAccess(ProjectAccessLevel.Edit)]
    public ActionResult<AiLayoutJobStatusResponse> GetOptimizeLayoutJob(
        Guid projectId,
        Guid jobId)
    {
        var job = _jobManager.GetLayoutJob(projectId, jobId, CurrentUserId);
        if (job is null)
        {
            return NotFound(new { message = "Layout-Optimierungsjob nicht gefunden oder abgelaufen." });
        }

        return Ok(job);
    }

    [HttpDelete("api/projects/{projectId:guid}/ai/optimize-layout/jobs/{jobId:guid}")]
    [RequireProjectAccess(ProjectAccessLevel.Edit)]
    public IActionResult CancelOptimizeLayoutJob(
        Guid projectId,
        Guid jobId)
    {
        _jobManager.CancelLayoutJob(projectId, jobId, CurrentUserId);
        return NoContent();
    }

    [HttpPost("api/projects/{projectId:guid}/ai/generate-diagram")]
    [RequireProjectAccess(ProjectAccessLevel.Edit)]
    public async Task<ActionResult<AiDiagramDraftResponse>> GenerateDiagram(
        Guid projectId,
        [FromBody] GenerateAiDiagramRequest request,
        CancellationToken ct)
    {
        try
        {
            var draft = await _aiService.GenerateDraftAsync(projectId, request, ct);
            return Ok(draft);
        }
        catch (KeyNotFoundException ex)
        {
            return NotFound(new { message = ex.Message });
        }
        catch (ArgumentException ex)
        {
            return BadRequest(new { message = ex.Message });
        }
        catch (InvalidOperationException ex)
        {
            _logger.LogWarning(ex, "AI diagram generation failed for project {ProjectId}.", projectId);
            return StatusCode(StatusCodes.Status503ServiceUnavailable, new { message = ex.Message });
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            return StatusCode(StatusCodes.Status504GatewayTimeout, new
            {
                message = "Zeitüberschreitung beim KI-Anbieter. Bitte erneut versuchen."
            });
        }
    }

    [HttpPost("api/projects/{projectId:guid}/ai/apply-diagram")]
    [RequireProjectAccess(ProjectAccessLevel.Edit)]
    public async Task<ActionResult<ApplyAiDiagramResponse>> ApplyDiagram(
        Guid projectId,
        [FromBody] ApplyAiDiagramRequest request,
        CancellationToken ct)
    {
        var access = HttpContext.Items[nameof(ProjectAccessResult)] as ProjectAccessResult ?? ProjectAccessResult.Denied;
        var owners = await _accessService.ResolveEffectivePackageOwnersAsync(projectId, ct);

        if (string.Equals(request.Mode, "extendView", StringComparison.OrdinalIgnoreCase) && request.TargetViewId.HasValue)
        {
            var viewInfo = await _db.DiagramViews
                .AsNoTracking()
                .Where(v => v.Id == request.TargetViewId.Value && v.ProjectId == projectId)
                .Select(v => new { v.PackageId, v.IsLocked })
                .SingleOrDefaultAsync(ct);

            if (viewInfo is not null)
            {
                if (!access.CanEditPackageOwner(owners.GetValueOrDefault(viewInfo.PackageId)))
                {
                    return StatusCode(StatusCodes.Status403Forbidden, new
                    {
                        message = "Keine Schreibberechtigung für diese Abteilungs-View."
                    });
                }

                if (viewInfo.IsLocked)
                {
                    return Conflict(new
                    {
                        message = "Die View ist schreibgeschützt. Bitte hebe zuerst den Schreibschutz auf."
                    });
                }
            }
        }
        else if (request.TargetPackageId.HasValue)
        {
            if (!access.CanEditPackageOwner(owners.GetValueOrDefault(request.TargetPackageId.Value)))
            {
                return StatusCode(StatusCodes.Status403Forbidden, new
                {
                    message = "Keine Schreibberechtigung für das ausgewählte Ziel-Package."
                });
            }
        }

        try
        {
            var result = await _aiService.ApplyDraftAsync(projectId, request, ct, access);
            return Ok(result);
        }
        catch (KeyNotFoundException ex)
        {
            return NotFound(new { message = ex.Message });
        }
        catch (ArgumentException ex)
        {
            return BadRequest(new { message = ex.Message });
        }
    }
}
