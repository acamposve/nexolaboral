using Bplaboral.Application.Entitlements;

using Microsoft.Extensions.Options;

namespace Bplaboral.Web.Configuration;

/// <summary>
/// Composition for the optional NexoLaboral entitlements gate. The dependency is registered
/// unconditionally but stays disabled and fail-closed until the operator supplies a base URL and
/// at least one per-tenant service token. A half-configured enabled section fails startup.
/// </summary>
public static class PlatformEntitlementsServiceCollectionExtensions
{
    public const string IncompleteConfiguration = "CONFIG_PLATFORM_ENTITLEMENTS_INCOMPLETE";

    public static IServiceCollection AddBplaboralPlatformEntitlements(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        services
            .AddOptions<PlatformEntitlementsOptions>()
            .Bind(configuration.GetSection(PlatformEntitlementsOptions.SectionName))
            .Validate(
                options => !options.Enabled || options.IsConfigured,
                IncompleteConfiguration)
            .ValidateOnStart();

        services.AddSingleton(serviceProvider =>
            serviceProvider.GetRequiredService<IOptions<PlatformEntitlementsOptions>>().Value);
        services.AddSingleton<IPlatformServiceTokenProvider, ConfiguredPlatformServiceTokenProvider>();
        services.AddSingleton<PlatformEntitlementClientPool>();
        services.AddScoped<IPlatformEntitlementGate, PlatformEntitlementGate>();

        return services;
    }
}