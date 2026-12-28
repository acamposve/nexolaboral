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
    public const string FeatureAppMismatch = "feature_app_mismatch";
    public const string FeatureDisabled = "feature_disabled";
    public const string EvaluationFactMissing = "evaluation_fact_missing";
}

/// <summary>
/// Stable source names returned alongside each decision. They tell a client why the decision won
/// and let SDKs recognize kill-switch decisions without parsing free text.
/// </summary>
public static class DecisionSources
{
    public const string Effective = "effective";
    public const string KillSwitch = "kill_switch";
    public const string TenantStatus = "tenant_status";
    public const string Plan = "plan";
    public const string PlanEntitlement = "plan_entitlement";
    public const string TenantEntitlement = "tenant_entitlement";
    public const string FeatureDefinition = "feature_definition";
    public const string FeatureFlag = "feature_flag";
    public const string Evaluation = "evaluation";

    public static string For(string reason) =>
        reason switch
        {
            DecisionReasons.Allowed => Effective,
            DecisionReasons.KillSwitchActive => KillSwitch,
            DecisionReasons.TenantNotActive => TenantStatus,
            DecisionReasons.PlanMissing => Plan,
            DecisionReasons.PlanEntitlementMissing => PlanEntitlement,
            DecisionReasons.TenantEntitlementMissing => TenantEntitlement,
            DecisionReasons.TenantEntitlementInactive => TenantEntitlement,
            DecisionReasons.FeatureDefinitionMissing => FeatureDefinition,
            DecisionReasons.FeatureAppMismatch => FeatureDefinition,
            DecisionReasons.FeatureDisabled => FeatureFlag,
            DecisionReasons.EvaluationFactMissing => Evaluation,
            _ => Evaluation,
        };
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
    bool KillSwitchActive,
    bool FeatureAppMismatch);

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
