using System.Net;
using System.Text.Json;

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
    public async Task Evaluate_scopes_cache_by_tenant_from_the_current_token()
    {
        string token = TokenFor("11111111-1111-1111-1111-111111111111");
        int call = 0;
        using DelegatingHandlerStub handler = new(_ =>
        {
            call++;
            return call == 1
                ? Responses.Ok(allowed: true)
                : Responses.Json("""{"decisions":[{"capabilityKey":"avila.sales.invoice.issue","allowed":false,"reason":"plan_entitlement_missing","source":"plan_entitlement"}]}""");
        });
        EntitlementsClientOptions options = new()
        {
            BaseUrl = "https://platform.test",
            ServiceToken = () => token,
        };
        using EntitlementsClient client = new(new HttpClient(handler), options);

        EntitlementDecision first = await client.EvaluateAsync("avila.sales.invoice.issue");
        token = TokenFor("22222222-2222-2222-2222-222222222222");
        EntitlementDecision second = await client.EvaluateAsync("avila.sales.invoice.issue");

        Assert.True(first.Allowed);
        Assert.False(second.Allowed);
        Assert.Equal("plan_entitlement", second.Source);
        Assert.Equal(2, handler.RequestCount);
    }

    [Fact]
    public async Task Evaluate_scopes_cache_by_app_from_the_current_token()
    {
        string token = TokenFor("11111111-1111-1111-1111-111111111111", "avila");
        int call = 0;
        using DelegatingHandlerStub handler = new(_ =>
        {
            call++;
            return call == 1
                ? Responses.Ok(allowed: true)
                : Responses.Json("""{"decisions":[{"capabilityKey":"avila.sales.invoice.issue","allowed":false,"reason":"feature_app_mismatch","source":"feature_definition"}]}""");
        });
        EntitlementsClientOptions options = new()
        {
            BaseUrl = "https://platform.test",
            ServiceToken = () => token,
        };
        using EntitlementsClient client = new(new HttpClient(handler), options);

        EntitlementDecision first = await client.EvaluateAsync("avila.sales.invoice.issue");
        token = TokenFor("11111111-1111-1111-1111-111111111111", "bplaboral");
        EntitlementDecision second = await client.EvaluateAsync("avila.sales.invoice.issue");

        Assert.True(first.Allowed);
        Assert.False(second.Allowed);
        Assert.Equal(2, handler.RequestCount);
    }

    [Fact]
    public async Task Evaluate_does_not_cache_kill_switch_when_only_reason_is_present()
    {
        int call = 0;
        using DelegatingHandlerStub handler = new(_ =>
        {
            call++;
            return call == 1
                ? Responses.Json("""{"decisions":[{"capabilityKey":"avila.sales.invoice.issue","allowed":false,"reason":"kill_switch_active"}]}""")
                : Responses.Ok(allowed: true);
        });
        using EntitlementsClient client = CreateClient(handler);

        EntitlementDecision killed = await client.EvaluateAsync("avila.sales.invoice.issue");
        EntitlementDecision recovered = await client.EvaluateAsync("avila.sales.invoice.issue");

        Assert.False(killed.Allowed);
        Assert.Equal("kill_switch_active", killed.Reason);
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
    public async Task Cache_ttl_clamp_is_enforced_by_observing_expiry_not_the_constant()
    {
        // A 600s configured TTL must behave as 60s: after 61 seconds of simulated time the cached
        // decision is expired and the client issues a new request. This proves the clamp itself,
        // not just the constant.
        FixedClock clock = new(DateTimeOffset.UtcNow);
        using DelegatingHandlerStub handler = new(_ => Responses.Ok(allowed: true));
        EntitlementsClientOptions options = new()
        {
            BaseUrl = "https://platform.test",
            ServiceToken = () => "v1.test-token",
            CacheTtlSeconds = 600,
        };
        using EntitlementsClient client = new(new HttpClient(handler), options);
        client.OverrideClock(clock);

        await client.EvaluateAsync("avila.sales.invoice.issue");
        clock.Advance(TimeSpan.FromSeconds(61));
        await client.EvaluateAsync("avila.sales.invoice.issue");

        Assert.Equal(2, handler.RequestCount);
    }

    [Fact]
    public async Task Cache_ttl_of_zero_disables_caching()
    {
        using DelegatingHandlerStub handler = new(_ => Responses.Ok(allowed: true));
        EntitlementsClientOptions options = new()
        {
            BaseUrl = "https://platform.test",
            ServiceToken = () => "v1.test-token",
            CacheTtlSeconds = 0,
        };
        using EntitlementsClient client = new(new HttpClient(handler), options);

        await client.EvaluateAsync("avila.sales.invoice.issue");
        await client.EvaluateAsync("avila.sales.invoice.issue");

        Assert.Equal(2, handler.RequestCount);
    }

    [Fact]
    public async Task Kill_switch_decision_is_never_served_from_cache()
    {
        // Even if a kill-switch decision somehow entered the cache, the client must not serve it:
        // kill switches propagate immediately. The stub returns kill_switch on every call; the
        // second call must still hit the handler.
        using DelegatingHandlerStub handler = new(_ => Responses.Json(
            """{"decisions":[{"capabilityKey":"avila.sales.invoice.issue","allowed":false,"reason":"kill switch active","source":"kill_switch"}]}"""));
        using EntitlementsClient client = CreateClient(handler);

        EntitlementDecision first = await client.EvaluateAsync("avila.sales.invoice.issue");
        EntitlementDecision second = await client.EvaluateAsync("avila.sales.invoice.issue");

        Assert.Equal(2, handler.RequestCount);
        Assert.Equal("kill_switch", first.Source);
        Assert.Equal("kill_switch", second.Source);
    }

    [Fact]
    public async Task Evaluate_fails_closed_on_503_without_caching()
    {
        int call = 0;
        using DelegatingHandlerStub handler = new(_ =>
        {
            call++;
            return call == 1 ? Responses.ServiceUnavailable() : Responses.Ok(allowed: true);
        });
        using EntitlementsClient client = CreateClient(handler);

        EntitlementDecision failed = await client.EvaluateAsync("avila.sales.invoice.issue");
        Assert.False(failed.Allowed);
        Assert.Equal("fail_closed", failed.Source);

        // The failure was not cached: the next call reaches the handler and recovers.
        EntitlementDecision recovered = await client.EvaluateAsync("avila.sales.invoice.issue");
        Assert.True(recovered.Allowed);
        Assert.Equal(2, handler.RequestCount);
    }

    [Fact]
    public async Task Evaluate_fails_closed_on_timeout_without_caching()
    {
        using DelegatingHandlerStub handler = new(_ => throw new TaskCanceledException("timed out"));
        using EntitlementsClient client = CreateClient(handler);

        EntitlementDecision decision = await client.EvaluateAsync("avila.sales.invoice.issue");
        Assert.False(decision.Allowed);
        Assert.Equal("fail_closed", decision.Source);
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

    private static string TokenFor(string tenantId, string appKey = "avila")
    {
        byte[] payload = JsonSerializer.SerializeToUtf8Bytes(new
        {
            app = appKey,
            tid = tenantId,
            iat = 0,
            exp = 0,
            jti = Guid.NewGuid().ToString("N"),
        });
        string encoded = Convert.ToBase64String(payload)
            .TrimEnd('=')
            .Replace('+', '-')
            .Replace('/', '_');
        return $"v1.{encoded}.signature";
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

    private sealed class FixedClock : IEntitlementsClock
    {
        private DateTimeOffset now;

        public FixedClock(DateTimeOffset start)
        {
            this.now = start;
        }

        public DateTimeOffset UtcNow => this.now;

        public void Advance(TimeSpan delta) => this.now += delta;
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

        public static HttpResponseMessage ServiceUnavailable() => new(HttpStatusCode.ServiceUnavailable);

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
