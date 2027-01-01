using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

using NexoLaboral.Platform.Api.Identity;
using NexoLaboral.Platform.Api.Security;

using Npgsql;

using OpenIddict.Abstractions;

using Xunit;

using static OpenIddict.Abstractions.OpenIddictConstants;

namespace NexoLaboral.Platform.Api.IntegrationTests;

[Collection(IntegrationCollection.Name)]
[Trait("Category", "Integration")]
public sealed class OidcIntegrationTests(PlatformApiFixture fixture)
{
    private const string Audience = "platform-api";

    [SkippableFact]
    public async Task Discovery_jwks_and_pkce_authorization_code_issue_a_valid_jwt_with_identity_claims()
    {
        Skip.If(!fixture.IsConfigured, "Integration database is not configured.");
        Skip.If(string.IsNullOrWhiteSpace(fixture.MigratorConnection), "The migrator connection is not configured.");

        string suffix = Guid.NewGuid().ToString("N")[..10];
        string clientId = $"spa-{suffix}";
        string email = $"oidc-{suffix}@example.test";
        string credential = string.Concat("Integration-", Guid.NewGuid().ToString("N"), "-Aa1!");
        string redirectUri = "http://localhost/callback";
        Guid userId = Guid.NewGuid();
        Guid tenantId = Guid.Parse(PlatformApiFixture.TestTenantId);

        using WebApplicationFactory<Program> factory = fixture.CreateFactoryWithOverrides(
            new Dictionary<string, string?>());
        using HttpClient client = factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false,
            HandleCookies = true,
        });

        await this.SeedAsync(factory, fixture, clientId, redirectUri, userId, email, credential, tenantId);

        using HttpResponseMessage discoveryResponse = await client.GetAsync(
            new Uri("/.well-known/openid-configuration", UriKind.Relative));
        Assert.Equal(HttpStatusCode.OK, discoveryResponse.StatusCode);

        using JsonDocument discovery = JsonDocument.Parse(
            await discoveryResponse.Content.ReadAsStringAsync());
        JsonElement metadata = discovery.RootElement;
        string issuer = metadata.GetProperty("issuer").GetString()!;
        string jwksUri = metadata.GetProperty("jwks_uri").GetString()!;

        Assert.Contains("/connect/authorize", metadata.GetProperty("authorization_endpoint").GetString());
        Assert.Contains("/connect/token", metadata.GetProperty("token_endpoint").GetString());
        Assert.Contains("/connect/userinfo", metadata.GetProperty("userinfo_endpoint").GetString());
        Assert.Contains("/connect/logout", metadata.GetProperty("end_session_endpoint").GetString());
        Assert.Contains("S256", metadata.GetProperty("code_challenge_methods_supported").EnumerateArray()
            .Select(value => value.GetString()!));
        Assert.Contains("authorization_code", metadata.GetProperty("grant_types_supported").EnumerateArray()
            .Select(value => value.GetString()!));
        Assert.Contains("refresh_token", metadata.GetProperty("grant_types_supported").EnumerateArray()
            .Select(value => value.GetString()!));

        using HttpResponseMessage jwksResponse = await client.GetAsync(jwksUri);
        Assert.Equal(HttpStatusCode.OK, jwksResponse.StatusCode);
        JsonWebKeySet jwks = new(await jwksResponse.Content.ReadAsStringAsync());
        Assert.NotEmpty(jwks.Keys);
        Assert.Contains(jwks.Keys, key => key.Kty == "RSA" && !string.IsNullOrWhiteSpace(key.Kid));

        string state = Guid.NewGuid().ToString("N");
        string nonce = Guid.NewGuid().ToString("N");
        string codeVerifier = ToBase64Url(RandomNumberGenerator.GetBytes(32));
        string codeChallenge = ToBase64Url(SHA256.HashData(Encoding.ASCII.GetBytes(codeVerifier)));

        string authorizeUrl = "/connect/authorize?"
            + $"client_id={Uri.EscapeDataString(clientId)}"
            + "&response_type=code"
            + $"&scope={Uri.EscapeDataString("openid profile email offline_access roles platform.admin platform.audit.read")}"
            + $"&redirect_uri={Uri.EscapeDataString(redirectUri)}"
            + $"&state={Uri.EscapeDataString(state)}"
            + $"&nonce={Uri.EscapeDataString(nonce)}"
            + $"&code_challenge={Uri.EscapeDataString(codeChallenge)}"
            + "&code_challenge_method=S256";

        using HttpResponseMessage challenge = await client.GetAsync(new Uri(authorizeUrl, UriKind.Relative));
        Assert.Equal(HttpStatusCode.Redirect, challenge.StatusCode);
        Assert.NotNull(challenge.Headers.Location);
        Uri loginPageUri = new(new Uri("http://localhost"), challenge.Headers.Location!);

        using HttpResponseMessage loginPage = await client.GetAsync(loginPageUri);
        Assert.Equal(HttpStatusCode.OK, loginPage.StatusCode);
        string loginHtml = await loginPage.Content.ReadAsStringAsync();
        string antiforgery = WebUtility.HtmlDecode(
            Regex.Match(loginHtml, "name=\"__RequestVerificationToken\" value=\"([^\"]+)\"")
                .Groups[1].Value);
        string returnUrl = WebUtility.HtmlDecode(
            Regex.Match(loginHtml, "name=\"returnUrl\" value=\"([^\"]+)\"")
                .Groups[1].Value);
        Assert.False(string.IsNullOrWhiteSpace(antiforgery));
        Assert.Contains("/connect/authorize", returnUrl);

        using HttpResponseMessage login = await client.PostAsync(
            new Uri("/connect/login", UriKind.Relative),
            new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["email"] = email,
                ["password"] = credential,
                ["returnUrl"] = returnUrl,
                ["__RequestVerificationToken"] = antiforgery,
            }));
        Assert.Equal(HttpStatusCode.Redirect, login.StatusCode);

        using HttpResponseMessage authorization = await client.GetAsync(login.Headers.Location);
        Assert.Equal(HttpStatusCode.Redirect, authorization.StatusCode);
        Assert.NotNull(authorization.Headers.Location);
        Assert.StartsWith(redirectUri, authorization.Headers.Location!.ToString(), StringComparison.Ordinal);

        Dictionary<string, string> authorizationParameters = QueryHelpers.ParseQuery(
            new Uri(authorization.Headers.Location!.ToString()).Query)
            .ToDictionary(pair => pair.Key, pair => pair.Value.ToString(), StringComparer.Ordinal);
        Assert.Equal(state, authorizationParameters["state"]);
        Assert.False(string.IsNullOrWhiteSpace(authorizationParameters["code"]));

        using HttpResponseMessage tokenResponse = await client.PostAsync(
            new Uri("/connect/token", UriKind.Relative),
            new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["grant_type"] = GrantTypes.AuthorizationCode,
                ["code"] = authorizationParameters["code"],
                ["redirect_uri"] = redirectUri,
                ["client_id"] = clientId,
                ["code_verifier"] = codeVerifier,
            }));
        string tokenJson = await tokenResponse.Content.ReadAsStringAsync();
        Assert.True(tokenResponse.StatusCode == HttpStatusCode.OK, tokenJson);

        using JsonDocument tokenDocument = JsonDocument.Parse(tokenJson);
        JsonElement tokens = tokenDocument.RootElement;
        string accessToken = tokens.GetProperty("access_token").GetString()!;
        string idToken = tokens.GetProperty("id_token").GetString()!;
        string refreshToken = tokens.GetProperty("refresh_token").GetString()!;
        Assert.False(string.IsNullOrWhiteSpace(accessToken));
        Assert.False(string.IsNullOrWhiteSpace(idToken));
        Assert.False(string.IsNullOrWhiteSpace(refreshToken));

        JsonWebToken validatedAccessToken = await ValidateAsync(
            accessToken,
            issuer,
            Audience,
            jwks);
        Assert.Equal(userId.ToString(), validatedAccessToken.Subject);
        Assert.Equal(email, validatedAccessToken.Claims.First(claim => claim.Type == Claims.Email).Value);
        Assert.Contains(
            validatedAccessToken.Claims.Where(claim => claim.Type == Claims.Role).Select(claim => claim.Value),
            role => role == PlatformIdentityRoles.Administrator);
        Assert.Equal(
            tenantId.ToString(),
            validatedAccessToken.Claims.First(claim => claim.Type == "tenant_id").Value);
        Assert.Contains("platform.admin", validatedAccessToken.Claims
            .First(claim => claim.Type == Claims.Scope).Value.Split(' '));

        JsonWebToken validatedIdToken = await ValidateAsync(idToken, issuer, clientId, jwks);
        Assert.Equal(userId.ToString(), validatedIdToken.Subject);
        Assert.Equal(email, validatedIdToken.Claims.First(claim => claim.Type == Claims.Email).Value);
        Assert.Equal(nonce, validatedIdToken.Claims.First(claim => claim.Type == Claims.Nonce).Value);

        using HttpRequestMessage userInfoRequest = new(HttpMethod.Get, "/connect/userinfo");
        userInfoRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        using HttpResponseMessage userInfo = await client.SendAsync(userInfoRequest);
        string userInfoJson = await userInfo.Content.ReadAsStringAsync();
        Assert.True(userInfo.StatusCode == HttpStatusCode.OK, userInfoJson);
        using JsonDocument userInfoDocument = JsonDocument.Parse(userInfoJson);
        Assert.Equal(userId.ToString(), userInfoDocument.RootElement.GetProperty("sub").GetString());
        Assert.Equal(email, userInfoDocument.RootElement.GetProperty("email").GetString());
        Assert.Equal(tenantId.ToString(), userInfoDocument.RootElement.GetProperty("tenant_id").GetString());

        using HttpResponseMessage refreshResponse = await client.PostAsync(
            new Uri("/connect/token", UriKind.Relative),
            new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["grant_type"] = GrantTypes.RefreshToken,
                ["refresh_token"] = refreshToken,
                ["client_id"] = clientId,
            }));
        string refreshJson = await refreshResponse.Content.ReadAsStringAsync();
        Assert.True(refreshResponse.StatusCode == HttpStatusCode.OK, refreshJson);
        using JsonDocument refreshDocument = JsonDocument.Parse(refreshJson);
        string refreshedAccessToken = refreshDocument.RootElement.GetProperty("access_token").GetString()!;
        JsonWebToken validatedRefresh = await ValidateAsync(refreshedAccessToken, issuer, Audience, jwks);
        Assert.Equal(userId.ToString(), validatedRefresh.Subject);
        Assert.Equal(email, validatedRefresh.Claims.First(claim => claim.Type == Claims.Email).Value);

        using HttpResponseMessage logout = await client.GetAsync(new Uri(
            "/connect/logout?"
            + $"id_token_hint={Uri.EscapeDataString(idToken)}"
            + $"&post_logout_redirect_uri={Uri.EscapeDataString("http://localhost/")}",
            UriKind.Relative));
        Assert.Equal(HttpStatusCode.Redirect, logout.StatusCode);

        using HttpResponseMessage reauthorize = await client.GetAsync(new Uri(authorizeUrl, UriKind.Relative));
        Assert.Equal(HttpStatusCode.Redirect, reauthorize.StatusCode);
        Assert.NotNull(reauthorize.Headers.Location);
        Assert.Contains("/connect/login", reauthorize.Headers.Location!.ToString());
    }

    private static async Task<JsonWebToken> ValidateAsync(
        string token,
        string issuer,
        string audience,
        JsonWebKeySet jwks)
    {
        JsonWebTokenHandler handler = new();
        TokenValidationParameters parameters = new()
        {
            ValidateIssuer = true,
            ValidIssuer = issuer,
            ValidateAudience = true,
            ValidAudience = audience,
            ValidateLifetime = true,
            ValidateIssuerSigningKey = true,
            IssuerSigningKeys = jwks.GetSigningKeys(),
            ClockSkew = TimeSpan.FromSeconds(30),
        };

        TokenValidationResult result = await handler.ValidateTokenAsync(token, parameters);
        Assert.True(result.IsValid, result.Exception?.Message ?? "JWT validation failed.");

        return handler.ReadJsonWebToken(token);
    }

    private async Task SeedAsync(
        WebApplicationFactory<Program> factory,
        PlatformApiFixture fixture,
        string clientId,
        string redirectUri,
        Guid userId,
        string email,
        string credential,
        Guid tenantId)
    {
        await using (AsyncServiceScope scope = factory.Services.CreateAsyncScope())
        {
            UserManager<PlatformUser> userManager =
                scope.ServiceProvider.GetRequiredService<UserManager<PlatformUser>>();
            RoleManager<IdentityRole<Guid>> roleManager =
                scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRole<Guid>>>();
            IOpenIddictApplicationManager applicationManager =
                scope.ServiceProvider.GetRequiredService<IOpenIddictApplicationManager>();

            if (!await roleManager.RoleExistsAsync(PlatformIdentityRoles.Administrator))
            {
                IdentityResult role = await roleManager.CreateAsync(
                    new IdentityRole<Guid>(PlatformIdentityRoles.Administrator));
                Assert.True(
                    role.Succeeded,
                    string.Join("; ", role.Errors.Select(error => error.Description)));
            }

            PlatformUser user = new()
            {
                Id = userId,
                UserName = email,
                Email = email,
                DisplayName = "OIDC Integration Operator",
                EmailConfirmed = true,
                Status = PlatformUserStatuses.Active,
            };

            IdentityResult created = await userManager.CreateAsync(user, credential);
            Assert.True(
                created.Succeeded,
                string.Join("; ", created.Errors.Select(error => error.Description)));

            IdentityResult added = await userManager.AddToRoleAsync(user, PlatformIdentityRoles.Administrator);
            Assert.True(
                added.Succeeded,
                string.Join("; ", added.Errors.Select(error => error.Description)));

            if (await applicationManager.FindByClientIdAsync(clientId) is null)
            {
                OpenIddictApplicationDescriptor descriptor = new()
                {
                    ClientId = clientId,
                    ClientType = ClientTypes.Public,
                    ApplicationType = ApplicationTypes.Web,
                    ConsentType = ConsentTypes.Systematic,
                    DisplayName = "Convenciones integration SPA",
                    RedirectUris = { new Uri(redirectUri) },
                    PostLogoutRedirectUris = { new Uri("http://localhost/") },
                    Requirements = { Requirements.Features.ProofKeyForCodeExchange },
                    Permissions =
                    {
                        Permissions.Endpoints.Authorization,
                        Permissions.Endpoints.Token,
                        Permissions.Endpoints.EndSession,
                        Permissions.GrantTypes.AuthorizationCode,
                        Permissions.GrantTypes.RefreshToken,
                        Permissions.ResponseTypes.Code,
                        Permissions.Scopes.Email,
                        Permissions.Scopes.Profile,
                        Permissions.Scopes.Roles,
                        Permissions.Prefixes.Scope + Scopes.OfflineAccess,
                        Permissions.Prefixes.Scope + PlatformScopes.Admin,
                        Permissions.Prefixes.Scope + PlatformScopes.AuditRead,
                    },
                };

                await applicationManager.CreateAsync(descriptor);
            }
        }

        await using NpgsqlConnection connection = new(fixture.MigratorConnection);
        await connection.OpenAsync();
        await using NpgsqlCommand command = new(
            """
            insert into platform.memberships (user_id, tenant_id, role_template)
            values (@user_id, @tenant_id, 'platform_admin')
            on conflict (user_id, tenant_id) do nothing
            """,
            connection);
        command.Parameters.AddWithValue("user_id", userId);
        command.Parameters.AddWithValue("tenant_id", tenantId);
        await command.ExecuteNonQueryAsync();
    }

    private static string ToBase64Url(byte[] value) =>
        Convert.ToBase64String(value)
            .TrimEnd('=')
            .Replace('+', '-')
            .Replace('/', '_');
}
