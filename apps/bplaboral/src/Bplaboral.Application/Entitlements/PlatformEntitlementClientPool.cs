using System.Collections.Concurrent;

using NexoLaboral.Entitlements.Client;

namespace Bplaboral.Application.Entitlements;

/// <summary>
/// One SDK client per local tenant, so the reference cache is shared across requests for the
/// same tenant and never between tenants. The client resolves the current token on every call,
/// which keeps token rotation compatible with the cache keyed by (app, tenant, capability).
/// </summary>
public sealed class PlatformEntitlementClientPool : IDisposable
{
    private readonly ConcurrentDictionary<long, EntitlementsClient> clients = new();
    private readonly PlatformEntitlementsOptions options;
    private readonly IPlatformServiceTokenProvider tokenProvider;
    private readonly Func<EntitlementsClientOptions, EntitlementsClient> clientFactory;

    public PlatformEntitlementClientPool(
        PlatformEntitlementsOptions options,
        IPlatformServiceTokenProvider tokenProvider,
        Func<EntitlementsClientOptions, EntitlementsClient>? clientFactory = null)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(tokenProvider);

        this.options = options;
        this.tokenProvider = tokenProvider;
        this.clientFactory = clientFactory ?? (clientOptions => new EntitlementsClient(clientOptions));
    }

    public EntitlementsClient GetClient(long tenantId) =>
        this.clients.GetOrAdd(
            tenantId,
            id => this.clientFactory(new EntitlementsClientOptions
            {
                BaseUrl = this.options.BaseUrl,
                ServiceToken = () => this.tokenProvider.GetToken(id) ?? string.Empty,
                CacheTtlSeconds = this.options.CacheTtlSeconds,
                TimeoutSeconds = this.options.TimeoutSeconds,
                CorrelationPrefix = this.options.CorrelationPrefix,
            }));

    public void Dispose()
    {
        foreach (EntitlementsClient client in this.clients.Values)
        {
            client.Dispose();
        }

        this.clients.Clear();
    }
}