namespace NexoLaboral.Platform.Api.Infrastructure;

/// <summary>
/// Stable operation identifiers used for idempotency scoping. Changing one of these values is a
/// breaking change for clients that retry with the same Idempotency-Key.
/// </summary>
public static class AdminIdempotencyOperations
{
    public const string CreateTenant = "tenant.create";
    public const string UpdateTenant = "tenant.update";
    public const string UpsertTenantApp = "tenant_app.upsert";
    public const string UpsertPlan = "plan.upsert";
    public const string UpsertFeature = "feature.upsert";
    public const string SetPlanEntitlement = "plan_entitlement.set";
    public const string UpsertTenantEntitlement = "tenant_entitlement.upsert";
    public const string UpsertTenantFeatureFlag = "tenant_feature_flag.upsert";
    public const string UpsertKillSwitch = "kill_switch.upsert";
}

/// <summary>
/// Everything the admin store needs to make a mutation idempotent. The request hash covers the
/// operation, the resource path and the typed request body; it excludes the actor and correlation
/// because those are part of the idempotency scope or trace metadata.
/// </summary>
public sealed record IdempotencyContext(
    string Operation,
    string ResourceKey,
    string Key,
    string RequestHash,
    string ActorSubject,
    string CorrelationId);

/// <summary>
/// Result of an idempotent administrative mutation. Replayed responses return the original status,
/// body and correlation id without running the mutation again.
/// </summary>
public sealed record AdminWriteResult<T>(
    T Value,
    int StatusCode,
    bool Replayed,
    string CorrelationId);
