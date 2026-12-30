using Microsoft.Extensions.Configuration;

namespace Convenciones.Worker.Platform;

/// <summary>
/// Configuration for the NexoLaboral entitlement gate used by the processing worker. The values
/// mirror the F1 Convenciones contract: one capability for the worker, a server-provided service
/// token, and a cache bounded by the SDK's 60-second maximum.
/// </summary>
public sealed class PlatformEntitlementsOptions
{
    public const string SectionName = "Platform:Entitlements";
    public const string DefaultWorkerCapability = "convenciones.worker.process";
    public const int DefaultCacheTtlSeconds = 30;
    public const int DefaultTimeoutSeconds = 5;
    public const string DefaultCorrelationPrefix = "conv-worker";

    public string BaseUrl { get; set; } = string.Empty;

    public string WorkerCapability { get; set; } = DefaultWorkerCapability;

    /// <summary>Service token v1.* delivered by the platform secret manager; resolved per call.</summary>
    public string ServiceToken { get; set; } = string.Empty;

    /// <summary>
    /// Optional secret file. When set, it is read on every evaluation so a rotated token takes
    /// effect without rebuilding the container. The file is never logged.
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
        && !string.IsNullOrWhiteSpace(WorkerCapability)
        && HasTokenSource;
}

public static class PlatformEntitlementsOptionsFactory
{
    public static PlatformEntitlementsOptions From(IConfiguration configuration)
    {
        var section = configuration.GetSection(PlatformEntitlementsOptions.SectionName);
        _ = int.TryParse(section["CacheTtlSeconds"], out var cacheTtl);
        _ = int.TryParse(section["TimeoutSeconds"], out var timeout);

        var capability = section["WorkerCapability"];
        var correlationPrefix = section["CorrelationPrefix"];
        var tokenFile = section["ServiceTokenFile"];

        return new PlatformEntitlementsOptions
        {
            BaseUrl = (section["BaseUrl"] ?? string.Empty).Trim(),
            WorkerCapability = string.IsNullOrWhiteSpace(capability)
                ? PlatformEntitlementsOptions.DefaultWorkerCapability
                : capability.Trim(),
            ServiceToken = (section["ServiceToken"] ?? string.Empty).Trim(),
            ServiceTokenFile = string.IsNullOrWhiteSpace(tokenFile) ? null : tokenFile.Trim(),
            CacheTtlSeconds = cacheTtl > 0
                ? cacheTtl
                : PlatformEntitlementsOptions.DefaultCacheTtlSeconds,
            TimeoutSeconds = timeout > 0
                ? timeout
                : PlatformEntitlementsOptions.DefaultTimeoutSeconds,
            CorrelationPrefix = string.IsNullOrWhiteSpace(correlationPrefix)
                ? PlatformEntitlementsOptions.DefaultCorrelationPrefix
                : correlationPrefix.Trim(),
        };
    }
}
