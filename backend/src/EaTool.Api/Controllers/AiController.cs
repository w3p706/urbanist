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
    private readonly AiJobConcurrencyLimiter _concurrencyLimiter;
    private readonly EaToolDbContext _db;
    private readonly ProjectAccessService _accessService;
    private readonly ILogger<AiController> _logger;

    public AiController(
        AiDiagramService aiService,
        AiDiagramJobManager jobManager,
        AiJobConcurrencyLimiter concurrencyLimiter,
        EaToolDbContext db,
        ProjectAccessService accessService,
        ILogger<AiController> logger)
    {
        _aiService = aiService;
        _jobManager = jobManager;
        _concurrencyLimiter = concurrencyLimiter;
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
    public async Task<ActionResult<AiDiagramJobStatusResponse>> StartGenerateDiagramJob(
        Guid projectId,
        [FromBody] GenerateAiDiagramRequest request,
        CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(request.Prompt))
        {
            return BadRequest(new { message = "Bitte eine Textbeschreibung für die View eingeben." });
        }

        if (CurrentUserId is not { } userId || userId == Guid.Empty)
        {
            return Unauthorized();
        }

        var access = HttpContext.Items[nameof(ProjectAccessResult)] as ProjectAccessResult;
        var tenantId = access?.TenantId ?? Guid.Empty;
        if (tenantId == Guid.Empty)
        {
            tenantId = await _db.Projects.AsNoTracking().Where(p => p.Id == projectId).Select(p => p.TenantId).SingleOrDefaultAsync(ct);
        }

        try
        {
            var job = _jobManager.StartJob(projectId, tenantId, userId, request);
            return StatusCode(StatusCodes.Status202Accepted, job);
        }
        catch (AiConcurrencyLimitExceededException ex)
        {
            return StatusCode(StatusCodes.Status429TooManyRequests, new { message = ex.Message });
        }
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
    public async Task<ActionResult<AiLayoutJobStatusResponse>> StartOptimizeLayoutJob(
        Guid projectId,
        [FromBody] OptimizeAiLayoutRequest request,
        CancellationToken ct)
    {
        if (request.Nodes is null || request.Nodes.Count == 0)
        {
            return BadRequest(new { message = "Keine Knoten für die Layout-Optimierung übergeben." });
        }

        if (CurrentUserId is not { } userId || userId == Guid.Empty)
        {
            return Unauthorized();
        }

        var access = HttpContext.Items[nameof(ProjectAccessResult)] as ProjectAccessResult;
        var tenantId = access?.TenantId ?? Guid.Empty;
        if (tenantId == Guid.Empty)
        {
            tenantId = await _db.Projects.AsNoTracking().Where(p => p.Id == projectId).Select(p => p.TenantId).SingleOrDefaultAsync(ct);
        }

        try
        {
            var job = _jobManager.StartLayoutJob(projectId, tenantId, userId, request);
            return StatusCode(StatusCodes.Status202Accepted, job);
        }
        catch (AiConcurrencyLimitExceededException ex)
        {
            return StatusCode(StatusCodes.Status429TooManyRequests, new { message = ex.Message });
        }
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
        if (CurrentUserId is not { } userId || userId == Guid.Empty)
        {
            return Unauthorized();
        }

        var access = HttpContext.Items[nameof(ProjectAccessResult)] as ProjectAccessResult ?? ProjectAccessResult.Denied;
        var tenantId = access.TenantId;
        if (tenantId == Guid.Empty)
        {
            tenantId = await _db.Projects.AsNoTracking().Where(p => p.Id == projectId).Select(p => p.TenantId).SingleOrDefaultAsync(ct);
        }

        try
        {
            using var lease = _concurrencyLimiter.Acquire(userId, tenantId);
            var draft = await _aiService.GenerateDraftAsync(projectId, request, ct, access: access);
            return Ok(draft);
        }
        catch (AiConcurrencyLimitExceededException ex)
        {
            return StatusCode(StatusCodes.Status429TooManyRequests, new { message = ex.Message });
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

        try
        {
            var result = await _aiService.ApplyDraftAsync(projectId, request, ct, access);
            return Ok(result);
        }
        catch (AiDraftForbiddenException ex)
        {
            return StatusCode(StatusCodes.Status403Forbidden, new { message = ex.Message });
        }
        catch (AiDraftConflictException ex)
        {
            return Conflict(new { message = ex.Message });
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
