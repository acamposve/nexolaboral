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
    }
}
