using NexoLaboral.Entitlements.Client;

namespace Avila.Platform.Entitlements;

/// <summary>Abstraction over the SDK client so tests can stub the transport.</summary>
public interface IPlatformEntitlementClient : IDisposable
{
    Task<EntitlementDecision> EvaluateAsync(
        string capabilityKey,
        string? correlationId = null,
        CancellationToken cancellationToken = default);
}

/// <summary>
/// Wraps the official <see cref="EntitlementsClient"/> package behind the testable interface. The
/// SDK client supplies the cache scoped by (app, tenant, capability), fail-closed behavior and the
/// kill-switch no-cache rule.
/// </summary>
public sealed class SdkEntitlementsClientAdapter : IPlatformEntitlementClient
{
    private readonly EntitlementsClient client;

    public SdkEntitlementsClientAdapter(EntitlementsClient client)
    {
        this.client = client;
    }

    public Task<EntitlementDecision> EvaluateAsync(
        string capabilityKey,
        string? correlationId = null,
        CancellationToken cancellationToken = default) =>
        this.client.EvaluateAsync(capabilityKey, correlationId, cancellationToken);

    public void Dispose() => this.client.Dispose();
}

/// <summary>
/// One SDK client for the process, so the reference cache is shared across requests for the same
/// (app, tenant, capability) scope encoded in the current service token. The client resolves the
/// token on every call, which keeps token rotation compatible with the cache key.
/// </summary>
public sealed class PlatformEntitlementClientPool : IDisposable
{
    private readonly PlatformEntitlementsOptions options;
    private readonly IPlatformServiceTokenProvider tokenProvider;
    private readonly Func<EntitlementsClientOptions, IPlatformEntitlementClient> clientFactory;
    private IPlatformEntitlementClient? client;

    public PlatformEntitlementClientPool(
        PlatformEntitlementsOptions options,
        IPlatformServiceTokenProvider tokenProvider,
        Func<EntitlementsClientOptions, IPlatformEntitlementClient>? clientFactory = null)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(tokenProvider);

        this.options = options;
        this.tokenProvider = tokenProvider;
        this.clientFactory = clientFactory ?? (clientOptions =>
            new SdkEntitlementsClientAdapter(new EntitlementsClient(clientOptions)));
    }

    public IPlatformEntitlementClient GetClient() =>
        this.client ??= this.clientFactory(new EntitlementsClientOptions
        {
            BaseUrl = this.options.BaseUrl,
            ServiceToken = this.tokenProvider.GetToken,
            CacheTtlSeconds = this.options.CacheTtlSeconds,
            TimeoutSeconds = this.options.TimeoutSeconds,
            CorrelationPrefix = this.options.CorrelationPrefix,
        });

    public void Dispose() => this.client?.Dispose();
}
