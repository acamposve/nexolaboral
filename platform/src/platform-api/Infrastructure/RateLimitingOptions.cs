namespace NexoLaboral.Platform.Api.Infrastructure;

/// <summary>
/// Configurable rate limits for the two sensitive endpoint groups. Limits are per actor (the
/// authenticated subject for admin, the app+tenant pair for evaluation) and per origin (remote
/// IP) so a compromised token cannot exhaust the endpoint for everyone else.
/// </summary>
public sealed class RateLimitingOptions
{
    public const string SectionName = "RateLimiting";

    /// <summary>Enables or disables rate limiting entirely. Default: enabled.</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>Requests per window for /v1/admin. Default: 60 per minute.</summary>
    public int AdminPermitLimit { get; set; } = 60;

    /// <summary>Window for /v1/admin in seconds. Default: 60.</summary>
    public int AdminWindowSeconds { get; set; } = 60;

    /// <summary>Requests per window for /v1/entitlements/evaluate. Default: 300 per minute.</summary>
    public int EvaluatePermitLimit { get; set; } = 300;

    /// <summary>Window for /v1/entitlements/evaluate in seconds. Default: 60.</summary>
    public int EvaluateWindowSeconds { get; set; } = 60;

    /// <summary>
    /// Requests per window allowed by remote IP for unauthenticated traffic that would otherwise
    /// reach a 401. Default: 60 per minute.
    /// </summary>
    public int UnauthenticatedPermitLimit { get; set; } = 60;

    /// <summary>Window in seconds for the unauthenticated/401 IP partition. Default: 60.</summary>
    public int UnauthenticatedWindowSeconds { get; set; } = 60;

    /// <summary>
    /// Queue size for evaluation requests. Admin requests are never queued (fail fast); the
    /// evaluator allows a small queue because apps poll it on every decision.
    /// </summary>
    public int EvaluateQueueLimit { get; set; } = 50;
}
