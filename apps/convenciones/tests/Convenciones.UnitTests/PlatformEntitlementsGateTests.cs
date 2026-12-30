using System.Net;
using System.Text;
using System.Text.Json;
using Convenciones.Worker;
using Convenciones.Worker.Platform;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using NexoLaboral.Entitlements.Client;
using Shouldly;
using Xunit;

namespace Convenciones.UnitTests;

public sealed class PlatformEntitlementsGateTests
{
    private const string Capability = PlatformEntitlementsOptions.DefaultWorkerCapability;
    private const string TenantA = "11111111-1111-1111-1111-111111111111";
    private const string TenantB = "22222222-2222-2222-2222-222222222222";

    [Fact]
    public async Task Allowed_decision_propagates_capability_correlation_and_server_resolved_identity()
    {
        var token = TokenFor(TenantA);
        using var handler = new StubHandler(_ => Decision(true, "allowed", "effective"));
        using var gate = CreateGate(handler, () => token);

        var result = await gate.EvaluateAsync(CancellationToken.None);

        result.Allowed.ShouldBeTrue();
        result.Source.ShouldBe("effective");
        handler.Requests.ShouldBe(1);
        handler.CorrelationId.ShouldNotBeNull();
        handler.CorrelationId!.ShouldStartWith("conv-worker-");
        handler.Authorization.ShouldBe($"Bearer {token}");
        handler.Body.ShouldNotBeNull();
        handler.Body!.ShouldContain(Capability);
        handler.Body.ShouldNotContain("tenant");
    }

    [Fact]
    public async Task Kill_switch_decision_is_not_cached_and_reenables_on_the_next_cycle()
    {
        var call = 0;
        using var handler = new StubHandler(_ => ++call == 1
            ? Decision(false, "kill_switch_active", "kill_switch")
            : Decision(true, "allowed", "effective"));
        using var gate = CreateGate(handler);

        var killed = await gate.EvaluateAsync(CancellationToken.None);
        var recovered = await gate.EvaluateAsync(CancellationToken.None);

        killed.Allowed.ShouldBeFalse();
        killed.Reason.ShouldBe("kill_switch_active");
        killed.Source.ShouldBe("kill_switch");
        recovered.Allowed.ShouldBeTrue();
        handler.Requests.ShouldBe(2);
    }

    [Fact]
    public async Task Reason_only_kill_switch_is_denied_and_not_cached()
    {
        var call = 0;
        using var handler = new StubHandler(_ => ++call == 1
            ? Json("""{"decisions":[{"capabilityKey":"convenciones.worker.process","allowed":false,"reason":"kill_switch_active"}]}""")
            : Decision(true, "allowed", "effective"));
        using var gate = CreateGate(handler);

        var killed = await gate.EvaluateAsync(CancellationToken.None);
        var recovered = await gate.EvaluateAsync(CancellationToken.None);

        killed.Allowed.ShouldBeFalse();
        killed.Reason.ShouldBe("kill_switch_active");
        recovered.Allowed.ShouldBeTrue();
        handler.Requests.ShouldBe(2);
    }

    [Fact]
    public async Task Fail_closed_response_is_not_cached()
    {
        var call = 0;
        using var handler = new StubHandler(_ => ++call == 1
            ? new HttpResponseMessage(HttpStatusCode.ServiceUnavailable)
            : Decision(true, "allowed", "effective"));
        using var gate = CreateGate(handler);

        var failed = await gate.EvaluateAsync(CancellationToken.None);
        var recovered = await gate.EvaluateAsync(CancellationToken.None);

        failed.Allowed.ShouldBeFalse();
        failed.Source.ShouldBe("fail_closed");
        recovered.Allowed.ShouldBeTrue();
        handler.Requests.ShouldBe(2);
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
        var token = TokenFor(TenantA, "convenciones");
        using var gate = CreateGate(handler, () => token);

        var firstTenant = await gate.EvaluateAsync(CancellationToken.None);
        var cached = await gate.EvaluateAsync(CancellationToken.None);

        token = TokenFor(TenantB, "convenciones");
        var secondTenant = await gate.EvaluateAsync(CancellationToken.None);

        token = TokenFor(TenantB, "bplaboral");
        var secondApp = await gate.EvaluateAsync(CancellationToken.None);

        firstTenant.Allowed.ShouldBeTrue();
        cached.Allowed.ShouldBeTrue();
        secondTenant.Allowed.ShouldBeFalse();
        secondApp.Allowed.ShouldBeFalse();
        handler.Requests.ShouldBe(3);
    }

    [Fact]
    public void Service_token_file_is_read_on_every_call()
    {
        var path = Path.Combine(Path.GetTempPath(), $"platform-token-{Guid.NewGuid():N}");
        try
        {
            File.WriteAllText(path, "token-one");
            var provider = new PlatformServiceTokenProvider(
                new PlatformEntitlementsOptions { ServiceTokenFile = path });

            provider.GetToken().ShouldBe("token-one");
            File.WriteAllText(path, "token-two");
            provider.GetToken().ShouldBe("token-two");
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void Factory_defaults_to_the_f1_worker_capability_and_parses_scope()
    {
        var options = PlatformEntitlementsOptionsFactory.From(new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Platform:Entitlements:BaseUrl"] = "https://platform.test",
                ["Platform:Entitlements:ServiceToken"] = "token",
            })
            .Build());

        options.WorkerCapability.ShouldBe("convenciones.worker.process");
        options.CacheTtlSeconds.ShouldBe(30);
        options.IsConfigured.ShouldBeTrue();
    }

    [Fact]
    public void Disabled_worker_does_not_need_the_platform_gate()
    {
        PlatformEntitlementsPolicy.Validate(
            new PlatformEntitlementsOptions(),
            new WorkerOptions()).ShouldBeNull();
    }

    [Fact]
    public void Enabled_worker_requires_explicit_single_company_scope()
    {
        var platform = ConfiguredPlatform();

        PlatformEntitlementsPolicy.Validate(
            platform,
            new WorkerOptions { Enabled = true }).ShouldNotBeNull();

        var company = Guid.NewGuid();
        PlatformEntitlementsPolicy.Validate(
            platform,
            new WorkerOptions
            {
                Enabled = true,
                RequireScope = true,
                AllowedCompanyId = company,
                AuthorizedCompanyId = Guid.NewGuid(),
            }).ShouldNotBeNull();
    }

    [Fact]
    public void Enabled_worker_requires_platform_endpoint_and_token_source()
    {
        var worker = EnabledScopedWorker();

        PlatformEntitlementsPolicy.Validate(
            new PlatformEntitlementsOptions { WorkerCapability = Capability },
            worker).ShouldNotBeNull();

        PlatformEntitlementsPolicy.Validate(
            new PlatformEntitlementsOptions
            {
                BaseUrl = "ftp://platform.test",
                ServiceToken = "token",
            },
            worker).ShouldNotBeNull();
    }

    [Fact]
    public void Valid_single_company_scope_and_platform_config_are_accepted()
    {
        PlatformEntitlementsPolicy.Validate(
            ConfiguredPlatform(),
            EnabledScopedWorker()).ShouldBeNull();
    }

    private static PlatformEntitlementsOptions ConfiguredPlatform() => new()
    {
        BaseUrl = "https://platform.test",
        ServiceToken = "token",
    };

    private static WorkerOptions EnabledScopedWorker()
    {
        var company = Guid.NewGuid();
        return new WorkerOptions
        {
            Enabled = true,
            RequireScope = true,
            AllowedCompanyId = company,
            AuthorizedCompanyId = company,
        };
    }

    private static PlatformWorkerGate CreateGate(
        StubHandler handler,
        Func<string>? serviceToken = null) =>
        new(
            new EntitlementsClient(
                new HttpClient(handler),
                new EntitlementsClientOptions
                {
                    BaseUrl = "https://platform.test",
                    ServiceToken = serviceToken ?? (() => TokenFor(TenantA)),
                    CacheTtlSeconds = 30,
                    TimeoutSeconds = 5,
                }),
            Capability,
            "conv-worker",
            NullLogger<PlatformWorkerGate>.Instance);

    private static string TokenFor(string tenantId, string appKey = "convenciones")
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
