using Convenciones.Worker.Platform;

namespace Convenciones.IntegrationTests;

/// <summary>
/// Gate doubles for worker lifecycle tests. The real worker composition always gets the platform
/// gate from Program; these tests isolate the queue/lease/deadline behavior behind an explicit
/// allow or deny decision.
/// </summary>
internal static class WorkerGateStubs
{
    public static IWorkerEntitlementGate AllowAll { get; } = new StaticGate(
        new WorkerGateResult(true, "allowed", "effective", "test-allow"));

    public static IWorkerEntitlementGate DenyAll(
        string reason = "kill_switch_active",
        string source = "kill_switch",
        string correlationId = "test-deny") =>
        new StaticGate(new WorkerGateResult(false, reason, source, correlationId));

    private sealed class StaticGate(WorkerGateResult result) : IWorkerEntitlementGate
    {
        public Task<WorkerGateResult> EvaluateAsync(CancellationToken cancellationToken) =>
            Task.FromResult(result);
    }
}
