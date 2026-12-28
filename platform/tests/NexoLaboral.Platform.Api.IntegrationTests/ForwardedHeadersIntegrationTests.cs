using System.Net;
using System.Net.Http.Headers;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;

using Xunit;

namespace NexoLaboral.Platform.Api.IntegrationTests;

/// <summary>
/// H-01: KnownProxies must be parsed before the host is built, an invalid entry must fail startup,
/// and X-Forwarded-For from a sender that is not a known proxy must be ignored. The TestServer has
/// no socket address, so an IStartupFilter sets Connection.RemoteIpAddress before the app middleware
/// (and therefore before UseForwardedHeaders).
/// </summary>
[Collection(IntegrationCollection.Name)]
[Trait("Category", "Integration")]
public sealed class ForwardedHeadersIntegrationTests
{
    private readonly PlatformApiFixture fixture;

    public ForwardedHeadersIntegrationTests(PlatformApiFixture fixture)
    {
        this.fixture = fixture;
    }

    [SkippableFact]
    public async Task Trusted_known_proxy_forwarded_for_changes_the_rate_limit_partition()
    {
        Skip.If(!this.fixture.IsConfigured, "Integration database is not configured.");

        string? previous = Environment.GetEnvironmentVariable("ForwardedHeaders__KnownProxies");
        Environment.SetEnvironmentVariable("ForwardedHeaders__KnownProxies", "203.0.113.10");
        WebApplicationFactory<Program> factory;
        HttpClient client;
        try
        {
            factory = this.CreateFactory("203.0.113.10");
            client = factory.CreateClient();
        }
        finally
        {
            Environment.SetEnvironmentVariable("ForwardedHeaders__KnownProxies", previous);
        }

        using (factory)
        using (client)
        {
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
                "Bearer",
                this.fixture.CreateOperatorToken("platform.admin"));

            using HttpResponseMessage first = await SendAdminRequestAsync(client, "198.51.100.1");
            using HttpResponseMessage second = await SendAdminRequestAsync(client, "198.51.100.2");

            // Each forwarded client IP is its own partition with permit limit 1, so honoring the
            // header means the second request is not rejected by the rate limiter.
            Assert.NotEqual(HttpStatusCode.TooManyRequests, first.StatusCode);
            Assert.NotEqual(HttpStatusCode.TooManyRequests, second.StatusCode);
        }
    }

    [SkippableFact]
    public async Task Untrusted_sender_forwarded_for_is_ignored_and_keeps_the_socket_partition()
    {
        Skip.If(!this.fixture.IsConfigured, "Integration database is not configured.");

        string? previous = Environment.GetEnvironmentVariable("ForwardedHeaders__KnownProxies");
        Environment.SetEnvironmentVariable("ForwardedHeaders__KnownProxies", "203.0.113.10");
        WebApplicationFactory<Program> factory;
        HttpClient client;
        try
        {
            factory = this.CreateFactory("192.0.2.50");
            client = factory.CreateClient();
        }
        finally
        {
            Environment.SetEnvironmentVariable("ForwardedHeaders__KnownProxies", previous);
        }

        using (factory)
        using (client)
        {
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
                "Bearer",
                this.fixture.CreateOperatorToken("platform.admin"));

            using HttpResponseMessage first = await SendAdminRequestAsync(client, "198.51.100.1");
            using HttpResponseMessage second = await SendAdminRequestAsync(client, "198.51.100.2");

            // The sender is not in KnownProxies, so both spoofed headers are ignored and both
            // requests share the same socket-IP partition; the second must be rate limited.
            Assert.NotEqual(HttpStatusCode.TooManyRequests, first.StatusCode);
            Assert.Equal(HttpStatusCode.TooManyRequests, second.StatusCode);
        }
    }

    [SkippableFact]
    public void Invalid_known_proxy_fails_startup()
    {
        Skip.If(!this.fixture.IsConfigured, "Integration database is not configured.");

        string? previous = Environment.GetEnvironmentVariable("ForwardedHeaders__KnownProxies");
        Environment.SetEnvironmentVariable(
            "ForwardedHeaders__KnownProxies",
            "203.0.113.10,not-an-ip");
        try
        {
            using WebApplicationFactory<Program> factory =
                this.fixture.CreateFactoryWithOverrides(new Dictionary<string, string?>());
            InvalidOperationException exception = Assert.Throws<InvalidOperationException>(
                () => factory.CreateClient());
            Assert.Contains("CONFIG_FORWARDED_HEADERS_INVALID", exception.Message);
        }
        finally
        {
            Environment.SetEnvironmentVariable("ForwardedHeaders__KnownProxies", previous);
        }
    }

    private WebApplicationFactory<Program> CreateFactory(string remoteIp) =>
        this.fixture.CreateFactoryWithOverrides(new Dictionary<string, string?>
        {
            ["RateLimiting:AdminPermitLimit"] = "1",
            ["RateLimiting:AdminWindowSeconds"] = "60",
            ["RateLimiting:EvaluatePermitLimit"] = "10000",
        }).WithWebHostBuilder(builder =>
        {
            builder.ConfigureServices(services => services.AddSingleton<IStartupFilter>(
                new RemoteIpStartupFilter(IPAddress.Parse(remoteIp))));
        });

    private static async Task<HttpResponseMessage> SendAdminRequestAsync(
        HttpClient client,
        string forwardedFor)
    {
        using HttpRequestMessage request = new(HttpMethod.Get, "/v1/admin/tenants");
        request.Headers.Add("X-Forwarded-For", forwardedFor);
        return await client.SendAsync(request);
    }

    private sealed class RemoteIpStartupFilter : IStartupFilter
    {
        private readonly IPAddress remoteIp;

        public RemoteIpStartupFilter(IPAddress remoteIp)
        {
            this.remoteIp = remoteIp;
        }

        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) =>
            application =>
            {
                application.Use(async (context, nextMiddleware) =>
                {
                    context.Connection.RemoteIpAddress = this.remoteIp;
                    await nextMiddleware();
                });
                next(application);
            };
    }
}
