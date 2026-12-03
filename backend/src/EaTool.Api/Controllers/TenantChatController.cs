using System.Security.Claims;
using EaTool.Api.Contracts;
using EaTool.Api.Data;
using EaTool.Api.Services.Ai;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace EaTool.Api.Controllers;

/// <summary>
/// AI chat on the home page: one chat across all workspaces the user may read in the active tenant.
/// The workspace role is checked per tool call; foreign threads answer with 404.
/// </summary>
[ApiController]
[Authorize]
[Route("api/me/ai/chat")]
public sealed class TenantChatController : ControllerBase
{
    private readonly AiModelChatService _chatService;
    private readonly AiModelChatJobManager _jobManager;
    private readonly AiJobConcurrencyLimiter _concurrencyLimiter;
    private readonly EaToolDbContext _db;

    public TenantChatController(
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

    [HttpGet("threads")]
    public async Task<ActionResult<IReadOnlyList<AiChatThreadSummaryDto>>> GetThreads(CancellationToken ct)
    {
        var userId = CurrentUserId;
        if (userId == Guid.Empty) return Unauthorized();
        if (_db.ActiveTenantId is null) return NotFound(new { message = "Kein Mandant ausgewählt." });

        return Ok(await _chatService.GetThreadsAsync(null, userId, ct));
    }

    [HttpPost("threads")]
    public async Task<ActionResult<AiChatThreadDetailDto>> CreateThread(
        [FromBody] CreateAiChatThreadRequest? request,
        CancellationToken ct)
    {
        var userId = CurrentUserId;
        if (userId == Guid.Empty) return Unauthorized();
        if (_db.ActiveTenantId is null) return NotFound(new { message = "Kein Mandant ausgewählt." });

        var created = await _chatService.CreateThreadAsync(null, userId, null, request, ct);
        return StatusCode(StatusCodes.Status201Created, created);
    }

    [HttpGet("threads/{threadId:guid}")]
    public async Task<ActionResult<AiChatThreadDetailDto>> GetThread(Guid threadId, CancellationToken ct)
    {
        var userId = CurrentUserId;
        if (userId == Guid.Empty) return Unauthorized();

        var detail = await _chatService.GetThreadDetailAsync(null, threadId, userId, ct);
        return detail is null
            ? NotFound(new { message = "Chat-Thread wurde nicht gefunden." })
            : Ok(detail);
    }

    [HttpPatch("threads/{threadId:guid}")]
    public async Task<ActionResult<AiChatThreadSummaryDto>> UpdateThread(
        Guid threadId,
        [FromBody] UpdateAiChatThreadRequest request,
        CancellationToken ct)
    {
        var userId = CurrentUserId;
        if (userId == Guid.Empty) return Unauthorized();

        try
        {
            var updated = await _chatService.UpdateThreadAsync(null, threadId, userId, null, request, ct);
            return updated is null
                ? NotFound(new { message = "Chat-Thread wurde nicht gefunden." })
                : Ok(updated);
        }
        catch (ArgumentException ex)
        {
            return BadRequest(new { message = ex.Message });
        }
    }

    [HttpDelete("threads/{threadId:guid}")]
    public async Task<IActionResult> DeleteThread(Guid threadId, CancellationToken ct)
    {
        var userId = CurrentUserId;
        if (userId == Guid.Empty) return Unauthorized();

        return await _chatService.DeleteThreadAsync(null, threadId, userId, ct)
            ? NoContent()
            : NotFound(new { message = "Chat-Thread wurde nicht gefunden." });
    }

    [HttpPost("threads/{threadId:guid}/messages")]
    public async Task<ActionResult<AiChatJobStatusResponse>> SendMessage(
        Guid threadId,
        [FromBody] SendAiChatMessageRequest request,
        CancellationToken ct)
    {
        var userId = CurrentUserId;
        if (userId == Guid.Empty) return Unauthorized();
        if (_db.ActiveTenantId is not { } tenantId || tenantId == Guid.Empty) return NotFound(new { message = "Kein Mandant ausgewählt." });

        try
        {
            await _chatService.EnsureCanAppendMessageAsync(null, threadId, userId, request, ct);

            var lease = _concurrencyLimiter.Acquire(userId, tenantId);
            try
            {
                var (userMessage, threadTitle, effectiveAllowMutations) = await _chatService.AppendUserMessageAsync(
                    null, threadId, userId, null, request, ct);

                var job = _jobManager.StartJob(
                    null,
                    tenantId,
                    threadId,
                    userId,
                    null,
                    effectiveAllowMutations,
                    userMessage,
                    threadTitle,
                    request.Context,
                    request.ReasoningEffort,
                    request.Provider,
                    request.ModelId,
                    effectiveTenantId: tenantId,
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
    public ActionResult<AiChatJobStatusResponse> GetJob(Guid jobId)
    {
        var userId = CurrentUserId;
        if (userId == Guid.Empty) return Unauthorized();
        if (_db.ActiveTenantId is not { } tenantId || tenantId == Guid.Empty) return NotFound(new { message = "Kein Mandant ausgewählt." });

        var job = _jobManager.GetJob(null, tenantId, jobId, userId);
        return job is null
            ? NotFound(new { message = "Chat-Job wurde nicht gefunden oder ist abgelaufen." })
            : Ok(job);
    }

    [HttpDelete("jobs/{jobId:guid}")]
    public IActionResult CancelJob(Guid jobId)
    {
        var userId = CurrentUserId;
        if (userId == Guid.Empty) return Unauthorized();
        if (_db.ActiveTenantId is not { } tenantId || tenantId == Guid.Empty) return NotFound(new { message = "Kein Mandant ausgewählt." });

        _jobManager.CancelJob(null, tenantId, jobId, userId);
        return NoContent();
    }
}
