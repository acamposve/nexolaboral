namespace Bplaboral.Application.Entitlements;

/// <summary>
/// Optional F1 integration with the NexoLaboral entitlements control plane. It is disabled by
/// default: without an explicit enable flag and a per-tenant service token, the gate answers
/// fail-closed and no HTTP traffic leaves the application.
/// </summary>
public sealed class PlatformEntitlementsOptions
{
    public const string SectionName = "Platform:Entitlements";
    public const string DefaultAppKey = "bplaboral";
    public const int DefaultCacheTtlSeconds = 30;
    public const int DefaultTimeoutSeconds = 5;
    public const string DefaultCorrelationPrefix = "bplaboral";

    public bool Enabled { get; set; }

    /// <summary>Base URL of the NexoLaboral platform API.</summary>
    public string BaseUrl { get; set; } = string.Empty;

    /// <summary>Application key used for the capability prefix and diagnostics.</summary>
    public string AppKey { get; set; } = DefaultAppKey;

    /// <summary>
    /// Local BP tenant id (as text) to its platform service token. The platform mapping uses the
    /// same tenant id as <c>external_tenant_ref</c> (bigint rendered as text).
    /// </summary>
    public Dictionary<string, string> TenantServiceTokens { get; set; } = new(StringComparer.Ordinal);

    /// <summary>
    /// Optional per-tenant token files. When present they are read on every evaluation, so a
    /// rotated token takes effect without a restart. A file source takes precedence over the
    /// inline token for the same tenant.
    /// </summary>
    public Dictionary<string, string> TenantServiceTokenFiles { get; set; } = new(StringComparer.Ordinal);

    public int CacheTtlSeconds { get; set; } = DefaultCacheTtlSeconds;

    public int TimeoutSeconds { get; set; } = DefaultTimeoutSeconds;

    public string CorrelationPrefix { get; set; } = DefaultCorrelationPrefix;

    public bool HasValidBaseUrl =>
        Uri.TryCreate(BaseUrl, UriKind.Absolute, out Uri? uri)
        && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps);

    public bool HasServiceTokenSource =>
        TenantServiceTokens.Values.Any(value => !string.IsNullOrWhiteSpace(value))
        || TenantServiceTokenFiles.Values.Any(value => !string.IsNullOrWhiteSpace(value));

    public bool IsConfigured =>
        !string.IsNullOrWhiteSpace(AppKey)
        && HasValidBaseUrl
        && HasServiceTokenSource;
}