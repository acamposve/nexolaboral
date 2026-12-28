using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;

using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;

using NexoLaboral.Platform.Api.Security;

using Xunit;

namespace NexoLaboral.Platform.Api.IntegrationTests;

/// <summary>
/// Rate limiting tests run against their own host instance with deliberately small limits so the
/// 429 path is exercised quickly. The shared fixture keeps high limits because every other test
/// class shares one partition (same actor and remote IP).
/// </summary>
[Collection(IntegrationCollection.Name)]
[Trait("Category", "Integration")]
public sealed class RateLimitingIntegrationTests
{
    private readonly PlatformApiFixture fixture;

    public RateLimitingIntegrationTests(PlatformApiFixture fixture)
    {
        this.fixture = fixture;
    }

    [SkippableFact]
    public async Task Admin_burst_gets_429_with_correlation_and_retry_after()
    {
        Skip.If(!this.fixture.IsConfigured, "Integration database is not configured.");

        using WebApplicationFactory<Program> factory = this.fixture.CreateFactoryWithOverrides(
            new Dictionary<string, string?>
            {
                ["RateLimiting:AdminPermitLimit"] = "5",
                ["RateLimiting:AdminWindowSeconds"] = "60",
            });
        using HttpClient client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
            "Bearer",
            this.fixture.CreateOperatorToken("platform.admin"));

        HttpResponseMessage? rejected = null;
        for (int attempt = 1; attempt <= 10; attempt++)
        {
            using HttpRequestMessage request = new(HttpMethod.Get, "/v1/admin/tenants");
            request.Headers.Add("X-Correlation-ID", $"rate-admin-{attempt}");
            HttpResponseMessage response = await client.SendAsync(request);
            if (response.StatusCode == HttpStatusCode.TooManyRequests)
            {
                rejected = response;
                break;
            }

            response.Dispose();
        }

        Assert.NotNull(rejected);
        using HttpResponseMessage rejection = rejected;
        Assert.True(rejection.Headers.Contains("X-Correlation-ID"));
        Assert.True(rejection.Headers.Contains("Retry-After"));
        string body = await rejection.Content.ReadAsStringAsync();
        Assert.Contains("rate_limited", body);
    }

    [SkippableFact]
    public async Task Unauthenticated_requests_are_partitioned_by_ip_on_the_401_path()
    {
        Skip.If(!this.fixture.IsConfigured, "Integration database is not configured.");

        using WebApplicationFactory<Program> factory = this.fixture.CreateFactoryWithOverrides(
            new Dictionary<string, string?>
            {
                ["RateLimiting:UnauthenticatedPermitLimit"] = "1",
                ["RateLimiting:UnauthenticatedWindowSeconds"] = "60",
            });
        using HttpClient client = factory.CreateClient();

        using HttpResponseMessage first = await client.GetAsync("/v1/catalogs/countries");
        using HttpResponseMessage second = await client.GetAsync("/v1/catalogs/countries");

        Assert.Equal(HttpStatusCode.Unauthorized, first.StatusCode);
        Assert.Equal(HttpStatusCode.TooManyRequests, second.StatusCode);
        Assert.True(second.Headers.Contains("Retry-After"));
        string body = await second.Content.ReadAsStringAsync();
        Assert.Contains("rate_limited", body);
    }

    [SkippableFact]
    public async Task Disabled_rate_limiting_does_not_reject_bursts()
    {
        Skip.If(!this.fixture.IsConfigured, "Integration database is not configured.");

        using WebApplicationFactory<Program> factory = this.fixture.CreateFactoryWithOverrides(
            new Dictionary<string, string?>
            {
                ["RateLimiting:Enabled"] = "false",
                ["RateLimiting:AdminPermitLimit"] = "1",
                ["RateLimiting:AdminWindowSeconds"] = "60",
            });
        using HttpClient client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
            "Bearer",
            this.fixture.CreateOperatorToken("platform.admin"));

        for (int attempt = 1; attempt <= 5; attempt++)
        {
            using HttpRequestMessage request = new(HttpMethod.Get, "/v1/admin/tenants");
            request.Headers.Add("X-Correlation-ID", $"disabled-rate-{attempt}");
            using HttpResponseMessage response = await client.SendAsync(request);
            Assert.NotEqual(HttpStatusCode.TooManyRequests, response.StatusCode);
        }
    }

    [SkippableFact]
    public async Task Evaluate_burst_gets_429_with_correlation_and_retry_after()
    {
        Skip.If(!this.fixture.IsConfigured, "Integration database is not configured.");

        using WebApplicationFactory<Program> factory = this.fixture.CreateFactoryWithOverrides(
            new Dictionary<string, string?>
            {
                ["RateLimiting:EvaluatePermitLimit"] = "3",
                ["RateLimiting:EvaluateWindowSeconds"] = "60",
                ["RateLimiting:EvaluateQueueLimit"] = "0",
            });
        using HttpClient client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
            "Bearer",
            this.fixture.CreateServiceToken());

        HttpResponseMessage? rejected = null;
        for (int attempt = 1; attempt <= 8; attempt++)
        {
            using HttpRequestMessage request = new(
                HttpMethod.Post,
                "/v1/entitlements/evaluate")
            {
                Content = JsonContent.Create(new
                {
                    capabilities = new[] { "avila.sales.invoice.issue" },
                }),
            };
            request.Headers.Add("X-Correlation-ID", $"rate-evaluate-{attempt}");
            HttpResponseMessage response = await client.SendAsync(request);
            if (response.StatusCode == HttpStatusCode.TooManyRequests)
            {
                rejected = response;
                break;
            }

            response.Dispose();
        }

        Assert.NotNull(rejected);
        using HttpResponseMessage rejection = rejected;
        Assert.True(rejection.Headers.Contains("X-Correlation-ID"));
        Assert.True(rejection.Headers.Contains("Retry-After"));
        string body = await rejection.Content.ReadAsStringAsync();
        Assert.Contains("rate_limited", body);
    }
}
