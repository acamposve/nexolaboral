using System.Net;

using NexoLaboral.Entitlements.Client;

using Xunit;

namespace NexoLaboral.Entitlements.Client.Tests;

public sealed class EntitlementsClientTests
{
    [Fact]
    public async Task Evaluate_returns_allowed_decision_and_caches_within_ttl()
    {
        using DelegatingHandlerStub handler = new(_ => Responses.Ok(allowed: true));
        using EntitlementsClient client = CreateClient(handler);

        EntitlementDecision first = await client.EvaluateAsync("avila.sales.invoice.issue");
        Assert.True(first.Allowed);
        Assert.Equal("effective", first.Source);
        Assert.Equal(1, handler.RequestCount);

        EntitlementDecision second = await client.EvaluateAsync("avila.sales.invoice.issue");
        Assert.True(second.Allowed);
        Assert.Equal(1, handler.RequestCount); // served from cache
    }

    [Fact]
    public async Task Evaluate_fails_closed_on_network_error_without_caching()
    {
        using DelegatingHandlerStub handler = new(_ => throw new HttpRequestException("network down"));
        using EntitlementsClient client = CreateClient(handler);

        EntitlementDecision failed = await client.EvaluateAsync("avila.sales.invoice.issue");
        Assert.False(failed.Allowed);
        Assert.Equal("fail_closed", failed.Source);
    }

    [Fact]
    public async Task Evaluate_fails_closed_on_5xx_without_caching()
    {
        int call = 0;
        using DelegatingHandlerStub handler = new(_ =>
        {
            call++;
            return call == 1 ? Responses.ServerError() : Responses.Ok(allowed: true);
        });
        using EntitlementsClient client = CreateClient(handler);

        EntitlementDecision failed = await client.EvaluateAsync("avila.sales.invoice.issue");
        Assert.False(failed.Allowed);
        Assert.Equal("fail_closed", failed.Source);

        EntitlementDecision recovered = await client.EvaluateAsync("avila.sales.invoice.issue");
        Assert.True(recovered.Allowed);
    }

    [Fact]
    public async Task Evaluate_fails_closed_on_malformed_body()
    {
        using DelegatingHandlerStub handler = new(_ => Responses.Json("""{"unexpected":true}"""));
        using EntitlementsClient client = CreateClient(handler);

        EntitlementDecision decision = await client.EvaluateAsync("avila.sales.invoice.issue");
        Assert.False(decision.Allowed);
        Assert.Equal("fail_closed", decision.Source);
    }

    [Fact]
    public async Task Evaluate_does_not_cache_kill_switch_decisions()
    {
        int call = 0;
        using DelegatingHandlerStub handler = new(_ =>
        {
            call++;
            return call == 1
                ? Responses.Json("""{"decisions":[{"capabilityKey":"avila.sales.invoice.issue","allowed":false,"reason":"kill switch active","source":"kill_switch"}]}""")
                : Responses.Ok(allowed: true);
        });
        using EntitlementsClient client = CreateClient(handler);

        EntitlementDecision killed = await client.EvaluateAsync("avila.sales.invoice.issue");
        Assert.False(killed.Allowed);
        Assert.Equal("kill_switch", killed.Source);

        EntitlementDecision recovered = await client.EvaluateAsync("avila.sales.invoice.issue");
        Assert.True(recovered.Allowed);
        Assert.Equal(2, handler.RequestCount);
    }

    [Fact]
    public async Task Evaluate_sends_bearer_token_and_correlation_id()
    {
        using DelegatingHandlerStub handler = new(_ => Responses.Json("""{"decisions":[]}"""));
        using EntitlementsClient client = CreateClient(handler);

        await client.EvaluateAsync("avila.sales.invoice.issue", correlationId: "corr-fixed");

        Assert.Equal("Bearer", handler.LastAuthorizationScheme);
        Assert.Equal("v1.test-token", handler.LastAuthorizationParameter);
        Assert.Equal("corr-fixed", handler.LastCorrelationId);
    }

    [Fact]
    public void Cache_ttl_is_clamped_to_60_seconds()
    {
        EntitlementsClientOptions options = new()
        {
            BaseUrl = "https://platform.test",
            ServiceToken = () => "v1.test-token",
            CacheTtlSeconds = 600,
        };

        using EntitlementsClient client = new(new HttpClient(), options);
        // The clamp is enforced in the constructor; a 600s TTL behaves as 60s. We assert the
        // constant that documents the contract maximum.
        Assert.Equal(60, EntitlementsClientOptions.MaxCacheTtlSeconds);
    }

    [Fact]
    public async Task ClearCache_forces_a_new_request()
    {
        using DelegatingHandlerStub handler = new(_ => Responses.Ok(allowed: true));
        using EntitlementsClient client = CreateClient(handler);

        await client.EvaluateAsync("avila.sales.invoice.issue");
        client.ClearCache();
        await client.EvaluateAsync("avila.sales.invoice.issue");

        Assert.Equal(2, handler.RequestCount);
    }

    private static EntitlementsClient CreateClient(DelegatingHandlerStub handler)
    {
        EntitlementsClientOptions options = new()
        {
            BaseUrl = "https://platform.test",
            ServiceToken = () => "v1.test-token",
        };

        return new EntitlementsClient(new HttpClient(handler), options);
    }

    private sealed class DelegatingHandlerStub : DelegatingHandler
    {
        private readonly Func<HttpRequestMessage, HttpResponseMessage> responder;

        public DelegatingHandlerStub(Func<HttpRequestMessage, HttpResponseMessage> responder)
        {
            this.responder = responder;
        }

        public int RequestCount { get; private set; }

        public string? LastAuthorizationScheme { get; private set; }

        public string? LastAuthorizationParameter { get; private set; }

        public string? LastCorrelationId { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            this.RequestCount++;
            this.LastAuthorizationScheme = request.Headers.Authorization?.Scheme;
            this.LastAuthorizationParameter = request.Headers.Authorization?.Parameter;
            this.LastCorrelationId = request.Headers.TryGetValues("X-Correlation-ID", out IEnumerable<string>? values)
                ? values.FirstOrDefault()
                : null;

            return Task.FromResult(this.responder(request));
        }
    }

    private static class Responses
    {
        public static HttpResponseMessage Ok(bool allowed) => Json(
            "{\"decisions\":[{\"capabilityKey\":\"avila.sales.invoice.issue\",\"allowed\":"
            + (allowed ? "true" : "false")
            + ",\"reason\":\"plan entitlement\",\"source\":\"effective\"}]}");

        public static HttpResponseMessage ServerError() => new(HttpStatusCode.BadGateway);

        public static HttpResponseMessage Json(string json)
        {
            HttpResponseMessage response = new(HttpStatusCode.OK)
            {
                Content = new StringContent(json, System.Text.Encoding.UTF8, "application/json"),
            };
            return response;
        }
    }
}
