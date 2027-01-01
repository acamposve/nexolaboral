using System.Net;
using System.Net.Http.Headers;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text.Json;

using Bplaboral.Application.Identity;
using Bplaboral.Domain.Identity;
using Bplaboral.Domain.Tenancy;
using Bplaboral.Web.Security;

using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Protocols;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Microsoft.IdentityModel.Tokens;

namespace Bplaboral.WebTests;

/// <summary>
/// The API validates platform-issued access tokens through discovery/JWKS and maps the subject to
/// a local account. Cookie authentication remains the default for the SPA and existing tests.
/// </summary>
public sealed class PlatformOidcAuthenticationTests
{
    private const string Issuer = "https://identity.example.test/";
    private const string Audience = "platform-api";
    private const string Subject = "11111111-1111-1111-1111-111111111111";
    private const string Email = "oidc@example.invalid";

    private static readonly RSA SigningRsa = RSA.Create(2048);
    private static readonly RsaSecurityKey SigningKey = new(SigningRsa) { KeyId = "test-signing-key" };

    [Fact]
    public async Task Bearer_token_authenticates_with_the_linked_local_account_and_tenant()
    {
        using WebApplicationFactory<Program> factory = CreateFactory();
        using HttpClient client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", CreateToken());

        HttpResponseMessage response = await client.GetAsync("/api/v1/session");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using JsonDocument body = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync());
        Assert.Equal(10, body.RootElement.GetProperty("tenant").GetProperty("tenantId").GetInt64());
        Assert.Equal("Customer", body.RootElement.GetProperty("tenant").GetProperty("kind").GetString());
    }

    [Fact]
    public async Task Bearer_token_signed_by_another_key_is_rejected()
    {
        using WebApplicationFactory<Program> factory = CreateFactory();
        using HttpClient client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
            "Bearer",
            CreateToken(signingKey: new RsaSecurityKey(RSA.Create(2048)) { KeyId = "other-key" }));

        HttpResponseMessage response = await client.GetAsync("/api/v1/session");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Oidc_session_exchange_issues_the_existing_cookie_session()
    {
        using WebApplicationFactory<Program> factory = CreateFactory();
        using HttpClient client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", CreateToken());

        HttpResponseMessage csrfResponse = await client.GetAsync("/api/v1/auth/csrf");
        Assert.Equal(HttpStatusCode.OK, csrfResponse.StatusCode);
        using JsonDocument csrfBody = await JsonDocument.ParseAsync(
            await csrfResponse.Content.ReadAsStreamAsync());
        string csrf = csrfBody.RootElement.GetProperty("token").GetString()!;

        using var exchange = new HttpRequestMessage(HttpMethod.Post, "/api/v1/auth/oidc/session");
        exchange.Headers.Add("X-CSRF-TOKEN", csrf);
        HttpResponseMessage exchangeResponse = await client.SendAsync(exchange);

        Assert.Equal(HttpStatusCode.OK, exchangeResponse.StatusCode);

        client.DefaultRequestHeaders.Authorization = null;
        HttpResponseMessage session = await client.GetAsync("/api/v1/session");
        Assert.Equal(HttpStatusCode.OK, session.StatusCode);
    }

    [Fact]
    public async Task Oidc_session_exchange_requires_a_bearer_token()
    {
        using WebApplicationFactory<Program> factory = CreateFactory();
        using HttpClient client = factory.CreateClient();

        HttpResponseMessage csrfResponse = await client.GetAsync("/api/v1/auth/csrf");
        using JsonDocument csrfBody = await JsonDocument.ParseAsync(
            await csrfResponse.Content.ReadAsStreamAsync());
        using var exchange = new HttpRequestMessage(HttpMethod.Post, "/api/v1/auth/oidc/session");
        exchange.Headers.Add("X-CSRF-TOKEN", csrfBody.RootElement.GetProperty("token").GetString());
        HttpResponseMessage response = await client.SendAsync(exchange);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    private static WebApplicationFactory<Program> CreateFactory()
    {
        var configuration = new OpenIdConnectConfiguration { Issuer = Issuer };
        configuration.SigningKeys.Add(SigningKey);

        return new WebApplicationFactory<Program>()
            .WithWebHostBuilder(builder =>
            {
                builder.UseEnvironment("Development");
                builder.ConfigureAppConfiguration((_, appConfiguration) =>
                    appConfiguration.AddInMemoryCollection(new Dictionary<string, string?>
                    {
                        ["Platform:Oidc:Enabled"] = "true",
                        ["Platform:Oidc:Authority"] = "https://identity.example.test",
                        ["Platform:Oidc:Issuer"] = Issuer,
                        ["Platform:Oidc:Audience"] = Audience,
                        ["Platform:Oidc:MetadataAddress"] = $"https://identity.example.test/.well-known/openid-configuration",
                        ["Platform:Oidc:RequireHttpsMetadata"] = "true",
                        ["Platform:Oidc:LinkByEmail"] = "true",
                    }));
                builder.ConfigureTestServices(services =>
                {
                    services.AddSingleton<IPlatformIdentityService, FakePlatformIdentityService>();
                    services.AddOptions<JwtBearerOptions>(PlatformOidcDefaults.SchemeName)
                        .Configure(options =>
                            options.ConfigurationManager = new StaticConfigurationManager<OpenIdConnectConfiguration>(
                                configuration));
                });
            });
    }

    private static string CreateToken(
        string subject = Subject,
        RsaSecurityKey? signingKey = null)
    {
        var descriptor = new SecurityTokenDescriptor
        {
            Issuer = Issuer,
            Audience = Audience,
            Subject = new ClaimsIdentity(
            [
                new Claim("sub", subject),
                new Claim("email", Email),
                new Claim("email_verified", "true", ClaimValueTypes.Boolean),
            ]),
            Expires = DateTime.UtcNow.AddMinutes(5),
            NotBefore = DateTime.UtcNow.AddMinutes(-1),
            SigningCredentials = new SigningCredentials(
                signingKey ?? SigningKey,
                SecurityAlgorithms.RsaSha256),
        };

        return new JsonWebTokenHandler().CreateToken(descriptor);
    }

    private static AppUser CreateLocalUser()
    {
        var now = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
        AppUser user = AppUser.Create(
            10,
            Email,
            Email,
            "synthetic-hash",
            UserRole.TenantAdmin,
            false,
            null,
            false,
            now);
        user.LinkPlatformSubject(Subject, now);
        return user;
    }

    private sealed class FakePlatformIdentityService : IPlatformIdentityService
    {
        public Task<PlatformIdentityResult> ResolveAsync(
            string subject,
            string? email,
            bool emailVerified,
            bool linkByEmail,
            CancellationToken cancellationToken = default)
        {
            if (!string.Equals(subject, Subject, StringComparison.Ordinal)
                || !string.Equals(email, Email, StringComparison.Ordinal)
                || !emailVerified)
            {
                return Task.FromResult(new PlatformIdentityResult(
                    PlatformIdentityOutcome.NotFound,
                    null,
                    null));
            }

            return Task.FromResult(new PlatformIdentityResult(
                PlatformIdentityOutcome.Success,
                CreateLocalUser(),
                Tenant.CreateCustomer(10, "Synthetic tenant")));
        }
    }
}