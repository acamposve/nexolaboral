using System.Net;
using System.Text;
using System.Text.Json;

using Bplaboral.Application.Entitlements;
using Bplaboral.Application.Tenancy;
using Bplaboral.Domain.Tenancy;

using NexoLaboral.Entitlements.Client;

namespace Bplaboral.UnitTests.Entitlements;

public sealed class PlatformEntitlementGateTests
{
    private const string Capability = "bplaboral.sales.invoice.issue";

    [Fact]
    public async Task Client_does_not_cache_kill_switch_and_reenables_next_call()
    {
        var call = 0;
        using var handler = new StubHandler(_ => ++call == 1
            ? Decision(false, "kill_switch_active", "kill_switch")
            : Decision(true, "allowed", "effective"));
        using var client = new EntitlementsClient(
            new HttpClient(handler),
            new EntitlementsClientOptions
            {
                BaseUrl = "https://platform.test",
                ServiceToken = () => TokenFor(10),
            });

        EntitlementDecision killed = await client.EvaluateAsync(Capability);
        EntitlementDecision recovered = await client.EvaluateAsync(Capability);

        Assert.False(killed.Allowed);
        Assert.Equal("kill_switch_active", killed.Reason);
        Assert.Equal("kill_switch", killed.Source);
        Assert.True(recovered.Allowed);
        Assert.Equal(2, handler.Requests);
    }

    [Fact]
    public async Task Client_does_not_cache_reason_only_kill_switch()
    {
        var call = 0;
        using var handler = new StubHandler(_ => ++call == 1
            ? Json("""{"decisions":[{"capabilityKey":"bplaboral.sales.invoice.issue","allowed":false,"reason":"kill_switch_active"}]}""")
            : Decision(true, "allowed", "effective"));
        using var client = new EntitlementsClient(
            new HttpClient(handler),
            new EntitlementsClientOptions
            {
                BaseUrl = "https://platform.test",
                ServiceToken = () => TokenFor(10),
            });

        EntitlementDecision killed = await client.EvaluateAsync(Capability);
        EntitlementDecision recovered = await client.EvaluateAsync(Capability);

        Assert.False(killed.Allowed);
        Assert.Equal("kill_switch_active", killed.Reason);
        Assert.True(recovered.Allowed);
        Assert.Equal(2, handler.Requests);
    }

    [Fact]
    public async Task Client_fail_closed_response_is_not_cached()
    {
        var call = 0;
        using var handler = new StubHandler(_ => ++call == 1
            ? new HttpResponseMessage(HttpStatusCode.ServiceUnavailable)
            : Decision(true, "allowed", "effective"));
        using var client = new EntitlementsClient(
            new HttpClient(handler),
            new EntitlementsClientOptions
            {
                BaseUrl = "https://platform.test",
                ServiceToken = () => TokenFor(10),
            });

        EntitlementDecision failed = await client.EvaluateAsync(Capability);
        EntitlementDecision recovered = await client.EvaluateAsync(Capability);

        Assert.False(failed.Allowed);
        Assert.Equal("fail_closed", failed.Source);
        Assert.True(recovered.Allowed);
        Assert.Equal(2, handler.Requests);
    }

    [Fact]
    public async Task Client_cache_is_scoped_by_app_tenant_and_capability()
    {
        var call = 0;
        using var handler = new StubHandler(_ => ++call switch
        {
            1 => Decision(true, "allowed", "effective"),
            2 => Decision(false, "plan_entitlement_missing", "plan_entitlement"),
            _ => Decision(false, "feature_definition_missing", "feature_definition"),
        });
        string token = TokenFor(10, "bplaboral");
        using var client = new EntitlementsClient(
            new HttpClient(handler),
            new EntitlementsClientOptions
            {
                BaseUrl = "https://platform.test",
                ServiceToken = () => token,
            });

        EntitlementDecision first = await client.EvaluateAsync(Capability);
        EntitlementDecision cached = await client.EvaluateAsync(Capability);
        token = TokenFor(11, "bplaboral");
        EntitlementDecision secondTenant = await client.EvaluateAsync(Capability);
        token = TokenFor(11, "avila");
        EntitlementDecision secondApp = await client.EvaluateAsync(Capability);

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
            new FixedTenantContextAccessor(new TenantContext(true, false, 10, TenantKind.Customer)),
            new ConfiguredPlatformServiceTokenProvider(options),
            pool);

        EntitlementDecision decision = await gate.EvaluateAsync(Capability);

        Assert.False(gate.IsEnabled);
        Assert.False(decision.Allowed);
        Assert.Equal("platform_entitlements_disabled", decision.Reason);
        Assert.Equal("fail_closed", decision.Source);
        Assert.Equal(0, handler.Requests);
    }

    [Fact]
    public async Task Gate_rejects_unresolved_or_reference_tenant()
    {
        PlatformEntitlementsOptions options = EnabledOptions();
        using var handler = new StubHandler(_ => Decision(true, "allowed", "effective"));
        using var pool = CreatePool(options, handler);
        var provider = new ConfiguredPlatformServiceTokenProvider(options);

        var anonymousGate = new PlatformEntitlementGate(
            options,
            new FixedTenantContextAccessor(TenantContext.Anonymous),
            provider,
            pool);
        var referenceGate = new PlatformEntitlementGate(
            options,
            new FixedTenantContextAccessor(new TenantContext(true, false, 83, TenantKind.ReferenceTest)),
            provider,
            pool);

        EntitlementDecision anonymous = await anonymousGate.EvaluateAsync(Capability);
        EntitlementDecision reference = await referenceGate.EvaluateAsync(Capability);

        Assert.Equal("tenant_not_resolved", anonymous.Reason);
        Assert.Equal("tenant_not_resolved", reference.Reason);
        Assert.Equal("fail_closed", reference.Source);
        Assert.Equal(0, handler.Requests);
    }

    [Fact]
    public async Task Gate_rejects_capability_for_another_app()
    {
        PlatformEntitlementsOptions options = EnabledOptions();
        using var handler = new StubHandler(_ => Decision(true, "allowed", "effective"));
        using var pool = CreatePool(options, handler);
        var gate = new PlatformEntitlementGate(
            options,
            new FixedTenantContextAccessor(new TenantContext(true, false, 10, TenantKind.Customer)),
            new ConfiguredPlatformServiceTokenProvider(options),
            pool);

        EntitlementDecision decision = await gate.EvaluateAsync("avila.sales.invoice.issue");

        Assert.False(decision.Allowed);
        Assert.Equal("capability_not_for_app", decision.Reason);
        Assert.Equal("fail_closed", decision.Source);
        Assert.Equal(0, handler.Requests);
    }

    [Fact]
    public async Task Gate_requires_a_token_mapped_to_the_current_tenant()
    {
        PlatformEntitlementsOptions options = EnabledOptions();
        options.TenantServiceTokens.Clear();
        using var handler = new StubHandler(_ => Decision(true, "allowed", "effective"));
        using var pool = CreatePool(options, handler);
        var gate = new PlatformEntitlementGate(
            options,
            new FixedTenantContextAccessor(new TenantContext(true, false, 10, TenantKind.Customer)),
            new ConfiguredPlatformServiceTokenProvider(options),
            pool);

        EntitlementDecision decision = await gate.EvaluateAsync(Capability);

        Assert.False(decision.Allowed);
        Assert.Equal("tenant_service_token_not_configured", decision.Reason);
        Assert.Equal("fail_closed", decision.Source);
        Assert.Equal(0, handler.Requests);
    }

    [Fact]
    public async Task Gate_evaluates_the_current_tenant_and_propagates_correlation()
    {
        PlatformEntitlementsOptions options = EnabledOptions();
        string token = TokenFor(10);
        options.TenantServiceTokens["10"] = token;
        using var handler = new StubHandler(_ => Decision(true, "allowed", "effective"));
        using var pool = CreatePool(options, handler);
        var gate = new PlatformEntitlementGate(
            options,
            new FixedTenantContextAccessor(new TenantContext(true, false, 10, TenantKind.Customer)),
            new ConfiguredPlatformServiceTokenProvider(options),
            pool);

        EntitlementDecision decision = await gate.EvaluateAsync(Capability, "correlation-from-request");

        Assert.True(decision.Allowed);
        Assert.Equal("effective", decision.Source);
        Assert.Equal(1, handler.Requests);
        Assert.Equal("correlation-from-request", handler.CorrelationId);
        Assert.Equal($"Bearer {token}", handler.Authorization);
        Assert.Equal("""{"capabilities":["bplaboral.sales.invoice.issue"]}""", handler.Body);
    }

    [Fact]
    public async Task Gate_fail_closed_response_is_not_cached()
    {
        PlatformEntitlementsOptions options = EnabledOptions();
        options.TenantServiceTokens["10"] = TokenFor(10);
        var call = 0;
        using var handler = new StubHandler(_ => ++call == 1
            ? new HttpResponseMessage(HttpStatusCode.ServiceUnavailable)
            : Decision(true, "allowed", "effective"));
        using var pool = CreatePool(options, handler);
        var gate = new PlatformEntitlementGate(
            options,
            new FixedTenantContextAccessor(new TenantContext(true, false, 10, TenantKind.Customer)),
            new ConfiguredPlatformServiceTokenProvider(options),
            pool);

        EntitlementDecision failed = await gate.EvaluateAsync(Capability);
        EntitlementDecision recovered = await gate.EvaluateAsync(Capability);

        Assert.False(failed.Allowed);
        Assert.Equal("fail_closed", failed.Source);
        Assert.True(recovered.Allowed);
        Assert.Equal(2, handler.Requests);
    }

    [Fact]
    public async Task Gate_defensively_denies_a_kill_switch_marker_and_does_not_cache_it()
    {
        PlatformEntitlementsOptions options = EnabledOptions();
        options.TenantServiceTokens["10"] = TokenFor(10);
        var call = 0;
        using var handler = new StubHandler(_ => ++call == 1
            ? Decision(true, "kill_switch_active", "effective")
            : Decision(true, "allowed", "effective"));
        using var pool = CreatePool(options, handler);
        var gate = new PlatformEntitlementGate(
            options,
            new FixedTenantContextAccessor(new TenantContext(true, false, 10, TenantKind.Customer)),
            new ConfiguredPlatformServiceTokenProvider(options),
            pool);

        EntitlementDecision killed = await gate.EvaluateAsync(Capability);
        EntitlementDecision recovered = await gate.EvaluateAsync(Capability);

        Assert.False(killed.Allowed);
        Assert.Equal("kill_switch_active", killed.Reason);
        Assert.True(recovered.Allowed);
        Assert.Equal(2, handler.Requests);
    }

    [Fact]
    public void Token_provider_maps_by_tenant_and_reads_files_on_every_call()
    {
        string file = Path.Combine(Path.GetTempPath(), $"bplaboral-token-{Guid.NewGuid():N}");
        try
        {
            File.WriteAllText(file, "file-token-one");
            var options = new PlatformEntitlementsOptions
            {
                TenantServiceTokens = { ["10"] = "inline-token" },
                TenantServiceTokenFiles = { ["11"] = file },
            };
            var provider = new ConfiguredPlatformServiceTokenProvider(options);

            Assert.Equal("inline-token", provider.GetToken(10));
            Assert.Equal("file-token-one", provider.GetToken(11));
            File.WriteAllText(file, "file-token-two");
            Assert.Equal("file-token-two", provider.GetToken(11));
            Assert.Null(provider.GetToken(12));
            Assert.Null(provider.GetToken(0));
        }
        finally
        {
            File.Delete(file);
        }
    }

    private static PlatformEntitlementsOptions EnabledOptions() => new()
    {
        Enabled = true,
        BaseUrl = "https://platform.test",
        AppKey = "bplaboral",
    };

    private static PlatformEntitlementClientPool CreatePool(
        PlatformEntitlementsOptions options,
        StubHandler handler) =>
        new(options, new ConfiguredPlatformServiceTokenProvider(options), clientOptions =>
            new EntitlementsClient(new HttpClient(handler), clientOptions));

    private static string TokenFor(long tenantId, string appKey = "bplaboral")
    {
        var payload = JsonSerializer.SerializeToUtf8Bytes(new
        {
            app = appKey,
            tid = tenantId.ToString(System.Globalization.CultureInfo.InvariantCulture),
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

    private sealed class FixedTenantContextAccessor(ITenantContext context) : ITenantContextAccessor
    {
        public ITenantContext Current { get; } = context;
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