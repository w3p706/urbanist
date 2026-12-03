using System.ClientModel;
using System.Collections.Concurrent;
using EaTool.Api.Contracts;
using EaTool.Api.Data;
using Microsoft.EntityFrameworkCore;

namespace EaTool.Api.Services.Ai;

public sealed class AiModelChatJobManager
{
    private static readonly TimeSpan JobTtl = TimeSpan.FromMinutes(30);

    private readonly IServiceScopeFactory _scopeFactory;
    private readonly AiJobConcurrencyLimiter _concurrencyLimiter;
    private readonly ILogger<AiModelChatJobManager> _logger;
    private readonly ConcurrentDictionary<Guid, ChatJobState> _jobs = new();

    public AiModelChatJobManager(
        IServiceScopeFactory scopeFactory,
        AiJobConcurrencyLimiter concurrencyLimiter,
        ILogger<AiModelChatJobManager> logger)
    {
        _scopeFactory = scopeFactory;
        _concurrencyLimiter = concurrencyLimiter;
        _logger = logger;
    }

    /// <param name="projectId">Workspace of the thread; null for tenant-wide threads (then <paramref name="tenantId"/> scopes the job).</param>
    public AiChatJobStatusResponse StartJob(
        Guid? projectId,
        Guid? tenantId,
        Guid threadId,
        Guid ownerUserId,
        string? userRole,
        bool allowMutations,
        AiChatMessageDto userMessage,
        string initialThreadTitle,
        AiChatUiContextDto? uiContext,
        string? reasoningEffort,
        string? provider = null,
        string? modelId = null,
        Guid? effectiveTenantId = null,
        AiJobConcurrencyLease? preAcquiredLease = null)
    {
        CleanupExpiredJobs();

        var scopedTenantId = projectId.HasValue
            ? (Guid?)null
            : (tenantId is { } tid && tid != Guid.Empty
                ? tid
                : throw new InvalidOperationException("Kein aktiver Mandant ausgewählt."));

        var limiterTenantId = effectiveTenantId ?? scopedTenantId ?? throw new InvalidOperationException("Kein aktiver Mandant ausgewählt.");
        var lease = preAcquiredLease ?? _concurrencyLimiter.Acquire(ownerUserId, limiterTenantId);

        ChatJobState state;
        try
        {
            var now = DateTime.UtcNow;
            state = new ChatJobState
            {
                JobId = Guid.NewGuid(),
                ProjectId = projectId,
                TenantId = scopedTenantId,
                ThreadId = threadId,
                OwnerUserId = ownerUserId,
                Status = "running",
                Stage = "queued",
                StatusMessage = "Anfrage angenommen – KI startet …",
                StartedAtUtc = now,
                UpdatedAtUtc = now,
                UserMessage = userMessage,
                ThreadTitle = initialThreadTitle,
                Cts = new CancellationTokenSource()
            };
            state.AddStep("queued", state.StatusMessage, now);

            _jobs[state.JobId] = state;

            _ = Task.Run(async () =>
            {
                try
                {
                    using var scope = _scopeFactory.CreateScope();
                    var db = scope.ServiceProvider.GetRequiredService<EaToolDbContext>();
                    if (projectId.HasValue)
                    {
                        db.ActiveTenantId = await db.Projects.Where(p => p.Id == projectId.Value).Select(p => p.TenantId).SingleAsync(state.Cts.Token);
                        var access = await scope.ServiceProvider.GetRequiredService<ProjectAccessService>()
                            .GetProjectAccessAsync(ownerUserId, projectId.Value, state.Cts.Token);
                        if (!access.CanRead) throw new InvalidOperationException("Die Leseberechtigung wurde entzogen.");
                        userRole = access.Role!;
                    }
                    else
                    {
                        // Tenant job: there is no single project role; the tool host checks the role per workspace call.
                        db.ActiveTenantId = scopedTenantId!.Value;
                        var stillMember = await db.ActiveTenantMemberships
                            .AnyAsync(m => m.UserId == ownerUserId && m.TenantId == db.ActiveTenantId, state.Cts.Token);
                        if (!stillMember) throw new InvalidOperationException("Die Mandanten-Mitgliedschaft wurde entzogen.");
                        userRole = null;
                    }

                    var chatService = scope.ServiceProvider.GetRequiredService<AiModelChatService>();

                    var result = await chatService.RunAssistantTurnAsync(
                        projectId,
                        threadId,
                        ownerUserId,
                        userRole,
                        allowMutations,
                        uiContext,
                        reasoningEffort,
                        provider,
                        modelId,
                        state.Cts.Token,
                        update => state.ApplyProgress(update));

                    lease.Dispose();
                    state.MarkCompleted(
                        result.AssistantMessage,
                        result.ThreadTitle,
                        result.StagedDiagramDraft,
                        result.StagedDiagramPrompt);
                }
                catch (OperationCanceledException) when (state.Cts.IsCancellationRequested)
                {
                    lease.Dispose();
                    state.MarkCancelled();
                }
                catch (OperationCanceledException)
                {
                    lease.Dispose();
                    state.MarkFailed("Zeitüberschreitung beim KI-Anbieter. Bitte erneut versuchen.");
                }
                catch (ClientResultException ex)
                {
                    var rawBody = ex.GetRawResponse()?.Content?.ToString();
                    var detail = string.IsNullOrWhiteSpace(rawBody)
                        ? ex.Message
                        : $"{ex.Message} – {rawBody[..Math.Min(rawBody.Length, 400)]}";
                    _logger.LogWarning(ex, "AI provider returned HTTP {Status} in model chat job {JobId}: {Body}", ex.Status, state.JobId, rawBody);
                    lease.Dispose();
                    state.MarkFailed($"KI-Anbieter-Fehler (HTTP {ex.Status}): {detail}");
                }
                catch (Exception ex) when (ex is ArgumentException or KeyNotFoundException or InvalidOperationException)
                {
                    _logger.LogWarning(ex, "AI model chat job {JobId} failed for project {ProjectId}.", state.JobId, projectId);
                    lease.Dispose();
                    state.MarkFailed(ex.Message);
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "Unexpected failure in AI model chat job {JobId} for project {ProjectId}.", state.JobId, projectId);
                    lease.Dispose();
                    state.MarkFailed($"Unerwarteter Fehler im Modell-Chat: {ex.Message}");
                }
                finally
                {
                    lease.Dispose();
                    state.Cts.Dispose();
                }
            });
        }
        catch
        {
            if (preAcquiredLease is null)
            {
                lease.Dispose();
            }
            throw;
        }

        return state.ToResponse();
    }

    public AiChatJobStatusResponse? GetJob(Guid? projectId, Guid? tenantId, Guid jobId, Guid ownerUserId)
    {
        CleanupExpiredJobs();
        if (!_jobs.TryGetValue(jobId, out var state))
        {
            return null;
        }

        if (!MatchesScope(state, projectId, tenantId, ownerUserId))
        {
            return null;
        }

        return state.ToResponse();
    }

    public bool CancelJob(Guid? projectId, Guid? tenantId, Guid jobId, Guid ownerUserId)
    {
        if (!_jobs.TryGetValue(jobId, out var state) ||
            !MatchesScope(state, projectId, tenantId, ownerUserId))
        {
            return false;
        }

        state.RequestCancel();
        return true;
    }

    private static bool MatchesScope(ChatJobState state, Guid? projectId, Guid? tenantId, Guid ownerUserId) =>
        state.ProjectId == projectId &&
        state.TenantId == tenantId &&
        state.OwnerUserId == ownerUserId;

    private void CleanupExpiredJobs()
    {
        var cutoff = DateTime.UtcNow - JobTtl;
        foreach (var (id, state) in _jobs)
        {
            if (state.IsTerminal && state.UpdatedAtUtc < cutoff)
            {
                _jobs.TryRemove(id, out _);
            }
        }
    }

    private sealed class ChatJobState
    {
        private readonly object _gate = new();
        private readonly List<AiJobLogEntryDto> _steps = new();
        private readonly List<AiChatToolCallDto> _toolCalls = new();

        public required Guid JobId { get; init; }
        public required Guid? ProjectId { get; init; }
        public required Guid? TenantId { get; init; }
        public required Guid ThreadId { get; init; }
        public required Guid OwnerUserId { get; init; }
        public required DateTime StartedAtUtc { get; init; }
        public required CancellationTokenSource Cts { get; init; }
        public required AiChatMessageDto UserMessage { get; init; }

        public string Status { get; set; } = "running";
        public string Stage { get; set; } = "queued";
        public string StatusMessage { get; set; } = string.Empty;
        public DateTime UpdatedAtUtc { get; set; }
        public string? ThinkingPreview { get; set; }
        public string? ThinkingContent { get; set; }
        public string? StreamingAnswerPreview { get; set; }
        public AiChatMessageDto? AssistantMessage { get; set; }
        public string? ThreadTitle { get; set; }
        public AiDiagramDraftResponse? StagedDiagramDraft { get; set; }
        public string? StagedDiagramPrompt { get; set; }
        public string? Error { get; set; }

        public bool IsTerminal => Status is "completed" or "failed" or "cancelled";

        public void AddStep(string stage, string message, DateTime ts)
        {
            lock (_gate)
            {
                _steps.Add(new AiJobLogEntryDto(ts, stage, message));
            }
        }

        public void ApplyProgress(AiChatProgressUpdate update)
        {
            lock (_gate)
            {
                if (IsTerminal) return;
                var now = DateTime.UtcNow;
                Stage = update.Stage;
                StatusMessage = update.StatusMessage;
                UpdatedAtUtc = now;

                if (update.ThinkingPreview is not null)
                {
                    ThinkingPreview = update.ThinkingPreview;
                }

                if (update.ThinkingContent is not null)
                {
                    ThinkingContent = update.ThinkingContent;
                }

                if (update.StreamingAnswerPreview is not null)
                {
                    StreamingAnswerPreview = update.StreamingAnswerPreview;
                }

                if (update.NewToolCall is not null)
                {
                    _toolCalls.Add(update.NewToolCall);
                }

                if (update.AppendStep)
                {
                    if (_steps.Count == 0 ||
                        _steps[^1].Stage != update.Stage ||
                        _steps[^1].Message != update.StatusMessage)
                    {
                        _steps.Add(new AiJobLogEntryDto(now, update.Stage, update.StatusMessage));
                    }
                }
            }
        }

        public void MarkCompleted(
            AiChatMessageDto assistantMessage,
            string threadTitle,
            AiDiagramDraftResponse? stagedDiagramDraft = null,
            string? stagedDiagramPrompt = null)
        {
            lock (_gate)
            {
                var now = DateTime.UtcNow;
                Status = "completed";
                Stage = "completed";
                StatusMessage = "Antwort fertig.";
                UpdatedAtUtc = now;
                AssistantMessage = assistantMessage;
                ThreadTitle = threadTitle;
                StagedDiagramDraft = stagedDiagramDraft;
                StagedDiagramPrompt = stagedDiagramPrompt;
                ThinkingContent = assistantMessage.ThinkingContent ?? ThinkingContent;
                StreamingAnswerPreview = assistantMessage.Content;
                _steps.Add(new AiJobLogEntryDto(now, "completed", StatusMessage));
            }
        }

        public void MarkFailed(string error)
        {
            lock (_gate)
            {
                if (Status == "cancelled") return;
                var now = DateTime.UtcNow;
                Status = "failed";
                Stage = "failed";
                StatusMessage = "Modell-Chat-Anfrage fehlgeschlagen.";
                Error = error;
                UpdatedAtUtc = now;
                _steps.Add(new AiJobLogEntryDto(now, "failed", error));
            }
        }

        public void MarkCancelled()
        {
            lock (_gate)
            {
                var now = DateTime.UtcNow;
                Status = "cancelled";
                Stage = "cancelled";
                StatusMessage = "Anfrage wurde abgebrochen.";
                UpdatedAtUtc = now;
                _steps.Add(new AiJobLogEntryDto(now, "cancelled", StatusMessage));
            }
        }

        public void RequestCancel()
        {
            lock (_gate)
            {
                if (IsTerminal) return;
                try
                {
                    Cts.Cancel();
                }
                catch (ObjectDisposedException)
                {
                }
            }
        }

        public AiChatJobStatusResponse ToResponse()
        {
            lock (_gate)
            {
                var endTime = IsTerminal ? UpdatedAtUtc : DateTime.UtcNow;
                var elapsedMs = Math.Max(0, (int)(endTime - StartedAtUtc).TotalMilliseconds);
                return new AiChatJobStatusResponse(
                    JobId: JobId,
                    ThreadId: ThreadId,
                    Status: Status,
                    Stage: Stage,
                    StatusMessage: StatusMessage,
                    StartedAtUtc: StartedAtUtc,
                    UpdatedAtUtc: UpdatedAtUtc,
                    ElapsedMs: elapsedMs,
                    ThinkingPreview: ThinkingPreview,
                    StreamingAnswerPreview: StreamingAnswerPreview,
                    ToolCalls: _toolCalls.ToList(),
                    Steps: _steps.ToList(),
                    UserMessage: UserMessage,
                    AssistantMessage: AssistantMessage,
                    ThreadTitle: ThreadTitle,
                    Error: Error,
                    StagedDiagramDraft: StagedDiagramDraft,
                    StagedDiagramPrompt: StagedDiagramPrompt,
                    ThinkingContent: ThinkingContent,
                    Cards: AssistantMessage?.Cards);
            }
        }
    }
}
