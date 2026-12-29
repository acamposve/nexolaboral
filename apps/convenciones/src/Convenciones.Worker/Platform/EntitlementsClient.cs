// Vendored from acamposve/nexolaboral-platform@c0cd888,
// sdk/dotnet/NexoLaboral.Entitlements.Client/EntitlementsClient.cs.
// Adaptation: namespace changed to Convenciones.Worker.Platform so the client lives inside the
// Worker project's architecture boundary. The public API and contract behavior are unchanged.
// Do not edit in place without updating this provenance and docs/operations/platform-entitlements.md.

using System.Net.Http.Json;
using System.Text.Json;

namespace Convenciones.Worker.Platform;

/// <summary>
/// One entitlement decision returned by the platform evaluation endpoint.
/// </summary>
public sealed record EntitlementDecision(
    string CapabilityKey,
    bool Allowed,
    string Reason,
    string Source);

/// <summary>
/// Options for <see cref="EntitlementsClient"/>. Contract rules (docs/SDK_INTEGRATION_CONTRACT.md):
/// cache TTL &lt;= 60s, fail-closed, kill switches never cached.
/// </summary>
public sealed class EntitlementsClientOptions
{
    public const int MaxCacheTtlSeconds = 60;
    public const int DefaultCacheTtlSeconds = 30;
    public const int DefaultTimeoutSeconds = 5;

    /// <summary>Base URL of the platform API, e.g. https://platform.internal.</summary>
    public string BaseUrl { get; set; } = string.Empty;

    /// <summary>Returns the current service token (v1.*); the caller owns rotation.</summary>
    public Func<string> ServiceToken { get; set; } = () => string.Empty;

    /// <summary>Cache TTL in seconds. Default 30, clamped to a maximum of 60.</summary>
    public int CacheTtlSeconds { get; set; } = DefaultCacheTtlSeconds;

    /// <summary>Request timeout in seconds. Default 5.</summary>
    public int TimeoutSeconds { get; set; } = DefaultTimeoutSeconds;

    /// <summary>Correlation id prefix. Default "sdk".</summary>
    public string CorrelationPrefix { get; set; } = "sdk";
}

/// <summary>Clock abstraction for cache expiry; defaults to the system clock.</summary>
public interface IEntitlementsClock
{
    DateTimeOffset UtcNow { get; }
}

/// <summary>System clock used by default.</summary>
internal sealed class SystemEntitlementsClock : IEntitlementsClock
{
    public static readonly SystemEntitlementsClock Instance = new();

    public DateTimeOffset UtcNow => DateTimeOffset.UtcNow;
}

/// <summary>
/// Reference client for POST /v1/entitlements/evaluate. Never throws on transport or protocol
/// failures: any of them resolves to a denied decision with Source "fail_closed" (deny by
/// default). Successful decisions are cached for the configured TTL; kill-switch decisions and
/// failures are never cached so they propagate immediately.
/// </summary>
public sealed class EntitlementsClient : IDisposable
{
    private readonly HttpClient httpClient;
    private readonly Func<string> serviceToken;
    private readonly TimeSpan cacheTtl;
    private readonly string correlationPrefix;
    private readonly bool disposeHttpClient;
    private IEntitlementsClock clock = SystemEntitlementsClock.Instance;
    private readonly object cacheLock = new();
    private readonly Dictionary<string, (EntitlementDecision Decision, DateTimeOffset ExpiresAt)> cache = [];

    /// <summary>Creates a client that owns its HttpClient with the configured timeout.</summary>
    public EntitlementsClient(EntitlementsClientOptions options)
        : this(CreateHttpClient(options), options, disposeHttpClient: true)
    {
    }

    /// <summary>Creates a client over a caller-supplied HttpClient (e.g. for tests or IHttpClientFactory).</summary>
    public EntitlementsClient(HttpClient httpClient, EntitlementsClientOptions options)
        : this(httpClient, options, disposeHttpClient: false)
    {
    }

    private EntitlementsClient(HttpClient httpClient, EntitlementsClientOptions options, bool disposeHttpClient)
    {
        if (string.IsNullOrWhiteSpace(options.BaseUrl))
        {
            throw new ArgumentException("BaseUrl is required.", nameof(options));
        }

        this.httpClient = httpClient;
        this.serviceToken = options.ServiceToken;
        this.disposeHttpClient = disposeHttpClient;
        this.cacheTtl = TimeSpan.FromSeconds(
            Math.Clamp(options.CacheTtlSeconds, 0, EntitlementsClientOptions.MaxCacheTtlSeconds));
        this.correlationPrefix = string.IsNullOrWhiteSpace(options.CorrelationPrefix)
            ? "sdk"
            : options.CorrelationPrefix;

        // The caller-supplied HttpClient may not carry a BaseAddress; the options always do.
        if (this.httpClient.BaseAddress is null)
        {
            this.httpClient.BaseAddress = new Uri(options.BaseUrl);
        }
    }

    /// <summary>
    /// Evaluates one capability. Never throws: network errors, timeouts, non-success status codes
    /// and malformed bodies all resolve to a denied decision with Source "fail_closed".
    /// </summary>
    public async Task<EntitlementDecision> EvaluateAsync(
        string capabilityKey,
        string? correlationId = null,
        CancellationToken cancellationToken = default)
    {
        string token = this.serviceToken();
        string cacheKey = CacheKeyFor(token, capabilityKey);

        lock (this.cacheLock)
        {
            if (this.cache.TryGetValue(cacheKey, out (EntitlementDecision Decision, DateTimeOffset ExpiresAt) cached)
                && cached.ExpiresAt > this.clock.UtcNow)
            {
                return cached.Decision;
            }

            if (cached.Decision is not null)
            {
                this.cache.Remove(cacheKey);
            }
        }

        try
        {
            using HttpRequestMessage request = new(HttpMethod.Post, "/v1/entitlements/evaluate");
            request.Headers.Accept.ParseAdd("application/json");
            request.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue(
                "Bearer",
                token);
            request.Headers.TryAddWithoutValidation(
                "X-Correlation-ID",
                correlationId ?? this.NewCorrelationId());
            request.Content = JsonContent.Create(new { capabilities = new[] { capabilityKey } });

            using HttpResponseMessage response = await this.httpClient.SendAsync(request, cancellationToken);
            if (!response.IsSuccessStatusCode)
            {
                // 401/403/429/5xx: fail closed, do not cache.
                return Denied(capabilityKey);
            }

            EvaluationResponse? payload = await response.Content
                .ReadFromJsonAsync<EvaluationResponse>(cancellationToken);
            EntitlementDecisionDto? decision = payload?.Decisions?.FirstOrDefault(
                candidate => candidate.CapabilityKey == capabilityKey);
            if (decision is null)
            {
                // Malformed or incomplete response: fail closed, do not cache.
                return Denied(capabilityKey);
            }

            var result = new EntitlementDecision(
                decision.CapabilityKey,
                decision.Allowed,
                decision.Reason ?? string.Empty,
                decision.Source ?? "effective");

            // Kill switch decisions must propagate immediately: never cache them. The API sends
            // source "kill_switch" and reason "kill_switch_active"; either marker is enough.
            if (!IsKillSwitch(result))
            {
                lock (this.cacheLock)
                {
                    this.cache[cacheKey] = (result, this.clock.UtcNow + this.cacheTtl);
                }
            }

            return result;
        }
        catch (Exception exception) when (exception is HttpRequestException
            or TaskCanceledException
            or JsonException
            or NotSupportedException)
        {
            // Network error, timeout or JSON parse failure: fail closed, do not cache.
            return Denied(capabilityKey);
        }
    }

    /// <summary>Drops every cached decision. Useful after a token rotation.</summary>
    public void ClearCache()
    {
        lock (this.cacheLock)
        {
            this.cache.Clear();
        }
    }

    /// <summary>
    /// Overrides the clock used for cache expiry. Intended for tests; production callers never
    /// need it. Passing null restores the system clock.
    /// </summary>
    public void OverrideClock(IEntitlementsClock? clockOverride)
    {
        this.clock = clockOverride ?? SystemEntitlementsClock.Instance;
    }

    private static bool IsKillSwitch(EntitlementDecision decision) =>
        string.Equals(decision.Source, "kill_switch", StringComparison.Ordinal)
        || string.Equals(decision.Reason, "kill_switch_active", StringComparison.Ordinal);

    private static string CacheKeyFor(string token, string capabilityKey) =>
        $"{CacheScopeForToken(token)}\u001f{capabilityKey}";

    private static string CacheScopeForToken(string token)
    {
        string[] parts = token.Split('.');
        if (parts.Length == 3 && string.Equals(parts[0], "v1", StringComparison.Ordinal))
        {
            try
            {
                string base64 = parts[1].Replace('-', '+').Replace('_', '/');
                int padding = (4 - (base64.Length % 4)) % 4;
                byte[] payload = Convert.FromBase64String(base64.PadRight(base64.Length + padding, '='));
                using JsonDocument document = JsonDocument.Parse(payload);
                if (document.RootElement.TryGetProperty("app", out JsonElement app)
                    && app.ValueKind == JsonValueKind.String
                    && document.RootElement.TryGetProperty("tid", out JsonElement tenant)
                    && tenant.ValueKind == JsonValueKind.String)
                {
                    string? appValue = app.GetString();
                    string? tenantValue = tenant.GetString();
                    if (!string.IsNullOrWhiteSpace(appValue) && !string.IsNullOrWhiteSpace(tenantValue))
                    {
                        return $"{appValue}\u0000{tenantValue}";
                    }
                }
            }
            catch (Exception exception) when (
                exception is FormatException or JsonException or ArgumentException)
            {
                // Unreadable payload: fall through to a token-scoped cache key.
            }
        }

        return $"token:{token}";
    }

    private static HttpClient CreateHttpClient(EntitlementsClientOptions options)
    {
        HttpClient client = new()
        {
            BaseAddress = new Uri(options.BaseUrl),
            Timeout = TimeSpan.FromSeconds(options.TimeoutSeconds),
        };
        return client;
    }

    private static EntitlementDecision Denied(string capabilityKey) => new(
        capabilityKey,
        Allowed: false,
        Reason: "Evaluation unavailable; denied by default.",
        Source: "fail_closed");

    private string NewCorrelationId()
    {
        string randomPart = Guid.NewGuid().ToString("N")[..12];
        return $"{this.correlationPrefix}-{randomPart}";
    }

    /// <summary>Disposes the owned HttpClient, if any.</summary>
    public void Dispose()
    {
        if (this.disposeHttpClient)
        {
            this.httpClient.Dispose();
        }
    }

    private sealed record EvaluationResponse(IReadOnlyList<EntitlementDecisionDto>? Decisions);

    private sealed record EntitlementDecisionDto(
        string CapabilityKey,
        bool Allowed,
        string? Reason,
        string? Source);
}
