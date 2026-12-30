using Microsoft.Extensions.Logging;
using NexoLaboral.Entitlements.Client;

namespace Convenciones.Worker.Platform;

/// <summary>One worker gate decision, including the correlation id sent to the platform.</summary>
public sealed record WorkerGateResult(bool Allowed, string Reason, string Source, string CorrelationId);

/// <summary>The worker asks this gate before every claim; a non-allowed result must not claim.</summary>
public interface IWorkerEntitlementGate
{
    Task<WorkerGateResult> EvaluateAsync(CancellationToken cancellationToken);
}

/// <summary>
/// Gate over the official NexoLaboral.Entitlements.Client package (1.0.0, GitHub Packages). The
/// client supplies the cache scoped by (app, tenant, capability), fail-closed behavior and
/// kill-switch no-cache rule; this gate adds the worker's correlation id, the defensive kill-switch
/// denial and non-secret logs.
/// </summary>
public sealed class PlatformWorkerGate(
    EntitlementsClient client,
    string capabilityKey,
    string correlationPrefix,
    ILogger<PlatformWorkerGate> logger) : IWorkerEntitlementGate, IDisposable
{
    private static readonly TimeSpan DeniedLogInterval = TimeSpan.FromMinutes(1);
    private readonly object logLock = new();
    private string? lastDeniedKey;
    private DateTimeOffset lastDeniedAt;

    public async Task<WorkerGateResult> EvaluateAsync(CancellationToken cancellationToken)
    {
        var correlationId = $"{correlationPrefix}-{Guid.NewGuid():N}";
        EntitlementDecision decision;
        try
        {
            decision = await client
                .EvaluateAsync(capabilityKey, correlationId, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            logger.LogError(
                "Platform entitlement evaluation failed ({ExceptionType}); denying the worker by default.",
                exception.GetType().Name);
            return new WorkerGateResult(
                false,
                "platform_unavailable",
                "fail_closed",
                correlationId);
        }

        // Defense in depth: a kill-switch marker always wins, even if a malformed response carried
        // allowed=true. The reference client already refuses to cache kill-switch decisions.
        var allowed = decision.Allowed && !IsKillSwitch(decision);
        var result = new WorkerGateResult(
            allowed,
            decision.Reason,
            decision.Source,
            correlationId);

        LogDeniedDecision(result);
        return result;
    }

    public void Dispose() => client.Dispose();

    private static bool IsKillSwitch(EntitlementDecision decision) =>
        string.Equals(decision.Source, "kill_switch", StringComparison.Ordinal)
        || string.Equals(decision.Reason, "kill_switch_active", StringComparison.Ordinal);

    private void LogDeniedDecision(WorkerGateResult result)
    {
        if (result.Allowed)
        {
            lock (logLock)
            {
                lastDeniedKey = null;
            }

            return;
        }

        var key = $"{result.Reason}|{result.Source}";
        var now = DateTimeOffset.UtcNow;
        lock (logLock)
        {
            if (string.Equals(lastDeniedKey, key, StringComparison.Ordinal)
                && now - lastDeniedAt < DeniedLogInterval)
            {
                return;
            }

            lastDeniedKey = key;
            lastDeniedAt = now;
        }

        logger.LogWarning(
            "Worker processing gate denied capability {CapabilityKey} (reason {Reason}, source {Source}, correlation {CorrelationId}); no run will be claimed.",
            capabilityKey,
            result.Reason,
            result.Source,
            result.CorrelationId);
    }
}

/// <summary>
/// Explicit fail-closed gate used only if the platform options cannot be constructed. Production
/// validation exits before the host starts when Worker:Enabled=true and the gate is unconfigured.
/// </summary>
public sealed class FailClosedWorkerEntitlementGate(
    ILogger<FailClosedWorkerEntitlementGate> logger) : IWorkerEntitlementGate
{
    public Task<WorkerGateResult> EvaluateAsync(CancellationToken cancellationToken)
    {
        var correlationId = $"conv-worker-not-configured-{Guid.NewGuid():N}";
        logger.LogError(
            "Platform entitlements are not configured; the worker gate denies processing.");
        return Task.FromResult(new WorkerGateResult(
            false,
            "platform_gate_not_configured",
            "fail_closed",
            correlationId));
    }
}
