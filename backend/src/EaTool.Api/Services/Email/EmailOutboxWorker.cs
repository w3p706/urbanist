using System.Data;
using System.Data.Common;
using EaTool.Api.Data;
using EaTool.Api.Domain;
using MailKit.Security;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.Options;

namespace EaTool.Api.Services.Email;

/// <summary>
/// Claims due outbox messages using PostgreSQL FOR UPDATE SKIP LOCKED (with transactional fallback on SQLite),
/// dispatches them via IEmailTransport outside the claim transaction, and applies exponential backoff + jitter on failure.
/// </summary>
public sealed class EmailOutboxProcessor
{
    private readonly EaToolDbContext _db;
    private readonly IEmailTransport _transport;
    private readonly IOptions<EmailOptions> _options;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<EmailOutboxProcessor> _logger;
    private readonly string _workerId = $"{Environment.MachineName}:{Environment.ProcessId}:{Guid.NewGuid():N}"[..Math.Min(64, $"{Environment.MachineName}:{Environment.ProcessId}:{Guid.NewGuid():N}".Length)];

    public EmailOutboxProcessor(
        EaToolDbContext db,
        IEmailTransport transport,
        IOptions<EmailOptions> options,
        TimeProvider timeProvider,
        ILogger<EmailOutboxProcessor> logger)
    {
        _db = db;
        _transport = transport;
        _options = options;
        _timeProvider = timeProvider;
        _logger = logger;
    }

    public async Task<int> ProcessBatchAsync(CancellationToken ct = default)
    {
        var outboxCfg = _options.Value.Outbox;
        var batchSize = Math.Max(1, outboxCfg.BatchSize);
        var leaseSeconds = Math.Max(10, outboxCfg.LeaseSeconds);
        var now = _timeProvider.GetUtcNow().UtcDateTime;
        var lockedUntil = now.AddSeconds(leaseSeconds);

        var claimed = _db.Database.IsNpgsql()
            ? await ClaimBatchPostgresAsync(now, lockedUntil, batchSize, ct)
            : await ClaimBatchSqliteFallbackAsync(now, lockedUntil, batchSize, ct);

        if (claimed.Count == 0)
        {
            return 0;
        }

        foreach (var msg in claimed)
        {
            ct.ThrowIfCancellationRequested();

            try
            {
                if (msg.CommentProjectId is Guid projectId && msg.CommentRecipientId is Guid userId)
                {
                    var access = await new ProjectAccessService(_db).GetProjectAccessAsync(userId, projectId, ct);
                    if (!access.CanComment || !await _db.Users.AnyAsync(u => u.Id == userId && u.IsActive && u.Email == msg.ToEmail, ct))
                    {
                        await _db.EmailOutboxMessages.Where(m => m.Id == msg.Id).ExecuteUpdateAsync(s => s
                            .SetProperty(m => m.Status, EmailOutboxStatuses.DeadLetter)
                            .SetProperty(m => m.LastError, "Comment access revoked.")
                            .SetProperty(m => m.LockedUntil, (DateTime?)null)
                            .SetProperty(m => m.LockedBy, (string?)null), ct);
                        continue;
                    }
                }
                await _transport.SendAsync(
                    new OutboundEmail(
                        msg.Id,
                        msg.ToEmail,
                        string.IsNullOrWhiteSpace(msg.ToName) ? null : msg.ToName,
                        msg.Subject,
                        msg.HtmlBody,
                        msg.TextBody),
                    ct);

                var sentAt = _timeProvider.GetUtcNow().UtcDateTime;
                await _db.EmailOutboxMessages
                    .Where(m => m.Id == msg.Id)
                    .ExecuteUpdateAsync(s => s
                        .SetProperty(m => m.Status, EmailOutboxStatuses.Sent)
                        .SetProperty(m => m.SentAt, sentAt)
                        .SetProperty(m => m.LockedUntil, (DateTime?)null)
                        .SetProperty(m => m.LockedBy, (string?)null)
                        .SetProperty(m => m.LastError, (string?)null), ct);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                var nextAttemptCount = msg.AttemptCount + 1;
                var maxAttempts = Math.Max(1, msg.MaxAttempts);
                var errorText = TruncateError(ex.Message);
                var failTime = _timeProvider.GetUtcNow().UtcDateTime;
                var isPermanentFailure = ex is AuthenticationException or EmailDeliveryPermanentException;

                if (isPermanentFailure || nextAttemptCount >= maxAttempts)
                {
                    if (isPermanentFailure)
                    {
                        _logger.LogError(ex,
                            "Email outbox message {MessageId} to {ToEmail} failed with non-retryable error on attempt {Attempts}; moving immediately to DeadLetter.",
                            msg.Id, msg.ToEmail, nextAttemptCount);
                    }
                    else
                    {
                        _logger.LogError(ex,
                            "Email outbox message {MessageId} to {ToEmail} permanently failed after {Attempts}/{MaxAttempts} attempts; moving to DeadLetter.",
                            msg.Id, msg.ToEmail, nextAttemptCount, maxAttempts);
                    }

                    await _db.EmailOutboxMessages
                        .Where(m => m.Id == msg.Id)
                        .ExecuteUpdateAsync(s => s
                            .SetProperty(m => m.Status, EmailOutboxStatuses.DeadLetter)
                            .SetProperty(m => m.AttemptCount, nextAttemptCount)
                            .SetProperty(m => m.LockedUntil, (DateTime?)null)
                            .SetProperty(m => m.LockedBy, (string?)null)
                            .SetProperty(m => m.LastError, errorText), ct);
                }
                else
                {
                    var delay = ComputeBackoffDelay(nextAttemptCount, outboxCfg);
                    var nextAttemptAt = failTime.Add(delay);

                    _logger.LogWarning(ex,
                        "Email outbox message {MessageId} to {ToEmail} failed on attempt {Attempts}/{MaxAttempts}. Retrying in {DelaySeconds:F1}s at {NextAttemptAt:O}.",
                        msg.Id, msg.ToEmail, nextAttemptCount, maxAttempts, delay.TotalSeconds, nextAttemptAt);

                    await _db.EmailOutboxMessages
                        .Where(m => m.Id == msg.Id)
                        .ExecuteUpdateAsync(s => s
                            .SetProperty(m => m.Status, EmailOutboxStatuses.Pending)
                            .SetProperty(m => m.AttemptCount, nextAttemptCount)
                            .SetProperty(m => m.NextAttemptAt, nextAttemptAt)
                            .SetProperty(m => m.LockedUntil, (DateTime?)null)
                            .SetProperty(m => m.LockedBy, (string?)null)
                            .SetProperty(m => m.LastError, errorText), ct);
                }
            }
        }

        return claimed.Count;
    }

    public static TimeSpan ComputeBackoffDelay(int attemptCount, EmailOutboxOptions options, double? jitterRatioOverride = null)
    {
        var baseDelay = Math.Max(1, options.BaseDelaySeconds);
        var maxDelay = Math.Max(baseDelay, options.MaxDelaySeconds);
        var exponent = Math.Clamp(attemptCount - 1, 0, 20);
        var rawSeconds = baseDelay * Math.Pow(2, exponent);
        var cappedSeconds = Math.Min(maxDelay, rawSeconds);
        var jitterRatio = jitterRatioOverride ?? (Random.Shared.NextDouble() * 0.2);
        var finalSeconds = Math.Min(maxDelay * 1.2, cappedSeconds * (1.0 + Math.Max(0.0, jitterRatio)));
        return TimeSpan.FromSeconds(finalSeconds);
    }

    private async Task<List<EmailOutboxMessage>> ClaimBatchPostgresAsync(
        DateTime now,
        DateTime lockedUntil,
        int batchSize,
        CancellationToken ct)
    {
        var claimed = new List<EmailOutboxMessage>();
        await using var tx = await _db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, ct);
        var conn = _db.Database.GetDbConnection();
        if (conn.State != ConnectionState.Open)
        {
            await conn.OpenAsync(ct);
        }

        await using var cmd = conn.CreateCommand();
        cmd.Transaction = tx.GetDbTransaction();
        cmd.CommandText = """
            WITH claimed AS (
                SELECT "Id"
                FROM "EmailOutboxMessages"
                WHERE ("Status" = @pending AND "NextAttemptAt" <= @now)
                   OR ("Status" = @processing AND "LockedUntil" <= @now)
                ORDER BY "NextAttemptAt" ASC
                LIMIT @batchSize
                FOR UPDATE SKIP LOCKED
            )
            UPDATE "EmailOutboxMessages" AS m
            SET "Status" = @processing,
                "LockedUntil" = @lockedUntil,
                "LockedBy" = @workerId
            FROM claimed
            WHERE m."Id" = claimed."Id"
            RETURNING
                m."Id",
                m."ToEmail",
                m."ToName",
                m."Subject",
                m."HtmlBody",
                m."TextBody",
                m."Status",
                m."AttemptCount",
                m."MaxAttempts",
                m."NextAttemptAt",
                m."LockedUntil",
                m."LockedBy",
                m."LastError",
                m."CreatedAt",
                m."SentAt",
                m."CommentProjectId",
                m."CommentRecipientId";
            """;

        AddParameter(cmd, "@pending", EmailOutboxStatuses.Pending);
        AddParameter(cmd, "@processing", EmailOutboxStatuses.Processing);
        AddParameter(cmd, "@now", now);
        AddParameter(cmd, "@lockedUntil", lockedUntil);
        AddParameter(cmd, "@workerId", _workerId);
        AddParameter(cmd, "@batchSize", batchSize);

        await using (var reader = await cmd.ExecuteReaderAsync(ct))
        {
            while (await reader.ReadAsync(ct))
            {
                claimed.Add(new EmailOutboxMessage
                {
                    Id = reader.GetGuid(0),
                    ToEmail = reader.GetString(1),
                    ToName = reader.GetString(2),
                    Subject = reader.GetString(3),
                    HtmlBody = reader.GetString(4),
                    TextBody = reader.GetString(5),
                    Status = reader.GetString(6),
                    AttemptCount = reader.GetInt32(7),
                    MaxAttempts = reader.GetInt32(8),
                    NextAttemptAt = reader.GetDateTime(9),
                    LockedUntil = reader.IsDBNull(10) ? null : reader.GetDateTime(10),
                    LockedBy = reader.IsDBNull(11) ? null : reader.GetString(11),
                    LastError = reader.IsDBNull(12) ? null : reader.GetString(12),
                    CreatedAt = reader.GetDateTime(13),
                    SentAt = reader.IsDBNull(14) ? null : reader.GetDateTime(14),
                    CommentProjectId = reader.IsDBNull(15) ? null : reader.GetGuid(15),
                    CommentRecipientId = reader.IsDBNull(16) ? null : reader.GetGuid(16)
                });
            }
        }

        await tx.CommitAsync(ct);
        return claimed;
    }

    private async Task<List<EmailOutboxMessage>> ClaimBatchSqliteFallbackAsync(
        DateTime now,
        DateTime lockedUntil,
        int batchSize,
        CancellationToken ct)
    {
        await using var tx = await _db.Database.BeginTransactionAsync(ct);

        var due = await _db.EmailOutboxMessages
            .Where(m =>
                (m.Status == EmailOutboxStatuses.Pending && m.NextAttemptAt <= now) ||
                (m.Status == EmailOutboxStatuses.Processing && m.LockedUntil != null && m.LockedUntil <= now))
            .OrderBy(m => m.NextAttemptAt)
            .Take(batchSize)
            .ToListAsync(ct);

        if (due.Count == 0)
        {
            await tx.CommitAsync(ct);
            return due;
        }

        foreach (var msg in due)
        {
            msg.Status = EmailOutboxStatuses.Processing;
            msg.LockedUntil = lockedUntil;
            msg.LockedBy = _workerId;
        }

        await _db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);

        // Detach so subsequent ExecuteUpdateAsync calls do not conflict with tracked entities
        foreach (var msg in due)
        {
            _db.Entry(msg).State = EntityState.Detached;
        }

        return due;
    }

    private static void AddParameter(DbCommand cmd, string name, object value)
    {
        var p = cmd.CreateParameter();
        p.ParameterName = name;
        p.Value = value;
        cmd.Parameters.Add(p);
    }

    private static string TruncateError(string? message)
    {
        if (string.IsNullOrWhiteSpace(message)) return "Unknown email delivery error.";
        return message.Length <= 2000 ? message : message[..2000];
    }
}

public sealed class EmailOutboxWorker : BackgroundService
{
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly EmailOutboxSignal _signal;
    private readonly IOptions<EmailOptions> _options;
    private readonly ILogger<EmailOutboxWorker> _logger;

    public EmailOutboxWorker(
        IServiceScopeFactory scopeFactory,
        EmailOutboxSignal signal,
        IOptions<EmailOptions> options,
        ILogger<EmailOutboxWorker> logger)
    {
        _scopeFactory = scopeFactory;
        _signal = signal;
        _options = options;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        _logger.LogInformation("EmailOutboxWorker started using transport '{Transport}'.", _options.Value.Transport);

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                // Flush any due 5-minute comment notification digests into the outbox first
                using (var digestScope = _scopeFactory.CreateScope())
                {
                    var commentNotifications = digestScope.ServiceProvider.GetRequiredService<CommentNotificationService>();
                    await commentNotifications.ProcessDueDigestsAsync(stoppingToken);
                }

                var processed = 0;
                do
                {
                    using var scope = _scopeFactory.CreateScope();
                    var processor = scope.ServiceProvider.GetRequiredService<EmailOutboxProcessor>();
                    processed = await processor.ProcessBatchAsync(stoppingToken);
                } while (processed > 0 && !stoppingToken.IsCancellationRequested);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Unhandled error in EmailOutboxWorker loop.");
            }

            var pollSeconds = Math.Max(1, _options.Value.Outbox.PollIntervalSeconds);
            await _signal.WaitAsync(TimeSpan.FromSeconds(pollSeconds), stoppingToken);
        }

        _logger.LogInformation("EmailOutboxWorker stopped.");
    }
}
