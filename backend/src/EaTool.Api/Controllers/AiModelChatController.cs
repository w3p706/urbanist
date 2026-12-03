using System.Security.Claims;
using EaTool.Api.Contracts;
using EaTool.Api.Data;
using EaTool.Api.Domain;
using EaTool.Api.Filters;
using EaTool.Api.Services;
using EaTool.Api.Services.Ai;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace EaTool.Api.Controllers;

[ApiController]
[Authorize]
[RequireProjectAccess(ProjectAccessLevel.Read)]
[Route("api/projects/{projectId:guid}/ai/chat")]
public sealed class AiModelChatController : ControllerBase
{
    private readonly AiModelChatService _chatService;
    private readonly AiModelChatJobManager _jobManager;
    private readonly AiJobConcurrencyLimiter _concurrencyLimiter;
    private readonly EaToolDbContext _db;

    public AiModelChatController(
        AiModelChatService chatService,
        AiModelChatJobManager jobManager,
        AiJobConcurrencyLimiter concurrencyLimiter,
        EaToolDbContext db)
    {
        _chatService = chatService;
        _jobManager = jobManager;
        _concurrencyLimiter = concurrencyLimiter;
        _db = db;
    }

    private Guid CurrentUserId
    {
        get
        {
            var raw = User.FindFirstValue(ClaimTypes.NameIdentifier) ?? User.FindFirstValue("sub");
            return Guid.TryParse(raw, out var id) ? id : Guid.Empty;
        }
    }

    private ProjectAccessResult? CurrentAccess =>
        HttpContext.Items[nameof(ProjectAccessResult)] as ProjectAccessResult;

    private string CurrentProjectRole =>
        CurrentAccess?.Role ?? TeamRoles.Viewer;

    [HttpGet("threads")]
    public async Task<ActionResult<IReadOnlyList<AiChatThreadSummaryDto>>> GetThreads(
        Guid projectId,
        CancellationToken ct)
    {
        var userId = CurrentUserId;
        if (userId == Guid.Empty) return Unauthorized();

        var threads = await _chatService.GetThreadsAsync(projectId, userId, ct);
        return Ok(threads);
    }

    [HttpPost("threads")]
    public async Task<ActionResult<AiChatThreadDetailDto>> CreateThread(
        Guid projectId,
        [FromBody] CreateAiChatThreadRequest? request,
        CancellationToken ct)
    {
        var userId = CurrentUserId;
        if (userId == Guid.Empty) return Unauthorized();

        var created = await _chatService.CreateThreadAsync(projectId, userId, CurrentProjectRole, request, ct);
        return StatusCode(StatusCodes.Status201Created, created);
    }

    [HttpGet("threads/{threadId:guid}")]
    public async Task<ActionResult<AiChatThreadDetailDto>> GetThread(
        Guid projectId,
        Guid threadId,
        CancellationToken ct)
    {
        var userId = CurrentUserId;
        if (userId == Guid.Empty) return Unauthorized();

        var detail = await _chatService.GetThreadDetailAsync(projectId, threadId, userId, ct);
        if (detail is null)
        {
            return NotFound(new { message = "Chat-Thread wurde nicht gefunden." });
        }

        return Ok(detail);
    }

    [HttpPatch("threads/{threadId:guid}")]
    public async Task<ActionResult<AiChatThreadSummaryDto>> UpdateThread(
        Guid projectId,
        Guid threadId,
        [FromBody] UpdateAiChatThreadRequest request,
        CancellationToken ct)
    {
        var userId = CurrentUserId;
        if (userId == Guid.Empty) return Unauthorized();

        try
        {
            var updated = await _chatService.UpdateThreadAsync(projectId, threadId, userId, CurrentProjectRole, request, ct);
            if (updated is null)
            {
                return NotFound(new { message = "Chat-Thread wurde nicht gefunden." });
            }

            return Ok(updated);
        }
        catch (ArgumentException ex)
        {
            return BadRequest(new { message = ex.Message });
        }
    }

    [HttpDelete("threads/{threadId:guid}")]
    public async Task<IActionResult> DeleteThread(
        Guid projectId,
        Guid threadId,
        CancellationToken ct)
    {
        var userId = CurrentUserId;
        if (userId == Guid.Empty) return Unauthorized();

        var deleted = await _chatService.DeleteThreadAsync(projectId, threadId, userId, ct);
        if (!deleted)
        {
            return NotFound(new { message = "Chat-Thread wurde nicht gefunden." });
        }

        return NoContent();
    }

    [HttpPost("threads/{threadId:guid}/messages")]
    public async Task<ActionResult<AiChatJobStatusResponse>> SendMessage(
        Guid projectId,
        Guid threadId,
        [FromBody] SendAiChatMessageRequest request,
        CancellationToken ct)
    {
        var userId = CurrentUserId;
        if (userId == Guid.Empty) return Unauthorized();

        var role = CurrentProjectRole;
        try
        {
            await _chatService.EnsureCanAppendMessageAsync(projectId, threadId, userId, request, ct);

            var effectiveTenantId = CurrentAccess?.TenantId ?? Guid.Empty;
            if (effectiveTenantId == Guid.Empty)
            {
                effectiveTenantId = await _db.Projects
                    .AsNoTracking()
                    .Where(p => p.Id == projectId)
                    .Select(p => p.TenantId)
                    .SingleOrDefaultAsync(ct);
            }

            var lease = _concurrencyLimiter.Acquire(userId, effectiveTenantId);
            try
            {
                var (userMessage, threadTitle, effectiveAllowMutations) = await _chatService.AppendUserMessageAsync(
                    projectId,
                    threadId,
                    userId,
                    role,
                    request,
                    ct);

                var job = _jobManager.StartJob(
                    projectId,
                    tenantId: null,
                    threadId,
                    userId,
                    role,
                    effectiveAllowMutations,
                    userMessage,
                    threadTitle,
                    request.Context,
                    request.ReasoningEffort,
                    request.Provider,
                    request.ModelId,
                    effectiveTenantId: effectiveTenantId,
                    preAcquiredLease: lease);

                return StatusCode(StatusCodes.Status202Accepted, job);
            }
            catch
            {
                lease.Dispose();
                throw;
            }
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
    }

    [HttpGet("jobs/{jobId:guid}")]
    public ActionResult<AiChatJobStatusResponse> GetJob(
        Guid projectId,
        Guid jobId)
    {
        var userId = CurrentUserId;
        if (userId == Guid.Empty) return Unauthorized();

        var job = _jobManager.GetJob(projectId, tenantId: null, jobId, userId);
        if (job is null)
        {
            return NotFound(new { message = "Chat-Job wurde nicht gefunden oder ist abgelaufen." });
        }

        return Ok(job);
    }

    [HttpDelete("jobs/{jobId:guid}")]
    public IActionResult CancelJob(
        Guid projectId,
        Guid jobId)
    {
        var userId = CurrentUserId;
        if (userId == Guid.Empty) return Unauthorized();

        _jobManager.CancelJob(projectId, tenantId: null, jobId, userId);
        return NoContent();
    }
}
