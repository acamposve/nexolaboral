using System.Net;
using System.Net.Http.Json;

using NexoLaboral.Platform.Api.Contracts;

using Xunit;

namespace NexoLaboral.Platform.Api.IntegrationTests;

[Collection(IntegrationCollection.Name)]
[Trait("Category", "Integration")]
public sealed class AdminIntegrationTests
{
    private readonly PlatformApiFixture fixture;

    public AdminIntegrationTests(PlatformApiFixture fixture)
    {
        this.fixture = fixture;
    }

    [SkippableFact]
    public async Task Registering_and_toggling_a_tenant_is_audited()
    {
        Skip.If(!this.fixture.IsConfigured, "Integration database is not configured.");
        string suffix = Guid.NewGuid().ToString("N")[..10];
        string planCode = $"plan-{suffix}";
        string featureKey = $"avila.test.{suffix}";
        string externalRef = $"integration-{suffix}";

        using HttpClient client = this.fixture.CreateClient(
            this.fixture.CreateOperatorToken("platform.admin", "platform.audit.read"));

        using HttpResponseMessage planResponse = await SendJsonAsync(
            client,
            HttpMethod.Post,
            "/v1/admin/plans",
            new { code = planCode, name = $"Plan {suffix}", status = "active" },
            $"plan-{suffix}");
        planResponse.EnsureSuccessStatusCode();

        using HttpResponseMessage featureResponse = await SendJsonAsync(
            client,
            HttpMethod.Post,
            "/v1/admin/features",
            new
            {
                key = featureKey,
                appKey = "avila",
                name = $"Integration feature {suffix}",
                description = "Synthetic integration feature",
                defaultEnabled = false,
            },
            $"feature-{suffix}");
        featureResponse.EnsureSuccessStatusCode();

        using HttpResponseMessage planEntitlementResponse = await SendJsonAsync(
            client,
            HttpMethod.Put,
            $"/v1/admin/plans/{planCode}/entitlements/{featureKey}",
            new { granted = true },
            $"plan-entitlement-{suffix}");
        planEntitlementResponse.EnsureSuccessStatusCode();

        using HttpResponseMessage tenantResponse = await SendJsonAsync(
            client,
            HttpMethod.Post,
            "/v1/admin/tenants",
            new { name = $"Integration tenant {suffix}", planCode, status = "active" },
            $"tenant-{suffix}");
        tenantResponse.EnsureSuccessStatusCode();
        AdminTenantDto tenant = (await tenantResponse.Content.ReadFromJsonAsync<AdminTenantDto>())!;

        using HttpResponseMessage mappingResponse = await SendJsonAsync(
            client,
            HttpMethod.Put,
            $"/v1/admin/tenants/{tenant.Id}/apps/avila",
            new { externalTenantRef = externalRef, status = "active" },
            $"mapping-{suffix}");
        mappingResponse.EnsureSuccessStatusCode();

        using HttpResponseMessage entitlementResponse = await SendJsonAsync(
            client,
            HttpMethod.Put,
            $"/v1/admin/tenants/{tenant.Id}/entitlements/{featureKey}",
            new
            {
                status = "active",
                source = "integration",
                reason = "integration contract",
                effectiveFrom = (DateTimeOffset?)null,
                expiresAt = (DateTimeOffset?)null,
            },
            $"entitlement-{suffix}");
        entitlementResponse.EnsureSuccessStatusCode();

        using HttpResponseMessage flagResponse = await SendJsonAsync(
            client,
            HttpMethod.Put,
            $"/v1/admin/tenants/{tenant.Id}/flags/{featureKey}",
            new { enabled = true, reason = "integration enable" },
            $"flag-enable-{suffix}");
        flagResponse.EnsureSuccessStatusCode();

        AdminTenantFeaturesResponse features = await GetFeaturesAsync(client, tenant.Id);
        AdminTenantFeatureDto enabled = Assert.Single(
            features.Features,
            feature => feature.FeatureKey == featureKey);
        Assert.True(enabled.Allowed);
        Assert.Equal("allowed", enabled.Reason);
        Assert.Equal("effective", enabled.Source);
        Assert.True(enabled.TenantFlagEnabled);
        Assert.False(enabled.DefaultEnabled);
        Assert.True(enabled.PlanEntitled);

        using HttpResponseMessage disableResponse = await SendJsonAsync(
            client,
            HttpMethod.Put,
            $"/v1/admin/tenants/{tenant.Id}/flags/{featureKey}",
            new { enabled = false, reason = "integration disable" },
            $"flag-disable-{suffix}");
        disableResponse.EnsureSuccessStatusCode();

        features = await GetFeaturesAsync(client, tenant.Id);
        AdminTenantFeatureDto disabled = Assert.Single(
            features.Features,
            feature => feature.FeatureKey == featureKey);
        Assert.False(disabled.Allowed);
        Assert.Equal("feature_disabled", disabled.Reason);
        Assert.Equal("feature_flag", disabled.Source);

        using HttpResponseMessage killSwitchResponse = await SendJsonAsync(
            client,
            HttpMethod.Put,
            $"/v1/admin/kill-switches/{featureKey}",
            new { enabled = true, reason = "integration kill switch" },
            $"kill-switch-{suffix}");
        killSwitchResponse.EnsureSuccessStatusCode();

        features = await GetFeaturesAsync(client, tenant.Id);
        AdminTenantFeatureDto killed = Assert.Single(
            features.Features,
            feature => feature.FeatureKey == featureKey);
        Assert.False(killed.Allowed);
        Assert.Equal("kill_switch_active", killed.Reason);
        Assert.Equal("kill_switch", killed.Source);
        Assert.Contains(featureKey, killed.KillSwitchKeys);

        using HttpResponseMessage auditResponse = await client.GetAsync(
            $"/v1/admin/changes?correlationId=flag-disable-{suffix}&tenantId={tenant.Id}");
        auditResponse.EnsureSuccessStatusCode();
        List<AdminAuditChangeDto>? changes =
            await auditResponse.Content.ReadFromJsonAsync<List<AdminAuditChangeDto>>();
        Assert.NotNull(changes);
        AdminAuditChangeDto change = Assert.Single(
            changes,
            item => item.CorrelationId == $"flag-disable-{suffix}");
        Assert.Equal("tenant_feature_flag.upserted", change.ChangeType);
        Assert.Equal("integration-operator", change.ActorSubject);
        Assert.Equal(tenant.Id, change.TenantId);
        Assert.Equal(featureKey, change.CapabilityKey);
        Assert.NotNull(change.BeforeState);
        Assert.NotNull(change.AfterState);

        using HttpResponseMessage listResponse = await client.GetAsync("/v1/admin/tenants");
        listResponse.EnsureSuccessStatusCode();

        List<AdminTenantDto>? tenants =
            await listResponse.Content.ReadFromJsonAsync<List<AdminTenantDto>>();
        Assert.NotNull(tenants);
        Assert.Contains(tenants, item => item.Id == tenant.Id && item.Apps.Any(app => app.AppKey == "avila"));
    }

    [SkippableFact]
    public async Task Admin_and_audit_scopes_are_separated()
    {
        Skip.If(!this.fixture.IsConfigured, "Integration database is not configured.");
        using HttpClient adminOnly = this.fixture.CreateClient(
            this.fixture.CreateOperatorToken("platform.admin"));
        using HttpClient auditOnly = this.fixture.CreateClient(
            this.fixture.CreateOperatorToken("platform.audit.read"));
        using HttpClient serviceToken = this.fixture.CreateClient(this.fixture.CreateServiceToken());

        using HttpResponseMessage adminRead = await adminOnly.GetAsync("/v1/admin/tenants");
        adminRead.EnsureSuccessStatusCode();

        using HttpResponseMessage adminOnAudit = await adminOnly.GetAsync("/v1/admin/changes");
        Assert.Equal(HttpStatusCode.Forbidden, adminOnAudit.StatusCode);

        using HttpResponseMessage auditOnAdmin = await auditOnly.GetAsync("/v1/admin/tenants");
        Assert.Equal(HttpStatusCode.Forbidden, auditOnAdmin.StatusCode);

        using HttpResponseMessage auditRead = await auditOnly.GetAsync("/v1/admin/changes");
        auditRead.EnsureSuccessStatusCode();

        using HttpResponseMessage serviceOnAdmin = await serviceToken.GetAsync("/v1/admin/tenants");
        Assert.Equal(HttpStatusCode.Forbidden, serviceOnAdmin.StatusCode);

        using HttpResponseMessage operatorOnEvaluate = await adminOnly.PostAsJsonAsync(
            "/v1/entitlements/evaluate",
            new { capabilities = new[] { "avila.test.none" } });
        Assert.Equal(HttpStatusCode.Forbidden, operatorOnEvaluate.StatusCode);
    }

    [SkippableFact]
    public async Task Database_roles_keep_read_and_audit_writes_separate()
    {
        Skip.If(!this.fixture.IsConfigured, "Integration database is not configured.");

        await using Npgsql.NpgsqlConnection readConnection = new(this.fixture.ReadConnection);
        await readConnection.OpenAsync();
        await using Npgsql.NpgsqlCommand readAttempt = new(
            "INSERT INTO platform.tenants (name, status) VALUES ('reader must not write', 'pending')",
            readConnection);
        await Assert.ThrowsAsync<Npgsql.PostgresException>(() => readAttempt.ExecuteNonQueryAsync());

        await using Npgsql.NpgsqlConnection adminConnection = new(this.fixture.AdminConnection);
        await adminConnection.OpenAsync();
        await using Npgsql.NpgsqlCommand auditUpdate = new(
            "UPDATE platform.entitlement_changes SET reason = 'must fail' WHERE id = @id",
            adminConnection);
        auditUpdate.Parameters.AddWithValue("id", Guid.Empty);
        await Assert.ThrowsAsync<Npgsql.PostgresException>(() => auditUpdate.ExecuteNonQueryAsync());
    }

    private static async Task<AdminTenantFeaturesResponse> GetFeaturesAsync(HttpClient client, Guid tenantId)
    {
        AdminTenantFeaturesResponse? response = await client.GetFromJsonAsync<AdminTenantFeaturesResponse>(
            $"/v1/admin/tenants/{tenantId}/features");
        Assert.NotNull(response);
        return response;
    }

    private static async Task<HttpResponseMessage> SendJsonAsync(
        HttpClient client,
        HttpMethod method,
        string path,
        object body,
        string correlationId)
    {
        HttpRequestMessage request = new(method, path)
        {
            Content = JsonContent.Create(body),
        };
        request.Headers.Add("X-Correlation-ID", correlationId);
        return await client.SendAsync(request);
    }
}
