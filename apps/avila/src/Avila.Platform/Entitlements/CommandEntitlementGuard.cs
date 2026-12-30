using Avila.Platform.Tenancy;

using NexoLaboral.Entitlements.Client;

namespace Avila.Platform.Entitlements;

/// <summary>
/// One command-guard decision, including the correlation id sent to the platform.
/// </summary>
public sealed record CommandGuardResult(bool Allowed, string Reason, string Source, string CorrelationId);

/// <summary>
/// Evaluates the platform capability for a command entry point. A non-allowed result must stop
/// the command before any write happens. The tenant identity is server-resolved (the session
/// principal validated by the API); it is never read from a request field.
/// </summary>
public interface ICommandEntitlementGuard
{
    Task<CommandGuardResult> EvaluateAsync(
        Guid tenantId,
        string capabilityKey,
        string? correlationId = null,
        CancellationToken cancellationToken = default);
}

/// <summary>
/// Command guard over the platform entitlement gate. It maps the server-resolved tenant to the
/// capability key, propagates the request correlation id and denies closed on any failure,
/// kill switch or incomplete configuration.
/// </summary>
public sealed class PlatformCommandEntitlementGuard(
    IPlatformEntitlementGate gate,
    string correlationPrefix) : ICommandEntitlementGuard
{
    public async Task<CommandGuardResult> EvaluateAsync(
        Guid tenantId,
        string capabilityKey,
        string? correlationId = null,
        CancellationToken cancellationToken = default)
    {
        if (tenantId == Guid.Empty)
        {
            return new CommandGuardResult(
                false,
                "tenant_not_resolved",
                "fail_closed",
                correlationId ?? $"{correlationPrefix}-no-tenant-{Guid.NewGuid():N}");
        }

        string effectiveCorrelationId = string.IsNullOrWhiteSpace(correlationId)
            ? $"{correlationPrefix}-{Guid.NewGuid():N}"
            : correlationId;

        EntitlementDecision decision = await gate
            .EvaluateAsync(capabilityKey, effectiveCorrelationId, cancellationToken)
            .ConfigureAwait(false);

        return new CommandGuardResult(
            decision.Allowed,
            decision.Reason,
            decision.Source,
            effectiveCorrelationId);
    }
}

/// <summary>
/// Explicit fail-closed guard used when the platform integration is enabled but the platform
/// itself denies, errors or is in kill switch. It never allows a command on failure.
/// </summary>
public sealed class FailClosedCommandEntitlementGuard : ICommandEntitlementGuard
{
    public static readonly FailClosedCommandEntitlementGuard Instance = new();

    public Task<CommandGuardResult> EvaluateAsync(
        Guid tenantId,
        string capabilityKey,
        string? correlationId = null,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(new CommandGuardResult(
            false,
            "platform_gate_not_configured",
            "fail_closed",
            correlationId ?? $"avila-guard-{Guid.NewGuid():N}"));
}

/// <summary>
/// Explicit allow guard used when the platform integration is disabled (no stage token yet).
/// It preserves the pre-F1 behaviour: commands are not evaluated against the platform and the
/// existing authorization rules apply. The platform guard replaces it only when
/// Platform:Entitlements:Enabled=true.
/// </summary>
public sealed class DisabledCommandEntitlementGuard : ICommandEntitlementGuard
{
    public static readonly DisabledCommandEntitlementGuard Instance = new();

    public Task<CommandGuardResult> EvaluateAsync(
        Guid tenantId,
        string capabilityKey,
        string? correlationId = null,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(new CommandGuardResult(
            true,
            "platform_entitlements_disabled",
            "disabled",
            correlationId ?? $"avila-guard-{Guid.NewGuid():N}"));
}
