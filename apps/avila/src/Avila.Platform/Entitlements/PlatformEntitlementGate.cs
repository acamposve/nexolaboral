using NexoLaboral.Entitlements.Client;

namespace Avila.Platform.Entitlements;

/// <summary>
/// The single authorization point for NexoLaboral platform entitlements. Implementations deny by
/// default: any local failure, incomplete configuration, kill switch or platform error resolves
/// to a denied decision and the caller must not execute the guarded command.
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
/// The configuration is optional and disabled by default. It validates the capability's app
/// prefix, resolves the service token on every evaluation and returns a fail-closed decision on
/// any local or network failure. The tenant identity lives in the signed service token; it is
/// never accepted from a request field.
/// </summary>
public sealed class PlatformEntitlementGate(
    PlatformEntitlementsOptions options,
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

        if (string.IsNullOrWhiteSpace(tokenProvider.GetToken()))
        {
            return Denied(capabilityKey, "service_token_not_configured");
        }

        string effectiveCorrelationId = string.IsNullOrWhiteSpace(correlationId)
            ? $"{options.CorrelationPrefix}-{Guid.NewGuid():N}"
            : correlationId;

        EntitlementDecision decision = await clients
            .GetClient()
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
