using Bplaboral.Application.Tenancy;
using Bplaboral.Domain.Tenancy;

using NexoLaboral.Entitlements.Client;

namespace Bplaboral.Application.Entitlements;

/// <summary>
/// The single authorization point for platform entitlements. Implementations resolve the tenant
/// from the server-side <see cref="ITenantContextAccessor"/>, never from a request field, and
/// deny by default.
/// </summary>
public interface IPlatformEntitlementGate
{
    bool IsEnabled { get; }

    Task<EntitlementDecision> EvaluateAsync(
        string capabilityKey,
        string? correlationId = null,
        CancellationToken cancellationToken = default);
}

/// <summary>
/// F1 gate over the official NexoLaboral.Entitlements.Client package (1.0.0, GitHub Packages).
/// The configuration is optional and disabled by default. It maps the current customer tenant to
/// that tenant's service token, validates the capability's app prefix, and returns a fail-closed
/// decision on any local or network failure.
/// </summary>
public sealed class PlatformEntitlementGate(
    PlatformEntitlementsOptions options,
    ITenantContextAccessor tenantContextAccessor,
    IPlatformServiceTokenProvider tokenProvider,
    PlatformEntitlementClientPool clients) : IPlatformEntitlementGate
{
    public bool IsEnabled => options.Enabled;

    public async Task<EntitlementDecision> EvaluateAsync(
        string capabilityKey,
        string? correlationId = null,
        CancellationToken cancellationToken = default)
    {
        if (!options.Enabled)
        {
            return Denied(capabilityKey, "platform_entitlements_disabled");
        }

        if (string.IsNullOrWhiteSpace(options.AppKey)
            || string.IsNullOrWhiteSpace(capabilityKey)
            || !capabilityKey.StartsWith($"{options.AppKey}.", StringComparison.Ordinal))
        {
            return Denied(capabilityKey, "capability_not_for_app");
        }

        ITenantContext tenant = tenantContextAccessor.Current;
        if (!tenant.IsAuthenticated
            || tenant.TenantId is not long tenantId
            || tenantId <= 0
            || tenant.Kind != TenantKind.Customer)
        {
            return Denied(capabilityKey, "tenant_not_resolved");
        }

        if (string.IsNullOrWhiteSpace(tokenProvider.GetToken(tenantId)))
        {
            return Denied(capabilityKey, "tenant_service_token_not_configured");
        }

        string effectiveCorrelationId = string.IsNullOrWhiteSpace(correlationId)
            ? $"{options.CorrelationPrefix}-{Guid.NewGuid():N}"
            : correlationId;

        EntitlementDecision decision = await clients
            .GetClient(tenantId)
            .EvaluateAsync(capabilityKey, effectiveCorrelationId, cancellationToken)
            .ConfigureAwait(false);

        // Defense in depth: the kill-switch marker always wins, even if a malformed response
        // carried allowed=true. The reference client already refuses to cache it.
        return IsKillSwitch(decision)
            ? decision with { Allowed = false }
            : decision;
    }

    private static bool IsKillSwitch(EntitlementDecision decision) =>
        string.Equals(decision.Source, "kill_switch", StringComparison.Ordinal)
        || string.Equals(decision.Reason, "kill_switch_active", StringComparison.Ordinal);

    private static EntitlementDecision Denied(string capabilityKey, string reason) =>
        new(capabilityKey, Allowed: false, reason, Source: "fail_closed");
}