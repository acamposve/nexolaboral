using System.Net;
using System.Text;
using System.Text.Json;
using Avila.Platform.Entitlements;
using Avila.Platform.Tenancy;

using NexoLaboral.Entitlements.Client;

namespace Avila.UnitTests;

/// <summary>
/// Contract tests for the official NexoLaboral entitlements client package and the Ávila gate:
/// fail-closed, kill-switch non-caching, cache scope by (app, tenant, capability) and
/// X-Correlation-ID propagation (docs/SDK_INTEGRATION_CONTRACT.md).
/// </summary>
public sealed class PlatformEntitlementGateTests
{
    private const string Capability = "avila.sales.command";
    private const string TenantA = "11111111-1111-1111-1111-111111111111";
    private const string TenantB = "22222222-2222-2222-2222-222222222222";

    [Fact]
    public async Task Allowed_decision_propagates_capability_correlation_and_token()
    {
        var token = TokenFor(TenantA);
        using var handler = new StubHandler(_ => Decision(true, "allowed", "effective"));
        var gate = CreateGate(handler, () => token);

        var decision = await gate.EvaluateAsync(Capability, "correlation-from-request");

        Assert.True(decision.Allowed);
        Assert.Equal("effective", decision.Source);
        Assert.Equal(1, handler.Requests);
        Assert.Equal("correlation-from-request", handler.CorrelationId);
        Assert.Equal($"Bearer {token}", handler.Authorization);
        Assert.Equal($"{{\"capabilities\":[\"{Capability}\"]}}", handler.Body);
        Assert.DoesNotContain("tenant", handler.Body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Kill_switch_decision_is_not_cached_and_reenables_next_call()
    {
        var call = 0;
        using var handler = new StubHandler(_ => ++call == 1
            ? Decision(false, "kill_switch_active", "kill_switch")
            : Decision(true, "allowed", "effective"));
        var gate = CreateGate(handler);

        var killed = await gate.EvaluateAsync(Capability);
        var recovered = await gate.EvaluateAsync(Capability);

        Assert.False(killed.Allowed);
        Assert.Equal("kill_switch_active", killed.Reason);
        Assert.Equal("kill_switch", killed.Source);
        Assert.True(recovered.Allowed);
        Assert.Equal(2, handler.Requests);
    }

    [Fact]
    public async Task Reason_only_kill_switch_is_denied_and_not_cached()
    {
        var call = 0;
        using var handler = new StubHandler(_ => ++call == 1
            ? Json($"{{\"decisions\":[{{\"capabilityKey\":\"{Capability}\",\"allowed\":false,\"reason\":\"kill_switch_active\"}}]}}")
            : Decision(true, "allowed", "effective"));
        var gate = CreateGate(handler);

        var killed = await gate.EvaluateAsync(Capability);
        var recovered = await gate.EvaluateAsync(Capability);

        Assert.False(killed.Allowed);
        Assert.Equal("kill_switch_active", killed.Reason);
        Assert.True(recovered.Allowed);
        Assert.Equal(2, handler.Requests);
    }

    [Fact]
    public async Task Fail_closed_response_is_not_cached()
    {
        var call = 0;
        using var handler = new StubHandler(_ => ++call == 1
            ? new HttpResponseMessage(HttpStatusCode.ServiceUnavailable)
            : Decision(true, "allowed", "effective"));
        var gate = CreateGate(handler);

        var failed = await gate.EvaluateAsync(Capability);
        var recovered = await gate.EvaluateAsync(Capability);

        Assert.False(failed.Allowed);
        Assert.Equal("fail_closed", failed.Source);
        Assert.True(recovered.Allowed);
        Assert.Equal(2, handler.Requests);
    }

    [Fact]
    public async Task Cache_is_scoped_by_app_tenant_and_capability()
    {
        var call = 0;
        using var handler = new StubHandler(_ => ++call switch
        {
            1 => Decision(true, "allowed", "effective"),
            2 => Decision(false, "plan_entitlement_missing", "plan_entitlement"),
            _ => Decision(false, "feature_definition_missing", "feature_definition"),
        });
        var token = TokenFor(TenantA, "avila");
        var tokenProvider = new MutableTokenProvider(() => token);
        var options = EnabledOptions();
        using var pool = new PlatformEntitlementClientPool(
            options,
            tokenProvider,
            clientOptions => new SdkEntitlementsClientAdapter(
                new EntitlementsClient(new HttpClient(handler), clientOptions)));
        var gate = new PlatformEntitlementGate(options, tokenProvider, pool);

        var first = await gate.EvaluateAsync(Capability);
        var cached = await gate.EvaluateAsync(Capability);

        token = TokenFor(TenantB, "avila");
        var secondTenant = await gate.EvaluateAsync(Capability);

        token = TokenFor(TenantB, "bplaboral");
        var secondApp = await gate.EvaluateAsync(Capability);

        Assert.True(first.Allowed);
        Assert.True(cached.Allowed);
        Assert.False(secondTenant.Allowed);
        Assert.False(secondApp.Allowed);
        Assert.Equal(3, handler.Requests);
    }

    [Fact]
    public async Task Gate_is_disabled_by_default_and_denies_without_calling_the_platform()
    {
        var options = new PlatformEntitlementsOptions();
        Assert.False(options.Enabled);
        Assert.False(options.IsConfigured);

        using var handler = new StubHandler(_ => Decision(true, "allowed", "effective"));
        using var pool = CreatePool(options, handler);
        var gate = new PlatformEntitlementGate(
            options,
            new StaticTokenProvider("token"),
            pool);

        var decision = await gate.EvaluateAsync(Capability);

        Assert.False(gate.IsEnabled);
        Assert.False(decision.Allowed);
        Assert.Equal("platform_entitlements_disabled", decision.Reason);
        Assert.Equal("fail_closed", decision.Source);
        Assert.Equal(0, handler.Requests);
    }

    [Fact]
    public async Task Gate_rejects_capability_for_another_app()
    {
        var options = EnabledOptions();
        using var handler = new StubHandler(_ => Decision(true, "allowed", "effective"));
        using var pool = CreatePool(options, handler);
        var gate = new PlatformEntitlementGate(
            options,
            new StaticTokenProvider("token"),
            pool);

        var decision = await gate.EvaluateAsync("bplaboral.sales.invoice.issue");

        Assert.False(decision.Allowed);
        Assert.Equal("capability_not_for_app", decision.Reason);
        Assert.Equal("fail_closed", decision.Source);
        Assert.Equal(0, handler.Requests);
    }

    [Fact]
    public async Task Gate_requires_a_service_token()
    {
        var options = EnabledOptions();
        using var handler = new StubHandler(_ => Decision(true, "allowed", "effective"));
        using var pool = CreatePool(options, handler);
        var gate = new PlatformEntitlementGate(
            options,
            new StaticTokenProvider(string.Empty),
            pool);

        var decision = await gate.EvaluateAsync(Capability);

        Assert.False(decision.Allowed);
        Assert.Equal("service_token_not_configured", decision.Reason);
        Assert.Equal("fail_closed", decision.Source);
        Assert.Equal(0, handler.Requests);
    }

    [Fact]
    public async Task Gate_defensively_denies_a_kill_switch_marker_and_does_not_cache_it()
    {
        var options = EnabledOptions();
        var call = 0;
        using var handler = new StubHandler(_ => ++call == 1
            ? Decision(true, "kill_switch_active", "effective")
            : Decision(true, "allowed", "effective"));
        using var pool = CreatePool(options, handler);
        var gate = new PlatformEntitlementGate(
            options,
            new StaticTokenProvider("token"),
            pool);

        var killed = await gate.EvaluateAsync(Capability);
        var recovered = await gate.EvaluateAsync(Capability);

        Assert.False(killed.Allowed);
        Assert.Equal("kill_switch_active", killed.Reason);
        Assert.True(recovered.Allowed);
        Assert.Equal(2, handler.Requests);
    }

    [Fact]
    public async Task Gate_fail_closed_response_is_not_cached()
    {
        var options = EnabledOptions();
        var call = 0;
        using var handler = new StubHandler(_ => ++call == 1
            ? new HttpResponseMessage(HttpStatusCode.ServiceUnavailable)
            : Decision(true, "allowed", "effective"));
        using var pool = CreatePool(options, handler);
        var gate = new PlatformEntitlementGate(
            options,
            new StaticTokenProvider("token"),
            pool);

        var failed = await gate.EvaluateAsync(Capability);
        var recovered = await gate.EvaluateAsync(Capability);

        Assert.False(failed.Allowed);
        Assert.Equal("fail_closed", failed.Source);
        Assert.True(recovered.Allowed);
        Assert.Equal(2, handler.Requests);
    }

    [Fact]
    public void Service_token_file_is_read_on_every_call()
    {
        var path = Path.Combine(Path.GetTempPath(), $"avila-token-{Guid.NewGuid():N}");
        try
        {
            File.WriteAllText(path, "token-one");
            var provider = new PlatformServiceTokenProvider(
                new PlatformEntitlementsOptions { ServiceTokenFile = path });

            Assert.Equal("token-one", provider.GetToken());
            File.WriteAllText(path, "token-two");
            Assert.Equal("token-two", provider.GetToken());
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void Policy_rejects_incomplete_enabled_configuration_and_accepts_valid()
    {
        Assert.Null(PlatformEntitlementsPolicy.Validate(new PlatformEntitlementsOptions()));

        Assert.NotNull(PlatformEntitlementsPolicy.Validate(new PlatformEntitlementsOptions
        {
            Enabled = true,
            BaseUrl = "ftp://platform.test",
            ServiceToken = "token",
        }));

        Assert.Null(PlatformEntitlementsPolicy.Validate(new PlatformEntitlementsOptions
        {
            Enabled = true,
            BaseUrl = "https://platform.test",
            ServiceToken = "token",
        }));
    }

    [Fact]
    public async Task Disabled_guard_allows_and_preserves_existing_behaviour()
    {
        using var handler = new StubHandler(_ => Decision(true, "allowed", "effective"));
        var result = await DisabledCommandEntitlementGuard.Instance.EvaluateAsync(
            Guid.NewGuid(),
            Capability);

        Assert.True(result.Allowed);
        Assert.Equal("platform_entitlements_disabled", result.Reason);
        Assert.Equal("disabled", result.Source);
        Assert.Equal(0, handler.Requests);
    }

    [Fact]
    public async Task Command_guard_propagates_correlation_and_denial()
    {
        var options = EnabledOptions();
        using var handler = new StubHandler(_ => Decision(false, "kill_switch_active", "kill_switch"));
        using var pool = CreatePool(options, handler);
        var gate = new PlatformEntitlementGate(
            options,
            new StaticTokenProvider(TokenFor(TenantA)),
            pool);
        var guard = new PlatformCommandEntitlementGuard(gate, "avila");

        var result = await guard.EvaluateAsync(
            Guid.Parse(TenantA),
            Capability,
            "correlation-from-request");

        Assert.False(result.Allowed);
        Assert.Equal("kill_switch_active", result.Reason);
        Assert.Equal("correlation-from-request", result.CorrelationId);
        Assert.Equal(1, handler.Requests);
    }

    [Fact]
    public async Task Command_guard_rejects_an_empty_tenant()
    {
        var guard = new PlatformCommandEntitlementGuard(
            new ThrowingGate(),
            "avila");

        var result = await guard.EvaluateAsync(Guid.Empty, Capability);

        Assert.False(result.Allowed);
        Assert.Equal("tenant_not_resolved", result.Reason);
        Assert.Equal("fail_closed", result.Source);
    }

    [Fact]
    public void Factory_parses_configuration_values()
    {
        var options = PlatformEntitlementsOptionsFactory.From(
            baseUrl: "https://platform.test",
            appKey: null,
            serviceToken: "token",
            serviceTokenFile: null,
            cacheTtlSeconds: "45",
            timeoutSeconds: null,
            correlationPrefix: null,
            enabled: true);

        Assert.True(options.Enabled);
        Assert.Equal("avila", options.AppKey);
        Assert.Equal(45, options.CacheTtlSeconds);
        Assert.Equal(5, options.TimeoutSeconds);
        Assert.Equal("avila", options.CorrelationPrefix);
        Assert.True(options.IsConfigured);
    }

    private static PlatformEntitlementsOptions EnabledOptions() => new()
    {
        Enabled = true,
        BaseUrl = "https://platform.test",
        AppKey = "avila",
    };

    private static PlatformEntitlementGate CreateGate(
        StubHandler handler,
        Func<string>? serviceToken = null) =>
        new(
            EnabledOptions(),
            new StaticTokenProvider(serviceToken?.Invoke() ?? TokenFor(TenantA)),
            CreatePool(EnabledOptions(), handler, serviceToken));

    private static PlatformEntitlementClientPool CreatePool(
        PlatformEntitlementsOptions options,
        StubHandler handler,
        Func<string>? serviceToken = null) =>
        new(
            options,
            new StaticTokenProvider(serviceToken?.Invoke() ?? TokenFor(TenantA)),
            clientOptions => new SdkEntitlementsClientAdapter(
                new EntitlementsClient(new HttpClient(handler), clientOptions)));

    private static string TokenFor(string tenantId, string appKey = "avila")
    {
        var payload = JsonSerializer.SerializeToUtf8Bytes(new
        {
            app = appKey,
            tid = tenantId,
            iat = 0,
            exp = 0,
            jti = Guid.NewGuid().ToString("N"),
        });
        var encoded = Convert.ToBase64String(payload)
            .TrimEnd('=')
            .Replace('+', '-')
            .Replace('/', '_');
        return $"v1.{encoded}.signature";
    }

    private static HttpResponseMessage Decision(bool allowed, string reason, string source) =>
        Json(JsonSerializer.Serialize(new
        {
            decisions = new[]
            {
                new
                {
                    capabilityKey = Capability,
                    allowed,
                    reason,
                    source,
                },
            },
        }));

    private static HttpResponseMessage Json(string json) =>
        new(HttpStatusCode.OK)
        {
            Content = new StringContent(json, Encoding.UTF8, "application/json"),
        };

    private sealed class StaticTokenProvider(string token) : IPlatformServiceTokenProvider
    {
        public string GetToken() => token;
    }

    private sealed class MutableTokenProvider(Func<string> tokenSource)
        : IPlatformServiceTokenProvider
    {
        public string GetToken() => tokenSource();
    }

    private sealed class ThrowingGate : IPlatformEntitlementGate
    {
        public bool IsEnabled => true;

        public Task<EntitlementDecision> EvaluateAsync(
            string capabilityKey,
            string? correlationId = null,
            CancellationToken cancellationToken = default) =>
            throw new InvalidOperationException("simulated platform outage");
    }

    private sealed class StubHandler(Func<HttpRequestMessage, HttpResponseMessage> responder)
        : HttpMessageHandler
    {
        public int Requests { get; private set; }

        public string? CorrelationId { get; private set; }

        public string? Authorization { get; private set; }

        public string? Body { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            Requests++;
            CorrelationId = request.Headers.TryGetValues("X-Correlation-ID", out var values)
                ? values.Single()
                : null;
            Authorization = request.Headers.Authorization?.ToString();
            Body = request.Content is null
                ? null
                : await request.Content.ReadAsStringAsync(cancellationToken);
            return responder(request);
        }
    }
}
