using System.Net;

using Bplaboral.Web.Configuration;

using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Bplaboral.WebTests;

/// <summary>
/// The public mount is supplied by the platform edge. Path base handling must happen before static
/// files, routing and the redirect middleware, and generated redirects must carry the same prefix.
/// </summary>
public sealed class PathBaseTests
{
    private const string PublicPathBase = "/bplaboral";

    [Fact]
    public async Task Alive_is_served_under_the_configured_path_base()
    {
        using WebApplicationFactory<Program> factory = CreateFactory();
        using HttpClient client = factory.CreateClient();

        HttpResponseMessage response = await client.GetAsync($"{PublicPathBase}/alive");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task Legacy_redirects_carry_the_public_path_base()
    {
        using WebApplicationFactory<Program> factory = CreateFactory();
        using HttpClient client = factory.CreateClient(
            new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        client.DefaultRequestHeaders.Add(TestAuthenticationHandler.PrincipalHeader, "customer-a");

        HttpResponseMessage response = await client.GetAsync($"{PublicPathBase}/dashboard");

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Equal($"{PublicPathBase}/app/panel", response.Headers.Location?.ToString());
    }

    [Fact]
    public async Task React_redirects_carry_the_public_path_base()
    {
        using WebApplicationFactory<Program> factory = CreateFactory();
        using HttpClient client = factory.CreateClient(
            new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

        HttpResponseMessage response = await client.GetAsync($"{PublicPathBase}/panel");

        Assert.Equal(HttpStatusCode.MovedPermanently, response.StatusCode);
        Assert.Equal($"{PublicPathBase}/app/panel", response.Headers.Location?.ToString());
    }

    [Fact]
    public async Task Api_contract_is_unchanged_under_the_public_mount()
    {
        using WebApplicationFactory<Program> factory = CreateFactory();
        using HttpClient client = factory.CreateClient();
        client.DefaultRequestHeaders.Add(TestAuthenticationHandler.PrincipalHeader, "customer-a");

        HttpResponseMessage response = await client.GetAsync($"{PublicPathBase}/api/v1/session");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task Spa_fallback_serves_the_index_under_the_public_mount()
    {
        string webRoot = Path.Combine(Path.GetTempPath(), $"bplaboral-webroot-{Guid.NewGuid():N}");
        Directory.CreateDirectory(Path.Combine(webRoot, "app"));
        await File.WriteAllTextAsync(
            Path.Combine(webRoot, "app", "index.html"),
            "<!doctype html><html><body><div id=\"root\">spa-marker</div></body></html>");

        try
        {
            using WebApplicationFactory<Program> factory = CreateFactory(webRoot);
            using HttpClient client = factory.CreateClient();

            HttpResponseMessage response = await client.GetAsync($"{PublicPathBase}/app/panel");
            string body = await response.Content.ReadAsStringAsync();

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Contains("<div id=\"root\">", body, StringComparison.Ordinal);
        }
        finally
        {
            Directory.Delete(webRoot, recursive: true);
        }
    }

    [Fact]
    public void Invalid_path_base_fails_startup_with_a_constant_code()
    {
        using WebApplicationFactory<Program> factory = new WebApplicationFactory<Program>()
            .WithWebHostBuilder(builder =>
            {
                builder.UseEnvironment("Development");
                builder.ConfigureAppConfiguration((_, configuration) =>
                    configuration.AddInMemoryCollection(new Dictionary<string, string?>
                    {
                        [WebPathBase.ConfigurationKey] = "bplaboral",
                    }));
            });

        Exception? failure = Record.Exception(() => factory.CreateClient());

        Assert.NotNull(failure);
        Assert.Contains(WebPathBase.InvalidCode, failure.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Cookie_challenge_includes_the_request_path_base()
    {
        using WebApplicationFactory<Program> factory = CreateFactory();
        using IServiceScope scope = factory.Services.CreateScope();
        var context = new DefaultHttpContext
        {
            RequestServices = scope.ServiceProvider,
        };
        context.Request.Scheme = "https";
        context.Request.Host = new HostString("stage.example.test");
        context.Request.PathBase = PublicPathBase;
        context.Request.Path = "/app/panel";

        await context.ChallengeAsync(CookieAuthenticationDefaults.AuthenticationScheme);

        var redirect = new Uri(context.Response.Headers.Location.ToString());
        Assert.Equal($"{PublicPathBase}/app/sesion", redirect.AbsolutePath);
    }

    private static WebApplicationFactory<Program> CreateFactory(string? webRoot = null)
    {
        return new WebApplicationFactory<Program>()
            .WithWebHostBuilder(builder =>
            {
                builder.UseEnvironment("Development");
                if (webRoot is not null)
                {
                    builder.UseWebRoot(webRoot);
                }

                builder.ConfigureAppConfiguration((_, configuration) =>
                    configuration.AddInMemoryCollection(new Dictionary<string, string?>
                    {
                        [WebPathBase.ConfigurationKey] = PublicPathBase,
                    }));
                builder.ConfigureTestServices(services =>
                {
                    services.AddAuthentication(TestAuthenticationHandler.SchemeName)
                        .AddScheme<AuthenticationSchemeOptions, TestAuthenticationHandler>(
                            TestAuthenticationHandler.SchemeName,
                            _ => { });

                    services.Configure<AuthenticationOptions>(options =>
                    {
                        options.DefaultScheme = TestAuthenticationHandler.SchemeName;
                        options.DefaultAuthenticateScheme = TestAuthenticationHandler.SchemeName;
                        options.DefaultChallengeScheme = TestAuthenticationHandler.SchemeName;
                        options.DefaultForbidScheme = TestAuthenticationHandler.SchemeName;
                    });
                });
            });
    }
}