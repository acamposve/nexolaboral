using NexoLaboral.Platform.Api.Contracts;
using NexoLaboral.Platform.Api.Infrastructure;
using NexoLaboral.Platform.Api.Security;

namespace NexoLaboral.Platform.Api.Endpoints;

public static class AdminEndpoints
{
    public static IEndpointRouteBuilder MapAdminEndpoints(this IEndpointRouteBuilder endpoints)
    {
        RouteGroupBuilder admin = endpoints.MapGroup("/v1/admin")
            .RequireAuthorization(PlatformPolicies.Admin)
            .WithTags("Admin");

        admin.MapGet("/tenants", ListTenantsAsync)
            .WithName("AdminListTenants");
        admin.MapGet("/apps", ListAppsAsync)
            .WithName("AdminListApps");
        admin.MapGet("/kill-switches", ListKillSwitchesAsync)
            .WithName("AdminListKillSwitches");
        admin.MapGet("/tenants/{tenantId:guid}/features", ListTenantFeaturesAsync)
            .WithName("AdminListTenantFeatures");

        admin.MapPost("/tenants", CreateTenantAsync)
            .WithName("AdminCreateTenant");
        admin.MapPatch("/tenants/{tenantId:guid}", UpdateTenantAsync)
            .WithName("AdminUpdateTenant");
        admin.MapPut("/tenants/{tenantId:guid}/apps/{appKey}", UpsertTenantAppAsync)
            .WithName("AdminUpsertTenantApp");
        admin.MapPost("/plans", UpsertPlanAsync)
            .WithName("AdminUpsertPlan");
        admin.MapPost("/features", UpsertFeatureAsync)
            .WithName("AdminUpsertFeature");
        admin.MapPut("/plans/{planCode}/entitlements/{capabilityKey}", SetPlanEntitlementAsync)
            .WithName("AdminSetPlanEntitlement");
        admin.MapPut("/tenants/{tenantId:guid}/entitlements/{capabilityKey}", UpsertTenantEntitlementAsync)
            .WithName("AdminUpsertTenantEntitlement");
        admin.MapPut("/tenants/{tenantId:guid}/flags/{featureKey}", UpsertTenantFeatureFlagAsync)
            .WithName("AdminUpsertTenantFeatureFlag");
        admin.MapPut("/kill-switches/{key}", UpsertKillSwitchAsync)
            .WithName("AdminUpsertKillSwitch");

        return endpoints;
    }

    private static Task<IResult> ListTenantsAsync(
        PlatformAdminStore store,
        ILogger<PlatformAdminStore> logger,
        CancellationToken cancellationToken) =>
        AdminEndpointHelpers.ExecuteAsync(
            async () => Results.Ok(await store.ListTenantsAsync(cancellationToken)),
            logger);

    private static Task<IResult> ListAppsAsync(
        PlatformAdminStore store,
        ILogger<PlatformAdminStore> logger,
        CancellationToken cancellationToken) =>
        AdminEndpointHelpers.ExecuteAsync(
            async () => Results.Ok(await store.ListAppsAsync(cancellationToken)),
            logger);

    private static Task<IResult> ListKillSwitchesAsync(
        PlatformAdminStore store,
        ILogger<PlatformAdminStore> logger,
        CancellationToken cancellationToken) =>
        AdminEndpointHelpers.ExecuteAsync(
            async () => Results.Ok(await store.ListKillSwitchesAsync(cancellationToken)),
            logger);

    private static Task<IResult> ListTenantFeaturesAsync(
        Guid tenantId,
        PlatformAdminStore store,
        ILogger<PlatformAdminStore> logger,
        CancellationToken cancellationToken) =>
        AdminEndpointHelpers.ExecuteAsync(
            async () => Results.Ok(await store.ListTenantFeaturesAsync(tenantId, cancellationToken)),
            logger);

    private static Task<IResult> CreateTenantAsync(
        HttpContext context,
        CreateTenantRequest request,
        PlatformAdminStore store,
        ILogger<PlatformAdminStore> logger,
        CancellationToken cancellationToken) =>
        AdminEndpointHelpers.ExecuteAsync(
            async () =>
            {
                string actor = AdminEndpointHelpers.RequireActorSubject(context);
                string correlationId = AdminEndpointHelpers.CorrelationId(context);
                AdminTenantDto tenant = await store.CreateTenantAsync(
                    request,
                    actor,
                    correlationId,
                    cancellationToken);
                return Results.Created($"/v1/admin/tenants/{tenant.Id}", tenant);
            },
            logger);

    private static Task<IResult> UpdateTenantAsync(
        Guid tenantId,
        HttpContext context,
        UpdateTenantRequest request,
        PlatformAdminStore store,
        ILogger<PlatformAdminStore> logger,
        CancellationToken cancellationToken) =>
        AdminEndpointHelpers.ExecuteAsync(
            async () =>
            {
                string actor = AdminEndpointHelpers.RequireActorSubject(context);
                string correlationId = AdminEndpointHelpers.CorrelationId(context);
                AdminTenantDto tenant = await store.UpdateTenantAsync(
                    tenantId,
                    request,
                    actor,
                    correlationId,
                    cancellationToken);
                return Results.Ok(tenant);
            },
            logger);

    private static Task<IResult> UpsertTenantAppAsync(
        Guid tenantId,
        string appKey,
        HttpContext context,
        UpsertTenantAppRequest request,
        PlatformAdminStore store,
        ILogger<PlatformAdminStore> logger,
        CancellationToken cancellationToken) =>
        AdminEndpointHelpers.ExecuteAsync(
            async () =>
            {
                string actor = AdminEndpointHelpers.RequireActorSubject(context);
                string correlationId = AdminEndpointHelpers.CorrelationId(context);
                AdminTenantAppDto mapping = await store.UpsertTenantAppAsync(
                    tenantId,
                    appKey,
                    request,
                    actor,
                    correlationId,
                    cancellationToken);
                return Results.Ok(mapping);
            },
            logger);

    private static Task<IResult> UpsertPlanAsync(
        HttpContext context,
        UpsertPlanRequest request,
        PlatformAdminStore store,
        ILogger<PlatformAdminStore> logger,
        CancellationToken cancellationToken) =>
        AdminEndpointHelpers.ExecuteAsync(
            async () =>
            {
                string actor = AdminEndpointHelpers.RequireActorSubject(context);
                string correlationId = AdminEndpointHelpers.CorrelationId(context);
                AdminPlanDto plan = await store.UpsertPlanAsync(
                    request,
                    actor,
                    correlationId,
                    cancellationToken);
                return Results.Ok(plan);
            },
            logger);

    private static Task<IResult> UpsertFeatureAsync(
        HttpContext context,
        UpsertFeatureRequest request,
        PlatformAdminStore store,
        ILogger<PlatformAdminStore> logger,
        CancellationToken cancellationToken) =>
        AdminEndpointHelpers.ExecuteAsync(
            async () =>
            {
                string actor = AdminEndpointHelpers.RequireActorSubject(context);
                string correlationId = AdminEndpointHelpers.CorrelationId(context);
                AdminFeatureDefinitionDto feature = await store.UpsertFeatureAsync(
                    request,
                    actor,
                    correlationId,
                    cancellationToken);
                return Results.Ok(feature);
            },
            logger);

    private static Task<IResult> SetPlanEntitlementAsync(
        string planCode,
        string capabilityKey,
        HttpContext context,
        SetPlanEntitlementRequest request,
        PlatformAdminStore store,
        ILogger<PlatformAdminStore> logger,
        CancellationToken cancellationToken) =>
        AdminEndpointHelpers.ExecuteAsync(
            async () =>
            {
                string actor = AdminEndpointHelpers.RequireActorSubject(context);
                string correlationId = AdminEndpointHelpers.CorrelationId(context);
                AdminPlanEntitlementDto entitlement = await store.SetPlanEntitlementAsync(
                    planCode,
                    capabilityKey,
                    request,
                    actor,
                    correlationId,
                    cancellationToken);
                return Results.Ok(entitlement);
            },
            logger);

    private static Task<IResult> UpsertTenantEntitlementAsync(
        Guid tenantId,
        string capabilityKey,
        HttpContext context,
        UpsertTenantEntitlementRequest request,
        PlatformAdminStore store,
        ILogger<PlatformAdminStore> logger,
        CancellationToken cancellationToken) =>
        AdminEndpointHelpers.ExecuteAsync(
            async () =>
            {
                string actor = AdminEndpointHelpers.RequireActorSubject(context);
                string correlationId = AdminEndpointHelpers.CorrelationId(context);
                AdminTenantEntitlementDto entitlement = await store.UpsertTenantEntitlementAsync(
                    tenantId,
                    capabilityKey,
                    request,
                    actor,
                    correlationId,
                    cancellationToken);
                return Results.Ok(entitlement);
            },
            logger);

    private static Task<IResult> UpsertTenantFeatureFlagAsync(
        Guid tenantId,
        string featureKey,
        HttpContext context,
        UpsertTenantFeatureFlagRequest request,
        PlatformAdminStore store,
        ILogger<PlatformAdminStore> logger,
        CancellationToken cancellationToken) =>
        AdminEndpointHelpers.ExecuteAsync(
            async () =>
            {
                string actor = AdminEndpointHelpers.RequireActorSubject(context);
                string correlationId = AdminEndpointHelpers.CorrelationId(context);
                AdminTenantFeatureFlagDto flag = await store.UpsertTenantFeatureFlagAsync(
                    tenantId,
                    featureKey,
                    request,
                    actor,
                    correlationId,
                    cancellationToken);
                return Results.Ok(flag);
            },
            logger);

    private static Task<IResult> UpsertKillSwitchAsync(
        string key,
        HttpContext context,
        UpsertKillSwitchRequest request,
        PlatformAdminStore store,
        ILogger<PlatformAdminStore> logger,
        CancellationToken cancellationToken) =>
        AdminEndpointHelpers.ExecuteAsync(
            async () =>
            {
                string actor = AdminEndpointHelpers.RequireActorSubject(context);
                string correlationId = AdminEndpointHelpers.CorrelationId(context);
                AdminKillSwitchDto killSwitch = await store.UpsertKillSwitchAsync(
                    key,
                    request,
                    actor,
                    correlationId,
                    cancellationToken);
                return Results.Ok(killSwitch);
            },
            logger);
}
