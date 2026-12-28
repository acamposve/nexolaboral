namespace NexoLaboral.Platform.Api.Infrastructure;

/// <summary>
/// Configuration for the idempotency retention job. The purge interval and the retention window
/// are configurable so stage can run an aggressive schedule and production can be conservative.
/// </summary>
public sealed class IdempotencyRetentionOptions
{
    public const string SectionName = "IdempotencyRetention";

    /// <summary>How often the purge job runs. Default: every 6 hours.</summary>
    public int IntervalSeconds { get; set; } = 3600;

    /// <summary>
    /// Rows whose expires_at is older than this many minutes are purged. The default matches the
    /// 24h idempotency TTL plus a 24h grace period, so a client retrying with the original key
    /// after a purge gets a fresh execution instead of a stale replay.
    /// </summary>
    public int GracePeriodMinutes { get; set; } = 1440;
}
