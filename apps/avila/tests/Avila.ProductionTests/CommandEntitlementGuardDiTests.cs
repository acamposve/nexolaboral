using Avila.Api.Tenancy;
using Avila.Platform.Entitlements;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Avila.ProductionTests;

/// <summary>
/// DI resolution tests for the command entitlement guard (docs/platform-entitlements.md, runbook
/// §6 of nexolaboral-platform): with Platform:Entitlements:Enabled=true the container must
/// register and use PlatformCommandEntitlementGuard (fail-closed); DisabledCommandEntitlementGuard
/// applies only when the integration is disabled. These tests exercise the real registration
/// (AddAvilaPlatformEntitlements) without PostgreSQL or a running API.
/// </summary>
public sealed class CommandEntitlementGuardDiTests
{
    private const string Capability = "avila.sales.command";

    [Fact]
    public async Task Enabled_true_resolves_the_platform_guard_and_denies_closed_on_failure()
    {
        using var provider = BuildProvider(("Platform:Entitlements:Enabled", "true"));

        var guard = provider.GetRequiredService<ICommandEntitlementGuard>();

        // The disabled guard must never be active while the integration is enabled.
        Assert.IsType<PlatformCommandEntitlementGuard>(guard);
        Assert.IsNotType<DisabledCommandEntitlementGuard>(guard);

        // Fail-closed behaviour: with the platform unreachable, the guard denies instead of
        // falling back to the permissive disabled guard.
        var result = await guard.EvaluateAsync(Guid.NewGuid(), Capability);

        Assert.False(result.Allowed);
        Assert.Equal("fail_closed", result.Source);
        Assert.NotEqual("disabled", result.Source);
    }

    [Fact]
    public async Task Enabled_false_resolves_the_disabled_guard_only()
    {
        using var provider = BuildProvider(("Platform:Entitlements:Enabled", "false"));

        var guard = provider.GetRequiredService<ICommandEntitlementGuard>();

        Assert.Same(DisabledCommandEntitlementGuard.Instance, guard);

        var result = await guard.EvaluateAsync(Guid.NewGuid(), Capability);

        // Pre-F1 behaviour is preserved only in the disabled case: allow with source "disabled".
        Assert.True(result.Allowed);
        Assert.Equal("platform_entitlements_disabled", result.Reason);
        Assert.Equal("disabled", result.Source);
    }

    [Fact]
    public void Missing_enabled_flag_defaults_to_the_disabled_guard()
    {
        // No Platform:Entitlements configuration at all: the default must stay permissive-disabled,
        // never fail the startup of deployments without the integration.
        using var provider = BuildProvider();

        var guard = provider.GetRequiredService<ICommandEntitlementGuard>();

        Assert.Same(DisabledCommandEntitlementGuard.Instance, guard);
    }

    private static ServiceProvider BuildProvider(params (string Key, string Value)[] settings)
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(settings.Select(pair =>
                new KeyValuePair<string, string?>(pair.Key, pair.Value)))
            .Build();

        var services = new ServiceCollection();
        services.AddSingleton<IConfiguration>(configuration);
        services.AddAvilaPlatformEntitlements();
        return services.BuildServiceProvider();
    }
}
