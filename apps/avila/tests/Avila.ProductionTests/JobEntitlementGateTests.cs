using Avila.Platform.Entitlements;
using Avila.Platform.Jobs;
using Avila.Platform.Outbox;
using Avila.Platform.Tenancy;

namespace Avila.ProductionTests;

/// <summary>
/// Job-boundary gate tests that do not need PostgreSQL: the disabled default allows, the
/// platform gate denies closed and the denial aborts the run before the job executes.
/// </summary>
public sealed class JobEntitlementGateTests
{
    [Fact]
    public async Task Disabled_gate_allows_and_preserves_existing_runner_behaviour()
    {
        var gate = DisabledTenantJobEntitlementGate.Instance;

        var result = await gate.EvaluateAsync(Guid.NewGuid(), OutboxCapabilityMap.OutboxDispatch);

        Assert.True(result.Allowed);
        Assert.Equal("platform_entitlements_disabled", result.Reason);
        Assert.Equal("disabled", result.Source);
    }

    [Fact]
    public async Task Platform_gate_denial_stops_the_job_before_execution()
    {
        var runner = new TenantJobRunner(
            new ThrowingUnitOfWorkFactory(),
            "Host=localhost;Database=unused",
            entitlementGate: new StaticJobGate(allowed: false, "kill_switch_active", "kill_switch"));

        // The gate denies, so the runner must throw before the factory opens a UoW; if the
        // factory were reached, its InvalidOperationException would surface instead.
        var exception = await Assert.ThrowsAsync<JobEntitlementDeniedException>(
            () => runner.RunAsync(Guid.NewGuid(), new OutboxDispatchJob(new OutboxWriter())));

        Assert.Equal("avila.outbox.dispatch", exception.CapabilityKey);
        Assert.Equal("kill_switch_active", exception.GateResult.Reason);
    }

    [Fact]
    public async Task Unmapped_job_types_are_not_gated()
    {
        var runner = new TenantJobRunner(
            new ThrowingUnitOfWorkFactory(),
            "Host=localhost;Database=unused",
            entitlementGate: new StaticJobGate(allowed: false, "kill_switch_active", "kill_switch"));

        // A job without a mapped capability is not gated; the runner proceeds to open a UoW,
        // which fails here because the factory throws - proving the gate was not consulted.
        await Assert.ThrowsAsync<InvalidOperationException>(
            () => runner.RunAsync(Guid.NewGuid(), new UnmappedJob()));
    }

    private sealed class UnmappedJob : ITenantJob
    {
        public Task ExecuteAsync(IUnitOfWork unitOfWork, CancellationToken cancellationToken = default) =>
            Task.CompletedTask;
    }

    private sealed class StaticJobGate(bool allowed, string reason, string source)
        : ITenantJobEntitlementGate
    {
        public Task<CommandGuardResult> EvaluateAsync(
            Guid tenantId,
            string capabilityKey,
            string? correlationId = null,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(new CommandGuardResult(allowed, reason, source, "test"));
    }

    private sealed class ThrowingUnitOfWorkFactory : IUnitOfWorkFactory
    {
        public Task<IUnitOfWork> BeginAsync(
            string connectionString,
            Guid tenantId,
            CancellationToken cancellationToken = default) =>
            throw new InvalidOperationException("UoW must not be opened when the gate denies");
    }
}
