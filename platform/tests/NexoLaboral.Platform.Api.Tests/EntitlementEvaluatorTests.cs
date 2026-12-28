using NexoLaboral.Platform.Api.Contracts;
using NexoLaboral.Platform.Api.Domain;

using Xunit;

namespace NexoLaboral.Platform.Api.Tests;

public sealed class EntitlementEvaluatorTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 27, 12, 0, 0, TimeSpan.Zero);
    private static readonly Guid TenantId = Guid.Parse("11111111-1111-1111-1111-111111111111");

    private readonly EntitlementEvaluator evaluator = new();

    [Fact]
    public void Allows_when_plan_entitlement_flag_and_tenant_grant_are_active()
    {
        EntitlementDecision decision = Evaluate(
            CreateTenantContext("active", "business"),
            Facts("avila.sales.invoice.issue"));

        Assert.True(decision.Allowed);
        Assert.Equal(DecisionReasons.Allowed, decision.Reason);
    }

    [Fact]
    public void Kill_switch_wins_over_every_other_state()
    {
        EntitlementDecision decision = Evaluate(
            CreateTenantContext("suspended", null),
            Facts("avila.sales.invoice.issue", killSwitch: true));

        Assert.False(decision.Allowed);
        Assert.Equal(DecisionReasons.KillSwitchActive, decision.Reason);
    }

    [Fact]
    public void Denies_when_tenant_is_not_active()
    {
        EntitlementDecision decision = Evaluate(
            CreateTenantContext("suspended", "business"),
            Facts("avila.sales.invoice.issue"));

        Assert.False(decision.Allowed);
        Assert.Equal(DecisionReasons.TenantNotActive, decision.Reason);
    }

    [Fact]
    public void Denies_when_tenant_has_no_plan()
    {
        EntitlementDecision decision = Evaluate(
            CreateTenantContext("active", null),
            Facts("avila.sales.invoice.issue"));

        Assert.False(decision.Allowed);
        Assert.Equal(DecisionReasons.PlanMissing, decision.Reason);
    }

    [Fact]
    public void Denies_when_plan_does_not_include_the_capability()
    {
        EntitlementDecision decision = Evaluate(
            CreateTenantContext("active", "business"),
            Facts("avila.sales.invoice.issue", planEntitled: false));

        Assert.False(decision.Allowed);
        Assert.Equal(DecisionReasons.PlanEntitlementMissing, decision.Reason);
    }

    [Fact]
    public void Denies_when_tenant_grant_is_missing()
    {
        EntitlementDecision decision = Evaluate(
            CreateTenantContext("active", "business"),
            Facts("avila.sales.invoice.issue", tenantEntitlementStatus: null));

        Assert.False(decision.Allowed);
        Assert.Equal(DecisionReasons.TenantEntitlementMissing, decision.Reason);
    }

    [Theory]
    [InlineData("suspended")]
    [InlineData("revoked")]
    public void Denies_when_tenant_grant_is_not_active(string status)
    {
        EntitlementDecision decision = Evaluate(
            CreateTenantContext("active", "business"),
            Facts("avila.sales.invoice.issue", tenantEntitlementStatus: status));

        Assert.False(decision.Allowed);
        Assert.Equal(DecisionReasons.TenantEntitlementInactive, decision.Reason);
    }

    [Fact]
    public void Denies_when_tenant_grant_expired()
    {
        EntitlementDecision decision = Evaluate(
            CreateTenantContext("active", "business"),
            Facts(
                "avila.sales.invoice.issue",
                tenantEntitlementExpiresAt: Now.AddSeconds(-1)));

        Assert.False(decision.Allowed);
        Assert.Equal(DecisionReasons.TenantEntitlementInactive, decision.Reason);
    }

    [Fact]
    public void Denies_when_tenant_grant_is_not_yet_effective()
    {
        EntitlementDecision decision = Evaluate(
            CreateTenantContext("active", "business"),
            Facts(
                "avila.sales.invoice.issue",
                tenantEntitlementEffectiveFrom: Now.AddMinutes(1)));

        Assert.False(decision.Allowed);
        Assert.Equal(DecisionReasons.TenantEntitlementInactive, decision.Reason);
    }

    [Fact]
    public void Denies_when_feature_definition_is_missing()
    {
        EntitlementDecision decision = Evaluate(
            CreateTenantContext("active", "business"),
            Facts("avila.sales.invoice.issue", featureDefined: false));

        Assert.False(decision.Allowed);
        Assert.Equal(DecisionReasons.FeatureDefinitionMissing, decision.Reason);
        Assert.Equal(DecisionSources.FeatureDefinition, decision.Source);
    }

    [Fact]
    public void Denies_when_feature_belongs_to_another_app()
    {
        EntitlementDecision decision = Evaluate(
            CreateTenantContext("active", "business"),
            Facts("bplaboral.cross.app", featureDefined: false, featureAppMismatch: true));

        Assert.False(decision.Allowed);
        Assert.Equal(DecisionReasons.FeatureAppMismatch, decision.Reason);
        Assert.Equal(DecisionSources.FeatureDefinition, decision.Source);
    }

    [Fact]
    public void Kill_switch_decision_uses_the_sdk_stable_source()
    {
        EntitlementDecision decision = Evaluate(
            CreateTenantContext("active", "business"),
            Facts("avila.sales.invoice.issue", killSwitch: true));

        Assert.False(decision.Allowed);
        Assert.Equal(DecisionReasons.KillSwitchActive, decision.Reason);
        Assert.Equal(DecisionSources.KillSwitch, decision.Source);
    }

    [Fact]
    public void Denies_when_feature_is_disabled_by_default_and_has_no_override()
    {
        EntitlementDecision decision = Evaluate(
            CreateTenantContext("active", "business"),
            Facts("avila.sales.invoice.issue", defaultEnabled: false));

        Assert.False(decision.Allowed);
        Assert.Equal(DecisionReasons.FeatureDisabled, decision.Reason);
    }

    [Fact]
    public void Tenant_flag_can_enable_a_feature_disabled_by_default()
    {
        EntitlementDecision decision = Evaluate(
            CreateTenantContext("active", "business"),
            Facts(
                "avila.sales.invoice.issue",
                defaultEnabled: false,
                tenantFlagEnabled: true));

        Assert.True(decision.Allowed);
        Assert.Equal(DecisionReasons.Allowed, decision.Reason);
    }

    [Fact]
    public void Expired_tenant_flag_override_falls_back_to_definition_default()
    {
        EntitlementDecision decision = Evaluate(
            CreateTenantContext("active", "business"),
            Facts(
                "avila.sales.invoice.issue",
                defaultEnabled: true,
                tenantFlagEnabled: false,
                tenantFlagExpiresAt: Now.AddMinutes(-1)));

        Assert.True(decision.Allowed);
        Assert.Equal(DecisionReasons.Allowed, decision.Reason);
    }

    [Fact]
    public void Missing_fact_fails_closed()
    {
        IReadOnlyList<EntitlementDecision> decisions = this.evaluator.Evaluate(
            CreateTenantContext("active", "business"),
            Array.Empty<CapabilityFacts>(),
            ["avila.sales.invoice.issue"],
            Now);

        EntitlementDecision decision = Assert.Single(decisions);
        Assert.False(decision.Allowed);
        Assert.Equal(DecisionReasons.EvaluationFactMissing, decision.Reason);
    }

    [Fact]
    public void Preserves_requested_capability_order()
    {
        IReadOnlyList<EntitlementDecision> decisions = this.evaluator.Evaluate(
            CreateTenantContext("active", "business"),
            [
                Facts("avila.sales.invoice.issue"),
                Facts("avila.inventory.stock.read"),
            ],
            ["avila.inventory.stock.read", "avila.sales.invoice.issue"],
            Now);

        Assert.Equal(
            ["avila.inventory.stock.read", "avila.sales.invoice.issue"],
            decisions.Select(decision => decision.CapabilityKey));
    }

    private static TenantContext CreateTenantContext(string status, string? planCode) =>
        new(TenantId, status, planCode);

    private static CapabilityFacts Facts(
        string capabilityKey,
        bool featureDefined = true,
        bool defaultEnabled = true,
        bool planEntitled = true,
        string? tenantEntitlementStatus = "active",
        DateTimeOffset? tenantEntitlementEffectiveFrom = null,
        DateTimeOffset? tenantEntitlementExpiresAt = null,
        bool? tenantFlagEnabled = null,
        DateTimeOffset? tenantFlagEffectiveFrom = null,
        DateTimeOffset? tenantFlagExpiresAt = null,
        bool killSwitch = false,
        bool featureAppMismatch = false) =>
        new(
            CapabilityKey: capabilityKey,
            FeatureDefined: featureDefined,
            DefaultEnabled: defaultEnabled,
            PlanEntitled: planEntitled,
            TenantEntitlementStatus: tenantEntitlementStatus,
            TenantEntitlementEffectiveFrom: tenantEntitlementEffectiveFrom ?? Now.AddDays(-1),
            TenantEntitlementExpiresAt: tenantEntitlementExpiresAt,
            TenantFeatureFlagEnabled: tenantFlagEnabled,
            TenantFeatureFlagEffectiveFrom: tenantFlagEffectiveFrom ?? Now.AddDays(-1),
            TenantFeatureFlagExpiresAt: tenantFlagExpiresAt,
            KillSwitchActive: killSwitch,
            FeatureAppMismatch: featureAppMismatch);

    private EntitlementDecision Evaluate(
        TenantContext tenant,
        CapabilityFacts facts) =>
        Assert.Single(this.evaluator.Evaluate(tenant, [facts], [facts.CapabilityKey], Now));
}
