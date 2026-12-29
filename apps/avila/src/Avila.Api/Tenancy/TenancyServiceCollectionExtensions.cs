using Avila.Platform.Authorization;
using Avila.Platform.Entitlements;
using Avila.Platform.Lifecycle;
using Avila.Platform.Persistence;
using Avila.Platform.Tenancy;

namespace Avila.Api.Tenancy;

public static class TenancyServiceCollectionExtensions
{
    public static IServiceCollection AddAvilaTenancy(this IServiceCollection services)
    {
        services.AddSingleton<IUnitOfWorkFactory, TenantUnitOfWorkFactory>();
        services.AddSingleton(provider =>
        {
            var configuration = provider.GetRequiredService<IConfiguration>();
            var connectionString = configuration.GetConnectionString("Avila") ?? string.Empty;
            return new SecurityAuditWriter(new TenantUnitOfWorkFactory(), connectionString);
        });
        services.AddScoped<AuthorizationService>();
        services.AddScoped<TenantAccessGuard>();
        services.AddScoped<ITenantContext, TenantContext>();
        services.AddScoped<TenantSettingsBackfill>();
        services.AddAvilaPlatformEntitlements();
        return services;
    }

    /// <summary>
    /// Optional NexoLaboral entitlements integration. Registered unconditionally but disabled
    /// and fail-closed until the operator supplies Platform:Entitlements configuration.
    /// </summary>
    public static IServiceCollection AddAvilaPlatformEntitlements(this IServiceCollection services)
    {
        services.AddSingleton<PlatformEntitlementsOptions>(serviceProvider =>
        {
            var configuration = serviceProvider.GetRequiredService<IConfiguration>();
            var section = configuration.GetSection(PlatformEntitlementsOptions.SectionName);
            return PlatformEntitlementsOptionsFactory.From(
                section["BaseUrl"],
                section["AppKey"],
                section["ServiceToken"],
                section["ServiceTokenFile"],
                section["CacheTtlSeconds"],
                section["TimeoutSeconds"],
                section["CorrelationPrefix"],
                enabled: string.Equals(section["Enabled"], "true", StringComparison.OrdinalIgnoreCase));
        });
        services.AddSingleton<PlatformServiceTokenProvider>();
        services.AddSingleton<IPlatformServiceTokenProvider>(serviceProvider =>
            serviceProvider.GetRequiredService<PlatformServiceTokenProvider>());
        services.AddSingleton<PlatformEntitlementClientPool>();
        services.AddSingleton<IPlatformEntitlementGate, PlatformEntitlementGate>();
        services.AddSingleton(CommandCapabilityMap.Default);
        services.AddSingleton<ICommandEntitlementGuard>(serviceProvider =>
        {
            var gate = serviceProvider.GetRequiredService<IPlatformEntitlementGate>();
            if (gate.IsEnabled)
            {
                return new PlatformCommandEntitlementGuard(gate, "avila");
            }

            return FailClosedCommandEntitlementGuard.Instance;
        });
        return services;
    }
}

public static class TenancyApplicationBuilderExtensions
{
    public static IApplicationBuilder UseTenantUnitOfWork(this IApplicationBuilder app)
        => app.UseMiddleware<TenantUnitOfWorkMiddleware>();
}
