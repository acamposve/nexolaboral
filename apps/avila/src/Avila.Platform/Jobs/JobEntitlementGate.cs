using Avila.Platform.Entitlements;
using Avila.Platform.Outbox;
using Avila.Platform.Tenancy;

namespace Avila.Platform.Jobs;

/// <summary>
/// Optional remote gate for tenant jobs (outbox consumers and other background work). It is
/// disabled by default: with Platform:Entitlements:Enabled=false the runner keeps its existing
/// behaviour. When enabled, every job run evaluates the capability mapped from the event type
/// before the job executes and fails closed on denial, kill switch or incomplete configuration.
/// </summary>
public interface ITenantJobEntitlementGate
{
    Task<CommandGuardResult> EvaluateAsync(
        Guid tenantId,
        string capabilityKey,
        string? correlationId = null,
        CancellationToken cancellationToken = default);
}

/// <summary>
/// Gate over the platform command guard for the job boundary. The tenant id is explicit at the
/// job boundary (never ambient state); the capability is derived from the job type.
/// </summary>
public sealed class PlatformTenantJobEntitlementGate(ICommandEntitlementGuard guard)
    : ITenantJobEntitlementGate
{
    public Task<CommandGuardResult> EvaluateAsync(
        Guid tenantId,
        string capabilityKey,
        string? correlationId = null,
        CancellationToken cancellationToken = default) =>
        guard.EvaluateAsync(tenantId, capabilityKey, correlationId, cancellationToken);
}

/// <summary>
/// Explicit allow gate used when the platform integration is disabled. It preserves the
/// pre-F1 behaviour of the job runner; the platform gate replaces it only when
/// Platform:Entitlements:Enabled=true.
/// </summary>
public sealed class DisabledTenantJobEntitlementGate : ITenantJobEntitlementGate
{
    public static readonly DisabledTenantJobEntitlementGate Instance = new();

    public Task<CommandGuardResult> EvaluateAsync(
        Guid tenantId,
        string capabilityKey,
        string? correlationId = null,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(new CommandGuardResult(
            true,
            "platform_entitlements_disabled",
            "disabled",
            correlationId ?? $"avila-job-{Guid.NewGuid():N}"));
}

/// <summary>
/// Maps outbox event types to avila.* capabilities. Deliberately explicit: an unmapped event
/// type is not gated rather than guessed.
/// </summary>
public static class OutboxCapabilityMap
{
    public const string OutboxDispatch = "avila.outbox.dispatch";

    /// <summary>
    /// Resolves the capability for a job. Outbox dispatch jobs map to avila.outbox.dispatch;
    /// other job types are not gated until a capability is defined for them.
    /// </summary>
    public static string? Resolve(ITenantJob job) =>
        job is OutboxDispatchJob ? OutboxDispatch : null;
}

/// <summary>
/// Marker job for outbox dispatch. The outbox is consumed by idempotent commands today
/// (ADR-009); this job type exists so a future worker can claim dispatch work behind the
/// platform gate without changing the command contract.
/// </summary>
public sealed class OutboxDispatchJob : ITenantJob
{
    private readonly OutboxWriter _outboxWriter;

    public OutboxDispatchJob(OutboxWriter outboxWriter)
    {
        _outboxWriter = outboxWriter;
    }

    /// <summary>Event types this job is allowed to dispatch; empty means all.</summary>
    public IReadOnlyList<string> EventTypes { get; init; } = [];

    public async Task ExecuteAsync(IUnitOfWork unitOfWork, CancellationToken cancellationToken = default)
    {
        // Dispatch is a future worker concern (ADR-009 keeps posting synchronous). The job
        // exists so the gate has a concrete enforcement point; it performs no writes itself
        // until a dispatch implementation is decided (R2-12).
        await Task.CompletedTask;
    }
}

/// <summary>
/// Thrown when the platform entitlement gate denies a job. The runner rolls the tenant
/// transaction back; no write from the job survives.
/// </summary>
public sealed class JobEntitlementDeniedException(
    string capabilityKey,
    CommandGuardResult gateResult)
    : InvalidOperationException(
        $"Job denied by the platform entitlement gate (capability {capabilityKey}, " +
        $"reason {gateResult.Reason}, source {gateResult.Source}, correlation {gateResult.CorrelationId}).")
{
    public string CapabilityKey { get; } = capabilityKey;

    public CommandGuardResult GateResult { get; } = gateResult;
}
