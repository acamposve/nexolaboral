namespace NexoLaboral.Platform.Api.Domain;

public static class DecisionReasons
{
    public const string Allowed = "allowed";
    public const string KillSwitchActive = "kill_switch_active";
    public const string TenantNotActive = "tenant_not_active";
    public const string PlanMissing = "plan_missing";
    public const string PlanEntitlementMissing = "plan_entitlement_missing";
    public const string TenantEntitlementMissing = "tenant_entitlement_missing";
    public const string TenantEntitlementInactive = "tenant_entitlement_inactive";
    public const string FeatureDefinitionMissing = "feature_definition_missing";
    public const string FeatureDisabled = "feature_disabled";
    public const string EvaluationFactMissing = "evaluation_fact_missing";
}

public sealed record TenantContext(Guid TenantId, string Status, string? PlanCode);

public sealed record CapabilityFacts(
    string CapabilityKey,
    bool FeatureDefined,
    bool DefaultEnabled,
    bool PlanEntitled,
    string? TenantEntitlementStatus,
    DateTimeOffset? TenantEntitlementEffectiveFrom,
    DateTimeOffset? TenantEntitlementExpiresAt,
    bool? TenantFeatureFlagEnabled,
    DateTimeOffset? TenantFeatureFlagEffectiveFrom,
    DateTimeOffset? TenantFeatureFlagExpiresAt,
    bool KillSwitchActive);

public enum EvaluationLoadStatus
{
    Loaded = 1,
    TenantNotFound = 2,
    AppNotMapped = 3,
}

public sealed record EvaluationLoadResult(
    EvaluationLoadStatus Status,
    TenantContext? Tenant,
    IReadOnlyList<CapabilityFacts> Facts);
