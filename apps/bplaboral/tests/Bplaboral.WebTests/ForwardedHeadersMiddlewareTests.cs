using System.Net;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace Bplaboral.WebTests;

/// <summary>
/// The local TLS terminator is a loopback reverse proxy: forwarded headers must be accepted
/// from loopback so Request.IsHttps is true, and ignored from any other source.
/// </summary>
public sealed class ForwardedHeadersMiddlewareTests
{
    [Fact]
    public void Forwarded_headers_trust_only_loopback_proxies()
    {
        using WebApplicationFactory<Program> factory = CreateFactory();
        ForwardedHeadersOptions options = factory.Services
            .GetRequiredService<IOptions<ForwardedHeadersOptions>>()
            .Value;

        Assert.Equal(ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto, options.ForwardedHeaders);
        Assert.Equal(1, options.ForwardLimit);
        Assert.Empty(options.KnownIPNetworks);
        Assert.Equal(
            new[] { IPAddress.Loopback, IPAddress.IPv6Loopback }
                .OrderBy(address => address.ToString(), StringComparer.Ordinal),
            options.KnownProxies.OrderBy(address => address.ToString(), StringComparer.Ordinal));
    }

    [Theory]
    [InlineData("127.0.0.1", "https")]
    [InlineData("::1", "https")]
    [InlineData("203.0.113.10", "http")]
    public async Task Forwarded_proto_is_applied_only_from_trusted_loopback_proxies(
        string remoteAddress,
        string expectedScheme)
    {
        using WebApplicationFactory<Program> factory = CreateFactory();
        ForwardedHeadersOptions options = factory.Services
            .GetRequiredService<IOptions<ForwardedHeadersOptions>>()
            .Value;
        string? observedScheme = null;
        var middleware = new ForwardedHeadersMiddleware(
            context =>
            {
                observedScheme = context.Request.Scheme;
                return Task.CompletedTask;
            },
            NullLoggerFactory.Instance,
            Options.Create(options));
        var context = new DefaultHttpContext();
        context.Connection.RemoteIpAddress = IPAddress.Parse(remoteAddress);
        context.Request.Scheme = "http";
        context.Request.Headers["X-Forwarded-Proto"] = "https";

        await middleware.Invoke(context);

        Assert.Equal(expectedScheme, observedScheme);
    }

    private static WebApplicationFactory<Program> CreateFactory()
    {
        return new WebApplicationFactory<Program>()
            .WithWebHostBuilder(builder => builder.UseEnvironment("Development"));
    }

    [Fact]
    public void Forwarded_headers_accept_configured_proxies_and_networks()
    {
        using WebApplicationFactory<Program> factory = CreateFactory(new Dictionary<string, string?>
        {
            ["Web:KnownProxies"] = "203.0.113.10, 2001:db8::10",
            ["Web:KnownNetworks"] = "198.51.100.0/24",
        });
        ForwardedHeadersOptions options = factory.Services
            .GetRequiredService<IOptions<ForwardedHeadersOptions>>()
            .Value;

        Assert.Contains(IPAddress.Parse("203.0.113.10"), options.KnownProxies);
        Assert.Contains(IPAddress.Parse("2001:db8::10"), options.KnownProxies);
        Assert.Contains(IPAddress.Loopback, options.KnownProxies);
        Assert.Contains(options.KnownIPNetworks, network => network.ToString() == "198.51.100.0/24");
    }

    [Fact]
    public void Invalid_forwarded_proxy_configuration_fails_startup()
    {
        using WebApplicationFactory<Program> factory = CreateFactory(new Dictionary<string, string?>
        {
            ["Web:KnownProxies"] = "not-an-ip",
        });

        Exception? failure = Record.Exception(() => factory.CreateClient());

        Assert.NotNull(failure);
        Assert.Contains("CONFIG_FORWARDED_HEADERS_INVALID", failure.ToString(), StringComparison.Ordinal);
    }

    private static WebApplicationFactory<Program> CreateFactory(Dictionary<string, string?> values)
    {
        return new WebApplicationFactory<Program>()
            .WithWebHostBuilder(builder =>
            {
                builder.UseEnvironment("Development");
                builder.ConfigureAppConfiguration((_, configuration) =>
                    configuration.AddInMemoryCollection(values));
            });
    }
}