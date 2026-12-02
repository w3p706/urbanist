namespace EaTool.Api.Services.Inbox;

/// <summary>Hourly retention job: removes read inbox notifications older than 90 days (GL-47).</summary>
public sealed class InboxCleanupWorker : BackgroundService
{
    private static readonly TimeSpan Interval = TimeSpan.FromHours(1);

    private readonly IServiceScopeFactory _scopeFactory;
    private readonly ILogger<InboxCleanupWorker> _logger;

    public InboxCleanupWorker(IServiceScopeFactory scopeFactory, ILogger<InboxCleanupWorker> logger)
    {
        _scopeFactory = scopeFactory;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            // Give startup (migrations, seeding) time to finish before the first run.
            await Task.Delay(TimeSpan.FromMinutes(1), stoppingToken);

            while (!stoppingToken.IsCancellationRequested)
            {
                try
                {
                    using var scope = _scopeFactory.CreateScope();
                    var inbox = scope.ServiceProvider.GetRequiredService<InboxService>();
                    var removed = await inbox.PurgeReadAsync(stoppingToken);
                    if (removed > 0)
                    {
                        _logger.LogInformation("Inbox retention removed {Count} read notification(s).", removed);
                    }
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    _logger.LogError(ex, "Inbox retention run failed.");
                }

                await Task.Delay(Interval, stoppingToken);
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Shutdown.
        }
    }
}
