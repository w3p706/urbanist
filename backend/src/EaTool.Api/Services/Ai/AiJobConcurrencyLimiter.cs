using Microsoft.Extensions.Options;

namespace EaTool.Api.Services.Ai;

public enum AiConcurrencyLimitScope
{
    User,
    Tenant
}

public sealed class AiConcurrencyLimitExceededException : InvalidOperationException
{
    public AiConcurrencyLimitScope Scope { get; }

    public AiConcurrencyLimitExceededException(AiConcurrencyLimitScope scope, string message)
        : base(message)
    {
        Scope = scope;
    }
}

public sealed class AiJobConcurrencyLimiter
{
    public const string UserLimitMessage =
        "Du hast bereits die maximale Anzahl paralleler KI-Aufträge erreicht. Bitte warte, bis ein laufender KI-Auftrag abgeschlossen ist.";

    public const string TenantLimitMessage =
        "In diesem Mandanten läuft bereits die maximale Anzahl paralleler KI-Aufträge. Bitte warte einen Moment und versuche es erneut.";

    private readonly IOptions<AiOptions> _options;
    private readonly object _sync = new();
    private readonly Dictionary<Guid, int> _activeByUser = new();
    private readonly Dictionary<Guid, int> _activeByTenant = new();

    public AiJobConcurrencyLimiter(IOptions<AiOptions> options)
    {
        _options = options;
    }

    public AiJobConcurrencyLease Acquire(Guid userId, Guid tenantId)
    {
        if (userId == Guid.Empty)
        {
            throw new ArgumentException("Benutzer-ID fehlt für die KI-Begrenzung.", nameof(userId));
        }

        if (tenantId == Guid.Empty)
        {
            throw new InvalidOperationException("Kein aktiver Mandant ausgewählt.");
        }

        var opts = _options.Value;
        var maxPerUser = Math.Max(1, opts.MaxConcurrentJobsPerUser);
        var maxPerTenant = Math.Max(1, opts.MaxConcurrentJobsPerTenant);

        lock (_sync)
        {
            var userCount = _activeByUser.GetValueOrDefault(userId);
            if (userCount >= maxPerUser)
            {
                throw new AiConcurrencyLimitExceededException(AiConcurrencyLimitScope.User, UserLimitMessage);
            }

            var tenantCount = _activeByTenant.GetValueOrDefault(tenantId);
            if (tenantCount >= maxPerTenant)
            {
                throw new AiConcurrencyLimitExceededException(AiConcurrencyLimitScope.Tenant, TenantLimitMessage);
            }

            _activeByUser[userId] = userCount + 1;
            _activeByTenant[tenantId] = tenantCount + 1;
        }

        return new AiJobConcurrencyLease(this, userId, tenantId);
    }

    internal void Release(Guid userId, Guid tenantId)
    {
        lock (_sync)
        {
            if (_activeByUser.TryGetValue(userId, out var userCount))
            {
                if (userCount <= 1)
                {
                    _activeByUser.Remove(userId);
                }
                else
                {
                    _activeByUser[userId] = userCount - 1;
                }
            }

            if (_activeByTenant.TryGetValue(tenantId, out var tenantCount))
            {
                if (tenantCount <= 1)
                {
                    _activeByTenant.Remove(tenantId);
                }
                else
                {
                    _activeByTenant[tenantId] = tenantCount - 1;
                }
            }
        }
    }
}

public sealed class AiJobConcurrencyLease : IDisposable
{
    private readonly AiJobConcurrencyLimiter _limiter;
    private readonly Guid _userId;
    private readonly Guid _tenantId;
    private int _disposed;

    internal AiJobConcurrencyLease(AiJobConcurrencyLimiter limiter, Guid userId, Guid tenantId)
    {
        _limiter = limiter;
        _userId = userId;
        _tenantId = tenantId;
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) == 0)
        {
            _limiter.Release(_userId, _tenantId);
        }
    }
}
