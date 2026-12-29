namespace Avila.Platform.Entitlements;

/// <summary>
/// Optional F1 integration with the NexoLaboral entitlements control plane. It is disabled by
/// default: without an explicit enable flag and a service token source, the gate answers
/// fail-closed and no HTTP traffic leaves the application.
/// </summary>
public sealed class PlatformEntitlementsOptions
{
    public const string SectionName = "Platform:Entitlements";
    public const string DefaultAppKey = "avila";
    public const int DefaultCacheTtlSeconds = 30;
    public const int DefaultTimeoutSeconds = 5;
    public const string DefaultCorrelationPrefix = "avila";

    /// <summary>Master switch. Defaults to false: the gate denies without any HTTP call.</summary>
    public bool Enabled { get; set; }

    /// <summary>Base URL of the NexoLaboral platform API.</summary>
    public string BaseUrl { get; set; } = string.Empty;

    /// <summary>Application key used for the capability prefix and diagnostics.</summary>
    public string AppKey { get; set; } = DefaultAppKey;

    /// <summary>
    /// Service token v1.* delivered by the platform secret manager. The token is signed for
    /// (app, tenant); the evaluate request body never carries tenant identity.
    /// </summary>
    public string ServiceToken { get; set; } = string.Empty;

    /// <summary>
    /// Optional secret file. When set, it is read on every evaluation so a rotated token takes
    /// effect without rebuilding or restarting the process. The file is never logged.
    /// </summary>
    public string? ServiceTokenFile { get; set; }

    public int CacheTtlSeconds { get; set; } = DefaultCacheTtlSeconds;

    public int TimeoutSeconds { get; set; } = DefaultTimeoutSeconds;

    public string CorrelationPrefix { get; set; } = DefaultCorrelationPrefix;

    public bool HasTokenSource =>
        !string.IsNullOrWhiteSpace(ServiceToken) || !string.IsNullOrWhiteSpace(ServiceTokenFile);

    public bool HasValidBaseUrl =>
        Uri.TryCreate(BaseUrl, UriKind.Absolute, out Uri? uri)
        && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps);

    public bool IsConfigured =>
        HasValidBaseUrl
        && !string.IsNullOrWhiteSpace(AppKey)
        && HasTokenSource;
}

public static class PlatformEntitlementsOptionsFactory
{
    public static PlatformEntitlementsOptions From(
        string? baseUrl,
        string? appKey,
        string? serviceToken,
        string? serviceTokenFile,
        string? cacheTtlSeconds,
        string? timeoutSeconds,
        string? correlationPrefix,
        bool enabled)
    {
        _ = int.TryParse(cacheTtlSeconds, out var cacheTtlParsed);
        _ = int.TryParse(timeoutSeconds, out var timeoutParsed);

        return new PlatformEntitlementsOptions
        {
            Enabled = enabled,
            BaseUrl = (baseUrl ?? string.Empty).Trim(),
            AppKey = string.IsNullOrWhiteSpace(appKey)
                ? PlatformEntitlementsOptions.DefaultAppKey
                : appKey.Trim(),
            ServiceToken = (serviceToken ?? string.Empty).Trim(),
            ServiceTokenFile = string.IsNullOrWhiteSpace(serviceTokenFile) ? null : serviceTokenFile.Trim(),
            CacheTtlSeconds = cacheTtlParsed > 0
                ? cacheTtlParsed
                : PlatformEntitlementsOptions.DefaultCacheTtlSeconds,
            TimeoutSeconds = timeoutParsed > 0
                ? timeoutParsed
                : PlatformEntitlementsOptions.DefaultTimeoutSeconds,
            CorrelationPrefix = string.IsNullOrWhiteSpace(correlationPrefix)
                ? PlatformEntitlementsOptions.DefaultCorrelationPrefix
                : correlationPrefix.Trim(),
        };
    }
}
