using System.Net;

using Avila.Api.Configuration;
using Avila.Api.Identity;
using Avila.Api.Observability;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace Avila.ProductionTests;

/// <summary>
/// Application-only preflight for the shared edge: public path base, session-cookie scope,
/// forwarded proxy trust, health connection keys, and fail-closed entitlement startup.
/// </summary>
public sealed class StagePreflightTests
{
    private static readonly string SyntheticMfaKey = Convert.ToBase64String(new byte[32]);

    [Fact]
    public void Path_base_is_normalized_and_invalid_values_fail_closed()
    {
        Assert.Equal(string.Empty, WebPathBase.Normalize(null));
        Assert.Equal("/avila", WebPathBase.Normalize("/avila/"));
        Assert.Throws<InvalidOperationException>(() => WebPathBase.Normalize("avila"));
        Assert.Throws<InvalidOperationException>(() => WebPathBase.Normalize("/avila/../other"));
    }

    [Theory]
    [InlineData("", "/api")]
    [InlineData("/avila", "/avila/api")]
    public void Session_cookie_path_follows_the_public_mount(string pathBase, string expected)
    {
        Assert.Equal(expected, WebPathBase.SessionCookiePath(pathBase));
    }

    [Theory]
    [InlineData("", "/api")]
    [InlineData("/avila", "/avila/api")]
    public async Task Session_cookie_uses_the_public_path_and_keeps_hardened_flags(
        string pathBase,
        string expectedPath)
    {
        IConfiguration configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                [WebPathBase.ConfigurationKey] = pathBase,
            })
            .Build();
        using ServiceProvider provider = new ServiceCollection()
            .AddSingleton(configuration)
            .BuildServiceProvider();
        var context = new DefaultHttpContext { RequestServices = provider };
        context.Response.Body = new MemoryStream();

        IdentityEndpoints.SetSessionCookie(
            context,
            "synthetic-session-token",
            DateTimeOffset.UtcNow.AddMinutes(5));

        string setCookie = context.Response.Headers.SetCookie.ToString();
        Assert.Contains("avila_session=synthetic-session-token", setCookie, StringComparison.Ordinal);
        Assert.Contains($"path={expectedPath}", setCookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("httponly", setCookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("secure", setCookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("samesite=strict", setCookie, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Request_under_the_configured_path_base_reaches_the_api_and_health_surface()
    {
        Dictionary<string, string?> settings = BaseSettings();
        settings[WebPathBase.ConfigurationKey] = "/avila";
        using WebApplicationFactory<Program> factory = CreateFactory(settings);
        using HttpClient client = factory.CreateClient();

        HttpResponseMessage root = await client.GetAsync("/avila/");
        HttpResponseMessage health = await client.GetAsync("/avila/health");

        Assert.Equal(HttpStatusCode.OK, root.StatusCode);
        Assert.Equal(HttpStatusCode.OK, health.StatusCode);
    }

    [Fact]
    public void Invalid_path_base_fails_startup()
    {
        Dictionary<string, string?> settings = BaseSettings();
        settings[WebPathBase.ConfigurationKey] = "avila";
        using WebApplicationFactory<Program> factory = CreateFactory(settings);

        Exception? failure = Record.Exception(() => factory.CreateClient());

        Assert.NotNull(failure);
        Assert.Contains(WebPathBase.InvalidCode, failure.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public void Forwarded_headers_accept_only_loopback_and_configured_proxy_entries()
    {
        IConfiguration configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                [ForwardedHeadersConfiguration.KnownProxiesKey] = "203.0.113.10, 2001:db8::10",
                [ForwardedHeadersConfiguration.KnownNetworksKey] = "198.51.100.0/24",
            })
            .Build();
        var options = new ForwardedHeadersOptions();

        ForwardedHeadersConfiguration.Configure(options, configuration);

        Assert.Contains(IPAddress.Loopback, options.KnownProxies);
        Assert.Contains(IPAddress.IPv6Loopback, options.KnownProxies);
        Assert.Contains(IPAddress.Parse("203.0.113.10"), options.KnownProxies);
        Assert.Contains(IPAddress.Parse("2001:db8::10"), options.KnownProxies);
        Assert.Contains(options.KnownIPNetworks, network => network.ToString() == "198.51.100.0/24");
    }

    [Fact]
    public void Invalid_forwarded_proxy_entry_fails_closed()
    {
        IConfiguration configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                [ForwardedHeadersConfiguration.KnownProxiesKey] = "not-an-ip",
            })
            .Build();

        Assert.Throws<InvalidOperationException>(() =>
            ForwardedHeadersConfiguration.Configure(new ForwardedHeadersOptions(), configuration));
    }

    [Fact]
    public async Task Database_health_check_does_not_use_the_legacy_platform_or_tenant_keys()
    {
        IConfiguration configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:Platform"] = "Host=127.0.0.1;Port=1;Database=unused",
                ["ConnectionStrings:Tenant"] = "Host=127.0.0.1;Port=1;Database=unused",
            })
            .Build();

        HealthCheckResult result = await new DatabaseHealthCheck(configuration).CheckHealthAsync(
            new HealthCheckContext());

        Assert.Equal(HealthStatus.Degraded, result.Status);
    }

    [Fact]
    public void Enabled_entitlements_with_incomplete_configuration_fail_startup()
    {
        Dictionary<string, string?> settings = BaseSettings();
        settings["Platform:Entitlements:Enabled"] = "true";
        using WebApplicationFactory<Program> factory = CreateFactory(settings);

        Exception? failure = Record.Exception(() => factory.CreateClient());

        Assert.NotNull(failure);
        Assert.Contains("Platform:Entitlements:BaseUrl", failure.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Enabled_entitlements_with_complete_configuration_starts()
    {
        Dictionary<string, string?> settings = BaseSettings();
        settings["Platform:Entitlements:Enabled"] = "true";
        settings["Platform:Entitlements:BaseUrl"] = "https://platform.example.test";
        settings["Platform:Entitlements:AppKey"] = "avila";
        settings["Platform:Entitlements:ServiceToken"] = "synthetic-token";
        using WebApplicationFactory<Program> factory = CreateFactory(settings);
        using HttpClient client = factory.CreateClient();

        HttpResponseMessage response = await client.GetAsync("/health");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    private static Dictionary<string, string?> BaseSettings()
    {
        return new Dictionary<string, string?>(StringComparer.Ordinal)
        {
            ["ConnectionStrings:Avila"] = "Host=127.0.0.1;Port=1;Database=unused;Username=unused;Password=synthetic;Timeout=1",
            ["ConnectionStrings:Identity"] = "Host=127.0.0.1;Port=1;Database=unused;Username=unused;Password=synthetic;Timeout=1",
            ["Identity:MfaSecretKey"] = SyntheticMfaKey,
        };
    }

    private static WebApplicationFactory<Program> CreateFactory(
        Dictionary<string, string?> settings)
    {
        return new WebApplicationFactory<Program>()
            .WithWebHostBuilder(builder =>
            {
                builder.UseEnvironment("Development");
                foreach ((string key, string? value) in settings)
                {
                    builder.UseSetting(key, value);
                }
            });
    }
}
