using System.Collections.Concurrent;
using EaTool.Api.Contracts;
using EaTool.Api.Data;
using Microsoft.EntityFrameworkCore;

namespace EaTool.Api.Services.Ai;

public sealed record AiJobProgressUpdate(
    string Stage,
    string StatusMessage,
    string? ThinkingPreview = null,
    IReadOnlyList<string>? DiscoveredTitles = null,
    int? ReceivedChars = null,
    int? RepairAttempt = null,
    bool AppendStep = false);

public sealed class AiDiagramJobManager
{
    private static readonly TimeSpan JobTtl = TimeSpan.FromMinutes(30);

    private readonly IServiceScopeFactory _scopeFactory;
    private readonly AiJobConcurrencyLimiter _concurrencyLimiter;
    private readonly ILogger<AiDiagramJobManager> _logger;
    private readonly ConcurrentDictionary<Guid, JobState> _jobs = new();
    private readonly ConcurrentDictionary<Guid, LayoutJobState> _layoutJobs = new();

    public AiDiagramJobManager(
        IServiceScopeFactory scopeFactory,
        AiJobConcurrencyLimiter concurrencyLimiter,
        ILogger<AiDiagramJobManager> logger)
    {
        _scopeFactory = scopeFactory;
        _concurrencyLimiter = concurrencyLimiter;
        _logger = logger;
    }

    public AiDiagramJobStatusResponse StartJob(
        Guid projectId,
        Guid tenantId,
        Guid ownerUserId,
        GenerateAiDiagramRequest request)
    {
        CleanupExpiredJobs();

        var lease = _concurrencyLimiter.Acquire(ownerUserId, tenantId);
        JobState state;
        try
        {
            var now = DateTime.UtcNow;
            state = new JobState
            {
                JobId = Guid.NewGuid(),
                ProjectId = projectId,
                OwnerUserId = ownerUserId,
                Status = "running",
                Stage = "queued",
                StatusMessage = "Anfrage angenommen – starte KI-Generierung …",
                StartedAtUtc = now,
                UpdatedAtUtc = now,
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
                    db.ActiveTenantId = await db.Projects.Where(p => p.Id == projectId).Select(p => p.TenantId).SingleAsync(state.Cts.Token);
                    var access = await scope.ServiceProvider.GetRequiredService<ProjectAccessService>()
                        .GetProjectAccessAsync(ownerUserId, projectId, state.Cts.Token);
                    if (!access.CanEdit) throw new InvalidOperationException("Die Bearbeitungsberechtigung wurde entzogen.");

                    var aiService = scope.ServiceProvider.GetRequiredService<AiDiagramService>();

                    var draft = await aiService.GenerateDraftAsync(
                        projectId,
                        request,
                        state.Cts.Token,
                        update => state.ApplyProgress(update),
                        access);

                    lease.Dispose();
                    state.MarkCompleted(draft);
                }
                catch (OperationCanceledException) when (state.Cts.IsCancellationRequested)
                {
                    lease.Dispose();
                    state.MarkCancelled();
                }
                catch (OperationCanceledException)
                {
                    lease.Dispose();
                    state.MarkFailed("Zeitüberschreitung beim KI-Anbieter. Bitte ggf. eine kürzere Beschreibung oder niedrigere Denktiefe wählen.");
                }
                catch (Exception ex) when (ex is ArgumentException or KeyNotFoundException or InvalidOperationException)
                {
                    _logger.LogWarning(ex, "AI background job {JobId} failed for project {ProjectId}.", state.JobId, projectId);
                    lease.Dispose();
                    state.MarkFailed(ex.Message);
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "Unexpected failure in AI background job {JobId} for project {ProjectId}.", state.JobId, projectId);
                    lease.Dispose();
                    state.MarkFailed($"Unerwarteter Fehler bei der KI-Generierung: {ex.Message}");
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
            lease.Dispose();
            throw;
        }

        return state.ToResponse();
    }

    public AiDiagramJobStatusResponse? GetJob(Guid projectId, Guid jobId, Guid? ownerUserId)
    {
        CleanupExpiredJobs();
        if (!_jobs.TryGetValue(jobId, out var state))
        {
            return null;
        }

        if (state.ProjectId != projectId)
        {
            return null;
        }

        if (ownerUserId.HasValue && state.OwnerUserId.HasValue && state.OwnerUserId != ownerUserId)
        {
            return null;
        }

        return state.ToResponse();
    }

    public bool CancelJob(Guid projectId, Guid jobId, Guid? ownerUserId)
    {
        if (!_jobs.TryGetValue(jobId, out var state) || state.ProjectId != projectId)
        {
            return false;
        }

        if (ownerUserId.HasValue && state.OwnerUserId.HasValue && state.OwnerUserId != ownerUserId)
        {
            return false;
        }

        state.RequestCancel();
        return true;
    }

    public AiLayoutJobStatusResponse StartLayoutJob(
        Guid projectId,
        Guid tenantId,
        Guid ownerUserId,
        OptimizeAiLayoutRequest request)
    {
        CleanupExpiredJobs();

        var lease = _concurrencyLimiter.Acquire(ownerUserId, tenantId);
        LayoutJobState state;
        try
        {
            var now = DateTime.UtcNow;
            state = new LayoutJobState
            {
                JobId = Guid.NewGuid(),
                ProjectId = projectId,
                OwnerUserId = ownerUserId,
                Status = "running",
                Stage = "queued",
                StatusMessage = "Starte KI-Layout-Optimierung …",
                StartedAtUtc = now,
                UpdatedAtUtc = now,
                Cts = new CancellationTokenSource()
            };
            state.AddStep("queued", state.StatusMessage, now);

            _layoutJobs[state.JobId] = state;

            _ = Task.Run(async () =>
            {
                try
                {
                    using var scope = _scopeFactory.CreateScope();
                    var db = scope.ServiceProvider.GetRequiredService<EaToolDbContext>();
                    db.ActiveTenantId = await db.Projects.Where(p => p.Id == projectId).Select(p => p.TenantId).SingleAsync(state.Cts.Token);
                    var access = await scope.ServiceProvider.GetRequiredService<ProjectAccessService>()
                        .GetProjectAccessAsync(ownerUserId, projectId, state.Cts.Token);
                    if (!access.CanEdit) throw new InvalidOperationException("Die Bearbeitungsberechtigung wurde entzogen.");

                    var layoutService = scope.ServiceProvider.GetRequiredService<AiLayoutService>();

                    var plan = await layoutService.OptimizeLayoutAsync(
                        request,
                        state.Cts.Token,
                        update => state.ApplyProgress(update));

                    lease.Dispose();
                    state.MarkCompleted(plan);
                }
                catch (OperationCanceledException) when (state.Cts.IsCancellationRequested)
                {
                    lease.Dispose();
                    state.MarkCancelled();
                }
                catch (OperationCanceledException)
                {
                    lease.Dispose();
                    state.MarkFailed("Zeitüberschreitung bei der KI-Layout-Optimierung.");
                }
                catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
                {
                    _logger.LogWarning(ex, "AI layout job {JobId} failed for project {ProjectId}.", state.JobId, projectId);
                    lease.Dispose();
                    state.MarkFailed(ex.Message);
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "Unexpected failure in AI layout job {JobId} for project {ProjectId}.", state.JobId, projectId);
                    lease.Dispose();
                    state.MarkFailed($"Unerwarteter Fehler bei der Layout-Optimierung: {ex.Message}");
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
            lease.Dispose();
            throw;
        }

        return state.ToResponse();
    }

    public AiLayoutJobStatusResponse? GetLayoutJob(Guid projectId, Guid jobId, Guid? ownerUserId)
    {
        CleanupExpiredJobs();
        if (!_layoutJobs.TryGetValue(jobId, out var state) || state.ProjectId != projectId)
        {
            return null;
        }
        if (ownerUserId.HasValue && state.OwnerUserId.HasValue && state.OwnerUserId != ownerUserId)
        {
            return null;
        }
        return state.ToResponse();
    }

    public bool CancelLayoutJob(Guid projectId, Guid jobId, Guid? ownerUserId)
    {
        if (!_layoutJobs.TryGetValue(jobId, out var state) || state.ProjectId != projectId)
        {
            return false;
        }
        if (ownerUserId.HasValue && state.OwnerUserId.HasValue && state.OwnerUserId != ownerUserId)
        {
            return false;
        }
        state.RequestCancel();
        return true;
    }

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
        foreach (var (id, state) in _layoutJobs)
        {
            if (state.IsTerminal && state.UpdatedAtUtc < cutoff)
            {
                _layoutJobs.TryRemove(id, out _);
            }
        }
    }

    private sealed class JobState
    {
        private readonly object _gate = new();
        private readonly List<AiJobLogEntryDto> _steps = new();
        private List<string> _discoveredTitles = new();

        public required Guid JobId { get; init; }
        public required Guid ProjectId { get; init; }
        public Guid? OwnerUserId { get; init; }
        public required DateTime StartedAtUtc { get; init; }
        public required CancellationTokenSource Cts { get; init; }

        public string Status { get; set; } = "running";
        public string Stage { get; set; } = "queued";
        public string StatusMessage { get; set; } = string.Empty;
        public DateTime UpdatedAtUtc { get; set; }
        public string? ThinkingPreview { get; set; }
        public int ReceivedChars { get; set; }
        public int RepairAttempt { get; set; }
        public AiDiagramDraftResponse? Result { get; set; }
        public string? Error { get; set; }

        public bool IsTerminal => Status is "completed" or "failed" or "cancelled";

        public void AddStep(string stage, string message, DateTime ts)
        {
            lock (_gate)
            {
                _steps.Add(new AiJobLogEntryDto(ts, stage, message));
            }
        }

        public void ApplyProgress(AiJobProgressUpdate update)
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

                if (update.DiscoveredTitles is not null)
                {
                    _discoveredTitles = update.DiscoveredTitles.ToList();
                }

                if (update.ReceivedChars.HasValue)
                {
                    ReceivedChars = update.ReceivedChars.Value;
                }

                if (update.RepairAttempt.HasValue)
                {
                    RepairAttempt = update.RepairAttempt.Value;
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

        public void MarkCompleted(AiDiagramDraftResponse result)
        {
            lock (_gate)
            {
                var now = DateTime.UtcNow;
                Status = "completed";
                Stage = "completed";
                StatusMessage = $"Fertig: {result.Stats.ReusedElements} bestehende & {result.Stats.NewElements} neue Elemente vorbereitet.";
                UpdatedAtUtc = now;
                Result = result;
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
                StatusMessage = "KI-Generierung fehlgeschlagen.";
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
                StatusMessage = "KI-Generierung wurde abgebrochen.";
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

        public AiDiagramJobStatusResponse ToResponse()
        {
            lock (_gate)
            {
                var endTime = IsTerminal ? UpdatedAtUtc : DateTime.UtcNow;
                var elapsedMs = Math.Max(0, (int)(endTime - StartedAtUtc).TotalMilliseconds);
                return new AiDiagramJobStatusResponse(
                    JobId: JobId,
                    Status: Status,
                    Stage: Stage,
                    StatusMessage: StatusMessage,
                    StartedAtUtc: StartedAtUtc,
                    UpdatedAtUtc: UpdatedAtUtc,
                    ElapsedMs: elapsedMs,
                    ThinkingPreview: ThinkingPreview,
                    DiscoveredTitles: _discoveredTitles.ToList(),
                    ReceivedChars: ReceivedChars,
                    RepairAttempt: RepairAttempt,
                    Steps: _steps.ToList(),
                    Result: Result,
                    Error: Error);
            }
        }
    }

    private sealed class LayoutJobState
    {
        private readonly object _gate = new();
        private readonly List<AiJobLogEntryDto> _steps = new();

        public required Guid JobId { get; init; }
        public required Guid ProjectId { get; init; }
        public Guid? OwnerUserId { get; init; }
        public required DateTime StartedAtUtc { get; init; }
        public required CancellationTokenSource Cts { get; init; }

        public string Status { get; set; } = "running";
        public string Stage { get; set; } = "queued";
        public string StatusMessage { get; set; } = string.Empty;
        public DateTime UpdatedAtUtc { get; set; }
        public string? ThinkingPreview { get; set; }
        public AiLayoutPlanResponse? Result { get; set; }
        public string? Error { get; set; }

        public bool IsTerminal => Status is "completed" or "failed" or "cancelled";

        public void AddStep(string stage, string message, DateTime ts)
        {
            lock (_gate)
            {
                _steps.Add(new AiJobLogEntryDto(ts, stage, message));
            }
        }

        public void ApplyProgress(AiJobProgressUpdate update)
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
                if (update.AppendStep && (_steps.Count == 0 || _steps[^1].Message != update.StatusMessage))
                {
                    _steps.Add(new AiJobLogEntryDto(now, update.Stage, update.StatusMessage));
                }
            }
        }

        public void MarkCompleted(AiLayoutPlanResponse plan)
        {
            lock (_gate)
            {
                var now = DateTime.UtcNow;
                Status = "completed";
                Stage = "completed";
                StatusMessage = $"Layout-Plan fertig ({plan.Placements.Count} Darstellungen angeordnet).";
                UpdatedAtUtc = now;
                Result = plan;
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
                StatusMessage = "KI-Layout-Optimierung fehlgeschlagen.";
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
                StatusMessage = "Layout-Optimierung abgebrochen.";
                UpdatedAtUtc = now;
                _steps.Add(new AiJobLogEntryDto(now, "cancelled", StatusMessage));
            }
        }

        public void RequestCancel()
        {
            lock (_gate)
            {
                if (IsTerminal) return;
                try { Cts.Cancel(); } catch (ObjectDisposedException) { }
            }
        }

        public AiLayoutJobStatusResponse ToResponse()
        {
            lock (_gate)
            {
                var endTime = IsTerminal ? UpdatedAtUtc : DateTime.UtcNow;
                var elapsedMs = Math.Max(0, (int)(endTime - StartedAtUtc).TotalMilliseconds);
                return new AiLayoutJobStatusResponse(
                    JobId: JobId,
                    Status: Status,
                    Stage: Stage,
                    StatusMessage: StatusMessage,
                    StartedAtUtc: StartedAtUtc,
                    UpdatedAtUtc: UpdatedAtUtc,
                    ElapsedMs: elapsedMs,
                    ThinkingPreview: ThinkingPreview,
                    Steps: _steps.ToList(),
                    Result: Result,
                    Error: Error);
            }
        }
    }
}
