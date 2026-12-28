using NexoLaboral.Platform.Api.Contracts;

namespace NexoLaboral.Platform.Api.Domain;

/// <summary>
/// Pure, deterministic evaluation of the effective entitlement for each requested capability.
/// The database store supplies facts; this class applies the precedence from ADR-003.
/// </summary>
public sealed class EntitlementEvaluator
{
    public IReadOnlyList<EntitlementDecision> Evaluate(
        TenantContext tenant,
        IReadOnlyList<CapabilityFacts> facts,
        IReadOnlyList<string> requestedCapabilities,
        DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(tenant);
        ArgumentNullException.ThrowIfNull(facts);
        ArgumentNullException.ThrowIfNull(requestedCapabilities);

        Dictionary<string, CapabilityFacts> byCapability = facts
            .GroupBy(item => item.CapabilityKey, StringComparer.Ordinal)
            .ToDictionary(group => group.Key, group => group.First(), StringComparer.Ordinal);

        List<EntitlementDecision> decisions = new(requestedCapabilities.Count);

        foreach (string capability in requestedCapabilities)
        {
            if (!byCapability.TryGetValue(capability, out CapabilityFacts? fact))
            {
                decisions.Add(new EntitlementDecision(
                    capability,
                    false,
                    DecisionReasons.EvaluationFactMissing,
                    DecisionSources.For(DecisionReasons.EvaluationFactMissing)));
                continue;
            }

            string reason = EvaluateOne(tenant, fact, now);
            decisions.Add(new EntitlementDecision(
                capability,
                string.Equals(reason, DecisionReasons.Allowed, StringComparison.Ordinal),
                reason,
                DecisionSources.For(reason)));
        }

        return decisions;
    }

    private static string EvaluateOne(TenantContext tenant, CapabilityFacts fact, DateTimeOffset now)
    {
        // 1. A kill switch always wins.
        if (fact.KillSwitchActive)
        {
            return DecisionReasons.KillSwitchActive;
        }

        // 2. A non-active tenant cannot exercise capabilities.
        if (!string.Equals(tenant.Status, "active", StringComparison.Ordinal))
        {
            return DecisionReasons.TenantNotActive;
        }

        // 3. The plan is the ceiling.
        if (string.IsNullOrWhiteSpace(tenant.PlanCode))
        {
            return DecisionReasons.PlanMissing;
        }

        if (!fact.PlanEntitled)
        {
            return DecisionReasons.PlanEntitlementMissing;
        }

        // 4. The tenant must hold an explicit, currently active entitlement within the plan.
        if (fact.TenantEntitlementStatus is null)
        {
            return DecisionReasons.TenantEntitlementMissing;
        }

        if (!string.Equals(fact.TenantEntitlementStatus, "active", StringComparison.Ordinal)
            || !IsCurrentlyActive(
                fact.TenantEntitlementEffectiveFrom,
                fact.TenantEntitlementExpiresAt,
                now))
        {
            return DecisionReasons.TenantEntitlementInactive;
        }

        // 5. The operational feature gate must exist for the token's app and be enabled.
        if (fact.FeatureAppMismatch)
        {
            return DecisionReasons.FeatureAppMismatch;
        }

        if (!fact.FeatureDefined)
        {
            return DecisionReasons.FeatureDefinitionMissing;
        }

        if (!IsFeatureEnabled(fact, now))
        {
            return DecisionReasons.FeatureDisabled;
        }

        return DecisionReasons.Allowed;
    }

    private static bool IsCurrentlyActive(
        DateTimeOffset? effectiveFrom,
        DateTimeOffset? expiresAt,
        DateTimeOffset now)
    {
        // An entitlement without a start timestamp is treated as not yet effective.
        return effectiveFrom is not null
            && effectiveFrom <= now
            && (expiresAt is null || expiresAt > now);
    }

    private static bool IsFeatureEnabled(CapabilityFacts fact, DateTimeOffset now)
    {
        // A tenant override applies only while it is inside its own validity window. An expired
        // or not-yet-effective override falls back to the definition default.
        if (fact.TenantFeatureFlagEnabled is not null
            && IsCurrentlyActive(
                fact.TenantFeatureFlagEffectiveFrom,
                fact.TenantFeatureFlagExpiresAt,
                now))
        {
            return fact.TenantFeatureFlagEnabled.Value;
        }

        return fact.DefaultEnabled;
    }
}
