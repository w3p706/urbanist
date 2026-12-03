using System.Net;
using Microsoft.Extensions.Options;

namespace EaTool.Api.Services.Security;

public sealed class AuthRateLimitOptions
{
    public const string SectionName = "RateLimiting";

    public int LoginPerAccountPermitLimit { get; set; } = 10;
    public int LoginPerIpPermitLimit { get; set; } = 30;
    public int LoginWindowSeconds { get; set; } = 300;

    public int PasswordResetPerAccountPermitLimit { get; set; } = 3;
    public int PasswordResetPerIpPermitLimit { get; set; } = 10;
    public int PasswordResetVerifyPerIpPermitLimit { get; set; } = 15;
    public int PasswordResetWindowSeconds { get; set; } = 900;
}

public readonly record struct AuthRateLimitCheckResult(bool Allowed, int RetryAfterSeconds);

public sealed class AuthRateLimiter
{
    private const int SweepCallInterval = 256;
    private const int SweepKeyThreshold = 4_096;
    private const int HardMaxTrackedKeys = 32_768;

    private readonly IOptions<AuthRateLimitOptions> _options;
    private readonly TimeProvider _timeProvider;
    private readonly object _sync = new();
    private readonly Dictionary<string, Bucket> _buckets = new(StringComparer.Ordinal);
    private int _callsSinceSweep;

    public AuthRateLimiter(IOptions<AuthRateLimitOptions> options, TimeProvider timeProvider)
    {
        _options = options;
        _timeProvider = timeProvider;
    }

    public AuthRateLimitCheckResult TryAcquireLogin(HttpContext httpContext, string? normalizedEmail)
    {
        var opts = _options.Value;
        var window = TimeSpan.FromSeconds(Math.Max(1, opts.LoginWindowSeconds));
        var ipLimit = Math.Max(1, opts.LoginPerIpPermitLimit);
        var accountLimit = Math.Max(1, opts.LoginPerAccountPermitLimit);
        var ipKey = $"login:ip:{ResolveClientIpKey(httpContext)}";
        var accountKey = string.IsNullOrEmpty(normalizedEmail) ? null : $"login:acct:{normalizedEmail}";

        return TryAcquire(ipKey, ipLimit, accountKey, accountLimit, window);
    }

    public AuthRateLimitCheckResult TryAcquirePasswordResetRequest(HttpContext httpContext, string? normalizedEmail)
    {
        var opts = _options.Value;
        var window = TimeSpan.FromSeconds(Math.Max(1, opts.PasswordResetWindowSeconds));
        var ipLimit = Math.Max(1, opts.PasswordResetPerIpPermitLimit);
        var accountLimit = Math.Max(1, opts.PasswordResetPerAccountPermitLimit);
        var ipKey = $"reset-req:ip:{ResolveClientIpKey(httpContext)}";
        var accountKey = string.IsNullOrEmpty(normalizedEmail) ? null : $"reset-req:acct:{normalizedEmail}";

        return TryAcquire(ipKey, ipLimit, accountKey, accountLimit, window);
    }

    public AuthRateLimitCheckResult TryAcquirePasswordResetVerification(HttpContext httpContext)
    {
        var opts = _options.Value;
        var window = TimeSpan.FromSeconds(Math.Max(1, opts.PasswordResetWindowSeconds));
        var ipLimit = Math.Max(1, opts.PasswordResetVerifyPerIpPermitLimit);
        var ipKey = $"reset-verify:ip:{ResolveClientIpKey(httpContext)}";

        return TryAcquire(ipKey, ipLimit, accountKey: null, accountLimit: 0, window);
    }

    private AuthRateLimitCheckResult TryAcquire(
        string ipKey,
        int ipLimit,
        string? accountKey,
        int accountLimit,
        TimeSpan window)
    {
        var now = _timeProvider.GetUtcNow();
        var cutoff = now - window;

        lock (_sync)
        {
            _callsSinceSweep++;
            if (_callsSinceSweep >= SweepCallInterval || _buckets.Count >= SweepKeyThreshold)
            {
                SweepExpiredLocked(now);
            }

            var ipBucket = GetOrCreateBucketLocked(ipKey, window);
            PruneBucket(ipBucket, cutoff);

            // Check IP capacity first without touching the account bucket so an IP-throttled attacker cannot lock out arbitrary accounts.
            if (ipBucket.Timestamps.Count >= ipLimit)
            {
                return new AuthRateLimitCheckResult(false, ComputeRetryAfterSeconds(ipBucket.Timestamps.Peek(), window, now));
            }

            Bucket? accountBucket = null;
            if (!string.IsNullOrEmpty(accountKey))
            {
                accountBucket = GetOrCreateBucketLocked(accountKey, window);
                PruneBucket(accountBucket, cutoff);

                if (accountBucket.Timestamps.Count >= accountLimit)
                {
                    // Still consume IP budget when hammering a throttled account from one IP.
                    ipBucket.Timestamps.Enqueue(now);
                    ipBucket.Window = window;
                    return new AuthRateLimitCheckResult(false, ComputeRetryAfterSeconds(accountBucket.Timestamps.Peek(), window, now));
                }
            }

            ipBucket.Timestamps.Enqueue(now);
            ipBucket.Window = window;
            if (accountBucket is not null)
            {
                accountBucket.Timestamps.Enqueue(now);
                accountBucket.Window = window;
            }

            return new AuthRateLimitCheckResult(true, 0);
        }
    }

    private Bucket GetOrCreateBucketLocked(string key, TimeSpan window)
    {
        if (_buckets.TryGetValue(key, out var existing))
        {
            existing.Window = window;
            return existing;
        }

        if (_buckets.Count >= HardMaxTrackedKeys)
        {
            EvictOldestLocked(Math.Max(1, HardMaxTrackedKeys / 8));
        }

        var created = new Bucket(window);
        _buckets[key] = created;
        return created;
    }

    private void SweepExpiredLocked(DateTimeOffset now)
    {
        _callsSinceSweep = 0;
        if (_buckets.Count == 0)
        {
            return;
        }

        List<string>? toRemove = null;
        foreach (var (key, bucket) in _buckets)
        {
            PruneBucket(bucket, now - bucket.Window);
            if (bucket.Timestamps.Count == 0)
            {
                toRemove ??= new List<string>();
                toRemove.Add(key);
            }
        }

        if (toRemove is not null)
        {
            foreach (var key in toRemove)
            {
                _buckets.Remove(key);
            }
        }
    }

    private void EvictOldestLocked(int countToEvict)
    {
        if (_buckets.Count == 0)
        {
            return;
        }

        var oldestKeys = _buckets
            .OrderBy(kvp => kvp.Value.Timestamps.Count > 0 ? kvp.Value.Timestamps.Peek() : DateTimeOffset.MinValue)
            .Take(countToEvict)
            .Select(kvp => kvp.Key)
            .ToList();

        foreach (var key in oldestKeys)
        {
            _buckets.Remove(key);
        }
    }

    private static void PruneBucket(Bucket bucket, DateTimeOffset cutoff)
    {
        while (bucket.Timestamps.Count > 0 && bucket.Timestamps.Peek() <= cutoff)
        {
            bucket.Timestamps.Dequeue();
        }
    }

    private static int ComputeRetryAfterSeconds(DateTimeOffset oldestInWindow, TimeSpan window, DateTimeOffset now)
    {
        var remaining = (oldestInWindow + window - now).TotalSeconds;
        return Math.Max(1, (int)Math.Ceiling(remaining));
    }

    private static string ResolveClientIpKey(HttpContext httpContext)
    {
        var ip = httpContext.Connection.RemoteIpAddress;
        if (ip is null)
        {
            return "unknown";
        }

        if (ip.IsIPv4MappedToIPv6)
        {
            ip = ip.MapToIPv4();
        }

        return ip.ToString();
    }

    private sealed class Bucket
    {
        public Queue<DateTimeOffset> Timestamps { get; } = new();
        public TimeSpan Window { get; set; }

        public Bucket(TimeSpan window)
        {
            Window = window;
        }
    }
}
