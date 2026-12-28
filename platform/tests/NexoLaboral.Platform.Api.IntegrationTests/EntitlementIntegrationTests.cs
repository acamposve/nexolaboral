using System.Net.Http.Json;

using NexoLaboral.Platform.Api.Contracts;

using Xunit;

namespace NexoLaboral.Platform.Api.IntegrationTests;

[Collection(IntegrationCollection.Name)]
[Trait("Category", "Integration")]
public sealed class EntitlementIntegrationTests
{
    private readonly PlatformApiFixture fixture;

    public EntitlementIntegrationTests(PlatformApiFixture fixture)
    {
        this.fixture = fixture;
    }

    [SkippableFact]
    public async Task Cross_app_token_gets_feature_app_mismatch_and_app_kill_switches_follow_the_capability_owner()
    {
        Skip.If(!this.fixture.IsConfigured, "Integration database is not configured.");
        string suffix = Guid.NewGuid().ToString("N")[..10];
        string featureKey = $"bplaboral.cross.{suffix}";
        DateTimeOffset effectiveFrom = DateTimeOffset.UtcNow.AddMinutes(-1);

        using HttpClient admin = this.fixture.CreateClient(
            this.fixture.CreateOperatorToken("platform.admin"));

        using HttpResponseMessage featureResponse = await SendJsonAsync(
            admin,
            HttpMethod.Post,
            "/v1/admin/features",
            new
            {
                key = featureKey,
                appKey = "bplaboral",
                name = $"Cross app feature {suffix}",
                description = "Synthetic cross-app integration feature",
                defaultEnabled = false,
            },
            $"cross-feature-{suffix}");
        featureResponse.EnsureSuccessStatusCode();

        using HttpResponseMessage planEntitlementResponse = await SendJsonAsync(
            admin,
            HttpMethod.Put,
            $"/v1/admin/plans/stage-demo/entitlements/{featureKey}",
            new { granted = true, reason = "cross-app plan entitlement" },
            $"cross-plan-entitlement-{suffix}");
        planEntitlementResponse.EnsureSuccessStatusCode();

        using HttpResponseMessage tenantEntitlementResponse = await SendJsonAsync(
            admin,
            HttpMethod.Put,
            $"/v1/admin/tenants/{PlatformApiFixture.TestTenantId}/entitlements/{featureKey}",
            new
            {
                status = "active",
                source = "integration",
                reason = "cross-app tenant entitlement",
                effectiveFrom,
                expiresAt = (DateTimeOffset?)null,
            },
            $"cross-tenant-entitlement-{suffix}");
        tenantEntitlementResponse.EnsureSuccessStatusCode();

        using HttpClient service = this.fixture.CreateClient(this.fixture.CreateServiceToken());

        EvaluateEntitlementsResponse crossApp = await EvaluateAsync(service, featureKey);
        EntitlementDecision crossDecision = Assert.Single(crossApp.Decisions);
        Assert.False(crossDecision.Allowed);
        Assert.Equal("feature_app_mismatch", crossDecision.Reason);
        Assert.Equal("feature_definition", crossDecision.Source);

        // An app kill switch must use the app that owns the capability, not the token's app:
        // an "avila" kill switch must not mask the cross-app mismatch for a bplaboral capability.
        await SetKillSwitchAsync(admin, "avila", enabled: true, "cross-app token app kill switch", suffix);
        try
        {
            EvaluateEntitlementsResponse tokenAppKilled = await EvaluateAsync(service, featureKey);
            EntitlementDecision tokenAppDecision = Assert.Single(tokenAppKilled.Decisions);
            Assert.Equal("feature_app_mismatch", tokenAppDecision.Reason);
            Assert.Equal("feature_definition", tokenAppDecision.Source);
        }
        finally
        {
            await SetKillSwitchAsync(admin, "avila", enabled: false, "cross-app token app kill switch off", suffix);
        }

        await SetKillSwitchAsync(admin, "bplaboral", enabled: true, "cross-app owner app kill switch", suffix);
        try
        {
            EvaluateEntitlementsResponse ownerAppKilled = await EvaluateAsync(service, featureKey);
            EntitlementDecision ownerAppDecision = Assert.Single(ownerAppKilled.Decisions);
            Assert.False(ownerAppDecision.Allowed);
            Assert.Equal("kill_switch_active", ownerAppDecision.Reason);
            Assert.Equal("kill_switch", ownerAppDecision.Source);
        }
        finally
        {
            await SetKillSwitchAsync(admin, "bplaboral", enabled: false, "cross-app owner app kill switch off", suffix);
        }
    }

    [SkippableFact]
    public async Task Service_token_evaluates_the_seeded_tenant_through_http()
    {
        Skip.If(!this.fixture.IsConfigured, "Integration database is not configured.");
        using HttpClient client = this.fixture.CreateClient(this.fixture.CreateServiceToken());

        using HttpResponseMessage response = await client.PostAsJsonAsync(
            "/v1/entitlements/evaluate",
            new { capabilities = new[] { "avila.sales.invoice.issue", "avila.inventory.stock.read" } });

        response.EnsureSuccessStatusCode();
        EvaluateEntitlementsResponse? result =
            await response.Content.ReadFromJsonAsync<EvaluateEntitlementsResponse>();
        Assert.NotNull(result);
        Assert.Equal(PlatformApiFixture.TestTenantId, result.TenantId.ToString());
        Assert.Equal("avila", result.AppKey);
        Assert.Contains(result.Decisions, decision => decision.CapabilityKey == "avila.sales.invoice.issue" && decision.Allowed);
        Assert.Contains(result.Decisions, decision => decision.CapabilityKey == "avila.inventory.stock.read" && decision.Allowed);
        Assert.All(result.Decisions, decision => Assert.Equal("effective", decision.Source));
    }

    private static async Task<EvaluateEntitlementsResponse> EvaluateAsync(
        HttpClient client,
        params string[] capabilities)
    {
        using HttpResponseMessage response = await client.PostAsJsonAsync(
            "/v1/entitlements/evaluate",
            new { capabilities });
        response.EnsureSuccessStatusCode();
        EvaluateEntitlementsResponse? result =
            await response.Content.ReadFromJsonAsync<EvaluateEntitlementsResponse>();
        Assert.NotNull(result);
        return result;
    }

    private static async Task SetKillSwitchAsync(
        HttpClient client,
        string key,
        bool enabled,
        string reason,
        string suffix)
    {
        using HttpResponseMessage response = await SendJsonAsync(
            client,
            HttpMethod.Put,
            $"/v1/admin/kill-switches/{key}",
            new { enabled, reason },
            $"cross-kill-{key}-{enabled}-{suffix}");
        response.EnsureSuccessStatusCode();
    }

    private static async Task<HttpResponseMessage> SendJsonAsync(
        HttpClient client,
        HttpMethod method,
        string path,
        object body,
        string correlationId)
    {
        using HttpRequestMessage request = new(method, path)
        {
            Content = JsonContent.Create(body),
        };
        request.Headers.Add("X-Correlation-ID", correlationId);
        request.Headers.Add("Idempotency-Key", $"cross-{Guid.NewGuid():N}");
        return await client.SendAsync(request);
    }
}
